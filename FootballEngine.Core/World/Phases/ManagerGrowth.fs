namespace FootballEngine.World.Phases

open System
open FootballEngine.Domain

/// The user's manager at the season roll. His reputation follows the league finish against the board's expectation, with
/// the same per-place weight a club's reputation uses; and the season's milestones level one ability. Each ability is a
/// documented hook on an attribute the game already reads, so growth changes behaviour rather than a parallel number.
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

    /// The most milestones an ability earned this season, once it reaches the level threshold; the first in declaration
    /// order wins a tie, so the choice is the same on every run.
    let private levelled (config: WorldSituationConfig) (milestones: Map<ManagerAbility, int>) : ManagerAbility option =
        [ ManagerAbility.ReadingTheGame
          ManagerAbility.YouthDevelopment
          ManagerAbility.ManManagement ]
        |> List.choose (fun ability ->
            let count = milestones.TryFind ability |> Option.defaultValue 0

            if count >= config.MilestonesPerLevel then
                Some(ability, count)
            else
                None)
        |> List.sortByDescending snd
        |> List.tryHead
        |> Option.map fst

    /// Each ability trains the attribute that the game already reads for that job. The raise is one point, capped at the
    /// configured attribute ceiling.
    let private train (config: WorldSituationConfig) (ability: ManagerAbility) (staff: Staff) : Staff =
        let raise value = min config.AbilityCap (value + 1)

        match ability with
        | ManagerAbility.ReadingTheGame ->
            // Read by the match planner's counter-plan draw: a more adaptable coach changes plan more readily.
            { staff with
                Mental =
                    { staff.Mental with
                        Adaptability = raise staff.Mental.Adaptability } }
        | ManagerAbility.YouthDevelopment ->
            // Read by the training growth multiplier for players of 21 and under: the best youth coach sets it.
            { staff with
                Attributes =
                    { staff.Attributes with
                        Coaching =
                            { staff.Attributes.Coaching with
                                WorkingWithYoungsters = raise staff.Attributes.Coaching.WorkingWithYoungsters } } }
        | ManagerAbility.ManManagement ->
            // Read by the situation pass: it softens the morale a decision costs the squad.
            { staff with
                Mental =
                    { staff.Mental with
                        PeopleManagement = raise staff.Mental.PeopleManagement } }

    /// Runs on the closing state, before the calendar rolls, so the standings still read the season that ended.
    let closeSeason (reputation: ReputationConfig) (config: WorldSituationConfig) (gs: GameState) : GameState =
        match GameState.userManager gs with
        | None -> gs
        | Some manager ->
            let moved =
                match rankBeaten gs with
                | Some beaten ->
                    let target = manager.Reputation + reputation.RepPerRankBeaten * beaten
                    Math.Clamp(target, 0, config.ManagerReputationMax)
                | None -> manager.Reputation

            let reputed = { manager with Reputation = moved }

            let trained =
                match levelled config gs.ManagerMilestones with
                | Some ability -> train config ability reputed
                | None -> reputed

            { gs with
                Staff = gs.Staff |> Map.add trained.Id trained
                ManagerMilestones = Map.empty }
