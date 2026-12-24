module FootballEngine.Client.Tests.AthleteDressTests

open System
open System.IO
open System.Text.Json
open Expecto
open FootballEngine
open FootballEngine.Domain
open FootballEngine.LiveMatch
open FootballEngine.Client.Match3D

let private assets = Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer")

let private catalogue =
    lazy
        (match CharacterAsset.load (Path.Combine(assets, "player.glb")) with
         | Ok asset -> asset.Dress
         | Error error -> failtestf "first-party character failed validation: %s" error)

/// The pack's own part ids, read straight from the manifest: the oracle the dress buffer is checked against.
let private manifestParts =
    lazy
        (use document =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(assets, "player-motion.json")))

         document.RootElement.GetProperty("parts").EnumerateArray()
         |> Seq.map (fun part -> part.GetProperty("node").GetString(), part.GetProperty("part").GetInt32())
         |> Map.ofSeq)

let private player id goalkeeper number : MatchPlayerIdentity =
    { Id = PlayerId id
      Name = $"Player {id}"
      IsGoalkeeper = goalkeeper
      Physique =
        { HeightCm = 180
          WeightKg = 75
          Strength = 12
          Age = 26 }
      Look =
        { PlayerLook.derive LookProfile.neutral (PlayerId id) with
            ShirtNumber = number } }

let private kit primary secondary : ClubKit =
    { Primary = primary
      Secondary = secondary
      Trim = ClubKit.defaultTrim primary secondary
      Pattern = Plain }

