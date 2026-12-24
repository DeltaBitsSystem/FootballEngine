namespace FootballEngine.Domain

open FootballEngine

open System

[<Struct>]
type MessageId = MessageId of int

module MessageId =
    let value (MessageId v) = v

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
    | AcceptMove
    | PromiseMoveNextSummer
    | BlockMove
    | HonourMovePromise
    | GoBackOnMove
    | BackFirst
    | BackSecond
    | SitThemDown
    | GiveLastYear
    | PrepareFarewell
    | DenyFarewell
    | PayForSettling
    | GiveTimeAtHome
    | SendHome
    | PairWithVeteran
    | PayACoach
    | DeclineMentor
    | GiveHimARun
    | KeepTheEleven
    | TakeHimOut
    | StandByHim
    | AgreeToSell
    | AskForTime
    | RefuseToSell
    | AnswerBack
    | StayQuiet
    | PraiseRival
    | GiveTrial
    | TurnAway
    | OfferStaffJob
    | DeclineStaffJob
    | HoldMeeting
    | BackTheVoice
    | ShowTheDoor
    | ExtendStay
    | SeeItOut
    | SpareHim
    | CallHimAnyway
    | PromiseCallUp
    | LeaveHimOut
    | CallHimUp
    | NotYet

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
    /// A prospect is old enough to sign; the academy asks what to do with him.
    | YouthPlea of player: PlayerId
    /// A regular or high-skill squad player has been left out of the XI and demands clarity on his minutes.
    | PlayingTimeDemand of player: PlayerId
    /// A bigger club wants one of the best players, and he is ready to go.
    | StarWantsMove of player: PlayerId * suitor: ClubId
    /// The summer the user promised has come: the player asks to be let go.
    | MovePromiseCalled of player: PlayerId * suitor: ClubId
    /// Two regulars have fallen out; `hothead` is the one who started it.
    | TeammatesFallOut of hothead: PlayerId * other: PlayerId
    /// A long serving veteran in the last months of his contract asks how it ends.
    | IdolFarewell of player: PlayerId
    /// A foreigner in his first year does not settle.
    | HomesickForeigner of player: PlayerId
    /// A veteran offers to take a prospect under his wing.
    | VeteranMentor of veteran: PlayerId * prospect: PlayerId
    /// After a poor run the supporters ask for a player who is not playing.
    | SupportersWant of player: PlayerId
    /// After a poor run the supporters want a regular out of the side.
    | SupportersAgainst of player: PlayerId
    /// The books do not balance and the board asks for a sale.
    | BoardNeedsSale of club: ClubId * player: PlayerId
    /// The coach of a rival talks in the week of the derby.
    | RivalTalks of opponent: ClubId * fixture: DateTime
    /// A former player without a club asks for a trial.
    | TrialRequest of player: PlayerId
    /// A former player who has just retired asks for a job at the academy.
    | StaffRequest of player: PlayerId
    /// Several key players no longer trust the manager; the first speaks for them.
    | DressingRoomSplit of voices: PlayerId list
    /// The manager's own contract is in its last season and the board wants him to stay.
    | ContractTalks of club: ClubId
    /// A national squad gathers in a week, and the club of a tired player asks for him to be left alone.
    | ClubWantsRest of player: PlayerId * club: ClubId
    /// A player outside the national list asks for his place.
    | AsksForCallUp of player: PlayerId
    /// The country talks about a youngster the national coach has not called.
    | CountryWants of player: PlayerId

/// How an answer turned out once its follow-up came due.
[<RequireQualifiedAccess>]
type SituationResult =
    | WentWell
    | WentBadly

