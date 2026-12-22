namespace FootballEngine.Client.Tests.Animation

open System
open System.Diagnostics
open System.IO
open Expecto
open FootballEngine
open FootballEngine.Client.Views.Components
open System.Numerics
open FootballEngine.Client.Animation
open FootballEngine.Client.Match3D
open FootballEngine.Core.Match

module BiomechanicsQaTests =

    let private assetDirectory =
        Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer")

    let private animation = AnimationConfig.defaultConfig

    let private loaded =
        lazy
            (let character =
                match CharacterAsset.load (Path.Combine(assetDirectory, "player.glb")) with
                | Ok value -> value
                | Error error -> failtestf "character failed validation: %s" error

             match MotionDatabase.load (Path.Combine(assetDirectory, "motion-db.bin")) with
             | Ok db -> character.Rig, db
             | Error error -> failtestf "motion database failed validation: %A" error)

    let private bindWorld (rig: RigDefinition) =
        let world = Array.create rig.Bind.Length Matrix4x4.Identity

        for node = 0 to rig.Bind.Length - 1 do
            let localPose = rig.Bind[node]

            let m =
                Matrix4x4.CreateScale(localPose.Scale)
                * Matrix4x4.CreateFromQuaternion(localPose.Rotation)
                * Matrix4x4.CreateTranslation(localPose.Translation)

            let parent = rig.Parents[node]
            world[node] <- if parent < 0 then m else m * world[parent]

        world

    let private makePlan
        (actor: PlayerId)
        (tick: int)
        (condition: float32)
        (gaze: Vector2)
        (vel: Vector3)
        (accel: Vector3)
        =
        let root: MotionRootSample =
            { Actor = actor
              Generation = 1
              Position = Vector3(float32 (int actor) * 2.0f, 0.0f, 0.0f)
              Velocity = vel
              Facing = 0.0f
              AngularVelocity = 0.35f
              Condition = condition
              GaitPhase = float32 (tick % 20) / 20.0f
              AttentionTarget = ValueNone
              Morphology = PhysicalMorphology.standard
              Active = true }

        let plan = SupportPlanner.initialize animation tick root

        { plan with
            Acceleration = accel
            Gaze = gaze }

    [<Tests>]
    let tests =
        testList
            "FootballEngine.Client.BiomechanicsQA"
            [ testCase "rebuilt motion-db.bin validates cleanly and includes expanded football repertoire" (fun _ ->
                  let _, db = loaded.Force()
                  Expect.isGreaterThanOrEqual db.FrameCount 59800 "expanded motion-db should have >= 59800 frames"

                  let names = db.Clips |> Array.map _.Name |> Set.ofArray
                  Expect.isTrue (names.Contains "keeper_00") "keeper_00 clip should be present"
                  Expect.isTrue (names.Contains "jockey_20") "jockey_20 clip should be present"
                  Expect.isTrue (names.Contains "header_35") "header_35 clip should be present")

              testCase "MotionBiomechanics applies smooth inertial gaze, banking lean, and fatigue posture" (fun _ ->
                  let rig, _ = loaded.Force()
                  let local = Array.copy rig.Bind
                  let mutable state = BiomechanicsState.Zero

                  // First tick with sudden 0.9 rad gaze jump: inertial gaze should NOT snap 100% in 1 subtick.
                  let plan1 =
                      makePlan
                          (PlayerId 1)
                          1
                          1.0f
                          (Vector2(0.9f, 0.0f))
                          (Vector3(0.0f, 0.0f, 4.0f))
                          (Vector3(3.5f, 0.0f, 0.0f))

                  MotionBiomechanics.apply animation rig plan1 1.0f 0.0f 1.0f 0.0f &state local
                  let firstYaw = state.GazeYaw
                  Expect.isGreaterThan firstYaw 0.0f "gaze should begin tracking toward target"
                  Expect.isLessThan firstYaw 0.5f "inertial gaze should not teleport to 0.9 rad in one subtick"

                  // Advance 15 subticks: gaze converges smoothly and banking roll tracks lateral acceleration.
                  for t = 2 to 16 do
                      Array.Copy(rig.Bind, local, rig.Bind.Length)

                      let planT =
                          makePlan
                              (PlayerId 1)
                              t
                              1.0f
                              (Vector2(0.9f, 0.0f))
                              (Vector3(0.0f, 0.0f, 4.0f))
                              (Vector3(3.5f, 0.0f, 0.0f))

                      MotionBiomechanics.apply animation rig planT (float32 t) 0.0f 1.0f 0.0f &state local

                  Expect.isGreaterThan state.GazeYaw firstYaw "gaze should continue converging"
                  Expect.isGreaterThan (abs state.BankRoll) 0.05f "lateral acceleration should induce banking roll"

                  // Compare chest forward pitch at Condition=1.0 vs Condition=0.2 (fatigue slump).
                  let freshLocal = Array.copy rig.Bind
                  let tiredLocal = Array.copy rig.Bind
                  let mutable sFresh = BiomechanicsState.Zero
                  let mutable sTired = BiomechanicsState.Zero
                  let pFresh = makePlan (PlayerId 2) 1 1.0f Vector2.Zero Vector3.Zero Vector3.Zero
                  let pTired = makePlan (PlayerId 3) 1 0.2f Vector2.Zero Vector3.Zero Vector3.Zero
                  MotionBiomechanics.apply animation rig pFresh 1.0f 0.0f 1.0f 0.0f &sFresh freshLocal
                  MotionBiomechanics.apply animation rig pTired 1.0f 0.0f 1.0f 0.0f &sTired tiredLocal

                  let angleDiff =
                      abs (Quaternion.Dot(freshLocal[rig.Torso].Rotation, tiredLocal[rig.Torso].Rotation))

                  Expect.isLessThan angleDiff 0.9999f "low condition should induce measurable fatigue posture slump")

              testCase "MotionWarping converges toward ball contact within anatomical leg reach" (fun _ ->
                  let rig, _ = loaded.Force()
                  let world = bindWorld rig

                  let seg: MotionSegment =
                      { Start = 10.0f
                        Finish = 20.0f
                        From = Vector3(0.1f, 0.05f, 0.2f)
                        Target = Vector3(0.15f, 0.11f, 0.45f)
                        FromVelocity = Vector3.Zero
                        TargetVelocity = Vector3.Zero
                        Clearance = 0.05f }

                  let overlay: FootOverlay =
                      { FootOverlay.empty with
                          Active = true
                          Family = MotionFamily.FootStrike
                          Preparation = seg }

                  let baseTarget = Vector3(0.12f, 0.10f, 0.30f)

                  let warped =
                      MotionWarping.warpFootTarget
                          animation
                          20.0f
                          overlay
                          Vector3.Zero
                          0.0f
                          world
                          rig.RightLeg
                          1.0f
                          baseTarget
                          1.0f

                  Expect.isGreaterThan warped.Z baseTarget.Z "warp should pull foot target closer to ball at commit"
                  let hip = world[rig.RightLeg.Upper].Translation
                  let upper = Vector3.Distance(hip, world[rig.RightLeg.Lower].Translation)

                  let lower =
                      Vector3.Distance(world[rig.RightLeg.Lower].Translation, world[rig.RightLeg.End].Translation)

                  let socket = Vector3.TransformNormal(rig.RightLeg.Socket, world[rig.RightLeg.End])
                  let reach = Vector3.Distance(warped - socket, hip)
                  Expect.isLessThanOrEqual reach (upper + lower) "warped target must stay within anatomical leg reach")

              testCase
                  "parallel MotionPaletteEvaluator runs 22 players + 3 officials fast with finite matrices"
                  (fun _ ->
                      let rig, db = loaded.Force()

                      let matcher =
                          match MotionMatcher.Create(db, rig, animation, MatchingConfig.defaultConfig) with
                          | Ok m -> m
                          | Error e -> failtestf "matcher create failed: %s" e

                      let evaluator = MotionPaletteEvaluator(rig, animation, Some matcher)

                      let players: RenderPlayer[] =
                          [| for i = 0 to 21 do
                                 let actor = PlayerId(i + 1)

                                 { Id = actor
                                   Position =
                                     FootballEngine.Client.Views.Components.Vector2.create (float (i - 11) * 2.0) 0.0
                                   Height = 0.0
                                   VelocityZ = 0.0
                                   Velocity = FootballEngine.Client.Views.Components.Vector2.create 2.5 0.0
                                   Acceleration = FootballEngine.Client.Views.Components.Vector2.zero
                                   BodyFacing = 0.0
                                   AngularVelocity = 0.0
                                   TravelDistance = 0.0
                                   State = PlayerVisualState.Running
                                   VisualSlot = i % 11
                                   ShortName = $"P{i + 1}"
                                   Condition = 90
                                   IsHome = i < 11
                                   HasBall = false
                                   IsSidelined = false } |]

                      let officials: RenderOfficial[] =
                          [| for i = 0 to 2 do
                                 { Position =
                                     FootballEngine.Client.Views.Components.Vector2.create 0.0 (float i * 10.0)
                                   Facing = 0.0
                                   Signal = OfficialSignal.NoSignal
                                   Points = 0.0
                                   IsAssistant = i > 0 } |]

                      let frame: RenderFrame =
                          { Players = players
                            Ball =
                              { Position = FootballEngine.Client.Views.Components.Vector2.zero
                                Velocity = FootballEngine.Client.Views.Components.Vector2.zero
                                VelocityZ = 0.0
                                Orientation = Quaternion.Identity
                                AngularVelocity = Vector3.Zero
                                Radius = 0.11
                                FootMotion = None
                                Height = 0.0 }
                            Officials = officials
                            TimeSeconds = 1.0
                            HomeScore = 0
                            AwayScore = 0
                            AttackingClubId = None
                            Momentum = 0.0
                            Situation = MatchSituation.Live
                            HomeName = "Home"
                            AwayName = "Away"
                            CompetitionName = None }

                      let source =
                          { new IMotionPlanSource with
                              member _.TryCopyPlan(actor, time, plan) =
                                  plan <-
                                      makePlan
                                          actor
                                          time.Tick
                                          0.9f
                                          (Vector2(0.2f, 0.0f))
                                          (Vector3(2.5f, 0.0f, 0.0f))
                                          Vector3.Zero

                                  true }

                      // Warmup
                      for tick = 0 to 9 do
                          evaluator.Evaluate(source, frame, { Tick = tick; Fraction = 0.0f }) |> ignore

                      // Other suites run in parallel and preemption only ever adds time, so the fastest of several equal
                      // windows measures the evaluator; one window failed the same code on a busy machine.
                      let window = 30

                      let msPerFrame =
                          [ for start in 10..window .. 10 + 5 * window ->
                                let clock = Stopwatch.StartNew()

                                for tick = start to start + window - 1 do
                                    let ok = evaluator.Evaluate(source, frame, { Tick = tick; Fraction = 0.0f })
                                    Expect.isTrue ok "all 22 players should evaluate"

                                clock.Elapsed.TotalMilliseconds / float window ]
                          |> List.min

                      printfn
                          "BiomechanicsQA parallel MotionPaletteEvaluator: %.3f ms/frame (22 players + 3 officials)"
                          msPerFrame

                      Expect.isLessThan msPerFrame 5.0 "parallel 25-actor pose evaluation should stay under 5 ms/frame"

                      for m in evaluator.Palettes do
                          Expect.isTrue
                              (Single.IsFinite m.M11 && Single.IsFinite m.M44)
                              "palette matrices must be finite")

              testCase
                  "planted boots stay pinned on the grass with minimal slip across runs, turns, and stops"
                  (fun _ ->
                      let rig, db = loaded.Force()

                      let matcher =
                          match MotionMatcher.Create(db, rig, animation, MatchingConfig.defaultConfig) with
                          | Ok m -> m
                          | Error e -> failtestf "matcher create failed: %s" e

                      let leftIdx = Array.IndexOf(rig.JointNodes, rig.LeftLeg.End)
                      let rightIdx = Array.IndexOf(rig.JointNodes, rig.RightLeg.End)
                      let bind = bindWorld rig
                      let leftBind = bind[rig.LeftLeg.End]
                      let rightBind = bind[rig.RightLeg.End]
                      let scratch = PoseScratch(rig)
                      let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity

                      let totalTicks = 180
                      let positions = Array.zeroCreate<Vector3> totalTicks
                      let velocities = Array.zeroCreate<Vector3> totalTicks
                      let headings = Array.zeroCreate<float32> totalTicks
                      let omegas = Array.zeroCreate<float32> totalTicks
                      let phases = Array.zeroCreate<float32> totalTicks

                      let mutable pos = Vector3.Zero
                      let mutable heading = 0.0f
                      let mutable phase = 0.0

                      for t = 0 to totalTicks - 1 do
                          let speed =
                              if t < 60 then 4.5f
                              elif t < 120 then 4.5f - float32 (t - 60) / 60.0f * 2.5f
                              else max 0.0f (2.0f - float32 (t - 120) / 40.0f * 2.0f)

                          let omega = if t >= 50 && t < 110 then 1.5f else 0.0f
                          heading <- heading + omega * animation.TickSeconds
                          let vel = Vector3(MathF.Cos heading * speed, MathF.Sin heading * speed, 0.0f)
                          pos <- pos + vel * animation.TickSeconds

                          phase <-
                              phase
                              + Gait.cyclesPerSecond
                                  BalanceConfig.defaultGait
                                  PhysicalMorphology.standard
                                  (float speed)
                                * float animation.TickSeconds

                          positions[t] <- pos
                          velocities[t] <- vel
                          headings[t] <- heading
                          omegas[t] <- omega
                          phases[t] <- float32 (Gait.wrap phase)

                      let actor = PlayerId 77

                      let source =
                          { new IMotionPlanSource with
                              member _.TryCopyPlan(_, time, plan) =
                                  let t = Math.Clamp(time.Tick, 0, totalTicks - 1)

                                  let root: MotionRootSample =
                                      { Actor = actor
                                        Generation = 1
                                        Position = positions[t]
                                        Velocity = velocities[t]
                                        Facing = headings[t]
                                        AngularVelocity = omegas[t]
                                        Condition = 1.0f
                                        GaitPhase = phases[t]
                                        AttentionTarget = ValueNone
                                        Morphology = PhysicalMorphology.standard
                                        Active = true }

                                  plan <- SupportPlanner.initialize animation t root
                                  true }

                      let mutable prevLeft = Vector3.Zero
                      let mutable prevRight = Vector3.Zero
                      let mutable prevLeftGround = 0.0f
                      let mutable prevRightGround = 0.0f
                      let mutable prevLeftLock = 0.0f
                      let mutable prevRightLock = 0.0f
                      let groundedSlips = ResizeArray<float32>()
                      let lockedSlips = ResizeArray<float32>()

                      for t = 0 to totalTicks - 1 do
                          let time = { Tick = t; Fraction = 0.0f }

                          let mutable plan =
                              SupportPlanner.initialize
                                  animation
                                  t
                                  { Actor = actor
                                    Generation = 1
                                    Position = Vector3.Zero
                                    Velocity = Vector3.Zero
                                    Facing = 0.0f
                                    AngularVelocity = 0.0f
                                    Condition = 1.0f
                                    GaitPhase = 0.0f
                                    AttentionTarget = ValueNone
                                    Morphology = PhysicalMorphology.standard
                                    Active = true }

                          source.TryCopyPlan(actor, time, &plan) |> ignore

                          let rootPos = MotionInput.vector positions[t]
                          let yaw = MotionInput.facing headings[t]

                          match matcher.Evaluate(source, plan, time, rootPos, yaw, scratch, palette, 0) with
                          | ValueSome pose ->
                              let leftM = leftBind * palette[leftIdx]
                              let rightM = rightBind * palette[rightIdx]

                              let leftLocal =
                                  leftM.Translation + Vector3.TransformNormal(rig.LeftLeg.Socket, leftM)

                              let rightLocal =
                                  rightM.Translation + Vector3.TransformNormal(rig.RightLeg.Socket, rightM)

                              let leftWorld =
                                  Vector3.Transform(leftLocal, Matrix4x4.CreateRotationY(yaw)) + rootPos

                              let rightWorld =
                                  Vector3.Transform(rightLocal, Matrix4x4.CreateRotationY(yaw)) + rootPos

                              if t > 10 then
                                  let leftSlip =
                                      Vector2(leftWorld.X - prevLeft.X, leftWorld.Z - prevLeft.Z).Length()
                                      / animation.TickSeconds
                                      * 100.0f

                                  let rightSlip =
                                      Vector2(rightWorld.X - prevRight.X, rightWorld.Z - prevRight.Z).Length()
                                      / animation.TickSeconds
                                      * 100.0f

                                  if prevLeftGround >= 0.85f && pose.LeftGround >= 0.85f then
                                      groundedSlips.Add leftSlip

                                  if prevRightGround >= 0.85f && pose.RightGround >= 0.85f then
                                      groundedSlips.Add rightSlip

                                  if prevLeftLock >= 0.85f && pose.LeftLock >= 0.85f then
                                      lockedSlips.Add leftSlip

                                  if prevRightLock >= 0.85f && pose.RightLock >= 0.85f then
                                      lockedSlips.Add rightSlip

                              prevLeft <- leftWorld
                              prevRight <- rightWorld
                              prevLeftGround <- pose.LeftGround
                              prevRightGround <- pose.RightGround
                              prevLeftLock <- pose.LeftLock
                              prevRightLock <- pose.RightLock
                          | ValueNone -> ()

                      Expect.isGreaterThan lockedSlips.Count 15 "should have sufficient locked stance samples"
                      let sortedLocked = lockedSlips.ToArray() |> Array.sort
                      let meanLockedSlip = Array.average sortedLocked
                      let p95LockedSlip = sortedLocked[int (float32 (sortedLocked.Length - 1) * 0.95f)]
                      let sortedGrounded = groundedSlips.ToArray() |> Array.sort
                      let meanGroundedSlip = Array.average sortedGrounded

                      let p95GroundedSlip =
                          sortedGrounded[int (float32 (sortedGrounded.Length - 1) * 0.95f)]

                      printfn
                          "BiomechanicsQA planted foot slip: locked mean %.2f cm/s (P95 %.2f cm/s, %d samples), grounded mean %.2f cm/s (P95 %.2f cm/s, %d samples)"
                          meanLockedSlip
                          p95LockedSlip
                          sortedLocked.Length
                          meanGroundedSlip
                          p95GroundedSlip
                          sortedGrounded.Length

                      Expect.isLessThan meanLockedSlip 15.0f "mean locked foot slip should stay under 15 cm/s")

              testCase
                  "MotionMatcher remains finite under parallel rapid forward/backward seeks and extreme inputs"
                  (fun _ ->
                      let rig, db = loaded.Force()

                      let matcher =
                          match MotionMatcher.Create(db, rig, animation, MatchingConfig.defaultConfig) with
                          | Ok m -> m
                          | Error e -> failtestf "matcher create failed: %s" e

                      let actorCount = 22

                      let palettes =
                          Array.init actorCount (fun _ -> Array.create rig.JointNodes.Length Matrix4x4.Identity)

                      let scratches = Array.init actorCount (fun _ -> PoseScratch(rig))

                      let source =
                          { new IMotionPlanSource with
                              member _.TryCopyPlan(actor, time, plan) =
                                  let idx = int actor
                                  let t = max 0 time.Tick
                                  let angle = float32 (t % 360) * 0.05f + float32 idx * 0.3f
                                  let speed = if t % 3 = 0 then 0.0f else 6.5f

                                  let root: MotionRootSample =
                                      { Actor = actor
                                        Generation = 1
                                        Position = Vector3(float32 idx * 2.0f, 0.0f, float32 t * 0.1f)
                                        Velocity = Vector3(MathF.Sin angle * speed, 0.0f, MathF.Cos angle * speed)
                                        Facing = angle
                                        AngularVelocity = if t % 5 = 0 then 12.0f else 0.0f
                                        Condition = 0.4f
                                        GaitPhase = float32 (t % 20) / 20.0f
                                        AttentionTarget = ValueNone
                                        Morphology = PhysicalMorphology.standard
                                        Active = true }

                                  let basePlan = SupportPlanner.initialize animation t root

                                  plan <-
                                      { basePlan with
                                          Acceleration =
                                              if t % 7 = 0 then
                                                  Vector3(Single.NaN, 0.0f, Single.PositiveInfinity)
                                              else
                                                  Vector3(MathF.Cos angle * 8.0f, 0.0f, MathF.Sin angle * 8.0f)
                                          Gaze =
                                              if t % 11 = 0 then
                                                  Vector2(Single.NaN, Single.NegativeInfinity)
                                              else
                                                  Vector2(1.2f, -0.3f) }

                                  true }

                      // Rapid forward/backward seek pattern executed in parallel across 22 actors.
                      let seekTicks =
                          [| 0; 120; 3; 95; 2; 240; 15; 241; 14; 60; 0; 180; 179; 1; 300; 45 |]

                      for tick in seekTicks do
                          System.Threading.Tasks.Parallel.For(
                              0,
                              actorCount,
                              fun i ->
                                  let actor = PlayerId(i + 1)
                                  let time = { Tick = tick; Fraction = 0.25f }
                                  let mutable plan = makePlan actor tick 1.0f Vector2.Zero Vector3.Zero Vector3.Zero
                                  source.TryCopyPlan(actor, time, &plan) |> ignore
                                  let rootPos = MotionInput.vector plan.Root.Position
                                  let yaw = MotionInput.facing plan.Root.Facing
                                  let scratch = scratches[i]
                                  let palette = palettes[i]

                                  match matcher.Evaluate(source, plan, time, rootPos, yaw, scratch, palette, 0) with
                                  | ValueSome _ ->
                                      for m in palette do
                                          Expect.isTrue
                                              (Single.IsFinite m.M11
                                               && Single.IsFinite m.M22
                                               && Single.IsFinite m.M33
                                               && Single.IsFinite m.M41
                                               && Single.IsFinite m.M42
                                               && Single.IsFinite m.M43
                                               && Single.IsFinite m.M44)
                                              (sprintf
                                                  "palette matrix must remain finite at tick %d for actor %d"
                                                  tick
                                                  i)
                                  | ValueNone -> ()
                          )
                          |> ignore) ]
