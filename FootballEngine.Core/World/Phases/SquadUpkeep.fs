namespace FootballEngine.World.Phases

open System
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Pulse

/// Squad size outside negotiations: free agents fill an AI club below its floor, windows trim an AI club above its
/// ceiling, and a club in crisis lists the players it can least afford to keep.
module SquadUpkeep =

    let private contracted (clubId: ClubId) (state: GameState) : Player list =
        GameState.getSquad clubId state
        |> List.filter (fun p -> (Player.contractOf p).IsSome)

    let private contractYears (market: MarketConfig) (age: int) =
        if age <= market.YoungMaxAge then
            market.YoungContractYears
        elif age <= market.PrimeMaxAge then
            market.PrimeContractYears
        else
            market.VeteranContractYears

    let private setListed (ids: PlayerId list) (state: GameState) : GameState =
        { state with
            Players =
                ids
                |> List.fold
                    (fun players id ->
                        players
                        |> Map.change id (Option.map (fun p -> { p with TransferListed = true })))
                    state.Players }

    /// The players a club gives up: lowest value first, oldest among equal value, and never the last keepers.
    let private surplusOf (market: MarketConfig) (date: DateTime) (count: int) (squad: Player list) : PlayerId list =
        let sorted =
            squad
            |> List.sortBy (fun p -> Player.playerValue p.CurrentSkill, -(Player.age date p), p.Id)

        let keepers = squad |> List.filter (fun p -> p.Position = GK) |> List.length

        let rec pick (remaining: Player list) (keepersLeft: int) (taken: PlayerId list) =
            if taken.Length >= count then
                List.rev taken
            else
                match remaining with
                | [] -> List.rev taken
                | p :: rest when p.Position = GK && keepersLeft <= market.MinGoalkeepers -> pick rest keepersLeft taken
                | p :: rest ->
                    let keepersAfter = if p.Position = GK then keepersLeft - 1 else keepersLeft
                    pick rest keepersAfter (p.Id :: taken)

        pick sorted keepers []

    /// Window opening: an AI club above the ceiling lists its surplus; a club in crisis lists its two highest earners
    /// outside the regular XI, since a sale is the only lever it has on its wage bill.
    let private listAtWindowOpen (market: MarketConfig) (managed: ClubId option) (state: GameState) : GameState =
        let date = state.CurrentDate

        state.Clubs
        |> Map.keys
        |> List.ofSeq
        |> List.fold
            (fun current clubId ->
                if managed = Some clubId then
                    current
                else
                    let squad = contracted clubId current

                    let surplus =
                        if squad.Length > market.TargetSquadMax then
                            surplusOf market date (squad.Length - market.TargetSquadMax) squad
                        else
                            []

                    let crisis =
                        match current.Clubs |> Map.tryFind clubId with
                        | Some club when Finance.inCrisis club.Finance ->
                            let ranks = TransferNegotiation.skillRanks squad

                            squad
                            |> List.filter (fun p ->
                                match ranks |> Map.tryFind p.Id with
                                | Some rank -> rank >= market.RegularSellRank
                                | None -> false)
                            |> List.sortBy (fun p ->
                                -(Player.contractOf p |> Option.map _.Salary |> Option.defaultValue 0m), p.Id)
                            |> List.truncate market.CrisisListCount
                            |> List.map _.Id
                        | _ -> []

                    setListed (surplus @ crisis) current)
            state

    /// A club cannot play without a keeper, so one below the keeper floor signs one before any other rule applies, even
    /// past the ceiling. The best keeper it can afford goes first; when none fits the wage room, the cheapest keeper
    /// signs anyway, since a lineup without a keeper is unplayable and that costs more than the wage overrun.
    let private keeperSigning (clubId: ClubId) (gs: GameState) : Player option =
        let room =
            match gs.Clubs |> Map.tryFind clubId with
            | Some club -> club.Finance.WageBudget - club.Finance.WageCommitment
            | None -> 0m

        let keepers =
            gs
            |> GameState.freeAgents
            |> Seq.filter (fun p -> p.Position = GK && p.Status = Available)
            |> List.ofSeq

        let affordable (p: Player) =
            Finance.annualWage (Player.playerSalary p.CurrentSkill) <= room

        keepers
        |> List.filter affordable
        |> List.sortBy (fun p -> -p.CurrentSkill, p.Id)
        |> List.tryHead
        |> Option.orElseWith (fun () ->
            keepers
            |> List.sortBy (fun p -> Player.playerSalary p.CurrentSkill, p.Id)
            |> List.tryHead)

    /// Weekly on a Monday: an AI club below the squad floor signs free agents for its most urgent position, one a week
    /// at most, only while the wage budget has room for the salary. A club between the floor and its ceiling signs a
    /// free agent only as a quality upgrade, the same test a transfer target must pass.
    let private signFreeAgents (market: MarketConfig) (managed: ClubId option) (state: GameState) : GameState =
        let date = state.CurrentDate

        state.Clubs
        |> Map.keys
        |> List.ofSeq
        |> List.fold
            (fun current clubId ->
                let signOne (gs: GameState) =
                    let squad = contracted clubId gs

                    let keepers = squad |> List.filter (fun p -> p.Position = GK) |> List.length

                    let keeperFloor =
                        FootballEngine.Generation.ClubGen.minimumSquad
                        |> List.filter ((=) GK)
                        |> List.length

                    if keepers < keeperFloor then
                        keeperSigning clubId gs
                    elif squad.Length >= market.TargetSquadMax then
                        None
                    else
                        let needs = SquadAnalysis.assessNeeds market date squad

                        let room =
                            match gs.Clubs |> Map.tryFind clubId with
                            | Some club -> club.Finance.WageBudget - club.Finance.WageCommitment
                            | None -> 0m

                        let affordable (p: Player) =
                            p.Status = Available
                            && Finance.annualWage (Player.playerSalary p.CurrentSkill) <= room

                        let belowFloor =
                            if squad.Length >= market.TargetSquadMin then
                                None
                            else
                                let wanted =
                                    needs
                                    |> List.tryPick (function
                                        | NeedsPosition p -> Some(Some p)
                                        | _ -> None)
                                    |> Option.orElseWith (fun () ->
                                        needs
                                        |> List.tryPick (function
                                            | NeedsDepth p -> Some(Some p)
                                            | _ -> None))
                                    |> Option.defaultValue None

                                gs
                                |> GameState.freeAgents
                                |> Seq.filter (fun p ->
                                    affordable p
                                    && (match wanted with
                                        | Some pos -> p.Position = pos
                                        | None -> true))
                                |> Seq.sortBy (fun p -> -p.CurrentSkill, p.Id)
                                |> Seq.tryHead

                        let upgrade () =
                            let qualityPositions =
                                needs
                                |> List.choose (function
                                    | NeedsQualityUpgrade p -> Some p
                                    | _ -> None)

                            let bestHere (pos: Position) =
                                squad
                                |> List.filter (fun p -> p.Position = pos)
                                |> List.fold (fun best p -> max best p.CurrentSkill) 0

                            gs
                            |> GameState.freeAgents
                            |> Seq.filter (fun p ->
                                affordable p
                                && List.contains p.Position qualityPositions
                                && p.CurrentSkill >= bestHere p.Position + market.QualityUpgradeGap)
                            |> Seq.sortBy (fun p -> -p.CurrentSkill, p.Id)
                            |> Seq.tryHead

                        belowFloor |> Option.orElseWith upgrade

                if managed = Some clubId then
                    current
                else
                    [ 1 .. market.FreeAgentSigningsPerWeek ]
                    |> List.fold
                        (fun gs _ ->
                            match signOne gs with
                            | Some p ->
                                Transfer.signPlayer
                                    clubId
                                    (Player.playerSalary p.CurrentSkill)
                                    (contractYears market (Player.age date p))
                                    p.Id
                                    gs
                            | None -> gs)
                        current)
            state

    /// Window closing: an AI club still above the ceiling releases its surplus. The user's league hears about the
    /// release of a club's top players; a release of anyone else is not news.
    let private releaseAtWindowClose (market: MarketConfig) (managed: ClubId option) (state: GameState) : GameState =
        let date = state.CurrentDate

        state.Clubs
        |> Map.keys
        |> List.ofSeq
        |> List.fold
            (fun current clubId ->
                let squad = contracted clubId current

                if managed = Some clubId || squad.Length <= market.TargetSquadMax then
                    current
                else
                    let ranks = TransferNegotiation.skillRanks squad

                    let released =
                        surplusOf market date (squad.Length - market.TargetSquadMax) squad
                        |> List.choose (fun id -> current.Players |> Map.tryFind id)

                    released
                    |> List.fold
                        (fun gs player ->
                            let rank = ranks |> Map.tryFind player.Id |> Option.defaultValue Int32.MaxValue
                            let scope = NewsDesk.classifyScope gs [ clubId ]

                            let next = Transfer.release player.Id gs

                            if rank < market.ImportantSellRank && scope <> NewsScope.World then
                                NewsDesk.publish
                                    WorldPulseConfig.defaultWorldPulse
                                    date
                                    [ NewsKind.Released(player.Id, clubId),
                                      NewsImportance.Notable,
                                      scope,
                                      [ clubId ],
                                      [ player.Id ] ]
                                    next
                            else
                                next)
                        current)
            state

    /// Runs every day; each step checks its own calendar day, so the daily cadence costs nothing on quiet days.
    let run (market: MarketConfig) (state: GameState) : GameState =
        let date = state.CurrentDate
        let managed = GameState.managedClub state

        let state =
            if MarketConfig.windowOpensOn market date then
                listAtWindowOpen market managed state
            else
                state

        let state =
            if date.DayOfWeek = DayOfWeek.Monday then
                signFreeAgents market managed state
            else
                state

        if MarketConfig.windowClosesOn market date then
            releaseAtWindowClose market managed state
        else
            state
