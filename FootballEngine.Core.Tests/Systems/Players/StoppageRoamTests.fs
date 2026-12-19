namespace FootballEngine.Core.Tests.Systems.Players

open FootballEngine

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// While a goal or its VAR review holds play the players move on their own: the scorer celebrates and his
/// team-mates join him, the side that conceded trudges back, and both reach their kick-off places in time. Before
/// this system the bodies stood frozen with their last running velocity, so the viewer played strides on the spot.
module StoppageRoamTests =

    let private ctx = TestBuilders.formationCtx ()
    let private cfg = ctx.Config.StoppageRoam
    let private clock = SimulationClock.defaultClock
    let private perSecond = clock.SubTicksPerSecond
    let private dt = 1.0 / float perSecond

    let private sctx (context: MatchContext) : SystemContext = { Ctx = context; Clock = clock }

    let private buffer () : EventBuffer =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    let private slotOf (_: World) (side: ClubSide) (role: SlotRole) =
        let lineup = MatchWorld.lineup ctx side
        lineup.Profiles |> Array.findIndex (fun p -> p.Role = role)

    let private idOf (world: World) (side: ClubSide) (slot: int) =
        (MatchWorld.team world side).RosterIds.[slot]

    let private place (world: World) (side: ClubSide) (slot: int) (x: float) (y: float) (vx: float) (vy: float) =
        let frame = (MatchWorld.team world side).Frame
        frame.PosX.[slot] <- float32 x
        frame.PosY.[slot] <- float32 y
        frame.VelX.[slot] <- float32 vx
        frame.VelY.[slot] <- float32 vy

    /// The home striker has just scored at the away end on the run, two midfielders close behind him, every other
    /// player still carrying the pace of the attack.
    let private scoredWorld () =
        let world = TestBuilders.formationWorld ()
        let striker = slotOf world ClubSide.Home SlotRole.Striker
        place world ClubSide.Home striker 45.0 5.0 7.0 0.0

        let mids =
            (MatchWorld.lineup ctx ClubSide.Home).Profiles
            |> Array.indexed
            |> Array.filter (fun (_, p) -> p.Role = SlotRole.CenterMid)
            |> Array.map fst

        place world ClubSide.Home mids.[0] 44.0 12.0 5.0 1.0
        place world ClubSide.Home mids.[1] 46.0 16.0 5.0 -1.0

        for side in MatchWorld.sides do
            let frame = (MatchWorld.team world side).Frame

            for slot in MatchWorld.activeSlots frame do
                if frame.VelX.[slot] = 0.0f then
                    frame.VelX.[slot] <- float32 (4.0 * MatchMath.goalDirection ClubSide.Home)

        world.State <-
            { world.State with
                HomeScore = 1
                AwayScore = 0
                Ball =
                    { world.State.Ball with
                        Position =
                            { world.State.Ball.Position with
                                X = 53.5<meter>
                                Y = 1.0<meter> } } }

        world, striker, mids

    let private pauseTicks (seconds: float<second>) = Flow.durationOf clock seconds

    /// Runs the system tick by tick as the stepper would during the flow `flowAt` returns, recording every event.
    let private run (context: MatchContext) (world: World) (ticks: int) (flowAt: int -> MatchFlow) (each: int -> unit) =
        let events = ResizeArray<MatchEvent>()

        for t in 1..ticks do
            world.State <-
                { world.State with
                    Tick = world.State.Tick + 1<subtick>
                    Flow = flowAt t }

            let buf = buffer ()
            StoppageRoam.step (sctx context) (Rng.ofSeed 1UL) world buf |> ignore
            events.AddRange buf.Events
            each t

        events

    let private goalFlow (_: World) (scorer: PlayerId option) (total: int<tickDelta>) =
        fun (t: int) -> MatchFlow.GoalPause(total - t * 1<tickDelta>, ClubSide.Home, scorer)

    let private snapshot (world: World) =
        [| for side in MatchWorld.sides do
               let frame = (MatchWorld.team world side).Frame

               for slot in MatchWorld.activeSlots frame -> side, slot, float frame.PosX.[slot], float frame.PosY.[slot] |]

    let private dist (ax: float) (ay: float) (bx: float) (by: float) =
        sqrt ((ax - bx) ** 2.0 + (ay - by) ** 2.0)

    let private speedOf (world: World) side slot =
        let frame = (MatchWorld.team world side).Frame
        dist 0.0 0.0 (float frame.VelX.[slot]) (float frame.VelY.[slot])

    let private celebrations (events: ResizeArray<MatchEvent>) =
        events
        |> Seq.choose (fun ev ->
            match ev.Data with
            | EventData.GoalCelebration(scorer, side, x, y) -> Some(scorer, side, float x, float y)
            | _ -> None)
        |> List.ofSeq

    let private regroups (events: ResizeArray<MatchEvent>) =
        events
        |> Seq.choose (fun ev ->
            match ev.Data with
            | EventData.Regroup(side, pace) -> Some(side, pace)
            | _ -> None)
        |> List.ofSeq

    let tests =
        testList
            "FootballEngine.Core.Systems.Players.StoppageRoam"
            [ testCase "every body that shows a velocity covers its ground: no stride on the spot" (fun _ ->
                  let world, _, _ = scoredWorld ()
                  let total = pauseTicks ctx.Config.Match.GoalPauseDuration
                  let mutable before = snapshot world
                  let standing = float ctx.Config.Gait.StandingSpeed
                  let mutable checkedMoving = 0

                  run
                      ctx
                      world
                      (int total - 1)
                      (goalFlow
                          world
                          (Some(idOf world ClubSide.Home (slotOf world ClubSide.Home SlotRole.Striker)))
                          total)
                      (fun t ->
                          let after = snapshot world

                          for (side, slot, x0, y0), (_, _, x1, y1) in Array.zip before after do
                              let frame = (MatchWorld.team world side).Frame
                              let vx = float frame.VelX.[slot]
                              let vy = float frame.VelY.[slot]

                              // Inside the pitch the step is exactly the velocity: the body is where its velocity says.
                              let expected = dist 0.0 0.0 (vx * dt) (vy * dt)

                              // At the touchline or the goal line the step is cut short by the boundary, not the velocity.
                              let atLine =
                                  abs x1 >= float Pitch.HalfLength - 1e-3
                                  || abs y1 >= float Pitch.HalfWidth - 1e-3

                              if not atLine then
                                  Expect.isLessThan
                                      (abs (dist x0 y0 x1 y1 - expected))
                                      (1e-4 + 1e-3 * expected)
                                      $"tick {t}: {side} {slot} moved as far as its velocity says"

                              if dist 0.0 0.0 vx vy > standing then
                                  checkedMoving <- checkedMoving + 1

                                  Expect.isGreaterThan
                                      (dist x0 y0 x1 y1)
                                      0.0
                                      $"tick {t}: {side} {slot} runs and moves"

                          before <- after)
                  |> ignore

                  Expect.isGreaterThan checkedMoving 1000 "the pause had moving players to check")

              testCase "the scorer runs toward the corner flag and the team-mates near him join him" (fun _ ->
                  let world, striker, mids = scoredWorld ()
                  let total = pauseTicks ctx.Config.Match.GoalPauseDuration
                  let scorer = idOf world ClubSide.Home striker
                  let flow = goalFlow world (Some scorer) total
                  let events = ResizeArray<MatchEvent>()
                  let mutable t = 0

                  // The celebration lasts until the walk back is announced, which a tight pause brings forward.
                  while t = 0 || not world.Roam.Value.Regrouping do
                      t <- t + 1
                      let frame = world.Home.Frame
                      let before = Array.zip (Array.copy frame.PosX) (Array.copy frame.PosY)
                      events.AddRange(run ctx world 1 (fun _ -> flow t) ignore)

                      // Judge the group as it stood on the last tick of the celebration.
                      if world.Roam.Value.Regrouping then
                          for i in 0 .. before.Length - 1 do
                              frame.PosX.[i] <- fst before.[i]
                              frame.PosY.[i] <- snd before.[i]

                  Expect.isGreaterThan
                      (float t / float perSecond)
                      (float cfg.ConcededStandSeconds)
                      "the celebration ran for seconds before the walk back"

                  match celebrations events with
                  | [ (who, side, x, y) ] ->
                      Expect.equal who scorer "the scorer celebrates"
                      Expect.equal side ClubSide.Home "for his side"
                      // The corner is 26 m away, past his longest run, so the spot is 22 m toward it.
                      Expect.floatClose Accuracy.medium (dist 45.0 5.0 x y) (float cfg.CelebrationMaxRun) "run capped"
                      Expect.isGreaterThan y 5.0 "toward the near flag, on his side of the pitch"
                      let frame = world.Home.Frame

                      Expect.isLessThan
                          (dist (float frame.PosX.[striker]) (float frame.PosY.[striker]) x y)
                          1.0
                          "he reached his spot"

                      for m in mids.[0..1] do
                          Expect.isLessThan
                              (dist
                                  (float frame.PosX.[m])
                                  (float frame.PosY.[m])
                                  (float frame.PosX.[striker])
                                  (float frame.PosY.[striker]))
                              (float cfg.CelebrationRingRadius + 1.0)
                              $"team-mate {m} is in the group round him"

                      let keeper = slotOf world ClubSide.Home SlotRole.Goalkeeper
                      Expect.isLessThan (float frame.PosX.[keeper]) 0.0 "the far keeper stays out of the group"
                  | other -> failtestf "expected one celebration, got %A" other)

              testCase "the side that conceded stands first, then trudges back; its keeper goes to the ball" (fun _ ->
                  let world, striker, _ = scoredWorld ()
                  let total = pauseTicks ctx.Config.Match.GoalPauseDuration
                  let flow = goalFlow world (Some(idOf world ClubSide.Home striker)) total
                  let keeper = slotOf world ClubSide.Away SlotRole.Goalkeeper
                  // The away striker stood in the home half for the attack that conceded: he has a way to walk.
                  let defender = slotOf world ClubSide.Away SlotRole.Striker
                  let standTicks = int (float cfg.ConcededStandSeconds * float perSecond)

                  run ctx world (standTicks - 1) flow ignore |> ignore

                  Expect.isLessThan (speedOf world ClubSide.Away defender) 0.5 "the beaten defender has come to a stop"

                  let x0 = float world.Away.Frame.PosX.[defender]

                  run ctx world (3 * perSecond / 2) (fun t -> flow (t + standTicks)) ignore
                  |> ignore

                  Expect.isFalse world.Roam.Value.Regrouping "still in the celebration"
                  let x1 = float world.Away.Frame.PosX.[defender]
                  // The away side's own half is x > 0, its kick-off place beyond the halfway line from here.
                  Expect.isGreaterThan (x1 - x0) 0.5 "then he walks back toward his place"

                  Expect.isLessThanOrEqual
                      (speedOf world ClubSide.Away defender)
                      (float cfg.StrollSpeed + 1e-6)
                      "slowly"

                  let frame = world.Away.Frame
                  Expect.isGreaterThan (float frame.PosX.[keeper]) 50.0 "the keeper is on his goal line"
                  Expect.isLessThan (abs (float frame.PosY.[keeper] - 1.0)) 1.0 "by the ball in his net")

              testCase "by the kick-off everyone is in his own half and out of the centre circle" (fun _ ->
                  let world, striker, _ = scoredWorld ()
                  let total = pauseTicks ctx.Config.Match.GoalPauseDuration

                  let events =
                      run
                          ctx
                          world
                          (int total - 1)
                          (goalFlow world (Some(idOf world ClubSide.Home striker)) total)
                          ignore

                  let kicker = world.Roam.Value.KickerSlot
                  Expect.isGreaterThanOrEqual kicker 0 "the side that restarts has a kick-off taker"

                  for side, slot, x, y in snapshot world do
                      let dir = MatchMath.goalDirection side
                      Expect.isLessThanOrEqual (x * dir) 0.0 $"{side} {slot} is in his own half"

                      if side = ClubSide.Away && slot = kicker then
                          Expect.isLessThan (dist 0.0 0.0 x y) 1.5 "the taker waits at the ball"
                      else
                          Expect.isGreaterThan
                              (dist 0.0 0.0 x y)
                              (SetPieceLayout.CentreCircleRadius)
                              $"{side} {slot} is outside the centre circle"

                  Expect.equal
                      (regroups events)
                      [ ClubSide.Home, RegroupPace.Walking; ClubSide.Away, RegroupPace.Walking ]
                      "both sides announce the walk back once")

              testCase "a short pause cuts the celebration so the walk back still ends in time" (fun _ ->
                  let short =
                      { ctx with
                          Config =
                              { ctx.Config with
                                  Match =
                                      { ctx.Config.Match with
                                          GoalPauseDuration = 20.0<second> } } }

                  let world, striker, _ = scoredWorld ()
                  let total = pauseTicks short.Config.Match.GoalPauseDuration
                  let mutable regroupAt = -1

                  run
                      short
                      world
                      (int total - 1)
                      (goalFlow world (Some(idOf world ClubSide.Home striker)) total)
                      (fun t ->
                          if regroupAt < 0 && world.Roam.Value.Regrouping then
                              regroupAt <- t)
                  |> ignore

                  Expect.isLessThan
                      regroupAt
                      (int (float cfg.CelebrationSeconds * float perSecond))
                      "the return starts before the celebration would have ended"

                  for side, slot, x, _ in snapshot world do
                      Expect.isLessThanOrEqual (x * MatchMath.goalDirection side) 0.5 $"{side} {slot} made it back")

              testCase "the pace back follows the score and the clock" (fun _ ->
                  let pace = StoppageRoam.regroupPace cfg
                  Expect.equal (pace 0 1 80<matchMin>) RegroupPace.Jogging "behind late: jog"
                  Expect.equal (pace 0 1 30<matchMin>) RegroupPace.Walking "behind early: walk"
                  Expect.equal (pace 2 1 80<matchMin>) RegroupPace.Strolling "ahead late: take your time"
                  Expect.equal (pace 2 1 60<matchMin>) RegroupPace.Walking "ahead early: walk"
                  Expect.equal (pace 1 1 89<matchMin>) RegroupPace.Walking "level: walk"

                  // Late in the match the side that conceded and is now behind jogs and gets home sooner.
                  let timeOf (minute: int) =
                      let world, striker, _ = scoredWorld ()
                      let at = minute * 60 * perSecond * 1<subtick>

                      world.State <-
                          { world.State with
                              Tick = at
                              Clock =
                                  { world.State.Clock with
                                      Tick = at
                                      Phase = ClockPhase.SecondHalf } }

                      let total = pauseTicks ctx.Config.Match.GoalPauseDuration
                      let striker = idOf world ClubSide.Home striker
                      let back = slotOf world ClubSide.Away SlotRole.Striker
                      let mutable arrived = -1

                      let events =
                          run ctx world (int total - 1) (goalFlow world (Some striker) total) (fun t ->
                              let roam = world.Roam.Value

                              if
                                  arrived < 0
                                  && roam.Regrouping
                                  && dist
                                      (float world.Away.Frame.PosX.[back])
                                      (float world.Away.Frame.PosY.[back])
                                      (float roam.AwayAnchorX.[back])
                                      (float roam.AwayAnchorY.[back]) < 0.5
                              then
                                  arrived <- t)

                      regroups events, arrived

                  let lateEvents, lateArrival = timeOf 85
                  let earlyEvents, earlyArrival = timeOf 20
                  Expect.contains lateEvents (ClubSide.Away, RegroupPace.Jogging) "behind late, the away side jogs"
                  Expect.contains lateEvents (ClubSide.Home, RegroupPace.Strolling) "ahead late, the home side ambles"
                  Expect.contains earlyEvents (ClubSide.Away, RegroupPace.Walking) "early, they walk"
                  Expect.isGreaterThan lateArrival 0 "the jogging side arrives"
                  Expect.isLessThan lateArrival earlyArrival "and sooner than when it walks")

              testCase "a VAR review: they celebrate, then wait short of their places" (fun _ ->
                  let world, striker, _ = scoredWorld ()
                  let scorer = idOf world ClubSide.Home striker

                  world.State <-
                      { world.State with
                          VARReview =
                              Some
                                  { Incident = VARIncident.Offside
                                    ScoringSide = ClubSide.Home
                                    Scorer = Some scorer } }

                  let review = pauseTicks 40.0<second>

                  let events =
                      run
                          ctx
                          world
                          (int review - 1)
                          (fun t -> MatchFlow.VARReview(review - t * 1<tickDelta>, VARIncident.Offside))
                          ignore

                  Expect.equal (celebrations events |> List.length) 1 "the scorer celebrates before anyone knows"

                  Expect.equal
                      (regroups events)
                      [ ClubSide.Home, RegroupPace.Waiting; ClubSide.Away, RegroupPace.Waiting ]
                      "then both sides wait"

                  let roam = world.Roam.Value

                  for side, slot, x, y in snapshot world do
                      Expect.isLessThan (speedOf world side slot) 0.2 $"{side} {slot} stands waiting"

                      let holdX =
                          if side = ClubSide.Home then
                              roam.HomeHoldX
                          else
                              roam.AwayHoldX

                      let holdY =
                          if side = ClubSide.Home then
                              roam.HomeHoldY
                          else
                              roam.AwayHoldY

                      Expect.isLessThan
                          (dist x y (float holdX.[slot]) (float holdY.[slot]))
                          (float cfg.SeparationRadius + float cfg.ArrivalTolerance)
                          $"{side} {slot} waits at his hold"

                  Expect.isGreaterThan
                      (float world.Home.Frame.PosX.[striker])
                      0.0
                      "nobody walks all the way home before the verdict")

              testCase "a review and the pause after it are one stoppage; a new goal starts afresh" (fun _ ->
                  let world, striker, _ = scoredWorld ()
                  let scorer = idOf world ClubSide.Home striker

                  world.State <-
                      { world.State with
                          VARReview =
                              Some
                                  { Incident = VARIncident.Offside
                                    ScoringSide = ClubSide.Home
                                    Scorer = Some scorer } }

                  let review = pauseTicks 10.0<second>

                  run
                      ctx
                      world
                      40
                      (fun t -> MatchFlow.VARReview(review - t * 1<tickDelta>, VARIncident.Offside))
                      ignore
                  |> ignore

                  let since = world.Roam.Value.Since
                  let total = pauseTicks ctx.Config.Match.GoalPauseDuration
                  let events = run ctx world 40 (goalFlow world (Some scorer) total) ignore
                  Expect.equal world.Roam.Value.Since since "the pause continues the review's stoppage"
                  Expect.isEmpty (celebrations events) "the celebration is not announced twice"

                  // Play ran in between: the next stoppage is a new one.
                  world.State <-
                      { world.State with
                          Tick = world.State.Tick + 2000<subtick> }

                  let events = run ctx world 1 (goalFlow world (Some scorer) total) ignore
                  Expect.notEqual world.Roam.Value.Since since "a gap starts a new stoppage"
                  Expect.equal (celebrations events |> List.length) 1 "and its own celebration")

              testCase "an own goal leaves the benefiting side nobody to celebrate with" (fun _ ->
                  let world, _, _ = scoredWorld ()
                  let defender = slotOf world ClubSide.Away SlotRole.Defender
                  let total = pauseTicks ctx.Config.Match.GoalPauseDuration

                  let events =
                      run
                          ctx
                          world
                          (int total - 1)
                          (goalFlow world (Some(idOf world ClubSide.Away defender)) total)
                          ignore

                  Expect.isEmpty (celebrations events) "no celebration run"
                  Expect.equal world.Roam.Value.ScorerSlot -1 "no scorer on the scoring side"

                  for side, slot, x, _ in snapshot world do
                      Expect.isLessThanOrEqual (x * MatchMath.goalDirection side) 0.0 $"{side} {slot} still goes home")

              testCase "a goal with no named scorer is still a stoppage everyone walks back from" (fun _ ->
                  let world, _, _ = scoredWorld ()
                  let total = pauseTicks ctx.Config.Match.GoalPauseDuration
                  let events = run ctx world (int total - 1) (goalFlow world None total) ignore
                  Expect.isEmpty (celebrations events) "nobody to celebrate"

                  for side, slot, x, _ in snapshot world do
                      Expect.isLessThanOrEqual (x * MatchMath.goalDirection side) 0.0 $"{side} {slot} goes home")

              testCase "a player in the air when the goal stands lands; a falling one is not walked off" (fun _ ->
                  let world, striker, mids = scoredWorld ()
                  let frame = world.Home.Frame
                  frame.PosZ.[striker] <- 0.6f
                  frame.VelZ.[striker] <- 1.0f
                  let faller = mids.[0]
                  frame.VelX.[faller] <- 0.0f
                  frame.VelY.[faller] <- 0.0f

                  frame.ContactState.[faller] <-
                      { frame.ContactState.[faller] with
                          Status = BodyContactStatus.BodyFalling }

                  let x0 = float frame.PosX.[faller]
                  let y0 = float frame.PosY.[faller]
                  let total = pauseTicks ctx.Config.Match.GoalPauseDuration

                  run ctx world (2 * perSecond) (goalFlow world (Some(idOf world ClubSide.Home striker)) total) ignore
                  |> ignore

                  Expect.equal frame.PosZ.[striker] 0.0f "the scorer has landed"
                  Expect.equal frame.VelZ.[striker] 0.0f "and stands on the ground"

                  Expect.isLessThan
                      (dist x0 y0 (float frame.PosX.[faller]) (float frame.PosY.[faller]))
                      (float cfg.SeparationRadius)
                      "the falling player stays where he went down")

              testCase "a player felled just before the goal gets up and is back in his half by the kick-off" (fun _ ->
                  let world, striker, _ = scoredWorld ()
                  let frame = world.Home.Frame
                  let felled = slotOf world ClubSide.Home SlotRole.Defender
                  place world ClubSide.Home felled 50.0 -2.0 0.0 0.0

                  // The contact system that would stand him up does not run in a stoppage.
                  frame.ContactState.[felled] <-
                      { frame.ContactState.[felled] with
                          Status = BodyContactStatus.BodyRecovering
                          Stability = 0.5f
                          EnteredAt = world.State.Tick
                          ExitsAt = world.State.Tick }

                  let total = pauseTicks ctx.Config.Match.GoalPauseDuration
                  let x0 = float frame.PosX.[felled]
                  let mutable stillWhileDown = true

                  run ctx world (int total) (goalFlow world (Some(idOf world ClubSide.Home striker)) total) (fun t ->
                      if t < perSecond && abs (float frame.PosX.[felled] - x0) > 0.01 then
                          stillWhileDown <- false)
                  |> ignore

                  Expect.isTrue stillWhileDown "he does not walk off while he is getting up"

                  Expect.isLessThanOrEqual
                      (float frame.PosX.[felled] * MatchMath.goalDirection ClubSide.Home)
                      1.0
                      "he is back in his half when the kick-off is awarded")

              testCase "a player who came on after the review's wait began waits where he is" (fun _ ->
                  let world, striker, _ = scoredWorld ()
                  let scorer = idOf world ClubSide.Home striker

                  world.State <-
                      { world.State with
                          VARReview =
                              Some
                                  { Incident = VARIncident.Offside
                                    ScoringSide = ClubSide.Home
                                    Scorer = Some scorer } }

                  let review = pauseTicks 40.0<second>

                  let flow =
                      fun t -> MatchFlow.VARReview(review - t * 1<tickDelta>, VARIncident.Offside)

                  let waitStart = int (float cfg.CelebrationSeconds * float perSecond) + 1
                  run ctx world waitStart flow ignore |> ignore
                  Expect.isTrue world.Roam.Value.Waiting "the wait has begun"

                  // A substitute takes the winger's slot on the touchline with no hold of his own.
                  let slot = slotOf world ClubSide.Away SlotRole.Winger
                  world.Roam.Value.Held.[world.Home.Frame.SlotCount + slot] <- false
                  place world ClubSide.Away slot 10.0 (float Pitch.HalfWidth) 0.0 0.0
                  run ctx world (5 * perSecond) (fun t -> flow (t + waitStart)) ignore |> ignore

                  Expect.isLessThan
                      (dist
                          10.0
                          (float Pitch.HalfWidth)
                          (float world.Away.Frame.PosX.[slot])
                          (float world.Away.Frame.PosY.[slot]))
                      0.5
                      "he stays at the touchline instead of walking to an empty hold")

              testCase "the same stoppage moves the same bodies the same way" (fun _ ->
                  let play () =
                      let world, striker, _ = scoredWorld ()
                      let total = pauseTicks ctx.Config.Match.GoalPauseDuration

                      run ctx world 300 (goalFlow world (Some(idOf world ClubSide.Home striker)) total) ignore
                      |> ignore

                      snapshot world

                  Expect.equal (play ()) (play ()) "deterministic")

              testCase
                  "at half-time they walk to their kick-off places and the away side's taker goes to the ball"
                  (fun _ ->
                      let world, _, _ = scoredWorld ()
                      let total = pauseTicks 900.0<second>

                      let events =
                          run ctx world (60 * perSecond) (fun t -> MatchFlow.HalfTime(total - t * 1<tickDelta>)) ignore

                      let roam = world.Roam.Value

                      Expect.equal
                          (regroups events)
                          [ ClubSide.Home, RegroupPace.Walking; ClubSide.Away, RegroupPace.Walking ]
                          "both sides walk: the clock is stopped, there is no time to win"

                      Expect.isEmpty (celebrations events) "nobody celebrates a break"

                      Expect.equal
                          roam.KickerSlot
                          (slotOf world ClubSide.Away SlotRole.Striker)
                          "the away striker kicks off"

                      for side, slot, x, y in snapshot world do
                          let ax =
                              if side = ClubSide.Home then
                                  roam.HomeAnchorX
                              else
                                  roam.AwayAnchorX

                          let ay =
                              if side = ClubSide.Home then
                                  roam.HomeAnchorY
                              else
                                  roam.AwayAnchorY

                          Expect.isLessThan
                              (dist x y (float ax.[slot]) (float ay.[slot]))
                              (float cfg.ArrivalTolerance + 0.05)
                              $"{side} {slot} is at his place"

                          Expect.equal (speedOf world side slot) 0.0 $"{side} {slot} stands"

                      Expect.isLessThan
                          (dist
                              0.0
                              0.0
                              (float world.Away.Frame.PosX.[roam.KickerSlot])
                              (float world.Away.Frame.PosY.[roam.KickerSlot]))
                          (float cfg.KickerBehindBall + 0.5)
                          "the taker waits at the ball")

              testCase "a settled break costs nothing, and a change of players wakes it" (fun _ ->
                  let world, _, _ = scoredWorld ()
                  let total = pauseTicks 900.0<second>
                  let flow = fun t -> MatchFlow.HalfTime(total - t * 1<tickDelta>)
                  run ctx world (60 * perSecond) flow ignore |> ignore
                  Expect.isTrue world.Roam.Value.Settled "everyone is in place"
                  let still = snapshot world
                  let travelled = Array.copy world.Home.Frame.BodyTravelDistance
                  run ctx world 400 (fun t -> flow (t + 60 * perSecond)) ignore |> ignore
                  Expect.equal (snapshot world) still "nobody moves"
                  Expect.equal world.Home.Frame.BodyTravelDistance travelled "and no ground is counted"

                  // A substitution puts the new man where the old one stood and bumps the occupancy revision.
                  let slot = slotOf world ClubSide.Home SlotRole.Winger
                  place world ClubSide.Home slot 0.0 (float Pitch.HalfWidth) 0.0 0.0
                  world.Home.Frame.ActiveCache.Revision <- world.Home.Frame.ActiveCache.Revision + 1

                  run ctx world (60 * perSecond) (fun t -> flow (t + 60 * perSecond + 400)) ignore
                  |> ignore

                  let roam = world.Roam.Value

                  Expect.isLessThan
                      (dist
                          (float world.Home.Frame.PosX.[slot])
                          (float world.Home.Frame.PosY.[slot])
                          (float roam.HomeAnchorX.[slot])
                          (float roam.HomeAnchorY.[slot]))
                      (float cfg.ArrivalTolerance + 0.05)
                      "the new man walked to his place")

              testCase "before an extra period the home side kicks off" (fun _ ->
                  let world, _, _ = scoredWorld ()
                  let total = pauseTicks 120.0<second>

                  run ctx world 1 (fun t -> MatchFlow.ExtraTimeBreak(total - t * 1<tickDelta>)) ignore
                  |> ignore

                  Expect.equal
                      world.Roam.Value.KickerSlot
                      (slotOf world ClubSide.Home SlotRole.Striker)
                      "the home striker"

                  Expect.equal
                      (Flow.kickOffSide world (MatchFlow.ExtraTimeBreak total))
                      (ValueSome ClubSide.Home)
                      "the flow names the same side the system sends to the ball")

              testCase "at the final whistle everyone eases to a stop where he is" (fun _ ->
                  let world, _, _ = scoredWorld ()
                  let start = snapshot world
                  let total = pauseTicks ctx.Config.Match.FullTimeReviewDuration

                  let events =
                      run
                          ctx
                          world
                          (int total - 1)
                          (fun t -> MatchFlow.FullTimeReview(total - t * 1<tickDelta>))
                          ignore

                  Expect.equal
                      (regroups events)
                      [ ClubSide.Home, RegroupPace.Waiting; ClubSide.Away, RegroupPace.Waiting ]
                      "both sides stop"

                  Expect.equal world.Roam.Value.KickerSlot -1 "there is no kick-off to go to"
                  let accel = Locomotion.averagePropulsion ctx.Config.Movement

                  for (side, slot, x0, y0), (_, _, x1, y1) in Array.zip start (snapshot world) do
                      Expect.equal (speedOf world side slot) 0.0 $"{side} {slot} has stopped"
                      // From 7 m/s, the fastest here, braking covers v^2 / 2a; nobody walks off anywhere.
                      Expect.isLessThan
                          (dist x0 y0 x1 y1)
                          (7.0 * 7.0 / (2.0 * accel) + 0.5)
                          $"{side} {slot} stopped near where he was")

              testCase "the referee walks to his kick-off stand after a goal and holds his place for a review" (fun _ ->
                  let referee = ctx.Config.Referee
                  let schedulerCtx = sctx ctx

                  let stepOnce (world: World) =
                      let buf = buffer ()
                      Stepper.step [] schedulerCtx (Rng.ofSeed 3UL) world buf |> ignore

                  let world = TestBuilders.formationWorld ()

                  world.Officials <-
                      { world.Officials with
                          Referee = MatchOfficial.standing 40.0<meter> 10.0<meter> }

                  world.State <-
                      { world.State with
                          Flow = MatchFlow.GoalPause(pauseTicks 60.0<second>, ClubSide.Home, None) }

                  let mutable fastest = 0.0

                  for _ in 1 .. 50 * perSecond do
                      stepOnce world
                      let r = world.Officials.Referee
                      fastest <- max fastest (dist 0.0 0.0 (float r.Vx) (float r.Vy))

                  let r = world.Officials.Referee
                  Expect.isLessThanOrEqual fastest (float referee.OfficialWalkSpeed + 1e-9) "he walks"

                  Expect.isLessThan
                      (dist
                          (float r.X)
                          (float r.Y)
                          (-float referee.RefereeRestartBehind)
                          (-float referee.RefereeRestartSide))
                      0.05
                      "to the stand the kick-off gives him"

                  let world = TestBuilders.formationWorld ()

                  world.Officials <-
                      { world.Officials with
                          Referee = MatchOfficial.standing 40.0<meter> 10.0<meter> }

                  world.State <-
                      { world.State with
                          Flow = MatchFlow.VARReview(pauseTicks 60.0<second>, VARIncident.Offside) }

                  for _ in 1..perSecond do
                      stepOnce world

                  Expect.floatClose Accuracy.high (float world.Officials.Referee.X) 40.0 "he waits for the verdict"
                  Expect.floatClose Accuracy.high (float world.Officials.Referee.Y) 10.0 "where he stood") ]

    /// A real match to its first goal: through the pause the bodies move as their velocities say, and the kick-off
    /// that follows finds the players set instead of waiting on stragglers.
    let matchTests =
        testList
            "FootballEngine.Core.Systems.Players.StoppageRoam.Match"
            [ testCase "after a real goal the players walk back and the kick-off is taken without waiting" (fun _ ->
                  let unwrap result =
                      match result with
                      | Ok value -> value
                      | Error error -> failtestf "unexpected error: %A" error

                  let defaults = TestBuilders.defaultCtx ()

                  let session seed =
                      let input =
                          { MatchId = seed
                            Context = defaults
                            Seed = seed
                            EffectiveConfig = EffectiveConfig.fromBalance defaults.Config |> unwrap
                            EngineVersion = "tests" }

                      MatchSession.create Scheduler.systems input MatchRunMode.Fast |> unwrap

                  let step (s: MatchSession) =
                      MatchSession.advanceTo (s.World.State.Tick + 1<subtick>) s |> unwrap |> ignore

                  let limit = 95 * 60 * perSecond * 1<subtick>

                  let inPause (s: MatchSession) =
                      match s.World.State.Flow with
                      | MatchFlow.GoalPause _ -> true
                      | _ -> false

                  let found =
                      [ 1UL; 7UL; 19UL; 42UL ]
                      |> List.tryPick (fun seed ->
                          let s = session seed

                          while not (inPause s)
                                && s.World.State.Tick < limit
                                && s.World.State.Flow <> MatchFlow.MatchEnded do
                              step s

                          if inPause s then Some s else None)

                  match found with
                  | None -> failtest "no goal pause in any seed"
                  | Some s ->
                      let world = s.World
                      let standing = float defaults.Config.Gait.StandingSpeed
                      let mutable pauseTicks = 0

                      while inPause s do
                          let before = snapshot world
                          step s

                          if inPause s then
                              pauseTicks <- pauseTicks + 1

                              for (side, slot, x0, y0), (_, _, x1, y1) in Array.zip before (snapshot world) do
                                  if speedOf world side slot > standing then
                                      Expect.isGreaterThan (dist x0 y0 x1 y1) 0.0 $"{side} {slot} runs and moves"

                      Expect.isGreaterThan pauseTicks 0 "the pause was played"

                      for side, slot, x, _ in snapshot world do
                          Expect.isLessThanOrEqual
                              (x * MatchMath.goalDirection side)
                              1.0
                              $"{side} {slot} is back in his half when the kick-off is awarded"

                      // The kick-off is taken within its preparation, a little settling and the taker's walk-up to the
                      // ball, not at the referee's limit.
                      let awarded = world.State.Tick
                      let budget = defaults.Config.SetPiece.KickOffPrep + 4.5<second>

                      while world.State.Flow <> MatchFlow.Live
                            && float (world.State.Tick - awarded) / float perSecond < float budget + 30.0 do
                          step s

                      Expect.equal world.State.Flow MatchFlow.Live "play restarted"

                      Expect.isLessThanOrEqual
                          (float (world.State.Tick - awarded) / float perSecond)
                          (float budget)
                          "the kick-off did not wait for stragglers") ]
