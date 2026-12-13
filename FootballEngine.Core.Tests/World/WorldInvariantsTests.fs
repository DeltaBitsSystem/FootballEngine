namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World

/// Each law has a violating state and a repaired copy of it: the code must appear only for the broken one.
module WorldInvariantsTests =

    // The same tiny TST dataset as WorldGenerationTests, which keeps its copy private.
    let private countryJson =
        """{"id":"test.world:country/tst","kind":"country","schema":1,"code":"TST","confederation":"UEFA","nameKey":"test.world:country/tst.name","domain":{"Country":{"Code":"TST","Name":"Testland","Confederation":"UEFA"},"Names":{"FirstNames":["Alex","Sam"],"LastNames":["Stone","River"]},"LeagueNames":["Test League"],"LeagueRules":[{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":[],"Relegation":[]}],"Clubs":[{"Name":"North FC","LeagueLevel":0,"Reputation":7000},{"Name":"South FC","LeagueLevel":0,"Reputation":6500},{"Name":"East FC","LeagueLevel":0,"Reputation":null},{"Name":"West FC","LeagueLevel":0,"Reputation":null}],"Cups":[{"Name":"Test Cup","Format":"SK:SingleLeg:ExtraTimeThenPenalties"}]}}"""

    let private competitionJson =
        """{"id":"test.world:competition/test-cup","kind":"competition","schema":1,"nameKey":"test.world:competition/test-cup.name","domain":{"Name":"Test International","Confederation":"UEFA","Format":"GTK:2;2;1;3;1;GD,GS,H2H~TwoLegs:ExtraTimeThenPenalties","Qualification":[{"Kind":"LeaguePosition","Level":0,"FromPos":1,"ToPos":2,"CompetitionName":null,"Slots":null},{"Kind":"CupWinner","Level":null,"FromPos":null,"ToPos":null,"CompetitionName":"Test Cup","Slots":null}]}}"""

    let private package: ModPackage =
        { Manifest =
            { Id = ModId "test.world"
              Version = "1.0.0"
              Dependencies = []
              Priority = 0
              Before = []
              After = [] }
          PackageSha256 = "sha-test-world"
          SportsContent =
            Map.ofList
                [ ContentId "test.world:country/tst", countryJson
                  ContentId "test.world:competition/test-cup", competitionJson ]
          Translations = Map.empty
          Assets = Map.empty
          Patches = [] }

    let private resolved: ResolvedDataSet =
        match
            ModResolution.resolve
                [ { RelativePath = "test-world.femod"
                    Package = package } ]
        with
        | Ok value -> value
        | Error error -> failwithf "test dataset did not resolve: %A" error


    let private generate seed =
        match
            WorldGen.generateNewGame
                resolved
                seed
                (DateTime(2034, 3, 17, 9, 30, 0, DateTimeKind.Utc))
                "TST"
                "Test Manager"
                []
        with
        | Ok value -> value
        | Error error -> failtestf "generation failed: %A" error

    let private config = WorldEngineConfig.defaults

    let private fresh () = generate 0xC02UL

    let private codes (gs: GameState) : string list =
        WorldInvariants.check config gs |> List.map _.Code

    let private reportedFor (code: string) (entity: string) (gs: GameState) : bool =
        WorldInvariants.check config gs
        |> List.exists (fun v -> v.Code = code && v.Entity = entity)

    let private assertReported (code: string) (broken: GameState) (repaired: GameState) =
        Expect.contains (codes broken) code $"{code} must be reported for the broken state"
        Expect.isFalse (List.contains code (codes repaired)) $"{code} must not be reported for the repaired state"

    let private clubList (gs: GameState) = gs.Clubs |> Map.toList

    let private withClub (clubId: ClubId) (club: Club) (gs: GameState) =
        { gs with
            Clubs = gs.Clubs |> Map.add clubId club }

    let private allFixtures (gs: GameState) : (CompetitionId * MatchFixture) list =
        [ for KeyValue(compId, comp) in gs.Competitions do
              for KeyValue(_, fixture) in comp.Fixtures do
                  yield compId, fixture ]

    let private replaceFixture (compId: CompetitionId) (fixture: MatchFixture) (gs: GameState) =
        { gs with
            Competitions =
                gs.Competitions
                |> Map.change
                    compId
                    (Option.map (fun comp ->
                        { comp with
                            Fixtures = Map.add fixture.Id fixture comp.Fixtures })) }

    let tests =
        testList
            "World invariants"
            [ testCase "a fresh TST world has no ownership, goalkeeper or wage violations"
              <| fun _ ->
                  let blocking =
                      [ "PLAYER-TWO-CLUBS"; "SQUAD-AFFILIATION"; "NO-GOALKEEPER"; "INSOLVENT" ]

                  let found =
                      codes (fresh ()) |> List.filter (fun code -> List.contains code blocking)

                  Expect.isEmpty found "a generated world must satisfy these four laws"

              testCase "PLAYER-TWO-CLUBS is reported when one player is listed by two clubs"
              <| fun _ ->
                  let gs = fresh ()

                  let (_, clubA), (idB, clubB) =
                      match clubList gs |> List.filter (fun (_, c) -> not c.Squad.IsEmpty) with
                      | a :: b :: _ -> a, b
                      | _ -> failtest "fresh world needs two clubs with players"

                  let pid = List.head clubA.Squad

                  let broken =
                      withClub
                          idB
                          { clubB with
                              Squad = pid :: clubB.Squad }
                          gs

                  let repaired = withClub idB clubB gs
                  assertReported "PLAYER-TWO-CLUBS" broken repaired

              testCase "SQUAD-AFFILIATION is reported when a squad lists a player missing from the world"
              <| fun _ ->
                  let gs = fresh ()
                  let _, club = clubList gs |> List.find (fun (_, c) -> not c.Squad.IsEmpty)
                  let pid = List.head club.Squad

                  let broken =
                      { gs with
                          Players = Map.remove pid gs.Players }

                  assertReported "SQUAD-AFFILIATION" broken gs

              testCase "SQUAD-SIZE is reported when a club has fewer players than the minimum"
              <| fun _ ->
                  let gs = fresh ()
                  let clubId, club = clubList gs |> List.head
                  let broken = withClub clubId { club with Squad = [] } gs
                  assertReported "SQUAD-SIZE" broken gs

              testCase "SQUAD-SIZE counts contracted players, not academy prospects on the club's list"
              <| fun _ ->
                  let gs = fresh ()
                  let clubId, club = clubList gs |> List.head
                  let config = WorldEngineConfig.defaults
                  let template = gs.Players[List.head club.Squad]
                  let firstId = (gs.Players.Keys |> Seq.map int |> Seq.max) + 1

                  let extra (count: int) (affiliation: PlayerAffiliation) =
                      [ for i in 0 .. count - 1 ->
                            { template with
                                Id = PlayerId(firstId + i)
                                Affiliation = affiliation } ]

                  let withExtra (players: Player list) =
                      { gs with
                          Players = players |> List.fold (fun m p -> Map.add p.Id p m) gs.Players
                          Clubs =
                              gs.Clubs
                              |> Map.add
                                  clubId
                                  { club with
                                      Squad = club.Squad @ (players |> List.map _.Id) } }

                  let overflow = config.MaxSquad + 1
                  let academy = withExtra (extra overflow (YouthProspect clubId))
                  let seniors = withExtra (extra overflow template.Affiliation)

                  let sizeOf state =
                      WorldInvariants.check config state
                      |> List.filter (fun v -> v.Code = "SQUAD-SIZE" && v.Entity = $"club:{int clubId}")

                  Expect.isEmpty (sizeOf academy) "a full academy is not an oversized squad"
                  Expect.isNonEmpty (sizeOf seniors) "too many contracted players is"

              testCase "NO-GOALKEEPER is reported when a squad has no player at GK"
              <| fun _ ->
                  let gs = fresh ()
                  let clubId, _ = clubList gs |> List.head

                  let demote (p: Player) =
                      if Player.clubOf p = Some clubId && p.Position = GK then
                          { p with Position = DC }
                      else
                          p

                  let broken =
                      { gs with
                          Players = gs.Players |> Map.map (fun _ p -> demote p) }

                  assertReported "NO-GOALKEEPER" broken gs

              testCase "INSOLVENT is reported when cash is below a year of wages"
              <| fun _ ->
                  let gs = fresh ()

                  let clubId, club =
                      clubList gs
                      |> List.find (fun (id, _) ->
                          GameState.getSquad id gs |> List.exists (fun p -> (Player.contractOf p).IsSome))

                  let broken =
                      withClub
                          clubId
                          { club with
                              Finance =
                                  { club.Finance with
                                      Cash = -1_000_000_000m<eur> } }
                          gs

                  assertReported "INSOLVENT" broken gs

              testCase "FIXTURE-OUTSIDE-SEASON is reported when a fixture is dated before the season opens"
              <| fun _ ->
                  let gs = fresh ()
                  let compId, fixture = allFixtures gs |> List.head

                  let early =
                      { fixture with
                          ScheduledDate = DateTime(2000, 1, 1, 15, 0, 0) }

                  assertReported "FIXTURE-OUTSIDE-SEASON" (replaceFixture compId early gs) gs

              testCase "FIXTURE-CLASH is reported when a club has two fixtures on one day"
              <| fun _ ->
                  let gs = fresh ()
                  let fixtures = allFixtures gs

                  let shares (a: MatchFixture) (b: MatchFixture) =
                      [ a.HomeClubId; a.AwayClubId ]
                      |> List.exists (fun c -> c = b.HomeClubId || c = b.AwayClubId)

                  let (_, a), (cidB, b) =
                      List.allPairs fixtures fixtures
                      |> List.find (fun ((_, a), (_, b)) ->
                          a.Id <> b.Id && a.ScheduledDate.Date <> b.ScheduledDate.Date && shares a b)

                  let broken =
                      replaceFixture
                          cidB
                          { b with
                              ScheduledDate = a.ScheduledDate }
                          gs

                  assertReported "FIXTURE-CLASH" broken gs

              testCase "EMPTY-COMPETITION is reported when a competition with clubs has no fixtures"
              <| fun _ ->
                  let gs = fresh ()

                  let compId, _ =
                      gs.Competitions
                      |> Map.toList
                      |> List.find (fun (_, c) -> not c.ClubIds.IsEmpty && not c.Fixtures.IsEmpty)

                  let entity = $"competition:{int compId}"

                  let broken =
                      { gs with
                          Competitions =
                              gs.Competitions
                              |> Map.change compId (Option.map (fun c -> { c with Fixtures = Map.empty })) }

                  // The generated world can already hold other empty competitions, so the repaired check is
                  // scoped to this competition's entity rather than to the whole code.
                  Expect.isTrue
                      (reportedFor "EMPTY-COMPETITION" entity broken)
                      "the emptied competition must be reported"

                  Expect.isFalse
                      (reportedFor "EMPTY-COMPETITION" entity gs)
                      "the competition with fixtures must not be reported" ]
