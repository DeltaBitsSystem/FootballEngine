namespace FootballEngine.World.Supervisors

open FootballEngine

open System
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.Domain.TransferNegotiation
open FootballEngine.World
open FootballEngine.World.Agents

/// Negotiations are the one transfer model: AI buyers, AI sellers and the user all move through the same stages,
/// one stage per day. The user's club answers through `answerOffer`; every other club is answered by the advance.
module TransferSupervisor =

    let startLoan (loan: LoanAgreement) (state: GameState) =
        TransferMarket.startLoanInGame loan state

    let endLoan (now: DateTime) (playerId: PlayerId) (state: GameState) =
        TransferMarket.endLoanInGame now playerId state

    /// What the day's bidding decided before the stages move: bids that lost, and bids still inside their window.
    type private Auction =
        { Losers: Set<NegotiationId>
          Held: Set<NegotiationId> }

    /// The user's club is the one the player manages; a sacked user's club is run by the AI like any other.
    let private isUser (managed: ClubId option) (clubId: ClubId) = managed = Some clubId

    let private offerMessage (state: GameState) (buyer: Club) (player: Player) (fee: Money) =
        GameState.addInboxMessage
            (Inbox.create
                state.CurrentDate
                (InboxContent.IncomingBid(buyer.Id, player.Id, fee))
                InboxMessageCategory.Transfer
                true)
            state

    let private contractedSquad (clubId: ClubId) (state: GameState) : Player list =
        GameState.getSquad clubId state
        |> List.filter (fun p -> (Player.contractOf p).IsSome)

    /// The seller's verdict on a bid. Squad floors come first: a fee cannot buy a player the club must keep.
    let private evaluateBid
        (character: ManagerCharacterConfig)
        (market: MarketConfig)
        (identity: IdentityConfig)
        (people: PeopleConfig)
        (state: GameState)
        (buyer: Club)
        (seller: Club)
        (player: Player)
        (fee: Money)
        =
        let squad = contractedSquad seller.Id state

        if sellWouldBreakSquad market squad player.Id then
            NegotiationStage.RejectedByClub(fee, "squad needs him")
        else
            let rank =
                skillRanks squad |> Map.tryFind player.Id |> Option.defaultValue Int32.MaxValue

            // The seller's model sets the price: a title chaser keeps its starters, a developer sells at a profit. The
            // season's market, the bargaining and the buyer's purse move it from there.
            let plain =
                ClubPolicy.marketPrice market identity (ClubPolicy.heat market state.Clubs) state seller rank player
                |> ClubPolicy.priceFor market buyer

            // The user is asked what his name and his way of bargaining get him; every other buyer the plain price.
            let asking =
                if isUser (GameState.managedClub state) buyer.Id then
                    Money.toFloat plain
                    |> ManagerTraits.scaled character TraitChannel.SellerPrice state
                    |> (*) (ManagerAbilities.bargain character state)
                    |> decimal
                    |> fun price -> Money.ofDecimal (Decimal.Round(price, 2))
                else
                    plain

            match sellerVerdict market asking fee with
            | AcceptFee -> AwaitingPlayerResponse(fee, offerSalaryFor market people buyer player)
            | CounterAt ask -> CounterReceived(fee, ask)
            | RefuseFee reason -> NegotiationStage.RejectedByClub(fee, reason)

    /// The move as the player weighs it: the buyer's squad against the squad he is in now.
    let private moveOf
        (engine: WorldEngineConfig)
        (state: GameState)
        (buyer: Club)
        (seller: Club)
        (player: PlayerId)
        : PlayerMove =
        { Buyer = buyer
          BuyerSquad = contractedSquad buyer.Id state
          Current = Some seller
          CurrentSquad = contractedSquad seller.Id state
          Rapport = ManagerTrust.rapport engine state buyer.Id player }

    /// A completed or refused deal leaves the state through here, so a deal never half-completes. The new contract
    /// carries the buyer's release clause and the sell-on the seller's model keeps on a young player.
    let private finishDeal
        (market: MarketConfig)
        (identity: IdentityConfig)
        (state: GameState)
        (buyer: Club)
        (seller: Club)
        (player: Player)
        (fee: Money)
        (salary: Money)
        (years: int)
        (neg: Negotiation)
        : GameState * Negotiation option =
        let date = state.CurrentDate

        if not (MarketConfig.windowOpen market date) then
            (state,
             Some
                 { neg with
                     Stage = Agreed(fee, salary, years) })
        elif not (canAfford buyer fee salary) then
            (state, Some(Transfers.closeAs date (Collapsed "funds") neg))
        else
            let sellOn =
                { Beneficiary = seller.Id
                  Share = ClubPolicy.sellOnShare identity seller (Player.age date player) }

            let clauses = ContractRules.clausesFor market player (Some sellOn)

            match Transfer.complete buyer seller player fee salary years clauses state with
            | Ok next -> (ClubPolicy.reinvestSale identity seller.Id fee next, None)
            | Error _ -> (state, Some(Transfers.closeAs date (Collapsed "funds") neg))

    /// Whether `fee` meets the player's release clause: then his club cannot refuse, only the player can.
    let private meetsClause (player: Player) (fee: Money) =
        ContractRules.releaseClauseOf player
        |> Option.exists (fun clause -> fee >= clause)

    /// The bid an AI buyer opens with: the player's value in this season's market, or the least his club would answer
    /// when that is more, and never past its ceiling; or the release clause when the clause is within that ceiling and
    /// cheaper than what the seller would ask, since the clause cannot be refused.
    let private openingBid
        (market: MarketConfig)
        (identity: IdentityConfig)
        (state: GameState)
        (buyer: Club)
        (seller: Club)
        (player: Player)
        (maxFee: Money option)
        : Money =
        let rank =
            skillRanks (contractedSquad seller.Id state)
            |> Map.tryFind player.Id
            |> Option.defaultValue Int32.MaxValue

        let heat = ClubPolicy.heat market state.Clubs

        let asking =
            ClubPolicy.marketPrice market identity heat state seller rank player
            |> ClubPolicy.priceFor market buyer

        let opening =
            let going =
                Money.ofDecimal (Decimal.Round(Money.toDecimal (suggestedFee player) * decimal heat, 2))

            let serious =
                Money.ofDecimal (Decimal.Round(decimal market.CounterFloor * Money.toDecimal asking, 2))

            let going = max going serious
            maxFee |> Option.map (min going) |> Option.defaultValue going

        match ContractRules.releaseClauseOf player, maxFee with
        | Some clause, Some ceiling when clause <= ceiling && clause < asking -> clause
        | _ -> opening

    /// One daily stage for one negotiation. The stage is the only thing that changes for the negotiation itself;
    /// clubs and players change only when a deal completes. A bid still inside its window is held; a bid the window
    /// closed against has lost.
    let private stepStage
        (market: MarketConfig)
        (identity: IdentityConfig)
        (people: PeopleConfig)
        (engine: WorldEngineConfig)
        (managed: ClubId option)
        (auction: Auction)
        (state: GameState)
        (neg: Negotiation)
        : GameState * Negotiation option =
        let date = state.CurrentDate

        if Negotiation.isClosed neg then
            if neg.Deadline.Date.AddDays(float market.StaleNegotiationDays) < date.Date then
                (state, None)
            else
                (state, Some neg)
        elif date.Date > neg.Deadline.Date then
            (state, Some(Transfers.closeAs date (Collapsed "deadline") neg))
        else
            match
                state.Clubs |> Map.tryFind neg.BuyerClubId,
                state.Clubs |> Map.tryFind neg.SellerClubId,
                state.Players |> Map.tryFind neg.PlayerId
            with
            | Some buyer, Some seller, Some player ->
                if Player.clubOf player <> Some seller.Id then
                    (state, Some(Transfers.closeAs date (Collapsed "player moved") neg))
                else
                    match neg.Stage with
                    | Approaching ->
                        if isUser managed buyer.Id then
                            (state, Some neg)
                        else
                            let fee = openingBid market identity state buyer seller player neg.MaxFee

                            if canAfford buyer fee (offerSalaryFor market people buyer player) then
                                let next =
                                    if isUser managed seller.Id && not (meetsClause player fee) then
                                        offerMessage state buyer player fee
                                    else
                                        state

                                (next, Some { neg with Stage = OfferMade fee })
                            else
                                (state, Some(Transfers.closeAs date (Collapsed "funds") neg))

                    | OfferMade fee ->
                        if auction.Losers.Contains neg.Id then
                            (state, Some(Transfers.closeAs date (NegotiationStage.RejectedByClub(fee, "outbid")) neg))
                        elif
                            not (isUser managed seller.Id)
                            && sellWouldBreakSquad market (contractedSquad seller.Id state) player.Id
                        then
                            // A player the squad cannot spare is not for sale at any price, so no window is held.
                            (state,
                             Some(Transfers.closeAs date (NegotiationStage.RejectedByClub(fee, "squad needs him")) neg))
                        elif auction.Held.Contains neg.Id then
                            (state, Some neg)
                        elif meetsClause player fee then
                            // The clause is paid: the club, the user's included, has no say; the player decides.
                            (state,
                             Some
                                 { neg with
                                     Stage = AwaitingPlayerResponse(fee, offerSalaryFor market people buyer player) })
                        elif isUser managed seller.Id then
                            (state, Some neg)
                        else
                            let stage =
                                evaluateBid engine.Character market identity people state buyer seller player fee

                            (state,
                             Some
                                 { neg with
                                     Stage = stage
                                     Deadline =
                                         match stage with
                                         | NegotiationStage.RejectedByClub _ -> date
                                         | _ -> neg.Deadline })

                    | CounterReceived(_, counter) ->
                        if isUser managed buyer.Id then
                            (state, Some neg)
                        else
                            let salary = offerSalaryFor market people buyer player

                            // The ceiling the buyer set when it opened the talks is the most it pays.
                            match neg.MaxFee with
                            | None -> (state, Some(Transfers.closeAs date (Collapsed "no longer a target") neg))
                            | Some maxFee when counter > maxFee ->
                                (state, Some(Transfers.closeAs date (Collapsed "too expensive") neg))
                            | Some _ when not (canAfford buyer counter salary) ->
                                (state, Some(Transfers.closeAs date (Collapsed "funds") neg))
                            | Some _ ->
                                (state,
                                 Some
                                     { neg with
                                         Stage = AwaitingPlayerResponse(counter, salary) })

                    | AwaitingPlayerResponse(fee, salary) ->
                        match
                            playerResponse market people (moveOf engine state buyer seller player.Id) player salary
                        with
                        | ContractOffered(agreedSalary, years) ->
                            finishDeal market identity state buyer seller player fee agreedSalary years neg
                        | ContractRejectedByPlayer ->
                            (state,
                             Some
                                 { neg with
                                     Stage = NegotiationStage.RejectedByPlayer(fee, salary, "player refused the terms")
                                     Deadline = date })

                    | Agreed(fee, salary, years) ->
                        finishDeal market identity state buyer seller player fee salary years neg

                    | NegotiationStage.RejectedByClub _
                    | NegotiationStage.RejectedByPlayer _
                    | Collapsed _ -> (state, Some neg)

            | _ -> (state, Some(Transfers.closeAs date (Collapsed "gone") neg))

    let private bidOf (n: Negotiation) =
        match n.Stage with
        | OfferMade fee -> fee
        | _ -> Money.zero

    // The leading bid: the highest fee, ties going to the lower buyer id, so the order of the day cannot decide it.
    let private leaderOf (bids: Negotiation list) =
        bids |> List.minBy (fun n -> -(bidOf n), n.BuyerClubId)

    /// The day's bidding, settled before any stage moves. Bids for one player wait out a window from the first of
    /// them, during which an AI rival behind the lead raises by BidRaiseStep, never past its own ceiling; on the day
    /// the window closes the leading bid is answered and the others have lost. A bid that meets the player's release
    /// clause ends the bidding at once, since the seller cannot refuse it.
    let private runAuctions
        (market: MarketConfig)
        (state: GameState)
        (negotiations: Negotiation list)
        : Negotiation list * Auction =
        let today = state.CurrentDate.Date

        let groups =
            negotiations |> List.filter Negotiation.isOfferMade |> List.groupBy _.PlayerId

        let settled =
            groups
            |> List.map (fun (playerId, bids) ->
                let clause =
                    state.Players
                    |> Map.tryFind playerId
                    |> Option.bind ContractRules.releaseClauseOf

                let paying =
                    bids |> List.filter (fun n -> clause |> Option.exists (fun c -> bidOf n >= c))

                if not paying.IsEmpty then
                    let winner = leaderOf paying
                    let losers = bids |> List.filter (fun n -> n.Id <> winner.Id) |> List.map _.Id
                    bids, losers, []
                else
                    // A bid is first seen the day after it was made, so the window closes BidWindowDays after the bid.
                    let closes =
                        bids
                        |> List.choose _.BidsClose
                        |> function
                            | [] -> today.AddDays(float (market.BidWindowDays - 1))
                            | dates -> List.min dates

                    let stamped = bids |> List.map (fun n -> { n with BidsClose = Some closes })

                    if today < closes then
                        let leader = leaderOf stamped
                        let leading = bidOf leader

                        let raised =
                            stamped
                            |> List.map (fun n ->
                                match n.MaxFee with
                                | Some ceiling when n.Id <> leader.Id && ceiling > leading ->
                                    // Fees are posted to the ledger, so a raise is a whole number of cents.
                                    let wanted =
                                        Money.ofDecimal (
                                            Decimal.Round(
                                                Money.toDecimal leading * (1m + decimal market.BidRaiseStep),
                                                2
                                            )
                                        )

                                    let capped = min ceiling wanted

                                    // A raise past the clause would pay more than the clause asks; the clause is enough.
                                    let fee =
                                        match clause with
                                        | Some c when capped >= c -> c
                                        | _ -> capped

                                    { n with Stage = OfferMade fee }
                                | _ -> n)

                        raised, [], raised |> List.map _.Id
                    else
                        let winner = leaderOf stamped
                        let losers = stamped |> List.filter (fun n -> n.Id <> winner.Id) |> List.map _.Id
                        stamped, losers, [])

        let updated =
            settled
            |> List.collect (fun (bids, _, _) -> bids)
            |> List.map (fun n -> n.Id, n)
            |> Map.ofList

        let current =
            negotiations
            |> List.map (fun n -> updated |> Map.tryFind n.Id |> Option.defaultValue n)

        current,
        { Losers = settled |> List.collect (fun (_, losers, _) -> losers) |> Set.ofList
          Held = settled |> List.collect (fun (_, _, held) -> held) |> Set.ofList }

    /// The daily advance over every open negotiation, the user's included, in id order.
    let advance (ctx: WorldContext) (state: GameState) : GameState =
        let market = ctx.Engine.Market
        let people = ctx.Engine.People
        let identity = ctx.Engine.Identity
        let managed = ctx.ManagedClub

        let negotiations, auction =
            state.PendingNegotiations
            |> Map.values
            |> List.ofSeq
            |> List.sortBy _.Id
            |> runAuctions market state

        negotiations
        |> List.fold
            (fun current neg ->
                let next, updated =
                    stepStage market identity people ctx.Engine managed auction current neg

                let next =
                    match updated with
                    | Some n when
                        Negotiation.isOfferMade neg
                        && not (Negotiation.isOfferMade n)
                        && isUser managed neg.SellerClubId
                        ->
                        Transfers.settleOffer neg next
                    | None when Negotiation.isOfferMade neg && isUser managed neg.SellerClubId ->
                        Transfers.settleOffer neg next
                    | _ -> next

                match updated with
                | Some n ->
                    { next with
                        PendingNegotiations = next.PendingNegotiations |> Map.add neg.Id n }
                | None ->
                    { next with
                        PendingNegotiations = next.PendingNegotiations |> Map.remove neg.Id })
            state

    /// The user's answer to an offer for one of their players; the rule lives with the other market commands.
    let answerOffer = Transfers.answerOffer

    let private applyIntent (market: MarketConfig) (state: GameState) (intent: Intent<ManagerIntent>) : GameState =
        match intent.Payload with
        | InitiateTransfer(buyerId, pid, maxFee) ->
            let talks =
                state.PendingNegotiations
                |> Map.values
                |> Seq.filter (fun n -> n.BuyerClubId = buyerId && not (Negotiation.isClosed n))
                |> List.ofSeq

            let alreadyTalking = talks |> List.exists (fun n -> n.PlayerId = pid)

            match state.Clubs |> Map.tryFind buyerId, state.Players |> Map.tryFind pid with
            | Some _, Some player when not alreadyTalking && talks.Length < market.MaxOpenNegotiationsPerClub ->
                match Player.clubOf player with
                | Some sellerId when sellerId <> buyerId && state.Clubs.ContainsKey sellerId ->
                    let opened =
                        Transfers.newNegotiation
                            state
                            buyerId
                            sellerId
                            pid
                            Approaching
                            (state.CurrentDate.AddDays(float market.NegotiationDays))

                    // The ceiling the AI set is kept with the talks: it bounds every raise and counter it accepts.
                    Transfers.register { opened with MaxFee = Some maxFee } state
                | _ -> state
            | _ -> state

    /// Opens the talks the AI pass asked for. Higher priority first, then player id, so the order is fixed.
    let resolve (ctx: WorldContext) (state: GameState) (intents: Intent<ManagerIntent> list) : GameState =
        let market = ctx.Engine.Market

        let pidOf (intent: Intent<ManagerIntent>) =
            match intent.Payload with
            | InitiateTransfer(_, pid, _) -> pid

        intents
        |> List.sortWith (fun a b ->
            match compare b.Priority a.Priority with
            | 0 -> compare (pidOf a) (pidOf b)
            | c -> c)
        |> List.fold (applyIntent market) state
