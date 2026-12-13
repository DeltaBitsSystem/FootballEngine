namespace FootballEngine.Core.Tests.World

open FootballEngine
open System
open Expecto
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World
open FootballEngine.World.Phases
open FootballEngine.Core.Match

module WorldAdvanceTests =

    let private balance = BalanceConfig.defaultConfig

    let private config = WorldEngineConfig.defaults

    let private isLeague (comp: Competition) =
        match comp.Type with
        | NationalLeague _ -> true
        | _ -> false

    let private seasonComplete (gs: GameState) =
        let relevant =
            gs.Competitions
            |> Map.values
            |> Seq.filter (fun comp -> comp.Season = gs.Season)
            |> List.ofSeq

        not relevant.IsEmpty && relevant |> List.forall Competition.isComplete

    /// The loop a player runs by hand: one day at a time through the full world loop, the same stop rule as the runner.
    let private advanceByHand (gs: GameState) : WorldRunner.SeasonResult =
        let nextStart =
            DateTime(gs.Season + 1, config.SeasonStartMonth, config.SeasonStartDay)

        let rec playDays (clock: WorldClock) (state: GameState) : WorldClock * GameState =
            if seasonComplete state || state.CurrentDate.Date.AddDays 1.0 >= nextStart then
                clock, state
            else
                match WorldScheduler.executeDayWithBalance (balance, RunThroughMatches, clock, state) with
                | Ok day -> playDays day.Clock day.State
                | Error failure -> failtestf "day failed in %A: %s" failure.Phase failure.Message

        let clock, state = playDays (WorldClockOps.init ()) gs
        WorldRunner.advanceToNextSeasonWithBalance balance clock state

    let private advanceOneWay (gs: GameState) : WorldRunner.SeasonResult =
        match WorldRunner.simulateRestOfSeasonWithBalance balance (WorldClockOps.init ()) gs with
        | Ok result -> result
        | Error error -> failtestf "one-way season did not simulate: %A" error

    let private leagueFixtures (gs: GameState) : MatchFixture list =
        gs.Competitions
        |> Map.values
        |> Seq.filter isLeague
        |> Seq.collect (fun comp -> comp.Fixtures |> Map.values)
        |> List.ofSeq

    /// Club-days on which a club has two different league fixtures; computed here rather than from WorldInvariants,
    /// which also counts cups and would blame league fixtures for cup clashes.
    let private leagueClashes (gs: GameState) =
        leagueFixtures gs
        |> List.collect (fun f ->
            [ (f.ScheduledDate.Date, f.HomeClubId), f.Id
              (f.ScheduledDate.Date, f.AwayClubId), f.Id ])
        |> List.groupBy fst
        |> List.filter (fun (_, entries) -> entries |> List.map snd |> List.distinct |> List.length > 1)
        |> List.map fst

    let private outsideSeason (gs: GameState) =
        WorldInvariants.check config gs
        |> List.filter (fun v -> v.Code = "FIXTURE-OUTSIDE-SEASON")

    let private generated = lazy (WorldGenerationTests.generate 0xC02UL [])

    let tests =
        testList
            "WorldAdvance"
            [ testCase "one-way and day-by-day advance reach the same season"
              <| fun _ ->
                  let start = generated.Force()
                  let oneWay = advanceOneWay start
                  let byHand = advanceByHand start

                  Expect.equal oneWay.SeasonFinalGs.Season byHand.SeasonFinalGs.Season "season before the roll"

                  Expect.equal oneWay.NextSeasonGs.Season byHand.NextSeasonGs.Season "season after the roll"

                  Expect.equal oneWay.NextSeasonGs.CurrentDate byHand.NextSeasonGs.CurrentDate "date after the roll"

                  let standings (gs: GameState) =
                      gs.Competitions
                      |> Map.toList
                      |> List.filter (fun (_, comp) -> isLeague comp)
                      |> List.map (fun (id, comp) -> id, comp.Standings)

                  Expect.equal
                      (standings oneWay.SeasonFinalGs)
                      (standings byHand.SeasonFinalGs)
                      "league standings at the end of the season"

                  Expect.equal
                      oneWay.NextSeasonGs.News.Length
                      byHand.NextSeasonGs.News.Length
                      "news published over the season"

                  let retired (gs: GameState) =
                      gs.Players
                      |> Map.filter (fun _ (p: Player) -> p.Affiliation = Retired)
                      |> Map.keys
                      |> Set.ofSeq

                  Expect.equal
                      (retired oneWay.NextSeasonGs)
                      (retired byHand.NextSeasonGs)
                      "players retired by the season roll"

              testCase "the one-way season plays real fixtures, so the equality above is not vacuous"
              <| fun _ ->
                  let result = advanceOneWay (generated.Force())
                  let played = leagueFixtures result.SeasonFinalGs |> List.filter (fun f -> f.Played)

                  Expect.isNonEmpty played "the season must play its league fixtures"

                  Expect.isEmpty
                      (leagueFixtures result.NextSeasonGs |> List.filter (fun f -> f.Played))
                      "the next season starts with unplayed fixtures"

              testCase "a fresh world's league fixtures lie inside their season and never clash"
              <| fun _ ->
                  let gs = generated.Force()

                  Expect.isEmpty (outsideSeason gs) "no fixture may fall outside its season"
                  Expect.isEmpty (leagueClashes gs) "no club may play two league fixtures on one day"

              testCase "the regenerated next season's league fixtures lie inside their season and never clash"
              <| fun _ ->
                  let start = generated.Force()

                  let next =
                      SeasonGen.regenerateFixtures WorldEngineConfig.defaults { start with Season = start.Season + 1 }

                  Expect.isEmpty (outsideSeason next) "no fixture may fall outside the new season"
                  Expect.isEmpty (leagueClashes next) "no club may play two league fixtures on one day"

                  for _, comp in Map.toList next.Competitions do
                      if isLeague comp then
                          let first = DateTime(comp.Season, 8, 1)
                          let last = DateTime(comp.Season + 1, 5, 31)

                          for fixture in comp.Fixtures.Values do
                              let day = fixture.ScheduledDate.Date
                              let text = day.ToString "yyyy-MM-dd"

                              Expect.isTrue
                                  (day >= first && day <= last)
                                  $"league fixture {fixture.Id} on {text} is outside Aug 1 to May 31" ]
