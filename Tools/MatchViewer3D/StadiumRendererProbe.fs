namespace FootballEngine.MatchViewer3D.Probe

open FootballEngine
open FootballEngine.Domain

open System
open Fenix.Gpu
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Elmish
open Fenix.Desktop
open FootballEngine.Client.Match3D
open FootballEngine.Client.Views.Components
open FootballEngine.Client.Animation
open FootballEngine.Core.Match

[<Sealed>]
type private ProbeScene(gpu: GpuDevice, assetDirectory: string) =
    let mutable renderer: WebGpuStadiumRenderer option = None
    let mutable failure: exn option = None
    let mutable time = 0.0

    let secondHalf =
        Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_SECOND_HALF") = "1"

    let cameraScenario =
        Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_CAMERA_SCENE")

    let isolatedMotion = cameraScenario = "motion"

    let motionPace =
        match Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_GAIT") with
        | "run" -> 2.25
        // A 4 m/s jog, where the authored jog cycles play.
        | "jog" -> 4.0 / 2.4
        // Core's top speed, 8.5 m/s, over the scene's 2.4 m/s cruise.
        | "sprint" -> 8.5 / 2.4
        | _ -> 1.0

    let curvedMotion =
        Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_CURVE") = "1"

    let motionAxis =
        match Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_AXIS") with
        | "front" -> -Math.PI * 0.5
        | _ -> 0.0

    let fixedPose =
        Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_FIXED_POSE") = "1"

    let contactFoot = Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_CONTACT")

    let contactPhase =
        Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_CONTACT_PHASE")

    let capturePath = Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_CAPTURE")
    let sequencePath = Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_SEQUENCE")
    let measure = Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_MEASURE") = "1"

    let waitForGpu =
        measure
        && Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_WAIT_GPU") <> "0"

    let captureFrame =
        match Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_CAPTURE_FRAME") with
        | null -> 120
        | value -> Int32.Parse value

    let exerciseResize =
        Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_RESIZE") = "1"

    let frameLimit =
        match Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_FRAMES") with
        | null -> 0
        | value -> Int32.Parse value

    let timings = Collections.Generic.List<float>()
    let submissions = Collections.Generic.List<float>()
    let allocations = Collections.Generic.List<int64>()
    let uploads = Collections.Generic.List<int64>()
    let intervals = Collections.Generic.List<float>()
    let mutable previousStarted = 0L
    let mutable renderedFrames = 0

    // Explicit diagnostic pacing reproduces the baseline; normal runs use the display clock.
    let diagnosticInterval =
        match Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_INTERVAL_MS") with
        | null -> None
        | value -> Some(TimeSpan.FromMilliseconds(Double.Parse(value, Globalization.CultureInfo.InvariantCulture)))

    let players =
        let home =
            [| for row, count in [| 0, 1; 1, 4; 2, 3; 3, 3 |] do
                   for index = 0 to count - 1 do
                       let x = -46.0 + float row * 14.0
                       let y = (float index - float (count - 1) / 2.0) * 13.0

                       yield
                           { Id = PlayerId(row * 4 + index + 1)
                             Position = { X = x; Y = y }
                             Velocity = Vector2.zero
                             Acceleration = Vector2.zero
                             BodyFacing = 0.0
                             AngularVelocity = 0.0
                             TravelDistance = 0.0
                             Height = 0.0
                             VelocityZ = 0.0
                             State = Idle
                             VisualSlot = index
                             ShortName = "HOME"
                             Condition = 90
                             IsHome = true
                             HasBall = false
                             IsSidelined = false
                             RestartRole = RestartRoleVisual.NoRestartRole } |]

        let away =
            [| for row, count in [| 0, 1; 1, 4; 2, 3; 3, 3 |] do
                   for index = 0 to count - 1 do
                       let x = 46.0 - float row * 14.0
                       let y = (float index - float (count - 1) / 2.0) * 13.0

                       yield
                           { Id = PlayerId(100 + row * 4 + index + 1)
                             Position = { X = x; Y = y }
                             Velocity = Vector2.zero
                             Acceleration = Vector2.zero
                             BodyFacing = 0.0
                             AngularVelocity = 0.0
                             TravelDistance = 0.0
                             Height = 0.0
                             VelocityZ = 0.0
                             State = Idle
                             VisualSlot = index
                             ShortName = "AWAY"
                             Condition = 90
                             IsHome = false
                             HasBall = false
                             IsSidelined = false
                             RestartRole = RestartRoleVisual.NoRestartRole } |]

        Array.append home away
        |> Array.mapi (fun index player ->
            { player with
                Position =
                    if isolatedMotion && index <> 9 then
                        { X = -40.0 + float (index % 6) * 9.0
                          Y = if index < 11 then -25.0 else 25.0 }
                    elif index = 9 then
                        match cameraScenario with
                        | "left-goal" -> { X = -44.0; Y = 0.0 }
                        | "right-goal" -> { X = 44.0; Y = 0.0 }
                        | "near-touchline" -> { X = 16.0; Y = -30.0 }
                        | "far-touchline" -> { X = 16.0; Y = 30.0 }
                        | "midfield" -> Vector2.zero
                        | "motion" -> Vector2.zero
                        | _ -> { player.Position with X = 16.0 }
                    else
                        player.Position
                VisualSlot = index % 11
                IsHome = index < 11
                HasBall = index = 9
                ShortName = if index = 9 then "ENZO FERNANDEZ" else player.ShortName
                Condition = if index = 9 then 78 else player.Condition })

    let samplePlayers at =
        players
        |> Array.mapi (fun index player ->
            let t = max 0.0 (at - float index * 0.04)
            let ramp = Math.Clamp(t - 1.0, 0.0, 2.0)
            let cruise = Math.Clamp(t - 3.0, 0.0, 3.0)
            let brake = Math.Clamp(t - 6.0, 0.0, 2.0)
            let pace = if isolatedMotion then 3.0 else 1.0

            let distance =
                pace * (0.4 * ramp * ramp + 1.6 * cruise + 1.6 * brake - 0.4 * brake * brake)

            let speed =
                if t < 3.0 then pace * 0.8 * ramp
                elif t < 6.0 then pace * 1.6
                elif t < 8.0 then pace * (1.6 - 0.8 * brake)
                else 0.0

            let pivot = Math.Clamp((t - 9.0) / 1.2, 0.0, 1.0)
            let sign = if player.IsHome then 1.0 else -1.0

            if isolatedMotion && index = 9 then
                let ramp = Math.Clamp(at - 0.75, 0.0, 1.0)
                let cruise = Math.Clamp(at - 1.75, 0.0, 1.0)
                let brake = Math.Clamp(at - 2.75, 0.0, 0.75)

                let distance =
                    motionPace
                    * (1.2 * ramp * ramp + 2.4 * cruise + 2.4 * brake - 1.6 * brake * brake)

                let unscaledSpeed =
                    if at < 1.75 then 2.4 * ramp
                    elif at < 2.75 then 2.4
                    elif at < 3.5 then 2.4 - 3.2 * brake
                    else 0.0

                let speed = motionPace * unscaledSpeed
                let curvature = if curvedMotion then 0.12 else 0.0
                let travelAngle = motionAxis + curvature * distance

                let position =
                    if curvedMotion then
                        Vector2.create
                            ((sin travelAngle - sin motionAxis) / curvature)
                            ((cos motionAxis - cos travelAngle) / curvature)
                    else
                        Vector2.create (cos motionAxis * distance) (sin motionAxis * distance)

                let turn = Math.Clamp(at - 4.1, 0.0, 1.0)
                let angle = travelAngle + turn * turn * (3.0 - 2.0 * turn) * Math.PI * 0.5

                let angular =
                    curvature * speed
                    + (if turn > 0.0 && turn < 1.0 then
                           6.0 * turn * (1.0 - turn) * Math.PI * 0.5
                       else
                           0.0)

                { player with
                    Position = position
                    Velocity = Vector2.create (cos travelAngle * speed) (sin travelAngle * speed)
                    BodyFacing = angle
                    AngularVelocity = angular
                    TravelDistance = distance
                    State = if speed > 0.05 then Walking else Idle }
            else
                { player with
                    Position =
                        { player.Position with
                            X = player.Position.X + sign * distance }
                    Velocity = Vector2.create (sign * speed) 0.0
                    BodyFacing =
                        (if player.IsHome then 0.0 else Math.PI)
                        + pivot * pivot * (3.0 - 2.0 * pivot) * Math.PI * 0.5
                    AngularVelocity =
                        if pivot > 0.0 && pivot < 1.0 then
                            (6.0 * pivot * (1.0 - pivot) / 1.2) * Math.PI * 0.5
                        else
                            0.0
                    TravelDistance = distance
                    State = if speed > 0.05 then Walking else Idle })

    let isolatedBall at =
        let commitCarrier = samplePlayers 3.5 |> Array.find _.HasBall
        let cx, cy = cos commitCarrier.BodyFacing, sin commitCarrier.BodyFacing
        let lateral = if contactFoot = "left" then 0.10 else -0.10
        let travel = if at < 3.5 then 3.5 - at else 3.0 * (at - 3.5)

        Vector2.create
            (commitCarrier.Position.X + cx * (0.31 + travel) - cy * lateral)
            (commitCarrier.Position.Y + cy * (0.31 + travel) + cx * lateral)

    let motionConfig = AnimationConfig.defaultConfig

    let motionRuntime =
        MotionRuntime(
            motionConfig,
            { PlannerVersion = MotionIdentity.plannerVersion
              ConfigHash = "probe-v1"
              RigHash = "probe-rig"
              ProfileHash = "probe-profile"
              TrackId = 1UL }
        )

    let evaluator =
        lazy
            (let path =
                IO.Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer", "player.glb")

             match CharacterAsset.load path with
             | Ok character ->
                 let database =
                     IO.Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer", "motion-db.bin")

                 match
                     MotionDatabase.load database
                     |> Result.mapError string
                     |> Result.bind (fun db ->
                         MotionMatcher.Create(db, character.Rig, motionConfig, MatchingConfig.defaultConfig))
                 with
                 | Ok matcher -> MotionPaletteEvaluator(character.Rig, motionConfig, matcher)
                 | Error message -> invalidOp message
             | Error message -> invalidOp message)

    let baseTime = (if secondHalf then 73.0 else 37.0) * 60.0 + 24.0

    let preparePalette (frame: RenderFrame) =
        let motionTime =
            MotionTime.ofTicks ((frame.TimeSeconds - baseTime) / float motionConfig.TickSeconds)

        let target = motionTime.Tick

        let first =
            if motionRuntime.Frontier < 0 then
                0
            else
                motionRuntime.Frontier + 1

        for tick = first to target do
            let roots =
                samplePlayers (float tick * float motionConfig.TickSeconds)
                |> Array.map (fun player ->
                    let ball =
                        if isolatedMotion && (contactFoot = "left" || contactFoot = "right") then
                            isolatedBall (float tick * float motionConfig.TickSeconds)
                        else
                            frame.Ball.Position

                    { Actor = player.Id
                      Generation = 1
                      Position =
                        System.Numerics.Vector3(
                            float32 player.Position.X,
                            float32 player.Position.Y,
                            float32 player.Height
                        )
                      Velocity =
                        System.Numerics.Vector3(
                            float32 player.Velocity.X,
                            float32 player.Velocity.Y,
                            float32 player.VelocityZ
                        )
                      Facing = float32 player.BodyFacing
                      AngularVelocity = float32 player.AngularVelocity
                      Condition = float32 player.Condition / 100.0f
                      GaitPhase = 0.0f
                      Guard = GuardStance.Relaxed
                      AttentionTarget =
                        ValueSome(
                            System.Numerics.Vector3(
                                float32 ball.X,
                                float32 ball.Y,
                                float32 (frame.Ball.Height + frame.Ball.Radius)
                            )
                        )
                      Morphology = PhysicalMorphology.standard
                      Active = true })

            let evidence =
                if
                    isolatedMotion
                    && (contactFoot = "left" || contactFoot = "right")
                    && (tick = 112 || tick = 139)
                then
                    let carrier =
                        samplePlayers (140.0 * float motionConfig.TickSeconds) |> Array.find _.HasBall

                    let dx, dy = cos carrier.BodyFacing, sin carrier.BodyFacing
                    let lateral = if contactFoot = "left" then 0.10 else -0.10

                    let point =
                        System.Numerics.Vector3(
                            float32 (carrier.Position.X + dx * 0.20 - dy * lateral),
                            float32 (carrier.Position.Y + dy * 0.20 + dx * lateral),
                            0.07f
                        )

                    [| { Sequence = if tick = 112 then 1UL else 2UL
                         TaskId = 1UL
                         Actor = carrier.Id
                         Generation = 1
                         Family = MotionFamily.FootStrike
                         Effector =
                           if contactFoot = "left" then
                               MotionEffector.LeftFoot
                           else
                               MotionEffector.RightFoot
                         Surface = TouchSurface.Inside
                         Phase =
                           if tick = 112 then
                               MotionEvidencePhase.Prepared
                           else
                               MotionEvidencePhase.Confirmed
                         OccurredAt = tick * 1<subtick>
                         AvailableAt = tick * 1<subtick>
                         StartedAt = 112<subtick>
                         CommitAt = 140<subtick>
                         EndsAt = 152<subtick>
                         PredictedPoint = point
                         ConfirmedPoint = if tick = 139 then ValueSome point else ValueNone
                         BallCenter = point + System.Numerics.Vector3(float32 dx * 0.11f, float32 dy * 0.11f, 0.04f)
                         IncomingVelocity = ValueNone
                         OutgoingVelocity = ValueNone } |]
                else
                    [||]

            match
                motionRuntime.Ingest
                    { Tick = tick * 1<subtick>
                      Roots = roots
                      Evidence = evidence }
            with
            | Ok() -> ()
            | Error error -> invalidOp (sprintf "%A" error)

        evaluator.Value.Evaluate(motionRuntime, frame, motionTime) |> ignore
        evaluator.Value.Palettes

    let frame () =
        time <- if fixedPose then 2.0 else time + 1.0 / 30.0
        let movingPlayers = samplePlayers time

        let carrier = movingPlayers |> Array.find _.HasBall
        let timeSeconds = (if secondHalf then 73.0 else 37.0) * 60.0 + 24.0 + time
        let contact = contactFoot = "left" || contactFoot = "right"
        let dx, dy = cos carrier.BodyFacing, sin carrier.BodyFacing
        let lateral = if contactFoot = "left" then 0.10 else -0.10

        let ballPosition =
            if contact && isolatedMotion then
                isolatedBall time
            elif contact then
                Vector2.create
                    (carrier.Position.X + dx * 0.32 - dy * lateral)
                    (carrier.Position.Y + dy * 0.32 + dx * lateral)
            else
                { carrier.Position with
                    X = carrier.Position.X + 0.7 }

        let motion: FootballEngine.Core.Match.FootMotion option =
            if not contact then
                None
            else
                let phaseOffset =
                    if contactPhase = "prepare" then 3
                    elif contactPhase = "recover" then -5
                    else 0

                let tick =
                    if isolatedMotion then
                        int (round ((baseTime + 3.5) * 40.0))
                    else
                        int (round (timeSeconds * 40.0)) + phaseOffset

                Some
                    { Actor = carrier.Id
                      Foot =
                        if contactFoot = "left" then
                            FootballEngine.Core.Match.ContactFoot.Left
                        else
                            FootballEngine.Core.Match.ContactFoot.Right
                      Kind = FootballEngine.Core.Match.FootTouchKind.Kick FootballEngine.Core.Match.StrikeKind.Pass
                      Surface = FootballEngine.Core.Match.StrikeSurface.Inside
                      StartedAt = (tick - 6) * 1<FootballEngine.Core.Match.subtick>
                      ContactAt = tick * 1<FootballEngine.Core.Match.subtick>
                      EndsAt = (tick + 12) * 1<FootballEngine.Core.Match.subtick>
                      Point =
                        { X = (ballPosition.X - dx * 0.11) * 1.0<FootballEngine.Core.Match.meter>
                          Y = (ballPosition.Y - dy * 0.11) * 1.0<FootballEngine.Core.Match.meter>
                          Z = 0.11<FootballEngine.Core.Match.meter> }
                      BallCenter =
                        { X = ballPosition.X * 1.0<FootballEngine.Core.Match.meter>
                          Y = ballPosition.Y * 1.0<FootballEngine.Core.Match.meter>
                          Z = 0.11<FootballEngine.Core.Match.meter> } }

        { Players = movingPlayers
          Ball =
            { Position = ballPosition
              Velocity =
                if contact && isolatedMotion then
                    let speed = if time < 3.5 then -1.0 else 3.0
                    Vector2.create (cos motionAxis * speed) (sin motionAxis * speed)
                else
                    { X = 0.0; Y = 0.0 }
              VelocityZ = 0.0
              Orientation = System.Numerics.Quaternion.Identity
              AngularVelocity = System.Numerics.Vector3.Zero
              Radius = 0.11
              FootMotion = motion
              Held = false
              Height = 0.0 }
          Officials = [||]
          TimeSeconds = timeSeconds
          HomeScore = 1
          AwayScore = 0
          AttackingClubId = None
          Momentum = 0.0
          Situation = MatchSituation.Live
          Goal = ValueNone
          Restart = ValueNone
          HomeName = "Atlético Núñez"
          AwayName = "Puerto del Sur"
          CompetitionName = Some "LIGA PROFESIONAL" }

    let camera =
        match Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_VIEW") with
        | null
        | "broadcast" -> ViewerCamera.Broadcast
        | "tactical" -> ViewerCamera.Tactical
        | "behind-goal" -> ViewerCamera.BehindGoal
        | "touchline" -> ViewerCamera.Touchline
        | "close-up" -> ViewerCamera.CloseUp
        | value -> invalidArg "MATCHVIEWER_PROBE_VIEW" $"Unknown viewer camera: {value}"

    let exposure =
        match Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_EXPOSURE_STOPS") with
        | null -> None
        | value -> Some(Single.Parse(value, Globalization.CultureInfo.InvariantCulture))

    // The scene texture is sRGB, as in the game: the HDR output pass writes linear light.
    let targetFormat = TextureFormat.RGBA8UnormSrgb

    let rendererFor width height =
        match renderer with
        | Some active -> active
        | None ->
            let active =
                new WebGpuStadiumRenderer(
                    gpu,
                    targetFormat,
                    width,
                    height,
                    assetDirectory,
                    camera = camera,
                    ?exposureStops = exposure
                )

            renderer <- Some active
            active

    let homeKit = ClubIdentity.generatedKit "Atlético Núñez"
    let awayKit = ClubIdentity.generatedKit "Puerto del Sur"
    let mutable worn: FixtureDress option = None

    let dressOf (active: WebGpuStadiumRenderer) =
        match worn with
        | Some dress -> dress
        | None ->
            let side isHome : FootballEngine.LiveMatch.MatchPlayerIdentity[] =
                players
                |> Array.filter (fun player -> player.IsHome = isHome)
                |> Array.mapi (fun index player ->
                    { Id = player.Id
                      Name = player.ShortName
                      IsGoalkeeper = (index = 0)
                      Physique =
                        { HeightCm = 180
                          WeightKg = 75
                          Strength = 11
                          Age = 25 }
                      Look = PlayerLook.derive LookProfile.neutral player.Id })

            let dress =
                MatchDress.ofSides active.Dress 1 (homeKit, side true) (awayKit, side false)

            worn <- Some dress
            dress

    let render (scene: Fenix.Gpu.SceneFrame) =
        let active = rendererFor scene.Width scene.Height
        let started = Diagnostics.Stopwatch.GetTimestamp()
        let allocated = GC.GetAllocatedBytesForCurrentThread()
        let uploaded = active.HudUploadBytes
        let frame = frame ()

        let presented =
            active.Render(
                scene.Encoder,
                scene.Target.View,
                scene.Width,
                scene.Height,
                dressOf active,
                frame,
                preparePalette frame,
                evaluator.Value.Places,
                evaluator.Value.Ball,
                { HomeShortName = "RIV"
                  AwayShortName = "BOC"
                  Period =
                    if secondHalf then
                        FootballEngine.LiveMatch.MatchPeriod.SecondHalf
                    else
                        FootballEngine.LiveMatch.MatchPeriod.FirstHalf
                  HomeColor = 0xD71920u
                  AwayColor = 0x00529Fu
                  HomeKit = homeKit
                  AwayKit = awayKit
                  Clock =
                    FootballEngine.LiveMatch.BroadcastClock.Regulation(
                        int (frame.TimeSeconds / 60.0),
                        int frame.TimeSeconds % 60
                    ) },
                None
            )

        if not presented then
            invalidOp "The probe could not encode its frame."

        let submission = Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds

        if waitForGpu then
            active.WaitForGpu()

        renderedFrames <- renderedFrames + 1

        if measure && renderedFrames > 15 then
            timings.Add(Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds)
            submissions.Add submission
            allocations.Add(GC.GetAllocatedBytesForCurrentThread() - allocated)
            uploads.Add(active.HudUploadBytes - uploaded)

            if previousStarted > 0L then
                intervals.Add(Diagnostics.Stopwatch.GetElapsedTime(previousStarted, started).TotalMilliseconds)

        previousStarted <- started
        diagnosticInterval |> Option.iter Threading.Thread.Sleep

    member _.RenderedFrames = renderedFrames
    member _.Failure = failure
    member _.CapturePath = capturePath
    member _.CaptureFrame = captureFrame
    member _.SequencePath = sequencePath
    member _.ExerciseResize = exerciseResize
    member _.FrameLimit = frameLimit

    member _.Report() =
        if timings.Count > 0 then
            let sorted = timings |> Seq.sort |> Seq.toArray
            let median = sorted[sorted.Length / 2]
            let p95 = sorted[min (sorted.Length - 1) (int (float sorted.Length * 0.95))]

            let measurement =
                if waitForGpu then
                    "completed CPU+GPU-wait"
                else
                    "submission/backpressure (no GPU wait)"

            Console.Error.WriteLine(
                $"HDR {measurement} measurement n={sorted.Length}, medianMs={median:F3}, p95Ms={p95:F3}; not GPU timestamps"
            )

            let cpu = submissions |> Seq.sort |> Seq.toArray
            let cpuP95 = cpu[min (cpu.Length - 1) (int (float cpu.Length * 0.95))]
            let meanAllocation = allocations |> Seq.averageBy float
            let meanUpload = uploads |> Seq.averageBy float

            let fps =
                if intervals.Count > 0 then
                    1000.0 / (intervals |> Seq.average)
                else
                    0.0

            Console.Error.WriteLine(
                $"Submission CPU medianMs={cpu[cpu.Length / 2]:F3}, p95Ms={cpuP95:F3}; managedBytes/frame={meanAllocation:F0}; HUD uploadBytes/frame={meanUpload:F0}; presentedFPS={fps:F1}"
            )

    interface ISceneRenderer with
        member _.TargetFormat = targetFormat

        member _.WantsNextFrame =
            failure.IsNone && (frameLimit = 0 || renderedFrames < frameLimit)

        member _.Render(scene) =
            if failure.IsNone && scene.Width > 0 && scene.Height > 0 then
                try
                    render scene
                with error ->
                    failure <- Some error
                    Console.Error.WriteLine(error)

    interface IDisposable with
        member _.Dispose() =
            renderer |> Option.iter (fun active -> (active :> IDisposable).Dispose())
            renderer <- None

