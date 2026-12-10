namespace FootballEngine.Domain

open FootballEngine

/// Haircuts of the modular catalogue (Tools/MatchViewer3D/ProAthlete/appearance.json names the same ids).
type HairStyle =
    | Shaved
    | Buzz
    | Fade
    | ShortCut
    | Quiff
    | Curly
    | Afro
    | Medium
    | Ponytail
    | Bun

type HairColour =
    | Black
    | DarkBrown
    | Brown
    | LightBrown
    | Auburn
    | Ginger
    | Blond
    | PlatinumBlond
    | Grey

type BeardStyle =
    | CleanShaven
    | Stubble
    | Goatee
    | ShortBeard
    | FullBeard

type SleeveLength =
    | ShortSleeves
    | LongSleeves

/// Girth of the frame at a given height: how much flesh the body carries over the bones.
type BodyBuild =
    | Slim
    | Lean
    | Athletic
    | Stocky
    | Heavy

/// How a player looks on the pitch. Stature and weight stay on the player (they drive the match too); this holds what
/// only the viewer reads. Colours of the boots are "#RRGGBB" like club kits.
type PlayerLook =
    {
        HairStyle: HairStyle
        HairColour: HairColour
        BeardStyle: BeardStyle
        /// 1 (lightest) to 10 (darkest) on the viewer's skin tone scale.
        SkinTone: int
        BootColour: string
        BootAccent: string
        Sleeves: SleeveLength
        Build: BodyBuild
        /// The number he asks for; the match picks another when a team-mate already wears it.
        ShirtNumber: int option
    }

/// How the players of a country look when their data names nothing: weights over the skin scale, hair and beards.
/// derive draws from them with the player's own id, so a squad reads as plausibly from its country while each player
/// still looks the same in every save. Content names a preset and may reweigh its skin scale.
type LookProfile =
    {
        /// The preset this profile starts from, as content names it.
        Preset: string
        /// One weight per tone of the skin scale, lightest first.
        SkinTones: int[]
        /// Hair colours and haircuts of players on the lighter half of the scale, and on the darker half.
        LighterHair: (int * HairColour)[]
        DarkerHair: (int * HairColour)[]
        LighterStyles: (int * HairStyle)[]
        DarkerStyles: (int * HairStyle)[]
        Beards: (int * BeardStyle)[]
    }

