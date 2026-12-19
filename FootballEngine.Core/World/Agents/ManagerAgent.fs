namespace FootballEngine.World.Agents

open FootballEngine

open System
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.World

type ManagerIntent = InitiateTransfer of buyerClubId: ClubId * PlayerId * maxFee: Money

module ManagerAgent =

    let private contractedSquadOf (clubId: ClubId) (state: GameState) : Player list =
        GameState.getSquad clubId state
        |> List.filter (fun p -> (Player.contractOf p).IsSome)

    /// The players offered at one position, best first: by skill, ties in the order of state.Players, which is the
    /// order TargetSelection ranks them in. `Floors` is a min tree over the lowest buyer reputation each player leaves
    /// his club for, Int32.MaxValue when the standard salary offer cannot satisfy him, so the first player who would
    /// accept a buyer is found in logarithmic time instead of by asking every player in turn.
    type private Shelf =
        { Offers: (Player * Club)[]
          Floors: int[] }

    /// Available contracted players whose seller's asking price sits within the overpay tolerance of market value.
    /// None of it depends on the buyer except `Homes`: the shelf indices, ascending, of the players to whom a club is a
    /// former home, since those answer by the homecoming rule instead of the floor.
    type private Listing =
        { Market: MarketConfig
          People: PeopleConfig
          Balance: BalanceConfig
          Shelves: Map<Position, Shelf>
          Homes: System.Collections.Generic.Dictionary<ClubId * Position, int list> }

    // The listing reads only the players and the clubs, so it is kept per pair of those immutable maps: the agents of
    // a day and the negotiation steps that move neither share one build, where once each buyer rebuilt every club's
    // ranks and scanned every player, which grew with clubs times players. The inner table holds a Lazy because the
    // agents ask in parallel: GetValue may run its factory on every racing thread, but it publishes one value, so
    // every thread forces the same Lazy and the listing is built once.
    let private listings =
        System.Runtime.CompilerServices.ConditionalWeakTable<
            Map<PlayerId, Player>,
            System.Runtime.CompilerServices.ConditionalWeakTable<Map<ClubId, Club>, Lazy<Listing>>
         >()

    /// The tree keeps each node's minimum; leaves past the end hold Int32.MaxValue so they never match.
    let private minTree (values: int[]) : int[] =
        let mutable size = 1

        while size < values.Length do
            size <- size * 2

        let tree = Array.create (2 * size) Int32.MaxValue
        values |> Array.iteri (fun i v -> tree[size + i] <- v)

        for node in size - 1 .. -1 .. 1 do
            tree[node] <- min tree[2 * node] tree[2 * node + 1]

        tree

    /// The first index at or after `from` whose value is at most `limit`, or -1.
    let private firstAtMost (tree: int[]) (from: int) (limit: int) : int =
        let size = tree.Length / 2

        let rec descend node low high =
            if high < from || tree[node] > limit then
                -1
            elif low = high then
                low
            else
                let middle = (low + high) / 2

                match descend (2 * node) low middle with
                | -1 -> descend (2 * node + 1) (middle + 1) high
                | found -> found

        if from >= size then -1 else descend 1 0 (size - 1)

    let private buildListing
        (market: MarketConfig)
        (people: PeopleConfig)
        (balance: BalanceConfig)
        (state: GameState)
        : Listing =
        // The whole day's agents wait on this build, so its pure per-club and per-position parts run in parallel; each
        // result is stored under its own key, so the listing does not depend on which thread finished first.
        let squads =
            let clubIds = state.Clubs |> Map.keys |> Array.ofSeq

            clubIds
            |> Array.Parallel.map (fun clubId -> contractedSquadOf clubId state)
            |> Array.zip clubIds
            |> Map.ofArray

        let ranks = squads |> Map.map (fun _ squad -> TransferNegotiation.skillRanks squad)

        let shelves =
            state.Players
            |> Map.values
            |> Seq.choose (fun p ->
                match p.Status, p.Affiliation with
                | Available, Contracted(sellerId, _) when not (state.Market.Loans.ContainsKey p.Id) ->
                    match state.Clubs |> Map.tryFind sellerId with
                    | Some seller ->
                        let rank = ranks[sellerId] |> Map.tryFind p.Id |> Option.defaultValue Int32.MaxValue

                        // Buyers read the seller's price the way the seller sets it, model and all.
                        let ask = ClubPolicy.askingPrice market balance.World.Engine.Identity seller rank p

                        let ceiling =
                            Player.playerValue p.CurrentSkill * (1m + balance.Transfer.OverpayTolerance)

                        if ask <= ceiling then Some(p, seller) else None
                    | None -> None
                | _ -> None)
            |> List.ofSeq
            |> List.groupBy (fun (p, _) -> p.Position)
            |> Array.ofList
            |> Array.Parallel.map (fun (position, offers) ->
                let offers =
                    offers |> List.sortByDescending (fun (p, _) -> p.CurrentSkill) |> Array.ofList

                // The floor assumes a starting place at the buyer, the best a move can offer him; the player's own
                // answer, with the buyer's real squad, comes when the talks reach him.
                let floors =
                    offers
                    |> Array.map (fun (p, seller) ->
                        match TransferNegotiation.reputationFloor market people seller squads[seller.Id] p with
                        | Some floor -> floor
                        | None -> Int32.MinValue)

                position,
                { Offers = offers
                  Floors = minTree floors })
            |> Map.ofArray

        let homes = System.Collections.Generic.Dictionary<ClubId * Position, int list>()

        for KeyValue(position, shelf) in shelves do
            for index in shelf.Offers.Length - 1 .. -1 .. 0 do
                let p = fst shelf.Offers[index]

                for club in
                    p.History
                    |> List.filter (PlayerSpells.isHomeSpell people)
                    |> List.map _.Club
                    |> List.distinct do
                    match homes.TryGetValue((club, position)) with
                    | true, indices -> homes[(club, position)] <- index :: indices
                    | _ -> homes[(club, position)] <- [ index ]

        { Market = market
          People = people
          Balance = balance
          Shelves = shelves
          Homes = homes }

    let private listingFor
        (market: MarketConfig)
        (people: PeopleConfig)
        (balance: BalanceConfig)
        (state: GameState)
        : Listing =
        let byClubs =
            listings.GetValue(
                state.Players,
                fun _ -> System.Runtime.CompilerServices.ConditionalWeakTable<Map<ClubId, Club>, Lazy<Listing>>()
            )

        let listing =
            byClubs.GetValue(state.Clubs, fun _ -> lazy (buildListing market people balance state)).Value

        // A caller with other configs gets its own listing; the shared one is only valid for the configs it was built
        // from. The market and people configs are structs, so they are compared by value; the balance is one instance.
        if
            listing.Market = market
            && listing.People = people
            && obj.ReferenceEquals(listing.Balance, balance)
        then
            listing
        else
            buildListing market people balance state

    /// A player is only a candidate a club could actually sign: its asking price sits within the overpay tolerance of
    /// market value, and he would accept the club's standard salary. Without this, the best players of the world at
    /// a position are picked every time, and their asks are out of reach, so no talk ever ends in a deal. Candidates
    /// come best first and lazily, so a need that takes the first two asks no more players than it must.
    let private candidatesFor
        (market: MarketConfig)
        (people: PeopleConfig)
        (balance: BalanceConfig)
        (buyer: Club)
        (state: GameState)
        : Position -> Player seq =
        let infrastructure = balance.World.Engine.Infrastructure
        let listing = listingFor market people balance state

        fun position ->
            match listing.Shelves |> Map.tryFind position with
            | None -> Seq.empty
            | Some shelf ->
                let homes =
                    match listing.Homes.TryGetValue((buyer.Id, position)) with
                    | true, indices -> indices
                    | _ -> []

                // The floor decides every player except those to whom the buyer is a former home; they take the full
                // answer, homecoming included. Walking both in shelf order keeps the best-first order.
                let rec walk (from: int) (homes: int list) =
                    seq {
                        let byFloor = firstAtMost shelf.Floors from buyer.Reputation

                        let next, viaHome, rest =
                            match homes with
                            | home :: rest when byFloor = -1 || home <= byFloor -> home, true, rest
                            | _ -> byFloor, false, homes

                        if next >= 0 then
                            let p, seller = shelf.Offers[next]

                            let accepted =
                                seller.Id <> buyer.Id
                                && ClubInfrastructure.watches infrastructure state.Countries buyer seller.Nationality
                                && (if viaHome then
                                        let move: TransferNegotiation.PlayerMove =
                                            { Buyer = buyer
                                              BuyerSquad = contractedSquadOf buyer.Id state
                                              Current = Some seller
                                              CurrentSquad = contractedSquadOf seller.Id state }

                                        match
                                            TransferNegotiation.playerResponse
                                                market
                                                people
                                                move
                                                p
                                                (TransferNegotiation.offerSalaryFor market people buyer.Id p)
                                        with
                                        | ContractOffered _ -> true
                                        | ContractRejectedByPlayer -> false
                                    else
                                        true)

                            // The buyer judges the player as its scouts read him, so a club with a weak network
                            // overrates some players, underrates others, and pays for what it believes.
                            if accepted then
                                yield
                                    { p with
                                        CurrentSkill =
                                            ClubInfrastructure.perceivedSkill infrastructure buyer state.Season p }

                            yield! walk (next + 1) (if viaHome then rest else homes)
                    }

                walk 0 homes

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
        | Some club, Some _ ->
            let squad = GameState.getSquad clubId state
            let needs = SquadAnalysis.assessNeeds market squad
            let candidates = candidatesFor market people balance club state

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

    // Every club asks for its own open talks as a buyer; grouping them once per negotiations map replaces a scan of
    // the world's negotiations per club. The lists keep the map's key order.
    let private talksIndex =
        System.Runtime.CompilerServices.ConditionalWeakTable<
            Map<NegotiationId, Negotiation>,
            Lazy<System.Collections.Generic.Dictionary<ClubId, Negotiation list>>
         >()

    let private openTalksOf (clubId: ClubId) (state: GameState) : Negotiation list =
        let index =
            talksIndex
                .GetValue(
                    state.PendingNegotiations,
                    fun negotiations ->
                        lazy
                            (let index = System.Collections.Generic.Dictionary<ClubId, Negotiation list>()

                             for n in negotiations.Values |> Seq.rev do
                                 if not (Negotiation.isClosed n) then
                                     match index.TryGetValue n.BuyerClubId with
                                     | true, talks -> index[n.BuyerClubId] <- n :: talks
                                     | _ -> index[n.BuyerClubId] <- [ n ]

                             index)
                )
                .Value

        match index.TryGetValue clubId with
        | true, talks -> talks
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
        // Most days are not a window Monday; deciding that first spares every club its squad and negotiation reads.
        | Some _ when
            not (
                state.CurrentDate.DayOfWeek = DayOfWeek.Monday
                && MarketConfig.windowOpen market state.CurrentDate
            )
            ->
            ManagerView(clubId, [])
        | Some club ->
            // The ceiling counts contracted players only: academy prospects sit in the club's list but are not in its
            // squad, and counting them shut every club out of the market once the academies had filled up.
            let squad = contractedSquadOf clubId state

            let talks = openTalksOf clubId state
            let openAsBuyer = talks.Length

            // A club at its ceiling may still chase a quality target, since it names the makeweight it will list.
            let atCeiling = squad.Length >= market.TargetSquadMax

            let eligible =
                state.CurrentDate.DayOfWeek = DayOfWeek.Monday
                && MarketConfig.windowOpen market state.CurrentDate
                && GameState.managedClub state <> Some clubId
                && not (Finance.inCrisis club.Finance)
                && not (FinanceControl.embargoed club.Finance)
                && (not atCeiling || not (List.isEmpty (SquadAnalysis.makeweights market 1 squad)))
                && openAsBuyer < market.MaxOpenNegotiationsPerClub

            if not eligible then
                ManagerView(clubId, [])
            else
                let alreadyTalking (playerId: PlayerId) =
                    talks |> List.exists (fun n -> n.PlayerId = playerId)

                let needs = SquadAnalysis.assessNeeds market squad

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

    let make (ctx: WorldContext) (clubId: ClubId) : Agent<ManagerIntent> =
        { Id = ManagerAgentId clubId
          Project = project ctx.Engine.Market ctx.Engine.People ctx.Rules clubId
          Decide = decide }
