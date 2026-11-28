namespace FootballEngine.Core.Tests.Systems.Players.Actions

open FootballEngine

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Kicks from the penalty mark (Law 10.3) played by the players: every kick is a penalty restart planned, set up and
/// struck in the simulation, decided by where the ball goes, and counted apart from the match score.
module ShootoutTests =

    let private unwrap result =
        match result with
        | Ok value -> value
        | Error error -> failtestf "unexpected error: %A" error

    let private book homeGoals awayGoals homeKicks awayKicks : ShootoutBook =
        { HomeGoals = homeGoals
          AwayGoals = awayGoals
          HomeKicks = homeKicks
          AwayKicks = awayKicks
          Scheduled = true
          Complete = false
          InFlight = ValueNone
          NextKickAt = 0<subtick> }

    let private input (seed: uint64) (homePlayers: int) =
        let context =
            { TestBuilders.defaultCtx () with
                HomeLineup = TestBuilders.makeLineup 0 homePlayers
                TieResolution = MatchTieResolution.PenaltiesAfterRegulation }

        { MatchId = seed
          Context = context
          Seed = seed
          EffectiveConfig = EffectiveConfig.defaultConfig
          EngineVersion = "tests" }

    /// A session put straight into a shootout, the way the reducer leaves a drawn tie at full time.
    let private shootoutSession (seed: uint64) (homePlayers: int) =
        let session =
            MatchSession.create Scheduler.systems (input seed homePlayers) MatchRunMode.Fast
            |> unwrap

        let world = session.World

        world.State <-
            { world.State with
                Flow = MatchFlow.Shootout
                Clock =
                    { world.State.Clock with
                        Phase = ClockPhase.FullTime } }

        session

    // Twenty kicks of about twelve seconds each is far beyond any realistic shootout; reaching it is a stall.
    let private limit = 20 * 60 * 40 * 1<subtick>

    let private play (session: MatchSession) =
        while session.World.State.Flow <> MatchFlow.MatchEnded
              && session.World.State.Tick < limit do
            MatchSession.advanceTo (session.World.State.Tick + 400<subtick>) session
            |> unwrap
            |> ignore

        if session.World.State.Flow <> MatchFlow.MatchEnded then
            let tail =
                session.Events
                |> Seq.filter (fun ev ->
                    match ev.Data with
                    | EventData.FootContact _ -> false
                    | _ -> true)
                |> Seq.map (fun ev -> sprintf "%d %s" (int ev.Tick) (MatchEvent.describe ev))
                |> Seq.toList
                |> List.rev
                |> List.truncate 25
                |> List.rev

            let violations =
                match session.World.State.Flow with
                | MatchFlow.Restart { Plan = Some plan } ->
                    (RestartRules.validate session.Input.Context session.World plan).Violations,
                    plan.Targets |> Array.filter (fun t -> t.Role = RestartRole.Goalkeeper)
                | _ -> [], [||]

            failtestf "stalled at %d: %A %A" (int session.World.State.Tick) violations tail

        List.ofSeq session.Events

    let private kicksOf (events: MatchEvent list) =
        events
        |> List.choose (fun ev ->
            match ev.Data with
            | EventData.ShootoutKick(side, taker, scored) -> Some(ev.Tick, side, taker, scored)
            | _ -> None)

    let private shootoutPlans (events: MatchEvent list) =
        events
        |> List.choose (fun ev ->
            match ev.Data with
            | EventData.RestartPlanned plan ->
                match plan.Cause with
                | RestartCause.ShootoutKick _ -> Some(ev.Tick, plan)
                | _ -> None
            | _ -> None)

    let shootoutTests =
        testList
            "FootballEngine.Core.Systems.Players.Actions.ShootoutTests"
            [ testCase "a shootout is over once one side cannot be caught in the first five rounds" (fun _ ->
                  Expect.isTrue (Shootout.decided 5 (book 3 0 3 3)) "3-0 after three rounds each cannot be caught"
                  Expect.isTrue (Shootout.decided 5 (book 4 1 4 3)) "4-1 with the trailing side two kicks left"
                  Expect.isFalse (Shootout.decided 5 (book 2 0 3 2)) "2-0 with three away kicks left is open"
                  Expect.isFalse (Shootout.decided 5 (book 4 4 5 4)) "the last first-round kick still matters"
                  Expect.isFalse (Shootout.decided 5 (book 5 5 5 5)) "level after five rounds goes to sudden death")

              testCase "sudden death ends only on a round that leaves the sides apart" (fun _ ->
                  Expect.isFalse (Shootout.decided 5 (book 6 5 6 5)) "the second kicker of the round still kicks"
                  Expect.isTrue (Shootout.decided 5 (book 6 5 6 6)) "a round won by one side ends it"
                  Expect.isFalse (Shootout.decided 5 (book 6 6 6 6)) "a round both score goes on")

              testCase "the home side opens every round and the sides alternate" (fun _ ->
                  Expect.equal (Shootout.nextSide (book 0 0 0 0)) ClubSide.Home "first kick"
                  Expect.equal (Shootout.nextSide (book 1 0 1 0)) ClubSide.Away "second kick of the round"
                  Expect.equal (Shootout.nextSide (book 1 1 1 1)) ClubSide.Home "next round")

              testCase "a side with more players kicks only as many as the other has" (fun _ ->
                  let session =
                      MatchSession.create Scheduler.systems (input 3UL 10) MatchRunMode.Fast |> unwrap

                  let ctx = (input 3UL 10).Context
                  let world = session.World
                  let homeOrder = SetPieceTakers.shootoutOrder ctx world ClubSide.Home
                  let awayOrder = SetPieceTakers.shootoutOrder ctx world ClubSide.Away
                  Expect.equal homeOrder.Length 10 "home has ten players"
                  Expect.equal awayOrder.Length 11 "away has eleven players"

                  let awayTakers =
                      [ for kicks in 0..20 -> SetPieceTakers.shootoutTaker ctx world ClubSide.Away kicks ]
                      |> List.choose ValueOption.toOption

                  Expect.equal (List.distinct awayTakers |> List.length) 10 "only ten away players kick"

                  Expect.equal
                      (SetPieceTakers.shootoutTaker ctx world ClubSide.Away 10)
                      (SetPieceTakers.shootoutTaker ctx world ClubSide.Away 0)
                      "nobody kicks twice before every eligible team-mate has kicked"

                  let keeper =
                      awayOrder
                      |> Array.findIndex (fun slot ->
                          (MatchWorld.profileOf ctx ClubSide.Away slot).Role = SlotRole.Goalkeeper)

                  Expect.equal keeper (awayOrder.Length - 1) "the goalkeeper is ranked last")

              testCase "every kick is a penalty the players take, one at a time, alternating sides" (fun _ ->
                  let session = shootoutSession 11UL 11

                  let homeScore, awayScore =
                      session.World.State.HomeScore, session.World.State.AwayScore

                  let events = play session
                  let kicks = kicksOf events
                  let plans = shootoutPlans events

                  let interval =
                      SimulationClock.secondsToSubTicks SimulationClock.defaultClock 3.0<second>

                  Expect.isGreaterThanOrEqual kicks.Length 6 "at least three rounds are needed to decide five"

                  kicks
                  |> List.iteri (fun i (_, side, _, _) ->
                      let expected = if i % 2 = 0 then ClubSide.Home else ClubSide.Away
                      Expect.equal side expected $"kick {i + 1} is taken by the side whose turn it is")

                  kicks
                  |> List.pairwise
                  |> List.iter (fun ((a, _, _, _), (b, _, _, _)) ->
                      Expect.isGreaterThan (b - a) interval "the next kick waits for the last to be seen out")

                  for tick, side, taker, _ in kicks do
                      let planned =
                          plans |> List.filter (fun (planTick, _) -> planTick < tick) |> List.tryLast

                      match planned with
                      | Some(_, plan) ->
                          Expect.equal plan.Kind SetPieceKind.Penalty "a shootout kick is a penalty restart"
                          Expect.equal plan.Side side "the plan is for the kicking side"
                          Expect.equal plan.Executor taker "the planned taker is the one who kicks"
                      | None -> failtest "a shootout kick without a planned restart"

                  let book = session.World.State.Shootout
                  Expect.isTrue book.Complete "the book is closed"
                  Expect.notEqual book.HomeGoals book.AwayGoals "the shootout has a winner"

                  let scored side =
                      kicks |> List.filter (fun (_, s, _, goal) -> s = side && goal) |> List.length

                  Expect.equal book.HomeGoals (scored ClubSide.Home) "home goals are the home kicks scored"
                  Expect.equal book.AwayGoals (scored ClubSide.Away) "away goals are the away kicks scored"
                  Expect.equal session.World.State.HomeScore homeScore "the match score is untouched"
                  Expect.equal session.World.State.AwayScore awayScore "the match score is untouched"

                  let goals =
                      events
                      |> List.filter (fun ev ->
                          match ev.Data with
                          | EventData.Goal _ -> true
                          | _ -> false)

                  Expect.isEmpty goals "a shootout kick never emits a match goal")

              testCase "only the taker and the defending goalkeeper stand outside the centre circle" (fun _ ->
                  let session = shootoutSession 5UL 11
                  let events = play session
                  let radius = 6.0 + 0.01

                  for _, plan in shootoutPlans events do
                      for target in plan.Targets do
                          let defendingKeeper =
                              target.Side <> plan.Side && target.Role = RestartRole.Goalkeeper

                          let onGoalLine =
                              abs (abs (float target.Position.X) - float Pitch.HalfLength) < 0.01
                              && abs (float target.Position.Y) > float Pitch.PenaltyAreaHalfWidth

                          let inCircle =
                              MatchMath.dist target.Position.X target.Position.Y 0.0<meter> 0.0<meter>
                              <= radius

                          if target.Player <> plan.Executor && not defendingKeeper then
                              Expect.isTrue
                                  (inCircle || (target.Side = plan.Side && onGoalLine))
                                  $"{target.Player} waits in the centre circle or, the kicking keeper, on the goal line")

              testCase "the shootout is reproducible from its seed" (fun _ ->
                  let first = shootoutSession 21UL 11 |> play |> kicksOf
                  let second = shootoutSession 21UL 11 |> play |> kicksOf
                  Expect.equal second first "same seed, same kicks") ]
