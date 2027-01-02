module FootballEngine.Client.Tests.MatchOnPitchTests

open System
open System.IO
open System.Numerics
open Expecto
open FootballEngine
open FootballEngine.Client.Animation
open FootballEngine.Client.Match3D
open FootballEngine.Client.Views.Components
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.LiveMatch
open FootballEngine.Settings

let private animation = AnimationConfig.defaultConfig

let private unwrap =
    function
    | Ok value -> value
    | Error error -> failtestf "%A" error

let private loaded =
    lazy
        (let assets = Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer")

         let rig = (CharacterAsset.load (Path.Combine(assets, "player.glb")) |> unwrap).Rig
         struct (rig, MotionDatabase.load (Path.Combine(assets, "motion-db.bin")) |> unwrap))

let private frameOf (snapshot: Replay.ReplaySnapshot) =
    let named (ids: PlayerId[]) = ids |> Array.map string

    MatchProjection.project
        (named snapshot.HomePlayerIds)
        (named snapshot.AwayPlayerIds)
        snapshot.HomePlayerIds
        snapshot.AwayPlayerIds
        11
        11
        (ClubId 1)
        (ClubId 2)
        "Home"
        "Away"
        None
        snapshot
        (float snapshot.Tick * float animation.TickSeconds)

let private evaluator () =
    let struct (rig, db) = loaded.Force()

    MotionPaletteEvaluator(
        rig,
        animation,
        MotionMatcher.Create(db, rig, animation, MatchingConfig.defaultConfig) |> unwrap
    )

/// One subtick of a catch as the viewer shows it.
type private Shown =
    {
        /// Centre of the ball and of Core's ball, the point between the keeper's hands and the ground under his body.
        Ball: Vector3
        Core: Vector3
        Hands: Vector3
        Place: Vector3
        Pelvis: Vector3
    }

/// The start of a catch and every subtick watched from a second before it to half a second after the ball is let go.
type private Catch = { At: int; First: int; Shown: Shown[] }

/// Catches watched: the first two of the match, a shot each.
let private wanted = 2

