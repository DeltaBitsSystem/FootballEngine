namespace FootballEngine.Core.Tests.World

open FootballEngine
open Expecto
open FootballEngine.Domain
open FootballEngine.World.Phases

module LeagueProfileTests =

    let private plan philosophy =
        { Formation = Philosophy.formation philosophy
          Philosophy = philosophy
          Instructions = Philosophy.instructions philosophy }

    let private fixture id home away (score: (int * int) option) (plans: (Philosophy * Philosophy) option) =
        { Id = MatchId id
          CompetitionId = CompetitionId 1
          Round = None
          HomeClubId = ClubId home
          AwayClubId = ClubId away
          ScheduledDate = WorldGenerationTests.startDate
          Played = score.IsSome
          HomeScore = score |> Option.map fst
          AwayScore = score |> Option.map snd
          Events = []
          Review = None
          Plans = plans |> Option.map (fun (h, a) -> { Home = plan h; Away = plan a }) }

    let tests =
        testList
            "League profile"
            [ testCase "a profile counts the plans sides fielded and what each philosophy earned"
              <| fun _ ->
                  let fixtures =
                      [ fixture 1 1 2 (Some(2, 1)) (Some(Philosophy.Pressing, Philosophy.Fortress))
                        fixture 2 3 1 (Some(0, 0)) (Some(Philosophy.Fortress, Philosophy.Fluid))
                        // Played before plans were kept: it says nothing about what the league plays.
                        fixture 3 2 3 (Some(5, 0)) None
                        fixture 4 3 2 None None ]

                  match LeagueProfile.ofFixtures 3 1 fixtures with
                  | None -> failtest "two played matches with plans make a profile"
                  | Some profile ->
                      Expect.equal profile.Matches 2 "only matches with both plans count"

                      Expect.equal
                          (profile.Philosophies |> List.map (fun r -> r.Philosophy, r.Fielded, r.Points))
                          [ Philosophy.Fortress, 2, 1; Philosophy.Pressing, 1, 3; Philosophy.Fluid, 1, 1 ]
                          "the most fielded philosophy leads, each with the points it earned"

                      let fielded =
                          [ Philosophy.Pressing
                            Philosophy.Fortress
                            Philosophy.Fortress
                            Philosophy.Fluid ]

                      let pressing =
                          fielded
                          |> List.averageBy (fun p -> float (Philosophy.instructions p).PressingIntensity)

                      Expect.floatClose Accuracy.high profile.Pressing pressing "pressing is the mean fielded dial"

                      let manMarking =
                          fielded
                          |> List.averageBy (fun p ->
                              if (Philosophy.instructions p).Marking = Marking.ManToMan then
                                  1.0
                              else
                                  0.0)

                      Expect.floatClose
                          Accuracy.high
                          profile.ManMarking
                          manMarking
                          "the share of sides that marked man to man"

                      Expect.floatClose Accuracy.high profile.FreeMovement 0.25 "one side in four moved freely"

                  Expect.isNone
                      (LeagueProfile.ofFixtures 3 1 [ fixture 3 2 3 (Some(5, 0)) None ])
                      "no plans, no profile: neutral dials would be a claim nobody measured"

              testCase "a background match records the plan each side fielded"
              <| fun _ ->
                  let gs = WorldGenerationTests.generate 0xC02UL []

                  let fixtures =
                      gs.Competitions.Values
                      |> Seq.collect (fun c -> c.Fixtures |> Map.toSeq)
                      |> Seq.filter (fun (_, f) ->
                          MatchFixture.isPending f && not (MatchFixture.involves gs.UserClubId f))
                      |> Seq.sortBy fst
                      |> Seq.truncate 4
                      |> List.ofSeq

                  // Every side fields Fortress, which no generated coach is guaranteed to pick on his own.
                  let fortress =
                      { gs with
                          Clubs =
                              gs.Clubs
                              |> Map.map (fun _ club ->
                                  match club.TeamSheet with
                                  | Some sheet ->
                                      { club with
                                          TeamSheet =
                                              Some
                                                  { sheet with
                                                      Philosophy = Philosophy.Fortress
                                                      Instructions = Philosophy.instructions Philosophy.Fortress } }
                                  | None -> club) }

                  let played, _ =
                      MatchPhase.runFixtureExecutionsWithBalance
                          FootballEngine.Core.Match.BalanceConfig.defaultConfig
                          fixtures
                          fortress

                  let recorded =
                      [ for id, _ in fixtures ->
                            played.Competitions.Values |> Seq.pick (fun c -> c.Fixtures |> Map.tryFind id) ]

                  Expect.isNonEmpty recorded "the matchday was played"

                  for f in recorded do
                      Expect.isTrue f.Played "the fixture was played"

                      match f.Plans with
                      | None -> failtest "a played fixture keeps the plans it was played with"
                      | Some plans ->
                          for side in [ plans.Home; plans.Away ] do
                              Expect.equal side.Philosophy Philosophy.Fortress "the fielded philosophy is recorded"
                              Expect.equal side.Instructions.DefensiveLine 0 "with the dials it was played with" ]
