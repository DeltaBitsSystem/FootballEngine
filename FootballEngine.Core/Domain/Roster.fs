namespace FootballEngine.Domain

open FootballEngine

/// The only writer of `Club.Squad` and of `Player.Affiliation` for an existing club or player. Every membership change
/// updates both in one step, so the two cannot disagree; WorldInvariants keeps watching them as a regression check.
module Roster =

    let private joinSquad (clubId: ClubId) (playerId: PlayerId) (gs: GameState) : GameState =
        match gs.Clubs |> Map.tryFind clubId with
        | Some club ->
            // The head of the list and no duplicates: a re-signed player takes the same place a new arrival does.
            let squad = playerId :: (club.Squad |> List.filter ((<>) playerId))

            { gs with
                Clubs = gs.Clubs |> Map.add clubId { club with Squad = squad } }
        | None -> gs

    let private leaveSquad (clubId: ClubId) (playerId: PlayerId) (gs: GameState) : GameState =
        match gs.Clubs |> Map.tryFind clubId with
        | Some club ->
            { gs with
                Clubs =
                    gs.Clubs
                    |> Map.add
                        clubId
                        { club with
                            Squad = club.Squad |> List.filter ((<>) playerId) } }
        | None -> gs

    let private setAffiliation (playerId: PlayerId) (affiliation: PlayerAffiliation) (gs: GameState) : GameState =
        match gs.Players |> Map.tryFind playerId with
        | Some player ->
            { gs with
                Players =
                    gs.Players
                    |> Map.add
                        playerId
                        { player with
                            Affiliation = affiliation } }
        | None -> gs

    /// The players who train and play for the club now, in squad order.
    let squadOf (clubId: ClubId) (gs: GameState) : Player list = GameState.getSquad clubId gs

    /// The player leaves the squad of the club that held him and joins the buyer's, under the new contract.
    let sign (club: ClubId) (contract: ContractInfo) (player: PlayerId) (gs: GameState) : GameState =
        match gs.Players |> Map.tryFind player, gs.Clubs |> Map.containsKey club with
        | Some existing, true ->
            let withoutPrevious =
                match Player.clubOf existing with
                | Some previous when previous <> club -> leaveSquad previous player gs
                | _ -> gs

            withoutPrevious
            |> setAffiliation player (Contracted(club, contract))
            |> joinSquad club player
        | _ -> gs

    /// The player goes to the free-agent pool; a free agent or a retired player is left as he is.
    let release (player: PlayerId) (gs: GameState) : GameState =
        match gs.Players |> Map.tryFind player with
        | Some existing ->
            match existing.Affiliation with
            | Contracted _
            | YouthProspect _ ->
                let withoutSquad =
                    match Player.clubOf existing with
                    | Some previous -> leaveSquad previous player gs
                    | None -> gs

                withoutSquad |> setAffiliation player FreeAgent
            | FreeAgent
            | Retired -> gs
        | None -> gs

    let enrolProspect (club: ClubId) (player: PlayerId) (gs: GameState) : GameState =
        match gs.Players |> Map.containsKey player, gs.Clubs |> Map.containsKey club with
        | true, true -> gs |> setAffiliation player (YouthProspect club) |> joinSquad club player
        | _ -> gs

    /// A retired player is on no list at all: a national call-up that still held him is struck too.
    let retire (player: PlayerId) (gs: GameState) : GameState =
        let holders =
            gs.Clubs
            |> Map.filter (fun _ club -> club.Squad |> List.contains player)
            |> Map.keys
            |> List.ofSeq

        holders
        |> List.fold (fun state clubId -> leaveSquad clubId player state) gs
        |> setAffiliation player Retired

    /// The contract owner stays the same; only the squad he plays in changes, and Market.Loans records the loan.
    let loanOut (player: PlayerId) (destination: ClubId) (gs: GameState) : GameState =
        match gs.Players |> Map.tryFind player with
        | Some existing ->
            let withoutOrigin =
                match Player.clubOf existing with
                | Some origin -> leaveSquad origin player gs
                | None -> gs

            withoutOrigin |> joinSquad destination player
        | None -> gs

    /// Read before the loan record is closed: the destination is only known from `Market.Loans`.
    let loanBack (player: PlayerId) (gs: GameState) : GameState =
        match gs.Players |> Map.tryFind player, gs.Market.Loans |> Map.tryFind player with
        | Some existing, Some loan ->
            let withoutDestination = leaveSquad loan.Destination player gs

            match Player.clubOf existing with
            | Some origin -> withoutDestination |> joinSquad origin player
            | None -> withoutDestination
        | _ -> gs

    /// National squads are call-up lists: they hold players whose contracts stay with their clubs.
    let callUp (national: ClubId) (players: PlayerId list) (gs: GameState) : GameState =
        match gs.Clubs |> Map.tryFind national with
        | Some club when Club.isNationalTeam club ->
            { gs with
                Clubs = gs.Clubs |> Map.add national { club with Squad = players } }
        | _ -> gs

    let dissolveCallUp (national: ClubId) (gs: GameState) : GameState = callUp national [] gs

    /// A new player the world creates already affiliated to the club: he enters the world and the squad together.
    let addGenerated (club: ClubId) (player: Player) (gs: GameState) : GameState =
        { gs with
            Players = gs.Players |> Map.add player.Id player }
        |> joinSquad club player.Id

    /// A renewal keeps the player at the club he is contracted to; only the terms change.
    let renewContract (player: PlayerId) (contract: ContractInfo) (gs: GameState) : GameState =
        match gs.Players |> Map.tryFind player with
        | Some existing ->
            match existing.Affiliation with
            | Contracted(club, _) -> gs |> setAffiliation player (Contracted(club, contract))
            | _ -> gs
        | None -> gs

    /// The season roll frees every player whose contract ran out and rebuilds each professional squad from what is
    /// still in force: contracted or youth-prospect players of the club, minus those loaned out, plus those loaned in
    /// (Market.Loans). A list that drifted cannot survive a season. Members who stay keep their place and new members
    /// join at the head, as every other arrival does. A call-up list is dissolved because the roll ends the window it
    /// was drawn for. `onExpired` lets the caller record the move on the player's own history.
    let expireContracts (closingSeason: int) (onExpired: Player -> Player) (gs: GameState) : GameState =
        let freed =
            gs.Players
            |> Map.map (fun _ p ->
                match p.Affiliation with
                | Contracted(_, c) when c.ExpiryYear <= closingSeason -> onExpired { p with Affiliation = FreeAgent }
                | _ -> p)

        let homeClub (p: Player) =
            match p.Affiliation with
            | Contracted(club, _)
            | YouthProspect club -> Some club
            | FreeAgent
            | Retired -> None

        let playsFor (clubId: ClubId) (p: Player) =
            match homeClub p, gs.Market.Loans |> Map.tryFind p.Id with
            | Some _, Some loan -> loan.Destination = clubId
            | Some home, None -> home = clubId
            | None, _ -> false

        { gs with
            Players = freed
            Clubs =
                gs.Clubs
                |> Map.map (fun clubId club ->
                    if Club.isNationalTeam club then
                        { club with Squad = [] }
                    else
                        let members =
                            freed |> Map.filter (fun _ p -> playsFor clubId p) |> Map.keys |> Set.ofSeq

                        let kept = club.Squad |> List.filter members.Contains
                        let keptSet = Set.ofList kept

                        let arrivals =
                            members |> Set.filter (keptSet.Contains >> not) |> Set.toList |> List.rev

                        { club with Squad = arrivals @ kept }) }
