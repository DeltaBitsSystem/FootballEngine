namespace FootballEngine.Client.Tests.Animation

open FootballEngine

open System
open System.Numerics
open Expecto
open FootballEngine.Core.Match
open FootballEngine.Client.Animation
open FootballEngine.Client.Match3D

module FallPoseTests =
    let private config = AnimationConfig.defaultConfig

    let private identity =
        { PlannerVersion = MotionIdentity.plannerVersion
          ConfigHash = "fall-config"
          RigHash = "fall-rig"
          ProfileHash = "fall-profile"
          TrackId = 1UL }

    let private unwrap =
        function
        | Ok value -> value
        | Error error -> failtestf "%A" error

    let private assets =
        lazy (System.IO.Path.Combine(System.AppContext.BaseDirectory, "Assets", "MatchViewer"))

    let private rig =
        lazy
            ((CharacterAsset.load (System.IO.Path.Combine(assets.Force(), "player.glb"))
              |> unwrap)
                .Rig)

    /// The shipped matcher drives the matched path; its database is loaded once and read only.
    let private shipped =
        lazy
            (match MotionDatabase.load (System.IO.Path.Combine(assets.Force(), "motion-db.bin")) with
             | Ok db -> db
             | Error error -> failtestf "motion database failed validation: %A" error)

    let private root (actor: int) (position: Vector3) : MotionRootSample =
        { Actor = PlayerId actor
          Generation = 1
          Position = position
          Velocity = Vector3.Zero
          Facing = 0.0f
          AngularVelocity = 0.0f
          Condition = 1.0f
          GaitPhase = 0.0f
          AttentionTarget = ValueNone
          Morphology = PhysicalMorphology.standard
          Active = true }

    /// Subtick of the contact. The timings follow Core: 18 subticks to the ground, a 40-subtick lie, a 36-subtick get-up.
    let private contactTick = 10
    let private groundTick = contactTick + 18
    let private finishTick = groundTick + 40 + 36

    /// The viewer's get-up is longer than Core's tail: it starts on the hands while Core still has the body down.
    let private riseTick (finish: int) =
        finish - int (MathF.Round(config.FallGetUpSeconds / config.TickSeconds))

    /// The viewer's horizontal push (x, z) reaches Core as (x, -z), the inverse of MotionInput.vector.
    let private impulse (push: Vector2) = Vector3(push.X, -push.Y, 0.0f)

    let private evidenceOf
        (family: MotionFamily)
        (phase: MotionEvidencePhase)
        (sequence: uint64)
        (availableAt: int)
        (push: Vector2)
        : MotionEvidence =
        let velocity = impulse push
        let fallen = family = MotionFamily.Fall
        let commit = if fallen then groundTick else contactTick + 6
        let ends = if fallen then finishTick else contactTick + 20

        { Sequence = sequence
          TaskId = 21UL
          Actor = PlayerId 1
          Generation = 1
          Family = family
          Effector = MotionEffector.Body
          Phase = phase
          OccurredAt = availableAt * 1<subtick>
          AvailableAt = availableAt * 1<subtick>
          StartedAt = contactTick * 1<subtick>
          CommitAt = commit * 1<subtick>
          EndsAt = ends * 1<subtick>
          PredictedPoint = Vector3.Normalize velocity * 1.2f
          ConfirmedPoint = ValueNone
          BallCenter = Vector3.Zero
          IncomingVelocity = ValueSome velocity
          OutgoingVelocity = ValueNone }

    let private fallRecord push =
        evidenceOf MotionFamily.Fall MotionEvidencePhase.Confirmed 1UL contactTick push

    /// Feeds subticks 0..lastTick with every actor present; each record is published on its availability subtick.
    let private runtimeWith (roots: MotionRootSample[]) (records: MotionEvidence[]) (lastTick: int) =
        let runtime = MotionRuntime(config, identity)

        for tick in 0..lastTick do
            let due = records |> Array.filter (fun record -> int record.AvailableAt = tick)

            runtime.Ingest
                { Tick = tick * 1<subtick>
                  Roots = roots
                  Evidence = due }
            |> unwrap

        runtime

    let private solo (records: MotionEvidence[]) (lastTick: int) =
        runtimeWith [| root 1 Vector3.Zero |] records lastTick

    let private planOf (runtime: MotionRuntime) (actor: int) (time: float) =
        runtime.TryPlan(PlayerId actor, MotionTime.ofTicks time)
        |> unwrap
        |> ValueOption.get

    let private proceduralWorld (runtime: MotionRuntime) (actor: int) (time: float) =
        let rig = rig.Force()
        let plan = planOf runtime actor time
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

    let private matchedWorld (runtime: MotionRuntime) (time: float) =
        let rig = rig.Force()
        let db = shipped.Force()

        // The matcher's chain cache is not thread-safe and the tests run in parallel, so each evaluation owns one.
        let matcher =
            match MotionMatcher.Create(db, rig, config, MatchingConfig.defaultConfig) with
            | Ok matcher -> matcher
            | Error error -> failtestf "matcher rejected the shipped assets: %s" error

        let motion = MotionTime.ofTicks time
        let plan = planOf runtime 1 time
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
                0
            )
        with
        | ValueSome _ -> scratch.World
        | ValueNone -> failtest "the matcher had no pose"

    type private Path =
        | Procedural
        | Matched

    let private worldOf (path: Path) (runtime: MotionRuntime) (time: float) =
        match path with
        | Procedural -> proceduralWorld runtime 1 time
        | Matched -> matchedWorld runtime time

    let private rigOf (_: Path) = rig.Force()

    let private maxDifference (a: Matrix4x4[]) (b: Matrix4x4[]) =
        Array.map2 (fun (x: Matrix4x4) (y: Matrix4x4) -> Vector3.Distance(x.Translation, y.Translation)) a b
        |> Array.max

    let private lowestNode (world: Matrix4x4[]) =
        world |> Array.map (fun m -> m.Translation.Y) |> Array.min

    let private noFall () = solo [||] 120

    let private suite (label: string) (path: Path) =
        let rig = rigOf path
        let push = Vector2(1.0f, 0.0f)
        let fallen = solo [| fallRecord push |] 120
        let world time = worldOf path fallen time
        let baseline time = worldOf path (noFall ()) time

        testList
            label
            [ testCase "before the contact the pose is the base pose" (fun _ ->
                  Expect.isLessThan
                      (maxDifference (world 9.0) (baseline 9.0))
                      1e-4f
                      "the body is untouched until the impulse lands")
              testCase "the head starts falling at the contact, not after a delay" (fun _ ->
                  let before = (world (float contactTick)).[rig.Head].Translation.Y
                  let shortly = (world (float contactTick + 2.0)).[rig.Head].Translation.Y

                  Expect.isLessThan shortly before "the head is lower two subticks into the fall")
              testCase "on the ground the head and pelvis are low and no node is below the pitch" (fun _ ->
                  let lying = world (float groundTick)
                  let headHeight = lying[rig.Head].Translation.Y
                  let pelvisHeight = lying[rig.Pelvis].Translation.Y

                  Expect.isLessThan headHeight 0.5f "the head is down by the ground"
                  Expect.isLessThan pelvisHeight 0.35f "the hips are down by the ground"
                  Expect.isGreaterThanOrEqual (lowestNode lying) -1e-4f "no node sinks into the pitch")
              testCase "the body lies still between the ground and the get-up" (fun _ ->
                  Expect.isLessThan
                      (maxDifference (world (float groundTick + 2.0)) (world (float (riseTick finishTick) - 2.0)))
                      1e-4f
                      "a lying body does not drift while it lies")
              testCase "the get-up lifts the head back up" (fun _ ->
                  let lying = (world 70.0).[rig.Head].Translation.Y
                  let risen = (world 100.0).[rig.Head].Translation.Y

                  Expect.isGreaterThan risen lying "the head rises during the get-up")
              testCase "at the end of the get-up the pose is the base pose" (fun _ ->
                  Expect.isLessThan
                      (maxDifference (world (float finishTick)) (baseline (float finishTick)))
                      1e-3f
                      "the clip has the body back")
              testCase "a cancelled fall leaves the base pose" (fun _ ->
                  let cancelled =
                      solo
                          [| evidenceOf MotionFamily.Fall MotionEvidencePhase.Confirmed 1UL contactTick push
                             evidenceOf MotionFamily.Fall MotionEvidencePhase.Cancelled 2UL contactTick push |]
                          120

                  Expect.isLessThan
                      (maxDifference (worldOf path cancelled 28.0) (baseline 28.0))
                      1e-4f
                      "a cancelled fall never reaches the pose") ]

    let private directionTests =
        testList
            "fall direction"
            [ testCase "a push from in front lands the body face down" (fun _ ->
                  let plan = planOf (solo [| fallRecord (Vector2(1.0f, 0.0f)) |] 40) 1 28.0

                  Expect.isTrue plan.Body.Prone "the facing is with the push, so the body lands prone")
              testCase "a push from behind lands the body on its back" (fun _ ->
                  let plan = planOf (solo [| fallRecord (Vector2(-1.0f, 0.0f)) |] 40) 1 28.0

                  Expect.isFalse plan.Body.Prone "the facing is against the push, so the body lands supine")
              testCase "the head starts falling at the contact in both landings" (fun _ ->
                  for push in [| Vector2(1.0f, 0.0f); Vector2(-1.0f, 0.0f) |] do
                      let runtime = solo [| fallRecord push |] 40

                      let before =
                          (proceduralWorld runtime 1 (float contactTick)).[(rig.Force()).Head].Translation.Y

                      let shortly =
                          (proceduralWorld runtime 1 (float contactTick + 2.0)).[(rig.Force()).Head].Translation.Y

                      Expect.isLessThan shortly before $"the head drops within two subticks of the push %A{push}")
              testCase "the head ends toward the push in both landings" (fun _ ->
                  for push in [| Vector2(1.0f, 0.0f); Vector2(-1.0f, 0.0f) |] do
                      let runtime = solo [| fallRecord push |] 40
                      let lying = proceduralWorld runtime 1 28.0
                      let rig = rig.Force()
                      let direction = Vector3(push.X, 0.0f, push.Y)

                      let pushLocal =
                          Vector3.TransformNormal(direction, Matrix4x4.CreateRotationY(-MotionInput.facing 0.0f))

                      let headOffset = lying[rig.Head].Translation - lying[rig.Pelvis].Translation

                      Expect.isGreaterThan
                          (Vector3.Dot(headOffset, pushLocal))
                          0.0f
                          "the head is carried in the direction of the push") ]

    let private staggerTests =
        testList
            "stagger"
            [ testCase "a stagger leans the chest against the push and leaves the legs as matched" (fun _ ->
                  let push = Vector2(1.0f, 0.0f)

                  let runtime =
                      solo [| evidenceOf MotionFamily.Reaction MotionEvidencePhase.Confirmed 1UL contactTick push |] 40

                  let baseline = proceduralWorld (noFall ()) 1 20.0
                  let leaning = proceduralWorld runtime 1 20.0
                  let rig = rig.Force()
                  let headShift = leaning[rig.Head].Translation - baseline[rig.Head].Translation

                  let pushLocal =
                      Vector3.TransformNormal(Vector3.UnitX, Matrix4x4.CreateRotationY(-MotionInput.facing 0.0f))

                  Expect.isLessThan (Vector3.Dot(headShift, pushLocal)) 0.0f "the head moves away from the push"

                  for leg in [| rig.LeftLeg; rig.RightLeg |] do
                      Expect.isLessThan
                          (Vector3.Distance(leaning[leg.End].Translation, baseline[leg.End].Translation))
                          1e-4f
                          "the feet do not move in a stagger")
              testCase "a stagger returns the chest upright" (fun _ ->
                  let runtime =
                      solo
                          [| evidenceOf
                                 MotionFamily.Reaction
                                 MotionEvidencePhase.Confirmed
                                 1UL
                                 contactTick
                                 (Vector2(1.0f, 0.0f)) |]
                          40

                  Expect.isLessThan
                      (maxDifference (proceduralWorld runtime 1 30.0) (proceduralWorld (noFall ()) 1 30.0))
                      1e-4f
                      "after the stagger interval the pose is the base pose") ]

    let private otherActorTests =
        testList
            "other actors"
            [ testCase "a fall leaves another actor's pose untouched" (fun _ ->
                  let roots = [| root 1 Vector3.Zero; root 2 (Vector3(5.0f, 0.0f, 0.0f)) |]
                  let fallen = runtimeWith roots [| fallRecord (Vector2(1.0f, 0.0f)) |] 40
                  let plain = runtimeWith roots [||] 40
                  let other = planOf fallen 2 28.0

                  Expect.isFalse other.Body.Active "the fall belongs to the actor who was struck"

                  let rig = rig.Force()

                  let worldOfOther (runtime: MotionRuntime) =
                      let plan = planOf runtime 2 28.0
                      let scratch = PoseScratch rig
                      let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity

                      PoseEvaluation.evaluateInto (
                          config,
                          rig,
                          plan,
                          MotionTime.ofTicks 28.0,
                          Vector3.Zero,
                          MotionInput.facing plan.Root.Facing,
                          scratch,
                          palette,
                          0
                      )
                      |> ignore

                      scratch.World

                  Expect.isLessThan
                      (maxDifference (worldOfOther fallen) (worldOfOther plain))
                      1e-4f
                      "a foot or body strike for one actor never reaches another")
              testCase "a fall survives a checkpoint roundtrip" (fun _ ->
                  let runtime = solo [| fallRecord (Vector2(1.0f, 0.0f)) |] 20
                  let checkpoint = runtime.Checkpoint()
                  let bytes = MotionCheckpointCodec.serialize checkpoint
                  let restored = MotionCheckpointCodec.deserialize config identity bytes |> unwrap

                  Expect.isTrue restored.Plans[0].Body.Active "the fall is still live in the checkpoint"
                  Expect.equal restored.Plans[0].Body checkpoint.Plans[0].Body "every body field is persisted") ]

    /// An injured player stays down for the whole stoppage, about a minute, until he is carried off. The body must
    /// still be lying long after the ground subtick, through both pose paths.
    let private stoppageTests =
        testList
            "injury stoppage"
            [ for path, label in [ Procedural, "procedural"; Matched, "matched" ] do
                  testCase $"a fall held for a stoppage keeps the body lying until it ends ({label})" (fun _ ->
                      let lie = 2400
                      let ends = groundTick + lie + 36

                      let record =
                          { fallRecord (Vector2(1.0f, 0.0f)) with
                              EndsAt = ends * 1<subtick> }

                      let rig = rig.Force()

                      // The runtime keeps a recent window, as the viewer does, so each check is fed up to its moment.
                      for at in [ groundTick + 40; groundTick + lie / 2; riseTick ends - 10 ] do
                          let world = worldOf path (solo [| record |] at) (float at)

                          Expect.isLessThan
                              world[rig.Head].Translation.Y
                              0.5f
                              $"the head is still down {at - groundTick} subticks after the fall"

                          Expect.isLessThan
                              world[rig.Pelvis].Translation.Y
                              0.35f
                              $"the hips are still down {at - groundTick} subticks after the fall") ]

    /// The get-up is staged: on the hands, into a crouch, then upright. A body lifted off the pitch as a plank would
    /// have its hands in the air and its hips high while the head was still low.
    let private getUpTests =
        testList
            "get-up"
            [ for path, label in [ Procedural, "procedural"; Matched, "matched" ] do
                  for push, landing in [ Vector2(1.0f, 0.0f), "prone"; Vector2(-1.0f, 0.0f), "supine" ] do
                      let runtime = solo [| fallRecord push |] 120
                      let rig = rig.Force()
                      let start = float (riseTick finishTick)
                      let span = float finishTick - start
                      let at (r: float32) = start + span * float r
                      let world (r: float32) = worldOf path runtime (at r)

                      testCase
                          $"the hands hold the body up from the pitch while it rises ({label}, {landing})"
                          (fun _ ->
                              for r in [ 0.15f; 0.3f; 0.45f; 0.6f ] do
                                  let pose = world r

                                  for hand in [ rig.LeftArm.End; rig.RightArm.End ] do
                                      Expect.isLessThan
                                          pose[hand].Translation.Y
                                          0.25f
                                          $"a hand is on the pitch at {r} of the get-up")

                      testCase $"the hips stay low until the crouch is reached ({label}, {landing})" (fun _ ->
                          for r in [ 0.2f; 0.4f; config.FallTuckShare - 0.05f ] do
                              Expect.isLessThan
                                  (world r).[rig.Pelvis].Translation.Y
                                  0.65f
                                  $"the hips are not lifted off the pitch at {r} of the get-up")

                      testCase $"the head only rises through the get-up ({label}, {landing})" (fun _ ->
                          let heads =
                              [ for i in 0..20 -> (world (float32 i / 20.0f)).[rig.Head].Translation.Y ]

                          heads
                          |> List.pairwise
                          |> List.iter (fun (a, b) ->
                              // Shifting the weight from the arms onto the knees dips the head a few centimetres, as it
                              // does for a player; a fall back to the pitch is several times that.
                              Expect.isGreaterThan (b + 0.12f) a "the head does not drop back while getting up")

                          Expect.isGreaterThan (List.last heads) 1.4f "the head is up at the end") ]

    /// A contact Core announces at contactTick, meeting at commitTick and recovered by endTick. The point is in Core's
    /// pitch frame: the other player for a body contact, the ball for a tackle.
    let private contactCommit = contactTick + 6
    let private contactEnd = contactTick + 20

    let private contactRecord (family: MotionFamily) (effector: MotionEffector) (point: Vector3) : MotionEvidence =
        { Sequence = 1UL
          TaskId = 41UL
          Actor = PlayerId 1
          Generation = 1
          Family = family
          Effector = effector
          Phase = MotionEvidencePhase.Prepared
          OccurredAt = contactTick * 1<subtick>
          AvailableAt = contactTick * 1<subtick>
          StartedAt = contactTick * 1<subtick>
          CommitAt = contactCommit * 1<subtick>
          EndsAt = contactEnd * 1<subtick>
          PredictedPoint = point
          ConfirmedPoint = ValueNone
          BallCenter = point
          IncomingVelocity = ValueNone
          OutgoingVelocity = ValueNone }

    /// Core's +X seen in the actor-local frame of a root facing 0.
    let private ahead =
        Vector3.TransformNormal(Vector3.UnitX, Matrix4x4.CreateRotationY(-MotionInput.facing 0.0f))

    let private contactSuite (label: string) (path: Path) =
        let rig = rigOf path
        let opponent = Vector3(1.2f, 0.0f, 0.0f)

        let challenge =
            solo [| contactRecord MotionFamily.Challenge MotionEffector.Body opponent |] 60

        let base' time = worldOf path (noFall ()) time
        let hand (world: Matrix4x4[]) (arm: RigLimb) = world[arm.End].Translation

        testList
            label
            [ testCase "a shoulder challenge leans the chest into the other player and lowers the hips" (fun _ ->
                  let meeting = worldOf path challenge (float contactCommit)
                  let upright = base' (float contactCommit)
                  let headShift = meeting[rig.Head].Translation - upright[rig.Head].Translation

                  Expect.isGreaterThan (Vector3.Dot(headShift, ahead)) 0.05f "the head goes toward the other player"

                  Expect.isLessThan
                      meeting[rig.Pelvis].Translation.Y
                      (upright[rig.Pelvis].Translation.Y - 0.03f)
                      "the hips are lower"

                  // The matched solve eases the last few centimetres of reach (soft IK), so a lowered hip can draw
                  // a nearly straight leg in by a centimetre or two; a skating foot would move by decimetres.
                  for leg in [| rig.LeftLeg; rig.RightLeg |] do
                      Expect.isLessThan
                          (Vector3.Distance(meeting[leg.End].Translation, upright[leg.End].Translation))
                          0.025f
                          "the feet stay where they were planted")
              testCase "the near hand goes out toward the other player" (fun _ ->
                  let meeting = worldOf path challenge (float contactCommit)
                  let upright = base' (float contactCommit)

                  let reach (world: Matrix4x4[]) =
                      max (Vector3.Dot(hand world rig.LeftArm, ahead)) (Vector3.Dot(hand world rig.RightArm, ahead))

                  Expect.isGreaterThan (reach meeting) (reach upright + 0.1f) "one hand is well out toward him")
              testCase "after its recovery a body contact leaves the base pose" (fun _ ->
                  Expect.isLessThan
                      (maxDifference (worldOf path challenge (float contactEnd)) (base' (float contactEnd)))
                      1e-3f
                      "the run takes the body back")
              testCase "a standing tackle drops the hips and leans over the ball" (fun _ ->
                  let ball = Vector3(0.9f, -0.15f, 0.11f)

                  let lunge =
                      solo [| contactRecord MotionFamily.Tackle MotionEffector.RightFoot ball |] 60

                  let meeting = worldOf path lunge (float contactCommit)
                  let upright = base' (float contactCommit)
                  let headShift = meeting[rig.Head].Translation - upright[rig.Head].Translation

                  Expect.isGreaterThan (Vector3.Dot(headShift, ahead)) 0.08f "the head goes over the ball"

                  Expect.isLessThan
                      meeting[rig.Pelvis].Translation.Y
                      (upright[rig.Pelvis].Translation.Y - 0.06f)
                      "the hips are lower")
              testCase "a sliding tackle sits the hips down with the leading boot on the ball" (fun _ ->
                  let ball = Vector3(1.0f, -0.15f, 0.11f)

                  let slide =
                      solo [| contactRecord MotionFamily.SlidingTackle MotionEffector.RightFoot ball |] 60

                  let meeting = worldOf path slide (float contactCommit)
                  let upright = base' (float contactCommit)
                  let boot = Vector3.Transform(rig.RightLeg.BallSocket, meeting[rig.RightLeg.End])

                  let target =
                      MotionInput.localPoint Vector3.Zero (MotionInput.facing 0.0f) (MotionInput.vector ball)

                  Expect.isLessThan
                      meeting[rig.Pelvis].Translation.Y
                      (upright[rig.Pelvis].Translation.Y - 0.3f)
                      "the hips are down by the pitch"

                  Expect.isLessThan (Vector3.Distance(boot, target)) 0.03f "the leading boot meets the ball"

                  Expect.isGreaterThan meeting[rig.Head].Translation.Y 0.6f "the chest stays up to see the ball"

                  let lowest = meeting |> Array.indexed |> Array.minBy (fun (_, m) -> m.Translation.Y)

                  Expect.isGreaterThanOrEqual
                      (snd lowest).Translation.Y
                      -0.03f
                      $"nothing goes through the pitch (lowest is {rig.Names[fst lowest]})")
              testCase
                  "a wide goalkeeper dive lays the body out toward the ball without going through the pitch"
                  (fun _ ->
                      let diveEnd = contactCommit + 48
                      let ball = Vector3(1.5f, 0.0f, 0.6f)

                      let dive =
                          solo
                              [| { contactRecord MotionFamily.Goalkeeper MotionEffector.BothHands ball with
                                     EndsAt = diveEnd * 1<subtick> } |]
                              80

                      let meeting = worldOf path dive (float contactCommit)
                      let upright = base' (float contactCommit)

                      Expect.isLessThan
                          meeting[rig.Pelvis].Translation.Y
                          (upright[rig.Pelvis].Translation.Y - 0.35f)
                          "the keeper drops into the horizontal dive"

                      let lowest = meeting |> Array.indexed |> Array.minBy (fun (_, m) -> m.Translation.Y)

                      Expect.isGreaterThanOrEqual
                          (snd lowest).Translation.Y
                          -0.03f
                          $"nothing goes through the pitch during the dive (lowest is {rig.Names[fst lowest]})"

                      let recovered = worldOf path dive (float diveEnd)

                      Expect.isGreaterThan
                          recovered[rig.Head].Translation.Y
                          1.4f
                          "the keeper is back on his feet at the end")
              testCase "a header arches back on approach and snaps forward through the ball" (fun _ ->
                  let ball = Vector3(1.2f, 0.0f, 1.85f)

                  let header =
                      solo [| contactRecord MotionFamily.Header MotionEffector.Head ball |] 60

                  let approach = worldOf path header (float contactCommit - 1.0)
                  let uprightApproach = base' (float contactCommit - 1.0)
                  let strikeTick = float contactCommit + float (contactEnd - contactCommit) * 0.35
                  let strike = worldOf path header strikeTick
                  let uprightStrike = base' strikeTick

                  let backShift =
                      approach[rig.Head].Translation - uprightApproach[rig.Head].Translation

                  let forwardShift =
                      strike[rig.Head].Translation - uprightStrike[rig.Head].Translation

                  Expect.isLessThan (Vector3.Dot(backShift, ahead)) -0.05f "the head cocks back before contact"
                  Expect.isGreaterThan (Vector3.Dot(forwardShift, ahead)) 0.08f "the head snaps forward into the ball"

                  Expect.isLessThan
                      (maxDifference (worldOf path header (float contactEnd)) (base' (float contactEnd)))
                      1e-3f
                      "the body recovers after the header")
              testCase "a jump landing absorbs impact by dropping the hips and recovers" (fun _ ->
                  let landing =
                      solo
                          [| { contactRecord MotionFamily.Landing MotionEffector.Body Vector3.Zero with
                                 CommitAt = contactTick * 1<subtick>
                                 EndsAt = contactTick * 1<subtick> } |]
                          60

                  let mid =
                      float contactTick
                      + float (config.LandingDurationSeconds / config.TickSeconds) * 0.5

                  let absorbed = worldOf path landing mid
                  let upright = base' mid

                  Expect.isLessThan
                      absorbed[rig.Pelvis].Translation.Y
                      (upright[rig.Pelvis].Translation.Y - 0.08f)
                      "the hips drop to absorb the landing"

                  let finish =
                      float contactTick
                      + float (config.LandingDurationSeconds / config.TickSeconds)
                      + 1.0

                  Expect.isLessThan
                      (maxDifference (worldOf path landing finish) (base' finish))
                      1e-3f
                      "the hips return after absorbing the landing") ]

    let private contactRanking =
        testList
            "contact ranking"
            [ testCase "being knocked over outranks the contact he was making" (fun _ ->
                  let runtime =
                      solo
                          // Core's ids as published: contact actions carry the high bit, body reactions the next
                          // one down, so the challenge has the larger id and only the ranking lets the fall win.
                          [| { contactRecord MotionFamily.Challenge MotionEffector.Body (Vector3(1.2f, 0.0f, 0.0f)) with
                                 TaskId = 0x8000000000000001UL }
                             { fallRecord (Vector2(1.0f, 0.0f)) with
                                 Sequence = 2UL
                                 TaskId = 0x4000000000000001UL } |]
                          40

                  Expect.equal (planOf runtime 1 30.0).Body.Kind BodyKind.Fall "the fall is drawn, not the challenge")
              testCase "each contact family has its own body and a slide knows its leading leg" (fun _ ->
                  let kindOf family effector =
                      (planOf (solo [| contactRecord family effector (Vector3(1.2f, 0.0f, 0.0f)) |] 20) 1 14.0).Body

                  Expect.equal (kindOf MotionFamily.Challenge MotionEffector.Body).Kind BodyKind.Brace "challenge"
                  Expect.equal (kindOf MotionFamily.Shield MotionEffector.Body).Kind BodyKind.Brace "shield"
                  Expect.equal (kindOf MotionFamily.Contain MotionEffector.Body).Kind BodyKind.Brace "contain"
                  Expect.equal (kindOf MotionFamily.Tackle MotionEffector.LeftFoot).Kind BodyKind.Lunge "tackle"

                  let slide = kindOf MotionFamily.SlidingTackle MotionEffector.LeftFoot
                  Expect.equal slide.Kind BodyKind.Slide "sliding tackle"
                  Expect.isFalse slide.RightLeads "a left-foot slide leads with the left"

                  Expect.isTrue
                      (kindOf MotionFamily.SlidingTackle MotionEffector.RightFoot).RightLeads
                      "a right-foot slide leads with the right"

                  let wideDive =
                      (planOf
                          (solo
                              [| { contactRecord
                                       MotionFamily.Goalkeeper
                                       MotionEffector.BothHands
                                       (Vector3(1.2f, 0.0f, 0.6f)) with
                                     EndsAt = (contactCommit + 48) * 1<subtick> } |]
                              20)
                          1
                          14.0)

                  Expect.equal wideDive.Body.Kind BodyKind.Dive "wide goalkeeper save dives"

                  let closeSave =
                      (planOf
                          (solo
                              [| contactRecord
                                     MotionFamily.Goalkeeper
                                     MotionEffector.BothHands
                                     (Vector3(0.2f, 0.0f, 1.2f)) |]
                              20)
                          1
                          14.0)

                  Expect.isFalse closeSave.Body.Active "a close goalkeeper gather stays on his feet"
                  Expect.isTrue closeSave.Hands.IsKeeper "a close goalkeeper gather still drives both hands"

                  Expect.equal (kindOf MotionFamily.Header MotionEffector.Head).Kind BodyKind.Header "header"

                  Expect.equal (kindOf MotionFamily.Landing MotionEffector.Body).Kind BodyKind.Landing "landing") ]

    let tests =
        testList
            "FallPose"
            [ suite "PoseEvaluation" Procedural
              suite "MotionMatching" Matched
              directionTests
              staggerTests
              otherActorTests
              stoppageTests
              getUpTests
              contactSuite "body contact (PoseEvaluation)" Procedural
              contactSuite "body contact (MotionMatching)" Matched
              contactRanking ]
