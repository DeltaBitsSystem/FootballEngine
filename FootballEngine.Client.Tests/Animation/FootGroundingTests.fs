namespace FootballEngine.Client.Tests.Animation

open FootballEngine

open System
open System.IO
open System.Numerics
open Expecto
open FootballEngine.Client.Animation
open FootballEngine.Client.Match3D
open FootballEngine.Core.Match

/// How a matched athlete meets the grass, judged on the shipped rig, capture and mesh: his drawn height, how far his
/// planted soles sit from the turf and how level they lie, and how far each foot turns against its shin. Every
/// measure here is plain geometry on the solved joints and the skinned mesh, not the solver's own decomposition.
module FootGroundingTests =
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
             | Ok db -> character, db
             | Error error -> failtestf "motion database failed validation: %A" error)

    let private matcher () =
        let character, db = loaded.Force()

        match MotionMatcher.Create(db, character.Rig, animation, MatchingConfig.defaultConfig) with
        | Ok matcher -> matcher
        | Error error -> failtestf "matcher rejected the shipped assets: %s" error

    /// A root path at a given stature: speed (m/s) and turn rate (rad/s) over seconds, stride clock from Core's law.
    type private Path(morphology: PhysicalMorphology, ticks: int, speed: float32 -> float32, turn: float32 -> float32) =
        let dt = animation.TickSeconds
        let positions = Array.zeroCreate<Vector2> ticks
        let headings = Array.zeroCreate<float32> ticks
        let phases = Array.zeroCreate<float32> ticks

        do
            let mutable position = Vector2.Zero
            let mutable heading = 0.0f
            let mutable phase = 0.0

            for tick = 0 to ticks - 1 do
                positions[tick] <- position
                headings[tick] <- heading
                phases[tick] <- float32 (Gait.wrap phase)
                let seconds = float32 tick * dt

                phase <-
                    phase
                    + Gait.cyclesPerSecond BalanceConfig.defaultGait morphology (float (speed seconds))
                      * float dt

                heading <- heading + turn seconds * dt
                position <- position + Vector2(MathF.Cos heading, MathF.Sin heading) * (speed seconds * dt)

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
              Morphology = morphology
              Active = true }

        member _.Ticks = ticks

        member this.RenderRoot(actor, time: float) =
            let tick = int (floor time)
            let a = this.Root(actor, tick)
            let b = this.Root(actor, tick + 1)
            let u = float32 (time - floor time)

            Vector3.Lerp(MotionInput.vector a.Position, MotionInput.vector b.Position, u),
            MotionInput.facing (a.Facing + (b.Facing - a.Facing) * u)

        member this.Source =
            { new IMotionPlanSource with
                member _.TryCopyPlan(actor, time, plan) =
                    let tick = min (ticks - 1) time.Tick

                    if tick < 0 then
                        false
                    else
                        plan <- ActorPlanner.initialize animation tick (this.Root(actor, tick))
                        true

                member _.TryTouch(_, _, _, _, _) = false }

    let private actor = PlayerId 9

    let private morphology heightCm =
        PhysicalMorphology.ofStature (float32 heightCm / 100.0f) 75.0f ContactFoot.Right

    /// One evaluated instant: the weight on each foot, the actor-local joint frames and the skinning palette.
    [<Struct>]
    type private Sample =
        { Time: float
          LeftGround: float32
          RightGround: float32
          Frame: int
          World: Matrix4x4[]
          Palette: Matrix4x4[] }

    let private run (path: Path) (first: float) (last: float) (step: float) =
        let character, _ = loaded.Force()
        let rig = character.Rig
        let matcher = matcher ()
        let scratch = PoseScratch rig
        let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity

        [| let mutable time = first

           while time <= last do
               let motion = MotionTime.ofTicks time
               let mutable plan = ActorPlanner.initialize animation 0 (path.Root(actor, 0))

               if not (path.Source.TryCopyPlan(actor, motion, &plan)) then
                   failtest "the plan source had no plan"

               let root, facing = path.RenderRoot(actor, time)

               match matcher.Evaluate(path.Source, plan, motion, root, facing, scratch, palette, 0) with
               | ValueSome pose ->
                   yield
                       { Time = time
                         LeftGround = pose.LeftGround
                         RightGround = pose.RightGround
                         Frame = int pose.Frame
                         World = Array.copy scratch.World
                         Palette = Array.copy palette }
               | ValueNone -> failtestf "matcher had no pose at tick %.2f" time

               time <- time + step |]

    /// Lowest and highest point of the skinned base body (boots included, optional parts left out), in metres above
    /// the actor's ground, exactly as the vertex stage places it from the palette.
    let private drawnExtent (palette: Matrix4x4[]) =
        let character, _ = loaded.Force()
        let batch = character.Batches[0]
        let range = character.PartRanges |> Array.find (fun range -> range.Part = 0)
        let mutable low = Single.MaxValue
        let mutable high = Single.MinValue

        for index = int range.FirstIndex to int (range.FirstIndex + range.IndexCount) - 1 do
            let vertex = batch.Vertices[int batch.Indices[index]]
            let joints = vertex.Joints
            let weights = vertex.Weights

            let skinned =
                Vector3.Transform(vertex.Position, palette[int joints.X]) * weights.X
                + Vector3.Transform(vertex.Position, palette[int joints.Y]) * weights.Y
                + Vector3.Transform(vertex.Position, palette[int joints.Z]) * weights.Z
                + Vector3.Transform(vertex.Position, palette[int joints.W]) * weights.W

            low <- min low skinned.Y
            high <- max high skinned.Y

        struct (low, high)

    let private degrees (radians: float32) = radians * 180.0f / MathF.PI

    let private soleUp (world: Matrix4x4[]) (leg: RigLimb) =
        Vector3.Normalize(Vector3.TransformNormal(leg.SocketNormal, world[leg.End]))

    /// Dorsiflexion of the foot against its shin (degrees, plantar flexion negative): the angle between the shin's
    /// knee-to-ankle line and the foot's length, less the right angle of a standing foot.
    let private dorsiflexion (world: Matrix4x4[]) (leg: RigLimb) =
        let shinDown =
            Vector3.Normalize(world[leg.End].Translation - world[leg.Lower].Translation)

        let footForward =
            Vector3.Normalize(Vector3.TransformNormal(leg.SocketForward, world[leg.End]))

        degrees (MathF.Acos(Math.Clamp(Vector3.Dot(shinDown, footForward), -1.0f, 1.0f)))
        - 90.0f

    /// How far the toes turn out of the knee's plane, about the shin (degrees, toe-out positive on either leg). The
    /// knee's plane holds the thigh and shin; its hinge is the thigh's.
    let private kneeToeOut (world: Matrix4x4[]) (leg: RigLimb) (mirror: float32) =
        let shinDown =
            Vector3.Normalize(world[leg.End].Translation - world[leg.Lower].Translation)

        let hinge =
            Vector3.Normalize(Vector3.TransformNormal(leg.HingeAxis, world[leg.Upper]))

        let knee = Vector3.Normalize(Vector3.Cross(shinDown, hinge))
        let foot = Vector3.TransformNormal(leg.SocketForward, world[leg.End])
        let foot = Vector3.Normalize(foot - shinDown * Vector3.Dot(foot, shinDown))

        mirror
        * degrees (MathF.Atan2(Vector3.Dot(shinDown, Vector3.Cross(knee, foot)), Vector3.Dot(knee, foot)))

    /// How far a foot points out from the body's forward line on the grass (degrees, toe-out positive). The
    /// actor-local frame faces +Z with the left side at +X.
    let private bodyToeOut (world: Matrix4x4[]) (leg: RigLimb) (mirror: float32) =
        let forward = Vector3.TransformNormal(leg.SocketForward, world[leg.End])
        -mirror * degrees (MathF.Atan2(forward.X, forward.Z))

    /// Lowest of the foot's ground points (midfoot, ball, and the sole under the ankle) above the grass, metres.
    let private lowestPoint (world: Matrix4x4[]) (leg: RigLimb) (stature: float32) =
        let ankle = world[leg.End]

        let height (offset: Vector3) =
            (ankle.Translation + Vector3.TransformNormal(offset * stature, ankle)).Y

        let under =
            leg.Socket - leg.SocketForward * Vector3.Dot(leg.Socket, leg.SocketForward)

        min (height leg.Socket) (min (height (FootContact.ball leg)) (height under))

    /// Sideways tilt of the sole about the foot's own heading (degrees): zero for a sole flat across its width.
    let private sideTilt (world: Matrix4x4[]) (leg: RigLimb) =
        let forward = Vector3.TransformNormal(leg.SocketForward, world[leg.End])
        let heading = Vector3(forward.X, 0.0f, forward.Z)

        if heading.LengthSquared() < 0.04f then
            0.0f
        else
            let lateral = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, heading))
            degrees (MathF.Asin(Math.Clamp(Vector3.Dot(soleUp world leg, lateral), -1.0f, 1.0f)))

    /// Pitch of the foot's length against the grass (degrees, toe down positive).
    let private footPitch (world: Matrix4x4[]) (leg: RigLimb) =
        let forward =
            Vector3.Normalize(Vector3.TransformNormal(leg.SocketForward, world[leg.End]))

        degrees (MathF.Asin(Math.Clamp(-forward.Y, -1.0f, 1.0f)))

    let private gaits =
        [ "idle", (fun (_: float32) -> 0.0f), 0.0f
          "walk", (fun _ -> 1.5f), 0.0f
          "jog", (fun _ -> 4.0f), 0.0f
          "sprint", (fun _ -> 7.0f), 0.0f ]

    let private manoeuvres =
        [ // A hard cut: 2 rad/s at 4 m/s.
          "turn", (fun (_: float32) -> 4.0f), 2.0f
          // A sprint that pulls up to a stand.
          "stop",
          (fun t ->
              if t < 2.0f then
                  6.0f
              else
                  max 0.0f (6.0f - 4.0f * (t - 2.0f))),
          0.0f ]

    let private legs =
        let character, _ = loaded.Force()
        [ 0, character.Rig.LeftLeg, -1.0f; 1, character.Rig.RightLeg, 1.0f ]

    let private ground (sample: Sample) foot =
        if foot = 0 then sample.LeftGround else sample.RightGround

    /// Every sample of every foot over 50 s of a path, with the foot's planted weight.
    let private feet heightCm (speed: float32 -> float32) (turn: float32) =
        let path = Path(morphology heightCm, 400, speed, (fun _ -> turn))

        [ for sample in run path 100.0 300.0 0.5 do
              for foot, leg, mirror in legs do
                  yield sample, foot, leg, mirror ]

    let private failures (rows: string list) =
        if not rows.IsEmpty then
            failtestf "%d failures, first ones:\n%s" rows.Length (rows |> List.truncate 12 |> String.concat "\n")

    let tests =
        testList
            "foot grounding"
            [ testCase "the scene shader draws the CPU skinning palette as it comes, with no second stature scale"
              <| fun _ ->
                  let shader =
                      ViewerShaders.source "StadiumScene"
                      |> Option.defaultWith (fun () -> failtest "StadiumScene")

                  // The palette already carries the player's stature; the dress once scaled the skinned body again.
                  Expect.isFalse (shader.Contains "stature") "the athlete vertex stage applies no stature of its own"

                  Expect.equal
                      AthleteDress.SlotVectors
                      11
                      "the dress slot holds colours and the build only, no stature vector"

              testCase "a 1.70 m and a 1.95 m player are drawn at their own height, soles on the grass"
              <| fun _ ->
                  let character, _ = loaded.Force()
                  // The rig as authored: bind pose, stature 1, skinned by the identity palette.
                  let bind = Array.create character.JointCount Matrix4x4.Identity
                  let struct (bindLow, bindHigh) = drawnExtent bind

                  Expect.floatClose
                      { absolute = 0.003; relative = 0.0 }
                      (float bindLow)
                      0.0
                      "the bind's studs touch the grass"
                  // Stature is measured barefoot; the boots' soles and studs stand him 1 to 2 cm taller.
                  Expect.isTrue
                      (bindHigh >= 1.80f && bindHigh <= 1.82f)
                      $"the rig is a 1.80 m player in boots ({bindHigh:F3} m)"

                  let standing heightCm =
                      let path = Path(morphology heightCm, 400, (fun _ -> 0.0f), (fun _ -> 0.0f))
                      let sample = (run path 200.0 200.0 1.0)[0]
                      drawnExtent sample.Palette

                  let struct (shortLow, shortHigh) = standing 170
                  let struct (tallLow, tallHigh) = standing 195
                  // The ratio says the whole body scales with the player, the bind says by how much: at ease he stands
                  // up straight in his boots, at most as tall as the bind.
                  Expect.floatClose
                      { absolute = 0.0; relative = 0.002 }
                      (float (tallHigh / 1.95f))
                      (float (shortHigh / 1.70f))
                      "standing height scales exactly with stature"

                  Expect.isTrue
                      (shortHigh / 1.70f > 0.975f && shortHigh / 1.70f <= bindHigh / 1.80f)
                      $"a 1.70 m player stands {shortHigh:F3} m, within his height and the slack of his stance"

                  // The sole's ground points stand on the grass; the boot's heel behind them may dip a few mm.
                  Expect.isTrue
                      (abs shortLow < 0.004f && abs tallLow < 0.004f)
                      $"both stand on the grass: lowest points {shortLow:F4} and {tallLow:F4} m"

              testCase "planted soles stand on the grass at every height and gait"
              <| fun _ ->
                  [ for heightCm in [ 165; 170; 195; 200 ] do
                        let stature = float32 heightCm / 180.0f

                        for name, speed, turn in gaits do
                            let rows = feet heightCm speed turn
                            let planted = rows |> List.filter (fun (s, foot, _, _) -> ground s foot >= 0.9f)
                            let share = float planted.Length / float rows.Length
                            // Standing holds both feet. A walk plants each foot most of its cycle, a jog's stance is
                            // a third of it and a sprint's a sixth, less the lock's engage and release ramps.
                            let needed =
                                match name with
                                | "idle" -> 0.99
                                | "walk" -> 0.3
                                | "jog" -> 0.1
                                | _ -> 0.05

                            if share < needed then
                                yield $"{heightCm} {name}: only {share:P0} of foot samples planted"

                            // Over a stance's ramps the foot eases between the capture and the grass by design;
                            // fully planted, it stands on it.
                            for sample, _, leg, _ in
                                planted |> List.filter (fun (s, foot, _, _) -> ground s foot >= 0.99f) do
                                let low = lowestPoint sample.World leg stature

                                if abs low > 0.004f then
                                    let w = sample.World
                                    let reach = Vector3.Distance(w[leg.Upper].Translation, w[leg.End].Translation)

                                    let limit =
                                        Vector3.Distance(w[leg.Upper].Translation, w[leg.Lower].Translation)
                                        + Vector3.Distance(w[leg.Lower].Translation, w[leg.End].Translation)

                                    yield
                                        $"{heightCm} {name} t {sample.Time:F1}: planted sole {low * 1000.0f:F1} mm off the grass slack {(limit - reach) * 1000.0f:F1} mm pitch {footPitch w leg:F0} pelvis {w[1].Translation.Y:F3}" ]
                  |> failures

              testCase "no sole sinks below the grass, planted or swinging, in gaits and manoeuvres"
              <| fun _ ->
                  [ for heightCm in [ 165; 200 ] do
                        let stature = float32 heightCm / 180.0f

                        for name, speed, turn in gaits @ manoeuvres do
                            for sample, _, leg, _ in feet heightCm speed turn do
                                let low = lowestPoint sample.World leg stature

                                if low < -0.004f then
                                    yield
                                        $"{heightCm} {name} t {sample.Time:F1}: sole {low * 1000.0f:F1} mm under the grass" ]
                  |> failures

              testCase "planted soles stay on the grass through the hard cut and the pull-up"
              <| fun _ ->
                  [ for heightCm in [ 165; 170; 195; 200 ] do
                        for name, speed, turn in manoeuvres do
                            let stature = float32 heightCm / 180.0f

                            let lows =
                                [ for sample, foot, leg, _ in feet heightCm speed turn do
                                      if ground sample foot >= 0.99f then
                                          yield lowestPoint sample.World leg stature ]

                            let lifted = lows |> List.filter (fun low -> low > 0.004f)
                            let highest = if lows.IsEmpty then 0.0f else List.max lows

                            // A lock the leg cannot reach in a 2 rad/s cut may lift a sole a centimetre for a tick
                            // or two, and the matcher reports it as an unreachable contact; a planted capture foot
                            // left at its captured height floated 3 to 8 cm through a pull-up.
                            if highest > 0.015f || lifted.Length > max 2 (lows.Length / 100) then
                                yield
                                    $"{heightCm} {name}: {lifted.Length} of {lows.Length} planted samples above 4 mm, highest {highest * 1000.0f:F0} mm" ]
                  |> failures

              testCase "a walking player always has a sole within three centimetres of the grass"
              <| fun _ ->
                  // Walking has no flight. The matcher blends captures whose steps are out of phase, and between two of
                  // them both feet once hung in the air on turns and changes of pace.
                  let walks =
                      [ for speed in [ 0.6f; 1.0f; 1.5f; 1.8f ] do
                            for turn in [ 0.0f; 1.5f; -2.5f ] do
                                yield $"{speed:F1} m/s turning {turn:F1}", (fun (_: float32) -> speed), turn
                        yield "a walk that keeps changing pace", (fun t -> 1.1f + 0.7f * MathF.Sin(2.0f * t)), 0.8f ]

                  failures
                      [ for name, speed, turn in walks do
                            let path = Path(morphology 180, 400, speed, (fun _ -> turn))

                            for sample in run path 60.0 380.0 0.5 do
                                let clearance =
                                    legs
                                    |> List.map (fun (_, leg, _) -> lowestPoint sample.World leg 1.0f)
                                    |> List.min

                                if clearance > 0.03f then
                                    yield $"{name} tick {sample.Time:F1}: both soles {clearance * 100.0f:F1} cm up" ]

              testCase "planting the feet never bobs the pelvis"
              <| fun _ ->
                  let character, _ = loaded.Force()
                  let pelvis = character.Rig.Pelvis
                  let dt = animation.TickSeconds * 0.5f

                  [ for heightCm in [ 165; 200 ] do
                        for name, speed, turn in gaits @ manoeuvres do
                            let path = Path(morphology heightCm, 400, speed, (fun _ -> turn))

                            let heights =
                                run path 100.0 300.0 0.5 |> Array.map (fun s -> s.World[pelvis].Translation.Y)

                            let worst =
                                [| for i in 1 .. heights.Length - 2 ->
                                       abs (heights[i + 1] - 2.0f * heights[i] + heights[i - 1]) / (dt * dt) |]
                                |> Array.max

                            // The captures' own pelvis peaks near 4 g in a pull-up and stays under 2 g in a walk; a
                            // drop that follows each stance ramp reached 20 to 36 g.
                            if worst > 50.0f then
                                yield $"{heightCm} {name}: pelvis accelerates {worst:F0} m/s2 vertically" ]
                  |> failures

              testCase "a planted sole lies level across its width, and flat unless it rolls through a step"
              <| fun _ ->
                  [ for heightCm in [ 170; 195 ] do
                        for name, speed, turn in gaits do
                            for sample, foot, leg, _ in feet heightCm speed turn do
                                if ground sample foot >= 0.9f then
                                    let tilt = sideTilt sample.World leg
                                    let pitch = footPitch sample.World leg
                                    let level = Vector3.Dot(soleUp sample.World leg, Vector3.UnitY)

                                    if abs tilt > 3.0f then
                                        yield
                                            $"{heightCm} {name} t {sample.Time:F1}: planted sole tilted {tilt:F1} deg sideways"

                                    // Heel strike and toe-off pitch the foot on purpose, and a short stance flattens it
                                    // only part way; a foot within 5 degrees of level, rolled at most 3, lies within 6.
                                    if abs pitch < 5.0f && level < MathF.Cos(6.0f * MathF.PI / 180.0f) then
                                        yield
                                            $"{heightCm} {name} t {sample.Time:F1}: flat foot's sole off level, dot {level:F4}" ]
                  |> failures

              testCase "ankles stay in their anatomical range through gaits, the hard cut and the pull-up"
              <| fun _ ->
                  [ for name, speed, turn in gaits @ manoeuvres do
                        for sample, foot, leg, mirror in feet 180 speed turn do
                            let flexion = dorsiflexion sample.World leg

                            // 40 degrees from the bind, which stands the foot a degree or two off square, plus the shin
                            // turn of the limit's last re-solve; plantar flexion 50.
                            if flexion > 45.0f || flexion < -55.0f then
                                yield
                                    $"{name} t {sample.Time:F1} foot {foot}: ankle at {flexion:F0} deg of dorsiflexion"

                            // The twist is read where the foot stands across the shin; a pointed foot has no yaw.
                            if ground sample foot >= 0.5f && abs flexion < 35.0f then
                                let out = kneeToeOut sample.World leg mirror

                                let degrees = 180.0f / MathF.PI
                                // The limits, plus the few degrees the last re-solve's shin turn can pass them by.
                                if
                                    out < -(animation.AnkleToeIn * degrees + 3.0f)
                                    || out > animation.AnkleToeOut * degrees + 6.0f
                                then
                                    yield
                                        $"{name} t {sample.Time:F1} foot {foot}: toes {out:F0} deg out of the knee's plane" ]
                  |> failures

              testCase "planted feet turn out a little, never in: 5 to 10 degrees standing, never in while running"
              <| fun _ ->
                  [ for name, speed, turn in gaits do
                        for sample, foot, leg, mirror in feet 180 speed turn do
                            if ground sample foot >= 0.9f then
                                let out = bodyToeOut sample.World leg mirror
                                // A small slack for the standing clamp's ease. A gait's feet keep their capture's
                                // heading: straight ahead within its 2 to 3 degrees of noise, or out, never in further.
                                let low, high = if name = "idle" then 4.5f, 10.5f else -3.0f, 20.0f

                                if out < low || out > high then
                                    yield
                                        $"{name} t {sample.Time:F1} foot {foot}: toes {out:F1} deg out of the body's line" ]
                  |> failures

              testCase "levelling a foot returns the captured frame in the air and a level sole when planted"
              <| fun _ ->
                  // A foot pitched 5 degrees toe down and rolled 20 degrees onto its outside edge.
                  let pitch = 5.0f * MathF.PI / 180.0f
                  let roll = 20.0f * MathF.PI / 180.0f
                  let forward = Vector3(0.0f, -MathF.Sin pitch, MathF.Cos pitch)
                  let up = Vector3(0.0f, MathF.Cos pitch, MathF.Sin pitch)
                  let lateral = Vector3.Cross(forward, up)
                  let rolled = up * MathF.Cos roll + lateral * MathF.Sin roll
                  let flat = MatchingConfig.defaultConfig.StanceFlatPitch

                  let struct (airUp, airForward) =
                      ConstraintSolve.levelFoot rolled forward 0.0f 0.0f flat

                  Expect.isLessThan (Vector3.Distance(airUp, rolled)) 1e-5f "in the air the captured sole stays"
                  Expect.isLessThan (Vector3.Distance(airForward, forward)) 1e-5f "and so does its heading"

                  let struct (plantedUp, plantedForward) =
                      ConstraintSolve.levelFoot rolled forward 1.0f 1.0f flat

                  // Within a degree: the pitch goes smoothly, so nothing whips the shin as the heel starts to rise.
                  Expect.isGreaterThan (Vector3.Dot(plantedUp, Vector3.UnitY)) 0.99985f "planted, the sole is level"
                  // Its heading is its lateral axis': that one stays level when a steep toe-off points the foot down.
                  let across = Vector3.Cross(forward, rolled)
                  let heading = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, across))
                  Expect.isLessThan (Vector3.Distance(plantedForward, heading)) 0.04f "and the foot keeps its heading"

                  // A toe-off pitched 35 degrees keeps all but a few of them over the ball; only the edge roll goes.
                  let toeOff = 35.0f * MathF.PI / 180.0f
                  let forward = Vector3(0.0f, -MathF.Sin toeOff, MathF.Cos toeOff)
                  let up = Vector3(0.0f, MathF.Cos toeOff, MathF.Sin toeOff)
                  let struct (_, kept) = ConstraintSolve.levelFoot up forward 1.0f 1.0f flat
                  Expect.isLessThan (Vector3.Distance(kept, forward)) 0.1f "a toe-off keeps its pitch"

              testCase
                  "the ankle limit turns an over-flexed foot back to its range about the ankle, and leaves one in range"
              <| fun _ ->
                  let character, _ = loaded.Force()
                  let rig = character.Rig
                  let world = Array.create rig.Bind.Length Matrix4x4.Identity

                  for node = 0 to rig.Bind.Length - 1 do
                      let pose = rig.Bind[node]

                      let local =
                          Matrix4x4.CreateFromQuaternion pose.Rotation
                          * Matrix4x4.CreateTranslation pose.Translation

                      world[node] <-
                          if rig.Parents[node] < 0 then
                              local
                          else
                              local * world[rig.Parents[node]]

                  let leg = rig.LeftLeg
                  let frame = ConstraintSolve.ankleFrame (Array.copy world) leg
                  Expect.isFalse (ConstraintSolve.limitAnkle rig world leg frame animation) "the bind is in range"

                  // Fold the foot 60 degrees up onto the shin and 30 degrees inward, about the ankle.
                  let ankle = world[leg.End].Translation

                  let hinge =
                      Vector3.Normalize(Vector3.TransformNormal(leg.HingeAxis, world[leg.Upper]))

                  let fold =
                      Matrix4x4.CreateTranslation(-ankle)
                      * Matrix4x4.CreateFromAxisAngle(hinge, -60.0f * MathF.PI / 180.0f)
                      * Matrix4x4.CreateFromAxisAngle(Vector3.UnitY, -30.0f * MathF.PI / 180.0f)
                      * Matrix4x4.CreateTranslation(ankle)

                  for node = leg.End to rig.DescendantEnds[leg.End] do
                      world[node] <- world[node] * fold

                  let folded = dorsiflexion world leg
                  Expect.isGreaterThan folded 50.0f $"the fold is past the range ({folded:F0} deg)"
                  Expect.isTrue (ConstraintSolve.limitAnkle rig world leg frame animation) "the limit acts"
                  let held = dorsiflexion world leg
                  let limit = animation.AnkleDorsiflexion * 180.0f / MathF.PI
                  // The limit from the bind, which stands the foot a degree or two off square to the shin.
                  Expect.isLessThan held (limit + 2.5f) $"the foot is back within its dorsiflexion ({held:F1} deg)"
                  Expect.isGreaterThan held (limit - 5.0f) "held near the limit, not reset to the bind"
                  let out = kneeToeOut world leg -1.0f
                  Expect.isGreaterThan out -3.0f $"and no longer turned in against the knee ({out:F0} deg)"
                  Expect.isLessThan (Vector3.Distance(world[leg.End].Translation, ankle)) 1e-5f "the ankle stays put"

              testCase "feet never cross through each other on tight cuts or idle, and idle keeps an athletic base"
              <| fun _ ->
                  let character, _ = loaded.Force()
                  let rig = character.Rig

                  let soleOf (world: Matrix4x4[]) (leg: RigLimb) (stature: float32) =
                      world[leg.End].Translation
                      + Vector3.TransformNormal(leg.Socket * stature, world[leg.End])

                  let crossings =
                      [ for heightCm in [ 170; 195 ] do
                            let stature = float32 heightCm / 180.0f

                            for name, speed, turn in
                                [ "idle", (fun _ -> 0.0f), 0.0f
                                  "hard cut", (fun _ -> 5.0f), 2.5f
                                  "pull-up", (fun s -> max 0.0f (6.5f - s * 4.0f)), 1.5f ] do
                                for sample, footIndex, _, _ in feet heightCm speed turn do
                                    if footIndex = 0 then
                                        let left = soleOf sample.World rig.LeftLeg stature
                                        let right = soleOf sample.World rig.RightLeg stature
                                        let dz = abs (left.Z - right.Z)
                                        let dy = abs (left.Y - right.Y)
                                        let sep = left.X - right.X

                                        if dz < 0.16f * stature && dy < 0.10f * stature && sep < 0.10f * stature then
                                            yield
                                                $"{heightCm} {name} t {sample.Time:F1}: crossed soles sep {sep * 100.0f:F1} cm" ]

                  Expect.isEmpty crossings (String.concat "\n" (List.truncate 10 crossings))

                  // Standing still holds a shoulder-width athletic base rather than feet glued together.
                  let idleSamples = feet 180 (fun _ -> 0.0f) 0.0f

                  let minIdleWidth =
                      idleSamples
                      |> List.choose (fun (s, footIndex, _, _) ->
                          if footIndex = 0 then
                              Some((soleOf s.World rig.LeftLeg 1.0f).X - (soleOf s.World rig.RightLeg 1.0f).X)
                          else
                              None)
                      |> List.min

                  Expect.isGreaterThan minIdleWidth 0.20f $"idle stance too narrow ({minIdleWidth * 100.0f:F1} cm)"

              testCase "standing players at kickoff hold distinct organic poses instead of cloned statues"
              <| fun _ ->
                  let character, _ = loaded.Force()
                  let rig = character.Rig
                  let m = matcher ()
                  let morph = morphology 180
                  let path = Path(morph, 40, (fun _ -> 0.0f), (fun _ -> 0.0f))

                  let poseFor (actor: PlayerId) =
                      let plan = ActorPlanner.initialize animation 0 (path.Root(actor, 0))
                      let scratch = PoseScratch rig
                      let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity

                      let matched =
                          m.Evaluate(
                              { new IMotionPlanSource with
                                  member _.TryCopyPlan(a, time, outPlan) =
                                      if a = actor then
                                          outPlan <-
                                              ActorPlanner.initialize animation time.Tick (path.Root(a, time.Tick))

                                          true
                                      else
                                          false

                                  member _.TryTouch(_, _, _, _, _) = false },
                              plan,
                              MotionTime.ofTicks 20,
                              Vector3.Zero,
                              0.0f,
                              scratch,
                              palette,
                              0
                          )

                      Expect.isTrue matched.IsSome "matcher evaluates idle pose"
                      Array.copy scratch.World

                  let w1 = poseFor (PlayerId 1)
                  let w2 = poseFor (PlayerId 2)

                  let headFwd (w: Matrix4x4[]) =
                      Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, w[rig.Head]))

                  let headAngle =
                      MathF.Acos(Math.Clamp(Vector3.Dot(headFwd w1, headFwd w2), -1.0f, 1.0f))

                  let footDiff =
                      Vector3.Distance(w1[rig.LeftLeg.End].Translation, w2[rig.LeftLeg.End].Translation)

                  Expect.isGreaterThan
                      (headAngle + footDiff)
                      0.03f
                      $"two players at kickoff should not share an identical cloned idle (headAngle={headAngle:F3}, footDiff={footDiff:F3})" ]
