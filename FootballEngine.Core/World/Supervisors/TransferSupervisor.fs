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
        {
            /// Each bid that lost, with the club that beat it.
            Losers: Map<NegotiationId, ClubId>
            Held: Set<NegotiationId>
        }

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
            NegotiationStage.RejectedByClub(fee, ClubRefusal.NeedsHim)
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
            | RefuseFee -> NegotiationStage.RejectedByClub(fee, ClubRefusal.FeeTooLow)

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
            (state, Some(Transfers.closeAs date (Collapsed CollapseReason.NoFunds) neg))
        else
            let sellOn =
                { Beneficiary = seller.Id
                  Share = ClubPolicy.sellOnShare identity seller (Player.age date player) }

            let clauses = ContractRules.clausesFor market player (Some sellOn)

            match Transfer.complete buyer seller player fee salary years clauses state with
            | Ok next -> (ClubPolicy.reinvestSale identity seller.Id fee next, None)
            | Error _ -> (state, Some(Transfers.closeAs date (Collapsed CollapseReason.NoFunds) neg))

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
            (state, Some(Transfers.closeAs date (Collapsed CollapseReason.RanOutOfTime) neg))
        else
            match
                state.Clubs |> Map.tryFind neg.BuyerClubId,
                state.Clubs |> Map.tryFind neg.SellerClubId,
                state.Players |> Map.tryFind neg.PlayerId
            with
            | Some buyer, Some seller, Some player ->
                if Player.clubOf player <> Some seller.Id then
                    (state, Some(Transfers.closeAs date (Collapsed CollapseReason.PlayerMoved) neg))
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
                                (state, Some(Transfers.closeAs date (Collapsed CollapseReason.NoFunds) neg))

                    | OfferMade fee ->
                        if auction.Losers.ContainsKey neg.Id then
                            let refusal = ClubRefusal.Outbid auction.Losers[neg.Id]
                            (state, Some(Transfers.closeAs date (NegotiationStage.RejectedByClub(fee, refusal)) neg))
                        elif
                            not (isUser managed seller.Id)
                            && sellWouldBreakSquad market (contractedSquad seller.Id state) player.Id
                        then
                            // A player the squad cannot spare is not for sale at any price, so no window is held.
                            (state,
                             Some(
                                 Transfers.closeAs date (NegotiationStage.RejectedByClub(fee, ClubRefusal.NeedsHim)) neg
                             ))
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
                            | None ->
                                (state, Some(Transfers.closeAs date (Collapsed CollapseReason.NoLongerWanted) neg))
                            | Some maxFee when counter > maxFee ->
                                (state, Some(Transfers.closeAs date (Collapsed CollapseReason.TooExpensive) neg))
                            | Some _ when not (canAfford buyer counter salary) ->
                                (state, Some(Transfers.closeAs date (Collapsed CollapseReason.NoFunds) neg))
                            | Some _ ->
                                (state,
                                 Some
                                     { neg with
                                         Stage = AwaitingPlayerResponse(counter, salary) })

                    | AwaitingPlayerResponse(fee, salary) ->
                        match
                            playerResponse
                                market
                                people
                                (Transfers.moveOf engine state buyer seller player.Id)
                                player
                                salary
                        with
                        | ContractOffered(agreedSalary, years) ->
                            finishDeal market identity state buyer seller player fee agreedSalary years neg
                        | ContractRejectedByPlayer reason ->
                            (state,
                             Some
                                 { neg with
                                     Stage = NegotiationStage.RejectedByPlayer(fee, salary, reason)
                                     Deadline = date })

                    | Agreed(fee, salary, years) ->
                        finishDeal market identity state buyer seller player fee salary years neg

                    | NegotiationStage.RejectedByClub _
                    | NegotiationStage.RejectedByPlayer _
                    | Collapsed _ -> (state, Some neg)

            | _ -> (state, Some(Transfers.closeAs date (Collapsed CollapseReason.PartyGone) neg))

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
    /// clause ends the bidding at once, since the seller cannot refuse it; the user, when he is the seller, gets
    /// ClauseAnswerDays to talk to his player first. No window outlives the market's.
    let private runAuctions
        (market: MarketConfig)
        (managed: ClubId option)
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

                let beatenBy (winner: Negotiation) (all: Negotiation list) =
                    all
                    |> List.filter (fun n -> n.Id <> winner.Id)
                    |> List.map (fun n -> n.Id, winner.BuyerClubId)

                // The seller answers `days` after the first bid is seen, or on the window's last day if it comes before.
                let answerDay (days: int) (known: Negotiation list) =
                    match known |> List.choose _.BidsClose with
                    | [] ->
                        Seq.init (max 1 days) (float >> today.AddDays)
                        |> Seq.takeWhile (fun day -> day = today || MarketConfig.windowOpen market day)
                        |> Seq.last
                    | dates -> List.min dates

                if not paying.IsEmpty then
                    let winner = leaderOf paying

                    let closes =
                        if isUser managed winner.SellerClubId then
                            answerDay market.ClauseAnswerDays (paying |> List.filter (fun n -> n.Id = winner.Id))
                        else
                            today

                    if today < closes then
                        let stamped =
                            bids
                            |> List.map (fun n ->
                                if n.Id = winner.Id then
                                    { n with BidsClose = Some closes }
                                else
                                    n)

                        stamped, [], stamped |> List.map _.Id
                    else
                        bids, beatenBy winner bids, []
                else
                    // A bid is first seen the day after it was made, so the window closes BidWindowDays after the bid.
                    let closes = answerDay market.BidWindowDays bids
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
                        stamped, beatenBy winner stamped, [])

        let updated =
            settled
            |> List.collect (fun (bids, _, _) -> bids)
            |> List.map (fun n -> n.Id, n)
            |> Map.ofList

        let current =
            negotiations
            |> List.map (fun n -> updated |> Map.tryFind n.Id |> Option.defaultValue n)

        current,
        { Losers = settled |> List.collect (fun (_, losers, _) -> losers) |> Map.ofList
          Held = settled |> List.collect (fun (_, _, held) -> held) |> Set.ofList }

    /// What the day's bidding means to the user: a rival who has just gone past his bid, or a club that has just put
    /// the clause of one of his players on the table.
    let private biddingNews
        (managed: ClubId option)
        (before: Negotiation list)
        (after: Negotiation list)
        (state: GameState)
        : GameState =
        let known = before |> List.map (fun n -> n.Id, n) |> Map.ofList
        let onTable = List.filter Negotiation.isOfferMade

        let tell content =
            Inbox.create state.CurrentDate content InboxMessageCategory.Transfer true

        onTable after
        |> List.groupBy _.PlayerId
        |> List.fold
            (fun (current: GameState) (playerId, bids) ->
                let leader = leaderOf bids

                let clause =
                    current.Players
                    |> Map.tryFind playerId
                    |> Option.bind ContractRules.releaseClauseOf

                let pays (n: Negotiation) =
                    clause |> Option.exists (fun c -> bidOf n >= c)

                let mine = bids |> List.tryFind (fun n -> isUser managed n.BuyerClubId)

                match mine, leader.BidsClose with
                | Some bid, Some closes when bid.Id <> leader.Id ->
                    let led =
                        before
                        |> onTable
                        |> List.filter (fun n -> n.PlayerId = playerId)
                        |> leaderOf
                        |> fun n -> n.Id = bid.Id

                    if led || known[bid.Id].BidsClose.IsNone then
                        current
                        |> Transfers.settleTalks playerId
                        |> GameState.addInboxMessage (
                            tell (InboxContent.BidBeaten(leader.BuyerClubId, playerId, bidOf leader, closes))
                        )
                    else
                        current
                | None, Some closes when isUser managed leader.SellerClubId && pays leader ->
                    if known[leader.Id].BidsClose.IsNone || not (pays known[leader.Id]) then
                        GameState.addInboxMessage
                            (tell (InboxContent.ClausePaid(leader.BuyerClubId, playerId, bidOf leader, closes)))
                            current
                    else
                        current
                | _ -> current)
            state

    /// The other side's word on the user's own bid, told once and only when it changes something.
    let private talksNews
        (market: MarketConfig)
        (managed: ClubId option)
        (before: Negotiation)
        (after: Negotiation option)
        (state: GameState)
        : GameState =
        if not (isUser managed before.BuyerClubId) || Negotiation.isClosed before then
            state
        else
            let told requiresAction stage =
                state
                |> Transfers.settleTalks before.PlayerId
                |> GameState.addInboxMessage (
                    Inbox.create
                        state.CurrentDate
                        (InboxContent.TalksAnswer(before.SellerClubId, before.PlayerId, stage))
                        InboxMessageCategory.Transfer
                        requiresAction
                )

            match after, before.Stage with
            | None, AwaitingPlayerResponse(fee, salary) ->
                told false (Agreed(fee, salary, market.TransferContractYears))
            | None, Agreed _ -> told false before.Stage
            | Some n, _ when n.Stage = before.Stage -> state
            | Some n, _ ->
                match n.Stage with
                | CounterReceived _ -> told true n.Stage
                | NegotiationStage.RejectedByClub _
                | NegotiationStage.RejectedByPlayer _ -> told (Transfers.listens market n) n.Stage
                | Collapsed _ -> told false n.Stage
                | _ -> state
            | None, _ -> state

    /// One round of talks over every open negotiation, the user's included, in id order.
    let private round (ctx: WorldContext) (state: GameState) : GameState =
        let market = ctx.Engine.Market
        let people = ctx.Engine.People
        let identity = ctx.Engine.Identity
        let managed = ctx.ManagedClub

        let before =
            state.PendingNegotiations |> Map.values |> List.ofSeq |> List.sortBy _.Id

        let negotiations, auction = runAuctions market managed state before
        let state = biddingNews managed before negotiations state

        negotiations
        |> List.fold
            (fun current neg ->
                let next, updated =
                    stepStage market identity people ctx.Engine managed auction current neg

                let updated =
                    updated
                    |> Option.map (fun n ->
                        match n.Stage with
                        | NegotiationStage.RejectedByClub _
                        | NegotiationStage.RejectedByPlayer _ when not (Negotiation.isClosed neg) ->
                            { n with Refusals = neg.Refusals + 1 }
                        | _ -> n)

                let next = talksNews market managed neg updated next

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

    /// The day's talks. A new day starts the count of deadline rounds again.
    let advance (ctx: WorldContext) (state: GameState) : GameState =
        round
            ctx
            { state with
                Market = { state.Market with DeadlineRounds = 0 } }

    /// Rounds of talks still to come today: only a window's last day has any.
    let roundsLeft (market: MarketConfig) (state: GameState) : int =
        if
            MarketConfig.windowOpen market state.CurrentDate
            && not (MarketConfig.windowOpen market (state.CurrentDate.AddDays 1.0))
        then
            max 0 (market.DeadlineRounds - state.Market.DeadlineRounds)
        else
            0

    /// The next hours of a deadline day: everybody answers once more. Nothing happens when no round is left.
    let playRound (ctx: WorldContext) (state: GameState) : GameState =
        if roundsLeft ctx.Engine.Market state = 0 then
            state
        else
            round
                ctx
                { state with
                    Market =
                        { state.Market with
                            DeadlineRounds = state.Market.DeadlineRounds + 1 } }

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
