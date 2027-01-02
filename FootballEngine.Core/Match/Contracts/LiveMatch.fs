namespace FootballEngine.LiveMatch

open FootballEngine

open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.Settings

[<Struct>]
type LiveMatchSessionId = LiveMatchSessionId of uint64

[<Struct>]
type MatchCommandId = MatchCommandId of uint64

[<Struct>]
type MatchEventId = MatchEventId of uint64

type LiveSpeed =
    | Normal
    | Fast
    | VeryFast

/// Why the pacing stopped the match for the manager; the strings are already-resolved names, never ids.
type KeyMomentReason =
    | GoalScored of scorerTeamIsUser: bool
    | RedCardShown of playerName: string * userTeam: bool
    | PlayerTiring of playerName: string * condition: int
    | RivalChange of description: string
    /// An autonomous rival coach changed the plan; the shift says what he did so the banner can say it too.
    | RivalShift of ManagerShift
    /// One of the user's defenders keeps being dribbled past.
    | DefenderBeatenOften of playerName: string * times: int
    /// The rival coach answered something he saw; `targetName` is the user's player he goes after, "" when nobody.
    | RivalAnswer of answer: ManagerAnswer * targetName: string

type LiveMatchStatus =
    | Connecting
    | Preparing
    | Live of speed: LiveSpeed
    /// Fast-forwarding through quiet play; status rather than a presentation-only flag so the HUD needs no new channel.
    | Cruising
    /// Re-simulating to a requested moment; the viewer holds its last pose until the seek lands.
    | Seeking
    | Paused
    | KeyMomentStop of KeyMomentReason
    | AwaitingDecision of DecisionPrompt
    | HalfTime
    | Finished
    | Failed of message: string

and DecisionPrompt =
    | InjuryDecision of playerId: FootballEngine.PlayerId
    | DismissalDecision of playerId: FootballEngine.PlayerId
    | SubstitutionRequired of reason: string

type LiveMatchSource =
    | LiveSession
    | RecordedReplay

type MatchPeriod =
    | FirstHalf
    | HalfTimeInterval
    | SecondHalf
    | ExtraTimeFirstHalf
    | ExtraTimeInterval
    | ExtraTimeSecondHalf
    | PenaltyShootout
    | FullTime

type LiveClock =
    {
        Elapsed: int<subtick>
        /// Regulation play-clock seconds from `MatchClock.Tick` (pauses at half-time; never includes half-time ticks).
        PlayClockSeconds: int
        DisplayMinute: int
        StoppageMinute: int option
        Period: MatchPeriod
        /// Kicks scored by each side once a shootout has begun; it stands in for the minute while kicks are taken.
        Shootout: (int * int) option
    }

/// Broadcast scoreboard clock derived strictly from regulation `MatchClock` (never raw simulation ticks/half-time).
/// Making it a distinct type prevents `RenderFrame.TimeSeconds` from ever being displayed on the scoreboard at compile time.
[<Struct>]
type BroadcastClock =
    | Regulation of minutes: int * seconds: int
    | Stoppage of boundaryMinute: int * addedMinutes: int
    | ShootoutClock of homeGoals: int * awayGoals: int

module BroadcastClock =
    let fromLiveClock (clock: LiveClock) : BroadcastClock =
        match clock.Shootout with
        | Some(home, away) -> ShootoutClock(home, away)
        | None ->
            match clock.StoppageMinute with
            | Some added when added > 0 -> Stoppage(clock.DisplayMinute, added)
            | _ ->
                let cappedSeconds =
                    match clock.Period with
                    | HalfTimeInterval -> 45 * 60
                    | FullTime -> max (90 * 60) (min (120 * 60) (clock.DisplayMinute * 60))
                    | _ -> max 0 (min (clock.DisplayMinute * 60 + 59) clock.PlayClockSeconds)

                Regulation(cappedSeconds / 60, cappedSeconds % 60)

    let format (clock: BroadcastClock) : string =
        match clock with
        | Regulation(minutes, seconds) -> sprintf "%02d:%02d" minutes seconds
        | Stoppage(boundary, added) -> sprintf "%d+%d'" boundary added
        | ShootoutClock(home, away) -> sprintf "%d - %d" home away