let tests =
    testList
        "AthleteDress"
        [ testCase "squad numbers are unique: a free preferred number is kept, keepers take 1, the rest the lowest free"
          <| fun _ ->
              let numbers =
                  MatchDress.numbers
                      [| player 1 true None
                         player 2 false (Some 10)
                         player 3 false (Some 10)
                         player 4 false None |]

              Expect.equal
                  numbers
                  (Map.ofList [ PlayerId 1, 1; PlayerId 2, 10; PlayerId 3, 2; PlayerId 4, 3 ])
                  "the second claim on 10 falls back to the lowest free outfield number"

          testCase "an away shirt that clashes is swapped first, then replaced by an alternate, otherwise kept"
          <| fun _ ->
              let dress = catalogue.Value
              let home = kit "#C8322A" "#F2F2EE"
              let distinct = kit "#1B2A57" "#E8B92E"
              Expect.equal (MatchDress.resolveAway dress home distinct) distinct "a distinct away kit is worn as it is"

              let swappable = kit "#C8302A" "#1B2A57"
              let swapped = MatchDress.resolveAway dress home swappable
              Expect.equal (swapped.Primary, swapped.Secondary) ("#1B2A57", "#C8302A") "its own colours swapped"

              let allRed = kit "#C8302A" "#C0342C"
              let replaced = MatchDress.resolveAway dress home allRed

              Expect.isGreaterThanOrEqual
                  (AthleteDress.distance replaced.Primary home.Primary)
                  dress.ClashDistance
                  "an alternate kit apart from the home shirt"

          testCase "keepers, officials and both teams wear five colours nobody confuses, whatever the clubs"
          <| fun _ ->
              let catalogue = catalogue.Value

              let shirts =
                  [ "#F2F2EE"
                    "#16181C"
                    "#C8102E"
                    "#1D428A"
                    "#6CABDD"
                    "#0B6E3B"
                    "#FFD100"
                    "#F27A1A"
                    "#5B2A86"
                    "#7A1E2C" ]

              for first in shirts do
                  for second in shirts do
                      let home = kit first "#FFFFFF"
                      let away = MatchDress.resolveAway catalogue home (kit second "#111111")
                      let others = MatchDress.otherKits catalogue home away

                      let worn =
                          [ "home", home.Primary
                            "away", away.Primary
                            "home keeper", others.HomeKeeper.Primary
                            "away keeper", others.AwayKeeper.Primary
                            "officials", others.Officials.Primary ]

                      for i, (one, a) in List.indexed worn do
                          for other, b in List.skip (i + 1) worn do
                              Expect.isGreaterThanOrEqual
                                  (AthleteDress.distance a b)
                                  catalogue.ClashDistance
                                  $"{first} against {second}: {one} {a} and {other} {b}"

          testCase "a keeper does not wear the second colour of a striped shirt"
          <| fun _ ->
              let catalogue = catalogue.Value
              let home = kit "#E2B448" "#1B2430"

              for stripe in [ "#5B2A86"; "#2BB34A"; "#F27A1A" ] do
                  let away =
                      { kit "#F2EFE9" stripe with
                          Pattern = Stripes }

                  let others = MatchDress.otherKits catalogue home away

                  for keeper in [ others.HomeKeeper; others.AwayKeeper ] do
                      Expect.isGreaterThanOrEqual
                          (AthleteDress.distance keeper.Primary stripe)
                          catalogue.ClashDistance
                          $"a keeper in {keeper.Primary} beside {stripe} stripes"

          testCase "the two sides have colours a small dot can tell apart, their shirts where those serve"
          <| fun _ ->
              let colours home away =
                  let struct (one, other) = MatchDress.sideColours home away
                  one, other

              Expect.equal (colours (kit "#C8102E" "#FFFFFF") (kit "#1D428A" "#FFFFFF")) ("#C8102E", "#1D428A") "shirts"

              Expect.equal
                  (colours (kit "#FFFFFF" "#C8102E") (kit "#F2F2EE" "#16181C"))
                  ("#C8102E", "#F2F2EE")
                  "two white shirts: the hosts take their red, since the visitors' black would vanish on the map"

              Expect.equal (MatchDress.packed "#C8102E") 0xC8102Eu "packed"
              Expect.equal (MatchDress.packed "red") 0u "not a colour"

          testCase "every look the domain can name has a part or a colour in the pack"
          <| fun _ ->
              let dress = catalogue.Value

              for style in PlayerLook.hairStyles do
                  Expect.isTrue (dress.HairParts.ContainsKey style) $"{style} has a part"

              for colour in PlayerLook.hairColours do
                  Expect.isTrue (dress.HairColours.ContainsKey colour) $"{colour} has a colour"

              for beard in PlayerLook.beardStyles do
                  Expect.isTrue (dress.Beards.ContainsKey beard) $"{beard} has a rule"

              Expect.equal
                  dress.SkinTones.Length
                  (PlayerLook.DarkestSkin - PlayerLook.LightestSkin + 1)
                  "one tone per step"

          testCase "an athlete draws exactly the hair, beard and sleeve parts his look names, by the pack's own ids"
          <| fun _ ->
              let dress = catalogue.Value
              let parts = manifestParts.Value

              let look =
                  { PlayerLook.derive LookProfile.neutral (PlayerId 9) with
                      HairStyle = Bun
                      BeardStyle = FullBeard
                      Sleeves = LongSleeves }

              Expect.equal
                  (AthleteDress.parts dress look |> Set.ofArray)
                  (set [ parts["FE Hair bun"]; parts["FE Beard full"]; parts["FE Sleeve long"] ])
                  "the bun, the full beard shell and the long sleeves"

              Expect.equal
                  (AthleteDress.parts
                      dress
                      { look with
                          BeardStyle = CleanShaven
                          Sleeves = ShortSleeves })
                  [| parts["FE Hair bun"] |]
                  "no shell and no sleeves: the haircut only"

          testCase "the dress buffer is the header then one slot per scene root, empty roots left zero"
          <| fun _ ->
              let dress = catalogue.Value
              let slots = Array.create SceneRoot.count ValueNone

              let athlete =
                  { Id = PlayerId 3
                    Physique = (player 3 false None).Physique
                    Look = PlayerLook.derive LookProfile.neutral (PlayerId 3)
                    Outfit = MatchDress.outfit dress (kit "#1B2A57" "#E8B92E") }

              slots[5] <- ValueSome athlete
              let packed = AthleteDress.pack dress slots

              Expect.equal
                  packed.Length
                  (AthleteDress.HeaderVectors + SceneRoot.count * AthleteDress.SlotVectors)
                  "header plus every root"

              Expect.equal
                  packed[AthleteDress.HeaderVectors + 5 * AthleteDress.SlotVectors .. AthleteDress.HeaderVectors
                                                                                      + 6 * AthleteDress.SlotVectors
                                                                                      - 1]
                  (AthleteDress.slot dress athlete)
                  "root 5 holds its athlete"

              Expect.isTrue
                  (packed[AthleteDress.HeaderVectors .. AthleteDress.HeaderVectors + 5 * AthleteDress.SlotVectors - 1]
                   |> Array.forall ((=) Numerics.Vector4.Zero))
                  "roots without an athlete stay zero" ]
