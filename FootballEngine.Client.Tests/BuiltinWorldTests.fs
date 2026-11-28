module FootballEngine.Client.Tests.BuiltinWorldTests

open System
open System.IO
open Expecto
open FootballEngine
open FootballEngine.Data
open FootballEngine.Domain

/// The shipped world is data, so its shape is a contract: every confederation offers a choice of countries, every
/// country a pyramid, and the pyramid's promotion and relegation slots meet between each pair of divisions.
let private shipped =
    lazy
        (let mods = Path.Combine(Path.GetTempPath(), "fe-builtin-world-nomods")
         Directory.CreateDirectory mods |> ignore

         match ModPackageFile.loadInstalledPackages ModPaths.builtinsDir mods [] [] with
         | Error error -> failtestf "the shipped packages did not load: %A" error.Diagnostics
         | Ok resolved ->
             match ResolvedWorldData.materialize resolved with
             | Error error -> failtestf "the shipped world did not materialize: %A" error.Diagnostics
             | Ok world -> resolved, world)

let private slots rules =
    rules
    |> List.sumBy (function
        | AutomaticPromotion n
        | PlayoffPromotion n -> n)

let private drops rules =
    rules
    |> List.sumBy (function
        | AutomaticRelegation n
        | PlayoffRelegation n -> n)

let tests =
    testList
        "BuiltinWorld"
        [ testCase "every confederation ships at least five countries with at least three divisions"
          <| fun _ ->
              let _, world = shipped.Force()

              let byConfederation =
                  world.Countries
                  |> List.countBy (fun country -> country.Country.Confederation)
                  |> Map.ofList

              for confederation in [ UEFA; CONMEBOL; CONCACAF; CAF; AFC; OFC ] do
                  let count = byConfederation |> Map.tryFind confederation |> Option.defaultValue 0
                  Expect.isGreaterThanOrEqual count 5 $"{confederation} ships at least five countries"

              for country in world.Countries do
                  let levels = country.Clubs |> List.map _.LeagueLevel |> List.distinct |> List.sort
                  let code = country.Country.Code
                  Expect.isGreaterThanOrEqual levels.Length 3 $"{code} has at least three divisions"
                  Expect.equal levels [ 0 .. levels.Length - 1 ] $"{code}'s divisions are numbered without gaps"
                  Expect.equal country.LeagueNames.Length levels.Length $"{code} names every division"
                  Expect.equal country.LeagueRules.Length levels.Length $"{code} has rules for every division"
                  Expect.isSome country.Country.Flag $"{code} declares its flag"

          testCase "each division sends down exactly as many clubs as the one below sends up"
          <| fun _ ->
              let _, world = shipped.Force()

              for country in world.Countries do
                  let rules = country.LeagueRules
                  let code = country.Country.Code
                  Expect.equal (slots rules.Head.Promotion) 0 $"{code}'s top division promotes nobody"
                  Expect.equal (drops (List.last rules).Relegation) 0 $"{code}'s bottom division relegates nobody"

                  for level, (upper, lower) in List.pairwise rules |> List.indexed do
                      Expect.equal
                          (slots lower.Promotion)
                          (drops upper.Relegation)
                          $"{code} levels {level} and {level + 1} swap the same number of clubs"

          testCase "every club name is unique within its country and every country can start a career"
          <| fun _ ->
              let resolved, world = shipped.Force()

              for country in world.Countries do
                  let names = country.Clubs |> List.map _.Name
                  let code = country.Country.Code
                  Expect.equal (List.distinct names).Length names.Length $"{code} has no duplicate club names"

                  match
                      FootballEngine.Generation.WorldGen.generateNewGame
                          resolved
                          0xB111UL
                          (DateTime(2026, 7, 1))
                          code
                          "Test Manager"
                          []
                  with
                  | Error error -> failtestf "%s cannot start a career: %A" code error.Diagnostics
                  | Ok gs ->
                      let leagues =
                          gs.Competitions.Values
                          |> Seq.filter (fun comp ->
                              match comp.Type with
                              | NationalLeague _ -> comp.Country = Some code
                              | _ -> false)
                          |> List.ofSeq

                      Expect.equal leagues.Length country.LeagueNames.Length $"{code} generates every division"

                      for league in leagues do
                          Expect.isNonEmpty league.Fixtures $"{code} {league.Name} has fixtures" ]
