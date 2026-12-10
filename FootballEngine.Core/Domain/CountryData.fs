namespace FootballEngine.Domain

/// A mod-authored player; Rating and Potential use the 1..100 scale shown to humans.
type PlayerEntry =
    {
        Name: string
        Position: Position
        Age: int
        Rating: int
        Potential: int
        PreferredFoot: PreferredFoot option
        Nationality: string option
        /// Centimetres and kilograms; generated from the position when absent.
        Height: int option
        Weight: int option
        Look: PlayerLookEntry option
    }

/// The football a club is known for. Coaches who come up through it lean to this philosophy, as a club's identity
/// outlives any one manager.
type ClubEntry =
    { Name: string
      LeagueLevel: int
      Reputation: int option
      Kit: ClubKit option
      Players: PlayerEntry list
      Identity: Philosophy option }

/// How football is played in a country. Its coaches grow up with these philosophies, in proportion to their weights,
/// and its academies turn out players shifted by these many attribute points in each group of qualities. Shifts run
/// -3..3 around the generated mean, so a culture tilts a squad without deciding it.
type PlayingCulture =
    { Philosophies: (Philosophy * int) list
      Technique: int
      Physique: int
      Pace: int
      Defending: int }

module PlayingCulture =

    /// A country no mod has described: every philosophy alike and no tilt in the academies.
    let neutral =
        { Philosophies = Philosophy.all |> List.map (fun p -> p, 1)
          Technique = 0
          Physique = 0
          Pace = 0
          Defending = 0 }

    [<Literal>]
    let MaxShift = 3

    let validate (culture: PlayingCulture) : Result<PlayingCulture, string> =
        let shifts =
            [ "Technique", culture.Technique
              "Physique", culture.Physique
              "Pace", culture.Pace
              "Defending", culture.Defending ]

        match shifts |> List.tryFind (fun (_, v) -> abs v > MaxShift) with
        | Some(name, v) -> Error $"culture {name} shift {v} is outside -{MaxShift}..{MaxShift}"
        | None ->
            if culture.Philosophies |> List.exists (fun (_, w) -> w < 0) then
                Error "culture philosophy weights cannot be negative"
            elif culture.Philosophies |> List.sumBy snd <= 0 then
                Error "culture needs at least one philosophy with a positive weight"
            elif
                (culture.Philosophies |> List.map fst |> List.distinct).Length
                <> culture.Philosophies.Length
            then
                Error "culture lists a philosophy twice"
            else
                Ok culture

type NamePool =
    { FirstNames: string list
      LastNames: string list }

type CountryData =
    {
        Country: Country
        Names: NamePool
        LeagueNames: string list
        LeagueRules: LeagueRules list
        Clubs: ClubEntry list
        Cups: CupFormat list
        CupNames: string list
        Culture: PlayingCulture
        /// How the country's players look when their data names nothing.
        Appearance: LookProfile
    }
