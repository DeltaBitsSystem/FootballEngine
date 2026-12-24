namespace FootballEngine.Domain

open FootballEngine

/// The squad a country names for a window or a tournament. A coach's own word on a player (in or out) comes first, and
/// the places he leaves open go to the best fit players.
module NationalSquad =

    /// The national team the user coaches, when that is his job.
    let managed (gs: GameState) : (Club * CountryCode) option =
        GameState.managedClub gs
        |> Option.bind (fun id -> gs.Clubs |> Map.tryFind id)
        |> Option.bind (fun club ->
            match club.Kind with
            | ClubKind.NationalTeam code -> Some(club, code)
            | ClubKind.Professional -> None)

    /// Whether a national team has anybody to play: in a world with one country of its confederation it never does, and a
    /// post there would be years of waiting.
    let plays (gs: GameState) (team: Club) : bool =
        gs.Competitions.Values
        |> Seq.exists (fun comp ->
            match comp.Type with
            | NationalTeamSeries _
            | NationsCup _ -> List.contains team.Id comp.ClubIds
            | _ -> false)

    let private available (player: Player) =
        match player.Status with
        | PlayerStatus.Injured _ -> false
        | PlayerStatus.Available
        | PlayerStatus.Suspended _ -> true

    let private inForm (player: Player) =
        float player.CurrentSkill * float player.Fitness.Condition / 100.0

    /// Every player of the nationality who can answer a call today, the best fit first: a tired star is not the first
    /// choice.
    let candidates (code: CountryCode) (gs: GameState) : Player list =
        gs.Players.Values
        |> Seq.filter (fun player -> player.Nationality = code && player.Affiliation <> Retired && available player)
        |> Seq.sortBy (fun player -> -(inForm player), player.Id)
        |> List.ofSeq

    /// `word` holds what the coach has said of each player: true is named, false is left at home. Goalkeepers are taken
    /// first up to the minimum, so a squad always has keepers to spare.
    let select
        (config: NationalTeamConfig)
        (word: Map<PlayerId, bool>)
        (code: CountryCode)
        (gs: GameState)
        : PlayerId list =
        let ranked =
            candidates code gs
            |> List.filter (fun p -> word |> Map.tryFind p.Id <> Some false)
            |> List.sortBy (fun p -> not (word.ContainsKey p.Id))

        let keepers =
            ranked
            |> List.filter (fun p -> p.Position = GK)
            |> List.truncate config.MinGoalkeepers

        let taken = keepers |> List.map _.Id |> Set.ofList

        let others =
            ranked
            |> List.filter (fun p -> not (taken.Contains p.Id))
            |> List.truncate (max 0 (config.SquadSize - keepers.Length))

        keepers @ others |> List.sortBy (fun p -> -(inForm p), p.Id) |> List.map _.Id

    /// The word that counts for `club`: only the user leaves one; every other coach goes by the ranking.
    let wordFor (club: ClubId) (gs: GameState) : Map<PlayerId, bool> =
        match managed gs with
        | Some(team, _) when team.Id = club -> gs.CallUpWord
        | _ -> Map.empty
