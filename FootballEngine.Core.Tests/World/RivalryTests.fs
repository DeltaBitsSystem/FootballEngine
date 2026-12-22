namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World.Pulse

/// Rivalries: heat that builds from what clubs do to each other, fades between seasons, makes a clasico of their meetings
/// and fills the ground for them.
module RivalryTests =

    let private rivalry = WorldEngineConfig.defaults.Rivalry
    let private day = WorldGenerationTests.startDate.Date

    let private world () =
        WorldGenerationTests.generate 0x9E1UL []

    let private cupOf (gs: GameState) : Competition =
        gs.Competitions.Values
        |> Seq.find (fun c ->
            match c.Type with
            | NationalCup _ -> true
            | _ -> false)

    let private leagueOf (gs: GameState) : Competition =
        gs.Competitions.Values
        |> Seq.find (fun c ->
            match c.Type with
            | NationalLeague _ -> true
            | _ -> false)

    /// A decided final between two clubs, played in a cup so no league table is involved.
    let private finalOn (cup: Competition) (id: int) (home: ClubId) (away: ClubId) : MatchFacts.PlayedMatch =
        let fixture: MatchFixture =
            { Id = MatchId id
              CompetitionId = cup.Id
              Round = Some Final
              HomeClubId = home
              AwayClubId = away
              ScheduledDate = day
              Played = true
              HomeScore = Some 1
              AwayScore = Some 0
              Events = []
              Review = None
              Plans = None }

        { Id = MatchId id
          Competition = cup
          Fixture = fixture
          HomeGoals = 1
          AwayGoals = 0 }

    let private withRivalry (a: ClubId) (b: ClubId) (heat: float) (gs: GameState) : GameState =
        { gs with
            Rivalries =
                Map.ofList
                    [ GameState.rivalryKey a b,
                      ({ Clubs = (min a b, max a b)
                         Heat = heat
                         LastFlare = day }
                      : Rivalry) ] }

    let private rivalryBornCount (news: NewsCandidate list) =
        news
        |> List.filter (fun (kind, _, _, _, _) ->
            match kind with
            | NewsKind.RivalryBorn _ -> true
            | _ -> false)
        |> List.length

    let private heatTests =
        testList
            "Heat"
            [ testCase "two clubs with no history meeting in three finals cross the clasico line and are announced once"
              <| fun _ ->
                  let gs0 = world ()
                  let clubs = gs0.Clubs.Values |> Seq.map _.Id |> Seq.sort |> List.ofSeq
                  let a, b = List.item 0 clubs, List.item 1 clubs
                  let cup = cupOf gs0

                  let state, news, heats =
                      [ 1..3 ]
                      |> List.fold
                          (fun (state, news, heats) i ->
                              let next, crossed = Rivalries.apply rivalry day [ finalOn cup i a b ] [] state
                              next, news @ crossed, heats @ [ GameState.rivalryHeat a b next ])
                          (gs0, [], [])

                  Expect.equal heats [ 10.0; 20.0; 30.0 ] "each final adds the final's heat"
                  Expect.equal (rivalryBornCount news) 1 "the announcement is made on the crossing only"

                  let published = NewsDesk.publish WorldPulseConfig.defaults day news state

                  Expect.equal
                      (published.News
                       |> List.filter (fun n ->
                           match n.Kind with
                           | NewsKind.RivalryBorn _ -> true
                           | _ -> false)
                       |> List.length)
                      1
                      "RivalryBorn reaches the news once"

              testCase "heat decays each season and a faint pair is forgotten"
              <| fun _ ->
                  let gs0 = world ()
                  let clubs = gs0.Clubs.Values |> Seq.map _.Id |> Seq.sort |> List.ofSeq
                  let a, b = List.item 0 clubs, List.item 1 clubs

                  let strong = withRivalry a b 12.0 gs0

                  let afterThree =
                      Rivalries.decay rivalry (Rivalries.decay rivalry (Rivalries.decay rivalry strong))

                  Expect.floatClose
                      Accuracy.medium
                      (GameState.rivalryHeat a b afterThree)
                      (12.0 * Math.Pow(rivalry.RivalryDecay, 3.0))
                      "three seasons keep RivalryDecay of the heat each time"

                  Expect.isFalse
                      (GameState.isRivalry rivalry a b afterThree)
                      "a rivalry left unfed for three seasons is no longer a clasico"

                  // Heat just above the floor survives one season and is dropped once one season takes it below.
                  // The heat values are derived from the configured floor and decay, so the test holds for any tuning.
                  let faint = withRivalry a b (rivalry.HeatFloor / rivalry.RivalryDecay - 0.01) gs0
                  let oneSeason = Rivalries.decay rivalry faint

                  let survivor =
                      Rivalries.decay rivalry (withRivalry a b (rivalry.HeatFloor / rivalry.RivalryDecay + 0.01) gs0)

                  Expect.isEmpty oneSeason.Rivalries "heat just under the floor after one season is dropped"
                  Expect.equal survivor.Rivalries.Count 1 "heat just over the floor after one season survives"

              testCase "a pair's key does not depend on the order of its clubs"
              <| fun _ ->
                  Expect.equal
                      (GameState.rivalryKey (ClubId 3) (ClubId 7))
                      (GameState.rivalryKey (ClubId 7) (ClubId 3))
                      "the same pair, either way round"

                  Expect.notEqual
                      (GameState.rivalryKey (ClubId 3) (ClubId 7))
                      (GameState.rivalryKey (ClubId 3) (ClubId 8))
                      "different pairs differ" ]

    let private clasicoTests =
        testList
            "Clasico preview"
            [ testCase "a rivalry is previewed over the two biggest clubs once it exists"
              <| fun _ ->
                  let gs0 = world ()
                  let league = leagueOf gs0

                  let ranked =
                      league.ClubIds
                      |> List.choose (fun id -> gs0.Clubs |> Map.tryFind id)
                      |> List.sortBy (fun c -> -c.Reputation, c.Id)

                  Expect.isGreaterThanOrEqual ranked.Length 4 "the test league has room for two pairs"

                  let setRep (club: Club) (reputation: int) (gs: GameState) =
                      { gs with
                          Clubs = gs.Clubs |> Map.add club.Id { club with Reputation = reputation } }

                  let giantA, giantB = List.item 0 ranked, List.item 1 ranked
                  let minorP, minorQ = List.item 2 ranked, List.item 3 ranked

                  let base' =
                      gs0
                      |> setRep giantA 9000
                      |> setRep giantB 8000
                      |> setRep minorP 3000
                      |> setRep minorQ 2000

                  let target = day.AddDays(float 2)

                  let fixture id (home: Club) (away: Club) : MatchFixture =
                      { Id = id
                        CompetitionId = league.Id
                        Round = None
                        HomeClubId = home.Id
                        AwayClubId = away.Id
                        ScheduledDate = target
                        Played = false
                        HomeScore = None
                        AwayScore = None
                        Events = []
                        Review = None
                        Plans = None }

                  let withFixtures (gs: GameState) =
                      let comp = gs.Competitions[league.Id]

                      let fixtures =
                          comp.Fixtures
                          |> Map.add (MatchId 910_001) (fixture (MatchId 910_001) giantA giantB)
                          |> Map.add (MatchId 910_002) (fixture (MatchId 910_002) minorP minorQ)

                      { gs with
                          Competitions = gs.Competitions |> Map.add league.Id { comp with Fixtures = fixtures } }

                  let previews (gs: GameState) =
                      MatchStories.clasicoPreviews RivalryConfig.defaults WorldPulseConfig.defaults gs day
                      |> List.choose (fun (kind, _, _, _, _) ->
                          match kind with
                          | NewsKind.Clasico(h, a) -> Some(h, a)
                          | _ -> None)

                  // Without a rivalry the old rule previews the two biggest clubs.
                  let before = previews (withFixtures base')

                  Expect.isTrue
                      (before |> List.exists (fun (h, a) -> (h = giantA.Id && a = giantB.Id)))
                      "with no rivalry, the two biggest clubs are the derby"

                  // Once P and Q have a rivalry, the league's clasico is theirs and the giants' game is no longer one.
                  let after =
                      previews (withFixtures (withRivalry minorP.Id minorQ.Id rivalry.ClasicoHeat base'))

                  Expect.isTrue
                      (after |> List.exists (fun (h, a) -> h = minorP.Id && a = minorQ.Id))
                      "the rivalry is previewed"

                  Expect.isFalse
                      (after |> List.exists (fun (h, a) -> (h = giantA.Id && a = giantB.Id)))
                      "the two biggest clubs are no longer previewed while a rivalry exists" ]

    let private economyTests =
        testList
            "Gate"
            [ testCase "a rivalry fills more of the ground than the same fixture between strangers"
              <| fun _ ->
                  let config = WorldEngineConfig.defaults.Economy

                  let stranger =
                      FootballEngine.World.Economy.attendance
                          config
                          RivalryConfig.defaults
                          100_000
                          6000
                          6000
                          50
                          false
                          false

                  let derby =
                      FootballEngine.World.Economy.attendance
                          config
                          RivalryConfig.defaults
                          100_000
                          6000
                          6000
                          50
                          false
                          true

                  Expect.isGreaterThan derby stranger "the derby sells more seats" ]

    [<Tests>]
    let tests = testList "Rivalries" [ heatTests; clasicoTests; economyTests ]
