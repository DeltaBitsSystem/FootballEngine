namespace FootballEngine.Client.Match3D

open FootballEngine

open System
open System.Numerics
open System.Threading
open System.Threading.Tasks
open FootballEngine.Core.Match
open FootballEngine.Client.Animation
open FootballEngine.Client.Views.Components

/// CPU pose evaluation owns its scratch and output; the GPU never selects or advances motion. The
/// captured database drives the body; the plan supplies the root, the tasks of hands and body, and the gaze.
type MotionPaletteEvaluator(rig: RigDefinition, config: AnimationConfig, matcher: MotionMatcher) =
    let scratches = new ThreadLocal<PoseScratch>(fun () -> PoseScratch(rig))

    let palettes =
        Array.create (SceneRoot.paletteSlots * rig.JointNodes.Length) Matrix4x4.Identity

    let bodies: RigBody option[] = Array.create SceneRoot.paletteSlots None

    let mutable residuals = 0L

    let places = Array.create SceneRoot.paletteSlots Vector3.Zero
    let hands = Array.create SceneRoot.paletteSlots Vector3.Zero
    let kept = KeptBall()
    let mutable ball = Vector3.Zero

    /// The referee's arms read the restart he has given: both hands on a dropped ball he holds out, one arm up for
    /// an indirect free kick, and one arm out toward the attacked goal for the restarts that go one way.
    let refereeGesture (frame: RenderFrame) (root: Vector3) (facing: float32) (referee: RenderOfficial) =
        let ball = frame.Ball
        let radius = float32 ball.Radius

        let local point =
            MotionInput.localPoint root facing point

        let direction (viewer: Vector3) = local (root + Vector3.Normalize viewer)

        match referee.Signal with
        | OfficialSignal.RestartDirection RestartVisual.DroppedBall ->
            let dx = ball.Position.X - referee.Position.X
            let dy = ball.Position.Y - referee.Position.Y

            // In his hands until he lets go: off the ground, not yet falling, and within his reach.
            if ball.Height > 0.2 && ball.VelocityZ > -0.05 && dx * dx + dy * dy < 1.0 then
                let centre =
                    Vector3(float32 ball.Position.X, radius + float32 ball.Height, -float32 ball.Position.Y)

                BodyGesture.HoldBall(local centre, radius)
            else
                BodyGesture.NoGesture
        | OfficialSignal.RestartDirection RestartVisual.IndirectFreeKick ->
            BodyGesture.PointArm(direction Vector3.UnitY)
        | OfficialSignal.RestartDirection RestartVisual.FreeKick
        | OfficialSignal.RestartDirection RestartVisual.Corner
        | OfficialSignal.RestartDirection RestartVisual.GoalKick
        | OfficialSignal.RestartDirection RestartVisual.Penalty
        | OfficialSignal.RestartDirection RestartVisual.ThrowIn when referee.Points <> 0.0 ->
            // Slightly above level, as a referee holds a signal so the players can see it.
            BodyGesture.PointArm(direction (Vector3(float32 referee.Points, 0.3f, 0.0f)))
        | _ -> BodyGesture.NoGesture

    /// How a player carries himself during a goal celebration or set-piece stoppage.
    let playerGesture (frame: RenderFrame) (player: RenderPlayer) =
        match frame.Goal with
        | ValueSome goal ->
            let share =
                if player.IsHome <> goal.Home then Conceded
                elif goal.Scorer = ValueSome player.Id then Scored
                else SideScored

            // The scorer's distance is to the first man to reach him; everybody else's is to the scorer.
            let mutable nearest = Double.MaxValue

            for other in frame.Players do
                if
                    other.IsHome = goal.Home
                    && other.Id <> player.Id
                    && (share = Scored || goal.Scorer = ValueSome other.Id)
                then
                    let dx = other.Position.X - player.Position.X
                    let dy = other.Position.Y - player.Position.Y
                    nearest <- min nearest (Math.Sqrt(dx * dx + dy * dy))

            let speed =
                Math.Sqrt(player.Velocity.X * player.Velocity.X + player.Velocity.Y * player.Velocity.Y)

            match
                Celebration.mood
                    Celebration.defaultConfig
                    player.Id
                    (int (Math.Round goal.SinceSeconds))
                    share
                    (float32 (frame.TimeSeconds - goal.SinceSeconds))
                    (float32 speed)
                    (float32 nearest)
            with
            | ValueSome mood -> BodyGesture.Feel mood
            | ValueNone -> BodyGesture.NoGesture
        | ValueNone ->
            match frame.Restart with
            | ValueSome restart ->
                let speed =
                    float32 (Math.Sqrt(player.Velocity.X * player.Velocity.X + player.Velocity.Y * player.Velocity.Y))

                let dx = player.Position.X - restart.Spot.X
                let dy = player.Position.Y - restart.Spot.Y
                let distToSpot = float32 (Math.Sqrt(dx * dx + dy * dy))
                let sinceSeconds = max 0.0f (float32 (frame.TimeSeconds - restart.SinceSeconds))

                match
                    SetPiecePosture.select
                        SetPiecePostureConfig.defaultConfig
                        restart
                        player
                        sinceSeconds
                        speed
                        distToSpot
                        (float32 frame.Ball.Height)
                with
                | ValueSome pose -> BodyGesture.SetPiece pose
                | ValueNone -> BodyGesture.NoGesture
            | ValueNone -> BodyGesture.NoGesture

    // In SceneRoot order: referee, near assistant, far assistant, the order the projection lists them.
    let officialActors =
        [| OfficialActor.referee
           OfficialActor.nearAssistant
           OfficialActor.farAssistant |]

    let emptyPlan =
        ActorPlanner.initialize
            config
            0
            { Actor = PlayerId 0
              Generation = 0
              Position = Vector3.Zero
              Velocity = Vector3.Zero
              Facing = 0.0f
              AngularVelocity = 0.0f
              Condition = 1.0f
              GaitPhase = 0.0f
              Guard = GuardStance.Relaxed
              AttentionTarget = ValueNone
              Morphology = PhysicalMorphology.standard
              Active = false }

    member _.Palettes = palettes
    member _.RigHash = rig.Hash
    /// Where the body in each palette slot stands, which a dive takes away from Core's position.
    member _.Places = places
    /// The point between the hands of the body in each palette slot.
    member _.Hands = hands
    /// The centre of the ball as it is drawn: Core's, or between the hands of the goalkeeper who caught it.
    member _.Ball = ball
    /// The skeleton of whoever fills each palette slot; an empty slot moves on the rig's own.
    member _.Bodies = bodies
    member _.ResidualCount = uint64 residuals

    /// Returns false when the source has no plan for the actor at this time.
    member private _.Pose
        (
            source: IMotionPlanSource,
            time: MotionTime,
            actor,
            slot: int,
            root: Vector3,
            bodyFacing,
            gesture,
            ballWorld: Vector3 option
        ) =
        let slotScratch = scratches.Value
        let mutable plan = emptyPlan

        if source.TryCopyPlan(actor, time, &plan) then
            let facing = MotionInput.facing (float32 bodyFacing)
            let offset = slot * rig.JointNodes.Length

            places[slot] <- root
            hands[slot] <- root

            let struct (posed, left, right) =
                match
                    matcher.Evaluate(
                        source,
                        plan,
                        time,
                        root,
                        facing,
                        slotScratch,
                        palettes,
                        offset,
                        gesture,
                        ?body = bodies[slot],
                        ?ballWorld = ballWorld
                    )
                with
                | ValueSome pose ->
                    places[slot] <- pose.Place
                    hands[slot] <- pose.Hands
                    struct (true, pose.LeftResidual, pose.RightResidual)
                | ValueNone -> struct (false, ValueNone, ValueNone)

            if left.IsSome then
                Interlocked.Increment(&residuals) |> ignore

            if right.IsSome then
                Interlocked.Increment(&residuals) |> ignore

            posed
        else
            false

    member this.Evaluate(source: IMotionPlanSource, frame: RenderFrame, time: MotionTime) =
        let mutable notReady = 0
        let players = frame.Players
        kept.Begin frame

        let slotOf (player: RenderPlayer) =
            (if player.IsHome then 0 else SceneRoot.awayFirst) + player.VisualSlot

        let gestureOf (player: RenderPlayer) =
            match kept.Arms player.Id with
            | 0.0f -> playerGesture frame player
            | arms -> BodyGesture.KeepBall(arms, float32 frame.Ball.Radius)

        let liveBall = Some(KeptBall.Centre frame.Ball)

        if players.Length > 1 then
            Parallel.For(
                0,
                players.Length,
                fun index ->
                    let player = players[index]

                    if not player.IsSidelined then
                        let slot = slotOf player

                        let root =
                            Vector3(float32 player.Position.X, float32 player.Height, -float32 player.Position.Y)

                        if
                            not (
                                this.Pose(
                                    source,
                                    time,
                                    player.Id,
                                    slot,
                                    root,
                                    player.BodyFacing,
                                    gestureOf player,
                                    liveBall
                                )
                            )
                        then
                            Volatile.Write(&notReady, 1)
            )
            |> ignore
        else
            for index = 0 to players.Length - 1 do
                let player = players[index]

                if not player.IsSidelined then
                    let slot = slotOf player

                    let root =
                        Vector3(float32 player.Position.X, float32 player.Height, -float32 player.Position.Y)

                    if
                        not (
                            this.Pose(
                                source,
                                time,
                                player.Id,
                                slot,
                                root,
                                player.BodyFacing,
                                gestureOf player,
                                liveBall
                            )
                        )
                    then
                        notReady <- 1

        let ready = notReady = 0

        ball <-
            kept.Place(
                frame,
                fun keeper ->
                    match
                        players
                        |> Array.tryFind (fun player -> player.Id = keeper && not player.IsSidelined)
                    with
                    | Some player -> ValueSome hands[slotOf player]
                    | None -> ValueNone
            )

        // Readiness waits on the players only: an official whose plan is not yet there keeps his last pose for a
        // frame rather than holding the whole match back.
        for index = 0 to min officialActors.Length frame.Officials.Length - 1 do
            let official = frame.Officials[index]
            let root = Vector3(float32 official.Position.X, 0.0f, -float32 official.Position.Y)

            let facing = MotionInput.facing (float32 official.Facing)

            let gesture =
                if index = 0 then
                    refereeGesture frame root facing official
                else
                    BodyGesture.NoGesture

            this.Pose(
                source,
                time,
                officialActors[index],
                SceneRoot.officialPalette + index,
                root,
                official.Facing,
                gesture,
                None
            )
            |> ignore

        ready
