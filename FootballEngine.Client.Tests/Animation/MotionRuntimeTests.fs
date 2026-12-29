namespace FootballEngine.Client.Tests.Animation

open FootballEngine

open System.Numerics
open Expecto
open FootballEngine.Core.Match
open FootballEngine.Client.Animation
open FootballEngine.Client.Match3D

module MotionRuntimeTests =
    let private config = AnimationConfig.defaultConfig

    let private identity =
        { PlannerVersion = 1
          ConfigHash = "fixture-config"
          RigHash = "fixture-rig"
          ProfileHash = "fixture-profile"
          TrackId = 1UL }

    let private boundary tick =
        { Tick = tick * 1<subtick>
          Roots =
            [| { Actor = PlayerId 1
                 Generation = 1
                 Position = Vector3(float32 tick * 0.05f, 0.0f, 0.0f)
                 Velocity = Vector3(2.0f, 0.0f, 0.0f)
                 Facing = 0.0f
                 AngularVelocity = 0.0f
                 Condition = 1.0f
                 GaitPhase = 0.0f
                 Guard = GuardStance.Relaxed
                 AttentionTarget = ValueSome(Vector3(5.0f, 2.0f, 0.11f))
                 Morphology = PhysicalMorphology.standard
                 Active = true } |]
          Evidence = [||] }

    let private unwrap =
        function
        | Ok value -> value
        | Error error -> failtestf "%A" error

    let tests =
        testList
            "MotionRuntime"
            [ testCase
                  "each confirmed touch is found by its foot and its tick, in order, and only once it is known"
                  (fun _ ->
                      let touchOf sequence family effector tick phase =
                          { Sequence = sequence
                            TaskId = 100UL + sequence
                            Actor = PlayerId 1
                            Generation = 1
                            Family = family
                            Effector = effector
                            Surface = TouchSurface.Inside
                            Phase = phase
                            OccurredAt = tick * 1<subtick>
                            AvailableAt = tick * 1<subtick>
                            StartedAt = tick * 1<subtick>
                            CommitAt = tick * 1<subtick>
                            EndsAt = (tick + 4) * 1<subtick>
                            PredictedPoint = Vector3(float32 tick * 0.05f, 0.1f, 0.05f)
                            ConfirmedPoint = ValueSome(Vector3(float32 tick * 0.05f, 0.1f, 0.05f))
                            BallCenter = Vector3(float32 tick * 0.05f + 0.1f, 0.1f, 0.11f)
                            IncomingVelocity = ValueNone
                            OutgoingVelocity = ValueSome(Vector3(6.0f, 0.0f, 0.0f)) }

                      let confirmed = MotionEvidencePhase.Confirmed

                      let records =
                          [| touchOf 1UL MotionFamily.Dribble MotionEffector.LeftFoot 10 confirmed
                             touchOf 2UL MotionFamily.Dribble MotionEffector.RightFoot 14 confirmed
                             touchOf 3UL MotionFamily.Reception MotionEffector.LeftFoot 20 confirmed
                             touchOf 4UL MotionFamily.Header MotionEffector.Head 22 confirmed
                             touchOf
                                 5UL
                                 MotionFamily.FootStrike
                                 MotionEffector.LeftFoot
                                 24
                                 MotionEvidencePhase.Prepared |]

                      let runtime = MotionRuntime(config, identity)
                      let source = runtime :> IMotionPlanSource

                      let feed first last =
                          for tick in first..last do
                              runtime.Ingest
                                  { boundary tick with
                                      Evidence = records |> Array.filter (fun record -> int record.AvailableAt = tick) }
                              |> unwrap

                      let find left after until =
                          let mutable touch = Unchecked.defaultof<BallTouch>

                          if source.TryTouch(PlayerId 1, left, after, until, &touch) then
                              Some touch
                          else
                              None

                      feed 0 18
                      Expect.equal (find true 0 40 |> Option.map _.Tick) (Some 10) "the first touch of the left foot"
                      Expect.equal (find false 0 40 |> Option.map _.Tick) (Some 14) "the other foot has its own"
                      Expect.isNone (find true 10 40) "a touch Core has not made yet is not announced"

                      feed 19 40
                      let reception = find true 10 40 |> Option.get
                      Expect.equal reception.Tick 20 "a touch already made is behind"
                      Expect.equal reception.Family MotionFamily.Reception "the touch says what it is"

                      Expect.floatClose
                          Accuracy.medium
                          (float (reception.Outgoing.Length()))
                          6.0
                          "and how fast the ball leaves"

                      Expect.isNone (find true 10 19) "the window closes on its last tick"
                      Expect.isNone (find true 20 40) "a header or an unconfirmed strike is no touch of a foot"

                      let restored = MotionRuntime(config, identity)
                      restored.Restore(runtime.Checkpoint(), restored.BeginSeek()) |> unwrap
                      let mutable touch = Unchecked.defaultof<BallTouch>

                      Expect.isFalse
                          ((restored :> IMotionPlanSource).TryTouch(PlayerId 1, true, 0, 40, &touch))
                          "a restored timeline starts without touches of another one")
              testCase "seek reconstruction uses only available canonical boundaries from a complete block" (fun _ ->
                  let original = MotionRuntime(config, identity)

                  for tick = 0 to 128 do
                      original.Ingest(boundary tick) |> unwrap

                  let checkpoint = original.Checkpoint()

                  for tick = 129 to 200 do
                      original.Ingest(boundary tick) |> unwrap

                  let completeBlock =
                      [| for tick = 128 to 255 do
                             yield boundary tick |]

                  let rebuilt =
                      MotionReconstruction.rebuild
                          config
                          identity
                          checkpoint
                          180
                          (fun _ -> Ok completeBlock)
                          System.Threading.CancellationToken.None
                      |> unwrap

                  Expect.equal rebuilt.Frontier 180 "future archive rows are not ingested"

                  Expect.equal
                      (rebuilt.TryPlan(PlayerId 1, { Tick = 180; Fraction = 0.5f }) |> unwrap)
                      (original.TryPlan(PlayerId 1, { Tick = 180; Fraction = 0.5f }) |> unwrap)
                      "identical restored plan"

                  let epoch = original.BeginSeek()
                  original.PublishRecovery(rebuilt, epoch) |> unwrap
                  Expect.equal original.Frontier 200 "historical recovery cannot rewind the live planner"
                  original.BeginSeek() |> ignore

                  Expect.equal
                      (original.PublishRecovery(rebuilt, epoch))
                      (Error StaleEpoch)
                      "obsolete work cannot publish"

                  use cancel = new System.Threading.CancellationTokenSource()
                  cancel.Cancel()

                  Expect.isError
                      (MotionReconstruction.rebuild
                          config
                          identity
                          checkpoint
                          180
                          (fun _ -> Ok completeBlock)
                          cancel.Token)
                      "cancelled seek has no partial publication")
              testCase "binary checkpoint roundtrip preserves the entire state and rejects foreign identities" (fun _ ->
                  let runtime = MotionRuntime(config, identity)

                  let strike =
                      { Sequence = 1UL
                        TaskId = 31UL
                        Actor = PlayerId 1
                        Generation = 1
                        Family = MotionFamily.FootStrike
                        Effector = MotionEffector.RightFoot
                        Surface = TouchSurface.Instep
                        Phase = MotionEvidencePhase.Prepared
                        OccurredAt = 70<subtick>
                        AvailableAt = 70<subtick>
                        StartedAt = 70<subtick>
                        CommitAt = 90<subtick>
                        EndsAt = 100<subtick>
                        PredictedPoint = Vector3(4.0f, 0.2f, 0.1f)
                        ConfirmedPoint = ValueNone
                        BallCenter = Vector3(4.0f, 0.2f, 0.11f)
                        IncomingVelocity = ValueNone
                        OutgoingVelocity = ValueSome(Vector3(21.0f, 2.0f, 3.0f)) }

                  for tick = 0 to 80 do
                      let b = boundary tick

                      runtime.Ingest(if tick = 70 then { b with Evidence = [| strike |] } else b)
                      |> unwrap

                  let checkpoint = runtime.Checkpoint()
                  let bytes = MotionCheckpointCodec.serialize checkpoint
                  let restored = MotionCheckpointCodec.deserialize config identity bytes |> unwrap

                  Expect.equal restored checkpoint "roots, hands, bodies, gaze, seeds, tasks and cursor"

                  for foreign in
                      [| { identity with PlannerVersion = 2 }
                         { identity with ConfigHash = "foreign" }
                         { identity with RigHash = "foreign" }
                         { identity with
                             ProfileHash = "foreign" }
                         { identity with TrackId = 2UL } |] do
                      Expect.isError
                          (MotionCheckpointCodec.deserialize config foreign bytes)
                          "every identity component is pinned"

                  Expect.isError
                      (MotionCheckpointCodec.deserialize config identity (Array.append bytes [| 0uy |]))
                      "trailing bytes rejected"

                  Expect.isError
                      (MotionCheckpointCodec.deserialize config identity bytes[0 .. bytes.Length - 2])
                      "truncation rejected")
              testCase "malformed finite state cannot enter a checkpoint restoration" (fun _ ->
                  let runtime = MotionRuntime(config, identity)
                  runtime.Ingest(boundary 0) |> unwrap
                  let checkpoint = runtime.Checkpoint()
                  let plans = Array.copy checkpoint.Plans

                  plans[0] <-
                      { plans[0] with
                          Gaze = Vector2(System.Single.NaN, 0.0f) }

                  let invalid = { checkpoint with Plans = plans }

                  Expect.isError
                      (MotionCheckpointCodec.deserialize config identity (MotionCheckpointCodec.serialize invalid))
                      "nonfinite payload rejected explicitly"

                  Expect.equal
                      (runtime.Restore(invalid, runtime.Epoch))
                      (Error IncompatibleCheckpoint)
                      "typed payload is validated too")
              testCase "indexed checkpoints bound reconstruction independently of match duration" (fun _ ->
                  let runtime = MotionRuntime(config, identity)
                  let archive = MotionCheckpointArchive.Writer()

                  for tick = 0 to 256 do
                      runtime.Ingest(boundary tick) |> unwrap

                      if tick % MotionTrack.checkpointInterval = 0 then
                          archive.Append(runtime.Checkpoint()) |> unwrap

                  let bytes = archive.Complete()

                  let preceding =
                      MotionCheckpointArchive.preceding config identity bytes 255 |> unwrap

                  Expect.equal preceding.Tick 128 "preceding interval checkpoint"
                  Expect.isLessThan (255 - preceding.Tick) MotionTrack.checkpointInterval "bounded forward replay"
                  Expect.equal (archive.Complete()) bytes "export is idempotent"
                  Expect.isError (archive.Append(runtime.Checkpoint())) "closed archive cannot accept stale work")
              testCase "config hash changes when visual timing or attention changes" (fun _ ->
                  Expect.notEqual
                      (MotionIdentity.configHash config)
                      (MotionIdentity.configHash
                          { config with
                              GazeRate = config.GazeRate + 0.1f })
                      "gaze is checkpoint identity"

                  Expect.notEqual
                      (MotionIdentity.configHash config)
                      (MotionIdentity.configHash
                          { config with
                              TickSeconds = config.TickSeconds * 2.0f })
                      "canonical tick duration is pinned")
              testCase "gaze tracks only the supplied ball target and stays bounded" (fun _ ->
                  let root =
                      { (boundary 0).Roots[0] with
                          Facing = 0.0f
                          AttentionTarget = ValueSome(Vector3(10.0f, 4.0f, 0.11f)) }

                  let plan = ActorPlanner.initialize config 0 root
                  Expect.isLessThan (abs plan.Gaze.X) config.MaxGazeYaw "anatomical yaw bound"
                  Expect.isGreaterThan (abs plan.Gaze.X) 0.1f "ball is not ignored"

                  let nextRoot =
                      { root with
                          AttentionTarget = ValueSome(Vector3(-10.0f, -4.0f, 0.11f)) }

                  let next = ActorPlanner.advance config 1 nextRoot plan

                  Expect.isLessThanOrEqual
                      (abs (next.Gaze.X - plan.Gaze.X))
                      (config.GazeRate * config.TickSeconds + 0.00001f)
                      "gaze cannot snap to new target")
              testCase "evaluation cadence never advances planner and checkpoints restore identical future" (fun _ ->
                  let original = MotionRuntime(config, identity)

                  for tick = 0 to 80 do
                      original.Ingest(boundary tick) |> unwrap

                  let checkpoint = original.Checkpoint()
                  let time = { Tick = 80; Fraction = 0.25f }
                  let expected = original.TryPlan(PlayerId 1, time) |> unwrap

                  for fps in [ 30; 60; 144; 240 ] do
                      for _ = 1 to fps * 4 do
                          Expect.equal
                              (original.TryPlan(PlayerId 1, time) |> unwrap)
                              expected
                              "pure same-time pose input"

                  let restored = MotionRuntime(config, identity)
                  let epoch = restored.BeginSeek()
                  restored.Restore(checkpoint, epoch) |> unwrap

                  for tick = 81 to 100 do
                      original.Ingest(boundary tick) |> unwrap
                      restored.Ingest(boundary tick) |> unwrap

                  Expect.equal (restored.Checkpoint()) (original.Checkpoint()) "every planner state is restored")
              testCase "stale seek and closed runtime cannot publish" (fun _ ->
                  let runtime = MotionRuntime(config, identity)
                  runtime.Ingest(boundary 0) |> unwrap
                  let checkpoint = runtime.Checkpoint()
                  let oldEpoch = runtime.BeginSeek()
                  runtime.BeginSeek() |> ignore

                  Expect.equal
                      (runtime.Restore(checkpoint, oldEpoch))
                      (Error StaleEpoch)
                      "obsolete reconstruction rejected"

                  runtime.Close()
                  Expect.equal (runtime.Ingest(boundary 1)) (Error RuntimeClosed) "close prevents publication")
              testCase "incompatible checkpoint and noncanonical cadence are explicit errors" (fun _ ->
                  let runtime = MotionRuntime(config, identity)
                  runtime.Ingest(boundary 0) |> unwrap

                  Expect.equal
                      (runtime.Ingest(boundary 2))
                      (Error(NonCanonicalBoundary(1, 2)))
                      "missing ticks cannot silently reset gait"

                  let foreign =
                      { runtime.Checkpoint() with
                          Identity = { identity with RigHash = "foreign" } }

                  Expect.equal
                      (runtime.Restore(foreign, runtime.Epoch))
                      (Error IncompatibleCheckpoint)
                      "no legacy or incompatible restore")
              testCase "a runtime opened by a seek accepts its start tick and rejects both neighbours" (fun _ ->
                  let opened () =
                      MotionRuntime(config, identity, startTick = 500, startCursor = 7UL)

                  (opened ()).Ingest(boundary 500) |> unwrap

                  Expect.equal
                      ((opened ()).Ingest(boundary 499))
                      (Error(NonCanonicalBoundary(500, 499)))
                      "the tick before the seek target is not part of the reset timeline"

                  Expect.equal
                      ((opened ()).Ingest(boundary 501))
                      (Error(NonCanonicalBoundary(500, 501)))
                      "the tick after the seek target waits for the start tick") ]
