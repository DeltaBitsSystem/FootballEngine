namespace FootballEngine.Domain

open FootballEngine

open System
open FootballEngine.Domain.TransferNegotiation

/// What the user, or any caller outside the daily advance, can ask of the transfer market.
type TransferCommand =
    | MakeOffer of buyer: ClubId * player: PlayerId * fee: Money
    | SignFreeAgent of buyer: ClubId * player: PlayerId
    | Withdraw of NegotiationId
    | Clear of NegotiationId
    | Revise of NegotiationId * fee: Money * salary: Money option
    | AnswerBid of NegotiationId * accept: bool

type TransferError =
    | WindowClosed
    | CannotAfford
    | UnknownClub
    | UnknownPlayer
    | PlayerHasNoClub
    | UnknownNegotiation
    | NegotiationNotOpen
    | NotYourNegotiation
    /// The buyer is under a registration embargo and may sign no one.
    | RegistrationEmbargo
    | FreeAgentRefused of FreeAgentRefusal
    /// The other side has said no too many times to hear another offer.
    | TalksBroken
    /// The buyer pays the release clause: only the player can say no.
    | ClauseCannotBeRefused

type TransferEvent =
    | OfferOpened of Negotiation
    | FreeAgentSigned of buyer: ClubId * player: PlayerId * terms: FreeAgentTerms
    | NegotiationRevised of Negotiation
    | NegotiationWithdrawn of NegotiationId * DateTime
    | NegotiationCleared of NegotiationId
    | BidAnswered of NegotiationId * accept: bool