type ClubMatchIdentity =
    {
        ClubId: ClubId
        Name: string
        ShortName: string
        /// 0xFFRRGGBB, or zero when the club has no authored kit and presentation must choose a fallback.
        PrimaryColor: uint32
        SecondaryColor: uint32
        /// The ground the club has built, drawn the same way at every home match.
        Stadium: FootballEngine.Domain.StadiumPlan
        /// The authored kit; None leaves the viewer to generate one from the club's name.
        Kit: FootballEngine.Domain.ClubKit option
        /// How players born in the club's country look: the crowd takes after them. Presentation only.
        Locals: FootballEngine.Domain.PlayerLook[]
    }

type MatchPlayerIdentity =
    {
        Id: FootballEngine.PlayerId
        Name: string
        IsGoalkeeper: bool
        /// His body and what the viewer draws; presentation only, the match never reads them.
        Physique: FootballEngine.Domain.PlayerPhysique
        Look: FootballEngine.Domain.PlayerLook
    }

type MatchTeamIdentity =
    { Players: MatchPlayerIdentity array
      StarterCount: int
      InitialTactics: TacticsConfig }

type FixtureContext =
    { MatchId: MatchId
      CompetitionId: CompetitionId
      CompetitionName: string
      BroadcastIdentityKey: string
      Home: ClubMatchIdentity
      Away: ClubMatchIdentity
      HomeLineup: MatchTeamIdentity
      AwayLineup: MatchTeamIdentity
      UserClubId: ClubId
      BroadcastIdentity: BroadcastIdentity
      PlayerNames: Map<FootballEngine.PlayerId, string>
      Round: Round option
      Leg: int option
      AggregateScore: (int * int) option
      SubstitutionRules: CompetitionSubstitutionRules
      Environment: MatchEnvironment }

type SubstitutionChange =
    { Outgoing: FootballEngine.PlayerId
      Incoming: FootballEngine.PlayerId }

/// Every managerial command maps to something the engine reads; a button with no engine effect has no payload.
type LiveMatchCommandPayload =
    | ChangeFormation of Formation
    /// Moves one graded dial (0..4) of the manager's plan, leaving the others where they are.
    | SetTacticalDial of instruction: Instruction * level: int
    | SetMarking of Marking
    | SetMovement of Movement
    | SetAttackingRoutine of AttackingRoutine
    | SetDefendingRoutine of DefendingRoutine
    /// An order about one opponent, or None to withdraw it.
    | SetOppositionOrder of rival: FootballEngine.PlayerId * order: OppositionOrder option
    /// Sets every dial a match-situation playbook names in one change.
    | ApplyPlaybook of TacticalPlaybook
    | ConfirmSubstitution of SubstitutionChange
    | SetLiveSpeed of LiveSpeed
    /// Presentation-only: switches highlight pacing (KeyMoments / GoalsOnly / All) live without affecting simulation.
    | SetHighlightFilter of HighlightFilter
    /// Presentation-only: the worker re-simulates unpublished up to the tick and the viewer restarts there.
    /// The match is deterministic, so skipping the wall-clock wait cannot change a sporting outcome.
    | SkipAhead of untilTick: int<subtick>
    /// Presentation-only: the worker stops advancing at the tick until a later hold, so a capture
    /// can step the match frame by frame however long each frame takes to grab.
    | HoldAt of untilTick: int<subtick>
    | PauseMatch
    | ResumeMatch

type LiveMatchCommand =
    { CommandId: MatchCommandId
      SessionId: LiveMatchSessionId
      ExpectedRevision: uint64
      IssuedAt: int<subtick>
      Payload: LiveMatchCommandPayload }

type CommandRejection =
    | StaleRevision of expected: uint64 * actual: uint64
    | InvalidMatchState of LiveMatchStatus
    | IllegalSubstitution of reason: string
    | InvalidTacticalChange of reason: string
    | CommandNotPermitted of reason: string

type ApplicationPoint =
    | Immediate
    | NextCognitionBoundary
    | NextStoppage
    | BeforeNextKickOff

type CommandLifecycle =
    | Queued
    | Accepted of applicationPoint: ApplicationPoint
    | Applied of revision: uint64 * appliedAt: int<subtick>
    | Rejected of CommandRejection

type PendingCommand =
    { Command: LiveMatchCommand
      Lifecycle: CommandLifecycle }

type MatchDayWorkspace =
    | Overview
    | Tactics
    | Players
    | Substitutions

