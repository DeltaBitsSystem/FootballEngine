module FootballEngine.Core.Tests.Contracts.PlayerLookTests

open System.Text.Json
open Expecto
open FootballEngine
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation

let private ids = [ 1..2000 ] |> List.map PlayerId

let private recipe (text: string) =
    use document = JsonDocument.Parse text
    ResolvedWorldData.parseAppearanceRecipe (ContentId "recipe.json") document.RootElement

let private paths result =
    match result with
    | Ok _ -> []
    | Error diagnostics -> diagnostics |> List.choose (fun (d: ModDiagnostic) -> d.JsonPath)

let private validRecipe =
    """{ "Name": "Compact playmaker", "Height": 170, "Weight": 68, "Strength": 12, "Age": 24,
         "Look": { "HairStyle": "short", "HairColour": "brown", "Beard": "full", "SkinTone": 3, "ShirtNumber": 10 },
         "Kit": { "Primary": "#1B2A57", "Secondary": "#E8B92E", "Pattern": "Stripes" } }"""


// A two-tier country whose domain carries the appearance block under test (empty for none).
let private countryJson (appearance: string) =
    """{"id":"test.world:country/tst","kind":"country","schema":1,"code":"TST","confederation":"UEFA","nameKey":"test.world:country/tst.name","domain":{%APPEARANCE%"Country":{"Code":"TST","Name":"Testland","Confederation":"UEFA"},"Names":{"FirstNames":["Alex","Sam"],"LastNames":["Stone","River"]},"LeagueNames":["Test League","Test League Two"],"LeagueRules":[{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":[],"Relegation":[]},{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":[],"Relegation":[]}],"Clubs":[{"Name":"North FC","LeagueLevel":0,"Reputation":7000},{"Name":"South FC","LeagueLevel":0,"Reputation":6500},{"Name":"East FC","LeagueLevel":0,"Reputation":null},{"Name":"West FC","LeagueLevel":0,"Reputation":null},{"Name":"Low FC","LeagueLevel":1,"Reputation":null},{"Name":"Lower FC","LeagueLevel":1,"Reputation":null},{"Name":"Least FC","LeagueLevel":1,"Reputation":null},{"Name":"Last FC","LeagueLevel":1,"Reputation":null}],"Cups":[{"Name":"Test Cup","Format":"SK:SingleLeg:ExtraTimeThenPenalties"}]}}"""
        .Replace("%APPEARANCE%", appearance)

let private competitionJson =
    """{"id":"test.world:competition/test-cup","kind":"competition","schema":1,"nameKey":"test.world:competition/test-cup.name","domain":{"Name":"Test International","Confederation":"UEFA","Format":"GTK:2;2;1;3;1;GD,GS,H2H~TwoLegs:ExtraTimeThenPenalties","Qualification":[{"Kind":"LeaguePosition","Level":0,"FromPos":1,"ToPos":2,"CompetitionName":null,"Slots":null},{"Kind":"CupWinner","Level":null,"FromPos":null,"ToPos":null,"CompetitionName":"Test Cup","Slots":null}]}}"""

let private resolveCountry (appearance: string) =
    let package: ModPackage =
        { Manifest =
            { Id = ModId "test.world"
              Version = "1.0.0"
              Dependencies = []
              Priority = 0
              Before = []
              After = [] }
          PackageSha256 = "sha-test-look"
          SportsContent =
            Map.ofList
                [ ContentId "test.world:country/tst", countryJson appearance
                  ContentId "test.world:competition/test-cup", competitionJson ]
          Translations = Map.empty
          Assets = Map.empty
          Patches = [] }

    ModResolution.resolve
        [ { RelativePath = "test-look.femod"
            Package = package } ]

let private appearanceOf (appearance: string) =
    resolveCountry appearance
    |> Result.bind ResolvedWorldData.materialize
    |> Result.map (fun world -> world.Countries |> List.exactlyOne |> _.Appearance)

let private errorPaths result =
    match result with
    | Ok _ -> []
    | Error(error: ModError) ->
        // A refused country also breaks the references of the competition that qualifies from it; only the appearance's
        // own diagnostics are under test.
        error.Diagnostics
        |> List.choose _.JsonPath
        |> List.filter (fun path -> path.StartsWith "/domain/Appearance")

let private share (predicate: PlayerLook -> bool) (looks: PlayerLook list) =
    float (looks |> List.filter predicate |> List.length) / float looks.Length

let private lookFrom (preset: string) =
    let profile = LookProfile.tryPreset preset |> Option.get
    ids |> List.map (fun id -> PlayerLook.derive profile id)

