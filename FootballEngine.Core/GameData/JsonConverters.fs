namespace FootballEngine.Data

open FootballEngine.Domain

/// Bidirectional converters between DTO types and domain types.
module JsonConverters =

    // ─── Country ───

    // ─── NamePool ───

    // ─── ClubEntry ───

    // ─── PlayingCulture ───

    let cultureToDto (c: PlayingCulture) : PlayingCultureDto =
        { Philosophies = c.Philosophies |> List.map (fun (p, w) -> Philosophy.code p, w) |> Map.ofList
          Technique = c.Technique
          Physique = c.Physique
          Pace = c.Pace
          Defending = c.Defending }

// ─── CupEntry ───

// ─── LeagueRules ───

// ─── CountryData ───

// ─── QualificationSlot ───

// ─── InternationalComp ───
