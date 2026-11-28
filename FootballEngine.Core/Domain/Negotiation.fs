namespace FootballEngine.Domain

open FootballEngine

open System

type NegotiationId = NegotiationId of int

type NegotiationStage =
    | Approaching
    | OfferMade of fee: decimal
    | RejectedByClub of fee: decimal * reason: string
    | CounterReceived of fee: decimal * counter: decimal
    | AwaitingPlayerResponse of fee: decimal * salary: decimal
    | RejectedByPlayer of fee: decimal * salary: decimal * reason: string
    | Agreed of fee: decimal * salary: decimal * years: int
    | Collapsed of reason: string

/// `Deadline` is the day a live negotiation lapses; once it closes (rejected, collapsed) it holds the day it closed,
/// which is what the stale-negotiation pruning measures from.
type Negotiation =
    { Id: int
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

type TransferWindow =
    { Opens: DateTime
      Closes: DateTime
      ActiveNegotiations: Negotiation list
      NextId: int }

module TransferWindow =

    let summer (season: int) =
        { Opens = DateTime(season, 6, 1)
          Closes = DateTime(season, 8, 31)
          ActiveNegotiations = []
          NextId = 1 }

    let winter (season: int) =
        { Opens = DateTime(season, 1, 1)
          Closes = DateTime(season, 1, 31)
          ActiveNegotiations = []
          NextId = 1 }

    let isOpen (date: DateTime) (window: TransferWindow) =
        date >= window.Opens && date <= window.Closes
