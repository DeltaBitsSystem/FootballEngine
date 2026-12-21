namespace FootballEngine

open System
open System.Collections.Generic
open System.Diagnostics
open System.Text.RegularExpressions

type Locale =
    | Es
    | En

module Locale =
    let defaultValue = Es

    let toCode =
        function
        | Es -> "es"
        | En -> "en"

    let tryParse (value: string) : Locale option =
        match value with
        | value when String.Equals(value, "es", StringComparison.OrdinalIgnoreCase) -> Some Es
        | value when String.Equals(value, "en", StringComparison.OrdinalIgnoreCase) -> Some En
        | _ -> None

type TranslationKey =
    | AppTitle
    | Loading
    | Retry
    | Cancel
    | Close
    | Save
    | Continue
    | ErrorTitle
    | DisabledTitle
    | NoResults
    | ContinueToDate
    | GoToMatch
    | Today
    | Inbox
    | Squad
    | Tactics
    | Training
    | Prepare
    | Play
    | Market
    | Club
    | LastMatch
    | Transfers
    | Scouting
    | Finances
    | Board
    | Calendar
    | News
    | Settings
    | SaveStatusSaving
    | SaveStatusSaved
    | SaveStatusError
    | Back
    | Forward
    | ManualSave
    | SearchPlaceholder
    | NewCareer
    | LoadGame
    | NoSaveSlots
    | ItemsCount
    | MatchStats
    | MatchPossession
    | MatchShots
    | MatchOnTarget
    | MatchPasses
    | MatchBallCarrier
    | MatchFit
    | MatchTired
    | MatchOverview
    | MatchCamera
    | MatchCameraBroadcast
    | MatchCameraTactical
    | MatchCameraBehindGoal
    | MatchCameraTouchline
    | MatchCameraCloseUp
    | ReadPlay
    | ReadPlayHint
    | ReadPatternThirdMan
    | ReadPatternAttractSwitch
    | ReadPatternExploitDepth
    | ReadPatternSecureProgression
    | ReadStagePreparing
    | ReadStageConnected
    | ReadStageExploiting
    | ReadAttackCompleted
    | ReadAttackBroken
    | ReadCounterpress
    | ReadRetreat
    | ReadAssessing
    | ReadReasonLocalAdvantage
    | ReadReasonArrivalTooLate
    | ReadReasonOutnumbered
    | ReadReasonMissingCover
    | ReadReasonDepthThreat
    | ReadReasonTacticalRestraint
    | ReadReasonPressureBroken
    | ReadReasonPressWindowElapsed
    | ReadRecovered
    | ReadPressureBeaten
    | ReadInterception
    | ReadTackleWon
    | ReadPasses
    | ReadPresser
    | ReadCover
    | ReadDefensiveLine
    | MatchModeKeyMoments
    | MatchModeGoalsOnly
    | MatchModeFullMatch
    | TouchlineSubTired
    | TouchlineRivalShift
    | TouchlineQuickTactics
    | MatchPlayers
    | MatchSubstitutions
    | MatchPause
    | MatchResume
    | MatchLeave
    | MatchPostMatch
    | WatchReplay
    | MatchSeeking
    | ReplayPreviousMoment
    | ReplayNextMoment
    | MatchConfirmSubstitution
    | MatchNoEligibleSubstitute
    | JourneyTitle
    | NewsChipPlayer
    | NewsChipSeason
    | NewsMajorChip
    | NewsFilterClub
    | NewsFilterLeague
    | NewsFilterWorld
    | NewsFilterAll
    | NewsSubtitle
    | NewsEmptyTitle
    | NewsEmptySub
    | WorldAroundTitle
    | WorldAroundSeeAll
    | WorldAroundQuiet
    | BoardSubtitle
    | BoardConfidenceTitle
    | BoardFansTitle
    | BoardZoneSafe
    | BoardZoneWarning
    | BoardZoneUltimatum
    | FansBandFurious
    | FansBandRestless
    | FansBandContent
    | FansBandEuphoric
    | BoardObjectiveTitle
    | BoardExpectedFinish
    | BoardPatienceTitle
    | BoardPatienceHigh
    | BoardPatienceMid
    | BoardPatienceLow
    | BoardRecentForm
    | BoardNoResults
    | BoardPressureNews
    | BoardNoPressure
    | ResultLetterWin
    | ResultLetterDraw
    | ResultLetterLoss
    | ObjectiveSurvival
    | ObjectiveMidTable
    | ObjectiveTopHalf
    | ObjectiveTopFour
    | ObjectiveWinLeague
    | ObjectiveDomesticCup
    | ObjectiveContinentalCup
    | ObjectiveChampionsLeague
    | ObjectivePromotion
    | ObjectiveRelegation
    | JobsTitle
    | JobsSubtitle
    | JobsOffersTitle
    | JobsNoOffersTitle
    | JobsNoOffersSub
    | JobsBoardMood
    | JobsTerms
    | JobsExpires
    | JobsNationalSquad
    | JobsAccept
    | JobsDecline
    | JobsCareerTitle
    | JobsReputation
    | CareerHiredEvent
    | CareerDismissedEvent
    | CareerResignedEvent
    | CareerObjectiveMet
    | CareerObjectiveMissed
    | NoClub
    | FormerClub
    | JobAcceptedTitle
    | JobAcceptedBody
    | TransfersTitle
    | TransfersSubtitle
    | InboxTitle
    | TrainingEmphasis
    | TrainingThisWeek
    | TrainingGroupFinishing
    | TrainingGroupCreation
    | TrainingGroupTechnique
    | TrainingGroupDefending
    | TrainingGroupPhysical
    | TrainingGroupMental
    | TrainingGroupGoalkeeping
    | TrainingEmphasisHighPress
    | TrainingEmphasisPossession
    | TrainingEmphasisAttack
    | TrainingEmphasisDefense
    | TrainingEmphasisSetPieces
    | TrainingEmphasisRecovery
    | TrainingEmphasisHighPressHint
    | TrainingEmphasisPossessionHint
    | TrainingEmphasisAttackHint
    | TrainingEmphasisDefenseHint
    | TrainingEmphasisSetPiecesHint
    | TrainingEmphasisRecoveryHint
    | TrainingPlanDevelop
    | TrainingPlanPerform
    | TrainingPlanRest
    | TrainingPlanRehab
    | TrainingPlanDevelopHint
    | TrainingPlanPerformHint
    | TrainingPlanRestHint
    | TrainingTargetSharpness
    | TrainingTargetRecovery
    | TrainingUnitGoalkeepers
    | TrainingUnitDefenders
    | TrainingUnitMidfielders
    | TrainingUnitAttackers
    | TrainingNoFixture
    | TrainingNextFixture
    | TrainingCongested
    | TrainingSquadState
    | TrainingStaffLine
    | TrainingXiFreshness
    | TrainingAge
    | TrainingInjuryRisk
    | TrainingCondition
    | TrainingMax
    | TrainingRehabBanner
    | TrainingRehabResume
    | TrainingTargetArea
    | TrainingPlayerLine
    | TrainingBatteryCondition
    | TrainingBatterySharpness
    | TrainingBatteryPotential
    | TrainingWeeklyPlan
    | TrainingPreviewGrowth
    | TrainingPreviewTarget
    | TrainingPreviewCondition
    | TrainingPreviewInjury
    | TrainingBulkU21
    | TrainingBulkTired
    | TrainingBulkStarters
    | TrainingBulkAll
    | TrainingSelectPlayer
    | TrainingSelectPlayerHint
    | ColValue
    | ColWage
    | ColStatus
    | TransfersBudget
    | FinanceTitle
    | FinanceSubtitle
    | FinanceCash
    | FinanceCashSub
    | FinanceTransfers
    | FinanceTransfersSub
    | FinanceWages
    | FinanceWagesSub
    | FinanceForecast
    | FinanceForecastSub
    | FinanceReservations
    | FinanceObligations
    | FinanceDebt
    | FinanceDividendReserve
    | FinanceDividendHint
    | FinanceLedger
    | FinanceLedgerEmpty
    | LedgerIncome
    | LedgerExpense
    | LedgerCommitment
    | CalendarTitle
    | CalendarSummary
    | FixturePending
    | FixtureNext
    | NoCareerLoaded
    | TacticsFamiliarity
    | TacticsSelection
    | ColPosition
    | ColPlayer
    | ColSuitability
    | ColFitness
    | Substitutes
    | SubstitutesAvailable
    | NoFixtureScheduled
    | TacticsFormation
    | TacticsHowWePlay
    | TacticsPlaybooks
    | TacticsApply
    | TacticsActive
    | InstrMentality
    | InstrDefensiveLine
    | InstrPressingIntensity
    | InstrWidth
    | InstrTempo
    | InstrDirectness
    | Level1
    | Level2
    | Level3
    | Level4
    | Level5
    | InstrPressTriggerZone
    | InstrMentalityDesc
    | InstrDefensiveLineDesc
    | InstrPressingIntensityDesc
    | InstrWidthDesc
    | InstrTempoDesc
    | InstrDirectnessDesc
    | InstrPressTriggerZoneDesc
    | TacticsPhilosophy
    | TacticsMarking
    | TacticsMovement
    | PhilosophyPossession
    | PhilosophyPossessionDesc
    | PhilosophyPressing
    | PhilosophyPressingDesc
    | PhilosophyCounter
    | PhilosophyCounterDesc
    | PhilosophyDirect
    | PhilosophyDirectDesc
    | PhilosophyFortress
    | PhilosophyFortressDesc
    | PhilosophyFluid
    | PhilosophyFluidDesc
    | MarkingZonal
    | MarkingZonalDesc
    | MarkingMixed
    | MarkingMixedDesc
    | MarkingManToMan
    | MarkingManToManDesc
    | MovementFixed
    | MovementFixedDesc
    | MovementFree
    | MovementFreeDesc
    | PlaybookProtectLead
    | PlaybookProtectLeadSummary
    | PlaybookProtectLeadEffects
    | PlaybookProtectLeadCosts
    | PlaybookProtectLeadBasis
    | PlaybookChaseGoal
    | PlaybookChaseGoalSummary
    | PlaybookChaseGoalEffects
    | PlaybookChaseGoalCosts
    | PlaybookChaseGoalBasis
    | PlaybookContainFastAttack
    | PlaybookContainFastAttackSummary
    | PlaybookContainFastAttackEffects
    | PlaybookContainFastAttackCosts
    | PlaybookContainFastAttackBasis
    | PlaybookOpenLowBlock
    | PlaybookOpenLowBlockSummary
    | PlaybookOpenLowBlockEffects
    | PlaybookOpenLowBlockCosts
    | PlaybookOpenLowBlockBasis
    | PlaybookEffects
    | PlaybookCosts
    | PlaybookBasis
    | AttrGroupPhysical
    | AttrGroupMental
    | AttrGroupTechnical
    | AttrGroupGoalkeeping
    | AttrAcceleration
    | AttrPace
    | AttrAgility
    | AttrBalance
    | AttrJumpingReach
    | AttrStamina
    | AttrStrength
    | AttrAggression
    | AttrComposure
    | AttrConcentration
    | AttrVision
    | AttrPositioning
    | AttrBravery
    | AttrWorkRate
    | AttrLeadership
    | AttrFinishing
    | AttrLongShots
    | AttrDribbling
    | AttrBallControl
    | AttrPassing
    | AttrCrossing
    | AttrTackling
    | AttrMarking
    | AttrHeading
    | AttrFreeKick
    | AttrPenalty
    | AttrReflexes
    | AttrHandling
    | AttrKicking
    | AttrOneOnOne
    | AttrAerialReach
    | SquadTitle
    | SquadSummary
    | SortByLine
    | SortBySkill
    | SortByAge
    | SortByValue
    | SortByName
    | LineGoalkeepers
    | LineDefenders
    | LineMidfielders
    | LineAttackers
    | PlayerAgeMorale
    | PlayerCondition
    | PlayerLevel
    | PlayerPotential
    | PlayerMorale
    | PlayerMatchFitness
    | PlayerContract
    | PlayerAge
    | SelectPlayer
    | SelectPlayerHint
    | StatusInjured
    | StatusSuspended
    | HomeLeagues
    | HomeCups
    | HomeInternational
    | StatCash
    | StatCashSub
    | StatPosition
    | StatPositionShort
    | StatForm
    | StatMorale
    | MoraleHigh
    | MoraleOkay
    | MoraleLow
    | CopyNotification
    | ClearAll
    | Notifications
    | NoNotifications
    | UpcomingFixtures
    | NoUpcomingFixtures
    | RecentResults
    | NoResultsYet
    | TableClub
    | TableRecord
    | TablePoints
    | NoStandings
    | LeagueProfileTitle
    | LeagueProfileEmpty
    | LeagueProfileBasis
    | LeagueProfileFielded
    | LeagueProfileDial
    | LeagueProfileRank
    | LeagueProfileManMarking
    | LeagueProfileFreeMovement
    | HomeTag
    | AwayTag
    | MatchdayBadge
    | NextMatchBadge
    | VenueHome
    | VenueAway
    | Versus
    | RivalStudiedTitle
    | RivalStudiedBody
    | RivalUnknownTitle
    | RivalUnknownBody
    | CorridorLeft
    | CorridorCenter
    | CorridorRight
    | StyleShortPassing
    | StyleMixedPassing
    | StyleLongBalls
    | StyleDirect
    | StyleCrosses
    | AdjustTactics
    | InboxImportantTitle
    | InboxSeeAll
    | InboxRoutineHint
    | InboxAllClear
    | InboxOpen
    | InboxLater
    | CategoryDevelopment
    | CategoryTransfer
    | CategoryBoard
    | CategoryMatch
    | CategoryInjury
    | CategoryContract
    | PrepareNextMatch
    | AdvanceNextEvent
    | AdvanceNextEventHint
    | JourneyWorking
    | StopAfterDay
    | LineupReady
    | LineupNeedsAttention
    | ReviewLineup
    | PendingDecisions
    | LineupCount
    | LineupEmpty
    | LineupUnavailable
    | LineupDuplicates
    | CurrentPlan
    | ChangesNextMatch
    | StartPreparedMatch
    | BeforeKickoff
    | PreparationHint
    | NoScheduledFixture
    | ResultRecorded
    | ResultAwaitingConfirmation
    | ConfirmMatchResult
    | OpenLastResult
    | ReturnHome
    | ReviewCalendar
    | ReportComparison
    | ReportPossession
    | ReportShots
    | ReportOnTarget
    | ReportPasses
    | ReportPassAccuracy
    | ReportCrosses
    | ReportTackles
    | ReportInterceptions
    | ReportSaves
    | ReportCorners
    | ReportFouls
    | ReportOffsides
    | ReportYellows
    | ReportReds
    | ReportShotMap
    | ReportShotMapHint
    | ReportLegendGoal
    | ReportLegendSaved
    | ReportLegendMissed
    | ReportLegendBlocked
    | ReportLegendWoodwork
    | ReportHeatMap
    | ReportHeatMapHint
    | ReportTimeline
    | ReportQuiet
    | ReportGoal
    | ReportGoalAssisted
    | ReportOwnGoal
    | ReportBooked
    | ReportSentOff
    | ReportSubstitution
    | ReportPlayer
    | ReportTouches
    | ReportGoals
    | ReportAssists
    | CausesTitle
    | CauseWatch
    | DigestTurningPoint
    | DigestChanceEdge
    | DigestCareerImpact
    | DigestVerdictClinical
    | DigestVerdictDominated
    | DigestVerdictOutplayed
    | DigestVerdictEven
    | DigestLeagueStanding
    | DigestNextFixture
    | DigestNoNextFixture
    | NextMatchFast
    | CauseNone
    | CauseYourTeam
    | CauseTired
    | CauseClinical
    | CauseWasteful
    | CauseWoodwork
    | CauseSetPieces
    | CauseManDown
    | CausePlanChange
    | CauseSubstitute
    | CauseWing
    | CauseGoalsOne
    | CauseGoalsMany
    | CauseShotsOne
    | CauseShotsMany
    | CauseAssistsOne
    | CauseAssistsMany
    | ShiftChaseGame
    | ShiftAllOut
    | ShiftProtectLead
    | ShiftWeatherStorm
    | ShiftTakeInitiative
    | ShiftBackToPlan
    | ShiftRedCardReshape
    | MarkReviewed
    | MarkReviewedHint
    | InboxAll
    | InboxDecisions
    | InboxUnread
    | NoMessagesInFilter
    | ClearFilters
    | InboxCategorySituation
    | SituationWageSubject
    | SituationWageBody
    | SituationLeaveSubject
    | SituationLeaveBody
    | SituationTipSubject
    | SituationTipBody
    | SituationBoardSubject
    | SituationBoardBody
    | SituationYouthSubject
    | SituationYouthBody
    | SituationPlayingTimeSubject
    | SituationPlayingTimeBody
    | ChoicePromisePlayingTime
    | ChoiceExplainSquadRole
    | ChoiceOfferLoanOrSale
    | MoraleHistoryTitle
    | MoraleHistoryEmpty
    | ActivePromiseTitle
    | ActivePromiseWage
    | ActivePromiseMinutes
    | MoraleCauseMatchWin
    | MoraleCauseMatchDraw
    | MoraleCauseMatchLoss
    | MoraleCauseDerbyWin
    | MoraleCauseDerbyLoss
    | MoraleCauseScoredGoal
    | MoraleCauseUnrestMinutes
    | MoraleCauseUnrestInterest
    | MoraleCauseUnrestContract
    | MoraleCausePromiseKept
    | MoraleCausePromiseBroken
    | MoraleCauseWageRaised
    | MoraleCauseWageRefused
    | MoraleCauseLeaveGranted
    | MoraleCauseLeaveRefused
    | MoraleCausePromoted
    | MoraleCausePlayingTimePromised
    | MoraleCauseSquadRoleExplained
    | MoraleCauseSignedForClub
    | MoraleCauseLoanMove
    | MoraleCauseNewSeason
    | MoraleCauseTransferBlocked
    | ClubPulseTitle
    | ClubPulseOpenDecisions
    | ClubPulseActivePromises
    | ClubPulseIncomingBids
    | ClubPulseUnhappyPlayers
    | ClubPulseMarketMoves
    | ClubPulseOpenDecisionsOne
    | ClubPulseActivePromisesOne
    | ClubPulseIncomingBidsOne
    | ClubPulseUnhappyPlayersOne
    | ClubPulseMarketMovesOne
    | ClubPulseQuiet
    | ChoiceRaiseSalary
    | ChoicePromiseNextSummer
    | ChoiceRefuseDemand
    | ChoiceGrantLeave
    | ChoiceRefuseLeave
    | ChoiceAcceptTip
    | ChoiceDeclineTip
    | ChoiceAcceptBoardTerms
    | ChoiceKeepObjective
    | ChoicePromoteNow
    | ChoiceKeepInAcademy
    | ChoiceLetGo
    | ReviewArea
    | AdvanceAttention
    | DraftNotSaved
    | SelectLineupSlot
    | ChooseForSlot
    | PlayerChoice
    | UndoLineup
    | SuggestLineup
    | SaveAfterMatch
    | TransferMarket
    | LeaveMatchWarning
    | LeaveMatch
    | KeepPlaying
    | MatchEvidence
    | MatchChangeQueued
    | MatchChangeAccepted
    | MatchChangeApplied
    | MatchChangeRejected
    | MatchChangeHint
    | MatchStatusConnecting
    | MatchStatusPreparing
    | MatchStatusLive
    | MatchStatusFastForward
    | MatchStatusPaused
    | MatchStatusDecision
    | MatchStatusHalfTime
    | MatchStatusFullTime
    | MatchStatusFailed
    | MatchKeyMoment
    | MatchKeyOurGoal
    | MatchKeyRivalGoal
    | MatchKeyOurRed
    | MatchKeyRivalRed
    | MatchKeyTiring
    | MatchKeyRivalApproach
    | MatchKeyRivalSub
    | MatchShiftChaseGame
    | MatchShiftAllOut
    | MatchShiftProtectLead
    | MatchShiftWeatherStorm
    | MatchShiftTakeInitiative
    | MatchShiftBackToPlan
    | MatchShiftRedCardReshape
    | MatchCommentary
    | MatchCommentaryEmpty
    | MatchCorners
    | MatchFouls
    | MatchOffsides
    | MatchExpectedGoals
    | MatchPassAccuracy
    | MatchQuickPlans
    | MatchChanceFlow
    | FormationDiamond
    | FormationFlat
    | MatchTacticsHint
    | MatchSubsUsed
    | MatchSubOff
    | MatchSubOn
    | MatchSubPickOff
    | MatchSubPickOn
    | MatchSubWaiting
    | MatchSubLimit
    | MatchSubCancel
    | MatchPlayerOnBench
    | MatchPlayerSubbedOff
    | MatchPlayerInjured
    | MatchPlayerSentOff
    | MatchPlayerLine
    | MatchEnergy
    | MatchYourTeam
    | MatchRivalTeam
    | MatchCouldNotStart
    | MatchPreparingTitle
    | MatchConnectingDetail
    | MatchRejectStale
    | MatchRejectState
    | MatchRejectSubstitution
    | MatchRejectTactics
    | MatchRejectEngine
    | MatchCommGoalAssisted
    | MatchCommGoal
    | MatchCommShotSaved
    | MatchCommShot
    | MatchCommShotBlocked
    | MatchCommYellow
    | MatchCommRed
    | MatchCommInjury
    | MatchCommSubstitution
    | MatchCommVarOverturned
    | MatchCommVarStands
    | MatchCommHalfTime
    | MatchCommFullTime
    | MatchCommFoul
    | MatchCommOffside
    | OwnGoalBy
    | MatchNotPlayedYet
    | MatchPauseOnLeave
    | MatchSessionHint
    | AdvanceFailed
    // Settings page
    | SettingsAppearance
    | SettingsMatch
    | SettingsSimulation
    | SettingsCareer
    | SettingsData
    | SettingsScouting
    | SettingsAdvanced
    | SettingsAll
    | SettingsOn
    | SettingsOff
    | SettingsResetThisSection
    | SettingsAccentColor
    | SettingsHexLikeE2B448UsedOnButtons
    | SettingsDensity
    | SettingsComfortableLeavesRoomCompactTightensLists
    | SettingsFontScale
    | Settings07xTo15xGlobal
    | SettingsLanguage
    | SettingsEspaOlEnglishFullTranslationIs
    | SettingsAnimations
    | SettingsTurnsOnTransitionsTurningThemOff
    | SettingsHighContrast
    | SettingsStrongerBordersAndTextForWCAG
    | SettingsPitchPalette
    | SettingsGrassColorSchemeInTheTactical
    | SettingsKeyMomentsRecommended
    | SettingsGoalsOnly
    | SettingsFullMatch
    | SettingsPlaybackSpeed
    | Settings5To60TicksPerSecond
    | SettingsStartsWhenTheViewerOpensHandy
    | SettingsMatchPacing
    | SettingsTheMatchFastForwardsAndStops
    | Settings3DQuality
    | SettingsLowMediumHighUltraAppliesWhen
    | Settings1To100MsEngineInterval
    | SettingsShowXG
    | SettingsShowsExpectedGoalsOverTheScoreboard
    | SettingsShowPossession
    | SettingsPossessionBarPerTeamInThe
    | SettingsShowOverlays
    | SettingsTacticalLayersAndArrowsTurnOff
    | SettingsSound
    | SettingsWhistleAndCrowdEffectsNeedsAudio
    | SettingsPauseOnGoal
    | SettingsStopsPlaybackWhenAGoalIs
    | SettingsPauseOnRedCard
    | SettingsStopsOnARedCardSo
    | SettingsDaysBetweenAutosaves
    | Settings1To30HowManyWorld
    | SettingsNewsFrequency
    | SettingsLowNormalHighControlsHowNoisy
    | SettingsGroupInbox
    | SettingsGroupsMessagesByTopicToAvoid
    | SettingsTutorial
    | SettingsShowsContextualHintsUntilYouKnow
    | SettingsClassic
    | SettingsRealistic
    | SettingsArcade
    | SettingsCustom
    | SettingsDifficultyPreset
    | SettingsClSicoDefaultsRealistaLowersShot
    | SettingsRefereeStrictness
    | Settings0LenientTo3StrictScales
    | SettingsInjuryFrequency
    | Settings0NeverTo3FrequentMultiplies
    | SettingsFatigueFactor
    | Settings0NoFatigueTo3Extreme
    | SettingsWeatherOn
    | SettingsTurnsOnWindAndRainAffects
    | SettingsHomeAdvantage
    | Settings0NoneTo2DoubledScales
    | SettingsSprintSpeedBalance
    | Settings611MSEditsMovement
    | SettingsThePresetControlsTheseValuesSwitch
    | SettingsEffectiveBalanceReadOnly
    | SettingsAINoise
    | Settings0ExactTo1FullyBiased
    | SettingsMemoryHalfLife
    | Settings130DaysHalfLifeOf
    | SettingsMinimumConfidence
    | Settings01ThresholdBelowItNothing
    | SettingsUnlockEngineEditor
    | SettingsOpensTheRawBalanceConfigEditorFor
    | SettingsShowDebug
    | SettingsOverlaysIDsAndTicksUsefulFor
    | SettingsLogLevel
    | SettingsSilentNormalVerboseControlsLogLevelAnd
    | SettingsTurnOnToEditTheEngine
    | SettingsEngineEditorUnlockedChangesAffectThe
    | SettingsBalanceConfigValidationErrors
    | Settings020MS981
    | SettingsAirDragAtHighSpeedAbout
    | Settings01BounceAbove1Creates
    | Settings512MSTopSpeed
    | Settings0510MS4
    | Settings0151Default0
    | Settings01BasePassQuality0
    | Settings05MaxGoalDeficitFor
    | Settings01DirectiveHysteresis008
    | Settings01YellowCardChanceFor
    | Settings01RedCardChanceFor
    | Settings01HomeCardBias0
    | SettingsBallPhysicsAndShooting
    | SettingsMovementSpeedAndAcceleration
    | SettingsActionsDecisionsAndFouls
    | SettingsTeamUrgencyAndHysteresis
    | SettingsRefereeCardsAndHomeBias
    | SettingsRestoreDefaultBalance
    | SettingsPasteExportedJSONHereToImport
    | SettingsExport
    | SettingsImport
    | SettingsExportCopiesJSONToTheClipboard
    | SettingsActive
    | SettingsInactive
    | SettingsReloadMods
    | SettingsOpenModsFolder
    | SettingsModsFolder
    | SettingsLoadErrors
    | SettingsNoModsConfiguredAddFoldersIn
    | SettingsDataAndMods
    | SettingsUnsavedChanges
    | SettingsSynced
    | SettingsSearchSettingsEGThemeSound
    | SettingsGlobalCareer
    | SettingsReset
    | SettingsUndo
    | SettingsRedo
    | SettingsCategories
    | SettingsMatchViewer
    | SettingsTheseValuesFeedScoutConfigMemoryHalfLifeDaysMinConfidenceToReport
    | SettingsAccent
    | SettingsFont
    | SettingsPlayback
    | SettingsAutosave
    | SettingsNews
    | SettingsReferee
    | SettingsInjuries
    | SettingsFatigue
    | SettingsWeather
    | SettingsHomeAdv
    | SettingsOverrideOn
    | SettingsNoOverride
    | SettingsMinConfidence
    | SettingsActiveMods
    | SettingsModOrder
    | SettingsLiveSwatch
    | SettingsChangesVsDefault
    | SettingsNoChangesEverythingAtDefaultValues
    | SettingsValidation
    | SettingsQuickActions
    | SettingsSaveNow
    | SettingsRestoreAll
    | SettingsPreview
    | SettingsModRowDescription
    | SettingsActiveModsCount
    // Transfers page
    | TransferTabWatchlist
    | TransferTabIncoming
    | TransferTabOutgoing
    | TransferTabHistory
    | TransferColPos
    | TransferColCa
    | TransferColCaPa
    | TransferColFee
    | TransferSearchPlaceholder
    | TransferFilterAll
    | TransferFilterGk
    | TransferFilterDef
    | TransferFilterMid
    | TransferFilterAtt
    | TransferNoPlayersTitle
    | TransferNoPlayersSub
    | TransferNoSelectionTitle
    | TransferNoSelectionSub
    | TransferPlayerNotFoundTitle
    | TransferWatchlistEmptyTitle
    | TransferWatchlistEmptySub
    | TransferNoIncomingTitle
    | TransferNoIncomingSub
    | TransferNoOutgoingTitle
    | TransferNoOutgoingSub
    | TransferNoHistoryTitle
    | TransferNoHistorySub
    | TransferUnknown
    | TransferOnWatchlist
    | TransferAddWatchlist
    | TransferMakeOffer
    | TransferNegotiationTitle
    | TransferOfferedFee
    | TransferMarketValue
    | TransferCapacity
    | TransferInsufficientBudget
    | TransferWaitingClub
    | TransferWithdraw
    | TransferGiveUp
    | TransferCounterOffer
    | TransferCounterMade
    | TransferYourFee
    | TransferCounter
    | TransferReject
    | TransferAcceptCounter
    | TransferWaitingPlayer
    | TransferFeeLabel
    | TransferSalary
    | TransferPlayerCurrentSalary
    | TransferSalaryOffered
    | TransferAbandon
    | TransferImproveSalary
    | TransferAgreed
    | TransferContract
    | TransferYears
    | TransferCollapsed
    | TransferDismiss
    | TransferPreparing
    | TransferAwaitingReply
    | TransferStatusWaitingPlayer
    | TransferStatusAgreed
    | TransferStatusCounter
    | TransferStatusApproaching
    | TransferStatusWaitingClub
    | TransferStatusRejectedClub
    | TransferStatusRejectedPlayer
    | TransferStatusCollapsed
    | TransferAccept
    | TransferFrom
    | TransferSeason
    | TransferReviewTitle
    | TransferReviewSub
    | TransferSendOffer
    // Home page
    | HomeCoachReading
    | HomeCoachRecord
    | HomeCoachPlan
    | HomeCoachFirstMeeting
    | HomeCoachRecordLine
    | HomeStatPlayed
    | HomeStatPositionSub
    | HomeStatFormRecord
    | HomeTableGoalDiff
    | HomeDismissNotification
    // Tactics page
    | TacticsAdviceWeak
    | TacticsAdviceTry
    | TacticsPickHint
    // Inbox, Squad and Scouting pages
    | InboxUnreadCount
    | InboxSelectMessage
    | InboxSelectMessageHint
    | ScoutingNewAssignment
    | ScoutingNewAssignmentHint
    | ScoutingNoScout
    | ScoutingNoScoutHint
    | ScoutingCostPlaceholder
    | ScoutingDaysPlaceholder
    | ScoutingCreateAssignment
    | ScoutingFreeAgent
    | ScoutingShortlist
    | ScoutingShortlistEmpty
    | ScoutingShortlistEmptyHint
    | ScoutingConfidence
    | ScoutingNoReport
    | ScoutingMakeOffer
    | ScoutingRemove
    | ScoutingAssignmentsTitle
    | ScoutingNoAssignments
    | ScoutingNoAssignmentsHint
    | ScoutingTargetUnavailable
    | ScoutingScoutUnavailable
    | ScoutingAssignmentLine
    | ScoutingNoReportYet
    | ScoutingRanges
    | ScoutingMarketWage
    | ScoutingEvidenceFormRising
    | ScoutingEvidenceFormFalling
    | ScoutingEvidenceFormSteady
    | ScoutingEvidenceAgeYoung
    | ScoutingEvidenceAgePrime
    | ScoutingEvidenceAgeVeteran
    | ScoutingEvidenceFitOn
    | ScoutingEvidenceFitOff
    | ScoutingEvidenceAcademyAbove
    | ScoutingEvidenceAcademyBelow
    // ModEditor page
    | ModEditorAddCompetition
    | ModEditorAddCup
    | ModEditorAddDivision
    | ModEditorAddToSquad
    | ModEditorAdvancedOptions
    | ModEditorAge
    | ModEditorAuthor
    | ModEditorAuthorPlaceholder
    | ModEditorAutomatic
    | ModEditorBaseCopyDetail
    | ModEditorBaseCopyMany
    | ModEditorBaseCopyOne
    | ModEditorBaseCopyTip
    | ModEditorBaseCopyTitle
    | ModEditorBaseCopyVerb
    | ModEditorChecking
    | ModEditorClubMany
    | ModEditorClubOne
    | ModEditorClubs
    | ModEditorClubsHeader
    | ModEditorCode
    | ModEditorCodeFixedHelp
    | ModEditorCodeHelp
    | ModEditorCompetitionMany
    | ModEditorCompetitionOne
    | ModEditorConfederation
    | ModEditorContent
    | ModEditorCopyOf
    | ModEditorCountries
    | ModEditorCountry
    | ModEditorCountryMany
    | ModEditorCountryOne
    | ModEditorCup
    | ModEditorCupMany
    | ModEditorCupOne
    | ModEditorCups
    | ModEditorCupsHelp
    | ModEditorDefaultCompName
    | ModEditorDefaultCupName
    | ModEditorDefending
    | ModEditorDefinedPlayerMany
    | ModEditorDefinedPlayerOne
    | ModEditorDefinedPlayers
    | ModEditorDeleteClub
    | ModEditorDescription
    | ModEditorDetailsComplete
    | ModEditorDetailsIntro
    | ModEditorDetailsMissing
    | ModEditorDetailsMissingHelp
    | ModEditorDivision
    | ModEditorDivisionMany
    | ModEditorDivisionName
    | ModEditorDivisionOne
    | ModEditorDrawPoints
    | ModEditorEditVerb
    | ModEditorExtraDependencies
    | ModEditorExtraDependenciesHelp
    | ModEditorFirstNames
    | ModEditorFoot
    | ModEditorFootAuto
    | ModEditorFootBoth
    | ModEditorFootLeft
    | ModEditorFootRight
    | ModEditorFootballCulture
    | ModEditorFootballCultureHelp
    | ModEditorFormat
    | ModEditorFormatHelp
    | ModEditorFullName
    | ModEditorGo
    | ModEditorIdentity
    | ModEditorIdentityHelp
    | ModEditorIfLevel
    | ModEditorImportLabel
    | ModEditorImportPlaceholder
    | ModEditorInternational
    | ModEditorInternationalHelp
    | ModEditorInternationalTitle
    | ModEditorIssueMany
    | ModEditorIssueOne
    | ModEditorIssuesHelp
    | ModEditorKit
    | ModEditorKitAutoHelp
    | ModEditorLastNames
    | ModEditorLeague
    | ModEditorLeagues
    | ModEditorLegSingle
    | ModEditorLegTwo
    | ModEditorLevel
    | ModEditorLibrary
    | ModEditorLineAttack
    | ModEditorLineDefence
    | ModEditorLineGoalkeeper
    | ModEditorLineMidfield
    | ModEditorLoadPriority
    | ModEditorLoadPriorityHelp
    | ModEditorLoadsClean
    | ModEditorLoadsCleanHelp
    | ModEditorMainColour
    | ModEditorMainMenu
    | ModEditorModDetails
    | ModEditorName
    | ModEditorNameHeader
    | ModEditorNames
    | ModEditorNamesHelp
    | ModEditorNat
    | ModEditorNewClub
    | ModEditorNewClubIn
    | ModEditorNewCountry
    | ModEditorNewPlayer
    | ModEditorNewWorldDescription
    | ModEditorNewWorldTitle
    | ModEditorNoClubsHint
    | ModEditorNoCountries
    | ModEditorNoModsYet
    | ModEditorNone
    | ModEditorPace
    | ModEditorPackageId
    | ModEditorPackageIdHelp
    | ModEditorPasteHelp
    | ModEditorPastePlaceholder
    | ModEditorPasteReport
    | ModEditorPasteSquad
    | ModEditorPattern
    | ModEditorPatternHalves
    | ModEditorPatternHoops
    | ModEditorPatternPlain
    | ModEditorPatternSash
    | ModEditorPatternStripes
    | ModEditorPhysique
    | ModEditorPickClub
    | ModEditorPickClubHelp
    | ModEditorPickCountry
    | ModEditorPickCountryHelp
    | ModEditorPlayer
    | ModEditorPlayerMany
    | ModEditorPlayerOne
    | ModEditorPos
    | ModEditorPotential
    | ModEditorPublish
    | ModEditorPublishAndPlay
    | ModEditorPublishAndPlayHelp
    | ModEditorPublishIntro
    | ModEditorPublishOnly
    | ModEditorPublishedDisabled
    | ModEditorPublishedEnabled
    | ModEditorPyramidHelp
    | ModEditorRating
    | ModEditorRedo
    | ModEditorRemove
    | ModEditorRemoveCountry
    | ModEditorRemoveCountryNew
    | ModEditorRemoveCountryOverride
    | ModEditorRemoveCountryTitle
    | ModEditorRemoveCup
    | ModEditorRemoveLeague
    | ModEditorRemovePlayer
    | ModEditorReputation
    | ModEditorReputationAuto
    | ModEditorReputationManual
    | ModEditorResumeDescription
    | ModEditorResumeTitle
    | ModEditorSearchClub
    | ModEditorSearchPlayer
    | ModEditorSecondColour
    | ModEditorSquad
    | ModEditorSquadDefined
    | ModEditorStatusDraft
    | ModEditorStatusNoChanges
    | ModEditorStatusPublishFailed
    | ModEditorStatusPublished
    | ModEditorSummaryClubs
    | ModEditorSummaryCompetitions
    | ModEditorSummaryCountries
    | ModEditorSummaryCups
    | ModEditorSummaryPlayers
    | ModEditorTechnique
    | ModEditorTieAwayGoals
    | ModEditorTieExtraTime
    | ModEditorTiePenalties
    | ModEditorTieReplay
    | ModEditorTierContinental
    | ModEditorTierEstablished
    | ModEditorTierGiant
    | ModEditorTierModest
    | ModEditorTierNational
    | ModEditorTies
    | ModEditorTournaments
    | ModEditorUndo
    | ModEditorUntitledMod
    | ModEditorVersion
    | ModEditorVersionHelp
    | ModEditorWinPoints
    | ModEditorWorkshopIntro
    | ModEditorWorkshopTitle
    | ModEditorWorldPlaceholder
    | ModEditorYourModsDetail
    | ModEditorYourModsTitle
    // News, Board, Calendar, Finances, Jobs and Setup pages
    | CalendarViewMonth
    | CalendarViewAgenda
    | CalendarDatePast
    | CalendarDateFuture
    | CalendarDateAll
    | CalendarTeam
    | CalendarMyTeam
    | CalendarAllTeams
    | CalendarCompetition
    | CalendarAllCompetitions
    | CalendarPreviousMonth
    | CalendarNextMonth
    | CalendarNoFixtures
    | CalendarNoFixturesSub
    | CalendarMore
    | FinanceFilterAll
    | FinanceSortNewest
    | FinanceSortOldest
    | FinanceSortLargest
    | FinanceSortSmallest
    | FinanceShowObligations
    | FinanceObligationsTitle
    | FinanceNoObligations
    | FinanceDue
    | FinanceOperationDetail
    | FinancePostingDebit
    | FinancePostingCredit
    | FinanceAccountCash
    | FinanceAccountTransfers
    | FinanceAccountWages
    | FinanceAccountPayables
    | FinanceCounterparty
    | ObligationCommitted
    | ObligationAccrued
    | ObligationOverdue
    | JobsLeaguePlace
    | SetupEyebrow
    | SetupStepStart
    | SetupStartTitle
    | SetupStartSub
    | SetupWorldNotReady
    | SetupNewCareerSub
    | SetupLoadGameSub
    | SetupLoadTitle
    | SetupLoadSub
    | SetupModEditor
    | SetupModEditorSub
    | SetupStepCountry
    | SetupStepManager
    | SetupStepClub
    | SetupStepOptions
    | SetupStepSummary
    | SetupStepLoad
    | SetupCountryTitle
    | SetupCountrySub
    | SetupCountrySearch
    | SetupNoCountryMatch
    | SetupNoCountryMatchSub
    | SetupConfederationSummary
    | SetupClubCount
    | SetupPrimaryLeague
    | SetupSimulated
    | SetupNotActive
    | SetupSetMain
    | SetupMainChosen
    | SetupAddSimulated
    | SetupRemoveSimulated
    | SetupLeagueHeading
    | SetupPickCountryFirst
    | SetupPickLeagueFirst
    | SetupUnrated
    | SetupClubTitle
    | SetupClubSub
    | SetupManagerTitle
    | SetupManagerSub
    | SetupManagerName
    | SetupManagementStyle
    | SetupStyleHighPress
    | SetupStylePossession
    | SetupStyleAttack
    | SetupStyleDefense
    | SetupStyleSetPieces
    | SetupStyleRecovery
    | SetupOptionsTitle
    | SetupOptionsSub
    | SetupDifficulty
    | SetupDifficultyDefault
    | SetupDifficultyClassic
    | SetupDifficultyRealistic
    | SetupDifficultyArcade
    | SetupDifficultyCustom
    | SetupDataRules
    | SetupDataFacts
    | SetupDataReadOnly
    | SetupSummaryTitle
    | SetupSummarySub
    | SetupSummaryCountry
    | SetupSummaryLeague
    | SetupSummaryManager
    | SetupSummaryStyle
    | SetupSummaryClub
    | SetupNotSelected
    | SetupDefault
    | SetupManagerDetails
    | SetupChooseClub
    | SetupOptionalSettings
    | SetupReviewCareer
    | SetupCreateCareer
    | SetupRetry
    | SetupBackToMenu
    | SetupReadingSlots
    | SetupLoadingSlot
    | SetupLoadFailed
    | SetupSavedCareers
    | SetupNoSlotsHint
    | SetupUnknownManager
    | SetupUnknownClub
    | SetupNoGameDate
    | SetupCompatible
    | SetupIncompatible
    | SetupCorrupt
    | SetupErrMissing
    | SetupErrIncompatible
    | SetupErrCorrupt
    // MatchView page
    | MatchGoalkeeperTag
    | MatchVersus
    | MatchLoading
    | MatchChanceLine
    | MatchEvidenceTitle
    | EvidenceAllPlayers
    | EvidenceAllActions
    | EvidenceAllEvents
    | EvidenceActionLabel
    | EvidenceEventLabel
    | EvidenceFromTick
    | EvidenceUntilTick
    | EvidenceReset
    | EvidenceCaptureSelected
    | EvidenceStopCapture
    | EvidenceExport
    | EvidenceSelectFirst
    | EvidenceCaptureStarted
    | EvidenceCaptureStartedBody
    | EvidenceCaptureUnavailable
    | EvidenceCaptureStopped
    | EvidenceCaptureStoppedBody
    | EvidenceExportUnavailable
    | EvidenceExported
    | EvidenceExportFailed
    | EvidenceWaiting
    | EvidenceOutsideWindow
    | EvidenceBecause
    | EvidenceCounts
    | EvidenceMatches
    | EvidenceUnlinked
    | EvidenceDisclaimer
    | EvidenceNoRetained
    | EvidenceRecordTitle
    // Match start
    | MatchFixtureNotPendingToday