type IntelligenceWorkspace =
    | Commentary
    | Statistics
    | Events
    | Assistant

type MatchDayUiState =
    {
        /// The side panel's workspace; None gives the whole width to the pitch.
        ManagerWorkspace: MatchDayWorkspace option
        IntelligenceWorkspace: IntelligenceWorkspace
        SelectedPlayerId: PlayerId option
        SelectedEventId: MatchEventId option
        EvidenceQuery: ObservationQuery
        /// The player picked to come off while the manager chooses who replaces him.
        SubstitutionOutgoing: PlayerId option
    }

type CommentaryCategory =
    | PlayByPlay
    | Officiating
    | TacticalObservation
    | MatchContext

type CommentaryImportance =
    | Routine
    | Notable
    | Critical

type CommentaryEntry =
    { Id: MatchEventId
      Tick: int<subtick>
      Category: CommentaryCategory
      Importance: CommentaryImportance
      Text: string
      LocalizationKey: string
      Arguments: Map<string, string>
      ActorIds: PlayerId list
      EvidenceEventIds: MatchEventId list }

type LiveMetrics = { Home: TeamStats; Away: TeamStats }

type LivePlayerStatus =
    | OnPitch
    | OnBench
    | SubstitutedOff
    /// Off injured; his place stays open until a substitute replaces him.
    | Injured
    /// Off injured and already replaced.
    | InjuredOff
    | SentOff

/// One player as the manager sees him during the match, read from the engine's own state.
type LivePlayer =
    {
        Id: PlayerId
        Status: LivePlayerStatus
        /// 0..1, the engine's own stamina for the player.
        Condition: float32
        Yellows: int
        /// Whether he has already come on; a substitute who came off cannot return.
        UsedIncoming: bool
        PassesMade: int
        PassesCompleted: int
        Shots: int
        DuelsWon: int
        DuelsLost: int
    }

type LiveSquad =
    { Players: LivePlayer array
      SubstitutionsUsed: int
      Tactics: TacticsConfig }

type LiveSquads = { Home: LiveSquad; Away: LiveSquad }

module LiveSquad =
    let empty (tactics: TacticsConfig) =
        { Players = [||]
          SubstitutionsUsed = 0
          Tactics = tactics }

    /// Bench slots follow the starters, so a starter who came off is never offered again.
    let ofTeam (starterCount: int) (team: TeamWorld) : LiveSquad =
        { Players =
            Array.init team.RosterIds.Length (fun slot ->
                let memory = team.Memory.[slot]
                let id = team.RosterIds.[slot]

                { Id = id
                  Status =
                    match team.Frame.Occupancy.[slot] with
                    | OccupancyKind.Active _ -> OnPitch
                    | OccupancyKind.Sidelined out ->
                        match out.Reason with
                        | PlayerOutReason.Substituted when
                            slot >= starterCount && not (Set.contains id team.Substitution.UsedIncoming)
                            ->
                            OnBench
                        | PlayerOutReason.Substituted -> SubstitutedOff
                        | PlayerOutReason.Injury -> Injured
                        | PlayerOutReason.InjuredReplaced -> InjuredOff
                        | PlayerOutReason.RedCard -> SentOff
                  Condition = team.Frame.Condition.[slot]
                  Yellows = memory.Yellows
                  UsedIncoming = Set.contains id team.Substitution.UsedIncoming
                  PassesMade = memory.PassesMade
                  PassesCompleted = memory.PassesCompleted
                  Shots = memory.ShotsTaken
                  DuelsWon = memory.SuccessfulDuels
                  DuelsLost = memory.FailedDuels })
          SubstitutionsUsed = team.SubsUsed
          Tactics = team.Tactics }

    /// Whether the change is one the engine would accept now; the session validates it again when it arrives.
    let canSubstitute (maxSubstitutions: int) (squad: LiveSquad) (change: SubstitutionChange) =
        let find id =
            squad.Players |> Array.tryFind (fun player -> player.Id = id)

        squad.SubstitutionsUsed < maxSubstitutions
        && match find change.Outgoing, find change.Incoming with
           | Some outgoing, Some incoming ->
               (outgoing.Status = OnPitch || outgoing.Status = Injured)
               && incoming.Status = OnBench
               && not incoming.UsedIncoming
           | _ -> false

