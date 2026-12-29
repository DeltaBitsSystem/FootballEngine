namespace FootballEngine.Client.Tests.Animation

open FootballEngine

open System
open System.Diagnostics
open System.IO
open System.Numerics
open Expecto
open FootballEngine.Client.Animation
open FootballEngine.Client.Match3D
open FootballEngine.Core.Match

/// Motion matching is judged on the shipped capture and rig, against Core roots whose motion is known exactly.
module MotionMatchingTests =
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

    let private matcher () =
        let rig, db = loaded.Force()

        match MotionMatcher.Create(db, rig, animation, MatchingConfig.defaultConfig) with
        | Ok matcher -> matcher
        | Error error -> failtestf "matcher rejected the shipped assets: %s" error

    /// Root path integrated per tick from a speed (m/s) and turn-rate (rad/s) profile over seconds.
    /// The stride clock follows Core's own cadence law, shifted by `phaseOffset` cycles.
    type private Path
        (ticks: int, speed: float32 -> float32, turn: float32 -> float32, origin: Vector2, phaseOffset: float32) =
        let dt = animation.TickSeconds
        let positions = Array.zeroCreate<Vector2> ticks
        let headings = Array.zeroCreate<float32> ticks
        let phases = Array.zeroCreate<float32> ticks

        do
            let mutable position = origin
            let mutable heading = 0.0f
            let mutable phase = float phaseOffset

            for tick = 0 to ticks - 1 do
                positions[tick] <- position
                headings[tick] <- heading
                phases[tick] <- float32 (Gait.wrap phase)
                let seconds = float32 tick * dt

                phase <-
                    phase
                    + Gait.cyclesPerSecond BalanceConfig.defaultGait PhysicalMorphology.standard (float (speed seconds))
                      * float dt

                heading <- heading + turn seconds * dt
                position <- position + Vector2(MathF.Cos heading, MathF.Sin heading) * (speed seconds * dt)

        new(ticks, speed, turn, origin) = Path(ticks, speed, turn, origin, 0.0f)

        member _.Root(actor, tick) : MotionRootSample =
            let tick = Math.Clamp(tick, 0, ticks - 1)
            let seconds = float32 tick * dt
            let heading = headings[tick]
            let velocity = Vector2(MathF.Cos heading, MathF.Sin heading) * speed seconds

            { Actor = actor
              Generation = 0
              Position = Vector3(positions[tick], 0.0f)
              Velocity = Vector3(velocity, 0.0f)
              Facing = heading
              AngularVelocity = turn seconds
              Condition = 1.0f
              GaitPhase = phases[tick]
              Guard = GuardStance.Relaxed
              AttentionTarget = ValueNone
              Morphology = PhysicalMorphology.standard
              Active = true }

        member _.Ticks = ticks

        /// Render-time root, interpolated between ticks as the presentation stream interpolates frames.
        member this.RenderRoot(actor, time: float) =
            let tick = int (floor time)
            let a = this.Root(actor, tick)
            let b = this.Root(actor, tick + 1)
            let u = float32 (time - floor time)
            let turn = b.Facing - a.Facing

            Vector3.Lerp(MotionInput.vector a.Position, MotionInput.vector b.Position, u),
            MotionInput.facing (a.Facing + turn * u)

        /// Plans as the live runtime publishes them: past its frontier it answers with the latest plan it has.
        member this.Source(frontier: int) =
            { new IMotionPlanSource with
                member _.TryCopyPlan(actor, time, plan) =
                    let tick = min frontier time.Tick

                    if tick < 0 then
                        false
                    else
                        plan <- ActorPlanner.initialize animation tick (this.Root(actor, tick))
                        true

                member _.TryTouch(_, _, _, _, _) = false }

        /// The same plans with touches of the ball Core has already confirmed, as the delayed viewer sees them.
        member this.SourceWith(touches: BallTouch[]) =
            let plans = this.Source(ticks - 1)

            { new IMotionPlanSource with
                member _.TryCopyPlan(actor, time, plan) = plans.TryCopyPlan(actor, time, &plan)

                member _.TryTouch(_, left, after, until, touch) =
                    match
                        touches
                        |> Array.tryFind (fun t -> t.LeftFoot = left && t.Tick > after && t.Tick <= until)
                    with
                    | Some found ->
                        touch <- found
                        true
                    | None -> false }

    let private evaluate
        (matcher: MotionMatcher)
        (path: Path)
        (source: IMotionPlanSource)
        actor
        (time: float)
        (scratch: PoseScratch)
        (palette: Matrix4x4[])
        =
        let motion = MotionTime.ofTicks time
        let mutable plan = ActorPlanner.initialize animation 0 (path.Root(actor, 0))

        if not (source.TryCopyPlan(actor, motion, &plan)) then
            failtest "the plan source had no plan"

        let rootPosition, facing = path.RenderRoot(actor, time)

        match matcher.Evaluate(source, plan, motion, rootPosition, facing, scratch, palette, 0) with
        | ValueSome pose -> pose, rootPosition, facing
        | ValueNone -> failtestf "matcher had no pose at tick %.2f" time

    /// The part of the boot that is down, which holds still while the heel comes up over it.
    let private soleWorld (world: Matrix4x4[]) (leg: RigLimb) rootPosition facing =
        Vector3.Transform(FootContact.place leg world[leg.End] 1.0f, Matrix4x4.CreateRotationY facing)
        + rootPosition

    let private actor = PlayerId 7

    /// The ball where a stride can meet it: half a metre ahead of the hips, on the foot's own side.
    let private touchAt (path: Path) tick foot family power : BallTouch =
        let side = if foot = 0 then -0.12f else 0.12f
        let at = MotionInput.vector (path.Root(actor, tick).Position)
        let point = at + Vector3(0.45f, 0.08f, side)

        { TaskId = uint64 tick
          Actor = actor
          LeftFoot = (foot = 0)
          Family = family
          Surface = TouchSurface.Unspecified
          Tick = tick
          Point = point
          Centre = point + Vector3(0.1f, 0.03f, 0.0f)
          Incoming = Vector3.Zero
          Outgoing = Vector3(power, 0.0f, 0.0f) }

    let private steady speed =
        Path(400, (fun _ -> speed), (fun _ -> 0.0f), Vector2.Zero)

    /// Accelerate, turn, slow, stand and sprint: every kind of transition a footballer's root makes.
    let private varied =
        Path(
            480,
            (fun t ->
                if t < 2.0f then 3.0f * t
                elif t < 4.0f then 6.0f
                elif t < 6.0f then 6.0f - 2.25f * (t - 4.0f)
                elif t < 8.0f then max 0.0f (1.5f - 1.5f * (t - 6.0f))
                else min 7.0f (3.5f * (t - 8.0f))),
            (fun t -> if t >= 2.0f && t < 4.0f then 1.0f else 0.0f),
            Vector2.Zero
        )

    let private capturedSpeed (matcher: MotionMatcher) (pose: MatchedPose) = matcher.Features.Speed[int pose.Frame]

    let tests =
        testList
            "MotionMatching"
            [ testCase "a steady run lands on captured running near the same speed" (fun _ ->
                  let rig, db = loaded.Force()
                  let matcher = matcher ()
                  let path = steady 6.0f
                  let source = path.Source(path.Ticks - 1)
                  let scratch = PoseScratch rig
                  let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                  let mutable speeds = []

                  for tick in 120..4..300 do
                      let pose, _, _ = evaluate matcher path source actor (float tick) scratch palette
                      // Stride cadence is the capture's speed time-warped by the playback rate.
                      speeds <- capturedSpeed matcher pose * pose.PlaybackRate :: speeds
                      Expect.notEqual db.Clips[pose.Clip].Family "walking" $"a 6 m/s run is not a walk (tick {tick})"

                  let mean = List.average speeds
                  Expect.isTrue (mean > 5.1f && mean < 6.9f) $"played speed {mean:F2} m/s for a 6 m/s root")
              testCase "a sprint at Core's top speed plays an authored sprint near that speed" (fun _ ->
                  let rig, db = loaded.Force()
                  let matcher = matcher ()
                  let path = steady 8.5f
                  let source = path.Source(path.Ticks - 1)
                  let scratch = PoseScratch rig
                  let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                  let mutable speeds = []

                  for tick in 120..4..300 do
                      let pose, _, _ = evaluate matcher path source actor (float tick) scratch palette
                      speeds <- capturedSpeed matcher pose * pose.PlaybackRate :: speeds
                      let clip = db.Clips[pose.Clip]
                      // The capture tops out at 6.4 m/s, which even the fastest playback rate cannot stretch to 8.5.
                      Expect.stringStarts
                          clip.Source
                          "FootballEngine authored"
                          $"8.5 m/s played {clip.Name} (tick {tick})"

                  let mean = List.average speeds
                  Expect.isTrue (mean > 7.7f && mean < 9.3f) $"played speed {mean:F2} m/s for an 8.5 m/s root")
              testCase "a steady 4 m/s jog plays an authored jog near that speed" (fun _ ->
                  let rig, db = loaded.Force()
                  let matcher = matcher ()
                  let path = steady 4.0f
                  let source = path.Source(path.Ticks - 1)
                  let scratch = PoseScratch rig
                  let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                  let mutable speeds = []

                  for tick in 120..4..300 do
                      let pose, _, _ = evaluate matcher path source actor (float tick) scratch palette
                      speeds <- capturedSpeed matcher pose * pose.PlaybackRate :: speeds
                      let clip = db.Clips[pose.Clip]
                      // Without the authored jogs this pace played captured runs, whose stride is not Core's.
                      Expect.stringStarts clip.Name "jog_" $"4 m/s played {clip.Name} (tick {tick})"

                  let mean = List.average speeds
                  Expect.isTrue (mean > 3.6f && mean < 4.4f) $"played speed {mean:F2} m/s for a 4 m/s root")
              testCase "a player standing still is matched to near-still capture" (fun _ ->
                  let rig, _ = loaded.Force()
                  let matcher = matcher ()
                  let path = steady 0.0f
                  let source = path.Source(path.Ticks - 1)
                  let scratch = PoseScratch rig
                  let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity

                  for tick in 120..8..300 do
                      let pose, _, _ = evaluate matcher path source actor (float tick) scratch palette
                      let speed = capturedSpeed matcher pose
                      Expect.isLessThan speed 0.8f $"captured speed {speed:F2} m/s while the root stands (tick {tick})")
              testCase "a man at rest hangs his arms and closes his hands, and a guarding one does neither" (fun _ ->
                  let rig, _ = loaded.Force()
                  let node name = Array.IndexOf(rig.Names, name)
                  let path = steady 0.0f

                  /// Widest reach of a wrist from the middle of the body, and of a middle fingertip joint from its wrist.
                  let stand guard =
                      let matcher = matcher ()
                      let scratch = PoseScratch rig
                      let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                      let plans = path.Source(path.Ticks - 1)

                      let source =
                          { new IMotionPlanSource with
                              member _.TryCopyPlan(actor, time, plan) =
                                  let found = plans.TryCopyPlan(actor, time, &plan)

                                  plan <-
                                      { plan with
                                          Root = { plan.Root with Guard = guard } }

                                  found

                              member _.TryTouch(_, _, _, _, _) = false }

                      let mutable wide = 0.0f
                      let mutable high = -infinityf
                      let mutable open' = 0.0f

                      for tick in 160..8..300 do
                          evaluate matcher path source actor (float tick) scratch palette |> ignore
                          let at name = scratch.World[node name].Translation
                          let hips = (at "thigh.L" + at "thigh.R") * 0.5f

                          for side in [ ".L"; ".R" ] do
                              let wrist = at $"hand{side}"
                              wide <- max wide (Vector2(wrist.X - hips.X, wrist.Z - hips.Z).Length())
                              high <- max high (wrist.Y - hips.Y)
                              open' <- max open' (Vector3.Distance(at $"middle_03{side}", wrist))

                      struct (wide, high, open')

                  let struct (restWide, restHigh, restOpen) = stand GuardStance.Relaxed
                  let struct (guardWide, _, guardOpen) = stand GuardStance.Defending

                  Expect.isLessThan restWide 0.36f $"wrists {restWide:F3} m from the middle of the body at rest"
                  Expect.isLessThan restHigh 0.12f $"wrists {restHigh:F3} m over the hip joints at rest"
                  Expect.isLessThan restWide (guardWide - 0.03f) $"guarding wrists reach only {guardWide:F3} m"

                  Expect.isLessThan
                      restOpen
                      (guardOpen * 0.95f)
                      $"hands: {restOpen:F3} m at rest, {guardOpen:F3} m on guard")
              testCase "a man at rest stands up straight over his feet, and a guarding one keeps his crouch" (fun _ ->
                  let rig, _ = loaded.Force()
                  let node name = Array.IndexOf(rig.Names, name)
                  let degrees (radians: float32) = radians * 180.0f / MathF.PI

                  let bend (a: Vector3) (b: Vector3) =
                      Vector3.Dot(Vector3.Normalize a, Vector3.Normalize b)
                      |> fun dot -> degrees (MathF.Acos(Math.Clamp(dot, -1.0f, 1.0f)))

                  /// Degrees a segment leans forward from the vertical.
                  let lean (low: Vector3) (high: Vector3) =
                      degrees (MathF.Atan2(high.Z - low.Z, high.Y - low.Y))

                  let path = steady 0.0f

                  /// Largest knee bend, shin lean, trunk lean and head lean, and the narrowest and widest stance.
                  let stand guard id =
                      let matcher = matcher ()
                      let scratch = PoseScratch rig
                      let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                      let plans = path.Source(path.Ticks - 1)

                      let source =
                          { new IMotionPlanSource with
                              member _.TryCopyPlan(actor, time, plan) =
                                  let found = plans.TryCopyPlan(actor, time, &plan)

                                  plan <-
                                      { plan with
                                          Root = { plan.Root with Guard = guard } }

                                  found

                              member _.TryTouch(_, _, _, _, _) = false }

                      let mutable knee = 0.0f
                      let mutable shin = 0.0f
                      let mutable trunk = 0.0f
                      let mutable head = 0.0f
                      let mutable narrow = infinityf
                      let mutable wide = 0.0f

                      for tick in 160..20..460 do
                          evaluate matcher path source (PlayerId id) (float tick) scratch palette
                          |> ignore

                          let at name = scratch.World[node name].Translation

                          for side in [ ".L"; ".R" ] do
                              let ankle = at $"foot{side}"
                              let joint = at $"shin{side}"
                              knee <- max knee (bend (joint - at $"thigh{side}") (ankle - joint))
                              shin <- max shin (abs (lean ankle joint))

                          trunk <- max trunk (abs (lean (at "pelvis") (at "neck")))
                          head <- max head (abs (lean (at "neck") (at "head")))
                          let stance = abs ((at "foot.L").X - (at "foot.R").X)
                          narrow <- min narrow stance
                          wide <- max wide stance

                      {| Knee = knee
                         Shin = shin
                         Trunk = trunk
                         Head = head
                         Narrow = narrow
                         Wide = wide |}

                  for id in [ 1; 4; 7; 11 ] do
                      let rest = stand GuardStance.Relaxed id
                      let ready = stand GuardStance.Defending id
                      // The captured crouch this replaces bends the knee 36 degrees over a shin leaning 24.
                      Expect.isLessThan rest.Knee 20.0f $"player {id} rests on knees bent {rest.Knee:F0} degrees"
                      Expect.isLessThan rest.Shin 17.0f $"player {id} rests with a shin leaning {rest.Shin:F0} degrees"

                      Expect.isLessThan
                          rest.Trunk
                          5.0f
                          $"player {id} rests with a trunk leaning {rest.Trunk:F0} degrees"

                      Expect.isLessThan rest.Head 18.0f $"player {id} rests with a head {rest.Head:F0} degrees forward"
                      Expect.isGreaterThan rest.Narrow 0.15f $"player {id} rests on feet {rest.Narrow:F2} m apart"
                      Expect.isLessThan rest.Wide 0.42f $"player {id} rests on feet {rest.Wide:F2} m apart"

                      Expect.isGreaterThan
                          ready.Knee
                          (rest.Knee + 10.0f)
                          $"player {id} guards on knees bent only {ready.Knee:F0} degrees")
              testCase "men at rest do not all hold their hands alike, and move them without a jump" (fun _ ->
                  let rig, _ = loaded.Force()
                  let node name = Array.IndexOf(rig.Names, name)
                  let path = Path(2400, (fun _ -> 0.0f), (fun _ -> 0.0f), Vector2.Zero)
                  let source = path.Source(path.Ticks - 1)
                  let mutable hipsHeld = 0
                  let mutable hanging = 0
                  let mutable changes = 0
                  let mutable fastest = 0.0f

                  for id in [ 1; 4; 7 ] do
                      let matcher = matcher ()
                      let scratch = PoseScratch rig
                      let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                      let mutable previous = ValueNone
                      let mutable onHips = ValueNone

                      for tick in 160..2300 do
                          evaluate matcher path source (PlayerId id) (float tick) scratch palette
                          |> ignore

                          let wrist = scratch.World[node "hand.L"].Translation

                          match previous with
                          | ValueSome before -> fastest <- max fastest (Vector3.Distance(before, wrist))
                          | ValueNone -> ()

                          previous <- ValueSome wrist
                          // Hanging, the elbow is a forearm above the wrist; on the hip it is wide of it.
                          let elbow = scratch.World[node "forearm.L"].Translation
                          let held = abs (elbow.X - wrist.X) > 0.1f

                          if held then
                              hipsHeld <- hipsHeld + 1
                          else
                              hanging <- hanging + 1

                          match onHips with
                          | ValueSome before when before <> held -> changes <- changes + 1
                          | _ -> ()

                          onHips <- ValueSome held

                  Expect.isGreaterThan hipsHeld 200 "hands spend time on the hips"
                  Expect.isGreaterThan hanging hipsHeld "hands hang more than they rest on the hips"
                  Expect.isGreaterThan changes 1 "hands move from one place to the other"
                  // 3 m/s in a tick of 1/40 s: a hand put on the hip, not thrown there.
                  Expect.isLessThan fastest 0.075f $"a resting wrist moved {fastest:F3} m in one tick")
              testCase "the pose of an instant does not depend on the frame rate it is drawn at" (fun _ ->
                  let rig, _ = loaded.Force()
                  let source = varied.Source(varied.Ticks - 1)

                  let drawn step =
                      let matcher = matcher ()
                      let scratch = PoseScratch rig
                      let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                      let mutable time = 0.0

                      while time < 330.0 do
                          evaluate matcher varied source actor time scratch palette |> ignore
                          time <- time + step

                      evaluate matcher varied source actor 330.25 scratch palette |> ignore
                      Array.copy palette

                  let reference = drawn 0.67

                  for step in [ 0.17; 0.28; 1.33; 5.3 ] do
                      Expect.sequenceEqual (drawn step) reference $"drawn every {step} ticks")
              testCase "a seek lands on a standing, finite pose near the one of continuous play" (fun _ ->
                  let rig, _ = loaded.Force()
                  let warm = matcher ()
                  let source = varied.Source(varied.Ticks - 1)
                  let scratch = PoseScratch rig
                  let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                  let mutable time = 0.0

                  for probe in [ 90.0; 140.5; 300.0; 333.25 ] do
                      while time < probe do
                          evaluate warm varied source actor time scratch palette |> ignore
                          time <- time + 0.37

                      evaluate warm varied source actor probe scratch palette |> ignore
                      let coldScratch = PoseScratch rig
                      let coldPalette = Array.create rig.JointNodes.Length Matrix4x4.Identity

                      evaluate (matcher ()) varied source actor probe coldScratch coldPalette
                      |> ignore

                      // The stride clock is Core's, so both are at the same point of a stride of the same speed; which
                      // capture shows it may differ.
                      Expect.isLessThan
                          (Vector3.Distance(
                              scratch.World[rig.Pelvis].Translation,
                              coldScratch.World[rig.Pelvis].Translation
                          ))
                          0.12f
                          $"the hips after a seek to {probe}"

                      let head = coldScratch.World[rig.Head].Translation
                      Expect.isGreaterThan head.Y 1.3f $"he is on his feet after a seek to {probe}"
                      Expect.all coldPalette (fun m -> Single.IsFinite m.M11 && Single.IsFinite m.M42) "finite")
              testCase "switches and chain hand-overs never pop a joint" (fun _ ->
                  let rig, _ = loaded.Force()
                  let matcher = matcher ()
                  let source = varied.Source(varied.Ticks - 1)
                  let scratch = PoseScratch rig
                  let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                  let older = Array.create rig.Bind.Length Vector3.Zero
                  let previous = Array.create rig.Bind.Length Vector3.Zero
                  let mutable switches = 0
                  let mutable fastest = 0.0f
                  let mutable sharpest = 0.0f
                  let mutable sharpestAt = ""
                  let mutable last = None
                  let mutable samples = 0
                  let mutable time = 8.0

                  while time < 460.0 do
                      let pose, rootPosition, facing =
                          evaluate matcher varied source actor time scratch palette

                      if pose.Switched then
                          switches <- switches + 1

                      for node = 0 to rig.Bind.Length - 1 do
                          let world =
                              Vector3.Transform(scratch.World[node].Translation, Matrix4x4.CreateRotationY facing)
                              + rootPosition

                          if samples >= 2 then
                              fastest <- max fastest (Vector3.Distance(world, previous[node]))
                              let jerk = (world - previous[node] - (previous[node] - older[node])).Length()

                              if jerk > sharpest then
                                  sharpest <- jerk
                                  sharpestAt <- $"{rig.Names[node]} at tick {time:F2}: {last} -> {pose}"

                          older[node] <- previous[node]
                          previous[node] <- world

                      samples <- samples + 1
                      last <- Some pose
                      time <- time + 0.25

                  Expect.isGreaterThan switches 0 "the varied path must exercise switches"
                  // A quarter tick is 1/160 s. 0.125 m in it is 20 m/s, beyond any limb of a sprinting footballer.
                  Expect.isLessThan fastest 0.125f $"largest joint step {fastest:F3} m"
                  // A pop is a discontinuity, not speed: 0.03 m of second difference is ~1200 m/s², several times a
                  // sprinting foot's real peak acceleration, while a visible snap of a few centimetres exceeds it.
                  Expect.isLessThan sharpest 0.03f $"sharpest joint change {sharpest:F3} m, {sharpestAt}")
              testCase "a planted sole stays where it landed" (fun _ ->
                  let rig, _ = loaded.Force()
                  let matcher = matcher ()
                  let path = steady 4.0f
                  let source = path.Source(path.Ticks - 1)
                  let scratch = PoseScratch rig
                  let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                  let landed = Array.create 2 (ValueNone: struct (Vector3 * float) voption)
                  let mutable worst = 0.0f
                  let mutable worstAt = ""
                  let mutable locked = 0
                  let mutable time = 80.0

                  while time < 360.0 do
                      let pose, rootPosition, facing =
                          evaluate matcher path source actor time scratch palette

                      for foot, weight, leg in [ 0, pose.LeftGround, rig.LeftLeg; 1, pose.RightGround, rig.RightLeg ] do
                          if weight >= 1.0f then
                              let sole = soleWorld scratch.World leg rootPosition facing
                              locked <- locked + 1

                              match landed[foot] with
                              | ValueSome(struct (first, since)) ->
                                  let drift = Vector3.Distance(first, sole)

                                  if drift > worst then
                                      worst <- drift
                                      worstAt <- $"foot {foot} planted at {since:F2}, now {time:F2}: {pose}"
                              | ValueNone -> landed[foot] <- ValueSome(struct (sole, time))
                          else
                              landed[foot] <- ValueNone

                      time <- time + 0.25

                  Expect.isGreaterThan locked 100 "the run must plant its feet"
                  Expect.isLessThan worst 0.01f $"planted sole drifted {worst:F4} m, {worstAt}")
              // A jog's and a sprint's stances: the authored cycles cover both.
              for speed in [ 4.0f; 8.5f ] do
                  testCase $"at {speed} m/s a foot the clip plants does not slide on the pitch" (fun _ ->
                      let rig, db = loaded.Force()
                      let matcher = matcher ()
                      let path = steady speed
                      let source = path.Source(path.Ticks - 1)
                      let scratch = PoseScratch rig
                      let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                      let landed = Array.create 2 (ValueNone: Vector2 voption)
                      let mutable worst = 0.0f
                      let mutable worstAt = ""
                      let mutable planted = 0
                      let mutable time = 80.0

                      while time < 360.0 do
                          let pose, rootPosition, facing =
                              evaluate matcher path source actor time scratch palette

                          for foot, leg in [ 0, rig.LeftLeg; 1, rig.RightLeg ] do
                              // Only sliding is judged: the sole settles as the forefoot landing rolls flat.
                              let weight = if foot = 0 then pose.LeftGround else pose.RightGround

                              if db.Contacts[int pose.Frame] &&& (1uy <<< foot) <> 0uy && weight >= 1.0f then
                                  let sole = soleWorld scratch.World leg rootPosition facing
                                  let ground = Vector2(sole.X, sole.Z)
                                  planted <- planted + 1

                                  match landed[foot] with
                                  | ValueSome first ->
                                      let slide = Vector2.Distance(first, ground)

                                      if slide > worst then
                                          worst <- slide
                                          worstAt <- $"foot {foot} at {time:F2}: {pose}"
                                  | ValueNone -> landed[foot] <- ValueSome ground
                              else
                                  landed[foot] <- ValueNone

                          time <- time + 0.25

                      Expect.isGreaterThan planted 60 "the run must plant its feet"
                      Expect.isLessThan worst 0.01f $"planted sole slid {worst:F4} m, {worstAt}")
              // Timing is only meaningful without the rest of the suite competing for the same cores.
              testCase
                  "a run follows Core's stride clock, so the support foot is planted when Core touches the ball"
                  (fun _ ->
                      let _, db = loaded.Force()

                      // Both clock offsets must be followed: a pose that happened to agree with one would fail the other.
                      for offset in [ 0.0f; 0.5f ] do
                          let matcher = matcher ()
                          let path = Path(400, (fun _ -> 4.5f), (fun _ -> 0.0f), Vector2.Zero, offset)
                          let source = path.Source(path.Ticks - 1)
                          let rig, _ = loaded.Force()
                          let scratch = PoseScratch rig
                          let palette = Array.create rig.Bind.Length Matrix4x4.Identity
                          let errors = ResizeArray<float32>()
                          let mutable supported, touches = 0, 0

                          for tick in 120..380 do
                              let pose, _, _ = evaluate matcher path source actor (float tick) scratch palette
                              let captured = matcher.Features.Phase[int pose.Frame]

                              Expect.isFalse
                                  (Single.IsNaN captured)
                                  $"tick {tick}: a run is matched to striding capture"

                              let core = path.Root(actor, tick).GaitPhase
                              let gap = core - captured
                              errors.Add(abs (gap - MathF.Round gap))

                              // Core's touch point is CarryTouchPhase after a strike; the striking foot must be planted.
                              let sinceStrike = core - MathF.Floor(core * 2.0f) * 0.5f
                              let touch = float32 BalanceConfig.defaultGait.CarryTouchPhase

                              if abs (sinceStrike - touch) < 0.04f then
                                  touches <- touches + 1
                                  let bit = if core < 0.5f then 1uy else 2uy

                                  if db.Contacts[int pose.Frame] &&& bit <> 0uy then
                                      supported <- supported + 1

                          let mean = Seq.average errors
                          Expect.isLessThan mean 0.08f $"offset {offset}: mean phase gap {mean:F3} cycles"
                          Expect.isLessThan (Seq.max errors) 0.2f $"offset {offset}: worst phase gap"
                          Expect.isGreaterThan touches 10 "the run passes many touch points"

                          Expect.isGreaterThanOrEqual
                              (float supported / float touches)
                              0.9
                              $"offset {offset}: support foot planted at {supported}/{touches} touch points")
              testCase
                  "captured kicks are found for both feet, and each mirror strikes like its source with the other foot"
                  (fun _ ->
                      let rig, db = loaded.Force()
                      let config = MatchingConfig.defaultConfig

                      let mirrored =
                          match MotionFeatures.withMirroredActions db rig config.MirrorFamilies with
                          | Ok value -> value
                          | Error error -> failtestf "mirroring failed: %s" error

                      let features =
                          match MotionFeatures.build mirrored rig config with
                          | Ok value -> value
                          | Error error -> failtestf "features failed: %s" error

                      let named (strike: MotionStrike) = mirrored.Clips[strike.Clip]

                      let sources =
                          features.Strikes
                          |> Array.filter (fun strike -> not ((named strike).Name.EndsWith "~mirror"))

                      Expect.isNonEmpty sources "the capture holds kicks"

                      for foot in 0..1 do
                          Expect.exists features.Strikes (fun strike -> strike.Foot = foot) $"foot {foot} has a kick"

                      for source in sources do
                          let clip = named source

                          let twin =
                              features.Strikes
                              |> Array.tryFind (fun strike ->
                                  (named strike).Name = clip.Name + "~mirror"
                                  && strike.Contact - (named strike).Start = source.Contact - clip.Start)

                          match twin with
                          | None -> failtestf "%s has no mirrored strike on frame %d" clip.Name source.Contact
                          | Some twin ->
                              Expect.equal
                                  twin.Foot
                                  (1 - source.Foot)
                                  $"{clip.Name}: the mirror strikes with the other foot"

                              Expect.floatClose
                                  { absolute = 0.05; relative = 0.01 }
                                  (float twin.FootSpeed)
                                  (float source.FootSpeed)
                                  $"{clip.Name}: the mirror swings as fast")
              testCase "reflecting a reflected kick gives back the captured motion" (fun _ ->
                  let rig, db = loaded.Force()
                  let config = MatchingConfig.defaultConfig

                  let reflect database =
                      match MotionFeatures.withMirroredActions database rig config.MirrorFamilies with
                      | Ok value -> value
                      | Error error -> failtestf "mirroring failed: %s" error

                  let once = reflect db
                  let twice = reflect once
                  let joints = db.DrivenJoints.Length

                  for clip in
                      db.Clips
                      |> Array.filter (fun clip -> Array.contains clip.Family config.MirrorFamilies) do
                      let back =
                          twice.Clips
                          |> Array.find (fun other -> other.Name = clip.Name + "~mirror~mirror")

                      for offset in 0 .. clip.Count - 1 do
                          let a = clip.Start + offset
                          let b = back.Start + offset

                          Expect.floatClose Accuracy.low (float twice.Yaw[b]) (float db.Yaw[a]) $"{clip.Name} yaw"

                          Expect.isLessThan
                              (Vector3.Distance(twice.Pelvis[b], db.Pelvis[a]))
                              1e-3f
                              $"{clip.Name} pelvis at {offset}"

                          Expect.equal twice.Contacts[b] db.Contacts[a] $"{clip.Name} contacts at {offset}"

                          for joint = 0 to joints - 1 do
                              let dot = abs (Quaternion.Dot(twice.Rotation(b, joint), db.Rotation(a, joint)))

                              Expect.isGreaterThan dot 0.9999f $"{clip.Name} joint {joint} at {offset}")
              testCase "an announced strike plays a captured kick whose contact lands on Core's commit" (fun _ ->
                  let rig, _ = loaded.Force()
                  let matcher = matcher ()
                  let path = Path(400, (fun _ -> 4.0f), (fun _ -> 0.0f), Vector2.Zero)
                  let commit = 240

                  let strike = touchAt path commit 1 MotionFamily.FootStrike 22.0f
                  let source = path.SourceWith [| strike |]
                  let scratch = PoseScratch rig
                  let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                  let mutable atCommit = ValueNone
                  let mutable time = 0.0

                  while time <= float commit do
                      let pose, _, _ = evaluate matcher path source actor time scratch palette

                      if time = float commit then
                          atCommit <- ValueSome pose

                      time <- time + 0.5

                  match atCommit with
                  | ValueNone -> failtest "no pose at the commit"
                  | ValueSome pose ->
                      let features = matcher.Features
                      let clip = features.ClipOf[int pose.Frame]

                      let played =
                          features.Strikes
                          |> Array.tryFind (fun candidate -> candidate.Clip = clip && candidate.Foot = 1)

                      match played with
                      | None -> failtestf "frame %.1f is not a right-foot kick" pose.Frame
                      | Some played ->
                          Expect.isLessThanOrEqual
                              (abs (pose.Frame - float32 played.Contact))
                              1.5f
                              $"contact frame {played.Contact}, played {pose.Frame} at the commit"

                          Expect.equal matcher.Strikes 1L "one announcement, one kick")
              testCase
                  "the ball's speed and line choose the kick, and the boot meets the ball under upright hips"
                  (fun _ ->
                      let rig, _ = loaded.Force()
                      let commit = 240
                      let scratch = PoseScratch rig
                      let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity

                      for speed in [ 0.0f; 3.0f; 5.5f ] do
                          for power, kind in [ 9.0f, "pass"; 16.0f, "firm"; 26.0f, "drive" ] do
                              for degrees in [ 0.0f; 80.0f; -80.0f; 130.0f ] do
                                  let matcher = matcher ()
                                  let path = steady speed
                                  let line = degrees * MathF.PI / 180.0f
                                  let outgoing = Vector3(MathF.Cos line, 0.0f, MathF.Sin line) * power

                                  let touch =
                                      { touchAt path commit 1 MotionFamily.FootStrike power with
                                          Outgoing = outgoing }

                                  let source = path.SourceWith [| touch |]
                                  let name = $"{speed} m/s, {power} m/s at {degrees} degrees"

                                  // A quarter of a second before the touch the body is already on its way round.
                                  for time in commit - 60 .. commit do
                                      evaluate matcher path source actor (float time) scratch palette |> ignore

                                  let pose, rootPosition, facing =
                                      evaluate matcher path source actor (float commit) scratch palette

                                  let clip = matcher.ClipName pose.Clip
                                  Expect.stringStarts clip kind $"{name}: played {clip}"

                                  let place (point: Vector3) =
                                      Vector3.Transform(point, Matrix4x4.CreateRotationY facing) + rootPosition

                                  let ankle = scratch.World[rig.RightLeg.End]

                                  let boot =
                                      [| rig.RightLeg.Socket; rig.RightLeg.BallSocket |]
                                      |> Array.map (fun socket ->
                                          Vector3.Distance(
                                              place (ankle.Translation + Vector3.TransformNormal(socket, ankle)),
                                              touch.Centre
                                          ))
                                      |> Array.min

                                  Expect.isLessThan boot 0.24f $"{name}: the boot is on the ball"

                                  let hips = scratch.World[rig.RightLeg.Upper].Translation.Y
                                  Expect.isGreaterThan hips 0.8f $"{name}: hips {hips:F2} m up"

                                  let across =
                                      scratch.World[rig.LeftLeg.Upper].Translation
                                      - scratch.World[rig.RightLeg.Upper].Translation

                                  let ahead =
                                      Vector3.TransformNormal(
                                          Vector3.Cross(across, Vector3.UnitY),
                                          Matrix4x4.CreateRotationY facing
                                      )

                                  let off =
                                      Vector3.Dot(Vector3.Normalize ahead, Vector3.Normalize outgoing) |> MathF.Acos

                                  // A clip played right across the body leaves its hips up to 48 degrees open; unturned they
                                  // would be 80 or 130 off.
                                  Expect.isLessThan off 0.9f $"{name}: the hips face the ball's line, {off:F2} rad off")
              yield!
                  [ for speed, foot, expectPlayed in
                        [ 0.0f, 1, true; 1.5f, 0, true; 3.0f, 1, true; 5.5f, 0, true; 8.5f, 1, false ] ->
                        let side = if foot = 0 then "left" else "right"

                        testCase
                            $"a {side}-foot reception announced at {speed} m/s plays an authored reception only within its pace"
                            (fun _ ->
                                let rig, _ = loaded.Force()
                                let matcher = matcher ()
                                let path = Path(400, (fun _ -> speed), (fun _ -> 0.0f), Vector2.Zero)
                                let commit = 240

                                let source =
                                    path.SourceWith [| touchAt path commit foot MotionFamily.Reception 0.0f |]

                                let scratch = PoseScratch rig
                                let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                                let mutable atCommit = ValueNone
                                let mutable time = 0.0

                                while time <= float commit do
                                    let pose, _, _ = evaluate matcher path source actor time scratch palette

                                    if time = float commit then
                                        atCommit <- ValueSome pose

                                    time <- time + 0.5

                                let features = matcher.Features

                                match atCommit with
                                | ValueNone -> failtest "no pose at the commit"
                                | ValueSome pose ->
                                    let played =
                                        features.Strikes
                                        |> Array.tryFind (fun candidate ->
                                            candidate.Family = MotionFamily.Reception
                                            && candidate.Clip = features.ClipOf[int pose.Frame]
                                            && candidate.Foot = foot)

                                    if not expectPlayed then
                                        // A sprinting receiver past every reception clip's pace keeps his own stride
                                        // rather than skating on a slower clip.
                                        Expect.isNone played "an out-of-pace receiver keeps his own stride"
                                        Expect.equal matcher.Strikes 0L "no reception is played"
                                    else
                                        match played with
                                        | None -> failtestf "frame %.1f is not a %s-foot reception" pose.Frame side
                                        | Some played ->
                                            Expect.isLessThanOrEqual
                                                (abs (pose.Frame - float32 played.Contact))
                                                1.5f
                                                $"touch frame {played.Contact}, played {pose.Frame} at the commit"

                                            Expect.equal matcher.Strikes 1L "one announcement, one reception") ]
              testCase "ball touches reaching away from the captured foot never swing the knee" (fun _ ->
                  let rig, _ = loaded.Force()
                  let matcher = matcher ()
                  let path = Path(900, (fun _ -> 2.0f), (fun _ -> 0.0f), Vector2.Zero)

                  // Touches every 37 ticks land at every phase of the captured stride, the planted and nearly straight
                  // leg included. Each reaches ahead and out to the right of the run, in the viewer's axes (Y up;
                  // heading 0 runs along +X, so the right is +Z), where no captured stride puts the foot.
                  let touches =
                      [| for k in 0..11 ->
                             let commit = 200 + 37 * k
                             let at = MotionInput.vector (path.Root(actor, commit).Position)

                             let ball =
                                 at
                                 + Vector3(0.28f + 0.03f * float32 (k % 4), 0.11f, 0.14f + 0.04f * float32 (k % 3))

                             { TaskId = uint64 (100 + k)
                               Actor = actor
                               LeftFoot = false
                               Family = MotionFamily.Dribble
                               Surface = TouchSurface.Outside
                               Tick = commit
                               Point = ball - Vector3(0.1f, 0.03f, 0.0f)
                               Centre = ball
                               Incoming = Vector3(3.5f, 0.0f, 0.0f)
                               Outgoing = Vector3(4.0f, 0.0f, 0.0f) } |]

                  let source = path.SourceWith touches
                  let scratch = PoseScratch rig
                  let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                  let frame = 40.0 / 60.0
                  let seconds = float32 (frame * float animation.TickSeconds)
                  let knees = ResizeArray<struct (float * Vector3)>()
                  let mutable reach = 0.0f
                  let mutable time = 180.0

                  while time <= 640.0 do
                      let _, rootPosition, facing =
                          evaluate matcher path source actor time scratch palette

                      let place (point: Vector3) =
                          Vector3.Transform(point, Matrix4x4.CreateRotationY facing) + rootPosition

                      knees.Add(struct (time, place scratch.World[rig.RightLeg.Lower].Translation))

                      // The task carries the boot from its sole to its ball socket for the contact.
                      let boot =
                          let ending = scratch.World[rig.RightLeg.End]

                          [| rig.RightLeg.Socket; rig.RightLeg.BallSocket |]
                          |> Array.map (fun socket ->
                              place (ending.Translation + Vector3.TransformNormal(socket, ending)))

                      for touch in touches do
                          if abs (time - float touch.Tick) < frame / 2.0 then
                              reach <-
                                  max
                                      reach
                                      (boot
                                       |> Array.map (fun point -> Vector3.Distance(point, touch.Point))
                                       |> Array.min)

                      time <- time + frame

                  Expect.isLessThan reach 0.12f "every touch brings the boot to its ball"

                  let struct (at, worst) =
                      Seq.init (knees.Count - 2) (fun i ->
                          let struct (_, a) = knees[i]
                          let struct (t, b) = knees[i + 1]
                          let struct (_, c) = knees[i + 2]
                          struct (t, (c - 2.0f * b + a).Length() / (seconds * seconds)))
                      |> Seq.maxBy (fun (struct (_, value)) -> value)

                  // A knee swung about the leg by its pole reached 1000 to 1600 m/s² here.
                  Expect.isLessThan worst 700.0f $"knee acceleration {worst:F0} m/s² at tick {at:F2}")
              testSequenced
              <| testCase "twenty-two players are matched within the frame budget" (fun _ ->
                  let rig, _ = loaded.Force()
                  let matcher = matcher ()

                  let paths =
                      Array.init 22 (fun i ->
                          Path(
                              1200,
                              (fun t -> 2.0f + 4.0f * MathF.Sin(t * 0.7f + float32 i)),
                              (fun t -> 0.6f * MathF.Sin(t * 0.4f + float32 i)),
                              Vector2(float32 i * 3.0f, 0.0f)
                          ))

                  let sources = paths |> Array.map (fun path -> path.Source(path.Ticks - 1))
                  let scratch = PoseScratch rig
                  let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
                  let frame = 40.0 / 60.0

                  let run first last =
                      let mutable time = first

                      while time < last do
                          for i = 0 to 21 do
                              evaluate matcher paths[i] sources[i] (PlayerId(i + 1)) time scratch palette
                              |> ignore

                          time <- time + frame

                  run 0.0 200.0

                  // Other suites run in parallel and preemption only ever adds time, so the fastest of several
                  // equal windows measures the matcher; one long window failed the same code on a busy machine.
                  let window = 160.0

                  let perFrame =
                      [ for start in 200.0 .. window .. 1000.0 - window ->
                            let clock = Stopwatch.StartNew()
                            run start (start + window)
                            clock.Elapsed.TotalMilliseconds / (window / frame) ]
                      |> List.min

                  // An eighth of the 16.7 ms frame: the renderer keeps the rest, and the margin absorbs machine and
                  // load variance that a tighter bound turned into failures of unchanged code.
                  Expect.isLessThan perFrame 2.0 $"{perFrame:F3} ms per 60 Hz frame for 22 players") ]
