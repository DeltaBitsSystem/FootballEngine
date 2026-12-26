namespace FootballEngine.Client.Match3D

open System.Numerics
open FootballEngine
open FootballEngine.Domain
open FootballEngine.LiveMatch
open FootballEngine.Client.Views.Components

/// What every player of a fixture wears and looks like, decided once per fixture from the clubs' kits and the players'
/// looks. Pure: the renderer packs it into the dress buffer whenever the players on the pitch change.
type FixtureDress =
    {
        Players: Map<PlayerId, DressedAthlete>
        Officials: DressedAthlete[]
        /// The clubs' own colours, whatever the away side changed into.
        HomeKit: ClubKit
        AwayKit: ClubKit
    }

module MatchDress =
    /// The stature the officials' motion is evaluated at (PhysicalMorphology.standard).
    let private officialHeight = 180

    let kitOf (identity: ClubMatchIdentity) =
        identity.Kit
        |> Option.defaultWith (fun () -> ClubIdentity.generatedKit identity.Name)

    let private lightOrDark (against: string) =
        if AthleteDress.distance against "#FFFFFF" > AthleteDress.distance against "#000000" then
            "#F2F2EE"
        else
            "#16181C"

    /// The number colour: the trim when it reads on the shirt, otherwise whichever of white and black reads better.
    let outfit (catalogue: DressCatalogue) (kit: ClubKit) : AthleteOutfit =
        let fill =
            if AthleteDress.distance kit.Trim kit.Primary >= catalogue.ClashDistance then
                kit.Trim
            else
                lightOrDark kit.Primary

        let outline =
            if AthleteDress.distance kit.Secondary fill >= catalogue.ClashDistance then
                kit.Secondary
            else
                kit.Primary

        let colour = AthleteDress.linear

        { Shirt = colour kit.Primary
          Secondary = colour kit.Secondary
          Trim = colour kit.Trim
          Shorts = colour kit.Secondary
          Socks = colour kit.Primary
          Pattern = kit.Pattern
          Number = 0
          NumberFill = colour fill
          NumberOutline = colour outline }

    let private plainKit (primary: string) (secondary: string) : ClubKit =
        { Primary = primary
          Secondary = secondary
          Trim = ClubKit.defaultTrim primary secondary
          Pattern = Plain }

    /// The away side changes when its shirt is too close to the home shirt: first its own colours swapped, then the
    /// first alternate kit that differs from the home shirt.
    let resolveAway (catalogue: DressCatalogue) (home: ClubKit) (away: ClubKit) : ClubKit =
        let clashes (kit: ClubKit) =
            AthleteDress.distance kit.Primary home.Primary < catalogue.ClashDistance

        if not (clashes away) then
            away
        else
            let swapped =
                { away with
                    Primary = away.Secondary
                    Secondary = away.Primary
                    Trim = ClubKit.defaultTrim away.Secondary away.Primary }

            if not (clashes swapped) then
                swapped
            else
                catalogue.AlternateKits
                |> Array.map (fun (primary, secondary) -> plainKit primary secondary)
                |> Array.tryFind (clashes >> not)
                |> Option.defaultValue swapped

    /// #RRGGBB as the number the panels and boards take; zero, which they replace by a colour of their own, otherwise.
    let packed (colour: string) =
        match
            System.UInt32.TryParse(
                colour.TrimStart '#',
                System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture
            )
        with
        | true, value when PlayerLook.isColour colour -> value
        | _ -> 0u

    // Two dots a few pixels wide need more between them than two shirts do.
    let private dotDistance = 0.6f

    // The map is a dark panel: under this luminance a dot has to be greyed to show at all.
    let private dotLuminance = 0.05f

    /// The colour each side has on the map and in the play reading: its shirt where the two can be told apart, otherwise
    /// the first of the clubs' other colours that can, and a dark one only when nothing brighter serves.
    let sideColours (home: ClubKit) (away: ClubKit) : struct (string * string) =
        let pairs =
            [ for homeColour in [ home.Primary; home.Secondary; home.Trim ] do
                  for awayColour in [ away.Primary; away.Secondary; away.Trim ] do
                      homeColour, awayColour ]

        let apart (one, other) =
            AthleteDress.distance one other >= dotDistance

        let bright colour =
            AthleteDress.tryLinear colour
            |> Option.exists (fun linear -> Vector3.Dot(linear, Vector3(0.2126f, 0.7152f, 0.0722f)) >= dotLuminance)

        let homeColour, awayColour =
            pairs
            |> List.tryFind (fun pair -> apart pair && bright (fst pair) && bright (snd pair))
            |> Option.orElse (List.tryFind apart pairs)
            |> Option.defaultWith (fun () -> pairs |> List.maxBy (fun (one, other) -> AthleteDress.distance one other))

        struct (homeColour, awayColour)

    /// What the men who play for neither outfield side wear. The laws ask for five colours nobody confuses: the officials
    /// pick first, then each keeper apart from both teams, the officials and the other keeper.
    type OtherKits =
        { HomeKeeper: ClubKit
          AwayKeeper: ClubKit
          Officials: ClubKit }

    let otherKits (catalogue: DressCatalogue) (home: ClubKit) (away: ClubKit) : OtherKits =
        // Half the cloth of a patterned shirt is its second colour.
        let patterned =
            [ home; away ]
            |> List.filter (fun kit -> kit.Pattern <> Plain)
            |> List.map _.Secondary

        // Apart from the second colours too where the choices allow it. With no kit far enough from every first colour
        // worn, the one whose nearest is farthest confuses least.
        let pick (taken: string list) (choices: (string * string)[]) =
            let nearest worn (primary, _) =
                worn |> List.map (AthleteDress.distance primary) |> List.min

            let apart worn =
                Array.tryFind (fun choice -> nearest worn choice >= catalogue.ClashDistance) choices

            apart (patterned @ taken)
            |> Option.orElseWith (fun () -> apart taken)
            |> Option.defaultWith (fun () -> Array.maxBy (nearest taken) choices)

        let teams = [ home.Primary; away.Primary ]

        let officials =
            catalogue.Officials.Shirts
            |> Array.map (fun shirt -> shirt, catalogue.Officials.Dark)
            |> pick teams

        let homeKeeper = pick (fst officials :: teams) catalogue.KeeperKits

        let awayKeeper =
            pick (fst homeKeeper :: fst officials :: teams) catalogue.KeeperKits

        let plain (primary, secondary) = plainKit primary secondary

        { HomeKeeper = plain homeKeeper
          AwayKeeper = plain awayKeeper
          Officials = plain officials }

    /// What a player brings to the shirt numbers: the one he asks for, if any, and whether he keeps goal.
    type ShirtClaim =
        { Id: PlayerId
          Wanted: int option
          IsGoalkeeper: bool }

    /// Squad numbers are unique within a team: a player keeps the number he asks for while nobody earlier in the
    /// lineup holds it; keepers then take 1 and everyone else the lowest free number.
    let numbersOf (players: ShirtClaim seq) : Map<PlayerId, int> =
        let taken = System.Collections.Generic.HashSet<int>()
        let assigned = System.Collections.Generic.Dictionary<PlayerId, int>()

        for player in players do
            match player.Wanted with
            | Some number when number >= 1 && number <= 99 && taken.Add number -> assigned[player.Id] <- number
            | _ -> ()

        let nextFree start =
            let mutable n = start

            while taken.Contains n do
                n <- n + 1

            taken.Add n |> ignore
            n

        for player in players do
            if not (assigned.ContainsKey player.Id) then
                assigned[player.Id] <- nextFree (if player.IsGoalkeeper then 1 else 2)

        assigned |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq

    let numbers (players: MatchPlayerIdentity array) : Map<PlayerId, int> =
        players
        |> Array.map (fun p ->
            { Id = p.Id
              Wanted = p.Look.ShirtNumber
              IsGoalkeeper = p.IsGoalkeeper })
        |> numbersOf

    /// `crew` picks the three officials: the same number always has the same men.
    let ofSides
        (catalogue: DressCatalogue)
        (crew: int)
        (home: ClubKit, homePlayers: MatchPlayerIdentity[])
        (awayFirst: ClubKit, awayPlayers: MatchPlayerIdentity[])
        : FixtureDress =
        let away = resolveAway catalogue home awayFirst
        let others = otherKits catalogue home away

        let team (players: MatchPlayerIdentity[]) (kit: AthleteOutfit) (keeperKit: AthleteOutfit) =
            let numbers = numbers players

            players
            |> Array.map (fun player ->
                let outfit = if player.IsGoalkeeper then keeperKit else kit

                player.Id,
                { Id = player.Id
                  Physique = player.Physique
                  Look = player.Look
                  Outfit =
                    { outfit with
                        Number = numbers[player.Id] } })

        let officials = catalogue.Officials

        { HomeKit = home
          AwayKit = awayFirst
          Players =
            Array.append
                (team homePlayers (outfit catalogue home) (outfit catalogue others.HomeKeeper))
                (team awayPlayers (outfit catalogue away) (outfit catalogue others.AwayKeeper))
            |> Map.ofArray
          Officials =
            Array.init SceneRoot.officialCount (fun official ->
                // No official exists in the world, so three men are drawn from the match: each crew looks its own, and
                // the same match always has the same one. Negative ids keep them apart from every player.
                let id = PlayerId(-(crew * SceneRoot.officialCount + official + 1))

                let between low high salt =
                    low + int (PlayerLook.chance id salt * float32 (high - low + 1))

                { Id = id
                  // Referees are fit but not athletes: lighter than a player of their height, and older.
                  Physique =
                    { HeightCm = officialHeight
                      WeightKg = between 70 80 90u
                      Strength = between 7 12 91u
                      Age = between 31 45 92u }
                  Look =
                    { PlayerLook.derive LookProfile.neutral id with
                        BootColour = officials.Boots
                        BootAccent = officials.Boots
                        Sleeves = ShortSleeves }
                  Outfit =
                    { outfit catalogue others.Officials with
                        Socks = AthleteDress.linear officials.Dark } }) }

    let ofFixture (catalogue: DressCatalogue) (fixture: FixtureContext) : FixtureDress =
        ofSides
            catalogue
            (int fixture.MatchId)
            (kitOf fixture.Home, fixture.HomeLineup.Players)
            (kitOf fixture.Away, fixture.AwayLineup.Players)

    /// One entry per scene root: the players by their visual slot, the officials after them, nothing elsewhere.
    let slots (dress: FixtureDress) (players: RenderPlayer array) : DressedAthlete voption[] =
        let slots = Array.create SceneRoot.count ValueNone

        for player in players do
            let root = (if player.IsHome then 0 else SceneRoot.awayFirst) + player.VisualSlot

            if root >= 0 && root < SceneRoot.playerCount then
                match dress.Players |> Map.tryFind player.Id with
                | Some athlete -> slots[root] <- ValueSome athlete
                | None -> ()

        for official in 0 .. SceneRoot.officialCount - 1 do
            slots[SceneRoot.officialFirst + official] <- ValueSome dress.Officials[official]

        slots

    /// The slot key the dress buffer was packed for: who stands in each root.
    let occupancy (players: RenderPlayer array) : PlayerId[] =
        let key = Array.create SceneRoot.playerCount (PlayerId -1)

        for player in players do
            let root = (if player.IsHome then 0 else SceneRoot.awayFirst) + player.VisualSlot

            if root >= 0 && root < SceneRoot.playerCount then
                key[root] <- player.Id

        key
