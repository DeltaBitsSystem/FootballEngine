namespace FootballEngine.Domain

open FootballEngine

open System
open FootballEngine.Domain.TransferNegotiation

/// What the user, or any caller outside the daily advance, can ask of the transfer market.
type TransferCommand =
    | MakeOffer of buyer: ClubId * player: PlayerId * fee: Money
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

type TransferEvent =
    | OfferOpened of Negotiation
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
          BidsClose = None }

    /// Stores a negotiation and moves the counter past its id, so ids stay unique whoever opened it.
    let register (negotiation: Negotiation) (gs: GameState) : GameState =
        { gs with
            PendingNegotiations = gs.PendingNegotiations |> Map.add negotiation.Id negotiation
            Ids =
                { gs.Ids with
                    Negotiation = max gs.Ids.Negotiation (NegotiationId.value negotiation.Id + 1) } }

    let openNegotiation
        (buyer: ClubId)
        (seller: ClubId)
        (player: PlayerId)
        (stage: NegotiationStage)
        (deadline: DateTime)
        (gs: GameState)
        : GameState =
        register (newNegotiation gs buyer seller player stage deadline) gs

    let closeAs (date: DateTime) (stage: NegotiationStage) (neg: Negotiation) : Negotiation =
        { neg with
            Stage = stage
            Deadline = date }

    let offerSubject (buyer: Club) (player: Player) =
        $"Incoming offer: {player.Name} from {buyer.Name}"

    /// Marks the inbox entry of an incoming offer answered. The subject is derived from the same names, so it finds
    /// the entry the offer created without the message having to store the negotiation id.
    let settleOffer (neg: Negotiation) (state: GameState) : GameState =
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
            match neg.Stage, state.Players |> Map.tryFind neg.PlayerId with
            | OfferMade fee, Some player when GameState.managedClub state = Some neg.SellerClubId ->
                let settled = settleOffer neg state

                let updated =
                    if accept then
                        { neg with
                            Stage = AwaitingPlayerResponse(fee, offerSalaryFor market people neg.BuyerClubId player) }
                    else
                        closeAs state.CurrentDate (RejectedByClub(fee, "rejected by the club")) neg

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
        (market: MarketConfig)
        (_people: PeopleConfig)
        (gs: GameState)
        (command: TransferCommand)
        : Result<TransferEvent list, TransferError> =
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
                    elif not (canAfford buyer fee (suggestedSalary player)) then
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
            |> Result.map (fun neg ->
                [ NegotiationRevised
                      { neg with
                          Stage = revisedStage neg.Stage fee salary } ])
        | AnswerBid(id, accept) ->
            find id
            |> Result.bind (fun neg ->
                if not (Negotiation.isOfferMade neg) then
                    Error NegotiationNotOpen
                elif neg.SellerClubId <> gs.UserClubId then
                    Error NotYourNegotiation
                else
                    Ok [ BidAnswered(id, accept) ])

    let evolve (market: MarketConfig) (people: PeopleConfig) (gs: GameState) (event: TransferEvent) : GameState =
        match event with
        | OfferOpened neg -> register neg gs
        | NegotiationRevised neg ->
            { gs with
                PendingNegotiations = gs.PendingNegotiations |> Map.add neg.Id neg }
        | NegotiationWithdrawn(id, date) ->
            match gs.PendingNegotiations |> Map.tryFind id with
            | Some neg ->
                { gs with
                    PendingNegotiations =
                        gs.PendingNegotiations |> Map.add id (closeAs date (Collapsed "withdrawn") neg) }
            | None -> gs
        | NegotiationCleared id ->
            { gs with
                PendingNegotiations = gs.PendingNegotiations |> Map.remove id }
        | BidAnswered(id, accept) -> answerOffer market people accept id gs

    let handle
        (market: MarketConfig)
        (people: PeopleConfig)
        (gs: GameState)
        (command: TransferCommand)
        : Result<GameState, TransferError> =
        decide market people gs command
        |> Result.map (List.fold (evolve market people) gs)
