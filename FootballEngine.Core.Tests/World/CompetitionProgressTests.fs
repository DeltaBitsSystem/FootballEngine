namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World
open FootballEngine.World.Phases

module CompetitionProgressTests =

    let private config = WorldEngineConfig.defaultWorldEngine

    let private baseState = lazy (WorldGenerationTests.generate 0xC02UL [])

    let private season (gs: GameState) = gs.Season

    let private cupStart (gs: GameState) =
        DateTime(season gs, config.NationalCupStartMonth, config.NationalCupStartDay)

    // Club records are copied from the generated world, so only the reputation a test sets differs.
    let private withReputations (reputations: (ClubId * int) list) (gs: GameState) : GameState =
        let template = baseState.Value.Clubs |> Map.values |> Seq.head

        { gs with
            Clubs =
                reputations
                |> List.fold
                    (fun clubs (id, reputation) ->
                        Map.add
                            id
                            { template with
                                Reputation = reputation }
                            clubs)
                    Map.empty }

    let private emptyWorld () : GameState =
        { baseState.Value with
            Competitions = Map.empty }
        |> withReputations []

    let private ctxFor (gs: GameState) (cupId: CompetitionId) : FixtureGen.CupContext =
        { Config = config
          Cup = cupId
          Season = season gs
          Midweek = config.CupMidweekDay
          ExecutionSeed = gs.ExecutionSeed
          Today = cupStart gs
          Reputation = fun club -> gs.Clubs |> Map.tryFind club |> Option.map _.Reputation |> Option.defaultValue 0
          GroupSlot = fun _ -> None
          Busy = [] }

    // Builds the cup the way generation does: only its first stage exists until the next round is decided.
    let private cupOf (gs: GameState) (cupId: CompetitionId) (format: CupFormat) (clubs: ClubId list) : Competition =
        let stage =
            FixtureGen.forCupFormat (ctxFor gs cupId) clubs format (cupStart gs) 100_000

        { Id = cupId
          Name = "Test Cup"
          BroadcastIdentity = BroadcastIdentity.generated "competition:test-cup"
          Type = NationalCup(format, [])
          Country = Some "TST"
          Season = season gs
          ClubIds = clubs
          Fixtures = stage.Fixtures |> List.map (fun f -> f.Id, f) |> Map.ofList
          Standings = Map.empty
          KnockoutTies = FixtureGen.toTieMap stage.Ties }

    let private withCups (gs: GameState) (cups: Competition list) : GameState =
        { gs with
            Competitions = cups |> List.map (fun cup -> cup.Id, cup) |> Map.ofList }

    let private cupById (gs: GameState) (cupId: CompetitionId) : Competition = gs.Competitions[cupId]

    let private fixturesOf (cup: Competition) : MatchFixture list =
        cup.Fixtures |> Map.values |> List.ofSeq |> List.sortBy _.Id

    let private roundOf (fixture: MatchFixture) = fixture.Round

    let private withScore (home: int) (away: int) (fixture: MatchFixture) : MatchFixture =
        { fixture with
            Played = true
            HomeScore = Some home
            AwayScore = Some away }

    // Plays every fixture of one cup that the predicate selects, with the score the rule gives it.
    let private playCup
        (gs: GameState)
        (cupId: CompetitionId)
        (selected: MatchFixture -> bool)
        (scoreOf: MatchFixture -> int * int)
        : GameState =
        let cup = cupById gs cupId

        let fixtures =
            cup.Fixtures
            |> Map.map (fun _ fixture ->
                if selected fixture then
                    let home, away = scoreOf fixture
                    withScore home away fixture
                else
                    fixture)

        { gs with
            Competitions = gs.Competitions |> Map.add cupId { cup with Fixtures = fixtures } }

    let private advanceAt (date: DateTime) (gs: GameState) : GameState =
        CompetitionProgress.advance config date gs

    let private clubsOfTies (cup: Competition) : Set<ClubId> =
        cup.KnockoutTies.Values
        |> Seq.collect (fun tie -> [ tie.HomeClubId; tie.AwayClubId ])
        |> Set.ofSeq

    let private championOf (cup: Competition) : ClubId option =
        cup.KnockoutTies.Values
        |> Seq.tryFind (fun tie -> tie.Round = Final)
        |> Option.bind _.WinnerId

    let private shootoutFor (side: FootballEngine.Core.Match.ClubSide) : MatchEvent =
        { Tick = 0<subtick>
          Data = EventData.ShootoutGoal side }

    let tests =
        testList
            "CompetitionProgress"
            [ testCase "eight clubs, single leg: winners advance, including the away winner, to the final"
              <| fun _ ->
                  let gs0 = emptyWorld ()
                  let clubs = [ 901..908 ] |> List.map ClubId
                  let cupId = 500

                  let cup =
                      cupOf gs0 (CompetitionId cupId) (StraightKnockout(SingleLeg ExtraTimeThenPenalties)) clubs

                  Expect.equal cup.Fixtures.Count 4 "only the first round exists on day one"

                  let gs1 = withCups gs0 [ cup ]
                  let firstDay = (fixturesOf cup).Head.ScheduledDate

                  // Even fixtures go to the home side, odd ones to the away side, so both kinds of winner appear.
                  let scoreRound1 (fixture: MatchFixture) =
                      if int fixture.Id % 2 = 0 then 1, 0 else 0, 1

                  let gs2 =
                      playCup gs1 (CompetitionId cupId) (fun _ -> true) scoreRound1
                      |> advanceAt firstDay

                  let cup2 = cupById gs2 (CompetitionId cupId)

                  let semis =
                      fixturesOf cup2 |> List.filter (fun f -> roundOf f = Some(KnockoutRound 4))

                  Expect.equal semis.Length 2 "two semi-finals after the quarter-finals"

                  let expectedWinners =
                      fixturesOf cup
                      |> List.map (fun f ->
                          if scoreRound1 f = (1, 0) then
                              f.HomeClubId
                          else
                              f.AwayClubId)
                      |> Set.ofList

                  let semiClubs =
                      semis |> List.collect (fun f -> [ f.HomeClubId; f.AwayClubId ]) |> Set.ofList

                  Expect.equal semiClubs expectedWinners "the semi-finals are the quarter-final winners"

                  let awayWinners =
                      fixturesOf cup
                      |> List.filter (fun f -> scoreRound1 f = (0, 1))
                      |> List.map _.AwayClubId

                  Expect.isNonEmpty awayWinners "the draw produced away winners"

                  Expect.isTrue
                      (awayWinners |> List.forall (fun club -> Set.contains club semiClubs))
                      "away winners advanced"

                  let semiDay = semis.Head.ScheduledDate

                  let gs3 =
                      playCup gs2 (CompetitionId cupId) (fun f -> roundOf f = Some(KnockoutRound 4)) (fun _ -> 2, 0)
                      |> advanceAt semiDay

                  let cup3 = cupById gs3 (CompetitionId cupId)

                  let final = fixturesOf cup3 |> List.filter (fun f -> roundOf f = Some Final)
                  Expect.equal final.Length 1 "one final after the semi-finals"

                  // The semi-finals were won by their home sides (2-0 every time), so those are the finalists.
                  let semiWinners = semis |> List.map (fun f -> f.HomeClubId) |> Set.ofList
                  let finalists = Set.ofList [ final.Head.HomeClubId; final.Head.AwayClubId ]
                  Expect.equal finalists semiWinners "the finalists are the semi-final winners"

                  // The away side wins the final, so the champion must be the away club, not the first listed.
                  let gs4 =
                      playCup gs3 (CompetitionId cupId) (fun f -> roundOf f = Some Final) (fun _ -> 0, 1)
                      |> advanceAt final.Head.ScheduledDate

                  let cup4 = cupById gs4 (CompetitionId cupId)

                  Expect.equal (championOf cup4) (Some final.Head.AwayClubId) "the final's winner is the champion"

              testCase "six clubs: the weakest four play a preliminary round and the two strongest get byes"
              <| fun _ ->
                  let reputations =
                      [ ClubId 901, 4000
                        ClubId 902, 5000
                        ClubId 903, 6000
                        ClubId 904, 7000
                        ClubId 905, 8000
                        ClubId 906, 9000 ]

                  let gs0 = emptyWorld () |> withReputations reputations
                  let clubs = reputations |> List.map fst
                  let cupId = 501

                  let cup =
                      cupOf gs0 (CompetitionId cupId) (StraightKnockout(SingleLeg ExtraTimeThenPenalties)) clubs

                  let prelimClubs = clubsOfTies cup

                  Expect.equal
                      prelimClubs
                      (Set.ofList [ (ClubId 901); ClubId 902; ClubId 903; ClubId 904 ])
                      "the four weakest clubs play first"

                  Expect.equal
                      (roundOf (fixturesOf cup).Head)
                      (Some(KnockoutRound 6))
                      "the preliminary round is labelled by its entrants"

                  let gs1 = withCups gs0 [ cup ]
                  let day = (fixturesOf cup).Head.ScheduledDate

                  let gs2 =
                      playCup gs1 (CompetitionId cupId) (fun _ -> true) (fun _ -> 1, 0)
                      |> advanceAt day

                  let cup2 = cupById gs2 (CompetitionId cupId)

                  let firstRound =
                      fixturesOf cup2 |> List.filter (fun f -> roundOf f = Some(KnockoutRound 4))

                  Expect.equal firstRound.Length 2 "winners and byes make a four-club round"

                  let drawn =
                      fixturesOf cup2
                      |> List.collect (fun f -> [ f.HomeClubId; f.AwayClubId ])
                      |> Set.ofList

                  Expect.equal drawn (Set.ofList clubs) "every entrant is drawn, none is silently eliminated"

                  let byes = Set.ofList [ ClubId 905; ClubId 906 ]

                  let fourClubs =
                      firstRound
                      |> List.collect (fun f -> [ f.HomeClubId; f.AwayClubId ])
                      |> Set.ofList

                  Expect.isTrue (Set.isSubset byes fourClubs) "the strongest clubs skip the preliminary round"

              testCase "a level single leg is settled by the shootout events when they exist"
              <| fun _ ->
                  let gs0 = emptyWorld ()

                  let tie: KnockoutTie =
                      { TieId = 1
                        Round = Final
                        HomeClubId = (ClubId 901)
                        AwayClubId = (ClubId 902)
                        Leg1FixtureId = Some(MatchId 7001)
                        Leg2FixtureId = None
                        AggregateScore = None
                        WinnerId = None }

                  let fixture: MatchFixture =
                      { Id = (MatchId 7001)
                        CompetitionId = (CompetitionId 600)
                        Round = Some Final
                        HomeClubId = (ClubId 901)
                        AwayClubId = (ClubId 902)
                        ScheduledDate = DateTime(season gs0, 9, 10)
                        Played = true
                        HomeScore = Some 1
                        AwayScore = Some 1
                        Events =
                          [ shootoutFor FootballEngine.Core.Match.ClubSide.Home
                            shootoutFor FootballEngine.Core.Match.ClubSide.Away
                            shootoutFor FootballEngine.Core.Match.ClubSide.Away ]
                        Review = None
                        Plans = None }

                  let cup =
                      { Id = (CompetitionId 600)
                        Name = "Test Cup"
                        BroadcastIdentity = BroadcastIdentity.generated "competition:test-cup"
                        Type = NationalCup(StraightKnockout(SingleLeg ExtraTimeThenPenalties), [])
                        Country = Some "TST"
                        Season = season gs0
                        ClubIds = [ (ClubId 901); ClubId 902 ]
                        Fixtures = Map.ofList [ (MatchId 7001), fixture ]
                        Standings = Map.empty
                        KnockoutTies = Map.ofList [ 1, tie ] }

                  let settled = withCups gs0 [ cup ] |> advanceAt fixture.ScheduledDate

                  Expect.equal
                      (championOf (cupById settled (CompetitionId 600)))
                      (Some(ClubId 902))
                      "the side with more shootout goals wins"

              testCase "a level single leg with no shootout is a fair coin seeded by the fixture"
              <| fun _ ->
                  let gs0 = emptyWorld ()

                  let cupFor (fixtureId: MatchId) : Competition =
                      let tie: KnockoutTie =
                          { TieId = 1
                            Round = Final
                            HomeClubId = (ClubId 901)
                            AwayClubId = (ClubId 902)
                            Leg1FixtureId = Some fixtureId
                            Leg2FixtureId = None
                            AggregateScore = None
                            WinnerId = None }

                      let fixture: MatchFixture =
                          { Id = fixtureId
                            CompetitionId = CompetitionId(700 + int fixtureId)
                            Round = Some Final
                            HomeClubId = (ClubId 901)
                            AwayClubId = (ClubId 902)
                            ScheduledDate = DateTime(season gs0, 9, 10)
                            Played = true
                            HomeScore = Some 0
                            AwayScore = Some 0
                            Events = []
                            Review = None
                            Plans = None }

                      { Id = CompetitionId(700 + int fixtureId)
                        Name = "Coin Cup"
                        BroadcastIdentity = BroadcastIdentity.generated "competition:coin-cup"
                        Type = NationalCup(StraightKnockout(SingleLeg ExtraTimeThenPenalties), [])
                        Country = Some "TST"
                        Season = season gs0
                        ClubIds = [ (ClubId 901); ClubId 902 ]
                        Fixtures = Map.ofList [ fixtureId, fixture ]
                        Standings = Map.empty
                        KnockoutTies = Map.ofList [ 1, tie ] }

                  let cups = [ 1..60 ] |> List.map (fun i -> cupFor (MatchId i))
                  let resolved = withCups gs0 cups |> advanceAt (DateTime(season gs0, 9, 10))

                  let winners =
                      [ 1..60 ]
                      |> List.map (fun id -> championOf (cupById resolved (CompetitionId(700 + id))))

                  Expect.isTrue (winners |> List.contains (Some(ClubId 901))) "the home side wins some coins"
                  Expect.isTrue (winners |> List.contains (Some(ClubId 902))) "the away side wins some coins"

                  let again = withCups gs0 cups |> advanceAt (DateTime(season gs0, 9, 10))

                  let repeated =
                      [ 1..60 ]
                      |> List.map (fun id -> championOf (cupById again (CompetitionId(700 + id))))

                  Expect.equal repeated winners "the same fixtures settle the same way every time"

              testCase "two legs: the aggregate decides, not the first leg"
              <| fun _ ->
                  let gs0 = emptyWorld ()

                  let legs =
                      [ { Id = (MatchId 8001)
                          CompetitionId = (CompetitionId 800)
                          Round = Some Final
                          HomeClubId = (ClubId 901)
                          AwayClubId = (ClubId 902)
                          ScheduledDate = DateTime(season gs0, 9, 10)
                          Played = true
                          HomeScore = Some 2
                          AwayScore = Some 1
                          Events = []
                          Review = None
                          Plans = None }
                        { Id = (MatchId 8002)
                          CompetitionId = (CompetitionId 800)
                          Round = Some Final
                          HomeClubId = (ClubId 902)
                          AwayClubId = (ClubId 901)
                          ScheduledDate = DateTime(season gs0, 9, 17)
                          Played = true
                          HomeScore = Some 2
                          AwayScore = Some 0
                          Events = []
                          Review = None
                          Plans = None } ]

                  let cup =
                      { Id = (CompetitionId 800)
                        Name = "Two Legs"
                        BroadcastIdentity = BroadcastIdentity.generated "competition:two-legs"
                        Type = NationalCup(StraightKnockout(TwoLegs ExtraTimeThenPenalties), [])
                        Country = Some "TST"
                        Season = season gs0
                        ClubIds = [ (ClubId 901); ClubId 902 ]
                        Fixtures = legs |> List.map (fun f -> f.Id, f) |> Map.ofList
                        Standings = Map.empty
                        KnockoutTies =
                          Map.ofList
                              [ 1,
                                { TieId = 1
                                  Round = Final
                                  HomeClubId = (ClubId 901)
                                  AwayClubId = (ClubId 902)
                                  Leg1FixtureId = Some(MatchId 8001)
                                  Leg2FixtureId = Some(MatchId 8002)
                                  AggregateScore = None
                                  WinnerId = None } ] }

                  // 901 wins leg one 2-1 and 902 wins leg two 2-0, so 902 takes the tie 3-2 on aggregate.
                  let settled = withCups gs0 [ cup ] |> advanceAt (DateTime(season gs0, 9, 17))
                  let decided = cupById settled (CompetitionId 800) |> fun c -> c.KnockoutTies[1]
                  Expect.equal decided.WinnerId (Some(ClubId 902)) "902 wins on aggregate 3-2 despite losing leg one"
                  Expect.equal decided.AggregateScore (Some(2, 3)) "aggregate is kept on the tie"

              testCase "two legs: a level aggregate goes to the away goals under the away-goals rule"
              <| fun _ ->
                  let gs0 = emptyWorld ()

                  // Leg one: 901 2-1 902. Leg two: 902 1-0 901. Aggregate 2-2, with away goals 1 (902) against 0 (901).
                  let legs =
                      [ { Id = (MatchId 8101)
                          CompetitionId = (CompetitionId 810)
                          Round = Some Final
                          HomeClubId = (ClubId 901)
                          AwayClubId = (ClubId 902)
                          ScheduledDate = DateTime(season gs0, 9, 10)
                          Played = true
                          HomeScore = Some 2
                          AwayScore = Some 1
                          Events = []
                          Review = None
                          Plans = None }
                        { Id = (MatchId 8102)
                          CompetitionId = (CompetitionId 810)
                          Round = Some Final
                          HomeClubId = (ClubId 902)
                          AwayClubId = (ClubId 901)
                          ScheduledDate = DateTime(season gs0, 9, 17)
                          Played = true
                          HomeScore = Some 1
                          AwayScore = Some 0
                          Events = []
                          Review = None
                          Plans = None } ]

                  let cup =
                      { Id = (CompetitionId 810)
                        Name = "Away Goals"
                        BroadcastIdentity = BroadcastIdentity.generated "competition:away-goals"
                        Type = NationalCup(StraightKnockout(TwoLegs AwayGoals), [])
                        Country = Some "TST"
                        Season = season gs0
                        ClubIds = [ (ClubId 901); ClubId 902 ]
                        Fixtures = legs |> List.map (fun f -> f.Id, f) |> Map.ofList
                        Standings = Map.empty
                        KnockoutTies =
                          Map.ofList
                              [ 1,
                                { TieId = 1
                                  Round = Final
                                  HomeClubId = (ClubId 901)
                                  AwayClubId = (ClubId 902)
                                  Leg1FixtureId = Some(MatchId 8101)
                                  Leg2FixtureId = Some(MatchId 8102)
                                  AggregateScore = None
                                  WinnerId = None } ] }

                  let settled = withCups gs0 [ cup ] |> advanceAt (DateTime(season gs0, 9, 17))

                  Expect.equal
                      (championOf (cupById settled (CompetitionId 810)))
                      (Some(ClubId 902))
                      "the club that scored away wins"

              testCase "groups: the knockout opens only after the last group match and holds the top two of each group"
              <| fun _ ->
                  let rules =
                      { GroupCount = 2
                        TeamsPerGroup = 4
                        QualifyPerGroup = 2
                        PointsForWin = 3
                        PointsForDraw = 1
                        Tiebreakers = [ GoalDifference; GoalsScored ] }

                  let gs0 = emptyWorld ()
                  let clubs = [ 901..908 ] |> List.map ClubId
                  let cupId = 502

                  let cup =
                      cupOf gs0 (CompetitionId cupId) (GroupThenKnockout(rules, SingleLeg ExtraTimeThenPenalties)) clubs

                  Expect.equal cup.Fixtures.Count 12 "two groups of four, each a single round robin"
                  Expect.isEmpty cup.KnockoutTies "no knockout before the groups finish"

                  let score (fixture: MatchFixture) =
                      match int fixture.Id % 3 with
                      | 0 -> 0, 1
                      | 1 -> 2, 0
                      | _ -> 1, 1

                  let fixtures = fixturesOf cup
                  let last = List.last fixtures

                  let gs1 = withCups gs0 [ cup ]

                  let gs2 =
                      playCup gs1 (CompetitionId cupId) (fun f -> f.Id <> last.Id) score
                      |> advanceAt (cup.Fixtures[last.Id].ScheduledDate)

                  Expect.isEmpty
                      (cupById gs2 (CompetitionId cupId)).KnockoutTies
                      "the last group match is still to be played"

                  let gs3 =
                      playCup gs2 (CompetitionId cupId) (fun f -> f.Id = last.Id) score
                      |> advanceAt last.ScheduledDate

                  let decided = cupById gs3 (CompetitionId cupId)

                  // Reference table: points, then goal difference, then goals scored, then the lower id.
                  let table =
                      fixtures
                      |> List.fold
                          (fun (acc: Map<ClubId, int * int * int>) f ->
                              let h, a = score f

                              let add club (goalsFor: int) (goalsAgainst: int) (points: int) acc =
                                  let p, gf, ga = acc |> Map.tryFind club |> Option.defaultValue (0, 0, 0)

                                  acc |> Map.add club (p + points, gf + goalsFor, ga + goalsAgainst)

                              let homePoints =
                                  if h > a then 3
                                  elif h = a then 1
                                  else 0

                              let awayPoints =
                                  if a > h then 3
                                  elif h = a then 1
                                  else 0

                              acc |> add f.HomeClubId h a homePoints |> add f.AwayClubId a h awayPoints)
                          Map.empty

                  let groupOf club =
                      fixtures
                      |> List.pick (fun f ->
                          match f.Round with
                          | Some(GroupStage g) when f.HomeClubId = club || f.AwayClubId = club -> Some g
                          | _ -> None)

                  let expected =
                      [ 0; 1 ]
                      |> List.collect (fun group ->
                          clubs
                          |> List.filter (fun club -> groupOf club = group)
                          |> List.sortBy (fun club ->
                              let p, gf, ga = table[club]
                              -p, -(gf - ga), -gf, club)
                          |> List.truncate 2)
                      |> Set.ofList

                  let entrants = clubsOfTies decided
                  Expect.equal entrants expected "the top two of each group reach the knockout"
                  Expect.equal decided.KnockoutTies.Count 2 "four entrants make two ties"

                  let lastGroupDay = last.ScheduledDate

                  let knockoutDays =
                      fixturesOf decided
                      |> List.filter (fun f ->
                          match f.Round with
                          | Some(KnockoutRound _) -> true
                          | _ -> false)
                      |> List.map _.ScheduledDate

                  Expect.isNonEmpty knockoutDays "the knockout fixtures exist"

                  Expect.isTrue
                      (knockoutDays |> List.forall (fun day -> day > lastGroupDay))
                      "knockout starts after the groups"

              testCase "a generated season decides every cup and crowns a champion the ceremony publishes"
              <| fun _ ->
                  let gs: GameState = baseState.Value

                  match
                      WorldRunner.simulateRestOfSeasonWithBalance BalanceConfig.defaultConfig (WorldClockOps.init ()) gs
                  with
                  | Error error -> failtestf "season did not simulate: %A" error
                  | Ok result ->
                      let finished = result.SeasonFinalGs

                      let isCup (comp: Competition) : bool =
                          match comp.Type with
                          | NationalCup _
                          | InternationalCup _
                          | NationsCup _ -> true
                          | NationalLeague _
                          | NationalTeamSeries _ -> false

                      let cups =
                          finished.Competitions
                          |> Map.toList
                          |> List.filter (fun (_, comp: Competition) -> comp.Season = gs.Season && isCup comp)

                      Expect.isNonEmpty cups "the generated world has cups"

                      for compId, cup in cups do
                          match championOf cup with
                          | None -> failtestf "cup %d has no champion" (int compId)
                          | Some champion ->
                              let published =
                                  result.NextSeasonGs.News
                                  |> List.exists (fun (news: NewsItem) ->
                                      match news.Kind with
                                      | NewsKind.Champion(club, cid) -> cid = compId && club = champion
                                      | _ -> false)

                              Expect.isTrue published (sprintf "cup %d champion is published" (int compId))

                      let codes (state: GameState) =
                          WorldInvariants.check config state
                          |> List.map _.Code
                          |> List.filter (fun code -> code = "FIXTURE-CLASH" || code = "EMPTY-COMPETITION")

                      Expect.isEmpty (codes finished) "the finished season has no clashes and no empty cups"
                      Expect.isEmpty (codes result.NextSeasonGs) "the next season has no clashes and no empty cups" ]