/// One attempt on goal. Kept for the whole match, unlike the bounded event window, so the chance timeline never
/// loses an early shot.
type LiveChance =
    { Tick: int<subtick>
      Side: ClubSide
      Shooter: PlayerId
      Xg: float
      Result: ShotResult }

type LiveGoal =
    { Tick: int<subtick>
      Side: ClubSide
      Scorer: PlayerId option }

type LiveMatchState =
    {
        SessionId: LiveMatchSessionId
        Source: LiveMatchSource
        Fixture: FixtureContext
        Revision: uint64
        Status: LiveMatchStatus
        Speed: LiveSpeed
        Clock: LiveClock
        Score: int * int
        Metrics: LiveMetrics
        Squads: LiveSquads
        Events: MatchEvent list
        Evidence: ObservationSnapshot option
        Commentary: CommentaryEntry list
        Chances: LiveChance list
        Goals: LiveGoal list
        /// Built from every event, as `Events` only keeps the latest; the screens read their minutes from it.
        EventClock: ReportClock
        PendingCommands: Map<MatchCommandId, PendingCommand>
        NextCommandId: uint64
        Ui: MatchDayUiState
        Error: string option
    }

type LiveSemanticUpdate =
    { Revision: uint64
      Clock: LiveClock
      Score: int * int
      Metrics: LiveMetrics
      Squads: LiveSquads
      Events: MatchEvent list }

type LiveMatchMsg =
    | SessionConnected of LiveMatchSessionId * FixtureContext * revision: uint64 * LiveMatchSource
    | SemanticReceived of LiveSemanticUpdate
    /// Like `SemanticReceived`, but the events and commentary are rebuilt from these, because a seek jumps the story.
    | SemanticReset of LiveSemanticUpdate
    | CommandSubmitted of LiveMatchCommand
    | CommandAccepted of MatchCommandId * ApplicationPoint
    | CommandApplied of MatchCommandId * revision: uint64 * appliedAt: int<subtick>
    | CommandRejected of MatchCommandId * CommandRejection
    | RuntimeStatusChanged of LiveMatchStatus
    | SelectManagerWorkspace of MatchDayWorkspace option
    | SelectIntelligenceWorkspace of IntelligenceWorkspace
    | SelectPlayer of PlayerId option
    | SetEvidenceQuery of ObservationQuery
    | SelectSubstitutionOutgoing of PlayerId option
    | DismissError

type LiveMatchEffect =
    | SendCommand of LiveMatchCommand
    | ConnectSession of MatchId
    | DisconnectSession of LiveMatchSessionId
    | NoEffect

module LiveMatchState =
    let private zeroStats () : TeamStats =
        { Shots = 0
          OnTarget = 0
          Passes = 0
          PassesCompleted = 0
          Fouls = 0
          Corners = 0
          Offsides = 0
          Touches = 0
          Dribbles = 0
          Interceptions = 0
          Crosses = 0
          XgSum = 0.0 }

    let private initialUi =
        { ManagerWorkspace = Some Overview
          IntelligenceWorkspace = Commentary
          SelectedPlayerId = None
          SelectedEventId = None
          EvidenceQuery =
            { Actor = None
              Action = None
              Event = None
              FromTick = 0<subtick>
              UntilTick = System.Int32.MaxValue * 1<subtick> }
          SubstitutionOutgoing = None }

    let create sessionId fixture revision source =
        { SessionId = sessionId
          Source = source
          Fixture = fixture
          Revision = revision
          Status = Preparing
          Evidence = None
          Speed = Normal
          Clock =
            { Elapsed = 0<subtick>
              PlayClockSeconds = 0
              DisplayMinute = 0
              StoppageMinute = None
              Period = FirstHalf
              Shootout = None }
          Score = (0, 0)
          Metrics =
            { Home = zeroStats ()
              Away = zeroStats () }
          Squads =
            { Home = LiveSquad.empty fixture.HomeLineup.InitialTactics
              Away = LiveSquad.empty fixture.AwayLineup.InitialTactics }
          Events = []
          Commentary = []
          Chances = []
          Goals = []
          EventClock = MatchReport.clockOf []
          PendingCommands = Map.empty
          NextCommandId = 1UL
          Ui = initialUi
          Error = None }

