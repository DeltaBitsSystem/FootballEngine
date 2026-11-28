namespace FootballEngine.World.Supervisors

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Agents

/// The youth academy's life cycle at the season roll: an AI club promotes the prospects it can use and releases the rest.
/// The user's prospects are never touched here, since the user decides them.
module YouthSupervisor =

    let private prospectsOf (clubId: ClubId) (state: GameState) : Player list =
        state.Players
        |> Map.values
        |> Seq.filter (fun p -> p.Affiliation = YouthProspect clubId)
        |> List.ofSeq

    let private seniorSquad (clubId: ClubId) (state: GameState) : Player list =
        state.Players
        |> Map.values
        |> Seq.filter (fun p -> Player.clubOf p = Some clubId && (Player.contractOf p).IsSome)
        |> List.ofSeq

    /// A promotion is a first professional contract at the player's market salary. The prospect must be old enough and
    /// close enough to the club's median to play for it; a club promotes its best few a season, and only while its
    /// squad has room under the ceiling.
    let private promoteEligible (config: PopulationConfig) (market: MarketConfig) (clubId: ClubId) (state: GameState) =
        let squad = seniorSquad clubId state
        let bar = float (Club.medianSkill squad) * config.YouthPromotePotentialShare

        let room =
            min config.YouthPromotionsPerSeason (max 0 (market.TargetSquadMax - squad.Length))

        prospectsOf clubId state
        |> List.filter (fun p -> Player.age state.CurrentDate p >= config.YouthPromotionAge)
        |> List.filter (fun p -> float p.PotentialSkill >= bar)
        |> List.sortByDescending (fun p -> p.PotentialSkill, p.Id)
        |> List.truncate room

    let private promote (config: PopulationConfig) (market: MarketConfig) (clubId: ClubId) (state: GameState) =
        promoteEligible config market clubId state
        |> List.fold
            (fun (acc: GameState) prospect ->
                match
                    TransferMarket.promoteYouth
                        acc.CurrentDate
                        clubId
                        prospect.Id
                        (Player.playerSalary prospect.CurrentSkill)
                        3
                        Prospect
                        0
                        acc
                with
                | Ok promoted -> promoted
                | Error _ -> acc)
            state

    /// A prospect the club did not promote by his release age goes to the free-agent pool.
    let private release (config: PopulationConfig) (clubId: ClubId) (state: GameState) =
        prospectsOf clubId state
        |> List.filter (fun p -> Player.age state.CurrentDate p >= config.YouthReleaseAge)
        |> List.fold (fun acc p -> Transfer.release p.Id acc) state

    /// Runs on AI clubs only: promotions first, so a prospect given a contract is not released in the same roll.
    let lifecycle (config: PopulationConfig) (market: MarketConfig) (managed: ClubId option) (state: GameState) =
        state.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.keys
        |> List.ofSeq
        |> List.fold
            (fun acc clubId ->
                if managed = Some clubId then
                    acc
                else
                    acc |> promote config market clubId |> release config clubId)
            state

    /// Every club takes its intake at the roll, whoever runs it: the academy's output is a club's own, not a choice.
    let intake (config: PopulationConfig) (state: GameState) : GameState =
        state.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.values
        |> List.ofSeq
        |> List.fold
            (fun acc club ->
                [ 1 .. YouthGen.intakeSize config club ]
                |> List.fold (fun gs _ -> YouthGen.generateOne config club.Id gs) acc)
            state
