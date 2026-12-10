namespace FootballEngine.Core.Tests.World

open FootballEngine

open Expecto
open FootballEngine.Domain
open FootballEngine.Generation

/// The qualification slots that tie competitions together: finalists of other cups, places from one country only,
/// every national cup winner, and the exclusions that keep a club in one competition of its confederation.
module QualificationTests =
    let private rules =
        { PointsForWin = 3
          PointsForDraw = 1
          Tiebreakers = [ TiebreakerRule.GoalDifference ]
          Promotion = []
          Relegation = [] }

    let private competition id name kind country clubs =
        { Id = CompetitionId id
          Name = name
          BroadcastIdentity = BroadcastIdentity.generated $"test/{id}"
          Type = kind
          Country = country
          Season = 2026
          ClubIds = clubs
          Fixtures = Map.empty
          Standings = Map.empty
          KnockoutTies = Map.empty }

    /// The table is the listed order: the first club finishes top.
    let private league id country (clubs: int list) =
        let clubs = clubs |> List.map ClubId

        { competition id "League" (NationalLeague(LeagueLevel 0, rules)) (Some country) clubs with
            Standings =
                clubs
                |> List.mapi (fun i club ->
                    club,
                    { ClubId = club
                      Played = 10
                      Won = 0
                      Drawn = 0
                      Lost = 0
                      GoalsFor = 0
                      GoalsAgainst = 0
                      Points = 100 - i })
                |> Map.ofList }

    /// A cup whose final the away club won, so a rule that reads the first listed club picks the wrong winner.
    let private playedCup id name kind country (home: int) (away: int) =
        { competition id name kind country [ ClubId home; ClubId away ] with
            KnockoutTies =
                Map.ofList
                    [ 1,
                      { TieId = 1
                        Round = Final
                        HomeClubId = ClubId home
                        AwayClubId = ClubId away
                        Leg1FixtureId = None
                        Leg2FixtureId = None
                        AggregateScore = Some(0, 1)
                        WinnerId = Some(ClubId away) } ] }

    let private international =
        InternationalCup(None, StraightKnockout(SingleLeg ExtraTimeThenPenalties), [])

    let private nationalCup =
        NationalCup(StraightKnockout(SingleLeg ExtraTimeThenPenalties), [])

    let private country code confederation =
        { Country =
            { Code = code
              Name = code
              Confederation = confederation
              Flag = None }
          Names = { FirstNames = []; LastNames = [] }
          LeagueNames = []
          LeagueRules = []
          Clubs = []
          Cups = []
          CupNames = []
          Culture = PlayingCulture.neutral
          Appearance = LookProfile.neutral }

    let private resolve slots confederation countries competitions entered =
        WorldGen.resolveSlots
            slots
            confederation
            countries
            (fun _ -> 0)
            (competitions
             |> List.map (fun (comp: Competition) -> comp.Id, comp)
             |> Map.ofList)
            entered

    let private nobody (_: string) : ClubId list = []

    let tests =
        testList
            "Qualification"
            [ testCase "an international cup's final decides its winner and runner-up, not its list of entrants"
              <| fun _ ->
                  let cup = playedCup 1 "Continental Cup" international None 10 20

                  Expect.equal
                      (resolve [ CupWinner "Continental Cup" ] None [] [ cup ] nobody)
                      [ ClubId 20 ]
                      "the club that won the final is the winner"

                  Expect.equal
                      (resolve [ CupRunnerUp "Continental Cup" ] None [] [ cup ] nobody)
                      [ ClubId 10 ]
                      "the club that lost the final is the runner-up"

              testCase "places restricted to a country come from that country's league only"
              <| fun _ ->
                  let competitions = [ league 1 "AAA" [ 1; 2; 3 ]; league 2 "BBB" [ 4; 5; 6 ] ]

                  Expect.equal
                      (resolve [ CountryLeaguePosition("BBB", LeagueLevel 0, 1, 2) ] None [] competitions nobody)
                      [ ClubId 4; ClubId 5 ]
                      "the top two of BBB, and nobody from AAA"

              testCase "every national cup of the confederation sends its winner, and no cup from outside it"
              <| fun _ ->
                  let countries = [ country "AAA" UEFA; country "BBB" UEFA; country "CCC" CAF ]

                  let competitions =
                      [ playedCup 1 "Cup A" nationalCup (Some "AAA") 1 2
                        playedCup 2 "Cup B" nationalCup (Some "BBB") 3 4
                        playedCup 3 "Cup C" nationalCup (Some "CCC") 5 6 ]

                  Expect.equal
                      (resolve [ NationalCupWinners ] (Some UEFA) countries competitions nobody
                       |> List.sort)
                      [ ClubId 2; ClubId 4 ]
                      "the winners of the two UEFA cups"

              testCase "a club already entered in the named competition is left out of this one"
              <| fun _ ->
                  let competitions = [ league 1 "AAA" [ 1; 2; 3; 4 ] ]

                  let entered name =
                      if name = "Top Cup" then [ ClubId 2 ] else []

                  Expect.equal
                      (resolve
                          [ LeaguePosition(LeagueLevel 0, 1, 3); NotQualifiedFor "Top Cup" ]
                          None
                          []
                          competitions
                          entered)
                      [ ClubId 1; ClubId 3 ]
                      "club 2 plays the top cup, so it leaves a gap rather than playing both"

              testCase "a competition that qualifies from another's finalists is placed after it"
              <| fun _ ->
                  let cup slots =
                      InternationalCup(None, StraightKnockout(SingleLeg ExtraTimeThenPenalties), slots)

                  let declared =
                      [ "Super Cup", cup [ CupWinner "Top Cup"; CupWinner "Second Cup" ]
                        "Second Cup", cup [ NotQualifiedFor "Top Cup" ]
                        "Top Cup", cup [ TitleHolder ]
                        "Other Cup", cup [ TitleHolder ] ]

                  Expect.equal
                      (WorldGen.orderByQualification declared |> List.map fst)
                      [ "Top Cup"; "Other Cup"; "Second Cup"; "Super Cup" ]
                      "each competition comes after every competition it reads" ]
