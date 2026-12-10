namespace FootballEngine.Data

open FootballEngine.Domain

/// Bidirectional converters between DTO types and domain types.
module JsonConverters =

    // ─── Country ───

    let countryToDto (c: Country) : CountryDto =
        { Code = c.Code
          Name = c.Name
          Confederation = DomainEncoders.confederationToString c.Confederation
          Flag = c.Flag }

    let countryFromDto (d: CountryDto) : Result<Country, string> =
        match DomainEncoders.parseConfederation d.Confederation with
        | Error e -> Error e
        | Ok conf ->
            Ok
                { Code = d.Code
                  Name = d.Name
                  Confederation = conf
                  Flag = d.Flag }

    // ─── NamePool ───

    let namePoolToDto (np: NamePool) : NamePoolDto =
        { FirstNames = np.FirstNames
          LastNames = np.LastNames }

    let namePoolFromDto (d: NamePoolDto) : NamePool =
        { FirstNames = d.FirstNames
          LastNames = d.LastNames }

    // ─── ClubEntry ───

    let private kitPatternName (pattern: KitPattern) =
        match pattern with
        | Plain -> "Plain"
        | Sash -> "Sash"
        | Stripes -> "Stripes"
        | Hoops -> "Hoops"
        | Band -> "Band"
        | Halves -> "Halves"

    // An unknown pattern name falls back to a plain shirt in the primary colour rather than failing the mod.
    let private kitPatternOf (name: string) =
        match name with
        | "Sash" -> Sash
        | "Stripes" -> Stripes
        | "Hoops" -> Hoops
        | "Band" -> Band
        | "Halves" -> Halves
        | _ -> Plain

    let private footFromName (name: string) =
        match name with
        | "Left" -> Some Left
        | "Right" -> Some Right
        | "Both" -> Some Both
        | _ -> None

    let private lookToDto (look: PlayerLookEntry) : PlayerLookDto =
        { HairStyle = look.HairStyle |> Option.map PlayerLook.hairStyleId
          HairColour = look.HairColour |> Option.map PlayerLook.hairColourId
          Beard = look.BeardStyle |> Option.map PlayerLook.beardStyleId
          SkinTone = look.SkinTone
          BootColour = look.BootColour
          BootAccent = look.BootAccent
          Sleeves = look.Sleeves |> Option.map PlayerLook.sleeveId
          Build = look.Build |> Option.map PlayerLook.buildId
          ShirtNumber = look.ShirtNumber }

    // Resolved content has already rejected unknown ids, so a value that still fails to map is dropped.
    let private lookFromDto (d: PlayerLookDto) : PlayerLookEntry =
        { HairStyle = d.HairStyle |> Option.bind PlayerLook.parseHairStyle
          HairColour = d.HairColour |> Option.bind PlayerLook.parseHairColour
          BeardStyle = d.Beard |> Option.bind PlayerLook.parseBeardStyle
          SkinTone = d.SkinTone
          BootColour = d.BootColour |> Option.filter PlayerLook.isColour
          BootAccent = d.BootAccent |> Option.filter PlayerLook.isColour
          Sleeves = d.Sleeves |> Option.bind PlayerLook.parseSleeves
          Build = d.Build |> Option.bind PlayerLook.parseBuild
          ShirtNumber = d.ShirtNumber }

    let private playerEntryToDto (pe: PlayerEntry) : PlayerEntryDto =
        { Name = pe.Name
          Position = string pe.Position
          Age = pe.Age
          Rating = pe.Rating
          Potential = pe.Potential
          PreferredFoot = pe.PreferredFoot |> Option.map string
          Nationality = pe.Nationality
          Height = pe.Height
          Weight = pe.Weight
          Look = pe.Look |> Option.map lookToDto }

    // Resolved content has already rejected unknown positions, so a DTO that still fails to map is dropped rather than crashing.
    let private playerEntryFromDto (d: PlayerEntryDto) : PlayerEntry option =
        [ GK; DR; DC; DL; WBR; WBL; DM; MR; MC; ML; AMR; AMC; AML; ST ]
        |> List.tryFind (fun position -> string position = d.Position)
        |> Option.map (fun position ->
            { Name = d.Name
              Position = position
              Age = d.Age
              Rating = d.Rating
              Potential = d.Potential
              PreferredFoot = d.PreferredFoot |> Option.bind footFromName
              Nationality = d.Nationality
              Height = d.Height
              Weight = d.Weight
              Look =
                d.Look
                |> Option.filter (fun look -> not (isNull (box look)))
                |> Option.map lookFromDto })

    let clubEntryToDto (ce: ClubEntry) : ClubEntryDto =
        { Name = ce.Name
          LeagueLevel = ce.LeagueLevel
          Reputation = ce.Reputation
          Kit =
            ce.Kit
            |> Option.map (fun kit ->
                { Primary = kit.Primary
                  Secondary = kit.Secondary
                  Trim = Some kit.Trim
                  Pattern = kitPatternName kit.Pattern })
          Players = ce.Players |> List.map playerEntryToDto
          Identity = ce.Identity |> Option.map Philosophy.code }

    let clubEntryFromDto (d: ClubEntryDto) : ClubEntry =
        { Name = d.Name
          LeagueLevel = d.LeagueLevel
          Reputation = d.Reputation
          Kit =
            d.Kit
            |> Option.filter (fun kit -> not (isNull (box kit)))
            |> Option.map (fun kit ->
                { Primary = kit.Primary
                  Secondary = kit.Secondary
                  Trim =
                    kit.Trim
                    |> Option.filter PlayerLook.isColour
                    |> Option.defaultWith (fun () -> ClubKit.defaultTrim kit.Primary kit.Secondary)
                  Pattern = kitPatternOf kit.Pattern })
          Players =
            if isNull (box d.Players) then
                []
            else
                d.Players |> List.choose playerEntryFromDto
          Identity = d.Identity |> Option.bind Philosophy.tryParse }

    // ─── PlayingCulture ───

    let cultureToDto (c: PlayingCulture) : PlayingCultureDto =
        { Philosophies = c.Philosophies |> List.map (fun (p, w) -> Philosophy.code p, w) |> Map.ofList
          Technique = c.Technique
          Physique = c.Physique
          Pace = c.Pace
          Defending = c.Defending }

    /// The editor's form of a culture; an absent one is neutral, as the loader reads it.
    let cultureFromDto (d: PlayingCultureDto option) : Result<PlayingCulture, string> =
        match d |> Option.filter (fun c -> not (isNull (box c))) with
        | None -> Ok PlayingCulture.neutral
        | Some d ->
            let weights =
                (if isNull (box d.Philosophies) then
                     Map.empty
                 else
                     d.Philosophies)
                |> Map.toList
                |> List.map (fun (code, weight) ->
                    match Philosophy.tryParse code with
                    | Some p -> Ok(p, weight)
                    | None -> Error $"unknown philosophy '{code}'")
                |> DomainEncoders.sequenceList

            weights
            |> Result.bind (fun weights ->
                PlayingCulture.validate
                    { Philosophies = weights
                      Technique = d.Technique
                      Physique = d.Physique
                      Pace = d.Pace
                      Defending = d.Defending })

    // ─── CupEntry ───

    let cupEntryToDto (name: string) (cf: CupFormat) : CupEntryDto =
        { Name = name
          Format = DomainEncoders.cupFormatToString cf }

    let cupFormatFromDto (d: CupEntryDto) : Result<CupFormat, string> = DomainEncoders.parseCupFormat d.Format

    // ─── LeagueRules ───

    let leagueRulesToDto (lr: LeagueRules) : LeagueRulesDto =
        { PointsForWin = lr.PointsForWin
          PointsForDraw = lr.PointsForDraw
          Tiebreakers = lr.Tiebreakers |> List.map DomainEncoders.tiebreakerToString
          Promotion = lr.Promotion |> List.map DomainEncoders.promotionToString
          Relegation = lr.Relegation |> List.map DomainEncoders.relegationToString }

    let leagueRulesFromDto (d: LeagueRulesDto) : Result<LeagueRules, string> =
        let tbs =
            d.Tiebreakers
            |> List.map DomainEncoders.parseTiebreaker
            |> DomainEncoders.sequenceList

        let promos =
            d.Promotion
            |> List.map DomainEncoders.parsePromotion
            |> DomainEncoders.sequenceList

        let relegs =
            d.Relegation
            |> List.map DomainEncoders.parseRelegation
            |> DomainEncoders.sequenceList

        DomainEncoders.map3
            (fun tbs promos relegs ->
                { PointsForWin = d.PointsForWin
                  PointsForDraw = d.PointsForDraw
                  Tiebreakers = tbs
                  Promotion = promos
                  Relegation = relegs })
            tbs
            promos
            relegs

    // ─── CountryData ───

    /// Derive cup name from country code + index (same logic as WorldGen hardcoded fallback).
    let private defaultCupName (countryCode: string) (idx: int) : string =
        match countryCode, idx with
        | "ARG", 0 -> "Copa Argentina"
        | "ENG", 0 -> "FA Cup"
        | "ESP", 0 -> "Copa del Rey"
        | "BRA", 0 -> "Copa do Brasil"
        | code, 0 -> $"Cup {code}"
        | code, i -> $"Cup {code} {i}"

    let lookProfileToDto (profile: LookProfile) : LookProfileDto =
        let preset = LookProfile.tryPreset profile.Preset

        { Preset = profile.Preset
          SkinTones =
            match preset with
            | Some preset when preset.SkinTones = profile.SkinTones -> None
            | _ -> Some(List.ofArray profile.SkinTones) }

    let lookProfileFromDto (dto: LookProfileDto option) : Result<LookProfile, string> =
        match dto with
        | None -> Ok LookProfile.neutral
        | Some dto ->
            match LookProfile.tryPreset dto.Preset, dto.SkinTones with
            | None, _ -> Error $"Unknown appearance preset '{dto.Preset}'"
            | Some preset, None -> Ok preset
            | Some preset, Some weights -> LookProfile.withSkinTones weights preset

    let countryDataToDto (cd: CountryData) : CountryDataDto =
        let cups =
            cd.Cups
            |> List.mapi (fun i cf ->
                let name =
                    match cd.CupNames |> List.tryItem i with
                    | Some n -> n
                    | None -> defaultCupName cd.Country.Code i

                cupEntryToDto name cf)

        { Country = countryToDto cd.Country
          Names = namePoolToDto cd.Names
          LeagueNames = cd.LeagueNames
          LeagueRules = cd.LeagueRules |> List.map leagueRulesToDto
          Clubs = cd.Clubs |> List.map clubEntryToDto
          Cups = cups
          Culture = Some(cultureToDto cd.Culture)
          Appearance = Some(lookProfileToDto cd.Appearance) }

    let countryDataFromDto (d: CountryDataDto) : Result<CountryData, string> =
        let country = countryFromDto d.Country

        let leagueRules =
            d.LeagueRules |> List.map leagueRulesFromDto |> DomainEncoders.sequenceList

        let cups = d.Cups |> List.map cupFormatFromDto |> DomainEncoders.sequenceList
        let cupNames = d.Cups |> List.map _.Name

        DomainEncoders.map3
            (fun country leagueRules cups ->
                { Country = country
                  Names = namePoolFromDto d.Names
                  LeagueNames = d.LeagueNames
                  LeagueRules = leagueRules
                  Clubs = d.Clubs |> List.map clubEntryFromDto
                  Cups = cups
                  CupNames = cupNames
                  Culture = PlayingCulture.neutral
                  Appearance = LookProfile.neutral })
            country
            leagueRules
            cups
        |> Result.bind (fun data ->
            cultureFromDto d.Culture
            |> Result.map (fun culture -> { data with Culture = culture }))
        |> Result.bind (fun data ->
            lookProfileFromDto d.Appearance
            |> Result.map (fun appearance -> { data with Appearance = appearance }))

    // ─── QualificationSlot ───

    let qualSlotToDto (qs: QualificationSlot) : QualificationSlotDto =
        match qs with
        | LeaguePosition(LeagueLevel lvl, fromPos, toPos) ->
            { Kind = "LeaguePosition"
              Level = Some lvl
              FromPos = Some fromPos
              ToPos = Some toPos
              CompetitionName = None
              Slots = None
              Country = None }
        | CountryLeaguePosition(country, LeagueLevel lvl, fromPos, toPos) ->
            { Kind = "CountryLeaguePosition"
              Level = Some lvl
              FromPos = Some fromPos
              ToPos = Some toPos
              CompetitionName = None
              Slots = None
              Country = Some country }
        | NationalCupWinners ->
            { Kind = "NationalCupWinners"
              Level = None
              FromPos = None
              ToPos = None
              CompetitionName = None
              Slots = None
              Country = None }
        | NotQualifiedFor name ->
            { Kind = "NotQualifiedFor"
              Level = None
              FromPos = None
              ToPos = None
              CompetitionName = Some name
              Slots = None
              Country = None }
        | CupRunnerUp name ->
            { Kind = "CupRunnerUp"
              Level = None
              FromPos = None
              ToPos = None
              CompetitionName = Some name
              Slots = None
              Country = None }
        | CupWinner name ->
            { Kind = "CupWinner"
              Level = None
              FromPos = None
              ToPos = None
              CompetitionName = Some name
              Slots = None
              Country = None }
        | TitleHolder ->
            { Kind = "TitleHolder"
              Level = None
              FromPos = None
              ToPos = None
              CompetitionName = None
              Slots = None
              Country = None }
        | ConfederationSlot n ->
            { Kind = "ConfederationSlot"
              Level = None
              FromPos = None
              ToPos = None
              CompetitionName = None
              Slots = Some n
              Country = None }

    let qualSlotFromDto (d: QualificationSlotDto) : Result<QualificationSlot, string> =
        match d.Kind with
        | "LeaguePosition" ->
            match d.Level, d.FromPos, d.ToPos with
            | Some lvl, Some fp, Some tp -> Ok(LeaguePosition(LeagueLevel lvl, fp, tp))
            | _ -> Error "LeaguePosition requires Level, FromPos, ToPos"
        | "CountryLeaguePosition" ->
            match d.Country, d.Level, d.FromPos, d.ToPos with
            | Some country, Some lvl, Some fp, Some tp -> Ok(CountryLeaguePosition(country, LeagueLevel lvl, fp, tp))
            | _ -> Error "CountryLeaguePosition requires Country, Level, FromPos, ToPos"
        | "CupWinner" ->
            match d.CompetitionName with
            | Some name -> Ok(CupWinner name)
            | None -> Error "CupWinner requires CompetitionName"
        | "NationalCupWinners" -> Ok NationalCupWinners
        | "NotQualifiedFor" ->
            match d.CompetitionName with
            | Some name -> Ok(NotQualifiedFor name)
            | None -> Error "NotQualifiedFor requires CompetitionName"
        | "CupRunnerUp" ->
            match d.CompetitionName with
            | Some name -> Ok(CupRunnerUp name)
            | None -> Error "CupRunnerUp requires CompetitionName"
        | "TitleHolder" -> Ok TitleHolder
        | "ConfederationSlot" ->
            match d.Slots with
            | Some n -> Ok(ConfederationSlot n)
            | None -> Error "ConfederationSlot requires Slots"
        | _ -> Error $"Unknown QualificationSlot kind: '{d.Kind}'"

    // ─── InternationalComp ───

    let intlCompToDto (name: string) (compType: CompetitionType) : Result<InternationalCompDto, string> =
        match compType with
        | InternationalCup(confOpt, fmt, slots) ->
            Ok
                { Name = name
                  Confederation = confOpt |> Option.map DomainEncoders.confederationToString
                  Format = DomainEncoders.cupFormatToString fmt
                  Qualification = slots |> List.map qualSlotToDto }
        | _ -> Error $"Only InternationalCup supported for serialization, got: {compType}"

    let intlCompFromDto (d: InternationalCompDto) : Result<(string * CompetitionType), string> =
        let fmt = DomainEncoders.parseCupFormat d.Format

        let conf =
            match d.Confederation with
            | None -> Ok None
            | Some s -> DomainEncoders.parseConfederation s |> Result.map Some

        let slots =
            d.Qualification |> List.map qualSlotFromDto |> DomainEncoders.sequenceList

        DomainEncoders.map3 (fun fmt conf slots -> d.Name, InternationalCup(conf, fmt, slots)) fmt conf slots
