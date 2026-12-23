namespace FootballEngine.Client.Tests.Animation

open System
open System.Numerics
open Expecto
open FootballEngine.Client.Animation

/// The feet on their own, without a capture or a rig: what a planted foot, a swing and a ball may and may not do.
module FootworkTests =
    let private config = FootworkConfig.defaultConfig
    let private dt = AnimationConfig.defaultConfig.TickSeconds

    let private goal (position: Vector3) down : FootGoal =
        { Position = position
          Yaw = 0.0f
          Hip = position + Vector3.UnitY * 0.85f
          Reach = 0.9f
          Down = down }

    /// Runs goals through one foot and returns every state, the first being the placed foot.
    let private walk standing others (goals: FootGoal[]) =
        let states = Array.zeroCreate<FootState> goals.Length
        states[0] <- Footwork.place goals[0]

        for i = 1 to goals.Length - 1 do
            states[i] <- Footwork.advance config dt 1.0f standing others goals[i - 1] goals[i] states[i - 1]

        states

    /// A capture that slides its planted sole and lifts it for a stride of 1.2 m between two stances.
    let private stride =
        [| for tick in 0..60 do
               let t = float32 tick * dt

               if tick < 20 then
                   goal (Vector3(0.0f, 0.0f, 0.08f * t)) true
               elif tick < 40 then
                   let u = float32 (tick - 20) / 20.0f

                   goal (Vector3(0.0f, 0.12f * MathF.Sin(MathF.PI * u), 0.04f + 1.2f * u * u * (3.0f - 2.0f * u))) false
               else
                   goal (Vector3(0.0f, 0.0f, 1.24f + 0.08f * (t - 1.0f))) true |]

    let tests =
        testList
            "Footwork"
            [ testCase "a planted foot does not move although its capture slides" (fun _ ->
                  let states = walk 0.0f true stride

                  for first, last in [ 0, 19; 41, 60 ] do
                      for i in first..last do
                          Expect.isTrue states[i].Planted $"down at {i}"

                          Expect.equal
                              (Vector2(states[i].Position.X, states[i].Position.Z))
                              (Vector2(states[first].Position.X, states[first].Position.Z))
                              $"still at {i}")
              testCase "a foot leaves and lands without a jump, between ticks too" (fun _ ->
                  let states = walk 0.0f true stride
                  let fine = 4

                  let path =
                      [| for i in 0 .. states.Length - 2 do
                             for k in 0 .. fine - 1 do
                                 Footwork.between dt states[i] states[i + 1] (float32 k / float32 fine) |]

                  let step = dt / float32 fine

                  let fastest =
                      path
                      |> Array.pairwise
                      |> Array.map (fun (a, b) -> Vector3.Distance(a, b) / step)
                      |> Array.max

                  // The swing itself peaks at 3.6 m/s; a jump of 5 cm in a quarter tick would be 8 m/s.
                  Expect.isLessThan fastest 6.0f $"fastest {fastest:F1} m/s")
              testCase "a standing man steps when he has drifted off a foot, one foot at a time" (fun _ ->
                  let drifting =
                      [| for tick in 0..60 -> goal (Vector3(0.0f, 0.0f, 0.006f * float32 tick)) true |]

                  let states = walk 1.0f true drifting
                  Expect.exists states (fun s -> not s.Planted) "he adjusts his feet"

                  for i in 0..60 do
                      if states[i].Planted then
                          let drift = abs (states[i].Position.Z - drifting[i].Position.Z)
                          Expect.isLessThan drift (config.StepDistance + 0.01f) $"never stands further off at {i}"

                  let alone = walk 1.0f false drifting[..15]
                  Expect.all alone _.Planted "with the other foot in the air he waits"

                  let still = walk 1.0f true (Array.replicate 60 (goal Vector3.Zero true))
                  Expect.all still _.Planted "nobody steps on the spot for nothing")
              testCase "a leg stretched past its reach lets go of the grass" (fun _ ->
                  let away =
                      [| for tick in 0..20 ->
                             { goal Vector3.Zero true with
                                 Hip = Vector3(0.0f, 0.85f, 0.05f * float32 tick) } |]

                  let states = walk 0.0f true away
                  Expect.exists states (fun s -> not s.Planted) "the foot comes along")
              testCase "a foot reaches the ball exactly at the touch however the target moves" (fun _ ->
                  let ticks = 16
                  let mutable reach = FootReach.None
                  let offsets = ResizeArray<Vector4>()
                  offsets.Add reach.Offset
                  let mutable target = Vector4.Zero

                  for tick = 1 to ticks do
                      target <- Vector4(0.3f + 0.01f * float32 tick, 0.05f, -0.1f, 1.0f)

                      reach <-
                          FootReach.advance
                              dt
                              (float32 (ticks - tick + 1) * dt)
                              target
                              (Vector4(0.1f, 0.0f, 0.0f, 0.0f))
                              reach

                      offsets.Add reach.Offset

                  Expect.isLessThan (Vector4.Distance(reach.Offset, target)) 1e-5f "on the ball at the touch"
                  Expect.floatClose Accuracy.medium (float reach.Lunge.X) 0.1 "with the hips behind it"

                  let worst =
                      offsets.ToArray()
                      |> Array.windowed 3
                      |> Array.map (fun o -> (o[2] - 2.0f * o[1] + o[0]).Length() / (dt * dt))
                      |> Array.max

                  Expect.isLessThan worst 120.0f $"without a jerk, {worst:F0}")
              testCase "the boot meets the ball with its near side, never through it" (fun _ ->
                  let centre = Vector3(0.0f, 0.11f, 1.0f)
                  let point = centre - Vector3.UnitZ * 0.11f

                  let straight = FootReach.sole 0.13f 0.045f 0.05f 1.0f 0.0f point centre
                  Expect.floatClose Accuracy.medium (float (point.Z - straight.Z)) 0.13 "toe first, a boot behind"

                  let across = FootReach.sole 0.13f 0.045f 0.05f 1.0f (MathF.PI / 2.0f) point centre
                  Expect.floatClose Accuracy.medium (float (point.Z - across.Z)) 0.045 "side on, half its width behind"
                  Expect.isGreaterThanOrEqual across.Y 0.0f "over the grass")
              testCase
                  "contacts one after another are one arm held out, and it changes side only after coming in"
                  (fun _ ->
                      let animation = AnimationConfig.defaultConfig
                      let left, right = Vector3.UnitX, -Vector3.UnitX

                      let run contact ticks =
                          let mutable state = BraceState.None

                          [| for tick in 0 .. ticks - 1 do
                                 state <- BodyFall.advanceBrace animation dt 0.0f (contact tick) state
                                 state |]

                      // One contact every twelve ticks, as a shielded ball brings them.
                      let held =
                          run
                              (fun tick ->
                                  if tick % 12 = 0 && tick < 72 then
                                      ValueSome left
                                  else
                                      ValueNone)
                              140

                      Expect.all
                          held[20..72]
                          (fun s -> s.Weight > 0.9f && s.Left)
                          "the arm stays out through all of them"

                      Expect.isLessThan held[139].Weight 0.02f "and comes in after the last"

                      let turned = run (fun tick -> ValueSome(if tick < 40 then left else right)) 120

                      for before, after in Array.pairwise turned do
                          Expect.isLessThan (abs (after.Weight - before.Weight)) 0.35f "no snap"

                          if before.Left <> after.Left then
                              Expect.isLessThan before.Weight 0.02f "the first arm is in before the second goes out"

                      Expect.isFalse (Array.last turned).Left "the other arm holds him off in the end")
              testCase "the body leans into its push and glances head first, shoulders after" (fun _ ->
                  let posture = PostureConfig.defaultConfig

                  let run acceleration gaze ticks =
                      let mutable state = PostureState.Zero

                      [| for _ in 1..ticks do
                             state <- MotionBiomechanics.advance posture dt acceleration gaze state
                             state |]

                  let start = Array.last (run (Vector3(0.0f, 0.0f, 5.0f)) Vector2.Zero 40)
                  Expect.isGreaterThan start.Lean.Z 0.2f "forward when he starts"
                  let brake = Array.last (run (Vector3(0.0f, 0.0f, -5.0f)) Vector2.Zero 40)
                  Expect.floatClose Accuracy.medium (float brake.Lean.Z) (float -start.Lean.Z) "back when he brakes"
                  let hard = Array.last (run (Vector3(90.0f, 0.0f, 0.0f)) Vector2.Zero 80)
                  Expect.isLessThanOrEqual hard.Lean.X (posture.MaxLean + 0.001f) "never past his balance"

                  let look = run Vector3.Zero (Vector2(1.5f, 0.0f)) 40

                  let reached value final =
                      look |> Array.findIndex (fun s -> value s > 0.6f * final)

                  let headAt = reached (fun s -> s.Look.X) look[39].Look.X
                  let shouldersAt = reached (fun s -> s.Look.Z) look[39].Look.Z
                  Expect.isLessThan headAt shouldersAt "the head is there first"

                  let last = Array.last look
                  Expect.floatClose Accuracy.low (float (last.Look.X + last.Look.Z)) 1.5 "together they reach the look"

                  let poisoned =
                      Array.last (
                          run (Vector3(Single.NaN, 0.0f, Single.PositiveInfinity)) (Vector2(Single.NaN, 0.0f)) 3
                      )

                  Expect.equal poisoned PostureState.Zero "a poisoned input moves nobody")
              testCase "footwork and posture settings refuse values that cannot be" (fun _ ->
                  Expect.isOk (FootworkConfig.validate config) "defaults"
                  Expect.isOk (PostureConfig.validate PostureConfig.defaultConfig) "defaults"

                  for bad in
                      [ { config with LoadSeconds = 0.0f }
                        { config with StepHeight = Single.NaN }
                        { config with StanceDistance = 0.05f } ] do
                      Expect.isError (FootworkConfig.validate bad) "footwork"

                  for bad in
                      [ { PostureConfig.defaultConfig with
                            LeanShare = 1.5f }
                        { PostureConfig.defaultConfig with
                            MaxHeadYaw = 2.0f } ] do
                      Expect.isError (PostureConfig.validate bad) "posture") ]