module Program =
    type private ValidationTraceListener() =
        inherit Diagnostics.TraceListener()
        let mutable errors = 0
        member _.ErrorCount = errors

        override _.Write(message: string) =
            if
                not (isNull message)
                && message.Contains("WebGPU uncaptured error", StringComparison.Ordinal)
            then
                Threading.Interlocked.Increment(&errors) |> ignore

        override this.WriteLine(message: string) = this.Write(message)

    /// Drives the probe from the frame loop: captures, the PNG sequence, the resize exercise and the
    /// frame limit all wait on presented frames, so they measure what reached the screen.
    let private script (scene: ProbeScene) (automation: Automation<unit, unit>) =
        task {
            let mutable resized = false
            let mutable restored = false
            let mutable captured = false

            let finished () =
                scene.Failure.IsSome
                || (scene.FrameLimit > 0 && scene.RenderedFrames >= scene.FrameLimit)
                || (scene.FrameLimit = 0
                    && not (String.IsNullOrWhiteSpace scene.CapturePath)
                    && captured
                    && String.IsNullOrWhiteSpace scene.SequencePath)

            while not (finished ()) do
                let frames = scene.RenderedFrames

                if scene.ExerciseResize && not resized && frames >= 30 then
                    resized <- true
                    automation.Resize(940f, 670f)
                elif scene.ExerciseResize && not restored && frames >= 50 then
                    restored <- true
                    automation.Resize(1160f, 790f)

                if
                    not captured
                    && not (String.IsNullOrWhiteSpace scene.CapturePath)
                    && frames + 1 >= scene.CaptureFrame
                then
                    captured <- true
                    do! automation.CaptureTo scene.CapturePath
                    Console.Error.WriteLine($"Captured HDR frame: {scene.CapturePath}")
                elif not (String.IsNullOrWhiteSpace scene.SequencePath) && (frames + 1) % 3 = 0 then
                    do! automation.CaptureTo(IO.Path.Combine(scene.SequencePath, $"frame-{(frames + 1) / 3:D4}.png"))
                else
                    let! _ = automation.NextFrame()
                    ()

            scene.Report()
            return if scene.Failure.IsSome then 1 else 0
        }

    let private runNative () =
        use validation = new ValidationTraceListener()
        Diagnostics.Trace.Listeners.Add(validation) |> ignore

        Diagnostics.Trace.Listeners.Add(new Diagnostics.TextWriterTraceListener(Console.Error))
        |> ignore

        Diagnostics.Trace.AutoFlush <- true

        let fullscreen =
            Environment.GetEnvironmentVariable("MATCHVIEWER_PROBE_FULLSCREEN") = "1"

        let assets = IO.Path.GetFullPath("FootballEngine.Client/Assets/MatchViewer")
        let mutable created: ProbeScene option = None

        // An empty, transparent view: the probe measures the scene alone, with no UI composed over it.
        let program =
            Program.mkProgram (fun () -> (), Cmd.none) (fun () () -> (), Cmd.none) (fun () _ ->
                vstack [ widthFill; heightFill ] [])

        let app =
            program
            |> App.create "FootballEngine stadium renderer probe"
            |> App.withSize 1160f 790f
            |> App.withScene
                (fun gpu ->
                    let scene = new ProbeScene(gpu, assets)
                    created <- Some scene
                    scene)
                (fun () _ -> ())
            |> App.withAutomation (fun automation ->
                task {
                    if fullscreen then
                        automation.SetFullscreen true

                    let! _ = automation.NextFrame()

                    match created with
                    | Some scene when scene.FrameLimit > 0 || not (String.IsNullOrWhiteSpace scene.CapturePath) ->
                        return! script scene automation
                    | Some _ ->
                        // No limit and no capture: an interactive look, closed by the user.
                        do! Threading.Tasks.Task.Delay(Threading.Timeout.Infinite)
                        return 0
                    | None -> return 1
                })

        let exitCode = App.run app
        Diagnostics.Trace.Listeners.Remove(validation)
        if validation.ErrorCount = 0 then exitCode else 1

    /// Half the page walks every haircut, beard and skin; the other half is men as countries of four regions make them.
    let private portraits (path: string) (side: int) =
        let sitters =
            Array.init (PortraitStudio.SheetSize * 2) (fun index ->
                { Id = PlayerId(1000 + index * 37)
                  Physique =
                    { HeightCm = 170 + index * 7 % 24
                      WeightKg = 66 + index * 5 % 22
                      Strength = 6 + index % 12
                      Age = 17 + index * 5 % 20 }
                  Look =
                    let regions = [| "southernCone"; "northernEurope"; "westAfrica"; "eastAsia" |]

                    match LookProfile.tryPreset regions[index % regions.Length] with
                    | Some region when index >= PortraitStudio.SheetSize ->
                        PlayerLook.derive region (PlayerId(1000 + index * 37))
                    | _ ->
                        { HairStyle = PlayerLook.hairStyles[index % PlayerLook.hairStyles.Length]
                          HairColour = PlayerLook.hairColours[index * 2 % PlayerLook.hairColours.Length]
                          BeardStyle = PlayerLook.beardStyles[index % PlayerLook.beardStyles.Length]
                          SkinTone = 1 + index * 3 % PlayerLook.DarkestSkin
                          BootColour = "#202020"
                          BootAccent = "#F0F0F0"
                          Sleeves = ShortSleeves
                          ShirtNumber = None }
                  Shirt = AthleteDress.linear ([| "#C8102E"; "#1D428A"; "#F2F2EE"; "#0B6E3B" |][index % 4])
                  Trim = AthleteDress.linear ([| "#FFFFFF"; "#FFD100"; "#16181C"; "#FFFFFF" |][index % 4]) })

        match
            (ViewerAssets.character (IO.Path.GetFullPath "FootballEngine.Client/Assets/MatchViewer"))
                .GetAwaiter()
                .GetResult()
        with
        | Error message ->
            eprintfn $"{message}"
            1
        | Ok character ->
            use gpu = GpuDevice.Create()
            use studio = new PortraitStudio(gpu, character, side)
            let clock = Diagnostics.Stopwatch.StartNew()

            let faces =
                sitters
                |> Array.chunkBySize PortraitStudio.SheetSize
                |> Array.collect studio.Draw

            gpu.ThrowIfValidationErrors()
            eprintfn $"{faces.Length} portraits in {clock.ElapsedMilliseconds} ms"

            let columns = 8
            let width, height = columns * side, faces.Length / columns * side
            let page = Array.zeroCreate<byte> (width * height * 4)
            // The panel the game shows them on.
            let paper = [| 24.0; 29.0; 38.0 |]

            faces
            |> Array.iteri (fun index face ->
                for y = 0 to side - 1 do
                    for x = 0 to side - 1 do
                        let from = (y * side + x) * 4
                        let into = ((index / columns * side + y) * width + index % columns * side + x) * 4
                        let cover = float face.Pixels[from + 3] / 255.0

                        for channel = 0 to 2 do
                            page[into + channel] <-
                                byte (float face.Pixels[from + channel] * cover + paper[channel] * (1.0 - cover))

                        page[into + 3] <- 255uy)

            IO.File.WriteAllBytes(path, Fenix.Render.Png.encode width height page)
            0

    [<EntryPoint>]
    let main args =
        match args with
        | [| "--portraits"; path; side |] -> portraits path (int side)
        | [| "--motion-audit"; directory; from; seconds; seed |] when int from >= 1 ->
            MotionAudit.run directory (int from) (int seconds) (uint64 seed)
        | [||] -> runNative ()
        | _ ->
            // An argument it does not know once opened the window instead, and an unattended run waited on it for ever.
            eprintfn
                "usage: StadiumRendererProbe [--portraits <page.png> <pixels a face>] [--motion-audit <folder> <from second, 1 or later> <seconds> <seed>]"

            2