let tests =
    testList
        "PlayerLook"
        [ testCase "a player's derived look depends only on his id and body, never on what was derived before"
          <| fun _ ->
              let forward = ids |> List.map (fun id -> PlayerLook.derive LookProfile.neutral id)

              let backward =
                  ids
                  |> List.rev
                  |> List.map (fun id -> PlayerLook.derive LookProfile.neutral id)
                  |> List.rev

              Expect.equal backward forward "the same player looks the same in any order and any save"

          testCase "derived looks span the whole catalogue without one style taking over the squad"
          <| fun _ ->
              let looks = ids |> List.map (fun id -> PlayerLook.derive LookProfile.neutral id)

              let count project =
                  looks |> List.countBy project |> Map.ofList

              for style in PlayerLook.hairStyles do
                  Expect.isTrue ((count _.HairStyle).ContainsKey style) $"{style} is drawn"

              for beard in PlayerLook.beardStyles do
                  Expect.isTrue ((count _.BeardStyle).ContainsKey beard) $"{beard} is drawn"

              Expect.equal
                  ((count _.SkinTone).Keys |> Set.ofSeq)
                  (Set.ofList [ PlayerLook.LightestSkin .. PlayerLook.DarkestSkin ])
                  "every skin tone appears"

              // A squad of 25 where one haircut covers most heads reads as clones on the pitch.
              Expect.isLessThan
                  ((count _.HairStyle).Values |> Seq.max)
                  (List.length looks * 30 / 100)
                  "no haircut is worn by more than 30 percent of players"

              Expect.isTrue
                  (looks |> List.forall (fun look -> PlayerLook.validate look = Ok look))
                  "every derived look is drawable"

          testCase
              "the neutral profile weighs every skin tone alike, so a country that names no preset keeps the broad mix"
          <| fun _ ->
              let looks = lookFrom "neutral"

              for tone in PlayerLook.LightestSkin .. PlayerLook.DarkestSkin do
                  let part = looks |> share (fun look -> look.SkinTone = tone)
                  // 2000 ids: one tone in ten is 0.1 with a binomial deviation under 0.007.
                  Expect.isTrue (part > 0.07 && part < 0.13) $"tone {tone} takes {part:P1}"

          testCase
              "a regional preset shapes a squad: dark tones from West Africa, black hair and few beards from East Asia"
          <| fun _ ->
              let westAfrica = lookFrom "westAfrica"
              let eastAsia = lookFrom "eastAsia"

              Expect.isGreaterThan (westAfrica |> share (fun look -> look.SkinTone >= 7)) 0.8 "mostly the darker tones"
              Expect.isGreaterThan (eastAsia |> share (fun look -> look.SkinTone <= 4)) 0.8 "mostly the lighter tones"
              Expect.isGreaterThan (eastAsia |> share (fun look -> look.HairColour = Black)) 0.6 "mostly black hair"

              Expect.isLessThan
                  (eastAsia
                   |> share (fun look -> look.BeardStyle = FullBeard || look.BeardStyle = ShortBeard))
                  0.08
                  "few grown beards"

              Expect.equal (lookFrom "eastAsia") eastAsia "the same players look the same on every derivation"

          testCase "a country's appearance names a preset and may reweigh its skin; mistakes are refused at their path"
          <| fun _ ->
              Expect.equal (appearanceOf "") (Ok LookProfile.neutral) "no block: the neutral profile"

              Expect.equal
                  (appearanceOf """"Appearance":{"Preset":"brazil","SkinTones":null},""")
                  (Ok(LookProfile.tryPreset "brazil" |> Option.get))
                  "a null scale, as the mod editor writes it, keeps the preset's"

              match appearanceOf """"Appearance":{"Preset":"eastAsia","SkinTones":[0,0,0,0,0,0,0,0,0,1]},""" with
              | Ok profile ->
                  Expect.equal profile.Preset "eastAsia" "the named preset"
                  Expect.equal profile.SkinTones [| 0; 0; 0; 0; 0; 0; 0; 0; 0; 1 |] "with the content's own skin scale"

                  Expect.equal
                      profile.LighterHair
                      (LookProfile.tryPreset "eastAsia" |> Option.get).LighterHair
                      "and the preset's hair"
              | Error error -> failtestf "a valid appearance was refused: %A" error

              Expect.equal
                  (appearanceOf """"Appearance":{"Preset":"atlantis"},""" |> errorPaths)
                  [ "/domain/Appearance/Preset" ]
                  "an unknown preset"

              Expect.equal
                  (appearanceOf """"Appearance":{"Preset":"eastAsia","SkinTones":[1,2,3]},"""
                   |> errorPaths)
                  [ "/domain/Appearance/SkinTones" ]
                  "a scale that is not ten weights"

          testCase
              "world generation dresses a country's players from its profile, without moving a single sporting value"
          <| fun _ ->
              let generate appearance =
                  resolveCountry appearance
                  |> Result.mapError (fun error -> sprintf "%A" error)
                  |> Result.bind (fun resolved ->
                      WorldGen.generateNewGame
                          resolved
                          0xC02UL
                          (System.DateTime(2034, 7, 1, 0, 0, 0, System.DateTimeKind.Utc))
                          "TST"
                          "Test Manager"
                          []
                      |> Result.mapError (sprintf "%A"))
                  |> function
                      | Ok state -> state
                      | Error message -> failtestf "generation failed: %s" message

              let neutral = generate ""
              let african = generate """"Appearance":{"Preset":"westAfrica"},"""

              let looks (state: GameState) =
                  state.Players.Values |> Seq.map _.Look |> List.ofSeq

              Expect.isGreaterThan
                  (looks african |> share (fun look -> look.SkinTone >= 7))
                  0.8
                  "the preset reaches the squads"

              Expect.isLessThan
                  (looks neutral |> share (fun look -> look.SkinTone >= 7))
                  0.5
                  "the neutral world stays mixed"

              let sporting (state: GameState) =
                  state.Players.Values
                  |> Seq.map (fun player ->
                      { player with
                          Look = african.Players[player.Id].Look })
                  |> List.ofSeq

              Expect.equal
                  (sporting neutral)
                  (african.Players.Values |> List.ofSeq)
                  "everything but the look is identical"

          testCase "a mod entry overrides only the fields it names"
          <| fun _ ->
              let id = PlayerId 42
              let derived = PlayerLook.derive LookProfile.neutral id

              let resolved =
                  PlayerLookEntry.resolve
                      LookProfile.neutral
                      id
                      (Some
                          { PlayerLookEntry.empty with
                              HairStyle = Some Bun
                              ShirtNumber = Some 9 })

              Expect.equal
                  resolved
                  { derived with
                      HairStyle = Bun
                      ShirtNumber = Some 9 }
                  "the rest of the look is the derived one"

          testCase "validation names the field a look cannot draw"
          <| fun _ ->
              let look = PlayerLook.derive LookProfile.neutral (PlayerId 7)
              Expect.isError (PlayerLook.validate { look with SkinTone = 0 }) "skin tone below the scale"
              Expect.isError (PlayerLook.validate { look with SkinTone = 11 }) "skin tone above the scale"
              Expect.isError (PlayerLook.validate { look with BootColour = "red" }) "a boot colour that is not #RRGGBB"
              Expect.isError (PlayerLook.validate { look with ShirtNumber = Some 100 }) "a shirt number above 99"

          testCase "an appearance recipe reads with the mod rules: body, look over the derived one, and a trimmed kit"
          <| fun _ ->
              match recipe validRecipe with
              | Error diagnostics -> failtestf "a valid recipe was refused: %A" diagnostics
              | Ok parsed ->
                  Expect.equal
                      parsed.Physique
                      { HeightCm = 170
                        WeightKg = 68
                        Strength = 12
                        Age = 24 }
                      "the body"

                  Expect.equal parsed.Look.HairStyle (Some ShortCut) "the named haircut"
                  Expect.equal parsed.Look.BeardStyle (Some FullBeard) "the named beard"
                  Expect.equal parsed.Look.BootColour None "an unnamed field stays open for the derived look"
                  Expect.equal parsed.Kit.Pattern Stripes "the kit pattern"
                  Expect.equal parsed.Kit.Trim "#F2F2EE" "a dark shirt without a trim wears white"

          testCase "a recipe the viewer cannot draw is refused at the JSON path of each mistake"
          <| fun _ ->
              let broken =
                  validRecipe
                      .Replace("\"short\"", "\"mohawk\"")
                      .Replace("170", "230")
                      .Replace("\"SkinTone\": 3", "\"SkinTone\": 12")

              Expect.equal
                  (paths (recipe broken) |> Set.ofList)
                  (Set.ofList [ "/Height"; "/Look/HairStyle"; "/Look/SkinTone" ])
                  "every mistake is named, and only those"

              let withoutKit =
                  """{ "Name": "No kit", "Height": 180, "Weight": 75, "Strength": 12, "Age": 24 }"""

              Expect.equal (paths (recipe withoutKit)) [ "/Kit" ] "a recipe needs a kit"

              let withoutBody =
                  validRecipe.Replace("\"Strength\"", "\"Power\"").Replace("\"Age\"", "\"Born\"")

              Expect.equal
                  (paths (recipe withoutBody) |> Set.ofList)
                  (Set.ofList [ "/Power"; "/Born"; "/Strength"; "/Age" ])
                  "strength and age shape the body, so neither is guessed"

              Expect.equal
                  (paths (recipe (validRecipe.Replace("\"Name\"", "\"Nickname\""))))
                  [ "/Nickname"; "/Name" ]
                  "an unknown key and the missing name are both reported" ]
