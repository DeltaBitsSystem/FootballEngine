namespace FootballEngine.World.Phases

open FootballEngine.Domain

/// What a season's results do to the manager's name. It follows the league finish against what the club's reputation
/// promised and the titles won, with the weights a club's own reputation uses, and it counts most in the country where he
/// played it.
module ManagerGrowth =

    /// Places the user's club finished above the place its reputation promised; None without a played league table.
    let private rankBeaten (gs: GameState) : int option =
        gs.Competitions.Values
        |> Seq.tryFind (fun comp ->
            match comp.Type with
            | NationalLeague _ -> List.contains gs.UserClubId comp.ClubIds
            | _ -> false)
        |> Option.filter (fun comp -> comp.Standings.Values |> Seq.exists (fun s -> s.Played > 0))
        |> Option.bind (fun comp ->
            let expected =
                Reputation.expectedOrder gs.Clubs comp.ClubIds
                |> List.mapi (fun i id -> id, i + 1)
                |> Map.ofList

            Competition.rankedStandings comp
            |> List.mapi (fun i (id, _) -> id, i + 1)
            |> List.tryFind (fun (id, _) -> id = gs.UserClubId)
            |> Option.bind (fun (id, finalRank) -> expected.TryFind id |> Option.map (fun e -> e - finalRank)))

    /// Runs on the closing state, before the calendar rolls, so the standings still read the season that ended.
    let closeSeason (engine: WorldEngineConfig) (gs: GameState) : GameState =
        // A club whose manager has gone earned its finish without him.
        match GameState.managedClub gs, ManagerStanding.home gs with
        | Some club, Some country ->
            let titles =
                Reputation.titleBonuses engine.Reputation gs
                |> Map.tryFind club
                |> Option.defaultValue 0

            let places = rankBeaten gs |> Option.defaultValue 0
            ManagerStanding.move engine.Character country (engine.Reputation.RepPerRankBeaten * places + titles) gs
        | _ -> gs
