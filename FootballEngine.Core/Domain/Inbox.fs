namespace FootballEngine.Domain

open System
open FootballEngine

type InboxMessageCategory =
    | Development
    | Transfer
    | BoardUpdate
    | MatchReport
    | InjuryMessage
    | Contract
    /// A decision the user is asked to make; the situation it carries holds the options.
    | Situation

/// What a message says, as facts with ids. The world never writes words: the client phrases each case in the career's
/// language, so a message reads the same way whichever language the save is opened in.
[<RequireQualifiedAccess>]
type InboxContent =
    | Injury of player: PlayerId * severity: InjurySeverity * weeks: int
    | SeasonStart of season: int
    /// Players who improved (with their gain in ability) and players newly injured this week.
    | TrainingWeek of improved: (PlayerId * int) list * injured: (PlayerId * InjurySeverity * int) list
    | SeasonDevelopment of season: int * improved: (PlayerId * int) list
    | Title of competition: CompetitionId * season: int
    | Promotion of club: ClubId * season: int
    | Relegation of club: ClubId * season: int
    | ScoutingReport of
        player: PlayerId *
        current: (int * int) *
        potential: (int * int) *
        confidence: int *
        academyRevealed: bool
    | JobOffer of club: ClubId
    /// The user took charge of a national squad, which only plays inside the international windows.
    | NationalSquad of club: ClubId
    /// The user's national squad gathers soon: until then the list is his to change.
    | CallUpListCloses of club: ClubId * gathers: DateTime
    /// A month with no matches for the user's national squad: who is growing outside or inside it, and who is hurt.
    | NationalReport of rising: (PlayerId * int) list * injured: PlayerId list
    /// The user's contract is in its last season and the board does not trust him enough to offer another.
    | ContractInDoubt of club: ClubId
    /// The user's contract ran out and he left.
    | ContractEnded of club: ClubId
    | IncomingBid of buyer: ClubId * player: PlayerId * fee: Money
    /// Another club has gone past the user's bid; the seller answers the best one on `closes`.
    | BidBeaten of rival: ClubId * player: PlayerId * fee: Money * closes: DateTime
    /// A club pays the release clause of the user's player: on `closes` the choice is the player's.
    | ClausePaid of buyer: ClubId * player: PlayerId * fee: Money * closes: DateTime
    /// Where the user's talks for a player stand after the other side has spoken.
    | TalksAnswer of seller: ClubId * player: PlayerId * stage: NegotiationStage
    | ContractRunningOut of player: PlayerId
    | TransferRequest of player: PlayerId
    | Retirement of player: PlayerId * age: int
    | Award of kind: AwardKind * player: PlayerId option * staff: StaffId option * competition: CompetitionId
    | BoardConcern
    | BoardUltimatum
    | Dismissed
    /// A moment of the user's project at his club worth a message of its own.
    | ProjectMoment of moment: Moment
    /// The season's chapter of the user's project closed: how it compares with the day he arrived.
    | SeasonChapter of club: ClubId * season: int
    /// Works on the user's ground are finished: what was built and the seats it has now.
    | StadiumOpened of club: ClubId * work: StadiumWork * seats: int
    /// A decision; the situation that carries the message holds what it is about.
    | Decision
    /// What came of an answer the user gave: the decision, what he chose and when, and how it went.
    | SituationOutcome of kind: SituationKind * choice: SituationChoice * answered: DateTime * result: SituationResult
    /// Something new about the manager himself.
    | Character of note: CharacterNote
    /// A message a save stored as text before messages were typed; it is shown as it was written.
    | Recorded of from: string * subject: string * body: string

type InboxMessage =
    { Id: MessageId
      Date: DateTime
      Content: InboxContent
      Category: InboxMessageCategory
      IsRead: bool
      RequiresAction: bool
      ActionTaken: bool option }

module Inbox =
    let create (date: DateTime) (content: InboxContent) (category: InboxMessageCategory) (requiresAction: bool) =
        { Id = MessageId 0
          Date = date
          Content = content
          Category = category
          IsRead = false
          RequiresAction = requiresAction
          ActionTaken = None }

    let markAsRead (messageId: MessageId) (messages: InboxMessage list) : InboxMessage list =
        messages
        |> List.map (fun m -> if m.Id = messageId then { m with IsRead = true } else m)

    let markAsActionTaken (messageId: MessageId) (messages: InboxMessage list) : InboxMessage list =
        messages
        |> List.map (fun m ->
            if m.Id = messageId then
                { m with ActionTaken = Some true }
            else
                m)

    let unreadCount (messages: InboxMessage list) : int =
        messages |> List.filter (fun m -> not m.IsRead) |> List.length

    let pendingActionCount (messages: InboxMessage list) : int =
        messages
        |> List.filter (fun m -> m.RequiresAction && (m.ActionTaken.IsNone || m.ActionTaken = Some false))
        |> List.length