/// Negotiations are the one transfer lifecycle. Every rule a screen applies to them lives here, and every negotiation
/// is born here, so no caller allocates ids or writes `PendingNegotiations` on its own.
module Transfers =

    /// The id the next negotiation will carry. `decide` is pure and only proposes a negotiation, so the id is peeked
    /// here and the counter is claimed when `register` stores it.
    let nextNegotiationId (gs: GameState) : NegotiationId = NegotiationId gs.Ids.Negotiation

    /// The only place a negotiation is built; its id is the next one the game state hands out.
    let newNegotiation
        (gs: GameState)
        (buyer: ClubId)
        (seller: ClubId)
        (player: PlayerId)
        (stage: NegotiationStage)
        (deadline: DateTime)
        : Negotiation =
        { Id = nextNegotiationId gs
          BuyerClubId = buyer
          SellerClubId = seller
          PlayerId = player
          Stage = stage
          Deadline = deadline
          MaxFee = None
          BidsClose = None
          Refusals = 0 }

    /// The move as the player weighs it: the buyer's squad against the squad he is in now.
    let moveOf
        (engine: WorldEngineConfig)
        (state: GameState)
        (buyer: Club)
        (seller: Club)
        (player: PlayerId)
        : PlayerMove =
        let contracted clubId =
            GameState.getSquad clubId state
            |> List.filter (fun p -> (Player.contractOf p).IsSome)

        { Buyer = buyer
          BuyerSquad = contracted buyer.Id
          Current = Some seller
          CurrentSquad = contracted seller.Id
          Rapport = ManagerTrust.rapport engine state buyer.Id player }

    /// Whether the fee on the table meets the player's release clause: then his club has no say.
    let paysClause (gs: GameState) (negotiation: Negotiation) : bool =
        let clause =
            gs.Players
            |> Map.tryFind negotiation.PlayerId
            |> Option.bind ContractRules.releaseClauseOf

        match negotiation.Stage, clause with
        | (OfferMade fee | AwaitingPlayerResponse(fee, _) | Agreed(fee, _, _)), Some clause -> fee >= clause
        | _ -> false

    /// Whether the other side still listens to a new offer.
    let listens (market: MarketConfig) (negotiation: Negotiation) : bool =
        negotiation.Refusals < market.TalksPatience

    /// The talks for a player moved on, so what the inbox still asked about them is answered.
    let settleTalks (player: PlayerId) (state: GameState) : GameState =
        let isAbout (content: InboxContent) =
            match content with
            | InboxContent.BidBeaten(_, p, _, _)
            | InboxContent.ClausePaid(_, p, _, _)
            | InboxContent.TalksAnswer(_, p, _) -> p = player
            | _ -> false

        { state with
            Inbox =
                state.Inbox
                |> List.map (fun m ->
                    if m.RequiresAction && m.ActionTaken <> Some true && isAbout m.Content then
                        { m with ActionTaken = Some true }
                    else
                        m) }

    /// Stores a negotiation and moves the counter past its id, so ids stay unique whoever opened it.
    let register (negotiation: Negotiation) (gs: GameState) : GameState =
        { gs with
            PendingNegotiations = gs.PendingNegotiations |> Map.add negotiation.Id negotiation
            Ids =
                { gs.Ids with
                    Negotiation = max gs.Ids.Negotiation (NegotiationId.value negotiation.Id + 1) } }

    let closeAs (date: DateTime) (stage: NegotiationStage) (neg: Negotiation) : Negotiation =
        { neg with
            Stage = stage
            Deadline = date }

    /// Marks the inbox entry of an incoming offer answered: the bid of this buyer for this player.
    let settleOffer (neg: Negotiation) (state: GameState) : GameState =
        let isThisBid (content: InboxContent) =
            match content with
            | InboxContent.IncomingBid(buyer, player, _) -> buyer = neg.BuyerClubId && player = neg.PlayerId
            | _ -> false

        match state.Clubs |> Map.tryFind neg.BuyerClubId, state.Players |> Map.tryFind neg.PlayerId with
        | Some _, Some _ ->

            let settled, done' =
                state.Inbox
                |> List.fold
                    (fun (acc, found) m ->
                        if
                            not found
                            && m.Category = InboxMessageCategory.Transfer
                            && m.RequiresAction
                            && m.ActionTaken.IsNone
                            && isThisBid m.Content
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

    /// The user's answer to an offer for one of their players. Accepting hands the bid to the player; rejecting ends it.
    let answerOffer
        (market: MarketConfig)
        (people: PeopleConfig)
        (accept: bool)
        (negotiationId: NegotiationId)
        (state: GameState)
        : GameState =
        match state.PendingNegotiations |> Map.tryFind negotiationId with
        | Some neg ->
            match neg.Stage, state.Players |> Map.tryFind neg.PlayerId, state.Clubs |> Map.tryFind neg.BuyerClubId with
            | OfferMade fee, Some player, Some buyer when GameState.managedClub state = Some neg.SellerClubId ->
                let settled = settleOffer neg state

                let updated =
                    if accept then
                        { neg with
                            Stage = AwaitingPlayerResponse(fee, offerSalaryFor market people buyer player) }
                    else
                        closeAs state.CurrentDate (RejectedByClub(fee, ClubRefusal.NotForSale)) neg

                { settled with
                    PendingNegotiations = settled.PendingNegotiations |> Map.add neg.Id updated }
            | _ -> state
        | None -> state

    /// The stage a revised bid moves to. A player who refused the wage can be offered a new one; every other stage
    /// goes back to a plain fee on the table.
    let private revisedStage (stage: NegotiationStage) (fee: Money) (salary: Money option) : NegotiationStage =
        match stage with
        | RejectedByPlayer _ ->
            match salary with
            | Some s -> AwaitingPlayerResponse(fee, s)
            | None -> OfferMade fee
        | RejectedByClub _
        | CounterReceived _ -> OfferMade fee
        | AwaitingPlayerResponse(current, _) ->
            match salary with
            | Some s -> AwaitingPlayerResponse(current, s)
            | None -> OfferMade fee
        | _ -> OfferMade fee

    let decide
        (engine: WorldEngineConfig)
        (gs: GameState)
        (command: TransferCommand)
        : Result<TransferEvent list, TransferError> =
        let market = engine.Market

        let find id =
            match gs.PendingNegotiations |> Map.tryFind id with
            | Some neg -> Ok neg
            | None -> Error UnknownNegotiation

        match command with
        | MakeOffer(buyerId, playerId, fee) ->
            match gs.Clubs |> Map.tryFind buyerId, gs.Players |> Map.tryFind playerId with
            | None, _ -> Error UnknownClub
            | _, None -> Error UnknownPlayer
            | Some buyer, Some player ->
                match Player.clubOf player |> Option.bind (fun id -> gs.Clubs |> Map.tryFind id) with
                | None -> Error PlayerHasNoClub
                | Some seller ->
                    if not (MarketConfig.windowOpen market gs.CurrentDate) then
                        Error WindowClosed
                    elif buyer.Finance.Control = FinancialControl.Embargo then
                        Error RegistrationEmbargo
                    elif not (canAfford buyer fee (offerSalaryFor market engine.People buyer player)) then
                        Error CannotAfford
                    else
                        newNegotiation
                            gs
                            buyer.Id
                            seller.Id
                            player.Id
                            (OfferMade fee)
                            (gs.CurrentDate.AddDays(float market.NegotiationDays))
                        |> OfferOpened
                        |> List.singleton
                        |> Ok
        | SignFreeAgent(buyerId, playerId) ->
            match gs.Clubs.ContainsKey buyerId, gs.Players |> Map.tryFind playerId with
            | false, _ -> Error UnknownClub
            | _, None -> Error UnknownPlayer
            | true, Some player ->
                FreeAgency.agree engine gs buyerId player
                |> Result.map (fun terms -> [ FreeAgentSigned(buyerId, playerId, terms) ])
                |> Result.mapError FreeAgentRefused
        | Withdraw id -> find id |> Result.map (fun _ -> [ NegotiationWithdrawn(id, gs.CurrentDate) ])
        | Clear id ->
            find id
            |> Result.bind (fun neg ->
                if Negotiation.isClosed neg then
                    Ok [ NegotiationCleared id ]
                else
                    Error NegotiationNotOpen)
        | Revise(id, fee, salary) ->
            find id
            |> Result.bind (fun neg ->
                match gs.Clubs |> Map.tryFind neg.BuyerClubId, gs.Players |> Map.tryFind neg.PlayerId with
                | None, _ -> Error UnknownClub
                | _, None -> Error UnknownPlayer
                | Some buyer, Some player ->
                    let wage =
                        salary
                        |> Option.defaultWith (fun () -> offerSalaryFor market engine.People buyer player)

                    if not (listens market neg) then
                        Error TalksBroken
                    elif not (MarketConfig.windowOpen market gs.CurrentDate) then
                        Error WindowClosed
                    elif not (canAfford buyer fee wage) then
                        Error CannotAfford
                    else
                        // A refusal leaves its own date as the deadline, so talks that go on need a new one; a raise
                        // inside the bidding keeps the day the seller answers.
                        Ok
                            [ NegotiationRevised
                                  { neg with
                                      Stage = revisedStage neg.Stage fee salary
                                      Deadline = gs.CurrentDate.AddDays(float market.NegotiationDays)
                                      BidsClose = if Negotiation.isOfferMade neg then neg.BidsClose else None } ])
        | AnswerBid(id, accept) ->
            find id
            |> Result.bind (fun neg ->
                if not (Negotiation.isOfferMade neg) then
                    Error NegotiationNotOpen
                elif neg.SellerClubId <> gs.UserClubId then
                    Error NotYourNegotiation
                elif paysClause gs neg then
                    Error ClauseCannotBeRefused
                else
                    Ok [ BidAnswered(id, accept) ])

    let evolve (engine: WorldEngineConfig) (gs: GameState) (event: TransferEvent) : GameState =
        match event with
        | OfferOpened neg -> register neg gs
        | FreeAgentSigned(buyerId, playerId, terms) ->
            match gs.Players |> Map.tryFind playerId with
            | Some player -> FreeAgency.sign engine.Market buyerId terms player gs
            | None -> gs
        | NegotiationRevised neg ->
            { gs with
                PendingNegotiations = gs.PendingNegotiations |> Map.add neg.Id neg }
            |> settleTalks neg.PlayerId
        | NegotiationWithdrawn(id, date) ->
            match gs.PendingNegotiations |> Map.tryFind id with
            | Some neg ->
                { gs with
                    PendingNegotiations =
                        gs.PendingNegotiations
                        |> Map.add id (closeAs date (Collapsed CollapseReason.Withdrawn) neg) }
                |> settleTalks neg.PlayerId
            | None -> gs
        | NegotiationCleared id ->
            let cleared =
                { gs with
                    PendingNegotiations = gs.PendingNegotiations |> Map.remove id }

            gs.PendingNegotiations
            |> Map.tryFind id
            |> Option.map (fun neg -> settleTalks neg.PlayerId cleared)
            |> Option.defaultValue cleared
        | BidAnswered(id, accept) -> answerOffer engine.Market engine.People accept id gs

    let handle
        (engine: WorldEngineConfig)
        (gs: GameState)
        (command: TransferCommand)
        : Result<GameState, TransferError> =
        decide engine gs command |> Result.map (List.fold (evolve engine) gs)
