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

    let private offerSubject (buyer: Club) (player: Player) =
        $"Incoming offer: {player.Name} from {buyer.Name}"

    /// The user's club is the one the player manages; a sacked user's club is run by the AI like any other.
    let private isUser (managed: ClubId option) (clubId: ClubId) = managed = Some clubId

    let private offerMessage (state: GameState) (buyer: Club) (player: Player) (fee: decimal) =
        let body =
            $"{buyer.Name} have bid {fee:N0} for {player.Name}. Answer in the Transfers page, Incoming tab."

        GameState.addInboxMessage
            (Inbox.create
                state.CurrentDate
                "Transfer desk"
                (offerSubject buyer player)
                body
                InboxMessageCategory.Transfer
                true)
            state

    /// Marks the inbox entry of an incoming offer answered. The subject is derived from the same names, so it finds
    /// the entry the offer created without the message having to store the negotiation id.
    let private settleOffer (neg: Negotiation) (state: GameState) : GameState =
        match state.Clubs |> Map.tryFind neg.BuyerClubId, state.Players |> Map.tryFind neg.PlayerId with
        | Some buyer, Some player ->
            let subject = offerSubject buyer player

            let settled, done' =
                state.Inbox
                |> List.fold
                    (fun (acc, found) m ->
                        if
                            not found
                            && m.Category = InboxMessageCategory.Transfer
                            && m.RequiresAction
                            && m.ActionTaken.IsNone
                            && m.Subject = subject
                        then
                            { m with ActionTaken = Some true } :: acc, true
                        else
                            m :: acc, found)
                    ([], false)

            if done' then
                { state with Inbox = List.rev settled }
            else
                state
        | _ -> state

    let private contractedSquad (clubId: ClubId) (state: GameState) : Player list =
        GameState.getSquad clubId state
        |> List.filter (fun p -> (Player.contractOf p).IsSome)

    let private inCrisis (clubId: ClubId) (state: GameState) =
        state.Clubs
        |> Map.tryFind clubId
        |> Option.exists (fun club -> Finance.inCrisis club.Finance)

    /// The seller's verdict on a bid. Squad floors come first: a fee cannot buy a player the club must keep.
    let private evaluateBid
        (market: MarketConfig)
        (people: PeopleConfig)
        (state: GameState)
        (buyerId: ClubId)
        (seller: Club)
        (player: Player)
        (fee: decimal)
        =
        let squad = contractedSquad seller.Id state

        if sellWouldBreakSquad market squad player.Id then
            NegotiationStage.RejectedByClub(fee, "squad needs him")
        else
            let rank =
                skillRanks squad |> Map.tryFind player.Id |> Option.defaultValue Int32.MaxValue

            let asking = askingPrice market (inCrisis seller.Id state) rank player

            match sellerVerdict market asking fee with
            | AcceptFee -> AwaitingPlayerResponse(fee, offerSalaryFor market people buyerId player)
            | CounterAt ask -> CounterReceived(fee, ask)
            | RefuseFee reason -> NegotiationStage.RejectedByClub(fee, reason)

    let private closeAs (date: DateTime) (stage: NegotiationStage) (neg: Negotiation) : Negotiation =
        { neg with
            Stage = stage
            Deadline = date }

    /// A completed or refused deal leaves the state through here, so a deal never half-completes.
    let private finishDeal
        (market: MarketConfig)
        (managed: ClubId option)
        (state: GameState)
        (buyer: Club)
        (seller: Club)
        (player: Player)
        (fee: decimal)
        (salary: decimal)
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
            (state, Some(closeAs date (Collapsed "funds") neg))
        else
            match Transfer.complete buyer seller player fee salary years state with
            | Ok next -> (next, None)
            | Error _ -> (state, Some(closeAs date (Collapsed "funds") neg))

    /// One daily stage for one negotiation. The stage is the only thing that changes for the negotiation itself;
    /// clubs and players change only when a deal completes.
    let private stepStage
        (market: MarketConfig)
        (people: PeopleConfig)
        (balance: FootballEngine.Core.Match.BalanceConfig)
        (managed: ClubId option)
        (losers: Set<int>)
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
            (state, Some(closeAs date (Collapsed "deadline") neg))
        else
            match
                state.Clubs |> Map.tryFind neg.BuyerClubId,
                state.Clubs |> Map.tryFind neg.SellerClubId,
                state.Players |> Map.tryFind neg.PlayerId
            with
            | Some buyer, Some seller, Some player ->
                if Player.clubOf player <> Some seller.Id then
                    (state, Some(closeAs date (Collapsed "player moved") neg))
                else
                    match neg.Stage with
                    | Approaching ->
                        if isUser managed buyer.Id then
                            (state, Some neg)
                        else
                            let fee = suggestedFee player

                            if canAfford buyer fee (offerSalaryFor market people buyer.Id player) then
                                let next =
                                    if isUser managed seller.Id then
                                        offerMessage state buyer player fee
                                    else
                                        state

                                (next, Some { neg with Stage = OfferMade fee })
                            else
                                (state, Some(closeAs date (Collapsed "funds") neg))

                    | OfferMade fee ->
                        if isUser managed seller.Id then
                            if losers.Contains neg.Id then
                                (state, Some(closeAs date (NegotiationStage.RejectedByClub(fee, "outbid")) neg))
                            else
                                (state, Some neg)
                        elif losers.Contains neg.Id then
                            (state, Some(closeAs date (NegotiationStage.RejectedByClub(fee, "outbid")) neg))
                        else
                            let stage = evaluateBid market people state neg.BuyerClubId seller player fee

                            (state,
                             Some
                                 { neg with
                                     Stage = stage
                                     Deadline =
                                         match stage with
                                         | NegotiationStage.RejectedByClub _ -> date
                                         | _ -> neg.Deadline })

                    | CounterReceived(fee, counter) ->
                        if isUser managed buyer.Id then
                            (state, Some neg)
                        else
                            let salary = offerSalaryFor market people buyer.Id player

                            let ceiling =
                                ManagerAgent.targetsFor market people balance buyer.Id state
                                |> List.tryFind (fun t -> t.PlayerId = player.Id)
                                |> Option.map _.MaxFee

                            match ceiling with
                            | None -> (state, Some(closeAs date (Collapsed "no longer a target") neg))
                            | Some maxFee when counter > maxFee ->
                                (state, Some(closeAs date (Collapsed "too expensive") neg))
                            | Some _ when not (canAfford buyer counter salary) ->
                                (state, Some(closeAs date (Collapsed "funds") neg))
                            | Some _ ->
                                (state,
                                 Some
                                     { neg with
                                         Stage = AwaitingPlayerResponse(counter, salary) })

                    | AwaitingPlayerResponse(fee, salary) ->
                        match playerResponse market people buyer (Some seller) player salary with
                        | ContractOffered(agreedSalary, years) ->
                            finishDeal market managed state buyer seller player fee agreedSalary years neg
                        | _ ->
                            (state,
                             Some
                                 { neg with
                                     Stage = NegotiationStage.RejectedByPlayer(fee, salary, "player refused the terms")
                                     Deadline = date })

                    | Agreed(fee, salary, years) ->
                        finishDeal market managed state buyer seller player fee salary years neg

                    | NegotiationStage.RejectedByClub _
                    | NegotiationStage.RejectedByPlayer _
                    | Collapsed _ -> (state, Some neg)

            | _ -> (state, Some(closeAs date (Collapsed "gone") neg))

    /// Bids for one player on one day: the seller weighs only the highest, ties going to the lower buyer id; every
    /// other bid of that day is outbid. Computed before any stage moves, so the order of the day cannot change it.
    let private outbidLosers (negotiations: Negotiation list) : Set<int> =
        negotiations
        |> List.filter Negotiation.isOfferMade
        |> List.groupBy _.PlayerId
        |> List.collect (fun (_, bids) ->
            let fee (n: Negotiation) =
                match n.Stage with
                | OfferMade f -> f
                | _ -> 0m

            match bids |> List.sortBy (fun n -> -(fee n), n.BuyerClubId) with
            | _ :: losers -> losers |> List.map _.Id
            | [] -> [])
        |> Set.ofList

    /// The daily advance over every open negotiation, the user's included, in id order.
    let advance
        (market: MarketConfig)
        (people: PeopleConfig)
        (balance: FootballEngine.Core.Match.BalanceConfig)
        (state: GameState)
        : GameState =
        let managed = GameState.managedClub state

        let negotiations =
            state.PendingNegotiations |> Map.values |> List.ofSeq |> List.sortBy _.Id

        let losers = outbidLosers negotiations

        negotiations
        |> List.fold
            (fun current neg ->
                let next, updated = stepStage market people balance managed losers current neg

                let next =
                    match updated with
                    | Some n when
                        Negotiation.isOfferMade neg
                        && not (Negotiation.isOfferMade n)
                        && isUser managed neg.SellerClubId
                        ->
                        settleOffer neg next
                    | None when Negotiation.isOfferMade neg && isUser managed neg.SellerClubId -> settleOffer neg next
                    | _ -> next

                match updated with
                | Some n ->
                    { next with
                        PendingNegotiations = next.PendingNegotiations |> Map.add neg.Id n }
                | None ->
                    { next with
                        PendingNegotiations = next.PendingNegotiations |> Map.remove neg.Id })
            state

    /// The user's answer to an offer for one of their players. Accepting hands the bid to the player; rejecting ends it.
    let answerOffer
        (market: MarketConfig)
        (people: PeopleConfig)
        (accept: bool)
        (negotiationId: int)
        (state: GameState)
        : GameState =
        match state.PendingNegotiations |> Map.tryFind negotiationId with
        | Some neg ->
            match neg.Stage, state.Players |> Map.tryFind neg.PlayerId with
            | OfferMade fee, Some player when isUser (GameState.managedClub state) neg.SellerClubId ->
                let settled = settleOffer neg state

                let updated =
                    if accept then
                        { neg with
                            Stage = AwaitingPlayerResponse(fee, offerSalaryFor market people neg.BuyerClubId player) }
                    else
                        closeAs state.CurrentDate (NegotiationStage.RejectedByClub(fee, "rejected by the club")) neg

                { settled with
                    PendingNegotiations = settled.PendingNegotiations |> Map.add neg.Id updated }
            | _ -> state
        | None -> state

    let private applyIntent (market: MarketConfig) (state: GameState) (intent: Intent<ManagerIntent>) : GameState =
        match intent.Payload with
        | InitiateTransfer(buyerId, pid, _) ->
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
                    let neg =
                        { Id = state.NextNegotiationId
                          BuyerClubId = buyerId
                          SellerClubId = sellerId
                          PlayerId = pid
                          Stage = Approaching
                          Deadline = state.CurrentDate.AddDays(float market.NegotiationDays) }

                    { state with
                        PendingNegotiations = state.PendingNegotiations |> Map.add neg.Id neg
                        NextNegotiationId = state.NextNegotiationId + 1 }
                | _ -> state
            | _ -> state

    /// Opens the talks the AI pass asked for. Higher priority first, then player id, so the order is fixed.
    let resolve (market: MarketConfig) (state: GameState) (intents: Intent<ManagerIntent> list) : GameState =
        let pidOf (intent: Intent<ManagerIntent>) =
            match intent.Payload with
            | InitiateTransfer(_, pid, _) -> pid

        intents
        |> List.sortWith (fun a b ->
            match compare b.Priority a.Priority with
            | 0 -> compare (pidOf a) (pidOf b)
            | c -> c)
        |> List.fold (applyIntent market) state
