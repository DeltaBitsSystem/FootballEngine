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
    /// his club for and `Prices` one over what his club wants for him in whole euros, so the first player a buyer can
    /// both tempt and pay is found in logarithmic steps instead of by asking every player in turn.
    type private Shelf =
        { Offers: (Player * Club * Money)[]
          Floors: int[]
          Prices: int[] }

    /// Available contracted players whose club can spare them, with the price it wants before it knows the buyer. None of
    /// it depends on the buyer except `Homes`: the shelf indices, ascending, of the players to whom a club is a former
    /// home, since those answer by the homecoming rule instead of the floor.
    type private Listing =
        {
            Market: MarketConfig
            People: PeopleConfig
            Balance: BalanceConfig
            /// What players cost this season against their value.
            Heat: float
            Squads: Map<ClubId, Player list>
            Shelves: Map<Position, Shelf>
            Homes: System.Collections.Generic.Dictionary<ClubId * Position, int list>
        }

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

    // Prices are compared, never paid, in whole euros: the trees hold integers, and a rounded-down price only lets a
    // player through to the exact check.
    let private wholeEuros (amount: Money) : int =
        int (min (decimal Int32.MaxValue) (Math.Floor(Money.toDecimal amount)))

    let private buildListing
        (market: MarketConfig)
        (people: PeopleConfig)
        (balance: BalanceConfig)
        (state: GameState)
        : Listing =
        // Built on one thread on purpose: the day's agents block the pool's workers while they wait for this listing, so
        // a parallel step in here finds no free worker and the whole day stalls until the pool grows.
        let squads = state.Clubs |> Map.map (fun clubId _ -> contractedSquadOf clubId state)

        let ranks = squads |> Map.map (fun _ squad -> TransferNegotiation.skillRanks squad)
        let heat = ClubPolicy.heat market state.Clubs

        let bestScale =
            state.Clubs
            |> Map.fold (fun best _ club -> max best club.Finance.WageScale) balance.World.Engine.Economy.WageScaleMin

        let shelves =
            state.Players
            |> Map.values
            |> Seq.choose (fun p ->
                match p.Status, p.Affiliation with
                | Available, Contracted(sellerId, _) when not (state.Market.Loans.ContainsKey p.Id) ->
                    match state.Clubs |> Map.tryFind sellerId with
                    | Some seller when not (TransferNegotiation.sellWouldBreakSquad market squads[sellerId] p.Id) ->
                        let rank = ranks[sellerId] |> Map.tryFind p.Id |> Option.defaultValue Int32.MaxValue

                        // Buyers read the seller's price the way the seller sets it, model and all.
                        let price =
                            ClubPolicy.marketPrice market balance.World.Engine.Identity heat state seller rank p

                        Some(p, seller, price)
                    | _ -> None
                | _ -> None)
            |> List.ofSeq
            |> List.groupBy (fun (p, _, _) -> p.Position)
            |> List.map (fun (position, offers) ->
                let offers =
                    offers
                    |> List.sortByDescending (fun (p, _, _) -> p.CurrentSkill)
                    |> Array.ofList

                // The floor assumes a starting place and the best wages any club pays, the best a move can offer him; his
                // own answer, with the buyer's real squad and wages, is asked of the players it lets through.
                let floors =
                    offers
                    |> Array.map (fun (p, seller, _) ->
                        match TransferNegotiation.reputationFloor market bestScale seller squads[seller.Id] p with
                        | Some floor -> floor
                        | None -> Int32.MinValue)

                position,
                { Offers = offers
                  Floors = minTree floors
                  Prices = offers |> Array.map (fun (_, _, price) -> wholeEuros price) |> minTree })
            |> Map.ofList

        let homes = System.Collections.Generic.Dictionary<ClubId * Position, int list>()

        for KeyValue(position, shelf) in shelves do
            for index in shelf.Offers.Length - 1 .. -1 .. 0 do
                let p, _, _ = shelf.Offers[index]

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
          Heat = heat
          Squads = squads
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

    /// The first index at or after `from` where both trees are within their limits, or -1.
    let rec private firstWithin (floors: int[]) (reputation: int) (prices: int[]) (purse: int) (from: int) : int =
        match firstAtMost floors from reputation with
        | -1 -> -1
        | tempted ->
            match firstAtMost prices tempted purse with
            | -1 -> -1
            | payable when payable = tempted -> payable
            | payable -> firstWithin floors reputation prices purse payable

    /// A player is only a candidate a club could actually sign: what his club asks it is within `ceiling`, the most it
    /// pays for a player it rates so, and within its purse and wage room, and he would say yes to it. Without this the
    /// best players of the world at a position are picked every time, out of reach, so no talk ever ends in a deal.
    /// Candidates come best first and lazily, so a need that takes the first two asks no more players than it must.
    let private candidatesFor
        (listing: Listing)
        (ceiling: Position -> Player -> Money)
        (buyer: Club)
        (state: GameState)
        : Position -> Player seq =
        let market = listing.Market
        let people = listing.People
        let infrastructure = listing.Balance.World.Engine.Infrastructure
        let purse = TransferNegotiation.purseOf buyer
        let limit = wholeEuros purse
        let squad = listing.Squads[buyer.Id]

        fun position ->
            match listing.Shelves |> Map.tryFind position with
            | None -> Seq.empty
            | Some shelf ->
                let homes =
                    match listing.Homes.TryGetValue((buyer.Id, position)) with
                    | true, indices -> indices
                    | _ -> []

                // The buyer judges the player as its scouts read him, so a club with a weak network overrates some
                // players, underrates others, and pays for what it believes.
                let consider (index: int) : Player option =
                    let p, seller, price = shelf.Offers[index]

                    if
                        seller.Id = buyer.Id
                        || price > purse
                        || not (ClubInfrastructure.watches infrastructure state.Countries buyer seller.Nationality)
                    then
                        None
                    else
                        let seen =
                            { p with
                                CurrentSkill = ClubInfrastructure.perceivedSkill infrastructure buyer state.Season p }

                        let wage = TransferNegotiation.offerSalaryFor market people buyer p

                        if
                            ClubPolicy.priceFor market buyer price > ceiling position seen
                            || not (TransferNegotiation.hasWageRoom buyer wage)
                        then
                            None
                        else
                            let move: TransferNegotiation.PlayerMove =
                                { Buyer = buyer
                                  BuyerSquad = squad
                                  Current = Some seller
                                  CurrentSquad = listing.Squads[seller.Id]
                                  // Only clubs run by the AI shop here, and nobody remembers their coach.
                                  Rapport = 0.0 }

                            match TransferNegotiation.playerResponse market people move p wage with
                            | ContractOffered _ -> Some seen
                            | ContractRejectedByPlayer _ -> None

                // The floor passes over the players no wage would tempt, except those to whom the buyer is a former home.
                // Walking both in shelf order keeps the best-first order.
                let rec walk (from: int) (homes: int list) =
                    seq {
                        let byFloor = firstWithin shelf.Floors buyer.Reputation shelf.Prices limit from

                        let next, rest =
                            match homes with
                            | home :: rest when byFloor = -1 || home <= byFloor -> home, rest
                            | _ -> byFloor, homes

                        if next >= 0 then
                            match consider next with
                            | Some candidate -> yield candidate
                            | None -> ()

                            // A player on both lists is considered once: the walk goes on past him either way.
                            yield! walk (max from (next + 1)) rest
                    }

                walk 0 homes

    /// Players the club has paid a fee for since the window opened. The market's record is newest first.
    let private boughtThisWindow (market: MarketConfig) (clubId: ClubId) (state: GameState) : int =
        match MarketConfig.windowStart market state.CurrentDate with
        | None -> 0
        | Some opened ->
            state.Market.Completed
            |> Seq.takeWhile (fun t -> t.Date >= opened)
            |> Seq.filter (fun t -> t.To = clubId && t.Fee > Money.zero)
            |> Seq.length

    /// Contracted players of other clubs that `needs` point at, ranked by TargetSelection. Free agents are not targets: a
    /// club signs them through SquadUpkeep, not through a negotiation.
    let private targetsForNeeds
        (market: MarketConfig)
        (people: PeopleConfig)
        (balance: BalanceConfig)
        (clubId: ClubId)
        (needs: SquadNeed list)
        (state: GameState)
        : TransferTarget list =
        match state.Clubs |> Map.tryFind clubId, GameState.headCoach clubId state with
        | Some club, Some _ ->
            let squad = GameState.getSquad clubId state
            let listing = listingFor market people balance state
            let premium = ClubPolicy.upgradePremium balance.World.Engine.Identity club
            let purse = TransferNegotiation.purseOf club

            // The matching ladder: a positional gap outranks a depth gap, and a covered role only signs as a quality
            // upgrade, at the premium the club's board allows.
            let needAt (position: Position) =
                needs
                |> List.tryFind (function
                    | NeedsPosition p
                    | NeedsDepth p
                    | NeedsQualityUpgrade p -> p = position)
                |> Option.defaultValue (NeedsQualityUpgrade position)

            // The most it pays: the going price for the player it believes it is buying, and never more than it has.
            let ceiling (position: Position) (seen: Player) =
                let going = Player.playerValue seen.CurrentSkill * decimal listing.Heat

                min purse (SquadPlanner.cappedFee balance.Transfer premium (needAt position) going)

            let candidates = candidatesFor listing ceiling club state

            // The ceiling is set by the player the club believes in, so it is kept from the candidates it was asked for.
            let seen = System.Collections.Generic.Dictionary<PlayerId, Player>()

            let remembered (position: Position) =
                candidates position
                |> Seq.map (fun p ->
                    seen[p.Id] <- p
                    p)

            // SquadPlanner closes the roles already saturated with bench warmers.
            TargetSelection.selectTargets market squad needs remembered
            |> SquadPlanner.refineTargets balance.Transfer state.CurrentDate squad state.PlayerExperiences state.Players
            |> List.map (fun target ->
                let player = seen[target.PlayerId]

                { target with
                    MaxFee = ceiling player.Position player })
        | _ -> []

    /// The players a club would go for today, whatever it has already bought.
    let targetsFor
        (market: MarketConfig)
        (people: PeopleConfig)
        (balance: BalanceConfig)
        (clubId: ClubId)
        (state: GameState)
        : TransferTarget list =
        targetsForNeeds
            market
            people
            balance
            clubId
            (SquadAnalysis.assessNeeds market (GameState.getSquad clubId state))
            state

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

    /// One club's market Monday, step by step, so a report can say where its interest stopped.
    type Approach =
        {
            /// Whether the club may open a talk at all: a window Monday, no crisis, no embargo, room for one more talk.
            Eligible: bool
            Needs: SquadNeed list
            /// Players its needs point at whom it could sign: their club can spare them, the price is within what it pays
            /// and has, and they would come. Best first.
            Wanted: TransferTarget list
            /// Those of them it approaches: up to the talks it has room for.
            Approached: TransferTarget list
        }

    let private noApproach =
        { Eligible = false
          Needs = []
          Wanted = []
          Approached = [] }

    /// The weekly approach pass: only on a Monday inside a window, for a club that is AI-run, solvent, below its
    /// squad ceiling and with a free slot for a new talk.
    let approach
        (market: MarketConfig)
        (people: PeopleConfig)
        (balance: BalanceConfig)
        (clubId: ClubId)
        (state: GameState)
        : Approach =
        match state.Clubs |> Map.tryFind clubId with
        | None -> noApproach
        // Most days are not a window Monday; deciding that first spares every club its squad and negotiation reads.
        | Some _ when
            not (
                state.CurrentDate.DayOfWeek = DayOfWeek.Monday
                && MarketConfig.windowOpen market state.CurrentDate
            )
            ->
            noApproach
        | Some club ->
            // The ceiling counts contracted players only: academy prospects sit in the club's list but are not in its
            // squad, and counting them shut every club out of the market once the academies had filled up.
            let squad = contractedSquadOf clubId state

            let talks = openTalksOf clubId state
            let openAsBuyer = talks.Length

            // A club at its ceiling may still chase a quality target, since it names the makeweight it will list.
            let atCeiling = squad.Length >= market.TargetSquadMax

            let eligible =
                GameState.managedClub state <> Some clubId
                && not (Finance.inCrisis club.Finance)
                && not (FinanceControl.embargoed club.Finance)
                && (not atCeiling || not (List.isEmpty (SquadAnalysis.makeweights market 1 squad)))
                && openAsBuyer < market.MaxOpenNegotiationsPerClub

            if not eligible then
                noApproach
            else
                let alreadyTalking (playerId: PlayerId) =
                    talks |> List.exists (fun n -> n.PlayerId = playerId)

                // A club that has bought its upgrades for the window looks only for players it is short of.
                let needs =
                    SquadAnalysis.assessNeeds market squad
                    |> List.filter (function
                        | NeedsQualityUpgrade _ -> boughtThisWindow market clubId state < market.UpgradesPerWindow
                        | NeedsPosition _
                        | NeedsDepth _ -> true)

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

                let wanted =
                    targetsForNeeds market people balance clubId needs state
                    |> List.filter (fun target ->
                        not atCeiling
                        || (match state.Players |> Map.tryFind target.PlayerId with
                            | Some player -> isQualityTarget player
                            | None -> false))

                let approached =
                    wanted
                    |> List.filter (fun target -> not (alreadyTalking target.PlayerId))
                    |> List.sortWith (fun a b ->
                        match compare b.Priority a.Priority with
                        | 0 -> compare a.PlayerId b.PlayerId
                        | c -> c)
                    |> List.truncate (market.MaxOpenNegotiationsPerClub - openAsBuyer)

                { Eligible = true
                  Needs = needs
                  Wanted = wanted
                  Approached = approached }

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
          Project =
            fun state ->
                ManagerView(clubId, (approach ctx.Engine.Market ctx.Engine.People ctx.Rules clubId state).Approached)
          Decide = decide }
