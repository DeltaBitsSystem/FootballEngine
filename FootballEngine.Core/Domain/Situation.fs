namespace FootballEngine.Domain

open FootballEngine

open System

/// The three things the user's own manager grows. Each one is a documented hook on an existing attribute, so the
/// growth changes what the game already reads rather than a parallel number.
[<RequireQualifiedAccess>]
type ManagerAbility =
    | ReadingTheGame
    | YouthDevelopment
    | ManManagement

/// An answer the user can give to a situation. The options a kind offers are listed in `Situation.optionsFor`.
[<RequireQualifiedAccess>]
type SituationChoice =
    | RaiseSalary
    | PromiseNextSummer
    | RefuseDemand
    | GrantLeave
    | RefuseLeave
    | AcceptTip
    | DeclineTip
    | AcceptBoardTerms
    | KeepObjective
    | PromoteNow
    | KeepInAcademy
    | LetGo
    | PromisePlayingTime
    | ExplainSquadRole
    | OfferLoanOrSale

/// A decision the world puts in front of the user, born from state the detectors read.
[<RequireQualifiedAccess>]
type SituationKind =
    /// A regular whose skill has outgrown the wage he signed for.
    | WageDemand of player: PlayerId
    /// A player whose morale has fallen asks to be with his family for a week.
    | FamilyLeave of player: PlayerId
    /// A journalist offers a tip about the next opponent, a coach who has only just taken over.
    | JournalistTip of opponent: ClubId * fixture: DateTime
    /// The board, confident in the manager, offers money for a higher objective.
    | BoardOffer of club: ClubId
    /// A prospect turns eighteen; the academy asks what to do with him.
    | YouthPlea of player: PlayerId
    /// A regular or high-skill squad player has been left out of the XI and demands clarity on his minutes.
    | PlayingTimeDemand of player: PlayerId

/// Something that happens after the answer, on a date the answer fixed.
type SituationFollowUp =
    /// A promise made for next summer is kept only if the contract was renewed; `contractExpiry` is the year it ended then.
    | PromiseDue of player: PlayerId * contractExpiry: int * due: DateTime
    /// The tip leaks on the fixture's day, with a chance set by the config.
    | TipLeaks of due: DateTime
    /// A player given leave is available again once it ends.
    | LeaveEnds of player: PlayerId * due: DateTime
    /// A promise of first-team starts is kept if the player adds appearances before `due`.
    | PlayingTimePromiseDue of player: PlayerId * appearancesAtPromise: int * due: DateTime

[<Struct>]
type SituationId = SituationId of int

module SituationId =
    let value (SituationId v) = v

type Situation =
    {
        Id: SituationId
        Kind: SituationKind
        Season: int
        Created: DateTime
        Expires: DateTime
        /// The inbox message that carries the situation; answering it marks that message as acted on.
        MessageId: MessageId
        Options: SituationChoice list
        /// Applied when the situation expires unanswered.
        Default: SituationChoice
        Resolved: SituationChoice option
        ResolvedOn: DateTime option
        FollowUp: SituationFollowUp option
    }

/// Options and kind helpers. A separate module name keeps clear of the match engine's `Situation` module.
module SituationRules =

    let optionsFor (kind: SituationKind) : SituationChoice list =
        match kind with
        | SituationKind.WageDemand _ ->
            [ SituationChoice.RaiseSalary
              SituationChoice.PromiseNextSummer
              SituationChoice.RefuseDemand ]
        | SituationKind.FamilyLeave _ -> [ SituationChoice.GrantLeave; SituationChoice.RefuseLeave ]
        | SituationKind.JournalistTip _ -> [ SituationChoice.AcceptTip; SituationChoice.DeclineTip ]
        | SituationKind.BoardOffer _ -> [ SituationChoice.AcceptBoardTerms; SituationChoice.KeepObjective ]
        | SituationKind.YouthPlea _ ->
            [ SituationChoice.PromoteNow
              SituationChoice.KeepInAcademy
              SituationChoice.LetGo ]
        | SituationKind.PlayingTimeDemand _ ->
            [ SituationChoice.PromisePlayingTime
              SituationChoice.ExplainSquadRole
              SituationChoice.OfferLoanOrSale ]

    /// The answer a lapsed situation takes. It is the one that changes nothing the user did not choose, except a
    /// family leave, where letting the request lapse counts as a refusal.
    let defaultFor (kind: SituationKind) : SituationChoice =
        match kind with
        | SituationKind.WageDemand _ -> SituationChoice.PromiseNextSummer
        | SituationKind.FamilyLeave _ -> SituationChoice.RefuseLeave
        | SituationKind.JournalistTip _ -> SituationChoice.DeclineTip
        | SituationKind.BoardOffer _ -> SituationChoice.KeepObjective
        | SituationKind.YouthPlea _ -> SituationChoice.KeepInAcademy
        | SituationKind.PlayingTimeDemand _ -> SituationChoice.ExplainSquadRole

    let kindPlayer (kind: SituationKind) : PlayerId option =
        match kind with
        | SituationKind.WageDemand p
        | SituationKind.FamilyLeave p
        | SituationKind.YouthPlea p
        | SituationKind.PlayingTimeDemand p -> Some p
        | SituationKind.JournalistTip _
        | SituationKind.BoardOffer _ -> None

    let isOpen (situation: Situation) : bool = situation.Resolved.IsNone