/// Why an answer could not be carried out. It changes nothing.
[<RequireQualifiedAccess>]
type SituationRefusal =
    /// It was answered already, or the option is not one of its own.
    | NotOpen
    | NotEnoughMoney
    /// Whoever it was about has moved on.
    | NoLongerPossible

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
    /// The summer a player was promised he could leave.
    | MovePromised of player: PlayerId * suitor: ClubId * due: DateTime
    /// Whether a player who was refused a move has got over it.
    | BlockedMoveDue of player: PlayerId * due: DateTime
    /// Whether the peace made between two teammates held.
    | FeudDue of hothead: PlayerId * other: PlayerId * due: DateTime
    /// A farewell season was promised: he has to play in it.
    | FarewellDue of player: PlayerId * appearancesAtPromise: int * due: DateTime
    /// Whether a homesick player has settled.
    | SettlingDue of player: PlayerId * due: DateTime
    /// What the prospect learnt.
    | MentoringDue of veteran: PlayerId * prospect: PlayerId * due: DateTime
    /// Whether the supporters were heard, or proved wrong.
    | SupportersDue of player: PlayerId * appearancesThen: int * due: DateTime
    /// Whether the books balance by the date the board was given.
    | BoardSaleDue of club: ClubId * player: PlayerId * due: DateTime
    /// The derby that was talked about has been played.
    | DerbyDue of opponent: ClubId * fixture: DateTime * due: DateTime
    /// A player on trial gets his chance, or not.
    | TrialDue of player: PlayerId * due: DateTime
    /// Whether the dressing room came back together.
    | SplitDue of voices: PlayerId list * due: DateTime
    /// The window a tired player was called or spared for is over.
    | RestDue of player: PlayerId * due: DateTime
    /// The next window is over: whoever was told he would be called has played in it, or not.
    | CallUpDue of player: PlayerId * capsAtPromise: int * due: DateTime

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
        | SituationKind.StarWantsMove _ ->
            [ SituationChoice.AcceptMove
              SituationChoice.PromiseMoveNextSummer
              SituationChoice.BlockMove ]
        | SituationKind.MovePromiseCalled _ -> [ SituationChoice.HonourMovePromise; SituationChoice.GoBackOnMove ]
        | SituationKind.TeammatesFallOut _ ->
            [ SituationChoice.BackFirst
              SituationChoice.BackSecond
              SituationChoice.SitThemDown ]
        | SituationKind.IdolFarewell _ ->
            [ SituationChoice.GiveLastYear
              SituationChoice.PrepareFarewell
              SituationChoice.DenyFarewell ]
        | SituationKind.HomesickForeigner _ ->
            [ SituationChoice.PayForSettling
              SituationChoice.GiveTimeAtHome
              SituationChoice.SendHome ]
        | SituationKind.VeteranMentor _ ->
            [ SituationChoice.PairWithVeteran
              SituationChoice.PayACoach
              SituationChoice.DeclineMentor ]
        | SituationKind.SupportersWant _ -> [ SituationChoice.GiveHimARun; SituationChoice.KeepTheEleven ]
        | SituationKind.SupportersAgainst _ -> [ SituationChoice.TakeHimOut; SituationChoice.StandByHim ]
        | SituationKind.BoardNeedsSale _ ->
            [ SituationChoice.AgreeToSell
              SituationChoice.AskForTime
              SituationChoice.RefuseToSell ]
        | SituationKind.RivalTalks _ ->
            [ SituationChoice.AnswerBack
              SituationChoice.StayQuiet
              SituationChoice.PraiseRival ]
        | SituationKind.TrialRequest _ -> [ SituationChoice.GiveTrial; SituationChoice.TurnAway ]
        | SituationKind.StaffRequest _ -> [ SituationChoice.OfferStaffJob; SituationChoice.DeclineStaffJob ]
        | SituationKind.DressingRoomSplit _ ->
            [ SituationChoice.HoldMeeting
              SituationChoice.BackTheVoice
              SituationChoice.ShowTheDoor ]
        | SituationKind.ContractTalks _ -> [ SituationChoice.ExtendStay; SituationChoice.SeeItOut ]
        | SituationKind.ClubWantsRest _ -> [ SituationChoice.SpareHim; SituationChoice.CallHimAnyway ]
        | SituationKind.AsksForCallUp _ -> [ SituationChoice.PromiseCallUp; SituationChoice.LeaveHimOut ]
        | SituationKind.CountryWants _ -> [ SituationChoice.CallHimUp; SituationChoice.NotYet ]

    /// The answer a lapsed situation takes. It is the one that changes nothing the user did not choose, except a
    /// request made to the user in person: a player, a former one or a promise left without an answer has had his answer.
    let defaultFor (kind: SituationKind) : SituationChoice =
        match kind with
        | SituationKind.WageDemand _ -> SituationChoice.PromiseNextSummer
        | SituationKind.FamilyLeave _ -> SituationChoice.RefuseLeave
        | SituationKind.JournalistTip _ -> SituationChoice.DeclineTip
        | SituationKind.BoardOffer _ -> SituationChoice.KeepObjective
        | SituationKind.YouthPlea _ -> SituationChoice.KeepInAcademy
        | SituationKind.PlayingTimeDemand _ -> SituationChoice.ExplainSquadRole
        | SituationKind.StarWantsMove _ -> SituationChoice.BlockMove
        | SituationKind.MovePromiseCalled _ -> SituationChoice.GoBackOnMove
        // Doing nothing about a quarrel sides with whoever shouts louder.
        | SituationKind.TeammatesFallOut _ -> SituationChoice.BackFirst
        | SituationKind.IdolFarewell _ -> SituationChoice.DenyFarewell
        | SituationKind.HomesickForeigner _ -> SituationChoice.GiveTimeAtHome
        | SituationKind.VeteranMentor _ -> SituationChoice.DeclineMentor
        | SituationKind.SupportersWant _ -> SituationChoice.KeepTheEleven
        | SituationKind.SupportersAgainst _ -> SituationChoice.StandByHim
        | SituationKind.BoardNeedsSale _ -> SituationChoice.AskForTime
        | SituationKind.RivalTalks _ -> SituationChoice.StayQuiet
        | SituationKind.TrialRequest _ -> SituationChoice.TurnAway
        | SituationKind.StaffRequest _ -> SituationChoice.DeclineStaffJob
        | SituationKind.DressingRoomSplit _ -> SituationChoice.BackTheVoice
        // A career must not end over a message nobody opened.
        | SituationKind.ContractTalks _ -> SituationChoice.ExtendStay
        | SituationKind.ClubWantsRest _ -> SituationChoice.SpareHim
        | SituationKind.AsksForCallUp _ -> SituationChoice.LeaveHimOut
        | SituationKind.CountryWants _ -> SituationChoice.NotYet

    /// Everyone the situation is about, the one who speaks first.
    let people (kind: SituationKind) : PlayerId list =
        match kind with
        | SituationKind.WageDemand p
        | SituationKind.FamilyLeave p
        | SituationKind.YouthPlea p
        | SituationKind.PlayingTimeDemand p
        | SituationKind.StarWantsMove(p, _)
        | SituationKind.MovePromiseCalled(p, _)
        | SituationKind.IdolFarewell p
        | SituationKind.HomesickForeigner p
        | SituationKind.SupportersWant p
        | SituationKind.SupportersAgainst p
        | SituationKind.BoardNeedsSale(_, p)
        | SituationKind.TrialRequest p
        | SituationKind.StaffRequest p
        | SituationKind.ClubWantsRest(p, _)
        | SituationKind.AsksForCallUp p
        | SituationKind.CountryWants p -> [ p ]
        | SituationKind.TeammatesFallOut(a, b)
        | SituationKind.VeteranMentor(a, b) -> [ a; b ]
        | SituationKind.DressingRoomSplit voices -> voices
        | SituationKind.JournalistTip _
        | SituationKind.BoardOffer _
        | SituationKind.ContractTalks _
        | SituationKind.RivalTalks _ -> []

    let kindPlayer (kind: SituationKind) : PlayerId option = people kind |> List.tryHead

    // Read once: the tag reader is a compiled accessor, and the weekly choice compares every kind with a season of others.
    let private tagReader =
        FSharp.Reflection.FSharpValue.PreComputeUnionTagReader(typeof<SituationKind>)

    /// Whether two situations are of the same kind, whoever they are about.
    let sameKind (a: SituationKind) (b: SituationKind) : bool = tagReader (box a) = tagReader (box b)

    let isOpen (situation: Situation) : bool = situation.Resolved.IsNone

    let dueOf (followUp: SituationFollowUp) : DateTime =
        match followUp with
        | PromiseDue(_, _, due)
        | TipLeaks due
        | LeaveEnds(_, due)
        | PlayingTimePromiseDue(_, _, due)
        | MovePromised(_, _, due)
        | BlockedMoveDue(_, due)
        | FeudDue(_, _, due)
        | FarewellDue(_, _, due)
        | SettlingDue(_, due)
        | MentoringDue(_, _, due)
        | SupportersDue(_, _, due)
        | BoardSaleDue(_, _, due)
        | DerbyDue(_, _, due)
        | TrialDue(_, due)
        | SplitDue(_, due)
        | RestDue(_, due)
        | CallUpDue(_, _, due) -> due
