namespace FootballEngine.Domain

open FootballEngine

open System

/// What a move is worth to a player, part by part; 0 is indifferent and the sum is his answer.
type MoveWeights =
    {
        /// The wage against the one he asks to change clubs.
        Wage: float
        /// The minutes he expects there against those he has now.
        Minutes: float
        /// The standing he gains or loses with the change of club.
        Standing: float
        /// What the manager who wants him is worth to him.
        Manager: float
    }

module MoveWeights =

    let total (weights: MoveWeights) =
        weights.Wage + weights.Minutes + weights.Standing + weights.Manager

/// Why a club turned a bid down.
[<RequireQualifiedAccess>]
type ClubRefusal =
    /// Selling him would leave the squad under its floor, so no fee is enough.
    | NeedsHim
    | FeeTooLow
    | Outbid of winner: ClubId
    /// The user said no to a bid for his player.
    | NotForSale

/// Why a player turned a move down.
[<RequireQualifiedAccess>]
type PlayerRefusal =
    | WageBelow of floor: Money
    | PrefersToStay of MoveWeights
    /// His club answered the bid with new terms and he took them.
    | KeptByHisClub

[<RequireQualifiedAccess>]
type CollapseReason =
    | NoFunds
    | RanOutOfTime
    | PlayerMoved
    | TooExpensive
    | NoLongerWanted
    | PartyGone
    | Withdrawn

type NegotiationStage =
    | Approaching
    | OfferMade of fee: Money
    | RejectedByClub of fee: Money * reason: ClubRefusal
    | CounterReceived of fee: Money * counter: Money
    | AwaitingPlayerResponse of fee: Money * salary: Money
    | RejectedByPlayer of fee: Money * salary: Money * reason: PlayerRefusal
    | Agreed of fee: Money * salary: Money * years: int
    | Collapsed of reason: CollapseReason

/// `Deadline` is the day a live negotiation lapses; once it closes (rejected, collapsed) it holds the day it closed,
/// which is what the stale-negotiation pruning measures from.
type Negotiation =
    {
        Id: NegotiationId
        BuyerClubId: ClubId
        SellerClubId: ClubId
        PlayerId: PlayerId
        Stage: NegotiationStage
        Deadline: DateTime
        /// The most an AI buyer pays, set when it opens the talks; None for the user, who raises by hand.
        MaxFee: Money option
        /// The day the seller answers the bids it holds on this player; set by the first bid's window.
        BidsClose: DateTime option
        /// Times the club or the player has said no in these talks; past TalksPatience nobody listens to another offer.
        Refusals: int
    }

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
