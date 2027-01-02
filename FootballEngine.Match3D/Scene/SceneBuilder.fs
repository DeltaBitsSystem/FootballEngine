namespace FootballEngine.Client.Match3D

open System
open FootballEngine
open System.Numerics
open Fenix.Engine.Core
open FootballEngine.Client.Views.Components

type SceneError =
    | InvalidPalettes of string
    | InvalidFrame of string
    | SingularCamera

type SceneInput =
    {
        CameraMode: ViewerCamera
        /// Replaces the selected camera during asset review.
        Inspection: ViewerCameraFrame option
        /// What the near stand puts between a high lens and the near touchline.
        SightObstacles: SightObstacle list
        Aspect: float32
        PictureWidth: int
        PictureHeight: int
        /// Sub-pixel Halton jitter in screen-down pixels; zero disables jitter.
        Jitter: System.Numerics.Vector2
        /// The caller chooses the clock: the live viewer passes wall time, the harness passes a pinned value.
        TimeSeconds: float
        Frame: RenderFrame
        JointPalettes: Matrix4x4[]
        JointCount: int
        /// Where the body in each palette slot stands; a dive has it away from the frame's position for a while.
        Places: Vector3[]
        /// The centre of the ball as it is drawn, which a goalkeeper's hands hold away from the frame's.
        Ball: Vector3
        Soles: SolePoint[]
        /// Loose hair's offsets, which the caller keeps because they depend on the frames before.
        Hair: Vector4[]
        BallMeshRadius: float32
        Sun: SunState
        LightViewProjection: Matrix4x4
        BoardPerimeter: Vector4
        BoardFascia: Vector4
    }

