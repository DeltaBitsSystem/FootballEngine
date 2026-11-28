namespace FootballEngine.Domain

open FootballEngine

open System

type NegotiationStage =
    | Approaching
    | OfferMade of fee: Money
    | RejectedByClub of fee: Money * reason: string
    | CounterReceived of fee: Money * counter: Money
    | AwaitingPlayerResponse of fee: Money * salary: Money
    | RejectedByPlayer of fee: Money * salary: Money * reason: string
    | Agreed of fee: Money * salary: Money * years: int
    | Collapsed of reason: string

/// `Deadline` is the day a live negotiation lapses; once it closes (rejected, collapsed) it holds the day it closed,
/// which is what the stale-negotiation pruning measures from.
type Negotiation =
    { Id: NegotiationId
      BuyerClubId: ClubId
      SellerClubId: ClubId
      PlayerId: PlayerId
      Stage: NegotiationStage
      Deadline: DateTime }

module Negotiation =

    let isClosed (negotiation: Negotiation) =
        match negotiation.Stage with
        | RejectedByClub _
        | RejectedByPlayer _
        | Collapsed _ -> true
        | _ -> false

    let isOfferMade (negotiation: Negotiation) =
        match negotiation.Stage with
        | OfferMade _ -> true
        | _ -> false

type TransferWindow = { Opens: DateTime; Closes: DateTime }

module TransferWindow =

    let summer (season: int) =
        { Opens = DateTime(season, 6, 1)
          Closes = DateTime(season, 8, 31) }

    let winter (season: int) =
        { Opens = DateTime(season, 1, 1)
          Closes = DateTime(season, 1, 31) }

    let isOpen (date: DateTime) (window: TransferWindow) =
        date >= window.Opens && date <= window.Closes