type TranslationCatalog =
    { Es: Map<TranslationKey, string>
      En: Map<TranslationKey, string> }

module Localization =
    let private entries: (TranslationKey * string * string) list =
        [ TranslationKey.AppTitle, "Football Engine", "Football Engine"
          TranslationKey.Loading, "Cargando...", "Loading..."
          TranslationKey.Retry, "Reintentar", "Retry"
          TranslationKey.Cancel, "Cancelar", "Cancel"
          TranslationKey.Close, "Cerrar", "Close"
          TranslationKey.Save, "Guardar", "Save"
          TranslationKey.Continue, "Continuar", "Continue"
          TranslationKey.ErrorTitle, "No se pudo completar la accion", "The action could not be completed"
          TranslationKey.DisabledTitle, "Accion no disponible", "Action unavailable"
          TranslationKey.NoResults, "No hay resultados", "No results"
          TranslationKey.ContinueToDate, "Continuar al {date}", "Continue to {date}"
          TranslationKey.GoToMatch, "Ir al partido", "Go to match"
          TranslationKey.Today, "Hoy", "Today"
          TranslationKey.Inbox, "Bandeja", "Inbox"
          TranslationKey.Squad, "Plantel", "Squad"
          TranslationKey.Tactics, "Táctica", "Tactics"
          TranslationKey.Training, "Entrenamiento", "Training"
          TranslationKey.Prepare, "Preparar", "Prepare"
          TranslationKey.Play, "Jugar", "Play"
          TranslationKey.Market, "Mercado", "Market"
          TranslationKey.Club, "Club", "Club"
          TranslationKey.LastMatch, "Último partido", "Last match"
          TranslationKey.Transfers, "Fichajes", "Transfers"
          TranslationKey.Scouting, "Scouting", "Scouting"
          TranslationKey.Finances, "Finanzas", "Finances"
          TranslationKey.Board, "Directiva", "Board"
          TranslationKey.Calendar, "Calendario", "Calendar"
          TranslationKey.News, "Noticias", "News"
          TranslationKey.Settings, "Ajustes", "Settings"
          TranslationKey.SaveStatusSaving, "Guardando", "Saving"
          TranslationKey.SaveStatusSaved, "Guardado", "Saved"
          TranslationKey.SaveStatusError, "Error de guardado", "Save error"
          TranslationKey.Back, "Atrás", "Back"
          TranslationKey.Forward, "Adelante", "Forward"
          TranslationKey.ManualSave, "Guardar", "Save"
          TranslationKey.SearchPlaceholder, "Buscar jugadores, clubes o mensajes", "Search players, clubs or messages"
          TranslationKey.NewCareer, "Nueva carrera", "New career"
          TranslationKey.LoadGame, "Cargar partida", "Load game"
          TranslationKey.NoSaveSlots, "No hay partidas guardadas", "No saved careers"
          TranslationKey.ItemsCount, "{count} elementos", "{count} items"
          TranslationKey.MatchStats, "ESTADÍSTICAS", "MATCH STATS"
          TranslationKey.MatchPossession, "POSESIÓN", "POSSESSION"
          TranslationKey.MatchShots, "TIROS", "SHOTS"
          TranslationKey.MatchOnTarget, "A PUERTA", "ON TARGET"
          TranslationKey.MatchPasses, "PASES", "PASSES"
          TranslationKey.MatchBallCarrier, "CON BALÓN", "BALL CARRIER"
          TranslationKey.MatchFit, "EN FORMA", "FIT"
          TranslationKey.MatchTired, "CANSADO", "TIRED"
          TranslationKey.MatchOverview, "Resumen", "Overview"
          TranslationKey.MatchCamera, "Cámara", "Camera"
          TranslationKey.MatchCameraBroadcast, "Transmisión", "Broadcast"
          TranslationKey.MatchCameraTactical, "Táctica elevada", "Tactical overview"
          TranslationKey.MatchCameraBehindGoal, "Detrás del arco", "Behind goal"
          TranslationKey.MatchCameraTouchline, "Banda", "Touchline"
          TranslationKey.MatchCameraCloseUp, "Primer plano", "Close-up"
          TranslationKey.ReadPlay, "Leer la jugada", "Read the play"
          TranslationKey.ReadPlayHint,
          "Muestra pases, patrones colectivos y presión según los decide el motor",
          "Shows passes, team patterns and pressing as the engine decides them"
          TranslationKey.ReadPatternThirdMan, "Tercer hombre", "Third man"
          TranslationKey.ReadPatternAttractSwitch, "Atraer y cambiar", "Draw and switch"
          TranslationKey.ReadPatternExploitDepth, "Atacar la espalda", "Run in behind"
          TranslationKey.ReadPatternSecureProgression, "Progresión segura", "Patient build-up"
          TranslationKey.ReadStagePreparing, "preparando", "setting up"
          TranslationKey.ReadStageConnected, "conectado", "connected"
          TranslationKey.ReadStageExploiting, "en ejecución", "on"
          TranslationKey.ReadAttackCompleted, "completado", "completed"
          TranslationKey.ReadAttackBroken, "cortado", "broken"
          TranslationKey.ReadCounterpress, "Contrapresión", "Counterpress"
          TranslationKey.ReadRetreat, "Repliegue", "Drop back"
          TranslationKey.ReadAssessing, "Pérdida", "Ball lost"
          TranslationKey.ReadReasonLocalAdvantage, "superioridad cerca del balón", "numbers near the ball"
          TranslationKey.ReadReasonArrivalTooLate, "no llegan a tiempo", "too far to arrive"
          TranslationKey.ReadReasonOutnumbered, "en inferioridad", "outnumbered"
          TranslationKey.ReadReasonMissingCover, "falta cobertura", "no cover behind"
          TranslationKey.ReadReasonDepthThreat, "amenaza a la espalda", "threat in behind"
          TranslationKey.ReadReasonTacticalRestraint, "plan del entrenador", "manager's plan"
          TranslationKey.ReadReasonPressureBroken, "presión superada", "press beaten"
          TranslationKey.ReadReasonPressWindowElapsed, "se acabó la ventana", "window closed"
          TranslationKey.ReadRecovered, "Recuperada", "Won back"
          TranslationKey.ReadPressureBeaten, "Presión superada", "Press beaten"
          TranslationKey.ReadInterception, "Intercepción", "Interception"
          TranslationKey.ReadTackleWon, "Entrada ganada", "Tackle won"
          TranslationKey.ReadPasses, "{count} pases", "{count} passes"
          TranslationKey.ReadPresser, "presiona", "presses"
          TranslationKey.ReadCover, "cubre", "covers"
          TranslationKey.ReadDefensiveLine, "Línea defensiva", "Back line"
          TranslationKey.MatchModeKeyMoments, "Momentos clave", "Key moments"
          TranslationKey.MatchModeGoalsOnly, "Solo goles", "Goals only"
          TranslationKey.MatchModeFullMatch, "Partido completo", "Full match"
          TranslationKey.TouchlineSubTired, "Cambiar a {name} ({energy}%)", "Sub {name} ({energy}%)"
          TranslationKey.TouchlineRivalShift, "Rival: {shift}", "Rival: {shift}"
          TranslationKey.TouchlineQuickTactics, "Ajustar táctica", "Adjust tactics"
          TranslationKey.MatchPlayers, "Jugadores", "Players"
          TranslationKey.MatchSubstitutions, "Cambios", "Subs"
          TranslationKey.MatchPause, "Pausa", "Pause"
          TranslationKey.MatchResume, "Reanudar", "Resume"
          TranslationKey.MatchLeave, "Salir", "Leave"
          TranslationKey.MatchPostMatch, "Postpartido", "Post-match"
          TranslationKey.WatchReplay, "Ver repetición", "Watch replay"
          TranslationKey.MatchSeeking, "Buscando", "Seeking"
          TranslationKey.ReplayPreviousMoment, "Momento anterior", "Previous moment"
          TranslationKey.ReplayNextMoment, "Momento siguiente", "Next moment"
          TranslationKey.MatchConfirmSubstitution, "Confirmar cambio", "Confirm substitution"
          TranslationKey.MatchNoEligibleSubstitute, "Sin suplentes disponibles", "No eligible substitute"
          TranslationKey.JourneyTitle, "Tu próxima decisión", "Your next decision"
          TranslationKey.NewsChipPlayer, "Jugador", "Player"
          TranslationKey.NewsChipSeason, "Temporada", "Season"
          TranslationKey.NewsMajorChip, "Importante", "Major"
          TranslationKey.NewsFilterClub, "Mi club", "My club"
          TranslationKey.NewsFilterLeague, "Mi liga", "My league"
          TranslationKey.NewsFilterWorld, "Mundo", "World"
          TranslationKey.NewsFilterAll, "Todo", "All"
          TranslationKey.NewsSubtitle,
          "Lo que se cuenta en el club, en tu liga y en el resto del mundo.",
          "What is being said at your club, in your league and around the world."
          TranslationKey.NewsEmptyTitle, "Todavía no hay noticias", "No news yet"
          TranslationKey.NewsEmptySub,
          "Cuando pasen cosas (goleadas, rachas, despidos, fichajes) las vas a ver acá.",
          "When things happen (big wins, streaks, sackings, transfers) they will show up here."
          TranslationKey.WorldAroundTitle, "Lo que pasa en el mundo", "Around the world"
          TranslationKey.WorldAroundSeeAll, "Ver todas las noticias", "See all news"
          TranslationKey.WorldAroundQuiet, "Sin novedades por ahora.", "Nothing to report yet."
          TranslationKey.BoardSubtitle,
          "Cómo te ve la directiva, cómo se siente la hinchada y lo que construiste desde que llegaste.",
          "How the board sees you, how supporters feel and what you have built since you arrived."
          TranslationKey.BoardConfidenceTitle, "Confianza de la directiva", "Board confidence"
          TranslationKey.BoardFansTitle, "Humor de la hinchada", "Supporters' mood"
          TranslationKey.BoardZoneSafe, "Respaldo firme", "Firm backing"
          TranslationKey.BoardZoneWarning, "En observación", "Under review"
          TranslationKey.BoardZoneUltimatum, "Ultimátum", "Ultimatum"
          TranslationKey.FansBandFurious, "Furiosa", "Furious"
          TranslationKey.FansBandRestless, "Inquieta", "Restless"
          TranslationKey.FansBandContent, "Conforme", "Content"
          TranslationKey.FansBandEuphoric, "Eufórica", "Euphoric"
          TranslationKey.BoardObjectiveTitle, "Objetivo de la temporada", "Season objective"
          TranslationKey.BoardExpectedFinish,
          "Lo que espera la directiva por reputación: puesto {rank}",
          "What the board expects from reputation: place {rank}"
          TranslationKey.BoardPatienceTitle, "Paciencia de la directiva", "Board patience"
          TranslationKey.BoardPatienceHigh, "Paciente: tolera una mala racha", "Patient: tolerates a bad run"
          TranslationKey.BoardPatienceMid, "Normal", "Standard"
          TranslationKey.BoardPatienceLow, "Exigente: actúa pronto", "Demanding: acts quickly"
          TranslationKey.BoardRecentForm, "Últimos resultados", "Recent results"
          TranslationKey.BoardNoResults,
          "Todavía no jugaste partidos esta temporada.",
          "No matches played yet this season."
          TranslationKey.BoardPressureNews, "Novedades de presión", "Pressure news"
          TranslationKey.BoardNoPressure,
          "La directiva y la hinchada no dijeron nada por ahora.",
          "The board and supporters have said nothing so far."
          TranslationKey.ResultLetterWin, "G", "W"
          TranslationKey.ResultLetterDraw, "E", "D"
          TranslationKey.ResultLetterLoss, "P", "L"
          TranslationKey.ObjectiveSurvival, "Evitar el descenso", "Avoid relegation"
          TranslationKey.ObjectiveMidTable, "Terminar en mitad de tabla", "Finish mid-table"
          TranslationKey.ObjectiveTopHalf, "Terminar en la mitad alta", "Finish in the top half"
          TranslationKey.ObjectiveTopFour, "Clasificar entre los cuatro primeros", "Finish in the top four"
          TranslationKey.ObjectiveWinLeague, "Ganar la liga", "Win the league"
          TranslationKey.ObjectiveDomesticCup, "Ganar la copa nacional", "Win the domestic cup"
          TranslationKey.ObjectiveContinentalCup, "Ganar la copa continental", "Win the continental cup"
          TranslationKey.ObjectiveChampionsLeague, "Ganar la Champions League", "Win the Champions League"
          TranslationKey.ObjectivePromotion, "Conseguir el ascenso", "Win promotion"
          TranslationKey.ObjectiveRelegation, "Evitar el descenso de categoría", "Avoid dropping a division"
          TranslationKey.JobsTitle, "Sin club", "Out of work"
          TranslationKey.JobsSubtitle,
          "{club} prescindió de tus servicios. Las directivas en crisis buscan técnico: elegí tu próximo desafío.",
          "{club} has dispensed with your services. Boards in crisis are looking for a manager: choose your next challenge."
          TranslationKey.JobsOffersTitle, "Ofertas de trabajo", "Job offers"
          TranslationKey.JobsNoOffersTitle, "Todavía nadie llamó", "No calls yet"
          TranslationKey.JobsNoOffersSub,
          "Seguí avanzando: cada semana los clubes en crisis revisan el mercado de técnicos.",
          "Keep advancing: every week clubs in crisis look at the managers available."
          TranslationKey.JobsBoardMood,
          "Confianza de su directiva en el técnico actual: {value}",
          "Their board's confidence in the current manager: {value}"
          TranslationKey.JobsTerms,
          "{salary} por año · contrato de {years} años",
          "{salary} a year · {years}-year contract"
          TranslationKey.JobsExpires, "La oferta vence en {days} días", "The offer expires in {days} days"
          TranslationKey.JobsNationalSquad,
          "Selección nacional · solo juega en las ventanas internacionales",
          "National squad · plays only in the international windows"
          TranslationKey.JobsAccept, "Aceptar", "Accept"
          TranslationKey.JobsDecline, "Rechazar", "Decline"
          TranslationKey.JobsCareerTitle, "Tu carrera", "Your career"
          TranslationKey.JobsReputation, "Reputación como técnico: {value}", "Reputation as a manager: {value}"
          TranslationKey.CareerHiredEvent, "Llegaste a {club}", "Joined {club}"
          TranslationKey.CareerDismissedEvent, "Despedido de {club}", "Dismissed by {club}"
          TranslationKey.CareerResignedEvent, "Renunciaste a {club}", "Resigned from {club}"
          TranslationKey.CareerObjectiveMet, "Objetivo cumplido en {club}", "Objective met at {club}"
          TranslationKey.CareerObjectiveMissed, "Objetivo no cumplido en {club}", "Objective missed at {club}"
          TranslationKey.NoClub, "Sin club", "No club"
          TranslationKey.FormerClub, "Último club: {club}", "Last club: {club}"
          TranslationKey.JobAcceptedTitle, "Nuevo club: {club}", "New club: {club}"
          TranslationKey.JobAcceptedBody,
          "La directiva de {club} te presentó como nuevo técnico. Arranca la luna de miel.",
          "The {club} board has presented you as the new manager. The honeymoon begins."
          TranslationKey.TransfersTitle, "Mercado", "Transfers"
          TranslationKey.TransfersSubtitle,
          "Buscá, negociá y armá tu plantel",
          "Recruit, negotiate and build your squad"
          TranslationKey.InboxTitle, "Bandeja", "Inbox"
          TranslationKey.TrainingEmphasis, "Énfasis del equipo", "Team emphasis"
          TranslationKey.TrainingThisWeek, "Esta semana", "This week"
          TranslationKey.TrainingGroupFinishing, "Definición", "Finishing"
          TranslationKey.TrainingGroupCreation, "Creación", "Creation"
          TranslationKey.TrainingGroupTechnique, "Técnica", "Technique"
          TranslationKey.TrainingGroupDefending, "Defensa", "Defending"
          TranslationKey.TrainingGroupPhysical, "Físico", "Physical"
          TranslationKey.TrainingGroupMental, "Mental", "Mental"
          TranslationKey.TrainingGroupGoalkeeping, "Arco", "Goalkeeping"
          TranslationKey.TrainingEmphasisHighPress, "Presión alta", "High press"
          TranslationKey.TrainingEmphasisPossession, "Posesión", "Possession"
          TranslationKey.TrainingEmphasisAttack, "Ataque", "Attack"
          TranslationKey.TrainingEmphasisDefense, "Defensa", "Defense"
          TranslationKey.TrainingEmphasisSetPieces, "Pelota parada", "Set pieces"
          TranslationKey.TrainingEmphasisRecovery, "Recuperación", "Recovery"
          TranslationKey.TrainingEmphasisHighPressHint, "Presión y estado físico", "Pressing + fitness tilt"
          TranslationKey.TrainingEmphasisPossessionHint, "Inclina hacia la creación", "Creation tilt"
          TranslationKey.TrainingEmphasisAttackHint, "Inclina hacia la definición", "Finishing tilt"
          TranslationKey.TrainingEmphasisDefenseHint, "Inclina hacia la defensa", "Defending tilt"
          TranslationKey.TrainingEmphasisSetPiecesHint, "Inclina hacia la técnica", "Technique tilt"
          TranslationKey.TrainingEmphasisRecoveryHint, "Todo el plantel recupera", "Whole squad recovers"
          TranslationKey.TrainingPlanDevelop, "Desarrollar · {group}", "Develop · {group}"
          TranslationKey.TrainingPlanPerform, "Rendir", "Perform"
          TranslationKey.TrainingPlanRest, "Descansar", "Rest"
          TranslationKey.TrainingPlanRehab, "Rehabilitación", "Rehab"
          TranslationKey.TrainingPlanDevelopHint, "Mejorar un área", "Grow a target area"
          TranslationKey.TrainingPlanPerformHint, "Ritmo para jugar", "Stay sharp for matches"
          TranslationKey.TrainingPlanRestHint, "Recuperar condición", "Recover condition"
          TranslationKey.TrainingTargetSharpness, "Mantenimiento", "Maintenance"
          TranslationKey.TrainingTargetRecovery, "Recuperación", "Recovery"
          TranslationKey.TrainingUnitGoalkeepers, "Arqueros", "Goalkeepers"
          TranslationKey.TrainingUnitDefenders, "Defensores", "Defenders"
          TranslationKey.TrainingUnitMidfielders, "Mediocampistas", "Midfielders"
          TranslationKey.TrainingUnitAttackers, "Delanteros", "Attackers"
          TranslationKey.TrainingNoFixture, "Sin partido programado", "No fixture scheduled"
          TranslationKey.TrainingNextFixture, "Próximo: {home} vs {away} · {date}", "Next: {home} vs {away} · {date}"
          TranslationKey.TrainingCongested,
          "Semana cargada: {count} partidos en 7 días. Considerá Recuperación o descansar titulares",
          "Congested week: {count} matches in 7 days. Consider Recovery or resting starters"
          TranslationKey.TrainingSquadState,
          "COND {condition} · FÍS {fitness} · {tired} cansados · {out} afuera",
          "COND {condition} · FIT {fitness} · {tired} tired · {out} out"
          TranslationKey.TrainingStaffLine,
          "Cuerpo técnico: {coaches} entrenadores · Juveniles {youth} · Físico {fitness} · Kinesiología {physio}",
          "Staff: {coaches} coaches · Youth {youth} · Fitness {fitness} · Physio {physio}"
          TranslationKey.TrainingXiFreshness, "Frescura del XI {value}", "XI freshness {value}"
          TranslationKey.TrainingAge, "Edad {age}", "Age {age}"
          TranslationKey.TrainingInjuryRisk, "LES {value}", "INJ {value}"
          TranslationKey.TrainingCondition, "COND {value}", "COND {value}"
          TranslationKey.TrainingMax, "MÁX", "MAX"
          TranslationKey.TrainingRehabBanner,
          "REHABILITACIÓN · {severity} · ~{days} días",
          "REHAB · {severity} · ~{days} days"
          TranslationKey.TrainingRehabResume, "El plan sigue cuando vuelva", "Plan resumes on return"
          TranslationKey.TrainingTargetArea, "ÁREA A MEJORAR", "TARGET AREA"
          TranslationKey.TrainingPlayerLine,
          "{position} · {age} años · Niv {ca} → Pot {pa}",
          "{position} · Age {age} · CA {ca} → PA {pa}"
          TranslationKey.TrainingBatteryCondition, "CONDICIÓN", "CONDITION"
          TranslationKey.TrainingBatterySharpness, "RITMO", "SHARPNESS"
          TranslationKey.TrainingBatteryPotential, "POTENCIAL", "POTENTIAL"
          TranslationKey.TrainingWeeklyPlan, "PLAN SEMANAL", "WEEKLY PLAN"
          TranslationKey.TrainingPreviewGrowth, "MEJORA", "GROWTH"
          TranslationKey.TrainingPreviewTarget, "OBJETIVO", "TARGET"
          TranslationKey.TrainingPreviewCondition, "COND", "COND"
          TranslationKey.TrainingPreviewInjury, "LESIÓN", "INJURY"
          TranslationKey.TrainingBulkU21, "Sub-21 → Desarrollar", "U21 → Develop"
          TranslationKey.TrainingBulkTired, "Cansados → Descansar", "Tired → Rest"
          TranslationKey.TrainingBulkStarters, "XI → Descansar", "XI → Rest"
          TranslationKey.TrainingBulkAll, "Todos → Rendir", "All → Perform"
          TranslationKey.TrainingSelectPlayer, "Elegí un jugador", "Select a player"
          TranslationKey.TrainingSelectPlayerHint,
          "Elegí un jugador para definir su plan semanal",
          "Pick a player to set their weekly plan"
          TranslationKey.ColValue, "Valor", "Value"
          TranslationKey.ColWage, "Salario", "Wage"
          TranslationKey.ColStatus, "Estado", "Status"
          TranslationKey.TransfersBudget, "Presupuesto", "Budget"
          TranslationKey.FinanceTitle, "Finanzas", "Finances"
          TranslationKey.FinanceSubtitle,
          "Caja, autorizaciones y compromisos confirmados",
          "Cash, authorisations and confirmed commitments"
          TranslationKey.FinanceCash, "Caja", "Cash"
          TranslationKey.FinanceCashSub, "Disponible hoy", "Available today"
          TranslationKey.FinanceTransfers, "Fichajes", "Transfers"
          TranslationKey.FinanceTransfersSub, "Capacidad libre", "Free capacity"
          TranslationKey.FinanceWages, "Salarios", "Wages"
          TranslationKey.FinanceWagesSub, "Compromiso", "Commitment"
          TranslationKey.FinanceForecast, "Previsión", "Forecast"
          TranslationKey.FinanceForecastSub, "30 días", "30 days"
          TranslationKey.FinanceReservations, "Reservas activas", "Active reservations"
          TranslationKey.FinanceObligations, "Obligaciones pendientes", "Pending obligations"
          TranslationKey.FinanceDebt, "Deuda", "Debt"
          TranslationKey.FinanceDividendReserve, "Reserva antes de dividendo", "Reserve before dividend"
          TranslationKey.FinanceDividendHint,
          "Al cierre de cada temporada, los dueños retiran la mitad de la caja que supere {reserve} (un año de ingresos esperados). Invertir en el plantel la mantiene en el club.",
          "At each season's close, the owners take half of the cash above {reserve} (a year of expected income). Spending it on the squad keeps it in the club."
          TranslationKey.FinanceLedger, "Últimas operaciones", "Recent operations"
          TranslationKey.FinanceLedgerEmpty,
          "Todavía no hubo movimientos de caja esta temporada.",
          "No cash movements yet this season."
          TranslationKey.LedgerIncome, "Ingreso", "Income"
          TranslationKey.LedgerExpense, "Egreso", "Expense"
          TranslationKey.LedgerCommitment, "Compromiso", "Commitment"
          TranslationKey.CalendarTitle, "Calendario", "Calendar"
          TranslationKey.CalendarSummary, "Temporada {season} · {count} partidos", "Season {season} · {count} matches"
          TranslationKey.FixturePending, "Pendiente", "Pending"
          TranslationKey.FixtureNext, "Próximo", "Next"
          TranslationKey.NoCareerLoaded, "No hay una carrera cargada", "No career loaded"
          TranslationKey.TacticsFamiliarity, "Familiaridad con el {formation}", "Familiarity with {formation}"
          TranslationKey.TacticsSelection, "Elección del once", "Selection"
          TranslationKey.ColPosition, "Pos", "Pos"
          TranslationKey.ColPlayer, "Jugador", "Player"
          TranslationKey.ColSuitability, "Encaje", "Fit"
          TranslationKey.ColFitness, "Físico", "Fitness"
          TranslationKey.Substitutes, "Suplentes", "Substitutes"
          TranslationKey.SubstitutesAvailable, "{count} disponibles", "{count} available"
          TranslationKey.NoFixtureScheduled, "Sin partido programado", "No fixture scheduled"
          TranslationKey.TacticsFormation, "Formación", "Formation"
          TranslationKey.TacticsHowWePlay, "Cómo jugamos", "How we play"
          TranslationKey.TacticsPlaybooks, "Planes según el partido", "Match-situation playbooks"
          TranslationKey.TacticsApply, "Aplicar", "Apply"
          TranslationKey.TacticsActive, "Activo", "Active"
          TranslationKey.InstrMentality, "Mentalidad", "Mentality"
          TranslationKey.InstrDefensiveLine, "Línea defensiva", "Defensive line"
          TranslationKey.InstrPressingIntensity, "Presión", "Pressing"
          TranslationKey.InstrWidth, "Amplitud", "Width"
          TranslationKey.InstrTempo, "Ritmo", "Tempo"
          TranslationKey.InstrDirectness, "Juego directo", "Directness"
          TranslationKey.InstrPressTriggerZone, "Zona de presión", "Press trigger zone"
          TranslationKey.InstrMentalityDesc,
          "Cuánto riesgo asumimos y cuántos jugadores llegan al ataque.",
          "How much risk we take and how many players join the attack."
          TranslationKey.InstrDefensiveLineDesc,
          "Altura de la última línea: arriba comprime el campo, abajo protege la espalda.",
          "Height of the back line: high squeezes the pitch, deep protects the space behind."
          TranslationKey.InstrPressingIntensityDesc,
          "Con cuánta agresividad vamos a buscar la pelota.",
          "How aggressively we chase the ball."
          TranslationKey.InstrWidthDesc,
          "Cuánto abrimos el campo con la pelota.",
          "How far we spread across the pitch with the ball."
          TranslationKey.InstrTempoDesc,
          "Velocidad de circulación: rápido progresa antes, lento asegura el pase.",
          "Speed of circulation: fast moves forward sooner, slow keeps the pass safe."
          TranslationKey.InstrDirectnessDesc,
          "Largo de los pases: corto construye por tercios, directo busca la segunda pelota.",
          "Length of passes: short builds through the thirds, direct plays for second balls."
          TranslationKey.InstrPressTriggerZoneDesc,
          "Dónde empieza la presión: lejos de nuestro arco o recién en campo propio.",
          "Where pressing starts: high up the pitch or only in our own half."
          TranslationKey.TacticsPhilosophy, "Filosofía", "Philosophy"
          TranslationKey.TacticsMarking, "Marca", "Marking"
          TranslationKey.TacticsMovement, "Posicionamiento", "Movement"
          TranslationKey.PhilosophyPossession, "Posesión", "Possession"
          TranslationKey.PhilosophyPossessionDesc,
          "Tener la pelota y moverla con paciencia hasta encontrar el hueco.",
          "Keep the ball and move it patiently until a gap opens."
          TranslationKey.PhilosophyPressing, "Presión alta", "High press"
          TranslationKey.PhilosophyPressingDesc,
          "Recuperar arriba, cerca del arco rival, y atacar antes de que se ordenen.",
          "Win the ball high, near their goal, and attack before they reorganise."
          TranslationKey.PhilosophyCounter, "Contraataque", "Counter-attack"
          TranslationKey.PhilosophyCounterDesc,
          "Esperar ordenados y salir rápido a la espalda cuando recuperamos.",
          "Wait in shape and break fast into the space behind once we win it."
          TranslationKey.PhilosophyDirect, "Pelotazo", "Long ball"
          TranslationKey.PhilosophyDirectDesc,
          "Saltar líneas con pases largos y pelear la segunda pelota.",
          "Skip lines with long passes and fight for the second ball."
          TranslationKey.PhilosophyFortress, "Cerrojo", "Park the bus"
          TranslationKey.PhilosophyFortressDesc,
          "Bloque bajo y compacto que no regala espacios.",
          "A deep, compact block that gives nothing away."
          TranslationKey.PhilosophyFluid, "Toque", "Fluid"
          TranslationKey.PhilosophyFluidDesc,
          "Los jugadores dejan su puesto para asociarse cerca de la pelota.",
          "Players leave their positions to combine close to the ball."
          TranslationKey.MarkingZonal, "Zonal", "Zonal"
          TranslationKey.MarkingZonalDesc,
          "Cada uno cuida su zona y marca a quien entra.",
          "Each player guards a zone and picks up whoever enters it."
          TranslationKey.MarkingMixed, "Mixta", "Mixed"
          TranslationKey.MarkingMixedDesc,
          "Zona en general, al hombre cerca del área.",
          "Zonal in general, man-to-man near the box."
          TranslationKey.MarkingManToMan, "Al hombre", "Man-to-man"
          TranslationKey.MarkingManToManDesc,
          "Cada uno sigue a su rival a donde vaya.",
          "Each player follows his opponent wherever he goes."
          TranslationKey.MovementFixed, "Fijo", "Fixed"
          TranslationKey.MovementFixedDesc,
          "Cada jugador sostiene su lugar en la formación.",
          "Each player holds his place in the formation."
          TranslationKey.MovementFree, "Libre", "Free"
          TranslationKey.MovementFreeDesc,
          "Los jugadores se mueven hacia la pelota para dar opciones.",
          "Players move toward the ball to offer options."
          TranslationKey.PlaybookProtectLead, "Cerrar el partido", "See the game out"
          TranslationKey.PlaybookProtectLeadSummary,
          "Reduce el espacio concedido cuando el marcador ya favorece al equipo.",
          "Gives away less space when the score already favours us."
          TranslationKey.PlaybookProtectLeadEffects,
          "Menos transiciones expuestas en campo propio.",
          "Fewer exposed transitions in our half."
          TranslationKey.PlaybookProtectLeadCosts,
          "Cede metros y posesión, y genera menos llegadas propias.",
          "Concedes ground and possession, and creates fewer chances."
          TranslationKey.PlaybookProtectLeadBasis,
          "Solo con ventaja confirmada en el marcador.",
          "Only when we are ahead on the scoreboard."
          TranslationKey.PlaybookChaseGoal, "Buscar el gol", "Go for the goal"
          TranslationKey.PlaybookChaseGoalSummary,
          "Aumenta la amenaza y la velocidad de progresión cuando hace falta marcar.",
          "Raises the threat and the speed of progression when we need a goal."
          TranslationKey.PlaybookChaseGoalEffects,
          "Más jugadores llegan a zonas de remate.",
          "More players reach shooting areas."
          TranslationKey.PlaybookChaseGoalCosts,
          "Deja más espacio después de perder la pelota y reduce el margen de ejecución.",
          "Leaves more space after losing the ball and narrows the margin for error."
          TranslationKey.PlaybookChaseGoalBasis,
          "Solo con desventaja confirmada en el marcador.",
          "Only when we are behind on the scoreboard."
          TranslationKey.PlaybookContainFastAttack, "Proteger la espalda", "Protect the space behind"
          TranslationKey.PlaybookContainFastAttackSummary,
          "Ajusta la altura para limitar los balones a la espalda ante un ataque rápido.",
          "Drops the line to limit balls in behind against a fast attack."
          TranslationKey.PlaybookContainFastAttackEffects,
          "Menos espacio a la espalda y una salida directa disponible.",
          "Less space behind and a direct outlet available."
          TranslationKey.PlaybookContainFastAttackCosts,
          "Concede más territorio y presiona más tarde.",
          "Concedes more territory and presses later."
          TranslationKey.PlaybookContainFastAttackBasis,
          "Cuando el ojeo confirmó un ataque rápido rival.",
          "When scouting has confirmed a fast opposing attack."
          TranslationKey.PlaybookOpenLowBlock, "Abrir un bloque bajo", "Break down a low block"
          TranslationKey.PlaybookOpenLowBlockSummary,
          "Estira el campo y acelera la circulación contra un rival encerrado.",
          "Stretches the pitch and speeds up circulation against a deep rival."
          TranslationKey.PlaybookOpenLowBlockEffects,
          "Más pases por fuera y menos tiempo para que se reacomoden.",
          "More passing lanes wide and less time for them to reset."
          TranslationKey.PlaybookOpenLowBlockCosts,
          "Deja menos cobertura por dentro tras la pérdida.",
          "Leaves less central cover after losing the ball."
          TranslationKey.PlaybookOpenLowBlockBasis,
          "Cuando el ojeo confirmó que el rival se encierra.",
          "When scouting has confirmed the rival sits deep."
          TranslationKey.PlaybookEffects, "Efectos: {text}", "Effects: {text}"
          TranslationKey.PlaybookCosts, "Costos: {text}", "Costs: {text}"
          TranslationKey.PlaybookBasis, "Recomendado por: {text}", "Recommended because: {text}"
          TranslationKey.Level1, "Muy bajo", "Very low"
          TranslationKey.Level2, "Bajo", "Low"
          TranslationKey.Level3, "Medio", "Medium"
          TranslationKey.Level4, "Alto", "High"
          TranslationKey.Level5, "Muy alto", "Very high"
          TranslationKey.AttrGroupPhysical, "Físico", "Physical"
          TranslationKey.AttrGroupMental, "Mental", "Mental"
          TranslationKey.AttrGroupTechnical, "Técnica", "Technical"
          TranslationKey.AttrGroupGoalkeeping, "Arquero", "Goalkeeping"
          TranslationKey.AttrAcceleration, "Aceleración", "Acceleration"
          TranslationKey.AttrPace, "Velocidad", "Pace"
          TranslationKey.AttrAgility, "Agilidad", "Agility"
          TranslationKey.AttrBalance, "Equilibrio", "Balance"
          TranslationKey.AttrJumpingReach, "Salto", "Jumping reach"
          TranslationKey.AttrStamina, "Resistencia", "Stamina"
          TranslationKey.AttrStrength, "Fuerza", "Strength"
          TranslationKey.AttrAggression, "Agresividad", "Aggression"
          TranslationKey.AttrComposure, "Serenidad", "Composure"
          TranslationKey.AttrConcentration, "Concentración", "Concentration"
          TranslationKey.AttrVision, "Visión", "Vision"
          TranslationKey.AttrPositioning, "Colocación", "Positioning"
          TranslationKey.AttrBravery, "Valentía", "Bravery"
          TranslationKey.AttrWorkRate, "Sacrificio", "Work rate"
          TranslationKey.AttrLeadership, "Liderazgo", "Leadership"
          TranslationKey.AttrFinishing, "Definición", "Finishing"
          TranslationKey.AttrLongShots, "Tiro lejano", "Long shots"
          TranslationKey.AttrDribbling, "Regate", "Dribbling"
          TranslationKey.AttrBallControl, "Control", "Ball control"
          TranslationKey.AttrPassing, "Pase", "Passing"
          TranslationKey.AttrCrossing, "Centros", "Crossing"
          TranslationKey.AttrTackling, "Entrada", "Tackling"
          TranslationKey.AttrMarking, "Marca", "Marking"
          TranslationKey.AttrHeading, "Cabezazo", "Heading"
          TranslationKey.AttrFreeKick, "Tiro libre", "Free kick"
          TranslationKey.AttrPenalty, "Penal", "Penalty"
          TranslationKey.AttrReflexes, "Reflejos", "Reflexes"
          TranslationKey.AttrHandling, "Blocaje", "Handling"
          TranslationKey.AttrKicking, "Saque", "Kicking"
          TranslationKey.AttrOneOnOne, "Mano a mano", "One on one"
          TranslationKey.AttrAerialReach, "Juego aéreo", "Aerial reach"
          TranslationKey.SquadTitle, "Plantel", "Squad"
          TranslationKey.SquadSummary,
          "{count} jugadores · valor {value} · masa salarial {wages} por semana",
          "{count} players · value {value} · wage bill {wages} per week"
          TranslationKey.SortByLine, "Por línea", "By line"
          TranslationKey.SortBySkill, "Nivel", "Level"
          TranslationKey.SortByAge, "Edad", "Age"
          TranslationKey.SortByValue, "Valor", "Value"
          TranslationKey.SortByName, "Nombre", "Name"
          TranslationKey.LineGoalkeepers, "Arqueros", "Goalkeepers"
          TranslationKey.LineDefenders, "Defensores", "Defenders"
          TranslationKey.LineMidfielders, "Mediocampistas", "Midfielders"
          TranslationKey.LineAttackers, "Delanteros", "Attackers"
          TranslationKey.PlayerAgeMorale, "{age} años · moral {morale}%", "{age} yrs · morale {morale}%"
          TranslationKey.PlayerCondition, "Estado", "Condition"
          TranslationKey.PlayerLevel, "Nivel", "Level"
          TranslationKey.PlayerPotential, "Potencial", "Potential"
          TranslationKey.PlayerMorale, "Moral", "Morale"
          TranslationKey.PlayerMatchFitness, "Ritmo", "Match fitness"
          TranslationKey.PlayerContract, "Contrato", "Contract"
          TranslationKey.PlayerAge, "Edad", "Age"
          TranslationKey.SelectPlayer, "Elegí un jugador", "Select a player"
          TranslationKey.SelectPlayerHint, "Tocá una fila para ver su ficha", "Pick a row to see their profile"
          TranslationKey.StatusInjured, "Lesionado", "Injured"
          TranslationKey.StatusSuspended, "Suspendido {days}", "Suspended {days}"
          TranslationKey.HomeLeagues, "Ligas", "Leagues"
          TranslationKey.HomeCups, "Copas", "Cups"
          TranslationKey.HomeInternational, "Internacional", "International"
          TranslationKey.StatCash, "Caja", "Cash"
          TranslationKey.StatCashSub, "Disponible", "Available"
          TranslationKey.StatPosition, "Posición", "Position"
          TranslationKey.StatPositionShort, "Pos", "Pos"
          TranslationKey.StatForm, "Racha", "Form"
          TranslationKey.StatMorale, "Moral", "Morale"
          TranslationKey.MoraleHigh, "Alta", "High"
          TranslationKey.MoraleOkay, "Bien", "Okay"
          TranslationKey.MoraleLow, "Baja", "Low"
          TranslationKey.CopyNotification, "Copiar notificación", "Copy notification"
          TranslationKey.ClearAll, "Limpiar todo", "Clear all"
          TranslationKey.Notifications, "Notificaciones", "Notifications"
          TranslationKey.NoNotifications, "Sin notificaciones", "No notifications"
          TranslationKey.UpcomingFixtures, "Próximos partidos", "Upcoming fixtures"
          TranslationKey.NoUpcomingFixtures, "No hay partidos programados", "No upcoming fixtures"
          TranslationKey.RecentResults, "Últimos resultados", "Recent results"
          TranslationKey.NoResultsYet, "Todavía no hay resultados", "No results yet"
          TranslationKey.TableClub, "Club", "Club"
          TranslationKey.TableRecord, "G-E-P", "W-D-L"
          TranslationKey.TablePoints, "Pts", "Pts"
          TranslationKey.NoStandings, "Sin tabla disponible", "No standings available"
          TranslationKey.LeagueProfileTitle, "Cómo se juega en esta liga", "How this league plays"
          TranslationKey.LeagueProfileEmpty,
          "Todavía no hay partidos jugados con los planes de cada equipo.",
          "No match has been played here with each side's plan recorded yet."
          TranslationKey.LeagueProfileBasis,
          "Según los planes que pusieron en cancha en {matches} partidos.",
          "From the plans sides fielded in {matches} matches."
          TranslationKey.LeagueProfileFielded,
          "{sides} de {total} veces en cancha · {points} pts por partido",
          "{sides} of {total} times fielded · {points} pts per match"
          TranslationKey.LeagueProfileDial, "{dial}: {value} de {max}", "{dial}: {value} of {max}"
          TranslationKey.LeagueProfileRank, "{rank}.ª de {count} ligas", "#{rank} of {count} leagues"
          TranslationKey.LeagueProfileManMarking, "Marca al hombre: {share} %", "Man marking: {share}%"
          TranslationKey.LeagueProfileFreeMovement, "Posicionamiento libre: {share} %", "Free positioning: {share}%"
          TranslationKey.HomeTag, "L", "H"
          TranslationKey.AwayTag, "V", "A"
          TranslationKey.MatchdayBadge, "Día de partido", "Matchday"
          TranslationKey.NextMatchBadge, "Próximo partido · {date}", "Next match · {date}"
          TranslationKey.VenueHome, "Local", "Home"
          TranslationKey.VenueAway, "De visitante", "Away"
          TranslationKey.Versus, "vs", "vs"
          TranslationKey.RivalStudiedTitle, "El rival te estudió", "Your rival has studied you"
          TranslationKey.RivalStudiedBody,
          "Vio {count} de tus partidos y espera que ataques sobre todo por {corridor}.",
          "They have watched {count} of your matches and expect you to attack mostly down {corridor}."
          TranslationKey.RivalUnknownTitle, "El rival todavía no te conoce", "Your rival hasn't studied you yet"
          TranslationKey.RivalUnknownBody,
          "Es el primer cruce: no tiene informes de tu equipo.",
          "First meeting: they have no reports on your side."
          TranslationKey.CorridorLeft, "la izquierda", "the left"
          TranslationKey.CorridorCenter, "el centro", "the middle"
          TranslationKey.CorridorRight, "la derecha", "the right"
          TranslationKey.StyleShortPassing, "Toque corto", "Short passing"
          TranslationKey.StyleMixedPassing, "Pase variado", "Mixed passing"
          TranslationKey.StyleLongBalls, "Pelotazo", "Long balls"
          TranslationKey.StyleDirect, "Juego directo", "Direct play"
          TranslationKey.StyleCrosses, "Mucho centro", "Lots of crosses"
          TranslationKey.AdjustTactics, "Ajustar la táctica", "Adjust tactics"
          TranslationKey.InboxImportantTitle, "Bandeja — lo importante", "Inbox — what matters"
          TranslationKey.InboxSeeAll, "Ver los {count} mensajes", "See all {count} messages"
          TranslationKey.InboxRoutineHint,
          "Los otros {count} son de rutina: el juego los resume y no hace falta abrirlos.",
          "The other {count} are routine: the game sums them up, no need to open them."
          TranslationKey.InboxAllClear,
          "Nada urgente: la bandeja está al día.",
          "Nothing urgent: your inbox is up to date."
          TranslationKey.InboxOpen, "Abrir", "Open"
          TranslationKey.InboxLater, "Después", "Later"
          TranslationKey.CategoryDevelopment, "Desarrollo", "Development"
          TranslationKey.CategoryTransfer, "Mercado", "Transfers"
          TranslationKey.CategoryBoard, "Directiva", "Board"
          TranslationKey.CategoryMatch, "Partido", "Match"
          TranslationKey.CategoryInjury, "Lesión", "Injury"
          TranslationKey.CategoryContract, "Contrato", "Contract"
          TranslationKey.PrepareNextMatch, "Preparar partido", "Prepare match"
          TranslationKey.AdvanceNextEvent, "Hasta el próximo partido", "Until the next match"
          TranslationKey.AdvanceNextEventHint,
          "Avanza día a día. Se detiene ante una nueva decisión, una baja o tu partido. No juega por ti.",
          "Advances day by day. Stops for a new decision, an unavailable player or your match. Never plays for you."
          TranslationKey.JourneyWorking, "Avanzando el día…", "Advancing the day…"
          TranslationKey.StopAfterDay, "Detener al terminar el día", "Stop after this day"
          TranslationKey.LineupReady, "Once disponible", "Lineup available"
          TranslationKey.LineupNeedsAttention, "Revisá el once antes de empezar", "Review the lineup before starting"
          TranslationKey.ReviewLineup, "Revisar once y táctica", "Review lineup and tactics"
          TranslationKey.PendingDecisions, "Mensajes por revisar: {count}", "Messages to review: {count}"
          TranslationKey.LineupCount, "{count}/11 puestos asignados", "{count}/11 positions assigned"
          TranslationKey.LineupEmpty, "Faltan {count} jugadores en el once.", "{count} starting positions are empty."
          TranslationKey.LineupUnavailable, "No disponibles: {names}", "Unavailable: {names}"
          TranslationKey.LineupDuplicates,
          "Un jugador ocupa más de un puesto. Corrige el once.",
          "A player occupies more than one position. Review the lineup."
          TranslationKey.CurrentPlan, "Plan actual: {formation}", "Current plan: {formation}"
          TranslationKey.ChangesNextMatch,
          "Los cambios se usan en el próximo partido. Puedes deshacerlos antes de empezar.",
          "Changes are used in your next match. You can undo them before starting."
          TranslationKey.StartPreparedMatch, "Confirmar once e iniciar partido", "Confirm lineup and start match"
          TranslationKey.BeforeKickoff, "Antes del inicio", "Before kickoff"
          TranslationKey.PreparationHint,
          "El partido aún no empezó. Revisá tu equipo: al empezar se usan el once y las instrucciones actuales.",
          "The match has not started. Review your team; kickoff uses your current lineup and instructions."
          TranslationKey.NoScheduledFixture,
          "No hay otro partido programado. Puedes revisar el calendario o avanzar un día.",
          "No further match is scheduled. Review the calendar or advance one day."
          TranslationKey.ResultRecorded, "Resultado registrado", "Result recorded"
          TranslationKey.ResultAwaitingConfirmation,
          "Partido terminado · pendiente de registrar",
          "Match finished · awaiting confirmation"
          TranslationKey.ConfirmMatchResult, "Registrar resultado y continuar", "Record result and continue"
          TranslationKey.OpenLastResult, "Revisar último resultado", "Review last result"
          TranslationKey.ReturnHome, "Volver a Hoy", "Back to Today"
          TranslationKey.ReviewCalendar, "Ver calendario", "View calendar"
          TranslationKey.ReportComparison, "Comparación", "Comparison"
          TranslationKey.ReportPossession, "Posesión", "Possession"
          TranslationKey.ReportShots, "Remates", "Shots"
          TranslationKey.ReportOnTarget, "Al arco", "On target"
          TranslationKey.ReportPasses, "Pases", "Passes"
          TranslationKey.ReportPassAccuracy, "Precisión de pase", "Pass accuracy"
          TranslationKey.ReportCrosses, "Centros", "Crosses"
          TranslationKey.ReportTackles, "Quites", "Tackles"
          TranslationKey.ReportInterceptions, "Intercepciones", "Interceptions"
          TranslationKey.ReportSaves, "Atajadas", "Saves"
          TranslationKey.ReportCorners, "Córners", "Corners"
          TranslationKey.ReportFouls, "Faltas", "Fouls"
          TranslationKey.ReportOffsides, "Fuera de juego", "Offsides"
          TranslationKey.ReportYellows, "Amarillas", "Yellow cards"
          TranslationKey.ReportReds, "Rojas", "Red cards"
          TranslationKey.ReportShotMap, "Mapa de remates", "Shot map"
          TranslationKey.ReportShotMapHint,
          "El tamaño de cada punto es su xG. Pasá el mouse para ver quién remató.",
          "Each dot's size is its xG. Hover to see who took it."
          TranslationKey.ReportLegendGoal, "Gol", "Goal"
          TranslationKey.ReportLegendSaved, "Atajado", "Saved"
          TranslationKey.ReportLegendMissed, "Afuera", "Off target"
          TranslationKey.ReportLegendBlocked, "Bloqueado", "Blocked"
          TranslationKey.ReportLegendWoodwork, "Palo", "Woodwork"
          TranslationKey.ReportHeatMap, "Mapa de calor · {team}", "Heat map · {team}"
          TranslationKey.ReportHeatMapHint,
          "Toques de pelota; el equipo ataca hacia la derecha.",
          "Ball touches; the team attacks to the right."
          TranslationKey.ReportTimeline, "Cronología", "Timeline"
          TranslationKey.ReportQuiet, "Sin goles, tarjetas ni cambios.", "No goals, cards or substitutions."
          TranslationKey.ReportGoal, "Gol de {player}", "Goal: {player}"
          TranslationKey.ReportGoalAssisted, "Gol de {player} (asist. {assist})", "Goal: {player} (assist {assist})"
          TranslationKey.ReportOwnGoal, "Gol en contra de {player}", "Own goal: {player}"
          TranslationKey.ReportBooked, "Amarilla a {player}", "Yellow card: {player}"
          TranslationKey.ReportSentOff, "Roja a {player}", "Red card: {player}"
          TranslationKey.ReportSubstitution, "Entra {in}, sale {out}", "{in} on, {out} off"
          TranslationKey.ReportPlayer, "Jugador", "Player"
          TranslationKey.ReportTouches, "Toques", "Touches"
          TranslationKey.ReportGoals, "Goles", "Goals"
          TranslationKey.ReportAssists, "Asist.", "Assists"
          TranslationKey.CausesTitle, "Por qué terminó así", "Why it ended this way"
          TranslationKey.CauseWatch, "Ver jugada", "Watch"
          TranslationKey.DigestTurningPoint, "Momento clave", "Turning point"
          TranslationKey.DigestChanceEdge, "Ventaja en el juego", "Match edge"
          TranslationKey.DigestCareerImpact, "Impacto en la temporada", "Season impact"
          TranslationKey.DigestVerdictClinical,
          "Definición clínica frente al arco.",
          "Clinical finishing in front of goal."
          TranslationKey.DigestVerdictDominated,
          "Generaste mejores ocasiones que el rival.",
          "You created the better chances."
          TranslationKey.DigestVerdictOutplayed,
          "El rival generó ocasiones más claras.",
          "The opponent created the clearer chances."
          TranslationKey.DigestVerdictEven,
          "Partido parejo, definido en los detalles.",
          "Even contest, decided on fine margins."
          TranslationKey.DigestLeagueStanding,
          "Puesto #{rank} · {points} pts (DG {gd})",
          "#{rank} in league · {points} pts (GD {gd})"
          TranslationKey.DigestNextFixture, "Próximo: {opponent} · {date}", "Next: {opponent} · {date}"
          TranslationKey.DigestNoNextFixture, "Sin próximos partidos programados.", "No upcoming fixtures scheduled."
          TranslationKey.NextMatchFast, "Siguiente partido", "Next match"
          TranslationKey.CauseNone,
          "Ninguna causa sola explica este resultado: se decidió por detalles.",
          "No single cause explains this result: it came down to fine margins."
          TranslationKey.CauseYourTeam, "Tu equipo", "Your team"
          TranslationKey.CauseTired,
          "{team} dejó en cancha a {player}, agotado desde el {minute}, y después recibió {goals}.",
          "{team} kept {player} on, exhausted from {minute}, and conceded {goals} after that."
          TranslationKey.CauseClinical,
          "{team} marcó {goals} con apenas {xg} de xG: definió por encima de sus ocasiones.",
          "{team} scored {goals} from only {xg} xG: finishing beyond its chances."
          TranslationKey.CauseWasteful,
          "{team} generó {xg} de xG y marcó {goals}: perdonó ocasiones claras.",
          "{team} created {xg} xG and scored {goals}: clear chances went begging."
          TranslationKey.CauseWoodwork, "{team} estrelló {shots} en los palos.", "{team} hit the woodwork with {shots}."
          TranslationKey.CauseSetPieces,
          "{team} marcó {goals} de pelota parada.",
          "{team} scored {goals} from set pieces."
          TranslationKey.CauseManDown,
          "{team} se quedó con diez por la roja a {player} y recibió {goals} después.",
          "{team} went down to ten when {player} was sent off and conceded {goals} after."
          TranslationKey.CausePlanChange,
          "{team} cambió el plan para {shift} y marcó {goals} después.",
          "{team} changed the plan to {shift} and scored {goals} after."
          TranslationKey.CauseSubstitute,
          "{player} entró desde el banco y fue decisivo para {team}: {goals} y {assists}.",
          "{player} came off the bench and decided it for {team}: {goals} and {assists}."
          TranslationKey.CauseWing,
          "{team} marcó {goals} con centros desde la misma banda.",
          "{team} scored {goals} from crosses down the same wing."
          TranslationKey.CauseGoalsOne, "1 gol", "1 goal"
          TranslationKey.CauseGoalsMany, "{count} goles", "{count} goals"
          TranslationKey.CauseShotsOne, "1 remate", "1 shot"
          TranslationKey.CauseShotsMany, "{count} remates", "{count} shots"
          TranslationKey.CauseAssistsOne, "1 asistencia", "1 assist"
          TranslationKey.CauseAssistsMany, "{count} asistencias", "{count} assists"
          TranslationKey.ShiftChaseGame, "ir a buscar el partido", "chase the game"
          TranslationKey.ShiftAllOut, "ir con todo", "go all out"
          TranslationKey.ShiftProtectLead, "cuidar la ventaja", "protect the lead"
          TranslationKey.ShiftWeatherStorm, "aguantar el temporal", "ride out the storm"
          TranslationKey.ShiftTakeInitiative, "tomar la iniciativa", "take the initiative"
          TranslationKey.ShiftBackToPlan, "volver al plan", "go back to the plan"
          TranslationKey.ShiftRedCardReshape, "reordenarse tras la roja", "reshape after the red card"
          TranslationKey.MarkReviewed, "Marcar como revisado", "Mark reviewed"
          TranslationKey.MarkReviewedHint,
          "Solo marca el mensaje como revisado. No acepta ofertas ni ejecuta decisiones por ti.",
          "Only marks the message reviewed. Does not accept offers or make decisions for you."
          TranslationKey.InboxAll, "Todos", "All"
          TranslationKey.InboxDecisions, "Por revisar", "To review"
          TranslationKey.InboxUnread, "No leídos", "Unread"
          TranslationKey.NoMessagesInFilter, "No hay mensajes en este filtro.", "No messages match this filter."
          TranslationKey.ClearFilters, "Mostrar todos", "Show all"
          TranslationKey.InboxCategorySituation, "DECISIÓN", "DECISION"
          TranslationKey.SituationWageSubject,
          "{player} pide un salario acorde a su nivel",
          "{player} wants a wage that matches his level"
          TranslationKey.SituationWageBody,
          "Ha crecido mucho desde que firmó y siente que su contrato ya no refleja su valor. Tu respuesta marca cómo lo vive el vestuario.",
          "He has grown a lot since he signed and feels his contract no longer reflects his value. Your answer sets how the dressing room takes it."
          TranslationKey.SituationLeaveSubject,
          "{player} pide unos días por motivos familiares",
          "{player} asks for time off for family reasons"
          TranslationKey.SituationLeaveBody,
          "Anda bajo de ánimo y quiere una semana con su familia. Concederla lo deja fuera del próximo partido.",
          "His morale has dropped and he wants a week with his family. Granting it keeps him out of the next match."
          TranslationKey.SituationTipSubject,
          "Un periodista ofrece información sobre {club}",
          "A journalist offers a tip on {club}"
          TranslationKey.SituationTipBody,
          "El técnico nuevo de {club} ya tiene un plan. Aceptar la información tiene un costo si se filtra.",
          "{club}'s new coach already has a plan. Taking the tip carries a cost if it leaks."
          TranslationKey.SituationBoardSubject,
          "La directiva ofrece dinero por un objetivo mayor",
          "The board offers money for a higher target"
          TranslationKey.SituationBoardBody,
          "Confían en ti. Aceptar sube el objetivo un escalón y suma presupuesto de fichajes.",
          "They trust you. Accepting raises the target one step and adds to the transfer budget."
          TranslationKey.SituationYouthSubject, "{player} cumple 18 años", "{player} turns eighteen"
          TranslationKey.SituationYouthBody,
          "La cantera tiene que decidir su futuro: ascenderlo, mantenerlo un año más o dejarlo ir.",
          "The academy has to decide his future: promote him, keep him one more year, or let him go."
          TranslationKey.SituationPlayingTimeSubject, "{player} pide minutos", "{player} wants playing time"
          TranslationKey.SituationPlayingTimeBody,
          "{player} lleva semanas fuera del once y quiere saber si cuenta para el primer equipo.",
          "{player} has spent weeks out of the starting eleven and wants to know if he has a place in your plans."
          TranslationKey.ChoicePromisePlayingTime, "Prometer titularidad (30 días)", "Promise starts (30 days)"
          TranslationKey.ChoiceExplainSquadRole, "Explicar su rol", "Explain squad role"
          TranslationKey.ChoiceOfferLoanOrSale, "Ponerlo transferible", "List for move"
          TranslationKey.MoraleHistoryTitle, "MORAL Y CAUSAS RECIENTES", "MORALE & RECENT CAUSES"
          TranslationKey.MoraleHistoryEmpty, "Sin cambios recientes de moral.", "No recent morale shifts."
          TranslationKey.ActivePromiseTitle, "PROMESA ACTIVA", "ACTIVE PROMISE"
          TranslationKey.ActivePromiseWage, "Renovar contrato antes del {date}", "Renew contract by {date}"
          TranslationKey.ActivePromiseMinutes, "Darle titularidad antes del {date}", "Give first-team starts by {date}"
          TranslationKey.MoraleCauseMatchWin, "Victoria en partido", "Match victory"
          TranslationKey.MoraleCauseMatchDraw, "Empate en partido", "Match draw"
          TranslationKey.MoraleCauseMatchLoss, "Derrota en partido", "Match defeat"
          TranslationKey.MoraleCauseDerbyWin, "Victoria en clásico", "Derby win"
          TranslationKey.MoraleCauseDerbyLoss, "Derrota en clásico", "Derby defeat"
          TranslationKey.MoraleCauseScoredGoal, "Gol convertido", "Scored a goal"
          TranslationKey.MoraleCauseUnrestMinutes, "Malestar por falta de minutos", "Unhappy with playing time"
          TranslationKey.MoraleCauseUnrestInterest, "Interés de un club mayor", "Interest from a bigger club"
          TranslationKey.MoraleCauseUnrestContract, "Contrato estancado", "Contract talks stalled"
          TranslationKey.MoraleCausePromiseKept, "Promesa cumplida", "Promise kept"
          TranslationKey.MoraleCausePromiseBroken, "Promesa incumplida", "Promise broken"
          TranslationKey.MoraleCauseWageRaised, "Aumento salarial", "Salary raised"
          TranslationKey.MoraleCauseWageRefused, "Pedido salarial rechazado", "Wage demand refused"
          TranslationKey.MoraleCauseLeaveGranted, "Licencia familiar concedida", "Family leave granted"
          TranslationKey.MoraleCauseLeaveRefused, "Licencia familiar rechazada", "Family leave refused"
          TranslationKey.MoraleCausePromoted, "Promovido al primer equipo", "Promoted to first team"
          TranslationKey.MoraleCausePlayingTimePromised, "Minutos prometidos", "Playing time promised"
          TranslationKey.MoraleCauseSquadRoleExplained, "Rol en el plantel explicado", "Squad role explained"
          TranslationKey.MoraleCauseSignedForClub, "Fichaje por el club", "Signed for the club"
          TranslationKey.MoraleCauseLoanMove, "Préstamo en busca de minutos", "Loan move for minutes"
          TranslationKey.MoraleCauseNewSeason, "Inicio de nueva temporada", "Start of new season"
          TranslationKey.MoraleCauseTransferBlocked, "Salida bloqueada", "Transfer blocked"
          TranslationKey.ClubPulseTitle, "PULSO DEL VESTUARIO Y MERCADO", "DRESSING ROOM & MARKET PULSE"
          TranslationKey.ClubPulseOpenDecisions, "{count} decisiones abiertas", "{count} open decisions"
          TranslationKey.ClubPulseActivePromises, "{count} promesas activas", "{count} active promises"
          TranslationKey.ClubPulseIncomingBids, "{count} ofertas recibidas", "{count} incoming bids"
          TranslationKey.ClubPulseUnhappyPlayers, "{count} jugadores inquietos", "{count} unsettled players"
          TranslationKey.ClubPulseMarketMoves, "{count} movimientos en el mercado", "{count} recent market moves"
          TranslationKey.ClubPulseOpenDecisionsOne, "1 decisión abierta", "1 open decision"
          TranslationKey.ClubPulseActivePromisesOne, "1 promesa activa", "1 active promise"
          TranslationKey.ClubPulseIncomingBidsOne, "1 oferta recibida", "1 incoming bid"
          TranslationKey.ClubPulseUnhappyPlayersOne, "1 jugador inquieto", "1 unsettled player"
          TranslationKey.ClubPulseMarketMovesOne, "1 movimiento en el mercado", "1 recent market move"
          TranslationKey.ClubPulseQuiet,
          "Vestuario tranquilo y sin ofertas pendientes.",
          "Calm dressing room and no pending bids."
          TranslationKey.ChoiceRaiseSalary, "Subirle el salario", "Raise his wage"
          TranslationKey.ChoicePromiseNextSummer, "Prometer revisarlo en verano", "Promise to review it next summer"
          TranslationKey.ChoiceRefuseDemand, "Negarse", "Refuse"
          TranslationKey.ChoiceGrantLeave, "Concederle la semana", "Grant the week"
          TranslationKey.ChoiceRefuseLeave, "Negarle el permiso", "Refuse the leave"
          TranslationKey.ChoiceAcceptTip, "Aceptar la información", "Take the tip"
          TranslationKey.ChoiceDeclineTip, "Rechazarla", "Decline it"
          TranslationKey.ChoiceAcceptBoardTerms,
          "Aceptar más presupuesto y objetivo",
          "Accept the budget and higher target"
          TranslationKey.ChoiceKeepObjective, "Mantener el objetivo", "Keep the target"
          TranslationKey.ChoicePromoteNow, "Ascenderlo ya", "Promote him now"
          TranslationKey.ChoiceKeepInAcademy, "Mantenerlo un año más", "Keep him one more year"
          TranslationKey.ChoiceLetGo, "Dejarlo ir", "Let him go"
          TranslationKey.ReviewArea, "Abrir {area}", "Open {area}"
          TranslationKey.AdvanceAttention,
          "Avance detenido: hay novedades que revisar en tu equipo o en la bandeja.",
          "Advance stopped: review new information about your team or inbox."
          TranslationKey.DraftNotSaved, "Guardar cambios", "Save changes"
          TranslationKey.SelectLineupSlot,
          "Elegí un puesto en la cancha para comparar y seleccionar un jugador. También podés arrastrar desde la lista.",
          "Choose a position on the pitch to compare and select a player. You can also drag from the list."
          TranslationKey.ChooseForSlot, "Seleccionar para {role}", "Select for {role}"
          TranslationKey.PlayerChoice,
          "{name} · {position} · afinidad {stars}★ · estado {fitness}%",
          "{name} · {position} · suitability {stars}★ · fitness {fitness}%"
          TranslationKey.UndoLineup, "Deshacer", "Undo"
          TranslationKey.SuggestLineup, "Elegir once sugerido", "Use suggested lineup"
          TranslationKey.SaveAfterMatch,
          "Registra el resultado antes de guardar la carrera. El partido en curso solo se conserva durante esta sesión.",
          "Record the result before saving the career. The active match is only retained during this session."
          TranslationKey.TransferMarket, "Mercado de fichajes", "Transfer market"
          TranslationKey.LeaveMatchWarning,
          "El partido en curso o su resultado pendiente no están guardados. Si sales, perderás este partido; tu último guardado se conserva.",
          "The active match or its pending result is not saved. Leaving loses this match; your last save is retained."
          TranslationKey.LeaveMatch, "Salir sin guardar el partido", "Leave without saving the match"
          TranslationKey.KeepPlaying, "Seguir jugando", "Keep playing"
          TranslationKey.MatchEvidence, "Evidencia", "Evidence"
          TranslationKey.MatchChangeQueued, "Enviada", "Sent"
          TranslationKey.MatchChangeAccepted,
          "Aceptada; espera el momento de aplicación",
          "Accepted; waiting for the application point"
          TranslationKey.MatchChangeApplied,
          "Aplicada por el motor · revisión {revision}",
          "Applied by the engine · revision {revision}"
          TranslationKey.MatchChangeRejected,
          "No aplicada: {reason}. Revisá el estado y volvé a intentarlo.",
          "Not applied: {reason}. Check the current state and try again."
          TranslationKey.MatchChangeHint,
          "Aplicada confirma la orden, no su eficacia. Contrasta las jugadas y estadísticas posteriores en Evidencia.",
          "Applied confirms the instruction, not its effectiveness. Compare later play and statistics in Evidence."
          TranslationKey.MatchStatusConnecting, "CONECTANDO", "CONNECTING"
          TranslationKey.MatchStatusPreparing, "PREPARANDO", "PREPARING"
          TranslationKey.MatchStatusLive, "EN VIVO", "LIVE"
          TranslationKey.MatchStatusFastForward, "AVANZANDO", "FAST-FORWARD"
          TranslationKey.MatchStatusPaused, "EN PAUSA", "PAUSED"
          TranslationKey.MatchStatusDecision, "DECISIÓN PENDIENTE", "DECISION REQUIRED"
          TranslationKey.MatchStatusHalfTime, "DESCANSO", "HALF-TIME"
          TranslationKey.MatchStatusFullTime, "FINAL", "FULL-TIME"
          TranslationKey.MatchStatusFailed, "ERROR: {message}", "ERROR: {message}"
          TranslationKey.MatchKeyMoment, "MOMENTO CLAVE", "KEY MOMENT"
          TranslationKey.MatchKeyOurGoal, "¡Gol de tu equipo!", "Your team scores!"
          TranslationKey.MatchKeyRivalGoal, "Gol del rival", "The rival scores"
          TranslationKey.MatchKeyOurRed, "{name}, expulsado", "{name} is sent off"
          TranslationKey.MatchKeyRivalRed, "{name} (rival), expulsado", "{name} (rival) is sent off"
          TranslationKey.MatchKeyTiring, "{name} está agotado ({condition}%)", "{name} is exhausted ({condition}%)"
          TranslationKey.MatchKeyRivalApproach, "El rival cambió su planteamiento", "The rival changed approach"
          TranslationKey.MatchKeyRivalSub, "Cambio del rival: {change}", "Rival substitution: {change}"
          TranslationKey.MatchShiftChaseGame, "El rival sale a buscarlo", "The rival is going for it"
          TranslationKey.MatchShiftAllOut, "El rival va con todo", "The rival is going all out"
          TranslationKey.MatchShiftProtectLead,
          "El rival se cierra para cuidar el resultado",
          "The rival is sitting back to protect the lead"
          TranslationKey.MatchShiftWeatherStorm,
          "El rival se atrinchera para aguantar",
          "The rival is digging in to ride out the pressure"
          TranslationKey.MatchShiftTakeInitiative, "El rival adelanta líneas", "The rival is pushing up"
          TranslationKey.MatchShiftBackToPlan, "El rival vuelve a su plan", "The rival is back to the plan"
          TranslationKey.MatchShiftRedCardReshape,
          "El rival se reacomoda con uno menos",
          "The rival is reshaping with ten men"
          TranslationKey.MatchCommentary, "Relato", "Commentary"
          TranslationKey.MatchCommentaryEmpty,
          "Esperando la primera acción importante.",
          "Waiting for the first meaningful action."
          TranslationKey.MatchCorners, "CÓRNERS", "CORNERS"
          TranslationKey.MatchFouls, "FALTAS", "FOULS"
          TranslationKey.MatchOffsides, "FUERAS DE JUEGO", "OFFSIDES"
          TranslationKey.MatchExpectedGoals, "GOLES ESPERADOS", "EXPECTED GOALS"
          TranslationKey.MatchPassAccuracy, "PRECISIÓN DE PASE", "PASS ACCURACY"
          TranslationKey.MatchQuickPlans, "Planes rápidos", "Quick plans"
          TranslationKey.FormationDiamond, "en rombo", "Diamond"
          TranslationKey.FormationFlat, "en línea", "Flat"
          TranslationKey.MatchChanceFlow, "Ocasiones · xG acumulado", "Chances · cumulative xG"
          TranslationKey.MatchTacticsHint,
          "Cada cambio se aplica en la próxima decisión del equipo. Más riesgo no garantiza ocasiones.",
          "Each change takes effect at the team's next decision. More risk does not guarantee chances."
          TranslationKey.MatchSubsUsed, "{used} de {max} cambios", "{used} of {max} substitutions"
          TranslationKey.MatchSubOff, "Sale", "Off"
          TranslationKey.MatchSubOn, "Entra", "On"
          TranslationKey.MatchSubPickOff, "Elegí quién sale", "Pick who comes off"
          TranslationKey.MatchSubPickOn, "Elegí quién entra por {name}", "Pick who replaces {name}"
          TranslationKey.MatchSubWaiting,
          "{incoming} por {outgoing}: entra en la próxima interrupción",
          "{incoming} for {outgoing}: comes on at the next stoppage"
          TranslationKey.MatchSubLimit, "Ya hiciste todos los cambios", "All substitutions used"
          TranslationKey.MatchSubCancel, "Cancelar", "Cancel"
          TranslationKey.MatchPlayerOnBench, "Suplentes", "Substitutes"
          TranslationKey.MatchPlayerSubbedOff, "Reemplazado", "Substituted"
          TranslationKey.MatchPlayerInjured, "Lesionado", "Injured"
          TranslationKey.MatchPlayerSentOff, "Expulsado", "Sent off"
          TranslationKey.MatchPlayerLine,
          "{passes} pases · {shots} tiros · {duels} duelos ganados",
          "{passes} passes · {shots} shots · {duels} duels won"
          TranslationKey.MatchEnergy, "Energía", "Energy"
          TranslationKey.MatchYourTeam, "Tu equipo", "Your team"
          TranslationKey.MatchRivalTeam, "Rival", "Rival"
          TranslationKey.MatchCouldNotStart, "El partido no pudo empezar", "The match could not start"
          TranslationKey.MatchPreparingTitle, "Preparando el partido", "Preparing the match"
          TranslationKey.MatchConnectingDetail,
          "Conectando con el partido programado...",
          "Connecting to the scheduled fixture..."
          TranslationKey.MatchRejectStale,
          "el partido avanzó mientras se enviaba",
          "the match moved on while it was sent"
          TranslationKey.MatchRejectState,
          "el partido no admite cambios ahora",
          "the match cannot take changes right now"
          TranslationKey.MatchRejectSubstitution, "el cambio ya no es posible", "the substitution is no longer possible"
          TranslationKey.MatchRejectTactics, "el plan no es válido", "the plan is not valid"
          TranslationKey.MatchRejectEngine, "el motor no la aceptó", "the engine did not accept it"
          TranslationKey.MatchCommGoalAssisted,
          "¡Gol de {player}! Asistencia de {assist}.",
          "Goal for {player}! Assisted by {assist}."
          TranslationKey.MatchCommGoal, "¡Gol de {player}!", "Goal for {player}!"
          TranslationKey.MatchCommShotSaved,
          "{player} prueba y el arquero responde. xG {xg}",
          "{player} forces a save. xG {xg}"
          TranslationKey.MatchCommShot, "{player} remata desviado. xG {xg}", "{player} shoots wide. xG {xg}"
          TranslationKey.MatchCommShotBlocked,
          "Le tapan el remate a {player}. xG {xg}",
          "{player} has the shot blocked. xG {xg}"
          TranslationKey.MatchCommYellow, "Amarilla para {player}.", "{player} is booked."
          TranslationKey.MatchCommRed, "Roja para {player}.", "{player} is sent off."
          TranslationKey.MatchCommInjury, "{player} se lesiona.", "{player} is injured."
          TranslationKey.MatchCommSubstitution, "Entra {incoming}, sale {outgoing}.", "{incoming} replaces {outgoing}."
          TranslationKey.MatchCommVarOverturned, "El VAR anula el gol.", "VAR overturns the goal."
          TranslationKey.MatchCommVarStands, "El VAR confirma el gol.", "VAR confirms the goal."
          TranslationKey.MatchCommHalfTime, "Final del primer tiempo.", "Half-time."
          TranslationKey.MatchCommFullTime, "Final del partido.", "Full-time."
          TranslationKey.MatchCommFoul, "Falta de {player}.", "Foul by {player}."
          TranslationKey.MatchCommOffside, "{player} en fuera de juego.", "{player} is offside."
          TranslationKey.OwnGoalBy, "{name} (en contra)", "{name} (o.g.)"
          TranslationKey.MatchNotPlayedYet,
          "Este partido todavía no se jugó. Prepáralo y juégalo para ver aquí el resultado y por qué terminó así.",
          "This match has not been played yet. Prepare and play it to see the result and why it ended that way here."
          TranslationKey.MatchPauseOnLeave,
          "Volvé a Hoy y pausá el partido sin descartarlo. Retomalo con Continuar.",
          "Return home and pause without discarding the match. Resume it with Continue."
          TranslationKey.MatchSessionHint,
          "Hay un partido en curso. Se pausa al salir de su pantalla; vuelve al partido para gestionar cambios. Los cambios en Táctica de carrera se usarán en el próximo partido, no en el actual.",
          "A match is in progress. It pauses when you leave its screen; return to the match to manage changes. Career Tactics edits apply to the next match, not the current one."
          TranslationKey.AdvanceFailed,
          "El avance se detuvo. No se aplicó el paso fallido. Puedes volver a intentar desde la fecha actual. Detalle: {error}",
          "Progress stopped. The failed step was not applied. You can retry from the current date. Detail: {error}"
          // Settings page
          TranslationKey.SettingsAppearance, "Apariencia", "Appearance"
          TranslationKey.SettingsMatch, "Partido", "Match"
          TranslationKey.SettingsSimulation, "Simulación", "Simulation"
          TranslationKey.SettingsCareer, "Carrera", "Career"
          TranslationKey.SettingsData, "Datos", "Data"
          TranslationKey.SettingsScouting, "Scouting", "Scouting"
          TranslationKey.SettingsAdvanced, "Avanzado", "Advanced"
          TranslationKey.SettingsAll, "Todos", "All"
          TranslationKey.SettingsOn, "Activado", "On"
          TranslationKey.SettingsOff, "Desactivado", "Off"
          TranslationKey.SettingsResetThisSection, "Restablecer esta sección", "Reset this section"
          TranslationKey.SettingsAccentColor, "Color de acento", "Accent color"
          TranslationKey.SettingsHexLikeE2B448UsedOnButtons,
          "Hex como #E2B448 — usado en botones y enlaces, validado en vivo",
          "Hex like #E2B448. Used on buttons and links, checked as you type"
          TranslationKey.SettingsDensity, "Densidad", "Density"
          TranslationKey.SettingsComfortableLeavesRoomCompactTightensLists,
          "Comfortable deja aire, Compact aprieta listas para más filas visibles",
          "Comfortable leaves room, Compact tightens lists to show more rows"
          TranslationKey.SettingsFontScale, "Escala de fuente", "Font scale"
          TranslationKey.Settings07xTo15xGlobal,
          "0.7x a 1.5x — escala tipográfica global, no solo zoom",
          "0.7x to 1.5x. Global text scale, not just zoom"
          TranslationKey.SettingsLanguage, "Idioma", "Language"
          TranslationKey.SettingsEspaOlEnglishFullTranslationIs,
          "Español / English — i18n futuro, hoy persiste preferencia",
          "Español / English. Full translation is coming, for now the choice is only saved"
          TranslationKey.SettingsAnimations, "Animaciones", "Animations"
          TranslationKey.SettingsTurnsOnTransitionsTurningThemOff,
          "Activa transiciones — desactivar mejora batería y reduce mareo",
          "Turns on transitions. Turning them off saves battery and reduces motion sickness"
          TranslationKey.SettingsHighContrast, "Alto contraste", "High contrast"
          TranslationKey.SettingsStrongerBordersAndTextForWCAG,
          "Refuerza bordes y texto para accesibilidad WCAG",
          "Stronger borders and text for WCAG accessibility"
          TranslationKey.SettingsPitchPalette, "Paleta del campo", "Pitch palette"
          TranslationKey.SettingsGrassColorSchemeInTheTactical,
          "Esquema de colores del césped en el visor táctico",
          "Grass color scheme in the tactical viewer"
          TranslationKey.SettingsKeyMomentsRecommended, "Momentos clave (recomendado)", "Key moments (recommended)"
          TranslationKey.SettingsGoalsOnly, "Solo goles", "Goals only"
          TranslationKey.SettingsFullMatch, "Partido completo", "Full match"
          TranslationKey.SettingsPlaybackSpeed, "Velocidad de reproducción", "Playback speed"
          TranslationKey.Settings5To60TicksPerSecond,
          "5 a 60 — ticks por segundo en el visor, mayor es más fluido pero consume CPU",
          "5 to 60 ticks per second in the viewer. Higher is smoother but uses more CPU"
          TranslationKey.SettingsStartsWhenTheViewerOpensHandy,
          "Inicia al abrir el visor — útil para kiosco, molesto para análisis",
          "Starts when the viewer opens. Handy for kiosk use, annoying for analysis"
          TranslationKey.SettingsMatchPacing, "Ritmo del partido", "Match pacing"
          TranslationKey.SettingsTheMatchFastForwardsAndStops,
          "El partido avanza rápido y se detiene en jugadas y señales para el DT",
          "The match fast-forwards and stops at chances and manager signals"
          TranslationKey.Settings3DQuality, "Calidad 3D", "3D quality"
          TranslationKey.SettingsLowMediumHighUltraAppliesWhen,
          "Low / Medium / High / Ultra — se aplica al abrir el próximo partido",
          "Low / Medium / High / Ultra. Applies when the next match opens"
          TranslationKey.Settings1To100MsEngineInterval,
          "1 a 100 ms — intervalo del motor, menor es más suave pero más batería",
          "1 to 100 ms engine interval. Lower is smoother but drains more battery"
          TranslationKey.SettingsShowXG, "Mostrar xG", "Show xG"
          TranslationKey.SettingsShowsExpectedGoalsOverTheScoreboard,
          "Superpone expected goals en el marcador",
          "Shows expected goals over the scoreboard"
          TranslationKey.SettingsShowPossession, "Mostrar posesión", "Show possession"
          TranslationKey.SettingsPossessionBarPerTeamInThe,
          "Barra de posesión por equipo en el header",
          "Possession bar per team in the header"
          TranslationKey.SettingsShowOverlays, "Mostrar overlays", "Show overlays"
          TranslationKey.SettingsTacticalLayersAndArrowsTurnOff,
          "Capas tácticas y flechas — desactivar limpia la vista",
          "Tactical layers and arrows. Turn off for a cleaner view"
          TranslationKey.SettingsSound, "Sonido", "Sound"
          TranslationKey.SettingsWhistleAndCrowdEffectsNeedsAudio,
          "Efectos de silbato y ambiente — requiere audio",
          "Whistle and crowd effects. Needs audio"
          TranslationKey.SettingsPauseOnGoal, "Pausa en gol", "Pause on goal"
          TranslationKey.SettingsStopsPlaybackWhenAGoalIs,
          "Detiene la reproducción al marcar — ideal para celebrar",
          "Stops playback when a goal is scored, ideal for celebrating"
          TranslationKey.SettingsPauseOnRedCard, "Pausa en roja", "Pause on red card"
          TranslationKey.SettingsStopsOnARedCardSo,
          "Detiene al ver tarjeta roja — no te pierdas la polémica",
          "Stops on a red card so you don't miss the drama"
          TranslationKey.SettingsDaysBetweenAutosaves, "Días entre autoguardado", "Days between autosaves"
          TranslationKey.Settings1To30HowManyWorld,
          "1 a 30 — cada cuántos días de mundo se guarda la carrera",
          "1 to 30. How many world days pass between career saves"
          TranslationKey.SettingsNewsFrequency, "Frecuencia de noticias", "News frequency"
          TranslationKey.SettingsLowNormalHighControlsHowNoisy,
          "Low / Normal / High — controla ruido en el inbox",
          "Low / Normal / High. Controls how noisy the inbox is"
          TranslationKey.SettingsGroupInbox, "Agrupar inbox", "Group inbox"
          TranslationKey.SettingsGroupsMessagesByTopicToAvoid,
          "Agrupa mensajes por tema para no saturar",
          "Groups messages by topic to avoid clutter"
          TranslationKey.SettingsTutorial, "Tutorial", "Tutorial"
          TranslationKey.SettingsShowsContextualHintsUntilYouKnow,
          "Muestra ayudas contextuales hasta que domines la UI",
          "Shows contextual hints until you know the UI"
          TranslationKey.SettingsClassic, "Clásico", "Classic"
          TranslationKey.SettingsRealistic, "Realista", "Realistic"
          TranslationKey.SettingsArcade, "Arcade", "Arcade"
          TranslationKey.SettingsCustom, "Personalizada", "Custom"
          TranslationKey.SettingsDifficultyPreset, "Preset dificultad", "Difficulty preset"
          TranslationKey.SettingsClSicoDefaultsRealistaLowersShot,
          "Clásico = defaults, Realista baja tiro, Arcade sube velocidad — Custom desbloquea sliders",
          "Clásico = defaults, Realista lowers shot power, Arcade raises speed. Custom unlocks the sliders"
          TranslationKey.SettingsRefereeStrictness, "Rigor arbitral", "Referee strictness"
          TranslationKey.Settings0LenientTo3StrictScales,
          "0 laxo a 3 estricto — escala probabilidad de falta y severidad de tarjeta",
          "0 lenient to 3 strict. Scales foul chance and card severity"
          TranslationKey.SettingsInjuryFrequency, "Frecuencia lesiones", "Injury frequency"
          TranslationKey.Settings0NeverTo3FrequentMultiplies,
          "0 nunca a 3 frecuente — multiplica InjuryFreq en motor",
          "0 never to 3 frequent. Multiplies InjuryFreq in the engine"
          TranslationKey.SettingsFatigueFactor, "Factor fatiga", "Fatigue factor"
          TranslationKey.Settings0NoFatigueTo3Extreme,
          "0 sin fatiga a 3 extremo — afecta percepción y condición además de velocidad",
          "0 no fatigue to 3 extreme. Affects perception and condition, not just speed"
          TranslationKey.SettingsWeatherOn, "Clima activo", "Weather on"
          TranslationKey.SettingsTurnsOnWindAndRainAffects,
          "Activa viento/lluvia — afecta la resistencia del aire y la visibilidad",
          "Turns on wind and rain. Affects air drag and visibility"
          TranslationKey.SettingsHomeAdvantage, "Ventaja local", "Home advantage"
          TranslationKey.Settings0NoneTo2DoubledScales,
          "0 nula a 2 doblada — escala HomeCardBonus",
          "0 none to 2 doubled. Scales HomeCardBonus"
          TranslationKey.SettingsSprintSpeedBalance, "Vel. sprint (Balance)", "Sprint speed (Balance)"
          TranslationKey.Settings611MSEditsMovement,
          "6-11 m/s — toca Movement.SprintSpeed, visible siempre pero editable solo en Custom",
          "6-11 m/s. Edits Movement.SprintSpeed, always visible but editable only in Custom"
          TranslationKey.SettingsThePresetControlsTheseValuesSwitch,
          "Preset controla estos valores — cambia a Custom para editar. Balance efectivo mostrado como lectura.",
          "The preset controls these values. Switch to Custom to edit. Effective balance is shown read-only."
          TranslationKey.SettingsEffectiveBalanceReadOnly,
          "Balance efectivo (solo lectura)",
          "Effective balance (read-only)"
          TranslationKey.SettingsAINoise, "Ruido IA", "AI noise"
          TranslationKey.Settings0ExactTo1FullyBiased,
          "0 exacto a 1 sesgo total — alimenta ScoutConfig.AiReportNoise y NoiseByAbility",
          "0 exact to 1 fully biased. Feeds ScoutConfig.AiReportNoise and NoiseByAbility"
          TranslationKey.SettingsMemoryHalfLife, "Half-life memoria", "Memory half-life"
          TranslationKey.Settings130DaysHalfLifeOf,
          "1-30 días — media vida del recuerdo rival, antes de RivalPruneAfterDays",
          "1-30 days. Half-life of rival memory, before RivalPruneAfterDays"
          TranslationKey.SettingsMinimumConfidence, "Confianza mínima", "Minimum confidence"
          TranslationKey.Settings01ThresholdBelowItNothing,
          "0-1 umbral — bajo esto no se reporta, afecta CounterConfig.SignatureChangePenalty",
          "0-1 threshold. Below it nothing is reported, affects CounterConfig.SignatureChangePenalty"
          TranslationKey.SettingsUnlockEngineEditor, "Desbloquear editor motor", "Unlock engine editor"
          TranslationKey.SettingsOpensTheRawBalanceConfigEditorFor,
          "Permite abrir el editor crudo de BalanceConfig — solo depuración, sin validación extra",
          "Opens the raw BalanceConfig editor. For debugging only, no extra validation"
          TranslationKey.SettingsShowDebug, "Mostrar debug", "Show debug"
          TranslationKey.SettingsOverlaysIDsAndTicksUsefulFor,
          "Superpone IDs y ticks — útil para QA, ruidoso para juego normal",
          "Overlays IDs and ticks. Useful for QA, noisy for normal play"
          TranslationKey.SettingsLogLevel, "Nivel de log", "Log level"
          TranslationKey.SettingsSilentNormalVerboseControlsLogLevelAnd,
          "Silent/Normal/Verbose — controla LogLevel y verbosidad del pipeline de mods",
          "Silent/Normal/Verbose. Controls LogLevel and mod pipeline verbosity"
          TranslationKey.SettingsTurnOnToEditTheEngine,
          "Activa para editar motor — desbloquea los deslizadores de BalanceConfig. Cambios requieren Custom preset.",
          "Turn on to edit the engine. Unlocks the BalanceConfig sliders. Changes need the Custom preset."
          TranslationKey.SettingsEngineEditorUnlockedChangesAffectThe,
          "Editor motor desbloqueado — cambios afectan toda la simulación",
          "Engine editor unlocked. Changes affect the whole simulation"
          TranslationKey.SettingsBalanceConfigValidationErrors,
          "Errores de validación BalanceConfig",
          "BalanceConfig validation errors"
          TranslationKey.Settings020MS981,
          "0-20 m/s² — 9.81 real, 0 flota, >20 cae como piedra",
          "0-20 m/s². 9.81 is real, 0 floats, above 20 drops like a stone"
          TranslationKey.SettingsAirDragAtHighSpeedAbout,
          "Resistencia del aire a alta velocidad (≈0,2) — menor = tiros que conservan más velocidad",
          "Air drag at high speed (about 0.2). Lower means shots keep more speed"
          TranslationKey.Settings01BounceAbove1Creates,
          "0-1 rebote — >1 crea energía, 0 no rebota",
          "0-1 bounce. Above 1 creates energy, 0 does not bounce"
          TranslationKey.Settings512MSTopSpeed,
          "5-12 m/s — Velocidad punta, 8.5 default",
          "5-12 m/s. Top speed, 8.5 default"
          TranslationKey.Settings0510MS4,
          "0.3-3 s — tiempo de arranque, 1 default",
          "0.3-3 s. Sprint time constant, 1 default"
          TranslationKey.Settings0151Default0,
          "0.1-5 — 1 default, 0.1 rígido, 5 aleatorio",
          "0.1-5. 1 default, 0.1 rigid, 5 random"
          TranslationKey.Settings01BasePassQuality0,
          "0-1 calidad base de pase — 0.7 default",
          "0-1 base pass quality. 0.7 default"
          TranslationKey.Settings05MaxGoalDeficitFor,
          "0-5 déficit máx para urgencia — 2 default",
          "0-5 max goal deficit for urgency. 2 default"
          TranslationKey.Settings01DirectiveHysteresis008,
          "0-1 histéresis directiva — 0.08 default, >1 nunca cambia",
          "0-1 directive hysteresis. 0.08 default, above 1 never changes"
          TranslationKey.Settings01YellowCardChanceFor,
          "0-1 prob. amarilla por falta temeraria — 0.85 default",
          "0-1 yellow card chance for a reckless foul. 0.85 default"
          TranslationKey.Settings01RedCardChanceFor,
          "0-1 prob. roja por fuerza excesiva — 0.7 default",
          "0-1 red card chance for excessive force. 0.7 default"
          TranslationKey.Settings01HomeCardBias0,
          "0-1 sesgo local tarjeta — 0.05 default",
          "0-1 home card bias. 0.05 default"
          TranslationKey.SettingsBallPhysicsAndShooting, "Ball — física y tiro", "Ball: physics and shooting"
          TranslationKey.SettingsMovementSpeedAndAcceleration,
          "Movement — velocidad y aceleración",
          "Movement: speed and acceleration"
          TranslationKey.SettingsActionsDecisionsAndFouls,
          "Actions — decisiones y faltas",
          "Actions: decisions and fouls"
          TranslationKey.SettingsTeamUrgencyAndHysteresis,
          "Team — urgencia e histéresis",
          "Team: urgency and hysteresis"
          TranslationKey.SettingsRefereeCardsAndHomeBias,
          "Referee — tarjetas y sesgo local",
          "Referee: cards and home bias"
          TranslationKey.SettingsRestoreDefaultBalance, "Restaurar Balance por defecto", "Restore default Balance"
          TranslationKey.SettingsPasteExportedJSONHereToImport,
          "Pega JSON exportado aquí para importar...",
          "Paste exported JSON here to import..."
          TranslationKey.SettingsExport, "Exportar", "Export"
          TranslationKey.SettingsImport, "Importar", "Import"
          TranslationKey.SettingsExportCopiesJSONToTheClipboard,
          "Export copia JSON al portapapeles y al log; Import valida y notifica error si falla.",
          "Export copies JSON to the clipboard and the log. Import validates and reports an error if it fails."
          TranslationKey.SettingsActive, "Activo", "Active"
          TranslationKey.SettingsInactive, "Inactivo", "Inactive"
          TranslationKey.SettingsReloadMods, "Recargar Mods", "Reload mods"
          TranslationKey.SettingsOpenModsFolder, "Abrir carpeta Mods", "Open mods folder"
          TranslationKey.SettingsModsFolder, "Carpeta Mods", "Mods folder"
          TranslationKey.SettingsLoadErrors, "Errores de carga", "Load errors"
          TranslationKey.SettingsNoModsConfiguredAddFoldersIn,
          "No hay mods configurados — añade carpetas en Data/Mods o usa el Editor de Mods.",
          "No mods configured. Add folders in Data/Mods or use the Mod Editor."
          TranslationKey.SettingsDataAndMods, "Datos y mods", "Data and mods"
          TranslationKey.SettingsUnsavedChanges, "● Cambios sin guardar", "● Unsaved changes"
          TranslationKey.SettingsSynced, "✓ Sincronizado", "✓ Synced"
          TranslationKey.SettingsSearchSettingsEGThemeSound,
          "Buscar ajustes... (ej: tema, sonido)",
          "Search settings... (e.g. theme, sound)"
          TranslationKey.SettingsGlobalCareer, "Global · Carrera", "Global · Career"
          TranslationKey.SettingsReset, "Restablecer", "Reset"
          TranslationKey.SettingsUndo, "Deshacer", "Undo"
          TranslationKey.SettingsRedo, "Rehacer", "Redo"
          TranslationKey.SettingsCategories, "Categorías", "Categories"
          TranslationKey.SettingsMatchViewer, "Partido — Visualización", "Match: Viewer"
          TranslationKey.SettingsTheseValuesFeedScoutConfigMemoryHalfLifeDaysMinConfidenceToReport,
          "Estos valores alimentan ScoutConfig (MemoryHalfLifeDays, MinConfidenceToReport, AiReportNoise) y CounterConfig — afectan cuánto recuerda el rival y cuánto se ajusta el plan previo.",
          "These values feed ScoutConfig (MemoryHalfLifeDays, MinConfidenceToReport, AiReportNoise) and CounterConfig. They control how much the rival remembers and how much the previous plan is adjusted."
          TranslationKey.SettingsAccent, "Acento", "Accent"
          TranslationKey.SettingsFont, "Fuente", "Font"
          TranslationKey.SettingsPlayback, "Vel. reprod.", "Playback"
          TranslationKey.SettingsAutosave, "Autoguardado", "Autosave"
          TranslationKey.SettingsNews, "Noticias", "News"
          TranslationKey.SettingsReferee, "Árbitro", "Referee"
          TranslationKey.SettingsInjuries, "Lesiones", "Injuries"
          TranslationKey.SettingsFatigue, "Fatiga", "Fatigue"
          TranslationKey.SettingsWeather, "Clima", "Weather"
          TranslationKey.SettingsHomeAdv, "Vent. local", "Home adv."
          TranslationKey.SettingsOverrideOn, "override activo", "override on"
          TranslationKey.SettingsNoOverride, "sin override", "no override"
          TranslationKey.SettingsMinConfidence, "Confianza mín.", "Min. confidence"
          TranslationKey.SettingsActiveMods, "Mods activos", "Active mods"
          TranslationKey.SettingsModOrder, "Orden Mods", "Mod order"
          TranslationKey.SettingsLiveSwatch, "Swatch en vivo", "Live swatch"
          TranslationKey.SettingsChangesVsDefault, "Cambios vs Default", "Changes vs default"
          TranslationKey.SettingsNoChangesEverythingAtDefaultValues,
          "Sin cambios — todo en valores por defecto",
          "No changes, everything at default values"
          TranslationKey.SettingsValidation, "Validación", "Validation"
          TranslationKey.SettingsQuickActions, "Acciones rápidas", "Quick actions"
          TranslationKey.SettingsSaveNow, "Guardar ahora", "Save now"
          TranslationKey.SettingsRestoreAll, "Restaurar todo", "Restore all"
          TranslationKey.SettingsPreview, "Vista previa", "Preview"
          TranslationKey.SettingsModRowDescription, "Mod {id} — orden {order}", "Mod {id}, order {order}"
          TranslationKey.SettingsActiveModsCount, "{count} activos", "{count} active"
          // Transfers page
          TranslationKey.TransferTabWatchlist, "Seguimiento", "Watchlist"
          TranslationKey.TransferTabIncoming, "Recibidas", "Incoming"
          TranslationKey.TransferTabOutgoing, "Enviadas", "Outgoing"
          TranslationKey.TransferTabHistory, "Historial", "History"
          TranslationKey.TransferColPos, "POS", "POS"
          TranslationKey.TransferColCa, "NIVEL", "CA"
          TranslationKey.TransferColCaPa, "NIVEL / POT.", "CA / PA"
          TranslationKey.TransferColFee, "Traspaso", "Fee"
          TranslationKey.TransferSearchPlaceholder, "Buscar jugadores...", "Search players..."
          TranslationKey.TransferFilterAll, "Todos", "All"
          TranslationKey.TransferFilterGk, "ARQ", "GK"
          TranslationKey.TransferFilterDef, "DEF", "DEF"
          TranslationKey.TransferFilterMid, "MED", "MID"
          TranslationKey.TransferFilterAtt, "DEL", "ATT"
          TranslationKey.TransferNoPlayersTitle, "No se encontraron jugadores", "No players found"
          TranslationKey.TransferNoPlayersSub,
          "Probá cambiar la búsqueda o los filtros",
          "Try adjusting your search or filters"
          TranslationKey.TransferNoSelectionTitle, "Ningún jugador seleccionado", "No player selected"
          TranslationKey.TransferNoSelectionSub,
          "Hacé clic en un jugador para ver sus detalles",
          "Click a player to view details"
          TranslationKey.TransferPlayerNotFoundTitle, "Jugador no encontrado", "Player not found"
          TranslationKey.TransferWatchlistEmptyTitle, "Tu lista de seguimiento está vacía", "Your watchlist is empty"
          TranslationKey.TransferWatchlistEmptySub,
          "Marcá jugadores en el mercado para seguirlos desde acá",
          "Star players in the market to track them here"
          TranslationKey.TransferNoIncomingTitle, "Sin ofertas recibidas", "No incoming offers"
          TranslationKey.TransferNoIncomingSub,
          "Otros clubes todavía no ofrecieron por tus jugadores",
          "Other clubs haven't made any offers for your players yet"
          TranslationKey.TransferNoOutgoingTitle, "Sin ofertas enviadas", "No outgoing offers"
          TranslationKey.TransferNoOutgoingSub,
          "Hacé una oferta desde el mercado para verla acá",
          "Make an offer from the market to see it here"
          TranslationKey.TransferNoHistoryTitle, "Sin historial de traspasos", "No transfer history"
          TranslationKey.TransferNoHistorySub,
          "Los traspasos completados aparecerán acá",
          "Completed deals will appear here"
          TranslationKey.TransferUnknown, "Desconocido", "Unknown"
          TranslationKey.TransferOnWatchlist, "En seguimiento", "On Watchlist"
          TranslationKey.TransferAddWatchlist, "Añadir a seguimiento", "Add to Watchlist"
          TranslationKey.TransferMakeOffer, "Hacer oferta", "Make Offer"
          TranslationKey.TransferNegotiationTitle, "Negociación de traspaso", "Transfer Negotiation"
          TranslationKey.TransferOfferedFee, "Traspaso ofrecido", "Offered Fee"
          TranslationKey.TransferMarketValue, "Valor de mercado", "Market Value"
          TranslationKey.TransferCapacity, "Capacidad de fichaje", "Transfer capacity"
          TranslationKey.TransferInsufficientBudget,
          "Presupuesto insuficiente: la oferta puede fallar",
          "Insufficient budget, the offer may fail"
          TranslationKey.TransferWaitingClub, "Esperando la respuesta del club...", "Waiting for club response..."
          TranslationKey.TransferWithdraw, "Retirar", "Withdraw"
          TranslationKey.TransferGiveUp, "Desistir", "Give Up"
          TranslationKey.TransferCounterOffer, "Contraoferta", "Counter Offer"
          TranslationKey.TransferCounterMade,
          "El club hace una contraoferta: {amount}",
          "Club counter-offered: {amount}"
          TranslationKey.TransferYourFee, "Tu traspaso", "Your Fee"
          TranslationKey.TransferCounter, "Contraoferta", "Counter"
          TranslationKey.TransferReject, "Rechazar", "Reject"
          TranslationKey.TransferAcceptCounter, "Aceptar contraoferta", "Accept Counter"
          TranslationKey.TransferWaitingPlayer,
          "El club aceptó: esperando la respuesta del jugador...",
          "Club accepted, waiting for the player's response..."
          TranslationKey.TransferFeeLabel, "Traspaso", "Transfer Fee"
          TranslationKey.TransferSalary, "Salario", "Salary"
          TranslationKey.TransferPlayerCurrentSalary, "Salario actual del jugador", "Player's Current"
          TranslationKey.TransferSalaryOffered, "Salario ofrecido", "Salary Offered"
          TranslationKey.TransferAbandon, "Abandonar", "Abandon"
          TranslationKey.TransferImproveSalary, "Mejorar salario", "Improve Salary"
          TranslationKey.TransferAgreed, "Traspaso acordado, procesando...", "Transfer agreed, processing..."
          TranslationKey.TransferContract, "Contrato", "Contract"
          TranslationKey.TransferYears, "{years} años", "{years} years"
          TranslationKey.TransferCollapsed, "Negociación rota: {reason}", "Negotiation collapsed: {reason}"
          TranslationKey.TransferDismiss, "Cerrar", "Dismiss"
          TranslationKey.TransferPreparing, "Preparando la negociación...", "Preparing negotiation..."
          TranslationKey.TransferAwaitingReply, "Esperá tu respuesta", "Awaiting your answer"
          TranslationKey.TransferStatusWaitingPlayer, "Esperá al jugador", "Waiting player"
          TranslationKey.TransferStatusAgreed, "Acordado", "Agreed"
          TranslationKey.TransferStatusCounter, "Contraoferta recibida", "Counter received"
          TranslationKey.TransferStatusApproaching, "Aproximación", "Approaching"
          TranslationKey.TransferStatusWaitingClub, "Esperá respuesta del club", "Waiting club response"
          TranslationKey.TransferStatusRejectedClub, "Rechazado por el club", "Rejected by club"
          TranslationKey.TransferStatusRejectedPlayer, "Rechazado por el jugador", "Rejected by player"
          TranslationKey.TransferStatusCollapsed, "Rota", "Collapsed"
          TranslationKey.TransferAccept, "Aceptar", "Accept"
          TranslationKey.TransferFrom, "de {club}", "from {club}"
          TranslationKey.TransferSeason, "Temporada {season}", "Season {season}"
          TranslationKey.TransferReviewTitle, "Oferta pendiente", "Offer pending review"
          TranslationKey.TransferReviewSub,
          "Revisá la oferta antes de enviarla al club",
          "Review the offer before sending it to the club"
          TranslationKey.TransferSendOffer, "Enviar oferta", "Send offer"
          // Home page
          TranslationKey.HomeCoachReading, "Lectura de juego", "Game reading"
          TranslationKey.HomeCoachRecord, "Historial contra vos", "Record against you"
          TranslationKey.HomeCoachPlan, "Cómo te va a jugar", "How he'll play you"
          TranslationKey.HomeCoachFirstMeeting, "Primer cruce", "First meeting"
          TranslationKey.HomeCoachRecordLine,
          "PJ {played} · G {won} · E {drawn} · P {lost}",
          "P {played} · W {won} · D {drawn} · L {lost}"
          TranslationKey.HomeStatPlayed, "PJ {played}", "Played {played}"
          TranslationKey.HomeStatPositionSub, "{points} pts · DG {gd}", "{points} pts · GD {gd}"
          TranslationKey.HomeStatFormRecord, "{won}G {drawn}E {lost}P", "{won}W {drawn}D {lost}L"
          TranslationKey.HomeTableGoalDiff, "DG", "GD"
          TranslationKey.HomeDismissNotification, "Descartar", "Dismiss"
          // Tactics page
          TranslationKey.TacticsAdviceWeak,
          "{name} no rinde en {role} ({stars}★)",
          "{name} looks off at {role} ({stars}★)"
          TranslationKey.TacticsAdviceTry, "Probar a {name} ({stars}★)", "Try {name} ({stars}★)"
          TranslationKey.TacticsPickHint,
          "Tocá un jugador del banco o del once y después un puesto para ubicarlo.",
          "Tap a player from the bench or the starting XI, then a position to place him."
          // Inbox, Squad and Scouting pages
          TranslationKey.InboxUnreadCount, "{count} sin leer", "{count} unread"
          TranslationKey.InboxSelectMessage, "Elegí un mensaje", "Select a message"
          TranslationKey.InboxSelectMessageHint,
          "Elegí un mensaje de la lista para leerlo",
          "Choose a message from the list to read it"
          TranslationKey.ScoutingNewAssignment, "NUEVO ENCARGO", "NEW ASSIGNMENT"
          TranslationKey.ScoutingNewAssignmentHint,
          "Elegí un jugador, un miembro del staff y confirmá costo y plazo.",
          "Pick a player and a staff member, then confirm cost and deadline."
          TranslationKey.ScoutingNoScout, "No hay scout disponible", "No scout available"
          TranslationKey.ScoutingNoScoutHint,
          "Contratá un scout o analista de reclutamiento para crear encargos.",
          "Hire a scout or recruitment analyst to create assignments."
          TranslationKey.ScoutingCostPlaceholder, "Costo", "Cost"
          TranslationKey.ScoutingDaysPlaceholder, "Días", "Days"
          TranslationKey.ScoutingCreateAssignment, "Crear encargo", "Create assignment"
          TranslationKey.ScoutingFreeAgent, "Libre", "Free agent"
          TranslationKey.ScoutingShortlist, "SHORTLIST", "SHORTLIST"
          TranslationKey.ScoutingShortlistEmpty, "Shortlist vacía", "Shortlist empty"
          TranslationKey.ScoutingShortlistEmptyHint,
          "Agregá jugadores desde el mercado o desde un informe listo.",
          "Add players from the market or from a finished report."
          TranslationKey.ScoutingConfidence, "Confianza {confidence}%", "Confidence {confidence}%"
          TranslationKey.ScoutingNoReport, "Sin informe", "No report"
          TranslationKey.ScoutingMakeOffer, "Abrir oferta", "Make offer"
          TranslationKey.ScoutingRemove, "Quitar", "Remove"
          TranslationKey.ScoutingAssignmentsTitle, "ENCARGOS E INFORMES", "ASSIGNMENTS AND REPORTS"
          TranslationKey.ScoutingNoAssignments, "Sin encargos", "No assignments"
          TranslationKey.ScoutingNoAssignmentsHint,
          "Elegí un objetivo y confirmá el primer encargo de scouting.",
          "Pick a target and confirm your first scouting assignment."
          TranslationKey.ScoutingTargetUnavailable, "Objetivo no disponible", "Target unavailable"
          TranslationKey.ScoutingScoutUnavailable, "Scout no disponible", "Scout unavailable"
          TranslationKey.ScoutingAssignmentLine,
          "{scout} · vence {due} · costo {cost}",
          "{scout} · due {due} · cost {cost}"
          TranslationKey.ScoutingNoReportYet,
          "Todavía no hay informe para este encargo.",
          "No report for this assignment yet."
          TranslationKey.ScoutingRanges,
          "Actual {low}–{high} · potencial {potentialLow}–{potentialHigh} · confianza {confidence}",
          "Current {low}–{high} · potential {potentialLow}–{potentialHigh} · confidence {confidence}"
          TranslationKey.ScoutingMarketWage, "Salario de mercado {low} – {high}", "Market wage {low} – {high}"
          TranslationKey.ScoutingEvidenceFormRising,
          "Forma en alza desde el inicio de la temporada",
          "Form rising since the season began"
          TranslationKey.ScoutingEvidenceFormFalling,
          "Forma a la baja desde el inicio de la temporada",
          "Form falling since the season began"
          TranslationKey.ScoutingEvidenceFormSteady, "Forma estable en la temporada", "Form steady this season"
          TranslationKey.ScoutingEvidenceAgeYoung,
          "Joven: su valoración todavía es una proyección",
          "Young: the rating is still a projection"
          TranslationKey.ScoutingEvidenceAgePrime, "En plenitud de edad", "In his prime"
          TranslationKey.ScoutingEvidenceAgeVeteran,
          "Veterano: el declive es la pregunta",
          "Veteran: decline is the question"
          TranslationKey.ScoutingEvidenceFitOn, "Encaja en la posición buscada", "Fits the position sought"
          TranslationKey.ScoutingEvidenceFitOff, "Fuera de la posición buscada", "Out of the position sought"
          TranslationKey.ScoutingEvidenceAcademyAbove,
          "Esta academia produce talento por encima del promedio",
          "This academy produces above-average talent"
          TranslationKey.ScoutingEvidenceAcademyBelow,
          "Esta academia produce talento por debajo del promedio",
          "This academy produces below-average talent"
          // ModEditor page
          TranslationKey.ModEditorAddCompetition, "Agregar competición", "Add competition"
          TranslationKey.ModEditorAddCup, "Agregar copa", "Add cup"
          TranslationKey.ModEditorAddDivision, "Agregar división", "Add division"
          TranslationKey.ModEditorAddToSquad, "Agregar al plantel", "Add to squad"
          TranslationKey.ModEditorAdvancedOptions, "Opciones avanzadas", "Advanced options"
          TranslationKey.ModEditorAge, "Edad", "Age"
          TranslationKey.ModEditorAuthor, "Autor", "Author"
          TranslationKey.ModEditorAuthorPlaceholder, "Tu nombre", "Your name"
          TranslationKey.ModEditorAutomatic, "Automática", "Automatic"
          TranslationKey.ModEditorBaseCopyDetail,
          "El original queda intacto: tu mod lo reemplaza mientras esté activo.",
          "The original stays intact: your mod overrides it while active."
          TranslationKey.ModEditorBaseCopyMany, "{count} copias del mundo base", "{count} base-world copies"
          TranslationKey.ModEditorBaseCopyOne, "{count} copia del mundo base", "{count} base-world copy"
          TranslationKey.ModEditorBaseCopyTip, "Copia del mundo base", "Copy of the base world"
          TranslationKey.ModEditorBaseCopyTitle, "Editar una copia del mundo base", "Edit a copy of the base world"
          TranslationKey.ModEditorBaseCopyVerb, "Editar una copia →", "Edit a copy →"
          TranslationKey.ModEditorChecking, "Revisando como lo carga el juego...", "Checking as the game loads it..."
          TranslationKey.ModEditorClubMany, "{count} clubes", "{count} clubs"
          TranslationKey.ModEditorClubOne, "{count} club", "{count} club"
          TranslationKey.ModEditorClubs, "Clubes", "Clubs"
          TranslationKey.ModEditorClubsHeader, "Clubes", "Clubs"
          TranslationKey.ModEditorCode, "Código", "Code"
          TranslationKey.ModEditorCodeFixedHelp,
          "Fijo: identifica al país que reemplazás.",
          "Fixed: it identifies the country you override."
          TranslationKey.ModEditorCodeHelp, "Tres letras, único.", "Three letters, unique."
          TranslationKey.ModEditorCompetitionMany, "{count} competiciones", "{count} competitions"
          TranslationKey.ModEditorCompetitionOne, "{count} competición", "{count} competition"
          TranslationKey.ModEditorConfederation, "Confederación", "Confederation"
          TranslationKey.ModEditorContent, "Contenido", "Content"
          TranslationKey.ModEditorCopyOf, "Copia de {mod}", "Copy of {mod}"
          TranslationKey.ModEditorCountries, "Países", "Countries"
          TranslationKey.ModEditorCountry, "País", "Country"
          TranslationKey.ModEditorCountryMany, "{count} países", "{count} countries"
          TranslationKey.ModEditorCountryOne, "{count} país", "{count} country"
          TranslationKey.ModEditorCup, "Copa", "Cup"
          TranslationKey.ModEditorCupMany, "{count} copas", "{count} cups"
          TranslationKey.ModEditorCupOne, "{count} copa", "{count} cup"
          TranslationKey.ModEditorCups, "Copas", "Cups"
          TranslationKey.ModEditorCupsHelp,
          "Copas por eliminación directa entre los clubes del país.",
          "Knockout cups between the country's clubs."
          TranslationKey.ModEditorDefaultCompName, "Copa continental", "Continental cup"
          TranslationKey.ModEditorDefaultCupName, "Copa nacional", "National cup"
          TranslationKey.ModEditorDefending, "Defensa", "Defending"
          TranslationKey.ModEditorDefinedPlayerMany, "{count} jugadores definidos", "{count} defined players"
          TranslationKey.ModEditorDefinedPlayerOne, "{count} jugador definido", "{count} defined player"
          TranslationKey.ModEditorDefinedPlayers, "Jugadores definidos", "Defined players"
          TranslationKey.ModEditorDeleteClub, "Borrar club (se puede deshacer)", "Delete club (can be undone)"
          TranslationKey.ModEditorDescription, "Descripción", "Description"
          TranslationKey.ModEditorDetailsComplete, "Datos del mod completos", "Mod details complete"
          TranslationKey.ModEditorDetailsIntro,
          "Cómo se presenta tu mod en la lista de mods del juego.",
          "How your mod appears in the game's mod list."
          TranslationKey.ModEditorDetailsMissing, "Faltan datos del mod", "Mod details missing"
          TranslationKey.ModEditorDetailsMissingHelp,
          "Completá nombre, identificador y versión en Datos del mod.",
          "Fill in name, ID and version under Mod details."
          TranslationKey.ModEditorDivision, "División", "Division"
          TranslationKey.ModEditorDivisionMany, "{count} divisiones", "{count} divisions"
          TranslationKey.ModEditorDivisionName, "División {n}", "Division {n}"
          TranslationKey.ModEditorDivisionOne, "{count} división", "{count} division"
          TranslationKey.ModEditorDrawPoints, "Pts. empate", "Draw pts"
          TranslationKey.ModEditorEditVerb, "Editar →", "Edit →"
          TranslationKey.ModEditorExtraDependencies, "Dependencias extra", "Extra dependencies"
          TranslationKey.ModEditorExtraDependenciesHelp,
          "Identificadores de otros mods, separados por coma. Los mods que tu mod modifica se agregan solos.",
          "Other mod IDs, separated by commas. Mods yours overrides are added automatically."
          TranslationKey.ModEditorFirstNames, "Nombres", "First names"
          TranslationKey.ModEditorFoot, "Pie", "Foot"
          TranslationKey.ModEditorFootAuto, "Auto", "Auto"
          TranslationKey.ModEditorFootBoth, "Ambidiestro", "Both"
          TranslationKey.ModEditorFootLeft, "Zurdo", "Left"
          TranslationKey.ModEditorFootRight, "Diestro", "Right"
          TranslationKey.ModEditorFootballCulture, "Cultura futbolística", "Football culture"
          TranslationKey.ModEditorFootballCultureHelp,
          "Qué filosofías aprenden sus entrenadores, en proporción a su peso, y qué cualidades forman sus canteras.",
          "Which philosophies its coaches learn, in proportion to their weight, and which qualities its academies develop."
          TranslationKey.ModEditorFormat, "Formato", "Format"
          TranslationKey.ModEditorFormatHelp, "Formato avanzado escrito a mano.", "Hand-written advanced format."
          TranslationKey.ModEditorFullName, "Nombre y apellido", "Full name"
          TranslationKey.ModEditorGo, "Ir", "Go to"
          TranslationKey.ModEditorIdentity, "Identidad", "Identity"
          TranslationKey.ModEditorIdentityHelp,
          "Los entrenadores que salen del club tienden a jugar así.",
          "Coaches who come through the club lean to this football."
          TranslationKey.ModEditorIfLevel, "Si hay empate", "If level"
          TranslationKey.ModEditorImportLabel, "{code} · {name} ({mod})", "{code} · {name} ({mod})"
          TranslationKey.ModEditorImportPlaceholder, "+ Importar país", "+ Import country"
          TranslationKey.ModEditorInternational, "Internacional", "International"
          TranslationKey.ModEditorInternationalHelp,
          "Torneos entre clubes de distintos países. El formato sigue la sintaxis del juego; Publicar te avisa si algo no es válido.",
          "Tournaments between clubs from different countries. The format follows the game's syntax; Publish tells you if something is invalid."
          TranslationKey.ModEditorInternationalTitle, "Competiciones internacionales", "International competitions"
          TranslationKey.ModEditorIssueMany, "{count} problemas para resolver", "{count} issues to fix"
          TranslationKey.ModEditorIssueOne, "{count} problema para resolver", "{count} issue to fix"
          TranslationKey.ModEditorIssuesHelp,
          "Cada uno lleva al lugar donde se corrige.",
          "Each one takes you to where it is fixed."
          TranslationKey.ModEditorKit, "Camiseta", "Kit"
          TranslationKey.ModEditorKitAutoHelp,
          "Automática según el nombre. Elegí un color o un diseño para fijarla.",
          "Automatic from the name. Pick a colour or a pattern to fix it."
          TranslationKey.ModEditorLastNames, "Apellidos", "Last names"
          TranslationKey.ModEditorLeague, "Liga", "League"
          TranslationKey.ModEditorLeagues, "Ligas", "Leagues"
          TranslationKey.ModEditorLegSingle, "Partido único", "Single match"
          TranslationKey.ModEditorLegTwo, "Ida y vuelta", "Two legs"
          TranslationKey.ModEditorLevel, "Nivel", "Level"
          TranslationKey.ModEditorLibrary, "Biblioteca", "Library"
          TranslationKey.ModEditorLineAttack, "DEL", "ATT"
          TranslationKey.ModEditorLineDefence, "DEF", "DEF"
          TranslationKey.ModEditorLineGoalkeeper, "ARQ", "GK"
          TranslationKey.ModEditorLineMidfield, "MED", "MID"
          TranslationKey.ModEditorLoadPriority, "Prioridad de carga", "Load priority"
          TranslationKey.ModEditorLoadPriorityHelp,
          "Entre mods que no dependen entre sí, el número más alto se carga después.",
          "Between mods that do not depend on each other, the higher number loads later."
          TranslationKey.ModEditorLoadsClean, "Se carga sin problemas", "Loads without problems"
          TranslationKey.ModEditorLoadsCleanHelp,
          "El juego lo puede cargar y generar un mundo con él.",
          "The game can load it and build a world from it."
          TranslationKey.ModEditorMainColour, "Color principal", "Main colour"
          TranslationKey.ModEditorMainMenu, "Menú principal", "Main menu"
          TranslationKey.ModEditorModDetails, "Datos del mod", "Mod details"
          TranslationKey.ModEditorName, "Nombre", "Name"
          TranslationKey.ModEditorNameHeader, "Nombre", "Name"
          TranslationKey.ModEditorNames, "Nombres", "Names"
          TranslationKey.ModEditorNamesHelp,
          "Con estos nombres se generan los jugadores que no definiste a mano. Separados por coma.",
          "Players you did not define by hand are generated from these names. Separate them with commas."
          TranslationKey.ModEditorNat, "Nac.", "Nat."
          TranslationKey.ModEditorNewClub, "Club nuevo", "New club"
          TranslationKey.ModEditorNewClubIn, "Club nuevo en {division}", "New club in {division}"
          TranslationKey.ModEditorNewCountry, "País nuevo", "New country"
          TranslationKey.ModEditorNewPlayer, "Jugador nuevo", "New player"
          TranslationKey.ModEditorNewWorldDescription,
          "Empezá de cero y armá países, ligas y clubes propios.",
          "Start from scratch with your own countries, leagues and clubs."
          TranslationKey.ModEditorNewWorldTitle, "Mundo nuevo", "New world"
          TranslationKey.ModEditorNoClubsHint, "Sin clubes: agregá con +", "No clubs: add with +"
          TranslationKey.ModEditorNoCountries,
          "Sin países. Creá uno con + o traé uno instalado.",
          "No countries. Create one with + or bring in an installed one."
          TranslationKey.ModEditorNoModsYet,
          "Todavía no publicaste ningún mod. Lo que publiques aparece acá.",
          "You have not published a mod yet. What you publish shows up here."
          TranslationKey.ModEditorNone, "Ninguna", "None"
          TranslationKey.ModEditorPace, "Velocidad", "Pace"
          TranslationKey.ModEditorPackageId, "Identificador", "Package ID"
          TranslationKey.ModEditorPackageIdHelp,
          "Único y estable: si lo cambiás, el juego lo trata como otro mod.",
          "Unique and stable: changing it makes the game treat it as another mod."
          TranslationKey.ModEditorPasteHelp,
          "Nombre, puesto, edad, media, potencial, pie y nacionalidad, separados por punto y coma o coma. Los últimos tres son opcionales.",
          "Name, position, age, rating, potential, foot and nationality, separated by semicolons or commas. The last three are optional."
          TranslationKey.ModEditorPastePlaceholder,
          "Lionel Ejemplo; ST; 24; 82; 90; Zurdo; ARG",
          "Lionel Example; ST; 24; 82; 90; Left; ARG"
          TranslationKey.ModEditorPasteReport,
          "Jugadores agregados: {report}. Las líneas sin nombre, puesto válido, edad y media se saltean.",
          "Players added: {report}. Lines without a name, valid position, age and rating are skipped."
          TranslationKey.ModEditorPasteSquad, "Pegar un plantel desde una planilla", "Paste a squad from a spreadsheet"
          TranslationKey.ModEditorPattern, "Diseño", "Pattern"
          TranslationKey.ModEditorPatternHalves, "Mitades", "Halves"
          TranslationKey.ModEditorPatternHoops, "Aros", "Hoops"
          TranslationKey.ModEditorPatternPlain, "Liso", "Plain"
          TranslationKey.ModEditorPatternSash, "Banda", "Sash"
          TranslationKey.ModEditorPatternStripes, "Rayas", "Stripes"
          TranslationKey.ModEditorPhysique, "Físico", "Physique"
          TranslationKey.ModEditorPickClub, "Elegí un club", "Pick a club"
          TranslationKey.ModEditorPickClubHelp,
          "Editá su nombre, división, camiseta y plantel.",
          "Edit its name, division, kit and squad."
          TranslationKey.ModEditorPickCountry, "Elegí o creá un país", "Pick or create a country"
          TranslationKey.ModEditorPickCountryHelp,
          "Un país tiene divisiones, clubes, copas y los nombres de sus jugadores.",
          "A country holds divisions, clubs, cups and its players' names."
          TranslationKey.ModEditorPlayer, "Jugador", "Player"
          TranslationKey.ModEditorPlayerMany, "{count} jugadores", "{count} players"
          TranslationKey.ModEditorPlayerOne, "{count} jugador", "{count} player"
          TranslationKey.ModEditorPos, "Puesto", "Pos"
          TranslationKey.ModEditorPotential, "Potencial", "Potential"
          TranslationKey.ModEditorPublish, "Publicar", "Publish"
          TranslationKey.ModEditorPublishAndPlay, "Publicar y jugar", "Publish and play"
          TranslationKey.ModEditorPublishAndPlayHelp,
          "\"Publicar y jugar\" lo activa y recarga el contenido.",
          "\"Publish and play\" enables it and reloads content."
          TranslationKey.ModEditorPublishIntro,
          "Se revisa igual que cuando el juego carga los mods, así no hay sorpresas al empezar una carrera.",
          "Checked exactly as the game loads mods, so starting a career holds no surprises."
          TranslationKey.ModEditorPublishOnly, "Solo publicar", "Publish only"
          TranslationKey.ModEditorPublishedDisabled,
          "Publicado en la carpeta Mods ({file}). Activalo en Ajustes › Datos para jugarlo.",
          "Published to the Mods folder ({file}). Enable it under Settings › Data to play it."
          TranslationKey.ModEditorPublishedEnabled,
          "Publicado y activado: tu próxima carrera ya juega con este mundo. ({file})",
          "Published and enabled: your next career already plays with this world. ({file})"
          TranslationKey.ModEditorPyramidHelp,
          "La pirámide de arriba hacia abajo: el nivel 1 es la máxima categoría. Cada club elige su división en Clubes.",
          "The pyramid from top to bottom: level 1 is the top flight. Each club picks its division under Clubs."
          TranslationKey.ModEditorRating, "Media", "Rating"
          TranslationKey.ModEditorRedo, "Rehacer", "Redo"
          TranslationKey.ModEditorRemove, "Quitar", "Remove"
          TranslationKey.ModEditorRemoveCountry, "Quitar país", "Remove country"
          TranslationKey.ModEditorRemoveCountryNew,
          "Se borran sus ligas, clubes y jugadores. Podés deshacerlo.",
          "Its leagues, clubs and players are deleted. You can undo it."
          TranslationKey.ModEditorRemoveCountryOverride,
          "El país original del juego vuelve a usarse.",
          "The game's original country is used again."
          TranslationKey.ModEditorRemoveCountryTitle, "Quitar este país del mod", "Remove this country from the mod"
          TranslationKey.ModEditorRemoveCup, "Quitar copa", "Remove cup"
          TranslationKey.ModEditorRemoveLeague, "Quitar liga", "Remove league"
          TranslationKey.ModEditorRemovePlayer, "Quitar jugador", "Remove player"
          TranslationKey.ModEditorReputation, "Reputación", "Reputation"
          TranslationKey.ModEditorReputationAuto,
          "Automática: sale de su división y su lugar en la tabla.",
          "Automatic: it follows its division and league standing."
          TranslationKey.ModEditorReputationManual,
          "Pesa en fichajes, presupuesto y lo que esperan los hinchas.",
          "It weighs on transfers, budget and what fans expect."
          TranslationKey.ModEditorResumeDescription,
          "Volvé exactamente a donde lo dejaste.",
          "Pick up exactly where you left off."
          TranslationKey.ModEditorResumeTitle, "Seguir con el borrador", "Continue draft"
          TranslationKey.ModEditorSearchClub, "Buscar club...", "Search club..."
          TranslationKey.ModEditorSearchPlayer, "Buscar jugador...", "Search player..."
          TranslationKey.ModEditorSecondColour, "Color secundario", "Second colour"
          TranslationKey.ModEditorSquad, "Plantel", "Squad"
          TranslationKey.ModEditorSquadDefined,
          "{count} definidos a mano. Lo que falte se genera al empezar la carrera.",
          "{count} defined by hand. Whatever is missing is generated when a career starts."
          TranslationKey.ModEditorStatusDraft, "Borrador guardado · sin publicar", "Draft saved · not published"
          TranslationKey.ModEditorStatusNoChanges, "Sin cambios", "No changes"
          TranslationKey.ModEditorStatusPublishFailed, "Falló la publicación", "Publish failed"
          TranslationKey.ModEditorStatusPublished, "Publicado", "Published"
          TranslationKey.ModEditorSummaryClubs, "{count} clubes", "{count} clubs"
          TranslationKey.ModEditorSummaryCompetitions,
          "{count} competiciones internacionales",
          "{count} international competitions"
          TranslationKey.ModEditorSummaryCountries, "{count} países", "{count} countries"
          TranslationKey.ModEditorSummaryCups, "{count} copas", "{count} cups"
          TranslationKey.ModEditorSummaryPlayers, "{count} jugadores", "{count} players"
          TranslationKey.ModEditorTechnique, "Técnica", "Technique"
          TranslationKey.ModEditorTieAwayGoals, "Gol de visitante", "Away goals"
          TranslationKey.ModEditorTieExtraTime, "Alargue y penales", "Extra time, then penalties"
          TranslationKey.ModEditorTiePenalties, "Penales", "Penalties"
          TranslationKey.ModEditorTieReplay, "Desempate en cancha neutral", "Replay at a neutral ground"
          TranslationKey.ModEditorTierContinental, "Continental", "Continental"
          TranslationKey.ModEditorTierEstablished, "Establecido", "Established"
          TranslationKey.ModEditorTierGiant, "Gigante", "Giant"
          TranslationKey.ModEditorTierModest, "Modesto", "Modest"
          TranslationKey.ModEditorTierNational, "Grande nacional", "National force"
          TranslationKey.ModEditorTies, "Llaves", "Ties"
          TranslationKey.ModEditorTournaments, "Torneos", "Tournaments"
          TranslationKey.ModEditorUndo, "Deshacer", "Undo"
          TranslationKey.ModEditorUntitledMod, "Mod sin nombre", "Untitled mod"
          TranslationKey.ModEditorVersion, "Versión", "Version"
          TranslationKey.ModEditorVersionHelp, "Subila cuando publiques cambios.", "Raise it when you publish changes."
          TranslationKey.ModEditorWinPoints, "Pts. victoria", "Win pts"
          TranslationKey.ModEditorWorkshopIntro,
          "Creá tu propio mundo: países, ligas, clubes, camisetas y jugadores. Lo que publiques se juega en tu próxima carrera.",
          "Build your own world: countries, leagues, clubs, kits and players. What you publish is played in your next career."
          TranslationKey.ModEditorWorkshopTitle, "Taller de mods", "Mod workshop"
          TranslationKey.ModEditorWorldPlaceholder, "Mi mundo", "My World"
          TranslationKey.ModEditorYourModsDetail,
          "Paquetes en la carpeta Mods. Al publicarlos de nuevo se reemplaza la versión instalada.",
          "Packages in the Mods folder. Publishing again replaces the installed version."
          TranslationKey.ModEditorYourModsTitle, "Tus mods", "Your mods"
          // News, Board, Calendar, Finances, Jobs and Setup pages
          TranslationKey.CalendarViewMonth, "Mes", "Month"
          TranslationKey.CalendarViewAgenda, "Agenda", "Agenda"
          TranslationKey.CalendarDatePast, "Resultados", "Results"
          TranslationKey.CalendarDateFuture, "Próximos", "Upcoming"
          TranslationKey.CalendarDateAll, "Todos", "All"
          TranslationKey.CalendarTeam, "Equipo", "Team"
          TranslationKey.CalendarMyTeam, "Mi equipo", "My team"
          TranslationKey.CalendarAllTeams, "Todos los equipos", "All teams"
          TranslationKey.CalendarCompetition, "Competición", "Competition"
          TranslationKey.CalendarAllCompetitions, "Todas las competiciones", "All competitions"
          TranslationKey.CalendarPreviousMonth, "Mes anterior", "Previous month"
          TranslationKey.CalendarNextMonth, "Mes siguiente", "Next month"
          TranslationKey.CalendarNoFixtures, "No hay partidos con este filtro.", "No fixtures match this filter."
          TranslationKey.CalendarNoFixturesSub, "Probá con otro filtro.", "Try another filter."
          TranslationKey.CalendarMore, "+{count} más", "+{count} more"
          TranslationKey.FinanceFilterAll, "Todos", "All"
          TranslationKey.FinanceSortNewest, "Más recientes", "Newest"
          TranslationKey.FinanceSortOldest, "Más antiguos", "Oldest"
          TranslationKey.FinanceSortLargest, "Mayores", "Largest"
          TranslationKey.FinanceSortSmallest, "Menores", "Smallest"
          TranslationKey.FinanceShowObligations, "Mostrar obligaciones", "Show obligations"
          TranslationKey.FinanceObligationsTitle, "Obligaciones pendientes", "Pending obligations"
          TranslationKey.FinanceNoObligations, "No hay obligaciones pendientes.", "No pending obligations."
          TranslationKey.FinanceDue, "Vence {date}", "Due {date}"
          TranslationKey.FinanceOperationDetail, "Detalle de la operación", "Operation detail"
          TranslationKey.FinancePostingDebit, "Debe", "Debit"
          TranslationKey.FinancePostingCredit, "Haber", "Credit"
          TranslationKey.FinanceAccountCash, "Caja", "Cash"
          TranslationKey.FinanceAccountTransfers, "Presupuesto de fichajes", "Transfer budget"
          TranslationKey.FinanceAccountWages, "Presupuesto salarial", "Wage budget"
          TranslationKey.FinanceAccountPayables, "Cuentas por pagar", "Payables"
          TranslationKey.FinanceCounterparty, "Contraparte: {name}", "Counterparty: {name}"
          TranslationKey.ObligationCommitted, "Comprometida", "Committed"
          TranslationKey.ObligationAccrued, "Devengada", "Accrued"
          TranslationKey.ObligationOverdue, "Vencida", "Overdue"
          TranslationKey.JobsLeaguePlace, "{position}.º · {name}", "#{position} · {name}"
          TranslationKey.SetupEyebrow, "Configuración de carrera", "Career setup"
          TranslationKey.SetupStepStart, "Inicio", "Start"
          TranslationKey.SetupStartTitle, "Empezar una carrera", "Start a career"
          TranslationKey.SetupStartSub,
          "Armá tu perfil de manager primero. El mundo no se genera hasta la confirmación final.",
          "Build a manager profile first. No world is generated until the final confirmation."
          TranslationKey.SetupWorldNotReady, "Los datos del mundo no están listos", "World data is not ready"
          TranslationKey.SetupNewCareerSub,
          "Elegí país, liga, manager y club.",
          "Choose country, league, manager and club."
          TranslationKey.SetupLoadGameSub,
          "Revisá las partidas compatibles y dañadas.",
          "Inspect compatible and damaged save slots."
          TranslationKey.SetupLoadTitle, "Cargar una partida guardada", "Load a saved career"
          TranslationKey.SetupLoadSub,
          "Elegí una partida para validarla y cargarla. Las dañadas siguen visibles con su diagnóstico.",
          "Choose a slot to validate and load. Corrupt slots remain visible with their diagnostics."
          TranslationKey.SetupModEditor, "Editor de mods", "Mod editor"
          TranslationKey.SetupModEditorSub,
          "Editá los paquetes de datos instalados.",
          "Edit the installed football data packages."
          TranslationKey.SetupStepCountry, "Paso 1 de 5 · País y liga", "Step 1 of 5 · Country and league"
          TranslationKey.SetupStepManager, "Paso 2 de 5 · Manager", "Step 2 of 5 · Manager"
          TranslationKey.SetupStepClub, "Paso 3 de 5 · Club", "Step 3 of 5 · Club"
          TranslationKey.SetupStepOptions, "Paso 4 de 5 · Ajustes opcionales", "Step 4 of 5 · Optional settings"
          TranslationKey.SetupStepSummary, "Paso 5 de 5 · Confirmación", "Step 5 of 5 · Confirmation"
          TranslationKey.SetupStepLoad, "Cargar carrera", "Load career"
          TranslationKey.SetupCountryTitle, "Elegí el mundo del fútbol", "Choose the football world"
          TranslationKey.SetupCountrySub,
          "El país y las ligas salen del snapshot de datos instalado.",
          "The countries and leagues come from the installed data snapshot."
          TranslationKey.SetupCountrySearch, "Buscar país o código (ej. ARG)", "Search country or code (e.g. ARG)"
          TranslationKey.SetupNoCountryMatch, "Ningún país coincide", "No country matches"
          TranslationKey.SetupNoCountryMatchSub, "Probá con otro nombre o código.", "Try another name or code."
          TranslationKey.SetupConfederationSummary,
          "{countries} países · {clubs} clubes",
          "{countries} countries · {clubs} clubs"
          TranslationKey.SetupClubCount, "{count} clubes", "{count} clubs"
          TranslationKey.SetupPrimaryLeague, "Liga principal", "Main league"
          TranslationKey.SetupSimulated, "Simulada", "Simulated"
          TranslationKey.SetupNotActive, "No activa", "Not active"
          TranslationKey.SetupSetMain, "Elegir principal", "Set main"
          TranslationKey.SetupMainChosen, "✓ Principal", "✓ Main"
          TranslationKey.SetupAddSimulated, "+ Agregar", "+ Add"
          TranslationKey.SetupRemoveSimulated, "Quitar", "Remove"
          TranslationKey.SetupLeagueHeading, "Liga", "League"
          TranslationKey.SetupPickCountryFirst,
          "Elegí un país para ver sus ligas.",
          "Select a country to see its leagues."
          TranslationKey.SetupPickLeagueFirst,
          "Elegí una liga antes de elegir club.",
          "Select a league before choosing a club."
          TranslationKey.SetupUnrated, "Sin clasificar", "Unrated"
          TranslationKey.SetupClubTitle, "Elegí tu club", "Choose your club"
          TranslationKey.SetupClubSub,
          "Los clubes salen de la liga elegida; todavía no existe un mundo generado.",
          "Clubs are listed from the selected league; no world exists yet."
          TranslationKey.SetupManagerTitle, "Definí el manager", "Define the manager"
          TranslationKey.SetupManagerSub,
          "Estas elecciones quedan como borrador hasta que crees la carrera.",
          "These choices stay a draft until you create the career."
          TranslationKey.SetupManagerName, "Nombre del manager", "Manager name"
          TranslationKey.SetupManagementStyle, "Estilo de dirección", "Management style"
          TranslationKey.SetupStyleHighPress, "Presión alta", "High press"
          TranslationKey.SetupStylePossession, "Posesión", "Possession"
          TranslationKey.SetupStyleAttack, "Ataque", "Attack"
          TranslationKey.SetupStyleDefense, "Defensivo", "Defensive"
          TranslationKey.SetupStyleSetPieces, "Pelota parada", "Set pieces"
          TranslationKey.SetupStyleRecovery, "Recuperación", "Recovery"
          TranslationKey.SetupOptionsTitle, "Fijá el punto de partida", "Set the starting context"
          TranslationKey.SetupOptionsSub,
          "Los valores por defecto no cambian el motor. La dificultad se aplica solo al crear la carrera.",
          "Defaults keep the engine unchanged. Difficulty applies only when the career is created."
          TranslationKey.SetupDifficulty, "Dificultad", "Difficulty"
          TranslationKey.SetupDifficultyDefault, "Valores de la carrera", "Career defaults"
          TranslationKey.SetupDifficultyClassic, "Clásica", "Classic"
          TranslationKey.SetupDifficultyRealistic, "Realista", "Realistic"
          TranslationKey.SetupDifficultyArcade, "Arcade", "Arcade"
          TranslationKey.SetupDifficultyCustom, "Personalizada", "Custom"
          TranslationKey.SetupDataRules, "Datos y reglas", "Data and rules"
          TranslationKey.SetupDataFacts,
          "{country}: {leagues} niveles de liga, {clubs} clubes, {rules} conjuntos de reglas",
          "{country}: {leagues} league levels, {clubs} clubs, {rules} rule sets"
          TranslationKey.SetupDataReadOnly,
          "Son datos de solo lectura del snapshot resuelto.",
          "These are read-only facts from the resolved data snapshot."
          TranslationKey.SetupSummaryTitle, "Revisá antes de crear", "Review before creating"
          TranslationKey.SetupSummarySub,
          "Solo Crear carrera genera el mundo y escribe el primer guardado.",
          "Only Create career generates the world and writes the first save."
          TranslationKey.SetupSummaryCountry, "País", "Country"
          TranslationKey.SetupSummaryLeague, "Liga", "League"
          TranslationKey.SetupSummaryManager, "Manager", "Manager"
          TranslationKey.SetupSummaryStyle, "Estilo", "Style"
          TranslationKey.SetupSummaryClub, "Club", "Club"
          TranslationKey.SetupNotSelected, "Sin elegir", "Not selected"
          TranslationKey.SetupDefault, "Por defecto", "Default"
          TranslationKey.SetupManagerDetails, "Datos del manager", "Manager details"
          TranslationKey.SetupChooseClub, "Elegir club", "Choose club"
          TranslationKey.SetupOptionalSettings, "Ajustes opcionales", "Optional settings"
          TranslationKey.SetupReviewCareer, "Revisar carrera", "Review career"
          TranslationKey.SetupCreateCareer, "Crear carrera", "Create career"
          TranslationKey.SetupRetry, "Reintentar", "Retry"
          TranslationKey.SetupBackToMenu, "Volver al menú", "Back to menu"
          TranslationKey.SetupReadingSlots, "Leyendo partidas guardadas...", "Reading save slots..."
          TranslationKey.SetupLoadingSlot, "Cargando {slot}...", "Loading {slot}..."
          TranslationKey.SetupLoadFailed, "La carrera no se pudo cargar", "The career could not be loaded"
          TranslationKey.SetupSavedCareers, "Partidas guardadas", "Saved careers"
          TranslationKey.SetupNoSlotsHint,
          "Creá una carrera primero; las bases vacías no se muestran como partidas.",
          "Create a career first; empty database files are not shown as saves."
          TranslationKey.SetupUnknownManager, "Manager desconocido", "Unknown manager"
          TranslationKey.SetupUnknownClub, "Club desconocido", "Unknown club"
          TranslationKey.SetupNoGameDate, "Sin fecha de juego", "No game date"
          TranslationKey.SetupCompatible, "Compatible", "Compatible"
          TranslationKey.SetupIncompatible, "Incompatible ({actual}/{expected})", "Incompatible ({actual}/{expected})"
          TranslationKey.SetupCorrupt, "Dañada", "Corrupt"
          TranslationKey.SetupErrMissing, "La partida '{slot}' no existe.", "Save '{slot}' does not exist."
          TranslationKey.SetupErrIncompatible,
          "La partida '{slot}' usa el esquema {actual}; se esperaba {expected}.",
          "Save '{slot}' uses schema {actual}; expected {expected}."
          TranslationKey.SetupErrCorrupt,
          "La partida '{slot}' está dañada: {details}",
          "Save '{slot}' is corrupt: {details}"
          // MatchView page
          TranslationKey.MatchGoalkeeperTag, "ARQ", "GK"
          TranslationKey.MatchVersus, "VS", "VS"
          TranslationKey.MatchLoading, "Cargando el partido...", "Loading the match..."
          TranslationKey.MatchChanceLine,
          "xG {oursXg} – {theirsXg}  ·  {oursOn}/{oursShots} contra {theirsOn}/{theirsShots}",
          "xG {oursXg} – {theirsXg}  ·  {oursOn}/{oursShots} vs {theirsOn}/{theirsShots}"
          TranslationKey.MatchEvidenceTitle, "EVIDENCIA DEL PARTIDO · ¿POR QUÉ?", "MATCH EVIDENCE · WHY?"
          TranslationKey.EvidenceAllPlayers, "Todos los jugadores", "All players"
          TranslationKey.EvidenceAllActions, "Todas las acciones", "All actions"
          TranslationKey.EvidenceAllEvents, "Todos los eventos", "All events"
          TranslationKey.EvidenceActionLabel, "Acción #{id}", "Action #{id}"
          TranslationKey.EvidenceEventLabel, "Evento #{id}", "Event #{id}"
          TranslationKey.EvidenceFromTick, "Desde tick (incluido)", "From tick (inclusive)"
          TranslationKey.EvidenceUntilTick, "Hasta tick (incluido)", "Until tick (inclusive)"
          TranslationKey.EvidenceReset, "Restablecer acción, evento e intervalo", "Reset action, event and interval"
          TranslationKey.EvidenceCaptureSelected,
          "Capturar jugador seleccionado · próximos 60 s",
          "Capture selected player · next 60s"
          TranslationKey.EvidenceStopCapture, "Detener captura detallada", "Stop detailed capture"
          TranslationKey.EvidenceExport,
          "Exportar archivo reproducible del partido",
          "Export reproducible match archive"
          TranslationKey.EvidenceSelectFirst, "Seleccioná primero un jugador.", "Select a player first."
          TranslationKey.EvidenceCaptureStarted, "Captura selectiva", "Selective capture"
          TranslationKey.EvidenceCaptureStartedBody,
          "Las alternativas evaluadas se conservarán durante los próximos 60 segundos de simulación.",
          "Evaluated alternatives will be retained for the next 60 simulation seconds."
          TranslationKey.EvidenceCaptureUnavailable, "Captura no disponible", "Capture unavailable"
          TranslationKey.EvidenceCaptureStopped, "Captura detenida", "Capture stopped"
          TranslationKey.EvidenceCaptureStoppedBody,
          "La evidencia causal mínima sigue activa.",
          "Minimum causal evidence remains active."
          TranslationKey.EvidenceExportUnavailable, "Exportación no disponible", "Export unavailable"
          TranslationKey.EvidenceExported, "Archivo del partido exportado", "Match archive exported"
          TranslationKey.EvidenceExportFailed, "La exportación falló", "Export failed"
          TranslationKey.EvidenceWaiting,
          "Esperando evidencia capturada del partido.",
          "Waiting for captured match evidence."
          TranslationKey.EvidenceOutsideWindow,
          "La causa referenciada está fuera de la ventana retenida; no se inventa ninguna reconstrucción.",
          "Referenced cause is outside the retained window; no reconstruction is invented."
          TranslationKey.EvidenceBecause, "Porque #{id} en el tick {tick}:", "Because #{id} at tick {tick}:"
          TranslationKey.EvidenceCounts,
          "{total} capturados · {evicted} registros antiguos descartados",
          "{total} captured · {evicted} older records evicted"
          TranslationKey.EvidenceMatches,
          "{matched} coincidencias · ticks {from}–{until} (incluidos) · se muestran las 24 más recientes",
          "{matched} matches · ticks {from}–{until} (inclusive) · newest 24 shown"
          TranslationKey.EvidenceUnlinked,
          "{count} enlaces causales descartados por la capacidad de captura; el historial está incompleto.",
          "{count} causal links dropped at capture capacity; history is incomplete."
          TranslationKey.EvidenceDisclaimer,
          "Evidencia registrada del modelo, no motivos inferidos. Más reciente primero; las causas explícitas aparecen debajo de cada registro.",
          "Recorded model evidence, not inferred motives. Newest first; explicit causes appear under each record."
          TranslationKey.EvidenceNoRetained,
          "Sin evidencia retenida para esta selección todavía. La captura empieza en la frontera del worker; no reconstruye decisiones anteriores.",
          "No retained evidence for this selection yet. Capture starts at the worker frontier; it does not reconstruct earlier decisions."
          TranslationKey.EvidenceRecordTitle, "#{id} · tick {tick}", "#{id} · tick {tick}"
          // Match start
          TranslationKey.MatchFixtureNotPendingToday,
          "Ese partido no es un partido pendiente de tu club para hoy.",
          "The requested fixture is not a pending match for your club today." ]

    let catalog: TranslationCatalog =
        { Es = entries |> List.map (fun (key, es, _) -> key, es) |> Map.ofList
          En = entries |> List.map (fun (key, _, en) -> key, en) |> Map.ofList }

    let private activeLocale = ref Locale.defaultValue

    let active () = activeLocale.Value

    let setActive (locale: Locale) = activeLocale.Value <- locale

    /// Dates and month names read in the career's language, whichever page prints them.
    let culture () =
        System.Globalization.CultureInfo.GetCultureInfo(if activeLocale.Value = Locale.Es then "es-AR" else "en-GB")

    let setActiveCode (code: string) : Result<unit, string> =
        match Locale.tryParse code with
        | Some locale ->
            setActive locale
            Ok()
        | None -> Error $"Unsupported locale '{code}'"

    let private developmentFallback (key: TranslationKey) =
        let environment = Environment.GetEnvironmentVariable("FOOTBALL_ENGINE_ENV")

        if
            Debugger.IsAttached
            || String.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase)
        then
            $"[[missing:{key}]]"
        else
            raise (KeyNotFoundException $"Missing translation for '{key}'")

    let private placeholderRegex =
        Regex(@"\{([A-Za-z0-9_.-]+)\}", RegexOptions.Compiled)

    let private render (key: unit -> string) (template: string) (parameters: (string * string) list) =
        if parameters.IsEmpty && not (template.Contains '{') then
            template
        else
            let values = parameters |> Map.ofList

            let placeholders =
                placeholderRegex.Matches(template)
                |> Seq.cast<Match>
                |> Seq.map (fun m -> m.Groups.[1].Value)
                |> Set.ofSeq

            let missing =
                placeholders |> Set.filter (fun name -> not (Map.containsKey name values))

            if not missing.IsEmpty then
                let names = String.concat ", " missing
                invalidArg "parameters" $"Missing parameters for '{key ()}': {names}"

            (template, values)
            ||> Map.fold (fun text name value -> text.Replace("{" + name + "}", value))

    // Free-form templates (news phrasing has dozens of variants per language) that still render through the same
    // named-parameter machinery as catalog keys, so a missing parameter fails loudly instead of printing "{name}".
    let resolveVariant (label: string) (es: string) (en: string) (parameters: (string * string) list) : string =
        render (fun () -> label) (if activeLocale.Value = Locale.Es then es else en) parameters

    // The only text lookup used by future views. Templates use named parameters
    // so translated word order never depends on string concatenation.
    let resolve (key: TranslationKey) (parameters: (string * string) list) : string =
        let source =
            match activeLocale.Value with
            | Locale.Es -> catalog.Es
            | Locale.En -> catalog.En

        match Map.tryFind key source with
        | Some template -> render (fun () -> string key) template parameters
        | None -> developmentFallback key

    /// For text built for a locale chosen by the caller rather than the active one.
    let resolveIn (locale: Locale) (key: TranslationKey) (parameters: (string * string) list) : string =
        let source =
            match locale with
            | Locale.Es -> catalog.Es
            | Locale.En -> catalog.En

        match Map.tryFind key source with
        | Some template -> render (fun () -> string key) template parameters
        | None -> developmentFallback key