module SceneBuilder =
    // Unused roots sit far below the pitch so their geometry is never visible without removing their instances.
    let private hidden = Matrix4x4.CreateTranslation(0.0f, -100000.0f, 0.0f)

    /// At broadcast height the grass blades are subpixel; drawing them would add shimmer instead of detail.
    let grassDetailVisible (cameraHeight: float32) = cameraHeight < 12.0f

    let private playerRoot (player: RenderPlayer) =
        (if player.IsHome then 0 else SceneRoot.awayFirst) + player.VisualSlot

    /// Per-renderer reusable buffers so SceneBuilder.buildInto allocates zero arrays per frame.
    [<Sealed>]
    type SceneScratch() =
        member val Seats: RenderPlayer voption[] = Array.create SceneRoot.playerCount ValueNone
        member val Transforms: Matrix4x4[] = Array.create SceneRoot.count hidden
        // An actor nobody has posed yet leaves no mark: his boots wait far below the grass.
        member val Contacts: Vector4[] = Array.create GroundContact.count (Vector4(0.0f, -100000.0f, 0.0f, 0.0f))

        member val ShadowCorners: Vector3[] = DirectionalShadow.movingScratch ()
        member val HasFocus: bool = false with get, set
        member val LastWallSeconds: float = 0.0 with get, set
        member val LastFrameSeconds: float = 0.0 with get, set
        member val SmoothedFocus: Vector3 = Vector3.Zero with get, set
        member val FocusVelocity: Vector3 = Vector3.Zero with get, set

    let private dampFocus (current: Vector3) (velocity: Vector3) (target: Vector3) (omega: float32) (dt: float32) =
        let delta = current - target
        let temp = (velocity + delta * omega) * dt
        let decay = MathF.Exp(-omega * dt)
        let nextPos = target + (delta + temp) * decay
        let nextVel = (velocity - temp * omega) * decay
        struct (nextPos, nextVel)

    let private findPlayer (players: RenderPlayer[]) (id: PlayerId) =
        let mutable found = ValueNone
        let mutable i = 0

        while i < players.Length && found.IsNone do
            if players[i].Id = id then
                found <- ValueSome players[i]

            i <- i + 1

        found

    let private setPieceFocus (ballPos: Vector3) (restart: RenderRestart) =
        let spotX = float32 restart.Spot.X
        let spotZ = -float32 restart.Spot.Y
        let goalX = if restart.Home then 52.5f else -52.5f

        match restart.Kind with
        | KickOff when
            restart.Phase = RestartPhaseVisual.Awarded
            || restart.Phase = RestartPhaseVisual.Positioning
            ->
            // Keep both sides and the centre circle framed symmetrically during kickoff warm-up.
            Vector3(0.0f, 1.0f, 0.0f)
        | Corner ->
            // Frame both the corner taker signaling/running up and the penalty-box runners & markers.
            let boxX = (if spotX >= 0.0f then 1.0f else -1.0f) * 41.5f
            let fx = spotX + (boxX - spotX) * 0.35f
            let fz = spotZ * 0.65f
            Vector3(fx, 1.0f, fz)
        | Penalty ->
            // Frame taker, penalty arc, and goalkeeper together.
            let fx = spotX + (goalX - spotX) * 0.30f
            Vector3(fx, 1.0f, 0.0f)
        | FreeKick
        | IndirectFreeKick ->
            let distToGoal = MathF.Abs(goalX - spotX)

            if distToGoal <= 38.0f then
                let fx = spotX + (goalX - spotX) * 0.26f
                let fz = spotZ * 0.74f
                Vector3(fx, 1.0f, fz)
            else
                Vector3(ballPos.X, 1.0f, ballPos.Z)
        | _ -> Vector3(ballPos.X, 1.0f, ballPos.Z)

    let private seatPlayersInto
        (seats: RenderPlayer voption[])
        (players: RenderPlayer[])
        : Result<RenderPlayer voption, SceneError> =
        Array.Fill(seats, ValueNone)
        let mutable carrier = ValueNone
        let mutable error = ValueNone
        let mutable i = 0

        while i < players.Length && error.IsNone do
            let player = players[i]

            if player.HasBall then
                if carrier.IsSome then
                    error <- ValueSome(InvalidFrame "a render frame cannot have multiple ball carriers")
                else
                    carrier <- ValueSome player

            if
                error.IsNone
                && not (
                    Double.IsFinite player.Position.X
                    && Double.IsFinite player.Position.Y
                    && Double.IsFinite player.Height
                    && Double.IsFinite player.BodyFacing
                )
            then
                error <- ValueSome(InvalidFrame $"player {int player.Id} has a non-finite pose")

            if error.IsNone then
                if player.VisualSlot < 0 || player.VisualSlot >= SceneRoot.teamSize then
                    error <-
                        ValueSome(InvalidFrame $"player {int player.Id} has invalid visual slot {player.VisualSlot}")
                else
                    let root = playerRoot player

                    if seats[root].IsSome then
                        error <-
                            ValueSome(
                                InvalidFrame
                                    $"multiple players occupy visual slot {player.VisualSlot} for the same team"
                            )
                    else
                        seats[root] <- ValueSome player

            i <- i + 1

        match error with
        | ValueSome err -> Error err
        | ValueNone -> Ok carrier

    let private playerTransform (player: RenderPlayer) =
        let yaw = float32 player.BodyFacing + MathF.PI / 2.0f

        let position =
            Vector3(float32 player.Position.X, float32 player.Height, -float32 player.Position.Y)

        Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(position)

    /// Returns the root transforms and the camera focus. The focus follows the injured player during an injury
    /// stoppage, the carrier when there is one and the ball otherwise; a lob changes ball height, not the sideline framing, so only X and Z are used.
    let private placeActorsInto
        (transforms: Matrix4x4[])
        (input: SceneInput)
        (seats: RenderPlayer voption[])
        (carrier: RenderPlayer voption)
        : Vector3 =
        Array.Fill(transforms, hidden)
        transforms[SceneRoot.stadium] <- Matrix4x4.Identity

        for root = 0 to SceneRoot.playerCount - 1 do
            transforms[root] <-
                match seats[root] with
                | ValueSome player -> playerTransform player
                | ValueNone -> hidden

        // A frame from a source without officials leaves their roots hidden rather than failing the scene.
        for index = 0 to min SceneRoot.officialCount input.Frame.Officials.Length - 1 do
            let official = input.Frame.Officials[index]
            let yaw = float32 official.Facing + MathF.PI / 2.0f

            transforms[SceneRoot.officialFirst + index] <-
                Matrix4x4.CreateRotationY(yaw)
                * Matrix4x4.CreateTranslation(Vector3(float32 official.Position.X, 0.0f, -float32 official.Position.Y))

        let ball = input.Frame.Ball
        let ballRadius = float32 ball.Radius
        let ballScale = ballRadius / input.BallMeshRadius
        // Core is Z-up; the viewer is Y-up with pitch Y mapped to negative Z.
        let q = ball.Orientation
        let ballRotation = Quaternion(q.X, q.Z, -q.Y, q.W)

        let ballPosition = input.Ball

        transforms[SceneRoot.ball] <-
            Matrix4x4.CreateScale(ballScale)
            * Matrix4x4.CreateFromQuaternion(ballRotation)
            * Matrix4x4.CreateTranslation(ballPosition)

        let standing player =
            let place = input.Places[playerRoot player]
            Vector3(place.X, 0.0f, place.Z)

        // During an injury stoppage the story is the player on the ground, not the ball someone is holding.
        let down =
            match input.Frame.Situation with
            | MatchSituation.Injury(Some id) -> findPlayer input.Frame.Players id
            | _ -> ValueNone

        // During a goal celebration the camera follows the celebrating scorer instead of the dead ball in the net.
        let scorer =
            match input.Frame.Goal with
            | ValueSome { Scorer = ValueSome id } -> findPlayer input.Frame.Players id
            | _ -> ValueNone

        match down, scorer, input.Frame.Restart, carrier with
        | ValueSome player, _, _, carrierOption ->
            match carrierOption with
            | ValueSome holder ->
                let position = standing holder
                transforms[SceneRoot.carrierMarker] <- Matrix4x4.CreateTranslation(position)
            | ValueNone -> transforms[SceneRoot.carrierMarker] <- hidden

            Vector3(float32 player.Position.X, 1.0f, -float32 player.Position.Y)
        | ValueNone, ValueSome player, _, _ ->
            transforms[SceneRoot.carrierMarker] <- hidden
            Vector3(float32 player.Position.X, 1.0f, -float32 player.Position.Y)
        | ValueNone, ValueNone, ValueSome restart, carrierOption ->
            match carrierOption with
            | ValueSome holder ->
                let position = standing holder
                transforms[SceneRoot.carrierMarker] <- Matrix4x4.CreateTranslation(position)
            | ValueNone -> transforms[SceneRoot.carrierMarker] <- hidden

            setPieceFocus ballPosition restart
        | ValueNone, ValueNone, ValueNone, ValueSome player ->
            let position = standing player
            transforms[SceneRoot.carrierMarker] <- Matrix4x4.CreateTranslation(position)
            Vector3(position.X, 1.0f, position.Z)
        | ValueNone, ValueNone, ValueNone, ValueNone ->
            transforms[SceneRoot.carrierMarker] <- hidden
            Vector3(ballPosition.X, 1.0f, ballPosition.Z)

    let private finite (m: Matrix4x4) =
        Single.IsFinite m.M11
        && Single.IsFinite m.M12
        && Single.IsFinite m.M13
        && Single.IsFinite m.M14
        && Single.IsFinite m.M21
        && Single.IsFinite m.M22
        && Single.IsFinite m.M23
        && Single.IsFinite m.M24
        && Single.IsFinite m.M31
        && Single.IsFinite m.M32
        && Single.IsFinite m.M33
        && Single.IsFinite m.M34
        && Single.IsFinite m.M41
        && Single.IsFinite m.M42
        && Single.IsFinite m.M43
        && Single.IsFinite m.M44

    /// Wind phase is float32 on the GPU; wrapping keeps it precise after hours of play, and a seek before kick-off
    /// still wraps into [0, 3600).
    let windPhase (seconds: float) =
        if Double.IsFinite seconds then
            let wrapped = seconds % 3600.0
            if wrapped < 0.0 then wrapped + 3600.0 else wrapped
        else
            0.0

    let private cameraFor
        (inspection: ViewerCameraFrame option)
        (mode: ViewerCamera)
        (aspect: float32)
        (pictureWidth: int)
        (pictureHeight: int)
        (jitter: System.Numerics.Vector2)
        (obstacles: SightObstacle list)
        (focus: Vector3)
        : Result<CameraState, SceneError> =
        let frame =
            inspection
            |> Option.defaultWith (fun () -> ViewerCamera.frame mode aspect obstacles focus)

        let viewProjection = ViewerCamera.viewProjection aspect frame
        let mutable inverse = Matrix4x4.Identity

        // Invert reports success for a NaN matrix, so a lens at its own target must be caught by the result.
        if
            Matrix4x4.Invert(viewProjection, &inverse)
            && finite viewProjection
            && finite inverse
            && Vector3.DistanceSquared(frame.Position, frame.Target) > 1e-8f
        then
            let jittered = TemporalJitter.apply viewProjection jitter pictureWidth pictureHeight

            let state: CameraState =
                { ViewProjection = viewProjection
                  JitteredViewProjection = jittered
                  Inverse = inverse
                  Position = frame.Position
                  Forward = Vector3.Normalize(frame.Target - frame.Position)
                  NearPlane = frame.NearPlane
                  FarPlane = frame.FarPlane
                  FieldOfView = frame.FieldOfView
                  Aspect = aspect
                  PictureHeight = pictureHeight }

            Ok state
        else
            Error SingularCamera

    /// Builds into caller-owned scratch buffers with zero per-frame array allocations.
    let buildInto (scratch: SceneScratch) (input: SceneInput) : Result<SceneFrame, SceneError> =
        let ball = input.Frame.Ball

        if input.JointPalettes.Length <> SceneRoot.paletteSlots * input.JointCount then
            Error(InvalidPalettes "procedural palette cardinality does not match the canonical rig")
        elif
            not (
                Double.IsFinite ball.Position.X
                && Double.IsFinite ball.Position.Y
                && Double.IsFinite ball.Height
            )
        then
            Error(InvalidFrame "the ball has a non-finite position")
        else
            match seatPlayersInto scratch.Seats input.Frame.Players with
            | Error err -> Error err
            | Ok carrier ->
                let rawFocus = placeActorsInto scratch.Transforms input scratch.Seats carrier

                // Smooth broadcast camera transitions across continuous frames so event shifts (goal -> kickoff,
                // ball out -> corner/free kick) glide organically instead of snapping in a single frame.
                let focus =
                    let wallDt = input.TimeSeconds - scratch.LastWallSeconds
                    let frameDt = input.Frame.TimeSeconds - scratch.LastFrameSeconds

                    if
                        input.Inspection.IsNone
                        && scratch.HasFocus
                        && wallDt > 0.0
                        && wallDt <= 0.35
                        && abs frameDt <= 1.0
                    then
                        let omega =
                            match input.Frame.Goal, input.Frame.Restart with
                            | ValueSome _, _
                            | _, ValueSome _ -> 4.6f
                            | ValueNone, ValueNone -> 8.0f

                        let struct (nextPos, nextVel) =
                            dampFocus
                                scratch.SmoothedFocus
                                scratch.FocusVelocity
                                rawFocus
                                omega
                                (float32 (Math.Clamp(wallDt, 0.001, 0.1)))

                        scratch.SmoothedFocus <- nextPos
                        scratch.FocusVelocity <- nextVel
                        nextPos
                    else
                        scratch.HasFocus <- true
                        scratch.SmoothedFocus <- rawFocus
                        scratch.FocusVelocity <- Vector3.Zero
                        rawFocus

                scratch.LastWallSeconds <- input.TimeSeconds
                scratch.LastFrameSeconds <- input.Frame.TimeSeconds

                // The ring and arrow help whoever follows the game; a photographed or filmed pitch is only the pitch.
                if input.Inspection.IsSome then
                    scratch.Transforms[SceneRoot.carrierMarker] <- hidden

                GroundContact.packInto
                    scratch.Contacts
                    input.Soles
                    input.JointPalettes
                    input.JointCount
                    scratch.Transforms

                match
                    cameraFor
                        input.Inspection
                        input.CameraMode
                        input.Aspect
                        input.PictureWidth
                        input.PictureHeight
                        input.Jitter
                        input.SightObstacles
                        focus
                with
                | Error err -> Error err
                | Ok camera ->
                    Ok
                        { Camera = camera
                          Sun = input.Sun
                          LightViewProjection = input.LightViewProjection
                          MovingLightViewProjection =
                            DirectionalShadow.movingViewProjection
                                DirectionalShadow.stadium
                                input.Sun.Direction
                                scratch.ShadowCorners
                                camera.ViewProjection
                          TimeSeconds = windPhase input.TimeSeconds
                          RootTransforms = scratch.Transforms
                          JointPalettes = input.JointPalettes
                          Contacts = scratch.Contacts
                          Hair = input.Hair
                          ShowGrassDetail = grassDetailVisible camera.Position.Y
                          BoardPerimeter = input.BoardPerimeter
                          BoardFascia = input.BoardFascia }

    /// Pure: the same input always yields the same frame, and nothing from a previous call leaks into the next.
    let build (input: SceneInput) : Result<SceneFrame, SceneError> = buildInto (SceneScratch()) input