module LiveMatchCommand =
    let idValue (MatchCommandId value) = value

    let applicationPoint payload =
        match payload with
        | SetLiveSpeed _
        | SetHighlightFilter _
        | SkipAhead _
        | HoldAt _
        | PauseMatch
        | ResumeMatch -> Immediate
        | ConfirmSubstitution _ -> NextStoppage
        | _ -> NextCognitionBoundary

    /// The plan after a command, built on the plan the team plays now, so a dial moved after a formation change keeps
    /// both; None when the command does not touch the plan. The runtime applies it and the page previews it.
    let retune payload (plan: TacticsConfig) : TacticsConfig option =
        match payload with
        | ChangeFormation formation ->
            Some
                { plan with
                    Formation = string formation }
        | SetTacticalDial(instruction, level) -> Some(TacticsConfig.withLevel instruction level plan)
        | SetMarking marking -> Some { plan with Marking = marking }
        | SetMovement movement -> Some { plan with Movement = movement }
        | SetAttackingRoutine routine -> Some { plan with SetPieceAttack = routine }
        | SetDefendingRoutine routine -> Some { plan with SetPieceDefence = routine }
        | SetOppositionOrder(rival, order) ->
            Some
                { plan with
                    Opposition = TacticalInstructions.withOrder rival order plan.Opposition }
        | ApplyPlaybook playbook ->
            TacticalPlaybook.values playbook
            |> List.fold (fun plan (instruction, level) -> TacticsConfig.withLevel instruction level plan) plan
            |> Some
        | ConfirmSubstitution _
        | SetLiveSpeed _
        | SetHighlightFilter _
        | SkipAhead _
        | HoldAt _
        | PauseMatch
        | ResumeMatch -> None