/// Core names tactical concepts by type only; their words live here, one exhaustive match per type, so adding a
/// case fails to compile until it has text in every language.
module TacticsText =
    open FootballEngine.Domain

    let philosophy (p: Philosophy) =
        match p with
        | Philosophy.Possession -> TranslationKey.PhilosophyPossession
        | Philosophy.Pressing -> TranslationKey.PhilosophyPressing
        | Philosophy.Counter -> TranslationKey.PhilosophyCounter
        | Philosophy.Direct -> TranslationKey.PhilosophyDirect
        | Philosophy.Fortress -> TranslationKey.PhilosophyFortress
        | Philosophy.Fluid -> TranslationKey.PhilosophyFluid

    let philosophyDescription (p: Philosophy) =
        match p with
        | Philosophy.Possession -> TranslationKey.PhilosophyPossessionDesc
        | Philosophy.Pressing -> TranslationKey.PhilosophyPressingDesc
        | Philosophy.Counter -> TranslationKey.PhilosophyCounterDesc
        | Philosophy.Direct -> TranslationKey.PhilosophyDirectDesc
        | Philosophy.Fortress -> TranslationKey.PhilosophyFortressDesc
        | Philosophy.Fluid -> TranslationKey.PhilosophyFluidDesc

    let marking (m: Marking) =
        match m with
        | Marking.Zonal -> TranslationKey.MarkingZonal
        | Marking.Mixed -> TranslationKey.MarkingMixed
        | Marking.ManToMan -> TranslationKey.MarkingManToMan

    let markingDescription (m: Marking) =
        match m with
        | Marking.Zonal -> TranslationKey.MarkingZonalDesc
        | Marking.Mixed -> TranslationKey.MarkingMixedDesc
        | Marking.ManToMan -> TranslationKey.MarkingManToManDesc

    let movement (m: Movement) =
        match m with
        | Movement.Fixed -> TranslationKey.MovementFixed
        | Movement.Free -> TranslationKey.MovementFree

    let movementDescription (m: Movement) =
        match m with
        | Movement.Fixed -> TranslationKey.MovementFixedDesc
        | Movement.Free -> TranslationKey.MovementFreeDesc

    let instruction (i: Instruction) =
        match i with
        | Instruction.Mentality -> TranslationKey.InstrMentality
        | Instruction.DefensiveLine -> TranslationKey.InstrDefensiveLine
        | Instruction.PressingIntensity -> TranslationKey.InstrPressingIntensity
        | Instruction.Width -> TranslationKey.InstrWidth
        | Instruction.Tempo -> TranslationKey.InstrTempo
        | Instruction.Directness -> TranslationKey.InstrDirectness
        | Instruction.PressTriggerZone -> TranslationKey.InstrPressTriggerZone

    let instructionDescription (i: Instruction) =
        match i with
        | Instruction.Mentality -> TranslationKey.InstrMentalityDesc
        | Instruction.DefensiveLine -> TranslationKey.InstrDefensiveLineDesc
        | Instruction.PressingIntensity -> TranslationKey.InstrPressingIntensityDesc
        | Instruction.Width -> TranslationKey.InstrWidthDesc
        | Instruction.Tempo -> TranslationKey.InstrTempoDesc
        | Instruction.Directness -> TranslationKey.InstrDirectnessDesc
        | Instruction.PressTriggerZone -> TranslationKey.InstrPressTriggerZoneDesc

    type PlaybookKeys =
        { Name: TranslationKey
          Summary: TranslationKey
          Effects: TranslationKey
          Costs: TranslationKey
          Basis: TranslationKey }

    let playbook (p: TacticalPlaybook) : PlaybookKeys =
        match p with
        | TacticalPlaybook.ProtectLead ->
            { Name = TranslationKey.PlaybookProtectLead
              Summary = TranslationKey.PlaybookProtectLeadSummary
              Effects = TranslationKey.PlaybookProtectLeadEffects
              Costs = TranslationKey.PlaybookProtectLeadCosts
              Basis = TranslationKey.PlaybookProtectLeadBasis }
        | TacticalPlaybook.ChaseGoal ->
            { Name = TranslationKey.PlaybookChaseGoal
              Summary = TranslationKey.PlaybookChaseGoalSummary
              Effects = TranslationKey.PlaybookChaseGoalEffects
              Costs = TranslationKey.PlaybookChaseGoalCosts
              Basis = TranslationKey.PlaybookChaseGoalBasis }
        | TacticalPlaybook.ContainFastAttack ->
            { Name = TranslationKey.PlaybookContainFastAttack
              Summary = TranslationKey.PlaybookContainFastAttackSummary
              Effects = TranslationKey.PlaybookContainFastAttackEffects
              Costs = TranslationKey.PlaybookContainFastAttackCosts
              Basis = TranslationKey.PlaybookContainFastAttackBasis }
        | TacticalPlaybook.OpenLowBlock ->
            { Name = TranslationKey.PlaybookOpenLowBlock
              Summary = TranslationKey.PlaybookOpenLowBlockSummary
              Effects = TranslationKey.PlaybookOpenLowBlockEffects
              Costs = TranslationKey.PlaybookOpenLowBlockCosts
              Basis = TranslationKey.PlaybookOpenLowBlockBasis }
