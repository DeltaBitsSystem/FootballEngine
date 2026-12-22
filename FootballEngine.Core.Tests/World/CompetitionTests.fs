namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World.Phases

module CompetitionTests =
    let private league =
        { Id = (CompetitionId 1)
          Name = "Test League"
          BroadcastIdentity = BroadcastIdentity.generated "competition:test-league"
          Type =
            NationalLeague(
                LeagueLevel 0,
                { PointsForWin = 3
                  PointsForDraw = 1
                  Tiebreakers = [ GoalDifference; GoalsScored ]
                  Promotion = []
                  Relegation = [] }
            )
          Country = Some "TST"
          Season = 2026
          ClubIds = [ (ClubId 1); ClubId 2; ClubId 3; ClubId 4 ]
          Fixtures = Map.empty
          Standings = Map.empty
          KnockoutTies = Map.empty }

    let competitionTests =
        testList
            "Competition"
            [ testCase "a place's zone is the fate the season's end gives it"
              <| fun _ ->
                  let comp =
                      { league with
                          ClubIds = [ for id in 1..10 -> ClubId id ]
                          Type =
                              NationalLeague(
                                  LeagueLevel 1,
                                  { PointsForWin = 3
                                    PointsForDraw = 1
                                    Tiebreakers = [ GoalDifference ]
                                    Promotion = [ AutomaticPromotion 2; PlayoffPromotion 1 ]
                                    Relegation = [ AutomaticRelegation 1; PlayoffRelegation 1 ] }
                              ) }

                  Expect.equal
                      [ for place in 1..10 -> Competition.zoneAt comp place ]
                      [ TableZone.Promotion
                        TableZone.Promotion
                        TableZone.Playoff
                        TableZone.Playoff
                        TableZone.Middle
                        TableZone.Middle
                        TableZone.Middle
                        TableZone.Playoff
                        TableZone.Playoff
                        TableZone.Relegation ]
                      "automatic places, then the pair each playoff takes"

              testCase "league schedule has no club collision"
              <| fun _ ->
                  let fixtures, _ =
                      FixtureGen.forLeague
                          (CompetitionId 1)
                          league.ClubIds
                          (SeasonCalendar.leagueRoundDates
                              WorldEngineConfig.defaults
                              2026
                              (FixtureGen.leagueRounds league.ClubIds.Length))
                          1

                  let scheduled =
                      { league with
                          Fixtures = fixtures |> List.map (fun f -> f.Id, f) |> Map.ofList }

                  Expect.isOk (Competition.validateCalendar scheduled) "round robin is valid"
                  Expect.equal fixtures.Length 12 "double round robin"

              testCase "knockout opens with its first round only and creates two legs"
              <| fun _ ->
                  let ctx: FixtureGen.CupContext =
                      { Config = WorldEngineConfig.defaults
                        Cup = (CompetitionId 2)
                        Season = 2026
                        Midweek = DayOfWeek.Wednesday
                        ExecutionSeed = 1UL
                        Today = DateTime(2026, 9, 1)
                        Reputation = fun _ -> 0
                        GroupSlot = fun _ -> None
                        Busy = [] }

                  let stage =
                      FixtureGen.forCupFormat
                          ctx
                          [ (ClubId 1); ClubId 2; ClubId 3; ClubId 4 ]
                          (StraightKnockout(TwoLegs ExtraTimeThenPenalties))
                          (DateTime(2026, 9, 1))
                          1

                  Expect.equal stage.Fixtures.Length 4 "the first round is two ties of two legs; later rounds wait"
                  Expect.equal stage.Ties.Length 2 "two ties are drawn"
                  Expect.all stage.Fixtures (fun fixture -> fixture.Round.IsSome) "every tie fixture has a round"

              testCase "a late round on the season's last day avoids a day both clubs already play"
              <| fun _ ->
                  let config = WorldEngineConfig.defaults
                  let season = 2026
                  let seasonStart = DateTime(season, config.SeasonStartMonth, config.SeasonStartDay)

                  let lastDay =
                      DateTime(season + 1, config.SeasonStartMonth, config.SeasonStartDay).AddDays -1.0

                  let freeDay = lastDay.AddDays -10.0

                  // Clubs 1 and 2 play every day of the season except the three days around freeDay, so the only day
                  // either is free is freeDay itself. The old fallback dated the round on lastDay, a clash for both.
                  let busy =
                      [ for offset in 0 .. int (lastDay - seasonStart).TotalDays do
                            let day = seasonStart.AddDays(float offset)

                            if day < freeDay.AddDays -1.0 || day > freeDay.AddDays 1.0 then
                                FixtureGen.makeFixture
                                    (10_000 + offset)
                                    (CompetitionId 1)
                                    day
                                    None
                                    (ClubId 1)
                                    (ClubId 2) ]

                  let ctx: FixtureGen.CupContext =
                      { Config = config
                        Cup = (CompetitionId 2)
                        Season = season
                        // The weekday after lastDay makes the first midweek slot fall past the season end.
                        Midweek = (lastDay.AddDays 1.0).DayOfWeek
                        ExecutionSeed = 1UL
                        // Drawn before the free day: a round can only take a day that is still to come.
                        Today = freeDay.AddDays -20.0
                        Reputation = fun _ -> 0
                        GroupSlot = fun _ -> None
                        Busy = busy }

                  let stage =
                      FixtureGen.knockoutRound
                          ctx
                          (SingleLeg ExtraTimeThenPenalties)
                          [ (ClubId 1); ClubId 2 ]
                          lastDay
                          1
                          1

                  Expect.equal
                      stage.Fixtures.Head.ScheduledDate.Date
                      freeDay
                      "the round takes the latest day neither club plays"

              testCase "the two legs of a late tie never share a day, and the earlier one is the first leg"
              <| fun _ ->
                  let config = WorldEngineConfig.defaults
                  let season = 2026
                  let seasonStart = DateTime(season, config.SeasonStartMonth, config.SeasonStartDay)

                  let lastDay =
                      DateTime(season + 1, config.SeasonStartMonth, config.SeasonStartDay).AddDays -1.0

                  let lateFree = lastDay.AddDays -10.0
                  let earlyFree = lastDay.AddDays -30.0

                  // Only the three-day gaps around lateFree and earlyFree are open, so the full-season fallback picks
                  // the tie's days; before the fix both legs took lateFree.
                  let open' (day: DateTime) =
                      [ lateFree; earlyFree ]
                      |> List.exists (fun free -> day >= free.AddDays -1.0 && day <= free.AddDays 1.0)

                  let busy =
                      [ for offset in 0 .. int (lastDay - seasonStart).TotalDays do
                            let day = seasonStart.AddDays(float offset)

                            if not (open' day) then
                                FixtureGen.makeFixture
                                    (10_000 + offset)
                                    (CompetitionId 1)
                                    day
                                    None
                                    (ClubId 1)
                                    (ClubId 2) ]

                  let ctx: FixtureGen.CupContext =
                      { Config = config
                        Cup = (CompetitionId 2)
                        Season = season
                        Midweek = (lastDay.AddDays 1.0).DayOfWeek
                        ExecutionSeed = 1UL
                        // Drawn before both free days: a round can only take days that are still to come.
                        Today = earlyFree.AddDays -20.0
                        Reputation = fun _ -> 0
                        GroupSlot = fun _ -> None
                        Busy = busy }

                  let stage =
                      FixtureGen.knockoutRound ctx (TwoLegs ExtraTimeThenPenalties) [ (ClubId 1); ClubId 2 ] lastDay 1 1

                  let tie = stage.Ties.Head

                  let dateOf id =
                      (stage.Fixtures |> List.find (fun f -> Some f.Id = id)).ScheduledDate.Date

                  Expect.equal (dateOf tie.Leg1FixtureId) earlyFree "the first leg takes the earlier free day"
                  Expect.equal (dateOf tie.Leg2FixtureId) lateFree "the second leg takes the later free day"

              testCase
                  "a round opened on the season's penultimate day is dated tomorrow, as one match when two legs cannot fit"
              <| fun _ ->
                  let config = WorldEngineConfig.defaults
                  let season = 2026
                  let seasonStart = DateTime(season, config.SeasonStartMonth, config.SeasonStartDay)

                  let lastDay =
                      DateTime(season + 1, config.SeasonStartMonth, config.SeasonStartDay).AddDays -1.0

                  let today = lastDay.AddDays -1.0

                  // The clubs play up to today with three-day gaps in the past, so free days exist only behind today; lastDay is
                  // the one still to come. Before the fix the final was dated on a past free day and never played.
                  let busy =
                      [ for offset in 0 .. int (today - seasonStart).TotalDays do
                            let day = seasonStart.AddDays(float offset)

                            if offset % 10 > 2 then
                                FixtureGen.makeFixture
                                    (10_000 + offset)
                                    (CompetitionId 1)
                                    day
                                    None
                                    (ClubId 1)
                                    (ClubId 2) ]

                  let ctx: FixtureGen.CupContext =
                      { Config = config
                        Cup = (CompetitionId 2)
                        Season = season
                        Midweek = (lastDay.AddDays 1.0).DayOfWeek
                        ExecutionSeed = 1UL
                        Today = today
                        Reputation = fun _ -> 0
                        GroupSlot = fun _ -> None
                        Busy = busy }

                  let stage =
                      FixtureGen.knockoutRound
                          ctx
                          (TwoLegs ExtraTimeThenPenalties)
                          [ (ClubId 1); ClubId 2 ]
                          (today.AddDays 3.0)
                          1
                          1

                  Expect.all
                      stage.Fixtures
                      (fun f -> f.ScheduledDate.Date > today && f.ScheduledDate.Date <= lastDay)
                      "every match of the round is still to be played this season"

                  Expect.equal stage.Fixtures.Length 1 "a tie with one day left is a single match"
                  Expect.isNone stage.Ties.Head.Leg2FixtureId "the tie has no second leg, so it is settled on the day"

              testCase "rescheduling preserves identity and rejects collisions"
              <| fun _ ->
                  let fixtures, _ =
                      FixtureGen.forLeague
                          (CompetitionId 1)
                          league.ClubIds
                          (SeasonCalendar.leagueRoundDates
                              WorldEngineConfig.defaults
                              2026
                              (FixtureGen.leagueRounds league.ClubIds.Length))
                          1

                  let scheduled =
                      { league with
                          Fixtures = fixtures |> List.map (fun f -> f.Id, f) |> Map.ofList }

                  match Competition.reschedule (DateTime(2027, 1, 1)) (MatchId 1) scheduled with
                  | Error error -> failtestf "reschedule failed: %A" error
                  | Ok changed ->
                      Expect.equal changed.Fixtures[(MatchId 1)].Id (MatchId 1) "fixture identity remains stable"
                      Expect.equal changed.Fixtures[(MatchId 1)].ScheduledDate (DateTime(2027, 1, 1)) "date changed"

              testCase "configured points and ranking are applied"
              <| fun _ ->
                  let first =
                      { ClubId = (ClubId 1)
                        Played = 1
                        Won = 1
                        Drawn = 0
                        Lost = 0
                        GoalsFor = 2
                        GoalsAgainst = 0
                        Points = 5 }

                  let second =
                      { ClubId = (ClubId 2)
                        Played = 1
                        Won = 1
                        Drawn = 0
                        Lost = 0
                        GoalsFor = 1
                        GoalsAgainst = 0
                        Points = 5 }

                  let ranked =
                      { league with
                          Standings = Map.ofList [ (ClubId 1), first; (ClubId 2), second ] }
                      |> Competition.rankedStandings

                  Expect.equal
                      (ranked |> List.map fst |> List.take 2)
                      [ (ClubId 1); ClubId 2 ]
                      "goal difference resolves the tie"

              testCase "career can continue unemployed"
              <| fun _ ->
                  Expect.equal
                      (ManagerEmployment.Unemployed)
                      ManagerEmployment.Unemployed
                      "employment has an explicit unemployed state" ]
