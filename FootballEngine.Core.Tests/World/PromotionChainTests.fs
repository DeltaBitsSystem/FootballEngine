namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation

/// A country with three divisions: the middle one swaps clubs with the league above and the league below in the same
/// season roll, and both swaps must land on it.
module PromotionChainTests =
    let private club name level =
        $"""{{"Name":"{name}","LeagueLevel":{level},"Reputation":null}}"""

    let private countryJson =
        let clubs =
            [ for level in 0..2 do
                  for i in 1..4 -> club $"L{level} Club {i}" level ]
            |> String.concat ","

        """{"id":"test.chain:country/tch","kind":"country","schema":1,"code":"TCH","confederation":"UEFA","nameKey":"test.chain:country/tch.name","domain":{"Country":{"Code":"TCH","Name":"Chainland","Confederation":"UEFA"},"Names":{"FirstNames":["Alex","Sam"],"LastNames":["Stone","River"]},"LeagueNames":["Top","Middle","Bottom"],"LeagueRules":["""
        + """{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":[],"Relegation":["AR:1"]},"""
        + """{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":["AP:1"],"Relegation":["AR:1"]},"""
        + """{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":["AP:1"],"Relegation":[]}],"""
        + $""""Clubs":[{clubs}],"Cups":[]}}}}"""

    let private generate () =
        let package: ModPackage =
            { Manifest =
                { Id = ModId "test.chain"
                  Version = "1.0.0"
                  Dependencies = []
                  Priority = 0
                  Before = []
                  After = [] }
              PackageSha256 = "sha-test-chain"
              SportsContent = Map.ofList [ ContentId "test.chain:country/tch", countryJson ]
              Translations = Map.empty
              Assets = Map.empty
              Patches = [] }

        match
            ModResolution.resolve
                [ { RelativePath = "test-chain.femod"
                    Package = package } ]
        with
        | Error error -> failtestf "dataset did not resolve: %A" error
        | Ok resolved ->
            match WorldGen.generateNewGame resolved 0xC4A1UL (DateTime(2034, 7, 1)) "TCH" "Test Manager" [] with
            | Ok gs -> gs
            | Error error -> failtestf "generation failed: %A" error

    let private leagues (gs: GameState) =
        gs.Competitions.Values
        |> Seq.choose (fun comp ->
            match comp.Type with
            | NationalLeague(LeagueLevel level, _) -> Some(level, comp)
            | _ -> None)
        |> Seq.sortBy fst
        |> List.ofSeq

    /// The listed order becomes the final table: the first club tops it, the last finishes bottom.
    let private finishInOrder (comp: Competition) =
        let count = comp.ClubIds.Length

        { comp with
            Standings =
                comp.ClubIds
                |> List.mapi (fun i id ->
                    id,
                    { ClubId = id
                      Played = 6
                      Won = count - i
                      Drawn = 0
                      Lost = i
                      GoalsFor = 10 - i
                      GoalsAgainst = i
                      Points = 3 * (count - i) })
                |> Map.ofList }

    let tests =
        testList
            "PromotionChain"
            [ testCase "a middle division receives the club relegated from above and the club promoted from below"
              <| fun _ ->
                  let start = generate ()
                  let before = leagues start

                  Expect.equal (before |> List.map fst) [ 0; 1; 2 ] "the country has three divisions"

                  let finished =
                      { start with
                          Competitions =
                              before
                              |> List.fold (fun acc (_, c) -> Map.add c.Id (finishInOrder c) acc) start.Competitions
                          Season = start.Season + 1 }

                  let after =
                      SeasonGen.regenerateFixtures WorldEngineConfig.defaults finished |> leagues

                  let ids level =
                      before |> List.find (fst >> (=) level) |> snd |> _.ClubIds

                  let afterIds level =
                      after |> List.find (fst >> (=) level) |> snd |> _.ClubIds |> Set.ofList

                  let top, middle, bottom = ids 0, ids 1, ids 2

                  Expect.equal
                      (afterIds 0)
                      (Set.ofList (List.take 3 top @ [ List.head middle ]))
                      "the top league loses its last club and gains the middle league's champion"

                  Expect.equal
                      (afterIds 1)
                      (Set.ofList ([ List.last top ] @ middle.[1..2] @ [ List.head bottom ]))
                      "the middle league swaps with both neighbours"

                  Expect.equal
                      (afterIds 2)
                      (Set.ofList (List.last middle :: List.tail bottom))
                      "the bottom league loses its champion and gains the middle league's last club"

                  let all = after |> List.collect (snd >> _.ClubIds)
                  Expect.equal all.Length (List.distinct all).Length "no club plays in two leagues" ]