/// The live match every live-match test plays, up to its first catches: its frames, whether Core has the ball in a
/// keeper's hands in each, and the catches as a player watches them.
let private watched =
    lazy
        (let matchId, gs = LiveMatchTests.scheduledCareer ()

         let job =
             WorldRunner.prepareUserMatchJobWithBalance BalanceConfig.defaultConfig (WorldClockOps.init ()) gs matchId
             |> unwrap

         let session =
             MatchSession.create Scheduler.systems job.Input (MatchRunMode.Live LiveExecutionPolicy.defaultPolicy)
             |> unwrap

         let frames = ResizeArray<RenderFrame>()
         let boundaries = ResizeArray<MotionBoundary>()
         let held = ResizeArray<bool>()
         boundaries.Add(MatchSession.initialMotion session |> unwrap)

         let record () =
             frames.Add(frameOf (Replay.capture session.World))
             held.Add session.World.State.Ball.GKHoldSince.IsSome

         record ()
         let mutable caught = 0
         let mutable last = Int32.MinValue

         while (caught < wanted || int session.World.State.Tick < last + 200)
               && session.World.State.Flow <> MatchFlow.MatchEnded do
             let advance =
                 MatchSession.advanceTo (session.World.State.Tick + 1<subtick>) session |> unwrap

             boundaries.AddRange advance.Motion
             record ()

             if held[held.Count - 1] && not held[held.Count - 2] then
                 caught <- caught + 1
                 last <- int session.World.State.Tick

         let struct (rig, _) = loaded.Force()

         let watch at =
             let evaluator = evaluator ()
             let first = max 1 (at - 40)

             let identity =
                 { PlannerVersion = MotionIdentity.plannerVersion
                   ConfigHash = "kept-ball"
                   RigHash = rig.Hash
                   ProfileHash = "kept-ball"
                   TrackId = 1UL }

             let cursor =
                 boundaries
                 |> Seq.skip first
                 |> Seq.tryPick (fun boundary -> boundary.Evidence |> Array.tryHead |> Option.map _.Sequence)
                 |> Option.defaultValue 1UL

             let runtime =
                 MotionRuntime(animation, identity, startTick = first, startCursor = cursor)

             let mutable release = at

             while release < held.Count - 1 && held[release] do
                 release <- release + 1

             let until = min (held.Count - 1) (release + 20)
             let keeper = frames[at].Players |> Array.find _.HasBall

             let slot = (if keeper.IsHome then 0 else SceneRoot.awayFirst) + keeper.VisualSlot

             let pelvis = Array.IndexOf(rig.JointNodes, rig.Pelvis)

             { At = at
               First = first
               Shown =
                 [| for tick in first..until do
                        runtime.Ingest boundaries[tick] |> unwrap

                        let ok = evaluator.Evaluate(runtime, frames[tick], { Tick = tick; Fraction = 0.0f })

                        if not ok then
                            failtestf "nobody was posed at %d" tick

                        let player = frames[tick].Players |> Array.find (fun p -> p.Id = keeper.Id)

                        let root =
                            Matrix4x4.CreateRotationY(MotionInput.facing (float32 player.BodyFacing))
                            * Matrix4x4.CreateTranslation(
                                float32 player.Position.X,
                                float32 player.Height,
                                -float32 player.Position.Y
                            )

                        { Ball = evaluator.Ball
                          Core = KeptBall.Centre frames[tick].Ball
                          Hands = evaluator.Hands[slot]
                          Place = evaluator.Places[slot]
                          Pelvis =
                            Vector3.Transform(
                                Vector3.Transform(
                                    rig.Bind[rig.Pelvis].Translation,
                                    evaluator.Palettes[slot * rig.JointNodes.Length + pelvis]
                                ),
                                root
                            ) } |] }

         let catches =
             [ for tick in 1 .. held.Count - 1 do
                   if held[tick] && not held[tick - 1] then
                       tick ]
             |> List.truncate wanted
             |> List.map watch

         struct (frames, held, catches))

let private flat (v: Vector3) = Vector2(v.X, v.Z)

