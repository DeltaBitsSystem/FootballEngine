namespace FootballEngine.Core.Tests.World

open System
open Expecto
open FootballEngine
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation

module FreeAgentPoolTests =

    // Two tiers so the per-league checks compare two distinct skill distributions, not one league against itself.
    let private countryJson =
        """{"id":"test.world:country/tst","kind":"country","schema":1,"code":"TST","confederation":"UEFA","nameKey":"test.world:country/tst.name","domain":{"Country":{"Code":"TST","Name":"Testland","Confederation":"UEFA"},"Names":{"FirstNames":["Alex","Sam"],"LastNames":["Stone","River"]},"LeagueNames":["Test League","Test League Two"],"LeagueRules":[{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":[],"Relegation":[]},{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":[],"Relegation":[]}],"Clubs":[{"Name":"North FC","LeagueLevel":0,"Reputation":7000},{"Name":"South FC","LeagueLevel":0,"Reputation":6500},{"Name":"East FC","LeagueLevel":0,"Reputation":null},{"Name":"West FC","LeagueLevel":0,"Reputation":null},{"Name":"Low FC","LeagueLevel":1,"Reputation":null},{"Name":"Lower FC","LeagueLevel":1,"Reputation":null},{"Name":"Least FC","LeagueLevel":1,"Reputation":null},{"Name":"Last FC","LeagueLevel":1,"Reputation":null}],"Cups":[{"Name":"Test Cup","Format":"SK:SingleLeg:ExtraTimeThenPenalties"}]}}"""

    let private competitionJson =
        """{"id":"test.world:competition/test-cup","kind":"competition","schema":1,"nameKey":"test.world:competition/test-cup.name","domain":{"Name":"Test International","Confederation":"UEFA","Format":"GTK:2;2;1;3;1;GD,GS,H2H~TwoLegs:ExtraTimeThenPenalties","Qualification":[{"Kind":"LeaguePosition","Level":0,"FromPos":1,"ToPos":2,"CompetitionName":null,"Slots":null},{"Kind":"CupWinner","Level":null,"FromPos":null,"ToPos":null,"CompetitionName":"Test Cup","Slots":null}]}}"""

    let private resolved: ResolvedDataSet =
        let package: ModPackage =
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

        match
            ModResolution.resolve
                [ { RelativePath = "test-world.femod"
                    Package = package } ]
        with
        | Ok value -> value
        | Error error -> failtestf "test dataset did not resolve: %A" error

    let private startDate = DateTime(2034, 7, 1, 0, 0, 0, DateTimeKind.Utc)

    let private seedValue = 0xC02UL

    let private config = PopulationConfig.defaults
    let private market = MarketConfig.defaults

    let private generated: GameState =
        match WorldGen.generateNewGame resolved seedValue startDate "TST" "Test Manager" [] with
        | Ok value -> value
        | Error error -> failtestf "generation failed: %A" error

    /// The world as generation builds it before the pool is drawn: the pool players are removed, leaving the clubs,
    /// staff, competitions and contracted players exactly as they were.
    let private withoutPool (gs: GameState) : GameState =
        let players = gs.Players |> Map.filter (fun _ p -> p.Affiliation <> FreeAgent)

        { gs with Players = players }

    let private leagues (gs: GameState) : Competition list =
        gs.Competitions.Values
        |> Seq.filter (fun comp ->
            match comp.Type with
            | NationalLeague _ -> true
            | _ -> false)
        |> List.ofSeq

    let private contractedOf (gs: GameState) (comp: Competition) : Player list =
        gs.Players.Values
        |> Seq.filter (fun p ->
            match p.Affiliation with
            | Contracted(clubId, _) -> List.contains clubId comp.ClubIds
            | _ -> false)
        |> List.ofSeq

    /// A released player's first history spell is the club he left, closed on the day he became free.
    let private poolOf (gs: GameState) (comp: Competition) : Player list =
        gs.Players.Values
        |> Seq.filter (fun p ->
            p.Affiliation = FreeAgent
            && (p.History
                |> List.tryHead
                |> Option.exists (fun spell -> List.contains spell.Club comp.ClubIds)))
        |> List.ofSeq

    /// The skills of a club's players under contract.
    let private squadOf (club: ClubId) : int list =
        GameState.getSquad club generated
        |> List.filter (fun p -> (Player.contractOf p).IsSome)
        |> List.map _.CurrentSkill

    let private meanSkill (players: Player list) : float =
        players |> List.averageBy (fun p -> float p.CurrentSkill)

    let private seedWith (share: float) (gs: GameState) : GameState =
        RNG.withSeed seedValue (fun () ->
            FreeAgentPoolGen.seed
                market
                { config with
                    InitialFreeAgentShare = share }
                gs.Season
                gs)

    let freeAgentPoolTests =
        testList
            "Free agent pool"
            [ testCase "each league is born with round(share x contracted) free agents, none under contract"
              <| fun _ ->
                  let leagueList = leagues generated

                  Expect.equal leagueList.Length 2 "the test world has two leagues"

                  for comp in leagueList do
                      let expected =
                          int (Math.Round(config.InitialFreeAgentShare * float (contractedOf generated comp).Length))

                      let pool = poolOf generated comp

                      Expect.isGreaterThan expected 0 $"league {comp.Name} must have a pool to check"

                      Expect.equal pool.Length expected $"league {comp.Name}: free agents attributed to it"

                      for p in pool do
                          Expect.equal p.Affiliation FreeAgent $"pool player {p.Id} is under contract"

                  let freeTotal =
                      generated.Players.Values
                      |> Seq.filter (fun p -> p.Affiliation = FreeAgent)
                      |> Seq.length

                  let attributed =
                      leagueList |> List.sumBy (fun comp -> (poolOf generated comp).Length)

                  Expect.equal freeTotal attributed "every free agent is attributed to one of the leagues"

              testCase "a zero share seeds nothing and returns the state unchanged"
              <| fun _ ->
                  let before = withoutPool generated
                  let after = seedWith 0.0 before

                  Expect.equal after before "a zero share must not change the state"

              testCase "seeding adds players only and no new id collides with an existing entity"
              <| fun _ ->
                  let before = withoutPool generated
                  let after = seedWith config.InitialFreeAgentShare before

                  let existingPlayers =
                      after.Players |> Map.filter (fun id _ -> before.Players.ContainsKey id)

                  Expect.equal existingPlayers before.Players "pre-existing players must be unchanged"
                  Expect.equal after.Clubs before.Clubs "clubs must be unchanged"
                  Expect.equal after.Staff before.Staff "staff must be unchanged"
                  Expect.equal after.Competitions before.Competitions "competitions must be unchanged"

                  let addedIds =
                      after.Players.Keys
                      |> Seq.filter (fun id -> not (before.Players.ContainsKey id))
                      |> List.ofSeq

                  Expect.isNonEmpty addedIds "seeding must add the pool"

                  let fixtureIds =
                      before.Competitions.Values
                      |> Seq.collect (fun comp -> comp.Fixtures.Keys)
                      |> Set.ofSeq

                  let taken =
                      Set.unionMany
                          [ before.Clubs.Keys |> Seq.map int |> Set.ofSeq
                            before.Staff.Keys |> Seq.map int |> Set.ofSeq
                            before.Competitions.Keys |> Seq.map int |> Set.ofSeq
                            fixtureIds |> Seq.map int |> Set.ofSeq ]

                  let collisions = addedIds |> List.map int |> List.filter taken.Contains

                  Expect.isEmpty collisions "new player ids must not reuse a club, staff, competition or fixture id"

              testCase "a pool without a draw is refused by name"
              <| fun _ ->
                  Expect.exists
                      (PopulationConfig.validate { config with ReleaseDraws = 0 })
                      (fun e -> e.Contains "ReleaseDraws")
                      "ReleaseDraws is checked"

              testCase "nobody in the first pool would be a regular of the club that let him go"
              <| fun _ ->
                  for comp in leagues generated do
                      let pool = poolOf generated comp
                      Expect.isNonEmpty pool $"league {comp.Name} must have a pool to check"

                      let regular (club: ClubId) =
                          (squadOf club |> List.sortDescending)[market.RegularSellRank - 1]

                      for p in pool do
                          let left = p.History.Head.Club

                          Expect.isLessThan
                              p.CurrentSkill
                              (regular left)
                              $"player {p.Id} would play for club {left}, so it would not have released him"

              testCase "the pool is as good as the men a squad leaves out, no worse"
              <| fun _ ->
                  for comp in leagues generated do
                      let leftOut =
                          comp.ClubIds
                          |> List.collect (fun club ->
                              squadOf club |> List.sortDescending |> List.skip market.RegularSellRank)
                          |> List.averageBy float

                      let poolMean = meanSkill (poolOf generated comp)
                      let gap = abs (poolMean - leftOut) / leftOut

                      Expect.isLessThanOrEqual
                          gap
                          0.10
                          $"league {comp.Name}: pool mean {poolMean:F1} vs left out {leftOut:F1} (gap {gap:P1})" ]
