namespace FootballEngine.Core.Tests.World

open System
open Expecto
open FootballEngine.Domain
open FootballEngine
open FootballEngine.Generation

module SeasonCalendarTests =

    let private config = WorldEngineConfig.defaults

    let private season = 2026

    let private windowStart = DateTime(2026, 8, 1)

    let private windowEnd = DateTime(2027, 5, 31)

    let private breakStart = DateTime(2026, 12, 22)

    let private breakEnd = DateTime(2027, 1, 8)

    let private datesFor (clubs: int) =
        SeasonCalendar.leagueRoundDates config season (FixtureGen.leagueRounds clubs)

    let tests =
        testList
            "SeasonCalendar"
            [ testCase "every tested league size gets exactly one date per round"
              <| fun _ ->
                  for clubs in [ 10; 20; 28; 40 ] do
                      let rounds = FixtureGen.leagueRounds clubs

                      Expect.equal (datesFor clubs).Length rounds $"{clubs} clubs need {rounds} rounds, one date each"

              testCase "every club alternates home and away, and hosts each rival once"
              <| fun _ ->
                  for clubCount in 4..28 do
                      let clubs = [ for n in 1..clubCount -> ClubId n ]
                      let pairs = FixtureGen.roundRobinPairs clubs

                      Expect.equal
                          (pairs |> List.map (fun (_, h, a) -> h, a) |> List.distinct |> List.length)
                          (clubCount * (clubCount - 1))
                          $"{clubCount} clubs: each ordered pairing once"

                      for club in clubs do
                          let venues =
                              pairs
                              |> List.filter (fun (_, h, a) -> h = club || a = club)
                              |> List.map (fun (_, h, _) -> h = club)

                          let firstLeg = venues |> List.take (clubCount - 1)
                          let atHome = firstLeg |> List.filter id |> List.length

                          Expect.isLessThanOrEqual
                              (abs (2 * atHome - (clubCount - 1)))
                              2
                              $"{clubCount} clubs: {club} hosts half of the first leg"

                          let longestRun =
                              venues
                              |> List.fold
                                  (fun (longest, run, last) home ->
                                      let run = if Some home = last then run + 1 else 1
                                      max longest run, run, Some home)
                                  (0, 0, None)
                              |> fun (longest, _, _) -> longest

                          Expect.isLessThanOrEqual
                              longestRun
                              3
                              $"{clubCount} clubs: {club} never waits long for a home match"

              testCase "round dates are strictly increasing, inside the league window and clear of the winter break"
              <| fun _ ->
                  for clubs in [ 10; 20; 28; 40 ] do
                      let dates = datesFor clubs

                      Expect.isTrue
                          (dates |> List.pairwise |> List.forall (fun (a, b) -> a < b))
                          $"{clubs} clubs: dates must strictly increase, so no two rounds share a day"

                      Expect.isTrue
                          (dates |> List.forall (fun d -> d.Date >= windowStart && d.Date <= windowEnd))
                          $"{clubs} clubs: every round must sit inside Aug 1 to May 31"

                      Expect.isFalse
                          (dates |> List.exists (fun d -> d >= breakStart && d <= breakEnd))
                          $"{clubs} clubs: no round may fall in the winter break"

              testCase "a twenty-club league plays every round on a Saturday"
              <| fun _ ->
                  let dates = datesFor 20
                  Expect.equal dates.Length 38 "a 20-club double round robin has 38 rounds"

                  Expect.isTrue
                      (dates |> List.forall (fun d -> d.DayOfWeek = DayOfWeek.Saturday))
                      "Saturdays alone can hold 38 rounds, so no midweek day should be used"

              testCase "a twenty-eight-club league adds Wednesdays and keeps rounds at least three days apart"
              <| fun _ ->
                  let dates = datesFor 28
                  Expect.equal dates.Length 54 "a 28-club double round robin has 54 rounds"

                  let midweek = dates |> List.filter (fun d -> d.DayOfWeek <> DayOfWeek.Saturday)

                  Expect.isNonEmpty midweek "38 Saturdays cannot hold 54 rounds, so the surplus must be midweek"

                  Expect.isTrue
                      (midweek |> List.forall (fun d -> d.DayOfWeek = DayOfWeek.Wednesday))
                      "the surplus rounds are Wednesdays, the next priority after Saturdays"

                  let gaps = dates |> List.pairwise |> List.map (fun (a, b) -> (b - a).TotalDays)

                  Expect.isTrue
                      (gaps |> List.forall (fun gap -> gap >= 3.0))
                      "a Wednesday beside a Saturday is three days apart, so consecutive rounds never bunch"

              testCase
                  "the old weekly schedule for twenty-eight clubs overran the next season, the new calendar does not"
              <| fun _ ->
                  let oldLast =
                      DateTime(2026, 8, 1).AddDays(7.0 * float (FixtureGen.leagueRounds 28 - 1))

                  let nextRoll = DateTime(2027, 7, 1)

                  Expect.isGreaterThan
                      oldLast
                      nextRoll
                      "weekly rounds from Aug 1 end on Aug 7 2027, after the July 1 roll, which is the defect"

                  let newLast = datesFor 28 |> List.last

                  Expect.isLessThan newLast nextRoll "the calendar must finish the league before the roll"

              testCase "the default world engine calendar passes validation"
              <| fun _ -> Expect.isEmpty (WorldEngineConfig.validate config) "defaults must be a valid calendar"

              testCase "a league that starts before the season roll is rejected"
              <| fun _ ->
                  let early =
                      { config with
                          LeagueStartMonth = 6
                          LeagueStartDay = 1 }

                  Expect.isNonEmpty
                      (WorldEngineConfig.validate early)
                      "a league starting in June would overlap the previous season"

              testCase "a winter break outside the league window is rejected"
              <| fun _ ->
                  let outside =
                      { config with
                          WinterBreakStartMonth = 5
                          WinterBreakStartDay = 1 }

                  Expect.isNonEmpty
                      (WorldEngineConfig.validate outside)
                      "a break that starts before the league starts is not inside the window" ]
