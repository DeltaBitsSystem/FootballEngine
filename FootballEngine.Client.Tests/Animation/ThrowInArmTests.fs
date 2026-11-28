namespace FootballEngine.Client.Tests.Animation

open FootballEngine

open System.Numerics
open Expecto
open FootballEngine.Core.Match
open FootballEngine.Client.Animation
open FootballEngine.Client.Match3D

module ThrowInArmTests =
    let private config = AnimationConfig.defaultConfig

    let private identity =
        { PlannerVersion = MotionIdentity.plannerVersion
          ConfigHash = "throw-in-config"
          RigHash = "throw-in-rig"
          ProfileHash = "throw-in-profile"
          TrackId = 1UL }

    let private unwrap =
        function
        | Ok value -> value
        | Error error -> failtestf "%A" error

    let private rig =
        lazy
            ((CharacterAsset.load (
                System.IO.Path.Combine(System.AppContext.BaseDirectory, "Assets", "MatchViewer", "player.glb")
              )
              |> unwrap)
                .Rig)

    let private root: MotionRootSample =
        { Actor = PlayerId 1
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

    // Wind-up from subtick 10, release at 30, follow-through ends at 40: with the default blend the arms are
    // back on the procedural swing from subtick 53.
    let private throwIn (phase: MotionEvidencePhase) (sequence: uint64) (availableAt: int<subtick>) : MotionEvidence =
        { Sequence = sequence
          TaskId = 11UL
          Actor = PlayerId 1
          Generation = 1
          Family = MotionFamily.ThrowIn
          Effector = MotionEffector.BothHands
          Phase = phase
          OccurredAt = availableAt
          AvailableAt = availableAt
          StartedAt = 10<subtick>
          CommitAt = 30<subtick>
          EndsAt = 40<subtick>
          PredictedPoint = Vector3(0.0f, 0.0f, 2.15f)
          ConfirmedPoint = ValueNone
          BallCenter = Vector3(0.0f, 0.0f, 2.15f)
          IncomingVelocity = ValueNone
          OutgoingVelocity = ValueNone }

    let private prepared = throwIn MotionEvidencePhase.Prepared 1UL 1<subtick>

    let private footStrike: MotionEvidence =
        { prepared with
            Sequence = 2UL
            TaskId = 7UL
            Family = MotionFamily.FootStrike
            Effector = MotionEffector.LeftFoot
            StartedAt = 1<subtick>
            CommitAt = 12<subtick>
            EndsAt = 20<subtick>
            PredictedPoint = Vector3(0.20f, 0.18f, 0.07f)
            BallCenter = Vector3(0.31f, 0.18f, 0.07f) }

    /// Feeds subticks 0..lastTick; each record is published on its availability subtick.
    let private runtimeUntil (records: MotionEvidence[]) (lastTick: int) =
        let runtime = MotionRuntime(config, identity)

        for tick in 0..lastTick do
            let due = records |> Array.filter (fun record -> int record.AvailableAt = tick)

            runtime.Ingest
                { Tick = tick * 1<subtick>
                  Roots = [| root |]
                  Evidence = due }
            |> unwrap

        runtime

    let private plainRuntime () = runtimeUntil [||] 80

    let private planAt (runtime: MotionRuntime) (time: float) =
        runtime.TryPlan(PlayerId 1, MotionTime.ofTicks time)
        |> unwrap
        |> ValueOption.get

    let private evaluate (rig: RigDefinition) (plan: ActorPlan) (time: float) =
        let scratch = PoseScratch rig
        let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity

        PoseEvaluation.evaluateInto (
            config,
            rig,
            plan,
            MotionTime.ofTicks time,
            Vector3.Zero,
            MotionInput.facing plan.Root.Facing,
            scratch,
            palette,
            0
        )
        |> ignore

        scratch.World

    let private elements (m: Matrix4x4) =
        [| m.M11
           m.M12
           m.M13
           m.M14
           m.M21
           m.M22
           m.M23
           m.M24
           m.M31
           m.M32
           m.M33
           m.M34
           m.M41
           m.M42
           m.M43
           m.M44 |]

    let private maxDifference (a: Matrix4x4[]) (b: Matrix4x4[]) =
        Array.map2
            (fun (x: Matrix4x4) (y: Matrix4x4) ->
                Array.map2 (fun u v -> abs (u - v)) (elements x) (elements y) |> Array.max)
            a
            b
        |> Array.max

    let private hand (rig: RigDefinition) (world: Matrix4x4[]) (arm: RigLimb) =
        Vector3.Transform(arm.Socket, world[arm.End])

    let private shipped =
        lazy
            (let assets =
                System.IO.Path.Combine(System.AppContext.BaseDirectory, "Assets", "MatchViewer")

             let rig =
                 (CharacterAsset.load (System.IO.Path.Combine(assets, "player.glb")) |> unwrap).Rig

             match MotionDatabase.load (System.IO.Path.Combine(assets, "motion-db.bin")) with
             | Ok db -> rig, db
             | Error error -> failtestf "motion database failed validation: %A" error)

    /// The shipped matcher drives the body, so the throw-in is judged on its output with the same runtime plans.
    let private matchedWorldWith (gesture: OfficialGesture) (runtime: MotionRuntime) (time: float) =
        let rig, db = shipped.Force()

        // The matcher's chain cache is not thread-safe and the tests run in parallel, so each evaluation owns one.
        let matcher =
            match MotionMatcher.Create(db, rig, config, MatchingConfig.defaultConfig) with
            | Ok matcher -> matcher
            | Error error -> failtestf "matcher rejected the shipped assets: %s" error

        let motion = MotionTime.ofTicks time
        let plan = runtime.TryPlan(PlayerId 1, motion) |> unwrap |> ValueOption.get
        let scratch = PoseScratch rig
        let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity

        match
            matcher.Evaluate(
                runtime :> IMotionPlanSource,
                plan,
                motion,
                Vector3.Zero,
                MotionInput.facing plan.Root.Facing,
                scratch,
                palette,
                0,
                gesture
            )
        with
        | ValueSome _ -> Array.copy scratch.World
        | ValueNone -> failtest "the matcher had no pose"

    let private matchedWorld runtime time =
        matchedWorldWith OfficialGesture.NoGesture runtime time

    let poseTests =
        testList
            "PoseEvaluation"
            [ testCase "before the wind-up the arms stay on the procedural targets" (fun _ ->
                  let rig = rig.Force()
                  let plan = planAt (runtimeUntil [| prepared |] 80) 5.0

                  Expect.isTrue plan.Hands.Active "a prepared throw-in is sealed before it starts"

                  Expect.isLessThan
                      (maxDifference (evaluate rig plan 5.0) (evaluate rig (planAt (plainRuntime ()) 5.0) 5.0))
                      1e-4f
                      "the wind-up has not begun, so the running arms are unchanged")
              testCase "at the release both hands are above the head and within a ball of each other" (fun _ ->
                  let rig = rig.Force()
                  let world = evaluate rig (planAt (runtimeUntil [| prepared |] 80) 30.0) 30.0
                  let baseline = evaluate rig (planAt (plainRuntime ()) 30.0) 30.0
                  let head = world[rig.Head].Translation
                  let left = hand rig world rig.LeftArm
                  let right = hand rig world rig.RightArm

                  Expect.isGreaterThan left.Y head.Y "left hand is above the head node at release"
                  Expect.isGreaterThan right.Y head.Y "right hand is above the head node at release"

                  Expect.isLessThan (Vector3.Distance(left, right)) 0.35f "both hands hold one ball at release"

                  Expect.isGreaterThan
                      (Vector3.Distance(left, hand rig baseline rig.LeftArm))
                      0.2f
                      "the release visibly departs from the procedural swing")
              testCase "mid follow-through both hands are in front of the chest" (fun _ ->
                  let rig = rig.Force()
                  let world = evaluate rig (planAt (runtimeUntil [| prepared |] 80) 35.0) 35.0
                  let baseline = evaluate rig (planAt (plainRuntime ()) 35.0) 35.0
                  let chest = world[rig.Torso].Translation
                  let baselineChest = baseline[rig.Torso].Translation

                  for arm in [| rig.LeftArm; rig.RightArm |] do
                      let forward = Vector3.Dot(hand rig world arm - chest, Vector3.UnitZ)
                      let running = Vector3.Dot(hand rig baseline arm - baselineChest, Vector3.UnitZ)

                      Expect.isGreaterThan forward 0.0f "the throw drives the hand forward of the torso"

                      Expect.isGreaterThan
                          (forward - running)
                          0.2f
                          "the follow-through reaches well beyond the running swing")
              testCase "the throw-in leaves both legs on their support plans" (fun _ ->
                  let rig = rig.Force()
                  let throwing = evaluate rig (planAt (runtimeUntil [| prepared |] 80) 20.0) 20.0
                  let plain = evaluate rig (planAt (plainRuntime ()) 20.0) 20.0

                  for leg in [| rig.LeftLeg; rig.RightLeg |] do
                      let actual = Vector3.Transform(leg.BallSocket, throwing[leg.End])
                      let expected = Vector3.Transform(leg.BallSocket, plain[leg.End])

                      Expect.isLessThan
                          (Vector3.Distance(actual, expected))
                          1e-4f
                          "a throw-in adds no foot motion to the planted legs")
              testCase "after the blend the pose returns to the procedural one" (fun _ ->
                  let rig = rig.Force()
                  let plan = planAt (runtimeUntil [| prepared |] 80) 53.0

                  Expect.isFalse plan.Hands.Active "the hands release the task once the blend has finished"

                  Expect.isLessThan
                      (maxDifference (evaluate rig plan 53.0) (evaluate rig (planAt (plainRuntime ()) 53.0) 53.0))
                      1e-4f
                      "the running swing has fully taken the arms back")
              testCase "a cancelled throw-in leaves the arms procedural" (fun _ ->
                  let rig = rig.Force()

                  let cancelled = throwIn MotionEvidencePhase.Cancelled 2UL 5<subtick>

                  let plan = planAt (runtimeUntil [| prepared; cancelled |] 80) 30.0

                  Expect.isFalse plan.Hands.Active "a cancelled task owns no hands"

                  Expect.isLessThan
                      (maxDifference (evaluate rig plan 30.0) (evaluate rig (planAt (plainRuntime ()) 30.0) 30.0))
                      1e-4f
                      "a cancelled throw-in never reaches the pose")
              testCase "a foot strike for the same actor still lands while the throw-in is in flight" (fun _ ->
                  let rig = rig.Force()
                  let plan = planAt (runtimeUntil [| prepared; footStrike |] 80) 12.0

                  Expect.isTrue plan.Hands.Active "the wind-up is already under way at the strike"

                  let world = evaluate rig plan 12.0
                  let leg = rig.LeftLeg
                  let actual = Vector3.Transform(leg.BallSocket, world[leg.End])

                  let expected =
                      MotionInput.localPoint
                          Vector3.Zero
                          (MotionInput.facing plan.Root.Facing)
                          (MotionInput.vector footStrike.PredictedPoint)

                  Expect.isLessThan
                      (Vector3.Distance(actual, expected))
                      0.01f
                      "the left boot still reaches its strike point during the throw-in")
              testCase "throw-in hands survive a checkpoint roundtrip" (fun _ ->
                  let rig = rig.Force()
                  let checkpoint = (runtimeUntil [| prepared |] 20).Checkpoint()
                  let bytes = MotionCheckpointCodec.serialize checkpoint

                  let restored = MotionCheckpointCodec.deserialize config identity bytes |> unwrap

                  let plan = restored.Plans[0]

                  Expect.isTrue plan.Hands.Active "the throw-in is still live in the checkpoint"
                  Expect.equal plan.Hands checkpoint.Plans[0].Hands "every hand field is persisted"

                  Expect.isLessThan
                      (maxDifference (evaluate rig plan 20.0) (evaluate rig checkpoint.Plans[0] 20.0))
                      1e-4f
                      "a restored throw-in poses identically") ]

    let matcherTests =
        testList
            "MotionMatching"
            [ testCase "before the wind-up the matched pose is the clip's own" (fun _ ->
                  Expect.isLessThan
                      (maxDifference
                          (matchedWorld (runtimeUntil [| prepared |] 80) 5.0)
                          (matchedWorld (plainRuntime ()) 5.0))
                      1e-4f
                      "the override waits for the wind-up")
              testCase "at the release both hands are above the head and within a ball of each other" (fun _ ->
                  let rig = fst (shipped.Force())
                  let world = matchedWorld (runtimeUntil [| prepared |] 80) 30.0
                  let baseline = matchedWorld (plainRuntime ()) 30.0
                  let head = world[rig.Head].Translation
                  let left = hand rig world rig.LeftArm
                  let right = hand rig world rig.RightArm

                  Expect.isGreaterThan left.Y head.Y "left hand is above the head node at release"
                  Expect.isGreaterThan right.Y head.Y "right hand is above the head node at release"
                  Expect.isLessThan (Vector3.Distance(left, right)) 0.35f "both hands hold one ball at release"

                  Expect.isGreaterThan
                      (Vector3.Distance(left, hand rig baseline rig.LeftArm))
                      0.2f
                      "the release visibly departs from the clip")
              testCase "mid follow-through both hands are in front of the chest" (fun _ ->
                  let rig = fst (shipped.Force())
                  let world = matchedWorld (runtimeUntil [| prepared |] 80) 35.0
                  let baseline = matchedWorld (plainRuntime ()) 35.0

                  for arm in [| rig.LeftArm; rig.RightArm |] do
                      let forward =
                          Vector3.Dot(hand rig world arm - world[rig.Torso].Translation, Vector3.UnitZ)

                      let running =
                          Vector3.Dot(hand rig baseline arm - baseline[rig.Torso].Translation, Vector3.UnitZ)

                      Expect.isGreaterThan forward 0.0f "the throw drives the hand forward of the torso"
                      Expect.isGreaterThan (forward - running) 0.2f "the follow-through reaches beyond the clip")
              testCase "the throw-in leaves both legs as the matcher planted them" (fun _ ->
                  let rig = fst (shipped.Force())
                  let throwing = matchedWorld (runtimeUntil [| prepared |] 80) 20.0
                  let plain = matchedWorld (plainRuntime ()) 20.0

                  for leg in [| rig.LeftLeg; rig.RightLeg |] do
                      Expect.isLessThan
                          (Vector3.Distance(
                              Vector3.Transform(leg.BallSocket, throwing[leg.End]),
                              Vector3.Transform(leg.BallSocket, plain[leg.End])
                          ))
                          1e-4f
                          "a throw-in adds no foot motion")
              testCase "after the blend the matched pose returns to the clip's own" (fun _ ->
                  Expect.isFalse (planAt (runtimeUntil [| prepared |] 80) 53.0).Hands.Active "the task has ended"

                  Expect.isLessThan
                      (maxDifference
                          (matchedWorld (runtimeUntil [| prepared |] 80) 53.0)
                          (matchedWorld (plainRuntime ()) 53.0))
                      1e-4f
                      "the clip has the arms back")
              testCase "a cancelled throw-in leaves the matched pose untouched" (fun _ ->
                  let cancelled = throwIn MotionEvidencePhase.Cancelled 2UL 5<subtick>

                  Expect.isLessThan
                      (maxDifference
                          (matchedWorld (runtimeUntil [| prepared; cancelled |] 80) 30.0)
                          (matchedWorld (plainRuntime ()) 30.0))
                      1e-4f
                      "a cancelled throw-in never reaches the matched pose")
              testCase "a foot strike for the same actor still lands while the throw-in is in flight" (fun _ ->
                  let rig = fst (shipped.Force())
                  let world = matchedWorld (runtimeUntil [| prepared; footStrike |] 80) 12.0
                  let leg = rig.LeftLeg
                  let actual = Vector3.Transform(leg.BallSocket, world[leg.End])

                  let expected =
                      MotionInput.localPoint
                          Vector3.Zero
                          (MotionInput.facing 0.0f)
                          (MotionInput.vector footStrike.PredictedPoint)

                  Expect.isLessThan
                      (Vector3.Distance(actual, expected))
                      0.02f
                      "the left boot still reaches its strike point during the throw-in") ]

    /// The referee's gestures override the captured arms only: a dropped ball in both hands, a signal along one arm.
    let gestureTests =
        testList
            "OfficialGestures"
            [ testCase "a referee holding a dropped ball has a palm on each side of it, at the ball" (fun _ ->
                  let rig, _ = shipped.Force()
                  let ball = Vector3(0.0f, 1.11f, 0.4f)
                  let radius = 0.11f

                  let world =
                      matchedWorldWith (OfficialGesture.HoldBall(ball, radius)) (plainRuntime ()) 30.0

                  let baseline = matchedWorld (plainRuntime ()) 30.0
                  let left = hand rig world rig.LeftArm
                  let right = hand rig world rig.RightArm

                  let across =
                      world[rig.LeftArm.Upper].Translation - world[rig.RightArm.Upper].Translation

                  let lateral = Vector3.Normalize(Vector3(across.X, 0.0f, across.Z))

                  Expect.isLessThan
                      (Vector3.Distance(left, ball + lateral * radius))
                      0.03f
                      "the left palm is on the ball"

                  Expect.isLessThan
                      (Vector3.Distance(right, ball - lateral * radius))
                      0.03f
                      "the right palm is on the ball"

                  Expect.isGreaterThan
                      (Vector3.Distance(left, hand rig baseline rig.LeftArm))
                      0.1f
                      "the hold departs from the captured arms, so the check is not met by the clip alone")

              testCase
                  "a signal holds the arm on its side straight along it and leaves the other arm to the clip"
                  (fun _ ->
                      let rig, _ = shipped.Force()
                      let baseline = matchedWorld (plainRuntime ()) 30.0

                      let across =
                          baseline[rig.LeftArm.Upper].Translation
                          - baseline[rig.RightArm.Upper].Translation

                      // Out to his left and slightly up: the left arm points, the right keeps the captured pose.
                      let direction =
                          Vector3.Normalize(Vector3.Normalize(across) + Vector3(0.0f, 0.3f, 0.0f))

                      let world =
                          matchedWorldWith (OfficialGesture.PointArm direction) (plainRuntime ()) 30.0

                      let shoulder = world[rig.LeftArm.Upper].Translation
                      let reach = hand rig world rig.LeftArm - shoulder

                      Expect.isGreaterThan
                          (Vector3.Dot(Vector3.Normalize reach, direction))
                          0.97f
                          "the left arm lies along the signal"

                      Expect.isGreaterThan (reach.Length()) 0.45f "the arm is held out, not bent at the elbow"

                      Expect.isLessThan
                          (Vector3.Distance(hand rig world rig.RightArm, hand rig baseline rig.RightArm))
                          1e-3f
                          "the other arm is left to the captured motion") ]

    let tests = testList "ThrowInArms" [ poseTests; matcherTests; gestureTests ]
