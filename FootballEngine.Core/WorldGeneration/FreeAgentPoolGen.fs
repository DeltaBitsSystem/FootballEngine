namespace FootballEngine.Generation

open System
open FootballEngine
open FootballEngine.Domain

/// The free-agent pool a world is born with. A summer window opens on the contracts that ended the day before, so a world
/// generated on 1 July has to hold those players already; without them the first windows have almost nobody to sign.
/// Released players come from the same generator as the squads, and each is one his club would leave out of its first
/// eighteen: nobody lets a regular go for nothing. Drawn from the whole level of the league, the pool held players better
/// than a champion's, free to whoever asked first.
module FreeAgentPoolGen =

    /// The players a league releases, attributed to its clubs in turn. Each is generated as a player of that league and
    /// given a history that closes on the current date at the club he left, so the club's record of him is the one a
    /// released player carries.
    let private releasedFrom
        (market: MarketConfig)
        (config: PopulationConfig)
        (gs: GameState)
        (comp: Competition)
        (countryData: CountryData)
        (level: int)
        (year: int)
        (firstId: int)
        : Player list =
        let leagueClubs = Set.ofList comp.ClubIds

        // The pool is sized from the contracts in force, so the share names a fraction of the players a window can release.
        let contracted =
            gs.Players.Values
            |> Seq.filter (fun p ->
                match p.Affiliation with
                | Contracted(clubId, _) -> leagueClubs.Contains clubId
                | _ -> false)
            |> Seq.length

        let size = int (Math.Round(config.InitialFreeAgentShare * float contracted))

        // Clubs are read in id order and positions in squad-template order, so the pool's clubs and position mix are
        // reproducible and match a squad's rather than favouring any one club.
        let clubs = comp.ClubIds |> List.sort |> Array.ofList
        let positions = ClubGen.minimumSquad |> Array.ofList

        // The skill of the last man among each club's starters and rotation.
        let bars =
            gs.Clubs
            |> Map.map (fun id _ ->
                GameState.getSquad id gs
                |> List.map _.CurrentSkill
                |> List.sortDescending
                |> List.tryItem (market.RegularSellRank - 1)
                |> Option.defaultValue Player.maxSkill)

        List.init size (fun n ->
            let clubId = clubs[n % clubs.Length]
            let position = positions[n % positions.Length]

            let rec leftOut (draws: int) (weakest: Player option) =
                let drawn =
                    PlayerGen.create (PlayerId(firstId + n)) position clubId countryData level 0.5 year

                let weakest =
                    match weakest with
                    | Some p when p.CurrentSkill <= drawn.CurrentSkill -> p
                    | _ -> drawn

                if weakest.CurrentSkill < bars[clubId] || draws <= 1 then
                    weakest
                else
                    leftOut (draws - 1) (Some weakest)

            let player = leftOut config.ReleaseDraws None

            { player with Affiliation = FreeAgent }
            |> PlayerSpells.moveTo gs.CurrentDate None false)

    /// Adds each league's share of contracted players to the free-agent pool. Ids continue from the first unused id, so
    /// no existing club, staff, player, competition or fixture is touched, and the pool is drawn after every other entity
    /// the generator makes, which keeps the rest of a new world exactly as it was before the pool existed.
    let seed (market: MarketConfig) (config: PopulationConfig) (year: int) (gs: GameState) : GameState =
        let leagues =
            gs.Competitions
            |> Map.values
            |> Seq.choose (fun comp ->
                match comp.Type, comp.Country with
                | NationalLeague(LeagueLevel level, _), Some code when comp.Season = gs.Season ->
                    gs.Countries
                    |> Map.tryFind code
                    |> Option.map (fun countryData -> comp, countryData, level)
                | _ -> None)
            |> List.ofSeq

        let released, _ =
            leagues
            |> List.fold
                (fun (players, nextId) (comp, countryData, level) ->
                    let pool = releasedFrom market config gs comp countryData level year nextId
                    players @ pool, nextId + pool.Length)
                ([], NationalTeamGen.freeId gs)

        { gs with
            Players = released |> List.fold (fun players p -> Map.add p.Id p players) gs.Players }
