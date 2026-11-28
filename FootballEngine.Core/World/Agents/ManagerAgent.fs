namespace FootballEngine.World.Agents

open FootballEngine

open System
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.World

type ManagerIntent = InitiateTransfer of buyerClubId: ClubId * PlayerId * maxFee: decimal

module ManagerAgent =

    let private contractedSquadOf (clubId: ClubId) (state: GameState) : Player list =
        GameState.getSquad clubId state
        |> List.filter (fun p -> (Player.contractOf p).IsSome)

    /// A player is only a candidate a club could actually sign: its asking price sits within the overpay tolerance of
    /// market value, and he would accept the club's standard salary. Without this, the best players of the world at
    /// a position are picked every time, and their asks are out of reach, so no talk ever ends in a deal.
    let private reachable
        (market: MarketConfig)
        (people: PeopleConfig)
        (balance: BalanceConfig)
        (buyer: Club)
        (state: GameState)
        : Player -> bool =
        let ranks =
            state.Clubs
            |> Map.map (fun clubId _ -> TransferNegotiation.skillRanks (contractedSquadOf clubId state))

        fun (p: Player) ->
            match p.Affiliation with
            | Contracted(sellerId, _) when sellerId <> buyer.Id ->
                match state.Clubs |> Map.tryFind sellerId with
                | Some seller ->
                    let rank = ranks[sellerId] |> Map.tryFind p.Id |> Option.defaultValue Int32.MaxValue

                    let ask =
                        TransferNegotiation.askingPrice market (Finance.inCrisis seller.Finance) rank p

                    let ceiling =
                        Player.playerValue p.CurrentSkill * (1m + balance.Transfer.OverpayTolerance)

                    ask <= ceiling
                    && (match
                            TransferNegotiation.playerResponse
                                market
                                people
                                buyer
                                (Some seller)
                                p
                                (TransferNegotiation.offerSalaryFor market people buyer.Id p)
                        with
                        | ContractOffered _ -> true
                        | _ -> false)
                | None -> false
            | _ -> false

    /// Contracted players of other clubs that the club's needs point at, ranked by SquadAnalysis and TargetSelection.
    /// Free agents are not targets: a club signs them through SquadUpkeep, not through a negotiation.
    let targetsFor
        (market: MarketConfig)
        (people: PeopleConfig)
        (balance: BalanceConfig)
        (clubId: ClubId)
        (state: GameState)
        : TransferTarget list =
        match state.Clubs |> Map.tryFind clubId, GameState.headCoach clubId state with
        | Some club, Some coach ->
            let squad = GameState.getSquad clubId state
            let needs = SquadAnalysis.assessNeeds market state.CurrentDate squad
            let isReachable = reachable market people balance club state

            let candidates =
                state.Players
                |> Map.values
                |> Seq.filter (fun p ->
                    p.Status = Available
                    && (match p.Affiliation with
                        | Contracted(cid, _) -> cid <> clubId
                        | _ -> false)
                    && isReachable p)
                |> List.ofSeq

            // SquadPlanner is the "always buy well" gate on every AI signing:
            // refineTargets closes roles already saturated with bench warmers,
            // and cappedFee only tolerates overpay when the gap is real.
            TargetSelection.selectTargets market squad needs candidates
            |> SquadPlanner.refineTargets balance.Transfer state.CurrentDate squad state.PlayerExperiences state.Players
            |> List.map (fun target ->
                // Matching ladder follows the invariant: a positional gap
                // outranks a depth gap, and a covered role only signs as a
                // quality upgrade (no overpay). refineTargets already proved
                // the target lives in state.Players, so the lookup is total.
                let need =
                    match Map.tryFind target.PlayerId state.Players with
                    | Some player ->
                        needs
                        |> List.tryFind (function
                            | NeedsPosition p
                            | NeedsDepth p
                            | NeedsQualityUpgrade p -> p = player.Position)
                        |> Option.defaultWith (fun () -> NeedsQualityUpgrade player.Position)
                    | None -> NeedsQualityUpgrade GK

                { target with
                    MaxFee = SquadPlanner.cappedFee balance.Transfer need target.MaxFee })
        | _ -> []

    /// The weekly approach pass: only on a Monday inside a window, for a club that is AI-run, solvent, below its
    /// squad ceiling and with a free slot for a new talk. Targets are kept only if the seller can spare the player
    /// and the buyer can afford the ask.
    let private project
        (market: MarketConfig)
        (people: PeopleConfig)
        (balance: BalanceConfig)
        (clubId: ClubId)
        (state: GameState)
        : AgentView =
        match state.Clubs |> Map.tryFind clubId with
        | None -> ManagerView(clubId, [])
        | Some club ->
            // The ceiling counts contracted players only: academy prospects sit in the club's list but are not in its
            // squad, and counting them shut every club out of the market once the academies had filled up.
            let squad = contractedSquadOf clubId state

            let openAsBuyer =
                state.PendingNegotiations
                |> Map.values
                |> Seq.filter (fun n -> n.BuyerClubId = clubId && not (Negotiation.isClosed n))
                |> Seq.length

            // A club at its ceiling may still chase a quality target, since it names the makeweight it will list.
            let atCeiling = squad.Length >= market.TargetSquadMax

            let eligible =
                state.CurrentDate.DayOfWeek = DayOfWeek.Monday
                && MarketConfig.windowOpen market state.CurrentDate
                && GameState.managedClub state <> Some clubId
                && not (Finance.inCrisis club.Finance)
                && (not atCeiling || not (List.isEmpty (SquadAnalysis.makeweights market 1 squad)))
                && openAsBuyer < market.MaxOpenNegotiationsPerClub

            if not eligible then
                ManagerView(clubId, [])
            else
                let alreadyTalking (playerId: PlayerId) =
                    state.PendingNegotiations
                    |> Map.values
                    |> Seq.exists (fun n ->
                        n.BuyerClubId = clubId && n.PlayerId = playerId && not (Negotiation.isClosed n))

                let needs = SquadAnalysis.assessNeeds market state.CurrentDate squad

                // A depth need on the same position does not block a quality upgrade: a lone striker with a weak XI
                // place still needs the upgrade. Only a position with no player at all is a gap, and a club at its
                // ceiling cannot fill one without giving up a player it has not got to spare.
                let isQualityTarget (p: Player) =
                    let at (predicate: SquadNeed -> bool) = needs |> List.exists predicate

                    at (function
                        | NeedsQualityUpgrade q -> q = p.Position
                        | _ -> false)
                    && not (
                        at (function
                            | NeedsPosition q -> q = p.Position
                            | _ -> false)
                    )

                let targets =
                    targetsFor market people balance clubId state
                    |> List.filter (fun target ->
                        not atCeiling
                        || (match state.Players |> Map.tryFind target.PlayerId with
                            | Some player -> isQualityTarget player
                            | None -> false))
                    |> List.filter (fun target ->
                        match state.Players |> Map.tryFind target.PlayerId with
                        | Some player ->
                            match Player.clubOf player with
                            | Some sellerId when sellerId <> clubId ->
                                match state.Clubs |> Map.tryFind sellerId with
                                | Some _ ->
                                    let sellerSquad = GameState.getSquad sellerId state

                                    not (TransferNegotiation.sellWouldBreakSquad market sellerSquad player.Id)
                                    && not (alreadyTalking player.Id)
                                    && TransferNegotiation.canAfford
                                        club
                                        target.MaxFee
                                        (TransferNegotiation.offerSalaryFor market people clubId player)
                                | None -> false
                            | _ -> false
                        | None -> false)
                    |> List.sortWith (fun a b ->
                        match compare b.Priority a.Priority with
                        | 0 -> compare a.PlayerId b.PlayerId
                        | c -> c)
                    |> List.truncate (market.MaxOpenNegotiationsPerClub - openAsBuyer)

                ManagerView(clubId, targets)

    let private decide (view: AgentView) : Intent<ManagerIntent> list =
        match view with
        | ManagerView(clubId, targets) ->
            targets
            |> List.map (fun target ->
                { AgentId = ManagerAgentId clubId
                  Priority = int target.Priority
                  Payload = InitiateTransfer(clubId, target.PlayerId, target.MaxFee) })
        | _ -> []

    let make
        (balance: BalanceConfig)
        (market: MarketConfig)
        (people: PeopleConfig)
        (clubId: ClubId)
        : Agent<ManagerIntent> =
        { Id = ManagerAgentId clubId
          Project = project market people balance clubId
          Decide = decide }
