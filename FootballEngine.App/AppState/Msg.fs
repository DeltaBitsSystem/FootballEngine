namespace FootballEngine

open FootballEngine

open FootballEngine.Data
open FootballEngine.Domain

open AppTypes
open FootballEngine.Settings
open FootballEngine.World
open FootballEngine.World.WorldRunner
open FootballEngine.Routing
open FootballEngine.LiveMatch
open Fenix.Icons

module AppMsgs =

    /// A generated career ready to open, with the slot kept for it.
    type CareerStart =
        { Game: GameState
          Slot: string
          Data: ResolvedDataSet
          Difficulty: Difficulty }

    type SetupMsg =
        | GoToStep of SetupStep
        | SearchCountries of string
        | ToggleConfederation of string
        | SelectPrimaryCountry of CountryCode
        | SelectLeague of int
        | ToggleSecondaryCountry of CountryCode
        | UpdateManagerName of string
        | SelectManagementStyle of TeamEmphasis
        | SelectClub of string
        | SelectDifficulty of Difficulty
        | OpenLoadGame
        | CloseLoadGame
        | CancelSetup
        | StartNewGame
        | CareerCreated of Result<CareerStart, string>

    type PersistenceMsg =
        | ListSaveSlots
        | SaveSlotsLoaded of requestId: uint64 * Result<SaveSlotInfo list, string>
        | LoadSlot of slot: string
        | SaveCurrent
        | SaveCompleted of requestId: uint64 * slot: string * revision: uint64 * Result<unit, string>

    type SimMsg =
        | ContinueCareer
        | AdvanceToNextEvent
        | CancelAdvance
        | Advance of days: int
        | AdvanceDone of DayResult
        | AdvanceFailed of string
        | AdvanceSeason
        | SeasonAdvanceDone of SeasonResult
        | SimulateUserFixture
        | UserMatchDone of UserMatchResult
        | SimulateAiFixtures
        | AiMatchesDone of DayResult

    type TransferMsg =
        | Load
        | Loaded of players: FootballEngine.World.Supervisors.PlayerSight list * clubNames: Map<PlayerId, string>
        | TabChange of TransferTab
        | Search of string
        | ApplySearch of string
        | FilterChange of TransferFilter
        | SortChange of SortField
        | PlayerSelect of PlayerId
        | PageChange of int
        | MakeOffer of playerId: PlayerId * fee: Money * salary: Money
        | SubmitOffer
        /// Signs a player without a club on the terms the page shows.
        | SignFreeAgent of PlayerId
        | WithdrawOffer of negotiationId: NegotiationId
        | AcceptIncomingOffer of negotiationId: NegotiationId
        | RejectIncomingOffer of negotiationId: NegotiationId
        | ClearNegotiation of negotiationId: NegotiationId
        | CounterOffer of negotiationId: NegotiationId * newFee: Money * newSalary: Money option
        /// New terms for a player whose clause another club is paying.
        | KeepOurPlayer of negotiationId: NegotiationId
        /// The next hours of a window's last day.
        | WaitForNews
        | SelectScoutingPlayer of PlayerId option
        | SelectScoutingScout of StaffId option
        | SetScoutingSearch of string
        | SetScoutingDays of int
        /// Opens the scouting desk with the player already on it.
        | ScoutPlayer of PlayerId
        | CreateScoutingAssignment
        | ToggleShortlist of PlayerId
        | OpenScoutingOffer of PlayerId

    type NotificationMsg =
        | DismissNotification of id: int
        | DismissAll
        | PushNotification of Notification

    type FinanceMsg =
        | SelectOperation of operationId: string option
        | SetLedgerFilter of FinanceLedgerFilter
        | SetLedgerSort of FinanceLedgerSort

    type CalendarMsg =
        | SetView of CalendarView
        | SetDateFilter of CalendarDateFilter
        | SetTeamFilter of CalendarTeamFilter
        | SetCompetitionFilter of CompetitionId option
        | MoveMonth of int
        | SelectFixture of MatchId option

    type NewsMsg = SetNewsFilter of NewsFilter

    type StadiumMsg =
        | ConsiderWork of StadiumWork option
        | OrderWork of StadiumWork

    type AcademyMsg =
        | ChooseSchool of AcademySchool
        | Promote of PlayerId
        /// Letting a boy go cannot be undone, so the page asks once; None takes the question back.
        | ConsiderRelease of PlayerId option
        | Release of PlayerId
        | Lend of PlayerId

    type CareerMsg =
        | AcceptJobOffer of offerId: JobOfferId
        | DeclineJobOffer of offerId: JobOfferId
        /// The national coach's word on a player; None leaves him to his form.
        | NameForCountry of PlayerId * bool option

    type SquadMsg =
        | SetSort of SortField
        | SelectPlayer of PlayerId
        | ClearSelection
        | StartDrag of PlayerId
        | EndDrag
        /// The player signs the terms the squad page shows.
        | RenewContract of PlayerId

    type TacticsMsg =
        | SelectSlot of int option
        | SetFormation of Formation
        | SetPhilosophy of Philosophy
        | SetInstruction of (TacticalInstructions -> TacticalInstructions)
        | DropPlayerInSlot of slotIndex: int * playerId: PlayerId
        | StartDrag of PlayerId
        | EndDrag
        | QuickPick
        | UndoTactics

    type TrainingMsg =
        | SelectPlayer of PlayerId
        | ClearSelection
        | SetPlan of playerId: PlayerId * plan: IndividualPlan
        | SetTeamEmphasis of TeamEmphasis
        | BulkApply of TrainingRule

    type InboxMsg =
        | SelectMessage of messageId: MessageId
        | MarkAsRead of messageId: MessageId
        | MarkActionTaken of messageId: MessageId
        | SetRequiresActionOnly of bool
        | SetUnreadOnly of bool
        | SetCategoryFilter of InboxCategoryFilter
        /// The user's answer to the situation a message carries; the option must be one the situation offers.
        | AnswerSituation of situationId: SituationId * choice: SituationChoice
        | ClearSelection

    type LiveMsg =
        | RuntimePublicationAvailable of runtimeId: MatchRuntimeId
        | SessionConnected of LiveMatchSessionId * FixtureContext * revision: uint64 * LiveMatchSource
        | SemanticReceived of LiveSemanticUpdate
        | CommandSubmitted of LiveMatchCommand
        | CommandAccepted of MatchCommandId * ApplicationPoint
        | CommandApplied of MatchCommandId * revision: uint64 * appliedAt: int<FootballEngine.Core.Match.subtick>
        | CommandRejected of MatchCommandId * CommandRejection
        | RuntimeStatusChanged of LiveMatchStatus
        | SelectManagerWorkspace of MatchDayWorkspace option
        | SelectViewerCamera of FootballEngine.Client.Match3D.ViewerCamera
        | SetReadPlay of bool
        | SetShowFps of bool
        | SetShowPitchControl of bool
        | SetCleanView of bool
        | SelectIntelligenceWorkspace of IntelligenceWorkspace
        | SelectPlayer of PlayerId option
        | SetEvidenceQuery of FootballEngine.Core.Match.ObservationQuery
        | SelectSubstitutionOutgoing of PlayerId option
        | DismissError
        /// Opens a recorded match at the tick: the match is re-simulated silently and the viewer lands there.
        | OpenReplay of MatchId * startAt: int<FootballEngine.Core.Match.subtick>
        /// Moves a recording to the tick: forward through the live worker, backward by reopening it.
        | SeekReplay of int<FootballEngine.Core.Match.subtick>
        | TogglePause
        | ConfirmFinish
        | Close

    type ModEditorMsg =
        | SetTab of ModEditorTypes.ModEditorTab
        | SetSubTab of ModEditorTypes.ModEditorSubTab
        /// The string names the edited field; consecutive edits of one field form one undo step.
        | UpdateManifest of string * (ModManifestDto -> ModManifestDto)
        | SelectCountry of string option
        | SelectEditorClub of int option
        | AddCountry of CountryDataDto
        | UpdateCountry of string * (CountryDataDto -> CountryDataDto)
        | EditCountry of code: string * field: string * (CountryDataDto -> CountryDataDto)
        | RemoveCountry of string
        | AddCup of string * CupEntryDto
        | UpdateCup of string * int * (CupEntryDto -> CupEntryDto)
        | RemoveCup of string * int
        | AddInternationalComp of InternationalCompDto
        | UpdateInternationalComp of int * (InternationalCompDto -> InternationalCompDto)
        | RemoveInternationalComp of int
        | UndoMod
        | RedoMod
        | Validate
        | PublishMod of enable: bool
        | SearchMod of string
        | SearchPlayers of string
        | SetSquadPaste of string
        | ImportSquad of code: string * clubIndex: int
        | RefreshLibrary
        | NewMod
        | ResumeDraft
        | OpenPackage of path: string * asOverride: bool
        | ImportCountry of path: string * countryCode: string
        | CloseDocument

    type SettingsMsg =
        | UpdateGlobal of (GlobalSettings -> GlobalSettings)
        | ChangeDifficulty of Difficulty
        | ResetSettings

    type UpdateMsg =
        | CheckForUpdates of silent: bool
        | CheckCompleted of silent: bool * Result<AppUpdater.UpdateCheckOutcome, string>
        | StartDownload of AppUpdater.ReleaseInfo
        | DownloadFinished of AppUpdater.ReleaseInfo * Result<string, string>
        | ApplyAndRestart of stagedDir: string
        | OpenReleaseUrl of url: string

    type CommandAction =
        | CommandNavigate of Route
        | CommandAdvance
        | CommandSave
        | CommandSetTheme of ThemePreset
        | CommandSetClubPolarity of ThemePolarity
        | CommandSetDensity of UiDensity
        | CommandToggleHighContrast
        | CommandToggleSidebar
        | CommandSetLanguage of string
        | CommandOpenShortcutsHelp

    type CommandPaletteMsg =
        | OpenPalette
        | ClosePalette
        | SetQuery of string
        | MoveSelection of delta: int
        | ExecuteSelected
        | Execute of id: string * action: CommandAction

    type Msg =
        | SetupMsg of SetupMsg
        | PersistenceMsg of PersistenceMsg
        | SimMsg of SimMsg
        | TransferMsg of TransferMsg
        | FinanceMsg of FinanceMsg
        | CalendarMsg of CalendarMsg
        | NewsMsg of NewsMsg
        | CareerMsg of CareerMsg
        | StadiumMsg of StadiumMsg
        | AcademyMsg of AcademyMsg
        | NotificationMsg of NotificationMsg
        | ModEditorMsg of ModEditorMsg
        | SettingsMsg of SettingsMsg
        | UpdateMsg of UpdateMsg
        | StartupReady
        | GameLoaded of requestId: uint64 * slot: string * Result<Db.LoadedCareer, LoadError>
        | Navigate of Route
        | GoBack
        | GoForward
        | CommandPaletteMsg of CommandPaletteMsg
        | ToggleShortcutsHelp
        | ToggleSidebar
        | CycleThemePreset
        | ToggleUiDensity
        | HandleEscape
        | ChangeLeague of CompetitionId
        | NoOp
        | FacesDrawn
        | ReloadMods

        | SquadMsg of SquadMsg
        | TacticsMsg of TacticsMsg
        | TrainingMsg of TrainingMsg
        | InboxMsg of InboxMsg
        | LiveMsg of LiveMsg
