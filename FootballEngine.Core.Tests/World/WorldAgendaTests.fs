namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Pulse

module WorldAgendaTests =

    let private engine = WorldEngineConfig.defaultWorldEngine
    let private market = engine.Market

    let private world = lazy (WorldGenerationTests.generate 0xA6E0UL [])

    /// The calendar of `season` on `date`, with no leagues so only the dated events can fire.
    let private calendar (season: int) (date: DateTime) : GameState =
        { world.Value with
            Season = season
            CurrentDate = date.AddDays -1.0
            Competitions = Map.empty }

    let private isWindowEvent (event: AgendaEvent) =
        match event with
        | WindowOpens _
        | DeadlineDay _
        | WindowCloses _ -> true
        | _ -> false

    let private at (year: int) (month: int, day: int) = DateTime(year, month, day)

    /// The generated world as it stands, with its own leagues and season, on the day before `date`.
    let private withLeagues (date: DateTime) : GameState =
        { world.Value with
            CurrentDate = date.AddDays -1.0 }

    let private transfer
        (id: int)
        (status: TransferOperationStatus)
        (fee: decimal)
        (buyer: ClubId)
        (updated: DateTime)
        =
        { Id = TransferOperationId id
          Player = PlayerId(9000 + id)
          Buyer = buyer
          Seller = None
          Fee = fee
          Salary = 1_000m
          ContractYears = 3
          Role = ContractRole.Starter
          MinutesPromised = 0
          Status = status
          Reason = None
          Created = updated
          Updated = updated }

    let private result
        (id: int)
        (competition: CompetitionId)
        (home: ClubId)
        (away: ClubId)
        (goals: int * int)
        (date: DateTime)
        : MatchFixture =
        { Id = (MatchId id)
          CompetitionId = competition
          Round = None
          HomeClubId = home
          AwayClubId = away
          ScheduledDate = date
          Played = true
          HomeScore = Some(fst goals)
          AwayScore = Some(snd goals)
          Events = []
          Review = None }

    /// Replaces the followed league's results with `fixtures` and returns the state and the league's id.
    let private withLeagueFixtures (fixtures: MatchFixture list) (gs: GameState) : GameState * CompetitionId =
        let id = (AgendaStories.followedLeague gs).Value

        let comp = gs.Competitions[id]

        { gs with
            Competitions =
                gs.Competitions
                |> Map.add
                    id
                    { comp with
                        Fixtures = fixtures |> List.map (fun f -> f.Id, f) |> Map.ofList } },
        id

    let private finaleOf (gs: GameState) (id: CompetitionId) (date: DateTime) =
        AgendaStories.detect engine [ LeagueFinale id ] date gs
        |> List.choose (fun (kind, _, _, _, _) ->
            match kind with
            | NewsKind.LeagueFinale(_, _, _, titleRace) -> Some titleRace
            | _ -> None)

    let private unplayed (id: int) (home: ClubId) (away: ClubId) (date: DateTime) : MatchFixture =
        { Id = (MatchId id)
          CompetitionId = (CompetitionId 0)
          Round = None
          HomeClubId = home
          AwayClubId = away
          ScheduledDate = date
          Played = false
          HomeScore = None
          AwayScore = None
          Events = []
          Review = None }

    /// The first Saturday of October in `season`, the day a single league round is played on in the tests below.
    let private roundSaturday (season: int) : DateTime =
        Seq.initInfinite (fun offset -> at season (10, 1) |> fun d -> d.AddDays(float offset))
        |> Seq.find (fun d -> d.DayOfWeek = DayOfWeek.Saturday)

    let private roundEvents (gs: GameState) (id: CompetitionId) (day: DateTime) =
        WorldAgenda.eventsOn engine gs day
        |> List.filter (fun e ->
            match e with
            | RoundEve c
            | RoundAfter c -> c = id
            | _ -> false)

    /// The offsets from `saturday` of the days in a fortnight's window on which `event` fires for `id`.
    let private eventOffsets
        (state: GameState)
        (saturday: DateTime)
        (id: CompetitionId)
        (event: CompetitionId -> AgendaEvent)
        =
        [ -7 .. 7 ]
        |> List.filter (fun offset ->
            WorldAgenda.eventsOn engine state (saturday.AddDays(float offset))
            |> WorldAgenda.contains (event id))

    /// The league stories raised on `day`, as their kind with the clubs each one names.
    let private storiesOf (state: GameState) (events: AgendaEvent list) (day: DateTime) =
        AgendaStories.detect engine events day state
        |> List.map (fun (kind, _, _, clubs, _) -> kind, clubs)

    let tests =
        testList
            "WorldAgenda"
            [ testCase "windows open, reach their deadline and shut on the configured dates in three years"
              <| fun _ ->
                  for year in [ 2031; 2032; 2033 ] do
                      let start = at year (1, 1)

                      let found =
                          [ for offset in 0..364 do
                                let day = start.AddDays(float offset)

                                for event in WorldAgenda.eventsOn engine (calendar year day) day do
                                    if isWindowEvent event then
                                        yield day, event ]

                      let expected =
                          [ at year (market.WinterOpenMonth, market.WinterOpenDay), WindowOpens WindowKind.Winter
                            at year (market.WinterCloseMonth, market.WinterCloseDay), DeadlineDay WindowKind.Winter
                            (at year (market.WinterCloseMonth, market.WinterCloseDay)).AddDays 1.0,
                            WindowCloses WindowKind.Winter
                            at year (market.SummerOpenMonth, market.SummerOpenDay), WindowOpens WindowKind.Summer
                            at year (market.SummerCloseMonth, market.SummerCloseDay), DeadlineDay WindowKind.Summer
                            (at year (market.SummerCloseMonth, market.SummerCloseDay)).AddDays 1.0,
                            WindowCloses WindowKind.Summer ]
                          |> List.sortBy fst

                      Expect.equal found expected (sprintf "window events in %d" year)

              testCase
                  "a weekly beat wired to WeekStarts falls on Mondays and runs 52 or 53 times a calendar year across rolls"
              <| fun _ ->
                  // 2030 to 2033: three season rolls, each on 1 July, and a leap year in between.
                  let start = at 2030 (1, 1)

                  let weeks =
                      [ for offset in 0..1460 -> start.AddDays(float offset) ]
                      |> List.filter (fun day ->
                          let season = if day.Month >= 7 then day.Year else day.Year - 1

                          WorldAgenda.eventsOn engine (calendar season day) day
                          |> WorldAgenda.contains WeekStarts)

                  Expect.isTrue
                      (weeks |> List.forall (fun d -> d.DayOfWeek = DayOfWeek.Monday))
                      "every weekly beat is a Monday"

                  for year in [ 2031; 2032 ] do
                      let count = weeks |> List.filter (fun d -> d.Year = year) |> List.length
                      Expect.isTrue (count = 52 || count = 53) (sprintf "%d has %d weekly beats" year count)

              // Negative control: the retired cadence counted days from 1 July, restarting at every roll, so its
              // "weeks" drifted off Mondays. The agenda uses the calendar, so the same count would not drift.
              testCase "negative control: the retired day-counter cadence drifted off Mondays after a roll"
              <| fun _ ->
                  let oldBeats =
                      [ for season in [ 2030; 2031 ] do
                            for day in 1..304 do
                                let date = (at season (7, 1)).AddDays(float day)

                                if day % 7 = 0 then
                                    yield date ]

                  let offMonday =
                      oldBeats
                      |> List.filter (fun d -> d.DayOfWeek <> DayOfWeek.Monday)
                      |> List.length

                  Expect.isGreaterThan offMonday 0 "the counter cadence was not on Mondays"

              testCase "the preseason is announced on the first day after the roll and not on the days around it"
              <| fun _ ->
                  let roll = at 2031 (7, 1)
                  let rolled = calendar 2031 roll

                  let preseason (gs: GameState) (day: DateTime) =
                      WorldAgenda.eventsOn engine gs day |> WorldAgenda.contains PreseasonStarts

                  Expect.isTrue (preseason rolled (roll.AddDays 1.0)) "the first played day after the roll"

                  Expect.isFalse
                      (preseason
                          { rolled with
                              CurrentDate = roll.AddDays 1.0 }
                          (roll.AddDays 2.0))
                      "the day after"

                  Expect.isFalse
                      (preseason (calendar 2030 (roll.AddDays -1.0)) (roll.AddDays -1.0))
                      "the last days of the old season"

              testCase "the deadline summary counts the completed deals of the window that has just shut"
              <| fun _ ->
                  let shut = at 2031 (9, 1)

                  let deals =
                      [ transfer 1 TransferOperationStatus.Completed 2_000_000m (ClubId 10) (at 2031 (8, 3))
                        transfer 2 TransferOperationStatus.Completed 7_000_000m (ClubId 11) (at 2031 (8, 20))
                        transfer 3 TransferOperationStatus.Completed 4_000_000m (ClubId 12) (at 2031 (7, 15))
                        transfer 4 TransferOperationStatus.Submitted 9_000_000m (ClubId 13) (at 2031 (8, 25))
                        transfer 5 TransferOperationStatus.Completed 50_000_000m (ClubId 14) (at 2031 (1, 10)) ]

                  let gs =
                      { calendar 2031 shut with
                          Market =
                              { world.Value.Market with
                                  Operations = deals |> List.map (fun op -> op.Id, op) |> Map.ofList } }

                  let summaries =
                      AgendaStories.detect engine [ WindowCloses WindowKind.Summer ] shut gs
                      |> List.choose (fun (kind, _, _, clubs, players) ->
                          match kind with
                          | NewsKind.DeadlineSummary(window, count, fee, buyer) ->
                              Some(window, count, fee, buyer, clubs, players)
                          | _ -> None)

                  Expect.equal
                      summaries
                      [ WindowKind.Summer, 3, 7_000_000m, (ClubId 11), [ (ClubId 11) ], [ (PlayerId 9002) ] ]
                      "three summer deals, the biggest by club 11"

              testCase "the league preview names the favourites and where the user club is expected to finish"
              <| fun _ ->
                  let kickoff = at world.Value.Season (8, 15)
                  let gs = withLeagues kickoff
                  let id = (AgendaStories.followedLeague gs).Value
                  let comp = gs.Competitions[id]

                  let previews =
                      AgendaStories.detect engine [ LeagueKickoff id ] kickoff gs
                      |> List.choose (fun (kind, _, _, _, _) ->
                          match kind with
                          | NewsKind.SeasonPreview(_, favourites, rank) -> Some(favourites, rank)
                          | _ -> None)

                  match previews with
                  | [ (favourites, Some rank) ] ->
                      Expect.equal
                          favourites.Length
                          engine.Agenda.PreviewFavourites
                          "the configured number of favourites"

                      Expect.isTrue
                          (List.forall (fun c -> List.contains c comp.ClubIds) favourites)
                          "favourites play in the league"

                      Expect.isTrue
                          (rank >= 1 && rank <= comp.ClubIds.Length)
                          "the user's expected finish is a league position"
                  | other -> failtestf "expected one preview with the user's rank, got %A" other

              testCase "the league finale is a title race when the top two were within the margin before the last round"
              <| fun _ ->
                  let last = at world.Value.Season (5, 30)
                  let baseline = withLeagues last

                  let clubs =
                      (AgendaStories.followedLeague baseline
                       |> Option.map (fun id -> baseline.Competitions[id].ClubIds))
                          .Value

                  let a, b, c, d = clubs[0], clubs[1], clubs[2], clubs[3]

                  let gs, id =
                      withLeagueFixtures
                          [ result 1 (CompetitionId 0) a c (1, 0) (last.AddDays -3.0)
                            result 2 (CompetitionId 0) b d (1, 0) (last.AddDays -2.0)
                            result 3 (CompetitionId 0) a b (0, 0) last ]
                          baseline

                  Expect.equal (finaleOf gs id last) [ true ] "level on points before the last round"

              testCase "a league round on Saturday raises its eve on Friday and its aftermath on Sunday"
              <| fun _ ->
                  let saturday = roundSaturday world.Value.Season

                  let home, away =
                      (AgendaStories.followedLeague (withLeagues saturday)
                       |> Option.map (fun id -> (withLeagues saturday).Competitions[id].ClubIds))
                          .Value
                      |> fun ids -> ids[0], ids[1]

                  let gs, id =
                      withLeagueFixtures [ unplayed 1 home away saturday ] (withLeagues saturday)

                  Expect.equal (roundEvents gs id (saturday.AddDays -1.0)) [ RoundEve id ] "Friday is the eve"
                  Expect.equal (roundEvents gs id saturday) [] "no round event on the day itself"
                  Expect.equal (roundEvents gs id (saturday.AddDays 1.0)) [ RoundAfter id ] "Sunday is the aftermath"

                  let preview =
                      AgendaStories.detect engine [ RoundEve id ] (saturday.AddDays -1.0) gs
                      |> List.choose (fun (kind, _, _, _, _) ->
                          match kind with
                          | NewsKind.MatchdayPreview(_, h, a, _, _) -> Some(h, a)
                          | _ -> None)

                  Expect.equal preview [ home, away ] "the eve previews the round's only fixture"

              testCase "a week without a round raises no round events"
              <| fun _ ->
                  let saturday = roundSaturday world.Value.Season

                  let home, away =
                      (withLeagues saturday)
                          .Competitions[(AgendaStories.followedLeague (withLeagues saturday)).Value]
                          .ClubIds
                      |> fun ids -> ids[0], ids[1]

                  let gs, id =
                      withLeagueFixtures [ unplayed 1 home away saturday ] (withLeagues saturday)

                  let quiet =
                      [ -6 .. -2 ] @ [ 2..6 ]
                      |> List.collect (fun offset -> roundEvents gs id (saturday.AddDays(float offset)))

                  Expect.equal quiet [] "Sunday to Thursday around the round carry no round events"

              testCase "the league finale is decided when the leader was well clear before the last round"
              <| fun _ ->
                  let last = at world.Value.Season (5, 30)
                  let baseline = withLeagues last

                  let clubs =
                      (AgendaStories.followedLeague baseline
                       |> Option.map (fun id -> baseline.Competitions[id].ClubIds))
                          .Value

                  let a, b, c, d = clubs[0], clubs[1], clubs[2], clubs[3]

                  let gs, id =
                      withLeagueFixtures
                          [ result 1 (CompetitionId 0) a c (1, 0) (last.AddDays -3.0)
                            result 2 (CompetitionId 0) a d (2, 0) (last.AddDays -2.0)
                            result 3 (CompetitionId 0) b c (0, 0) last ]
                          baseline

                  Expect.equal (finaleOf gs id last) [ false ] "six points clear before the last round"

              testCase
                  "a quiet week raises the table watch three days before its round and the opponent focus two days before"
              <| fun _ ->
                  let saturday = roundSaturday world.Value.Season
                  let baseline = withLeagues saturday

                  let clubs =
                      baseline.Competitions[(AgendaStories.followedLeague baseline).Value].ClubIds

                  let home, away = clubs[0], clubs[1]

                  let gs, id =
                      withLeagueFixtures
                          [ unplayed 1 home away saturday; unplayed 2 home away (saturday.AddDays 7.0) ]
                          baseline

                  Expect.equal
                      (eventOffsets gs saturday id TableWatchDay)
                      [ -3; 4 ]
                      "the Wednesday before each round, which has no round within a day"

                  Expect.equal
                      (eventOffsets gs saturday id OpponentFocusDay)
                      [ -2; 5 ]
                      "the Thursday before each round, which has no round within a day"

              testCase "a midweek round within a day of the focus dates takes both events from its week"
              <| fun _ ->
                  let saturday = roundSaturday world.Value.Season
                  let baseline = withLeagues saturday

                  let clubs =
                      baseline.Competitions[(AgendaStories.followedLeague baseline).Value].ClubIds

                  let home, away = clubs[0], clubs[1]

                  // The Wednesday round sits on the table watch day and one day before the focus day, so Saturday's week is quiet of both.
                  let gs, id =
                      withLeagueFixtures
                          [ unplayed 1 home away (saturday.AddDays -3.0)
                            unplayed 2 home away saturday
                            unplayed 3 home away (saturday.AddDays 7.0) ]
                          baseline

                  Expect.equal
                      (eventOffsets gs saturday id TableWatchDay)
                      [ -6; 4 ]
                      "no table watch on the midweek round's own week"

                  Expect.equal
                      (eventOffsets gs saturday id OpponentFocusDay)
                      [ -5; 5 ]
                      "no opponent focus on the midweek round's own week"

              testCase
                  "the table watch names the user's club, the club above it and the exact points gap, and a leader's rival below"
              <| fun _ ->
                  let saturday = roundSaturday world.Value.Season
                  let wednesday = saturday.AddDays -3.0
                  let baseline = withLeagues wednesday
                  let id = (AgendaStories.followedLeague baseline).Value
                  let clubs = baseline.Competitions[id].ClubIds
                  let a, b, c, d = clubs[0], clubs[1], clubs[2], clubs[3]

                  // Points: a 7 (won d, won c, drew b), b 4 (drew a, won c), c 3 (won d, lost to a and b), d 0.
                  let gs, _ =
                      withLeagueFixtures
                          [ result 1 id a d (1, 0) (wednesday.AddDays -6.0)
                            result 2 id a c (1, 0) (wednesday.AddDays -5.0)
                            result 3 id a b (1, 1) (wednesday.AddDays -4.0)
                            result 4 id b c (1, 0) (wednesday.AddDays -3.0)
                            result 5 id c d (1, 0) (wednesday.AddDays -2.0) ]
                          baseline

                  Expect.equal
                      (storiesOf { gs with UserClubId = c } [ TableWatchDay id ] wednesday)
                      [ NewsKind.TableWatch(id, c, b, 3, 1), [ c; b ] ]
                      "third place, one point behind the club above"

                  Expect.equal
                      (storiesOf { gs with UserClubId = a } [ TableWatchDay id ] wednesday)
                      [ NewsKind.TableWatch(id, a, b, 1, -3), [ a; b ] ]
                      "the leader, three points clear of the club below"

              testCase "the opponent focus names the next opponent, its place and its points over the last five matches"
              <| fun _ ->
                  let saturday = roundSaturday world.Value.Season
                  let baseline = withLeagues saturday
                  let id = (AgendaStories.followedLeague baseline).Value
                  let clubs = baseline.Competitions[id].ClubIds

                  Expect.isGreaterThanOrEqual
                      clubs.Length
                      4
                      "the followed league holds the four clubs of the fixtures below"

                  let user, opponent, x, y = clubs[0], clubs[1], clubs[2], clubs[3]
                  let day (k: int) = saturday.AddDays(float (k - 20))

                  // The opponent's seven matches, oldest first, take 11 points and its last five take 5, so a
                  // window that ignored the limit would read 11. Club y beats x three times for 12 points,
                  // which sits above the opponent and makes it second rather than first.
                  let played =
                      [ result 1 id opponent x (2, 0) (day 0)
                        result 2 id opponent y (1, 0) (day 1)
                        result 3 id x opponent (1, 0) (day 2)
                        result 4 id opponent x (0, 0) (day 3)
                        result 5 id opponent y (2, 1) (day 4)
                        result 6 id y opponent (2, 0) (day 5)
                        result 7 id opponent x (1, 1) (day 6)
                        result 8 id y x (1, 0) (day 7)
                        result 9 id y x (1, 0) (day 8)
                        result 10 id y x (1, 0) (day 9) ]

                  let gs, _ =
                      withLeagueFixtures (played @ [ unplayed 100 user opponent saturday ]) baseline

                  Expect.equal
                      (storiesOf { gs with UserClubId = user } [ OpponentFocusDay id ] (saturday.AddDays -2.0))
                      [ NewsKind.OpponentFocus(user, opponent, 2, 5, 5), [ user; opponent ] ]
                      "second place, five matches of form worth five points out of the eleven it took"

              testCase "no league story is raised when the user's club is outside the followed league"
              <| fun _ ->
                  let saturday = roundSaturday world.Value.Season

                  let baseline =
                      { (withLeagues saturday) with
                          UserClubId = (ClubId 999_999) }

                  let id = (AgendaStories.followedLeague baseline).Value
                  let clubs = baseline.Competitions[id].ClubIds

                  let gs, _ =
                      withLeagueFixtures
                          [ result 1 id clubs[0] clubs[1] (1, 0) (saturday.AddDays -6.0)
                            unplayed 2 clubs[0] clubs[1] saturday ]
                          baseline

                  Expect.equal
                      (storiesOf gs [ TableWatchDay id ] (saturday.AddDays -3.0))
                      []
                      "no table watch for a club outside the league"

                  Expect.equal
                      (storiesOf gs [ OpponentFocusDay id ] (saturday.AddDays -2.0))
                      []
                      "no opponent focus for a club outside the league" ]
