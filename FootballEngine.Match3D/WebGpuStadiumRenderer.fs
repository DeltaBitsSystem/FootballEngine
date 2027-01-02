#nowarn "9" "51"

namespace FootballEngine.Client.Match3D

open System
open System.IO
open System.Numerics
open Fenix.Gpu
open Fenix.Render
open Fenix.Engine.Core
open Fenix.Engine.Render.WebGPU
open FootballEngine.Client.Views.Components
open Microsoft.FSharp.NativeInterop

module private GpuFacade =
    /// The one place a GpuError becomes an exception; the viewer reports it through RenderWorker's onError.
    let unwrap (result: Result<'T, GpuError>) : 'T =
        match result with
        | Ok value -> value
        | Error error -> invalidOp (GpuError.describe error)

    let dispose (value: #IDisposable) = value.Dispose()

open GpuFacade

/// Composes the GPU core, pure scene, systems and `StadiumFrame`. Everything below this type is testable or GPU-isolated;
/// this façade only wires lifetimes and runs the frame into the host's encoder, once per presented frame. The host
/// owns the device, the window and presentation; the renderer draws into the scene target the host hands it.
[<Sealed>]
type WebGpuStadiumRenderer
    (
        gpu: GpuDevice,
        targetFormat: TextureFormat,
        initialWidth: int,
        initialHeight: int,
        assetDirectory: string,
        ?camera: ViewerCamera,
        ?exposureStops: float32
    ) =
    let startupClock = Diagnostics.Stopwatch.StartNew()
    let mutable cameraMode = defaultArg camera ViewerCamera.Broadcast

    let mutable assets =
        match ViewerAssets.load assetDirectory exposureStops with
        | Ok loaded -> loaded
        | Error message -> invalidOp message

    let character = assets.Character

    let quality =
        match
            ViewerQuality.ofTier (ViewerQualitySelection.current ())
            |> ViewerQuality.validated
        with
        | Ok selected -> selected
        // Presets are validated by tests; an invalid one must not cost the player the match view.
        | Error _ -> ViewerQuality.ultra

    let multisampleCount = uint32 quality.Samples

    let owner = new GpuOwner()
    let mutable surfaceWidth = 0u
    let mutable surfaceHeight = 0u
    let mutable resources: SceneResources option = None
    let mutable frames: FrameRenderer<StadiumFrameKey, StadiumPicture> option = None
    let mutable msaaResolve: MsaaResolvePass option = None
    let mutable temporal: TemporalUpscalePass option = None
    let mutable hdrOutput: HdrOutputPass option = None
    let mutable hud: HudOverlay option = None
    let mutable pitchControl: PitchControlPass option = None
    let prevRootTransforms = Array.create SceneRoot.count Matrix4x4.Identity
    let mutable prevViewProjection = Matrix4x4.Identity
    let mutable prevCameraPosition = Vector3.Zero
    let mutable prevCameraForward = Vector3.UnitZ
    let mutable prevMatchTime = Double.NaN
    let mutable hasPreviousFrame = false

    let mutable drsState =
        quality.DynamicResolution
        |> Option.map (fun settings -> DynamicResolution.init settings quality.RenderScale)

    let mutable systems: IViewerSystem list = []
    let mutable stadium: StadiumSystem option = None
    let mutable requestedStadium = StadiumIdentity.neutral
    let mutable requestedDress: FixtureDress option = None
    let mutable sun = assets.Sun
    let mutable lightViewProjection = assets.LightViewProjection

    let mutable carrierFace: struct (FootballEngine.PlayerId * Fenix.Core.ImageHandle) voption =
        ValueNone

    let mutable builtDress: (FixtureDress * FootballEngine.PlayerId[]) option = None
    let mutable pendingDress: DressedAthlete voption[] option = None
    let pendingBodies = Collections.Generic.Dictionary<int, AthleteVertex[]>()

    let wearers: (FootballEngine.PlayerId * FootballEngine.Domain.PlayerPhysique) option[] =
        Array.create SceneRoot.paletteSlots None

    let skeletons: FootballEngine.Client.Animation.RigBody option[] =
        Array.create SceneRoot.paletteSlots None

    let mutable athleteSystems: (AthleteSystem * int) list = []
    let boardGoals = BoardGoalTracker()
    let mutable drawnFixture: BoardFixture option = None
    let mutable drawnMoment: ScoreboardMoment voption = ValueNone
    let mutable builtStadium: StadiumIdentity option = None
    let mutable sightObstacles: SightObstacle list = []
    let mutable showGrassDetail = false
    let mutable showFps = true
    let mutable showPitchControl = false
    let mutable hudInsets = MatchHudInsets.zero
    let mutable disposed = false
    let frameRate = FrameRateMeter()
    let mutable frameIndex = 0L

    let configureSurface (width: uint32) (height: uint32) =
        surfaceWidth <- width
        surfaceHeight <- height
        unwrap (hud.Value.Resize(width, height))

    let resize (width: int) (height: int) =
        if
            width > 0
            && height > 0
            && (uint32 width <> surfaceWidth || uint32 height <> surfaceHeight)
        then
            configureSurface (uint32 width) (uint32 height)

    // Board artwork is redrawn on events (fixture, colours, score, minute), never per frame.
    let updateBoards (frame: RenderFrame) (awayPrimary: uint32) (viewing: float) =
        let config = assets.Boards

        let fixture =
            { Home = frame.HomeName
              Away = frame.AwayName
              Competition = frame.CompetitionName
              HomePrimary = requestedStadium.Primary
              HomeSecondary = requestedStadium.Secondary
              AwayPrimary = awayPrimary
              Kits =
                match requestedDress with
                | Some dress -> ValueSome(struct (dress.HomeKit, dress.AwayKit))
                | None -> ValueNone }

        if drawnFixture <> Some fixture then
            resources.Value.UploadBoardStrips(BoardArt.strips config assets.BoardTypefaces fixture)
            drawnFixture <- Some fixture
            drawnMoment <- ValueNone

        let seconds = frame.TimeSeconds
        boardGoals.Observe(seconds, viewing, frame.HomeScore, frame.AwayScore, $"{frame.HomeName}|{frame.AwayName}")
        // The scoreboard follows the perimeter, so the two never disagree about a goal.
        let ring =
            BoardSchedule.channel config 0 boardGoals.Goals viewing |> BoardSchedule.showing

        let moment =
            { HomeScore = frame.HomeScore
              AwayScore = frame.AwayScore
              Minute = int (seconds / 60.0) + 1
              GoalHome =
                if ring = BoardLayers.goalHome config then ValueSome true
                elif ring = BoardLayers.goalAway config then ValueSome false
                else ValueNone }

        if drawnMoment <> ValueSome moment then
            resources.Value.UploadScoreboard(BoardArt.scoreboard config assets.BoardTypefaces fixture moment)
            drawnMoment <- ValueSome moment

    /// The palette slot of each scene root that carries an athlete.
    let paletteOf root =
        if root < SceneRoot.playerCount then
            root
        else
            root - SceneRoot.officialFirst + SceneRoot.officialPalette

    let bodySlots =
        [| for root in 0 .. SceneRoot.count - 1 do
               if
                   root < SceneRoot.playerCount
                   || (root >= SceneRoot.officialFirst
                       && root < SceneRoot.officialFirst + SceneRoot.officialCount)
               then
                   struct (root, paletteOf root) |]

    // Asked again only when the ball changes feet or while the face is still being drawn.
    let faceOf (frame: RenderFrame) =
        match frame.Players |> Array.tryFind _.HasBall, requestedDress, carrierFace with
        | Some carrier, _, ValueSome(struct (id, face)) when carrier.Id = id -> Some face
        | Some carrier, Some dress, _ ->
            let face =
                dress.Players
                |> Map.tryFind carrier.Id
                |> Option.bind (Portraits.ofAthlete >> Portraits.tryFind)

            carrierFace <-
                match face with
                | Some face -> ValueSome(struct (carrier.Id, face))
                | None -> ValueNone

            face
        | _ -> None

    let wear (dress: FixtureDress) =
        if not (requestedDress |> Option.exists (fun worn -> obj.ReferenceEquals(worn, dress))) then
            requestedDress <- Some dress
            carrierFace <- ValueNone

            // Every man in the squads is asked for now, so the card has his face by his first touch.
            for KeyValue(_, athlete) in dress.Players do
                Portraits.tryFind (Portraits.ofAthlete athlete) |> ignore

    // The dress and the bodies follow the fixture and who stands in each slot; substitutions rebuild one man, frames
    // build nobody. The skeletons are needed before the pose and the buffers after it, so the two halves are apart.
    let dressAthletes (dress: FixtureDress) (frame: RenderFrame) =
        wear dress

        let occupancy = MatchDress.occupancy frame.Players

        let current =
            builtDress
            |> Option.exists (fun (built, slots) -> obj.ReferenceEquals(built, dress) && slots = occupancy)

        if not current then
            let slots = MatchDress.slots dress frame.Players

            let arrivals =
                bodySlots
                |> Array.choose (fun struct (root, palette) ->
                    match slots[root] with
                    | ValueSome athlete when wearers[palette] <> Some(athlete.Id, athlete.Physique) ->
                        Some(palette, athlete)
                    | _ -> None)

            let built =
                arrivals
                |> Array.Parallel.map (fun (palette, athlete) ->
                    palette,
                    athlete,
                    AthleteShape.build character.Shapes character.Surface character.Rig athlete.Id athlete.Physique)

            for palette, athlete, body in built do
                wearers[palette] <- Some(athlete.Id, athlete.Physique)
                skeletons[palette] <- Some body.Skeleton
                pendingBodies[palette] <- body.Vertices

            pendingDress <- Some slots
            builtDress <- Some(dress, occupancy)

    let uploadAthletes () =
        match pendingDress with
        | None -> ()
        | Some slots ->
            resources.Value.UploadDress(AthleteDress.pack character.Dress slots)

            for pair in pendingBodies do
                resources.Value.UploadBody(pair.Key, pair.Value)

            pendingBodies.Clear()

            let parts =
                slots
                |> Array.map (function
                    | ValueSome athlete -> AthleteDress.parts character.Dress athlete.Look
                    | ValueNone -> [||])

            for system, firstRoot in athleteSystems do
                system.SetParts(parts[firstRoot..])

            pendingDress <- None

    let sceneScratch = SceneBuilder.SceneScratch()
    let soles = GroundContact.soles character.Rig
    let hair = HairSwing.Hair character.Rig

    // The role is resolved once per sequence, so the lens stays on the same man after he loses the ball or slows down.
    let mutable reviewed: struct (string * FootballEngine.PlayerId) voption = ValueNone

    // A film lens has weight: it reaches the ball about this many seconds late instead of jerking at every touch.
    let lensLag = 0.35
    let mutable filmed: struct (float * Vector3) voption = ValueNone

    let easedBall (frame: RenderFrame) =
        let ball =
            Vector3(float32 frame.Ball.Position.X, 0.0f, -float32 frame.Ball.Position.Y)

        let place =
            match filmed with
            | ValueSome(struct (time, place)) when frame.TimeSeconds >= time && frame.TimeSeconds - time < 0.5 ->
                Vector3.Lerp(place, ball, float32 (1.0 - Math.Exp((time - frame.TimeSeconds) / lensLag)))
            // A cut, not a pan.
            | _ -> ball

        filmed <- ValueSome(struct (frame.TimeSeconds, place))
        place

    let reviewCamera (frame: RenderFrame) =
        let beside (x: float) (y: float) (camera: ViewerCameraFrame) =
            let subject = Vector3(float32 x, 0.0f, -float32 y)

            { camera with
                Position = camera.Position + subject
                Target = camera.Target + subject }

        match ViewerDiagnostics.cameraPin (), ViewerDiagnostics.subjectPin () with
        | Some camera, Some role when role.StartsWith("follow", StringComparison.Ordinal) ->
            let place = easedBall frame

            Some
                { camera with
                    Position = camera.Position + place
                    Target = camera.Target + place }
        | Some camera, Some role when role.StartsWith("watch", StringComparison.Ordinal) ->
            Some
                { camera with
                    Target = camera.Target + easedBall frame }
        | Some camera, Some role when role.StartsWith("ball", StringComparison.Ordinal) ->
            Some(beside frame.Ball.Position.X frame.Ball.Position.Y camera)
        | Some camera, Some role when frame.Players.Length > 0 ->
            let kind = role.Split(':')[0]

            let known =
                match reviewed with
                | ValueSome(struct (held, id)) when held = role -> frame.Players |> Array.tryFind (fun p -> p.Id = id)
                | _ -> None

            let player =
                known
                |> Option.defaultWith (fun () ->
                    let speed (p: RenderPlayer) =
                        Math.Sqrt(p.Velocity.X * p.Velocity.X + p.Velocity.Y * p.Velocity.Y)

                    match kind with
                    | "carrier" -> frame.Players |> Array.maxBy (fun p -> (if p.HasBall then 1 else 0), speed p)
                    | "runner" -> frame.Players |> Array.maxBy speed
                    | "walker" -> frame.Players |> Array.minBy (fun p -> abs (speed p - 1.3))
                    | "jogger" -> frame.Players |> Array.minBy (fun p -> abs (speed p - 3.0))
                    | "stander" -> frame.Players |> Array.minBy speed
                    // Each side starts with its goalkeeper in the first slot.
                    | "keeper" ->
                        frame.Players
                        |> Array.minBy (fun p ->
                            let dx = p.Position.X - frame.Ball.Position.X
                            let dy = p.Position.Y - frame.Ball.Position.Y
                            (if p.VisualSlot = 0 then 0 else 1), dx * dx + dy * dy)
                    // "#12345" is that player, as contacts.txt names him; a bare number is a shirt slot.
                    | slot ->
                        frame.Players
                        |> Array.tryFind (fun p -> string p.VisualSlot = slot || $"#{int p.Id}" = slot)
                        |> Option.defaultValue frame.Players[0])

            reviewed <- ValueSome(struct (role, player.Id))
            Some(beside player.Position.X player.Position.Y camera)
        | camera, _ -> camera

    // Composition is pure; this is the one place where a rejected frame becomes an exception for the render worker.
    let buildScene
        (frame: RenderFrame)
        (palettes: Matrix4x4[])
        (places: Vector3[])
        (ball: Vector3)
        (viewing: float)
        (sceneWidth: int)
        (sceneHeight: int)
        (jitter: System.Numerics.Vector2)
        : FootballEngine.Client.Match3D.SceneFrame =
        let struct (perimeter, fascia) =
            BoardSchedule.pack assets.Boards boardGoals.Goals viewing

        let input: SceneInput =
            { CameraMode = cameraMode
              Inspection = reviewCamera frame
              SightObstacles = sightObstacles
              Aspect = float32 surfaceWidth / float32 surfaceHeight
              PictureWidth = sceneWidth
              PictureHeight = sceneHeight
              Jitter = jitter
              TimeSeconds = viewing
              Frame = frame
              JointPalettes = palettes
              JointCount = character.JointCount
              Places = places
              Ball = ball
              Soles = soles
              Hair = hair.Offsets
              BallMeshRadius = MatchBallMesh.radius
              Sun = sun
              LightViewProjection = lightViewProjection
              BoardPerimeter = perimeter
              BoardFascia = fascia }

        match SceneBuilder.buildInto sceneScratch input with
        | Ok built ->
            hair.Advance(built.RootTransforms, palettes, character.JointCount, frame.TimeSeconds)
            built
        | Error(InvalidPalettes message) -> invalidArg "palettes" message
        | Error(InvalidFrame message) -> invalidArg "frame" message
        | Error SingularCamera -> invalidOp "The viewer camera produced a singular projection."

    // Generation is a few tens of milliseconds of CPU work, paid once per ground rather than per frame.
    let ensureStadium () =
        let wanted =
            match ViewerDiagnostics.stadiumPin () with
            | Some plan -> { requestedStadium with Plan = plan }
            | None -> requestedStadium

        if builtStadium <> Some wanted then
            match stadium with
            | None -> ()
            | Some system ->
                let started = Diagnostics.Stopwatch.GetTimestamp()

                let built =
                    match StadiumPrefetch.tryGet wanted with
                    | Some prefetched -> prefetched.GetAwaiter().GetResult()
                    | None -> StadiumGeometry.build assets.Kit wanted

                match built with
                | Error message -> invalidOp message
                | Ok build ->
                    unwrap (system.Rebuild build)
                    builtStadium <- Some wanted
                    sightObstacles <- StadiumLayout.sightObstacles build.Layout
                    // The cached sun shadow still holds the previous ground.
                    resources |> Option.iter _.InvalidateLight()

                    Diagnostics.Trace.WriteLine(
                        $"Stadium generated: {build.SeatCount} seats, {build.Clusters.Length} clusters, "
                        + $"{build.Indices.Length / 3} stand triangles in "
                        + $"{Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms"
                    )

    let mutable place: FootballEngine.Client.Audio.SoundPlace =
        { Eye = Vector3.Zero
          Right = Vector2.UnitX }

    /// The scene is x along the pitch, y up and z against the pitch's y; sound is heard in pitch metres.
    let listenFrom (camera: CameraState) =
        let edge x =
            let point = Vector4.Transform(Vector4(x, 0.0f, 0.5f, 1.0f), camera.Inverse)
            Vector2(point.X, -point.Z) / point.W

        place <-
            { Eye = Vector3(camera.Position.X, -camera.Position.Z, camera.Position.Y)
              Right = Vector2.Normalize(edge 1.0f - edge -1.0f) }

    let uploadScene
        (scene: FootballEngine.Client.Match3D.SceneFrame)
        (matchTime: float)
        (jitter: System.Numerics.Vector2)
        (sceneWidth: int)
        (sceneHeight: int)
        (width: int)
        (height: int)
        =
        // Blade detail is a per-frame decision, so the grass pass follows the same camera that was just packed.
        showGrassDetail <- scene.ShowGrassDetail
        let camera = scene.Camera
        listenFrom camera
        hdrOutput.Value.SetProjection(camera.NearPlane, camera.FarPlane, camera.FieldOfView, camera.Aspect)

        let isCut =
            not hasPreviousFrame
            || Double.IsNaN prevMatchTime
            || abs (matchTime - prevMatchTime) > 0.5
            || TemporalJitter.isCameraCut prevCameraPosition camera.Position prevCameraForward camera.Forward 3.0f 0.7f

        if isCut then
            if quality.TemporalUpscaling then
                temporal.Value.Reset()

            prevViewProjection <- camera.ViewProjection
            Array.Copy(scene.RootTransforms, prevRootTransforms, SceneRoot.count)

        resources.Value.Upload(scene, prevViewProjection, prevRootTransforms)

        if quality.TemporalUpscaling then
            temporal.Value.PrepareFrame(
                camera.ViewProjection,
                camera.Inverse,
                jitter,
                sceneWidth,
                sceneHeight,
                max width sceneWidth,
                max height sceneHeight,
                camera.NearPlane,
                camera.FarPlane
            )

        prevViewProjection <- camera.ViewProjection
        prevCameraPosition <- camera.Position
        prevCameraForward <- camera.Forward
        prevMatchTime <- matchTime
        Array.Copy(scene.RootTransforms, prevRootTransforms, SceneRoot.count)
        hasPreviousFrame <- true

        for system in systems do
            system.Update scene

    let drawScratch = ResizeArray<Draw<GpuMesh>>(2048)

    let draws () =
        drawScratch.Clear()

        for system in systems do
            system.Collect drawScratch

        drawScratch


    let releaseResources () =
        if not disposed then
            disposed <- true
            // Owned in creation order and released in reverse, so the pipeline cache outlives every user and the
            // context outlives the cache.
            (owner :> IDisposable).Dispose()

    let initialize () =
        if not (Directory.Exists assetDirectory) then
            invalidOp $"The match viewer asset folder was not found: {assetDirectory}"

        let cache = owner.Own(new RenderPipelineCache())
        let capabilities = gpu.Capabilities

        let has feature =
            List.contains feature capabilities.Features

        ViewerDiagnostics.publishAdapter
            { AdapterName = capabilities.AdapterName
              Backend = capabilities.Backend
              TimestampQuery = capabilities.Timestamps
              TextureCompressionBC = has "TextureCompressionBC"
              IndirectFirstInstance = has "IndirectFirstInstance"
              Float32Filterable = has "Float32Filterable"
              TimestampPeriodNs =
                (if capabilities.Timestamps then
                     Some(float gpu.TimestampPeriod)
                 else
                     None) }

        let width = uint32 (max 1 initialWidth)
        let height = uint32 (max 1 initialHeight)
        surfaceWidth <- width
        surfaceHeight <- height

        match HdrLighting.validate assets.Lighting with
        | Error error -> invalidArg (nameof assets.Lighting) error
        | Ok _ -> ()

        // The HUD blends in linear light over the graded image, which only an sRGB surface encodes correctly.
        if not (TextureFormats.isSrgb targetFormat) then
            invalidArg (nameof targetFormat) "HDR presentation requires an sRGB surface for linear-light HUD blending."

        msaaResolve <- Some(owner.Own(new MsaaResolvePass(gpu)))
        temporal <- Some(owner.Own(new TemporalUpscalePass(gpu)))

        hdrOutput <-
            Some(owner.Own(new HdrOutputPass(gpu, targetFormat, BroadcastOutput.settings assets.Lighting quality)))

        let depthFormat = ReversedDepth.format

        let inputs: SceneResourceInputs =
            { Environment = assets.Environment
              Turf = assets.Turf
              Character = character
              KitTextures = assets.KitTextures
              BoardLayerCount = BoardLayers.count assets.Boards
              Shadow = assets.Shadow
              Samples = multisampleCount
              HasVelocity = quality.TemporalUpscaling
              DepthFormat = depthFormat }

        resources <- Some(owner.Own(unwrap (SceneResources.Create(gpu, cache, inputs))))
        // The pixels now live on the GPU; holding the CPU copy would keep ~110 MB alive for the whole match.
        assets <- { assets with KitTextures = [||] }

        hud <- Some(owner.Own(unwrap (HudOverlay.Create(gpu, cache, targetFormat))))
        unwrap (hud.Value.Resize(width, height))

        pitchControl <-
            Some(
                owner.Own(
                    unwrap (
                        PitchControlPass.Create(gpu, cache, depthFormat, multisampleCount, quality.TemporalUpscaling)
                    )
                )
            )

        let parts: StadiumFrameParts =
            { Scene = resources.Value
              MsaaResolve = msaaResolve.Value
              Temporal = temporal.Value
              Output = hdrOutput.Value
              Hud = hud.Value
              PitchControl = pitchControl.Value
              TargetFormat = targetFormat }

        frames <- Some(owner.Own(new FrameRenderer<_, _>(gpu, StadiumFrame.describe parts)))

        let stadiumSystem =
            owner.Own(unwrap (StadiumSystem.Create(gpu, assets.Kit, resources.Value.KitInstances)))

        // The ground is generated on the first Render, after the control has named the home club; building the
        // neutral one here would cost a discarded generation at every match start.
        stadium <- Some stadiumSystem

        let goalNetSystem =
            match unwrap (GoalNetSystem.Create(gpu, assets.Kit)) with
            | Some system -> [ owner.Own system :> IViewerSystem ]
            | None -> []

        let players = owner.Own(unwrap (ViewerSystems.players gpu character))
        let officials = owner.Own(unwrap (ViewerSystems.officials gpu character))
        athleteSystems <- [ players, 0; officials, SceneRoot.officialFirst ]
        // New systems wear no parts and new buffers hold the base body; the next frame dresses and builds everybody.
        builtDress <- None
        Array.fill wearers 0 wearers.Length None

        // Order is submission order, from what hides the most to what is hidden: a pixel already covered is never lit.
        systems <-
            [ players :> IViewerSystem
              officials :> IViewerSystem
              owner.Own(unwrap (ViewerSystems.ball gpu))
              stadiumSystem :> IViewerSystem ]
            @ goalNetSystem
            @ [ owner.Own(unwrap (ViewerSystems.carrierMarker gpu)) ]

        Diagnostics.Trace.WriteLine(
            $"WebGPU stadium ready: {targetFormat} scene target, {multisampleCount}x MSAA, {(draws ()).Count} draws."
        )

        Diagnostics.Trace.WriteLine($"Viewer startup ready: {startupClock.Elapsed.TotalMilliseconds:F1} ms")

    do
        try
            initialize ()
        with _ ->
            releaseResources ()
            reraise ()

    member _.CharacterRig = character.Rig
    member _.MotionDatabase = assets.Motion
    member _.HudUploadBytes = hud |> Option.map _.UploadBytes |> Option.defaultValue 0L

    // Diagnostics can time completed work without making production rendering wait for the GPU every frame.
    member _.WaitForGpu() =
        if not disposed then
            gpu.Poll(true)

    /// Encodes one frame into the host's encoder and target; the host submits and presents. Returns whether the
    /// frame was encoded.
    member _.Render
        (
            encoder: GpuEncoder,
            target: GpuTextureView,
            width: int,
            height: int,
            /// The fixture's kits and looks. Required, because players nobody dressed are drawn as black figures.
            dress: FixtureDress,
            frame: RenderFrame,
            palettes: Matrix4x4[],
            /// Where each body stands and the centre of the ball, as the poses left them.
            places: Vector3[],
            ball: Vector3,
            stats: MatchHudStats,
            reading: PlayReadingView option
        ) =
        let mutable presented = false

        if not disposed && width > 0 && height > 0 then
            let frameStarted = Diagnostics.Stopwatch.GetTimestamp()
            resize width height
            ensureStadium ()
            // Wind and boards run on the viewer's clock, which captures pin.
            let viewing =
                ViewerDiagnostics.windPin ()
                |> Option.defaultWith (fun () -> startupClock.Elapsed.TotalSeconds)

            let pinned =
                ViewerDiagnostics.cameraPin().IsSome || ViewerDiagnostics.windPin().IsSome

            let frames = frames.Value

            let renderScale =
                if pinned then
                    quality.RenderScale
                else
                    match quality.DynamicResolution, drsState with
                    | Some settings, Some state ->
                        let next = DynamicResolution.step settings frames.GpuMs state
                        drsState <- Some next
                        next.Scale
                    | _ -> quality.RenderScale

            let struct (sceneWidth, sceneHeight) =
                ViewerQuality.sceneSizeFor renderScale width height

            let jitter =
                if quality.TemporalUpscaling then
                    temporal.Value.NextJitter()
                else
                    System.Numerics.Vector2.Zero

            let sceneStarted = Diagnostics.Stopwatch.GetTimestamp()
            updateBoards frame (MatchDress.packed stats.AwayKit.Primary) viewing
            dressAthletes dress frame
            uploadAthletes ()

            let scene =
                buildScene frame palettes places ball viewing sceneWidth sceneHeight jitter

            uploadScene scene frame.TimeSeconds jitter sceneWidth sceneHeight width height

            let sceneUploadMs =
                Diagnostics.Stopwatch.GetElapsedTime(sceneStarted).TotalMilliseconds

            let overlay =
                reading
                |> Option.map (fun view ->
                    fun canvas ->
                        PlayReadingOverlay.draw canvas width height frame stats view scene.Camera.ViewProjection)

            let performance =
                if showFps || ViewerDiagnostics.profilingHud () then
                    frameRate.Reading
                else
                    None

            let face = faceOf frame

            if showPitchControl then
                pitchControl.Value.Update(frame, scene.Camera.JitteredViewProjection, stats.HomeColor, stats.AwayColor)

            frames.Run(
                encoder,
                { Width = width
                  Height = height
                  SceneWidth = sceneWidth
                  SceneHeight = sceneHeight
                  Samples = int multisampleCount
                  Temporal = quality.TemporalUpscaling
                  PitchControl = showPitchControl
                  Hud = ViewerDiagnostics.cameraPin().IsNone
                  Output = hdrOutput.Value.Shape },
                target,
                { Draws = draws ()
                  GrassDetail = showGrassDetail
                  Raining = sun.Rain > 0.0f
                  UpdateHud =
                    fun encoder -> hud.Value.Update(encoder, frame, stats, performance, face, overlay, hudInsets) }
            )

            // GPU times are read back asynchronously, so they describe a frame two or three presents ago.
            let passTimings =
                Array.init (frames.Stages.Count + 1) (fun index ->
                    if index = 0 then
                        { Name = "upload"
                          GpuMs = None
                          CpuMs = sceneUploadMs }
                    else
                        let stage = frames.Stages[index - 1]

                        { Name = stage.Name
                          GpuMs = ValueOption.toOption stage.GpuMs
                          CpuMs = stage.CpuMs })

            gpu.Poll(false)

            let cpuFrameMs =
                Diagnostics.Stopwatch.GetElapsedTime(frameStarted).TotalMilliseconds

            presented <- true

            match frameRate.Presented startupClock.Elapsed.TotalMilliseconds with
            | Some interval ->
                ViewerDiagnostics.record
                    { FrameIndex = frameIndex
                      Width = int surfaceWidth
                      Height = int surfaceHeight
                      FrameIntervalMs = interval
                      CpuFrameMs = cpuFrameMs
                      GpuTotalMs = ValueOption.toOption frames.GpuMs
                      Passes = passTimings }
            | None ->
                Diagnostics.Trace.WriteLine(
                    $"Presented the first live FootballEngine stadium frame after {startupClock.Elapsed.TotalMilliseconds:F1} ms."
                )

            frameIndex <- frameIndex + 1L

        presented

    member _.SetCamera(mode: ViewerCamera) = cameraMode <- mode
    member _.SetShowFps(enabled: bool) = showFps <- enabled
    member _.SetShowPitchControl(enabled: bool) = showPitchControl <- enabled
    member _.SetHudInsets(insets: MatchHudInsets) = hudInsets <- insets
    /// Where the last frame was seen from.
    member _.SoundPlace = place

    /// Takes effect on the next rendered frame; an unchanged identity costs nothing.
    member _.SetStadium(identity: StadiumIdentity) = requestedStadium <- identity

    /// The hour and the weather of the match.
    member _.SetSky(environment: FootballEngine.Core.Match.MatchEnvironment) =
        let wanted = MatchSky.ofEnvironment assets.Sun environment

        if wanted <> sun then
            // The stands' shadow map was drawn from where the light stood before.
            if wanted.Direction <> sun.Direction then
                resources |> Option.iter _.InvalidateLight()

            sun <- wanted
            lightViewProjection <- DirectionalShadow.viewProjection assets.Shadow wanted.Direction

    member _.Dress = character.Dress

    /// Builds the bodies of whoever just came on and gives the pose evaluator everybody's skeletons, before it poses them.
    member _.Embody(dress: FixtureDress, frame: RenderFrame, bodies: FootballEngine.Client.Animation.RigBody option[]) =
        dressAthletes dress frame
        Array.blit skeletons 0 bodies 0 skeletons.Length

    interface IDisposable with
        member _.Dispose() = releaseResources ()