let tests =
    testList
        "Match on the pitch"
        [ testCase "the viewer reads a ball in a keeper's hands from the pose alone, and no other ball" (fun _ ->
              let struct (frames, held, _) = watched.Force()

              for tick in 0 .. held.Count - 1 do
                  let ball = frames[tick].Ball

                  // Core puts it down a few subticks before the kick, and from then on it is at his feet.
                  let kicking =
                      ball.FootMotion |> Option.exists (fun motion -> int motion.ContactAt > tick)

                  if ball.Held <> (held[tick] && not kicking) then
                      failtestf "at %d the viewer has it held %b and Core %b" tick ball.Held held[tick])
          testCase "a caught ball and the ring stay with the keeper's body through the dive and the way back" (fun _ ->
              let struct (frames, _, catches) = watched.Force()
              Expect.hasLength catches wanted "the match has its catches"

              for c in catches do
                  let kept =
                      c.Shown
                      |> Array.indexed
                      |> Array.filter (fun (index, _) -> frames[c.First + index].Ball.Held)

                  // The ball is carried to his hands over the first moments of a catch.
                  for index, shown in kept do
                      if c.First + index > c.At + 16 then
                          Expect.isLessThan
                              (Vector3.Distance(shown.Ball, shown.Hands))
                              0.01f
                              $"the ball is between his hands at {c.First + index}"

                      Expect.isLessThan
                          (Vector2.Distance(flat shown.Pelvis, flat shown.Place))
                          0.3f
                          $"the ring is under his body at {c.First + index}"

                  for index in 1 .. c.Shown.Length - 1 do
                      if frames[c.First + index].Ball.Held && frames[c.First + index - 1].Ball.Held then
                          Expect.isLessThan
                              (Vector3.Distance(c.Shown[index].Ball, c.Shown[index - 1].Ball))
                              0.35f
                              $"the ball never jumps at {c.First + index}"

                  let released = snd (Array.last kept)

                  Expect.isLessThan
                      (Vector2.Distance(flat released.Place, flat released.Core))
                      1.2f
                      "he is back where Core kicks it from")
          testCase "a keeper on the ground with the ball does not walk off in Core" (fun _ ->
              let struct (frames, _, catches) = watched.Force()

              for c in catches do
                  let at tick =
                      let position = frames[tick].Ball.Position
                      Vector2(float32 position.X, float32 position.Y)

                  // Half a metre is the run he caught it on; he is up again after 51 subticks.
                  Expect.isLessThan
                      (Vector2.Distance(at (c.At + 1), at (c.At + 50)))
                      0.5f
                      $"he stays where he went down at {c.At}")
          testCase "a finished match stays on the pitch, at its last moment, until its result is confirmed" (fun _ ->
              let matchId, gs = LiveMatchTests.scheduledCareer ()
              let clock = WorldClockOps.init ()

              let runtime =
                  MatchRuntime.createUserMatch matchId gs clock (Some SaveSettings.defaults) HighlightFilter.All

              let initial = AppTypes.initialState ()

              let mutable state =
                  { initial with
                      Mode = InGame(gs, managerEmployment gs)
                      WorldClock = clock
                      IsProcessing = false
                      Match =
                          { initial.Match with
                              RuntimeId = Some runtime
                              RequestedMatchId = Some matchId } }

              let wait reached =
                  let waited = Diagnostics.Stopwatch.StartNew()

                  // A whole match is simulated here, beside every other suite.
                  while not (reached state) && waited.Elapsed < TimeSpan.FromMinutes 2.0 do
                      state <- fst (AppState.update (LiveMsg(LiveMsg.RuntimePublicationAvailable runtime)) state)
                      Threading.Thread.Sleep 5

                  Expect.isNone state.Match.Error "the match runs"
                  Expect.isTrue (reached state) "the match gets there"

              MatchRuntime.start runtime ignore

              try
                  wait _.Match.Live.IsSome
                  let live = state.Match.Live.Value

                  MatchRuntime.submit
                      runtime
                      { CommandId = MatchCommandId 1UL
                        SessionId = live.SessionId
                        ExpectedRevision = live.Revision
                        IssuedAt = 0<subtick>
                        Payload = SkipAhead MatchSession.maxTicks }

                  wait _.Match.PendingResult.IsSome
                  let result = state.Match.PendingResult.Value
                  Expect.equal state.Match.RuntimeId (Some runtime) "the scene is still bound to its match"

                  let stream =
                      MatchRuntime.presentationStream runtime
                      |> Option.defaultWith (fun () -> failtest "the match has nothing left to draw")

                  Expect.isFalse stream.IsClosed "and the match still has its picture"

                  match stream.Sample(Diagnostics.Stopwatch.GetTimestamp()) with
                  | Some(Hold pose) ->
                      let frame = frameOf pose.Snapshot

                      Expect.equal
                          (frame.HomeScore, frame.AwayScore)
                          (result.HomeScore, result.AwayScore)
                          "the final score"

                      Expect.equal frame.Situation MatchSituation.Ended "after the whistle"

                      let posed =
                          stream.WithMotionReadLock(
                              (let struct (rig, _) = loaded.Force() in rig.Hash),
                              (fun source ->
                                  (evaluator ())
                                      .Evaluate(
                                          source,
                                          frame,
                                          { Tick = int pose.Tick
                                            Fraction = 0.0f }
                                      )),
                              false
                          )

                      Expect.isTrue posed "everybody is posed, or the picture before the skip would stay up"
                  | sample -> failtestf "expected the last pose to be held, got %A" sample

                  let confirmed, _ = AppState.update (LiveMsg LiveMsg.ConfirmFinish) state
                  Expect.isNone confirmed.Match.PendingResult "the result is committed"
                  Expect.isNone (MatchRuntime.presentationStream runtime) "and only then the match is closed"
              finally
                  MatchRuntime.close runtime) ]