module LiveMatchUpdate =
    let private bounded limit values =
        if List.length values <= limit then
            values
        else
            values |> List.skip (List.length values - limit)

    let private updatePending commandId lifecycle state =
        match state.PendingCommands |> Map.tryFind commandId with
        | Some current ->
            { state with
                PendingCommands =
                    state.PendingCommands
                    |> Map.add commandId { current with Lifecycle = lifecycle } }
        | None -> state

    let private eventId event =
        MatchEventId(EventId.value (MatchEvent.id event))

    /// The text is the English fallback; the client renders `LocalizationKey` with `Arguments` in the user's language.
    let private commentaryFor (fixture: FixtureContext) (event: MatchEvent) =
        let playerName (playerId: PlayerId) =
            fixture.PlayerNames |> Map.tryFind playerId |> Option.defaultValue ""

        let id = eventId event
        let one name player = Map.ofList [ name, playerName player ]

        let entry =
            match event.Data with
            | EventData.Goal(_, Some scorer, Some assist, _) ->
                Some(
                    sprintf "%s scores, assisted by %s." (playerName scorer) (playerName assist),
                    PlayByPlay,
                    Critical,
                    [ scorer; assist ],
                    "match.commentary.goal.assisted",
                    Map.ofList [ "player", playerName scorer; "assist", playerName assist ]
                )
            | EventData.Goal(_, Some scorer, None, _) ->
                Some(
                    sprintf "%s scores." (playerName scorer),
                    PlayByPlay,
                    Critical,
                    [ scorer ],
                    "match.commentary.goal",
                    one "player" scorer
                )
            // An unsaved shot on target is the goal, which the Goal event tells.
            | EventData.Shot(_, ShotResult.OnTarget false, _, _, _, _) -> None
            | EventData.Shot(shooter, ShotResult.Blocked, xG, _, _, _) ->
                Some(
                    sprintf "%s has the shot blocked." (playerName shooter),
                    PlayByPlay,
                    Notable,
                    [ shooter ],
                    "match.commentary.shot.blocked",
                    Map.ofList [ "player", playerName shooter; "xg", sprintf "%.2f" xG ]
                )
            | EventData.Shot(shooter, ShotResult.OnTarget true, xG, _, _, _) ->
                Some(
                    sprintf "%s tests the goalkeeper." (playerName shooter),
                    PlayByPlay,
                    Notable,
                    [ shooter ],
                    "match.commentary.shot.saved",
                    Map.ofList [ "player", playerName shooter; "xg", sprintf "%.2f" xG ]
                )
            | EventData.Shot(shooter, _, xG, _, _, _) ->
                Some(
                    sprintf "%s shoots wide." (playerName shooter),
                    PlayByPlay,
                    Notable,
                    [ shooter ],
                    "match.commentary.shot",
                    Map.ofList [ "player", playerName shooter; "xg", sprintf "%.2f" xG ]
                )
            | EventData.Card(player, CardColor.Yellow) ->
                Some(
                    sprintf "%s is booked." (playerName player),
                    Officiating,
                    Notable,
                    [ player ],
                    "match.commentary.yellow",
                    one "player" player
                )
            | EventData.RedCardIssued player ->
                Some(
                    sprintf "%s is sent off." (playerName player),
                    Officiating,
                    Critical,
                    [ player ],
                    "match.commentary.red",
                    one "player" player
                )
            | EventData.Injury(player, _) ->
                Some(
                    sprintf "%s is injured." (playerName player),
                    Officiating,
                    Critical,
                    [ player ],
                    "match.commentary.injury",
                    one "player" player
                )
            | EventData.SubstitutionApplied(outgoing, incoming) ->
                Some(
                    sprintf "%s replaces %s." (playerName incoming) (playerName outgoing),
                    MatchContext,
                    Notable,
                    [ outgoing; incoming ],
                    "match.commentary.substitution",
                    Map.ofList [ "incoming", playerName incoming; "outgoing", playerName outgoing ]
                )
            | EventData.VARDecision VARResult.GoalOverturned ->
                Some(
                    "The goal is overturned after a VAR review.",
                    Officiating,
                    Critical,
                    [],
                    "match.commentary.var.overturned",
                    Map.empty
                )
            | EventData.VARDecision VARResult.GoalStands ->
                Some(
                    "The goal stands after a VAR review.",
                    Officiating,
                    Critical,
                    [],
                    "match.commentary.var.stands",
                    Map.empty
                )
            | EventData.HalfTime ->
                Some("Half-time.", MatchContext, Notable, [], "match.commentary.halftime", Map.empty)
            | EventData.FullTime ->
                Some("Full-time.", MatchContext, Critical, [], "match.commentary.fulltime", Map.empty)
            | EventData.Foul(fouler, _, _, _, _) ->
                Some(
                    sprintf "%s concedes a foul." (playerName fouler),
                    Officiating,
                    Routine,
                    [ fouler ],
                    "match.commentary.foul",
                    one "player" fouler
                )
            | EventData.Offside player ->
                Some(
                    sprintf "%s is caught offside." (playerName player),
                    Officiating,
                    Routine,
                    [ player ],
                    "match.commentary.offside",
                    one "player" player
                )
            | _ -> None

        entry
        |> Option.map (fun (text, category, importance, actors, key, args) ->
            { Id = id
              Tick = event.Tick
              Category = category
              Importance = importance
              Text = text
              LocalizationKey = key
              Arguments = args
              ActorIds = actors
              EvidenceEventIds = [ id ] })

    let private sideOf (fixture: FixtureContext) (player: PlayerId) =
        if fixture.HomeLineup.Players |> Array.exists (fun p -> p.Id = player) then
            Some ClubSide.Home
        elif fixture.AwayLineup.Players |> Array.exists (fun p -> p.Id = player) then
            Some ClubSide.Away
        else
            None

    let private chanceOf (fixture: FixtureContext) (event: MatchEvent) =
        match event.Data with
        | EventData.Shot(shooter, result, xG, _, _, _) ->
            sideOf fixture shooter
            |> Option.map (fun side ->
                { Tick = event.Tick
                  Side = side
                  Shooter = shooter
                  Xg = xG
                  Result = result })
        | _ -> None

    let private goalOf (event: MatchEvent) =
        match event.Data with
        | EventData.Goal(side, scorer, _, _) ->
            Some
                { Tick = event.Tick
                  Side = side
                  Scorer = scorer }
        | _ -> None

    let private applyEvents (fixture: FixtureContext) (events: MatchEvent list) (state: LiveMatchState) =
        let events: MatchEvent list = events |> List.sortBy _.Tick
        let commentary: CommentaryEntry list = events |> List.choose (commentaryFor fixture)

        { state with
            Events = bounded 128 (state.Events @ events)
            Commentary = bounded 96 (state.Commentary @ commentary)
            Chances = state.Chances @ List.choose (chanceOf fixture) events
            Goals = state.Goals @ List.choose goalOf events
            EventClock =
                let added = MatchReport.clockOf events

                { Changes = state.EventClock.Changes @ added.Changes
                  PeriodEnds = state.EventClock.PeriodEnds @ added.PeriodEnds } }

    let private semanticState (current: LiveMatchState) (update: LiveSemanticUpdate) =
        { current with
            Revision = update.Revision
            Status =
                match current.Status with
                | Paused -> Paused
                | KeyMomentStop reason -> KeyMomentStop reason
                | Cruising -> Cruising
                | Seeking -> Seeking
                | HalfTime -> HalfTime
                | Finished -> Finished
                | _ -> Live current.Speed
            Clock = update.Clock
            Score = update.Score
            Metrics = update.Metrics
            Squads = update.Squads
            Error = None }

    let update msg state : LiveMatchState option * LiveMatchEffect =
        match msg, state with
        | SessionConnected(sessionId, _, _, _), Some current when current.SessionId = sessionId ->
            Some current, NoEffect
        | SessionConnected(sessionId, fixture, revision, source), _ ->
            Some(LiveMatchState.create sessionId fixture revision source), NoEffect
        | _, None -> None, NoEffect
        | SemanticReceived update, Some current when update.Revision >= current.Revision ->
            Some(semanticState (applyEvents current.Fixture update.Events current) update), NoEffect
        | SemanticReceived _, Some current -> Some current, NoEffect
        | SemanticReset update, Some current when update.Revision >= current.Revision ->
            let rebuilt =
                applyEvents
                    current.Fixture
                    update.Events
                    { current with
                        Events = []
                        Commentary = []
                        Chances = []
                        Goals = []
                        EventClock = MatchReport.clockOf [] }

            Some(semanticState rebuilt update), NoEffect
        | SemanticReset _, Some current -> Some current, NoEffect
        | CommandSubmitted command, Some current ->
            let pending =
                { Command = command
                  Lifecycle = Queued }

            Some
                { current with
                    PendingCommands = current.PendingCommands |> Map.add command.CommandId pending
                    NextCommandId = max current.NextCommandId (LiveMatchCommand.idValue command.CommandId + 1UL) },
            SendCommand command
        | CommandAccepted(commandId, point), Some current ->
            Some(updatePending commandId (Accepted point) current), NoEffect
        | CommandApplied(commandId, revision, appliedAt), Some current ->
            Some(updatePending commandId (Applied(revision, appliedAt)) { current with Revision = revision }), NoEffect
        | CommandRejected(commandId, rejection), Some current ->
            Some(updatePending commandId (Rejected rejection) current), NoEffect
        | RuntimeStatusChanged status, Some current ->
            Some
                { current with
                    Status = status
                    Speed =
                        match status with
                        | Live speed -> speed
                        | _ -> current.Speed },
            NoEffect
        | SelectManagerWorkspace workspace, Some current ->
            Some
                { current with
                    Ui =
                        { current.Ui with
                            ManagerWorkspace = workspace } },
            NoEffect
        | SelectIntelligenceWorkspace workspace, Some current ->
            Some
                { current with
                    Ui =
                        { current.Ui with
                            IntelligenceWorkspace = workspace } },
            NoEffect
        | SelectPlayer playerId, Some current when playerId = current.Ui.SelectedPlayerId -> Some current, NoEffect
        | SelectPlayer playerId, Some current ->
            Some
                { current with
                    Ui =
                        { current.Ui with
                            SelectedPlayerId = playerId
                            EvidenceQuery =
                                { current.Ui.EvidenceQuery with
                                    Actor = playerId } } },
            NoEffect
        | SetEvidenceQuery query, Some current ->
            let query =
                { query with
                    Actor = current.Ui.SelectedPlayerId }

            if
                query.FromTick < 0<subtick>
                || query.UntilTick < query.FromTick
                || query = current.Ui.EvidenceQuery
            then
                Some current, NoEffect
            else
                Some
                    { current with
                        Ui =
                            { current.Ui with
                                EvidenceQuery = query } },
                NoEffect
        | SelectSubstitutionOutgoing playerId, Some current ->
            Some
                { current with
                    Ui =
                        { current.Ui with
                            SubstitutionOutgoing = playerId } },
            NoEffect
        | DismissError, Some current -> Some { current with Error = None }, NoEffect