module PlayerLook =
    [<Literal>]
    let LightestSkin = 1

    [<Literal>]
    let DarkestSkin = 10

    let hairStyles =
        [| Shaved; Buzz; Fade; ShortCut; Quiff; Curly; Afro; Medium; Ponytail; Bun |]

    let hairColours =
        [| Black
           DarkBrown
           Brown
           LightBrown
           Auburn
           Ginger
           Blond
           PlatinumBlond
           Grey |]

    let beardStyles = [| CleanShaven; Stubble; Goatee; ShortBeard; FullBeard |]
    let builds = [| Slim; Lean; Athletic; Stocky; Heavy |]

    /// Catalogue ids, the names mods and the asset pack use.
    let hairStyleId =
        function
        | Shaved -> "shaved"
        | Buzz -> "buzz"
        | Fade -> "fade"
        | ShortCut -> "short"
        | Quiff -> "quiff"
        | Curly -> "curly"
        | Afro -> "afro"
        | Medium -> "medium"
        | Ponytail -> "ponytail"
        | Bun -> "bun"

    let hairColourId =
        function
        | Black -> "black"
        | DarkBrown -> "darkBrown"
        | Brown -> "brown"
        | LightBrown -> "lightBrown"
        | Auburn -> "auburn"
        | Ginger -> "ginger"
        | Blond -> "blond"
        | PlatinumBlond -> "platinumBlond"
        | Grey -> "grey"

    let beardStyleId =
        function
        | CleanShaven -> "clean"
        | Stubble -> "stubble"
        | Goatee -> "goatee"
        | ShortBeard -> "short"
        | FullBeard -> "full"

    let sleeveId =
        function
        | ShortSleeves -> "short"
        | LongSleeves -> "long"

    let buildId =
        function
        | Slim -> "slim"
        | Lean -> "lean"
        | Athletic -> "athletic"
        | Stocky -> "stocky"
        | Heavy -> "heavy"

    let private parseWith (all: 'T[]) (id: 'T -> string) (text: string) : 'T option =
        all |> Array.tryFind (fun value -> id value = text)

    let parseHairStyle = parseWith hairStyles hairStyleId
    let parseHairColour = parseWith hairColours hairColourId
    let parseBeardStyle = parseWith beardStyles beardStyleId
    let parseSleeves = parseWith [| ShortSleeves; LongSleeves |] sleeveId
    let parseBuild = parseWith builds buildId

    let isColour (text: string) =
        text.Length = 7
        && text[0] = '#'
        && text[1..] |> Seq.forall System.Uri.IsHexDigit

    /// The build a body of this height and weight shows, from its body-mass index. The cut points split the range of
    /// professional outfield players (about 20 to 27) into five visibly different frames.
    let buildOf (heightCm: int) (weightKg: int) : BodyBuild =
        let metres = float (max 1 heightCm) / 100.0
        let bmi = float weightKg / (metres * metres)

        if bmi < 21.0 then Slim
        elif bmi < 22.5 then Lean
        elif bmi < 24.0 then Athletic
        elif bmi < 25.5 then Stocky
        else Heavy

    /// A 32-bit avalanche of the player id and a salt: the look never draws from the world's random stream, so adding
    /// or changing it cannot move any sporting result.
    let private hash (id: PlayerId) (salt: uint32) : uint32 =
        let mutable h = uint32 (int id) * 2654435761u ^^^ salt * 2246822519u
        h <- (h ^^^ (h >>> 15)) * 2246822519u
        h <- (h ^^^ (h >>> 13)) * 3266489917u
        h ^^^ (h >>> 16)

    let private pick (id: PlayerId) (salt: uint32) (weighted: (int * 'T)[]) : 'T =
        let total = weighted |> Array.sumBy fst
        let roll = int (hash id salt % uint32 total)

        let rec walk index acc =
            let weight, value = weighted[index]

            if roll < acc + weight || index = weighted.Length - 1 then
                value
            else
                walk (index + 1) (acc + weight)

        walk 0 0

    // Boot colourways are original combinations of plain colours, not any maker's design.
    let private bootColourways =
        [| 3, ("#111214", "#E2C43A")
           3, ("#F2F2EE", "#1A1C22")
           2, ("#0E1A3A", "#F25A2A")
           2, ("#E8E8E2", "#D8263A")
           2, ("#C7F23A", "#141414")
           2, ("#2A6BE8", "#F2F2EE")
           1, ("#E83A8C", "#141414")
           1, ("#F27A1A", "#0E1A3A") |]

    /// The look a player has when his data names none, derived only from his id, his body and his country's profile,
    /// so the same player always looks the same in every save and every match.
    let derive (profile: LookProfile) (id: PlayerId) (heightCm: int) (weightKg: int) : PlayerLook =
        let skin =
            LightestSkin
            + pick id 1u (profile.SkinTones |> Array.mapi (fun tone weight -> weight, tone))

        let darker = skin > DarkestSkin / 2
        let colour = pick id 2u (if darker then profile.DarkerHair else profile.LighterHair)

        let style =
            pick
                id
                3u
                (if darker then
                     profile.DarkerStyles
                 else
                     profile.LighterStyles)

        let boot, accent = pick id 5u bootColourways

        { HairStyle = style
          HairColour = colour
          BeardStyle = pick id 4u profile.Beards
          SkinTone = skin
          BootColour = boot
          BootAccent = accent
          Sleeves = pick id 6u [| 9, ShortSleeves; 1, LongSleeves |]
          Build = buildOf heightCm weightKg
          ShirtNumber = None }

    /// Rejects a look the viewer cannot draw, naming the field.
    let validate (look: PlayerLook) : Result<PlayerLook, string> =
        if look.SkinTone < LightestSkin || look.SkinTone > DarkestSkin then
            Error $"SkinTone must be {LightestSkin} to {DarkestSkin}"
        elif not (isColour look.BootColour) then
            Error "BootColour must be #RRGGBB"
        elif not (isColour look.BootAccent) then
            Error "BootAccent must be #RRGGBB"
        else
            match look.ShirtNumber with
            | Some number when number < 1 || number > 99 -> Error "ShirtNumber must be 1 to 99"
            | _ -> Ok look

module LookProfile =
    // Darker skin carries dark hair far more often, wherever the player comes from.
    let private darkerHair = [| 70, Black; 25, DarkBrown; 3, Brown; 2, Blond |]

    let private darkerStyles =
        [| 14, Shaved
           22, Buzz
           22, Fade
           8, ShortCut
           14, Curly
           10, Afro
           4, Medium
           4, Ponytail
           2, Bun |]

    let private lighterStyles =
        [| 6, Shaved
           12, Buzz
           18, Fade
           22, ShortCut
           14, Quiff
           6, Curly
           1, Afro
           12, Medium
           4, Ponytail
           5, Bun |]

    let private beards =
        [| 42, CleanShaven; 26, Stubble; 6, Goatee; 16, ShortBeard; 10, FullBeard |]

    /// Lighter-half hair colours in catalogue order: black, dark brown, brown, light brown, auburn, ginger, blond and
    /// platinum blond.
    let private hair (weights: int list) =
        List.zip weights [ Black; DarkBrown; Brown; LightBrown; Auburn; Ginger; Blond; PlatinumBlond ]
        |> Array.ofList

    /// Beards in catalogue order: clean shaven, stubble, goatee, short and full.
    let private beard (weights: int list) =
        List.zip weights [ CleanShaven; Stubble; Goatee; ShortBeard; FullBeard ]
        |> Array.ofList

    let private preset id skin lighter =
        { Preset = id
          SkinTones = Array.ofList skin
          LighterHair = hair lighter
          DarkerHair = darkerHair
          LighterStyles = lighterStyles
          DarkerStyles = darkerStyles
          Beards = beards }

    /// Every tone equally likely and the catalogue's broad hair mix: the fallback for a country that names no preset.
    let neutral = preset "neutral" (List.replicate 10 1) [ 14; 30; 22; 12; 4; 3; 12; 3 ]

    // Regional mixes of professional squads, broad by design: a mod reweighs the skin scale of its own country.
    let presets =
        [ neutral
          preset "northernEurope" [ 26; 28; 16; 8; 4; 3; 4; 4; 4; 3 ] [ 6; 22; 26; 16; 5; 6; 16; 3 ]
          preset "westernEurope" [ 12; 16; 12; 8; 6; 7; 10; 11; 10; 8 ] [ 12; 30; 24; 14; 4; 3; 11; 2 ]
          { preset "southernEurope" [ 8; 20; 26; 18; 8; 4; 5; 5; 3; 3 ] [ 24; 40; 20; 8; 2; 1; 4; 1 ] with
              Beards = beard [ 36; 28; 6; 18; 12 ] }
          { preset "southernCone" [ 6; 18; 26; 22; 12; 6; 4; 3; 2; 1 ] [ 24; 42; 20; 7; 2; 1; 3; 1 ] with
              Beards = beard [ 34; 28; 6; 18; 14 ] }
          { preset "latinAmerica" [ 2; 6; 14; 24; 24; 14; 7; 4; 3; 2 ] [ 52; 34; 9; 3; 0; 0; 2; 0 ] with
              Beards = beard [ 44; 26; 10; 12; 8 ] }
          preset "brazil" [ 6; 10; 14; 16; 14; 12; 10; 8; 6; 4 ] [ 34; 36; 16; 6; 1; 1; 5; 1 ]
          preset "northAmerica" [ 14; 16; 14; 10; 8; 8; 9; 9; 7; 5 ] [ 12; 30; 24; 13; 4; 3; 12; 2 ]
          { preset "westAfrica" [ 0; 0; 0; 0; 1; 3; 10; 26; 32; 28 ] [ 60; 30; 6; 2; 0; 0; 2; 0 ] with
              Beards = beard [ 46; 26; 8; 14; 6 ] }
          preset "southernAfrica" [ 3; 4; 4; 4; 5; 8; 16; 22; 20; 14 ] [ 60; 30; 6; 2; 0; 0; 2; 0 ]
          { preset "northAfricaMiddleEast" [ 1; 4; 14; 26; 26; 16; 7; 3; 2; 1 ] [ 55; 35; 8; 2; 0; 0; 0; 0 ] with
              Beards = beard [ 24; 28; 8; 22; 18 ] }
          { preset "eastAsia" [ 6; 22; 34; 24; 10; 3; 1; 0; 0; 0 ] [ 72; 18; 6; 2; 0; 0; 1; 1 ] with
              LighterStyles =
                  [| 4, Shaved
                     8, Buzz
                     16, Fade
                     30, ShortCut
                     16, Quiff
                     3, Curly
                     0, Afro
                     18, Medium
                     2, Ponytail
                     3, Bun |]
              Beards = beard [ 72; 20; 4; 3; 1 ] }
          preset "australasia" [ 20; 22; 16; 10; 6; 6; 7; 6; 4; 3 ] [ 8; 24; 24; 16; 5; 5; 15; 3 ]
          preset "pacificIslands" [ 0; 0; 1; 2; 6; 14; 24; 26; 17; 10 ] [ 60; 30; 6; 2; 0; 0; 2; 0 ] ]

    let tryPreset (id: string) =
        presets |> List.tryFind (fun profile -> profile.Preset = id)

    /// A preset with its skin scale reweighed: one non-negative weight per tone with a positive sum.
    let withSkinTones (weights: int list) (profile: LookProfile) : Result<LookProfile, string> =
        if weights.Length <> PlayerLook.DarkestSkin then
            Error $"SkinTones needs {PlayerLook.DarkestSkin} weights, lightest first"
        elif weights |> List.exists (fun weight -> weight < 0) || List.sum weights <= 0 then
            Error "SkinTones weights must be non-negative with a positive sum"
        else
            Ok
                { profile with
                    SkinTones = Array.ofList weights }

/// What a mod says about a player's look; every field it leaves out comes from PlayerLook.derive.
type PlayerLookEntry =
    { HairStyle: HairStyle option
      HairColour: HairColour option
      BeardStyle: BeardStyle option
      SkinTone: int option
      BootColour: string option
      BootAccent: string option
      Sleeves: SleeveLength option
      Build: BodyBuild option
      ShirtNumber: int option }

module PlayerLookEntry =
    let empty: PlayerLookEntry =
        { HairStyle = None
          HairColour = None
          BeardStyle = None
          SkinTone = None
          BootColour = None
          BootAccent = None
          Sleeves = None
          Build = None
          ShirtNumber = None }

    /// The entry laid over the look derived for this player from his country's profile.
    let resolve
        (profile: LookProfile)
        (id: PlayerId)
        (heightCm: int)
        (weightKg: int)
        (entry: PlayerLookEntry option)
        : PlayerLook =
        let derived = PlayerLook.derive profile id heightCm weightKg

        match entry with
        | None -> derived
        | Some e ->
            { HairStyle = e.HairStyle |> Option.defaultValue derived.HairStyle
              HairColour = e.HairColour |> Option.defaultValue derived.HairColour
              BeardStyle = e.BeardStyle |> Option.defaultValue derived.BeardStyle
              SkinTone = e.SkinTone |> Option.defaultValue derived.SkinTone
              BootColour = e.BootColour |> Option.defaultValue derived.BootColour
              BootAccent = e.BootAccent |> Option.defaultValue derived.BootAccent
              Sleeves = e.Sleeves |> Option.defaultValue derived.Sleeves
              Build = e.Build |> Option.defaultValue derived.Build
              ShirtNumber = e.ShirtNumber |> Option.orElse derived.ShirtNumber }
