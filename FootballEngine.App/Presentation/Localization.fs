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

    let tryParse (value: string) : Locale option =
        match value with
        | value when String.Equals(value, "es", StringComparison.OrdinalIgnoreCase) -> Some Es
        | value when String.Equals(value, "en", StringComparison.OrdinalIgnoreCase) -> Some En
        | _ -> None

type TranslationKey =
    | AppTitle
    | Loading
    | Cancel
    | Close
    | Save
    | Continue
    | DisabledTitle
    | ContinueToDate
    | Today
    | Inbox
    | Squad
    | Tactics
    | Training
    | Academy
    | NationalSquad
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
    | MatchPossession
    | MatchShots
    | MatchOnTarget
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
    | MatchModeKeyMoments
    | MatchModeGoalsOnly
    | MatchModeFullMatch
    | TouchlineSubTired
    | TouchlineQuickTactics
    | MatchPlayers
    | MatchSubstitutions
    | MatchPause
    | MatchResume
    | MatchPostMatch
    | WatchReplay
    | MatchSeeking
    | ReplayPreviousMoment
    | ReplayNextMoment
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
    | Career
    | CareerHiredEvent
    | CareerDismissedEvent
    | CareerContractEndedEvent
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
    | TrainingGrowthNone
    | TrainingGrowthSlow
    | TrainingGrowthSteady
    | TrainingGrowthFast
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
    | TransfersBudget
    | FinanceTitle
    | FinanceSubtitle
    | FinanceCash
    | FinanceCashSub
    | FinanceTransfers
    | FinanceTransfersSub
    | FinanceTransfersReason
    | FinanceTransfersNoCash
    | FinanceWages
    | FinanceWagesSub
    | FinanceForecast
    | FinanceForecastSub
    | FinanceReservations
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
    | TacticsSetPieceAttack
    | TacticsSetPieceDefence
    | AttackMixed
    | AttackMixedDesc
    | AttackNearPost
    | AttackNearPostDesc
    | AttackFarPost
    | AttackFarPostDesc
    | AttackShort
    | AttackShortDesc
    | DefendMixed
    | DefendMixedDesc
    | DefendZonal
    | DefendZonalDesc
    | DefendManToMan
    | DefendManToManDesc
    | DefendStayForward
    | DefendStayForwardDesc
    | TacticsOpposition
    | TacticsOppositionHint
    | TacticsOppositionNone
    | OrderTightMark
    | OrderPressHard
    | OrderNone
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
    | PlayerMatchFitness
    | PlayerContract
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
    | StatForm
    | StatMorale
    | MoraleHigh
    | MoraleOkay
    | MoraleLow
    | ClearAll
    | Notifications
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
    | RivalSeenTitle
    | SightOwn
    | SetupErrorClubMissing
    | SetupCreatingWorld
    | SetupErrorCountry
    | SetupErrorLeague
    | SetupErrorClub
    | SetupErrorData
    | SetupErrorName
    | SetupErrorManager
    | SaveBalanceChanged
    | SaveRecoveredTitle
    | SaveRecoveredBody
    | SaveUpdatedTitle
    | SaveFailedTitle
    | ResultWon
    | ResultLost
    | ResultDrawn
    | ConsequenceBoard
    | ConsequenceFans
    | ConsequenceMorale
    | SeasonFinish
    | SeasonComplete
    | SeasonPromoted
    | SeasonRelegated
    | ColumnPlan
    | ColumnInjury
    | ColumnGrowth
    | RivalPlayTitle
    | RivalPlayUnknown
    | StyleLeftCorridor
    | StyleCenterCorridor
    | StyleRightCorridor
    | StyleNearShots
    | RivalPlayLikes
    | WorldNoLeagues
    | AssignmentReported
    | AssignmentGiven
    | AssignmentUnderWay
    | AssignmentSuperseded
    | AssignmentCalledOff
    | SightReport
    | SightHearsay
    | SightScout
    | ScoutingSearchPlaceholder
    | ScoutingLength
    | ScoutingScouts
    | ScoutingBusy
    | ScoutingJudging
    | ScoutingQuote
    | ColumnUntil
    | ColumnPotential
    | ColumnCondition
    | ColumnMorale
    | ColumnDate
    | ColumnMove
    | ColumnFee
    | PrematchComparison
    | ColumnWage
    | ColumnPlayer
    | RivalSeenBody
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
    | LineupTired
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
    | CauseSquadFatigue
    | CauseClinical
    | CauseWasteful
    | CauseWoodwork
    | CauseSetPieces
    | CauseManDown
    | CausePlanChange
    | CauseSubstitute
    | CauseWing
    | CauseBeaten
    | CauseRivalRead
    | AnswerAttackTiredDefender
    | AnswerAttackBeatenDefender
    | AnswerOverTheTop
    | AnswerStretchDeepBlock
    | AnswerDropLine
    | AnswerGoLonger
    | AnswerShieldFlank
    | AnswerCommitForward
    | AdviceTired
    | AdviceSquadFatigue
    | AdviceBeaten
    | AdviceWasteful
    | AdviceSetPieces
    | AdviceManDown
    | AdviceRivalPlan
    | AdviceWing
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
    | SituationExpires
    | MoraleHistoryTitle
    | MoraleHistoryEmpty
    | ActivePromiseTitle
    | ActivePromiseBy
    | PromisesTitle
    | PromiseDaysLeft
    | PromiseDueToday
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
    | MoraleCauseContractRenewed
    | MoraleCauseContractPromised
    | MoraleCauseMovePromised
    | MoraleCauseOfferDeclined
    | MoraleCauseTookHisSide
    | MoraleCauseTookAnotherSide
    | MoraleCauseSettledIn
    | MoraleCauseStillHomesick
    | MoraleCauseFarewellSeason
    | MoraleCauseFarewellDenied
    | MoraleCauseDressingRoomTalk
    | MoraleCauseDerbyTalk
    | ClubPulseTitle
    | ClubPulseOpenDecisions
    | ClubPulseIncomingBids
    | ClubPulseUnhappyPlayers
    | ClubPulseMarketMoves
    | ClubPulseOpenDecisionsOne
    | ClubPulseIncomingBidsOne
    | ClubPulseUnhappyPlayersOne
    | ClubPulseMarketMovesOne
    | ClubPulseQuiet
    | ReviewArea
    | AdvanceAttention
    | AdvanceLastCall
    | DraftNotSaved
    | SelectLineupSlot
    | ChooseForSlot
    | PlayerChoice
    | UndoLineup
    | SuggestLineup
    | SaveAfterMatch
    | TransferMarket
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
    | MatchPeriodFirst
    | MatchPeriodSecond
    | MatchPeriodBreak
    | MatchPeriodExtraFirst
    | MatchPeriodExtraSecond
    | MatchPeriodShootout
    | MatchPeriodOver
    | MatchStatusFullTime
    | MatchStatusFailed
    | MatchKeyMoment
    | MatchKeyOurGoal
    | MatchKeyRivalGoal
    | MatchKeyOurRed
    | MatchKeyRivalRed
    | MatchKeyTiring
    | MatchKeyBeaten
    | MatchAdviceTiring
    | MatchAdviceBeaten
    | MatchAnswerAttackTiredDefender
    | MatchAnswerAttackBeatenDefender
    | MatchAnswerOverTheTop
    | MatchAnswerStretchDeepBlock
    | MatchAnswerDropLine
    | MatchAnswerGoLonger
    | MatchAnswerShieldFlank
    | MatchAnswerCommitForward
    | MatchAnswerAdviceAttackTiredDefender
    | MatchAnswerAdviceAttackBeatenDefender
    | MatchAnswerAdviceOverTheTop
    | MatchAnswerAdviceStretchDeepBlock
    | MatchAnswerAdviceDropLine
    | MatchAnswerAdviceGoLonger
    | MatchAnswerAdviceShieldFlank
    | MatchAnswerAdviceCommitForward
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
    | MatchYourTeam
    | MatchCouldNotStart
    | MatchPreparingTitle
    | MatchFirstLoadDetail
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
    | MatchSessionHint
    | AdvanceFailed
    // Settings page
    | SettingsAppearance
    | SettingsMatch
    | SettingsCareer
    | SettingsReset
    // Transfers page
    | TransferTabWatchlist
    | TransferTabIncoming
    | TransferTabOutgoing
    | TransferTabHistory
    | TransferColPos
    | TransferColCaPa
    | TransferSearchPlaceholder
    | TransferFilterAll
    | TransferFilterGk
    | TransferFilterDef
    | TransferFilterMid
    | TransferFilterAtt
    | TransferFilterFree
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
    | FreeAgentSign
    | FreeAgentTerms
    | FreeAgentSignedTitle
    | FreeAgentSignedBody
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
    | TransferUntil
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
    // Inbox, Squad and Scouting pages
    | InboxUnreadCount
    | InboxSelectMessage
    | InboxSelectMessageHint
    | ScoutingNewAssignment
    | ScoutingNewAssignmentHint
    | ScoutingNoScout
    | ScoutingNoScoutHint
    | ScoutingDays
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
    | FinanceStanding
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
    | ContinentEurope
    | ContinentSouthAmerica
    | ContinentNorthAmerica
    | ContinentAfrica
    | ContinentAsia
    | ContinentOceania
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
    | SettingsSubtitle
    | SettingsLanguage
    | SettingsLanguageHint
    | SettingsUiScale
    | SettingsUiScaleHint
    | SettingsAccentColor
    | SettingsAccentHint
    | SettingsHighContrast
    | SettingsHighContrastHint
    | SettingsMatchPace
    | SettingsMatchPaceHint
    | SettingsQuality
    | SettingsQualityHint
    | SettingsQualityLow
    | SettingsQualityMedium
    | SettingsQualityHigh
    | SettingsQualityUltra
    | SettingsFrameRate
    | SettingsFrameRateHint
    | SettingsFrameRateMonitor
    | SettingsFrameRateUnlimited
    | SettingsSound
    | SettingsSoundVolume
    | SettingsSoundVolumeHint
    | SettingsSoundCrowd
    | SettingsSoundCrowdHint
    | SettingsSoundOff
    | DifficultyRelaxed
    | DifficultyStandard
    | DifficultyDemanding
    | DifficultyRelaxedHint
    | DifficultyStandardHint
    | DifficultyDemandingHint
    | DifficultyMatchNote
    | SettingsMods
    | SettingsModsHint
    | SettingsModsFrozen
    | SettingsModsFolder
    | SettingsModOrder
    | SettingsModEarlier
    | SettingsModLater
    | SettingsModErrors
    | SettingsReloadMods
    | SettingsSaveFailed

type TranslationCatalog =
    { Es: Map<TranslationKey, string>
      En: Map<TranslationKey, string> }

module Localization =
    let private entries: (TranslationKey * string * string) list =
        [ TranslationKey.AppTitle, "Football Engine", "Football Engine"
          TranslationKey.Loading, "Cargando...", "Loading..."
          TranslationKey.Cancel, "Cancelar", "Cancel"
          TranslationKey.Close, "Cerrar", "Close"
          TranslationKey.Save, "Guardar", "Save"
          TranslationKey.Continue, "Continuar", "Continue"
          TranslationKey.DisabledTitle, "Acción no disponible", "Action unavailable"
          TranslationKey.ContinueToDate, "Continuar al {date}", "Continue to {date}"
          TranslationKey.Today, "Hoy", "Today"
          TranslationKey.Inbox, "Bandeja", "Inbox"
          TranslationKey.Squad, "Plantel", "Squad"
          TranslationKey.Tactics, "Táctica", "Tactics"
          TranslationKey.Training, "Entrenamiento", "Training"
          TranslationKey.Academy, "Cantera", "Academy"
          TranslationKey.NationalSquad, "Convocatoria", "Call-ups"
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
          TranslationKey.MatchPossession, "POSESIÓN", "POSSESSION"
          TranslationKey.MatchShots, "TIROS", "SHOTS"
          TranslationKey.MatchOnTarget, "A PUERTA", "ON TARGET"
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
          TranslationKey.MatchModeKeyMoments, "Momentos clave", "Key moments"
          TranslationKey.MatchModeGoalsOnly, "Solo goles", "Goals only"
          TranslationKey.MatchModeFullMatch, "Partido completo", "Full match"
          TranslationKey.TouchlineSubTired, "Cambiar a {name} ({energy}%)", "Sub {name} ({energy}%)"
          TranslationKey.TouchlineQuickTactics, "Ajustar táctica", "Adjust tactics"
          TranslationKey.MatchPlayers, "Jugadores", "Players"
          TranslationKey.MatchSubstitutions, "Cambios", "Subs"
          TranslationKey.MatchPause, "Pausa", "Pause"
          TranslationKey.MatchResume, "Reanudar", "Resume"
          TranslationKey.MatchPostMatch, "Postpartido", "Post-match"
          TranslationKey.WatchReplay, "Ver repetición", "Watch replay"
          TranslationKey.MatchSeeking, "Buscando", "Seeking"
          TranslationKey.ReplayPreviousMoment, "Momento anterior", "Previous moment"
          TranslationKey.ReplayNextMoment, "Momento siguiente", "Next moment"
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
          TranslationKey.ObjectiveChampionsLeague, "Ganar la copa mayor del continente", "Win the continent's top cup"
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
          "{salary} por año · contrato hasta junio de {until}",
          "{salary} a year · contract to June {until}"
          TranslationKey.JobsExpires, "La oferta vence en {days} días", "The offer expires in {days} days"
          TranslationKey.JobsNationalSquad,
          "Selección nacional · solo juega en las ventanas internacionales",
          "National squad · plays only in the international windows"
          TranslationKey.JobsAccept, "Aceptar", "Accept"
          TranslationKey.JobsDecline, "Rechazar", "Decline"
          TranslationKey.Career, "Tu carrera", "Your career"
          TranslationKey.CareerHiredEvent, "Llegaste a {club}", "Joined {club}"
          TranslationKey.CareerContractEndedEvent, "Contrato terminado con {club}", "Contract ended with {club}"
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
          TranslationKey.TrainingGrowthNone, "Nada", "None"
          TranslationKey.TrainingGrowthSlow, "Poca", "Slow"
          TranslationKey.TrainingGrowthSteady, "Buena", "Steady"
          TranslationKey.TrainingGrowthFast, "Mucha", "Fast"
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
          TranslationKey.TransfersBudget, "Presupuesto", "Budget"
          TranslationKey.FinanceTitle, "Finanzas", "Finances"
          TranslationKey.FinanceSubtitle,
          "Caja, autorizaciones y compromisos confirmados",
          "Cash, authorisations and confirmed commitments"
          TranslationKey.FinanceCash, "Caja", "Cash"
          TranslationKey.FinanceCashSub, "Disponible hoy", "Available today"
          TranslationKey.FinanceTransfers, "Fichajes", "Transfers"
          TranslationKey.FinanceTransfersSub, "Capacidad libre", "Free capacity"
          TranslationKey.FinanceTransfersReason,
          "Fichajes: la directiva da el {share}% de la caja que pasa de {reserve}, lo revisa en enero y te devuelve el {sale}% de cada venta.",
          "Transfers: the board gives {share}% of the cash above {reserve}, looks again in January and returns {sale}% of every sale."
          TranslationKey.FinanceTransfersNoCash,
          "Fichajes: la caja no llega a la reserva de {reserve}, así que la directiva no agrega plata. Te devuelve el {sale}% de cada venta.",
          "Transfers: cash is short of the {reserve} reserve, so the board adds no money. It returns {sale}% of every sale."
          TranslationKey.FinanceWages, "Salarios", "Wages"
          TranslationKey.FinanceWagesSub, "Compromiso", "Commitment"
          TranslationKey.FinanceForecast, "Previsión", "Forecast"
          TranslationKey.FinanceForecastSub, "30 días", "30 days"
          TranslationKey.FinanceReservations, "Reservas activas", "Active reservations"
          TranslationKey.FinanceDebt, "Deuda", "Debt"
          TranslationKey.FinanceDividendReserve, "Reserva antes de dividendo", "Reserve before dividend"
          TranslationKey.FinanceDividendHint,
          "Al cierre de cada temporada, los dueños retiran la mitad de la caja que supere {reserve}, unos {months} meses de ingresos. Invertir en el plantel la mantiene en el club.",
          "At each season's close, the owners take half of the cash above {reserve}, about {months} months of income. Spending it on the squad keeps it in the club."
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
          TranslationKey.TacticsSetPieceAttack, "Córners y faltas a favor", "Attacking corners and free kicks"
          TranslationKey.TacticsSetPieceDefence, "Córners y faltas en contra", "Defending corners and free kicks"
          TranslationKey.AttackMixed, "Variado", "Mixed"
          TranslationKey.AttackMixedDesc,
          "El mejor cabeceador ataca el punto de penalti; de vez en cuando, un córner en corto.",
          "Your best header attacks the penalty spot, with a short corner now and then."
          TranslationKey.AttackNearPost, "Primer palo", "Near post"
          TranslationKey.AttackNearPostDesc,
          "El centro y el mejor cabeceador van al primer palo: llega antes, con menos ángulo.",
          "The ball and your best header go to the near post: quicker to arrive, tighter angle."
          TranslationKey.AttackFarPost, "Segundo palo", "Far post"
          TranslationKey.AttackFarPostDesc,
          "El centro y el mejor cabeceador van al segundo palo: más tiempo de vuelo para todos.",
          "The ball and your best header go to the far post: a longer flight for everybody."
          TranslationKey.AttackShort, "En corto", "Short"
          TranslationKey.AttackShortDesc,
          "Se juega en corto y el ataque vuelve a empezar: conserva el balón, pierde el remate directo.",
          "Played short to start the attack again: keeps the ball, gives up the direct header."
          TranslationKey.DefendMixed, "Mixta", "Mixed"
          TranslationKey.DefendMixedDesc,
          "Tres hombres guardan el área pequeña y el resto marca a los que llegan.",
          "Three men hold the six-yard box and the rest mark the runners."
          TranslationKey.DefendZonal, "En zona", "Zonal"
          TranslationKey.DefendZonalDesc,
          "Casi todos guardan el área pequeña: protege la portería, deja correr a los rematadores.",
          "Nearly everyone holds the six-yard box: guards the goal, lets the runners come."
          TranslationKey.DefendManToMan, "Al hombre", "Man-to-man"
          TranslationKey.DefendManToManDesc,
          "Cada uno sigue a un rival, también en la frontal: nadie llega libre, queda menos gente en la zona.",
          "Each man follows a rival, on the edge too: no free runners, fewer men in the zone."
          TranslationKey.DefendStayForward, "Dos arriba", "Two up"
          TranslationKey.DefendStayForwardDesc,
          "Dos delanteros esperan la contra: más peligro al robar, un hombre menos en el área.",
          "Two forwards wait for the counter: more threat when you win it, one man fewer in the box."
          TranslationKey.TacticsOpposition, "Órdenes sobre rivales", "Opposition instructions"
          TranslationKey.TacticsOppositionHint,
          "Encima: un marcador lo sigue por todo el campo y deja su zona. Presión: el equipo va a por él en cuanto recibe.",
          "Tight: a marker follows him everywhere and leaves his zone. Press: the team goes at him as soon as he gets the ball."
          TranslationKey.TacticsOppositionNone,
          "No hay un próximo rival confirmado.",
          "There is no confirmed next opponent."
          TranslationKey.OrderTightMark, "Encima", "Tight"
          TranslationKey.OrderPressHard, "Presión", "Press"
          TranslationKey.OrderNone, "Sin orden", "No order"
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
          TranslationKey.PlayerMatchFitness, "Ritmo", "Match fitness"
          TranslationKey.PlayerContract, "Contrato", "Contract"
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
          TranslationKey.StatForm, "Racha", "Form"
          TranslationKey.StatMorale, "Moral", "Morale"
          TranslationKey.MoraleHigh, "Alta", "High"
          TranslationKey.MoraleOkay, "Bien", "Okay"
          TranslationKey.MoraleLow, "Baja", "Low"
          TranslationKey.ClearAll, "Limpiar todo", "Clear all"
          TranslationKey.Notifications, "Notificaciones", "Notifications"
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
          TranslationKey.PrematchComparison, "Cómo llegan", "How they arrive"
          TranslationKey.ColumnWage, "Sueldo", "Wage"
          TranslationKey.ColumnPlayer, "Jugador", "Player"
          TranslationKey.AssignmentReported, "Informe listo", "Report ready"
          TranslationKey.AssignmentGiven, "Sale mañana", "Leaves tomorrow"
          TranslationKey.AssignmentUnderWay, "Siguiéndolo", "Watching him"
          TranslationKey.AssignmentSuperseded, "Hay un informe más nuevo", "A newer report exists"
          TranslationKey.AssignmentCalledOff, "Cancelado", "Called off"
          TranslationKey.ColumnPlan, "Plan", "Plan"
          TranslationKey.ColumnInjury, "Lesión", "Injury"
          TranslationKey.ColumnGrowth, "Margen", "Room"
          TranslationKey.RivalPlayTitle, "Cómo juega el rival", "How the rival plays"
          TranslationKey.RivalPlayUnknown,
          "Tu cuerpo técnico todavía no lo vio jugar lo suficiente. Cada cruce suma.",
          "Your staff have not seen enough of them yet. Every meeting adds to it."
          TranslationKey.RivalPlayLikes,
          "Lo que más repite, según tu cuerpo técnico (confianza {confidence}%):",
          "What they do most, according to your staff (confidence {confidence}%):"
          TranslationKey.StyleLeftCorridor, "Ataca por la izquierda", "Attacks down the left"
          TranslationKey.StyleCenterCorridor, "Ataca por el centro", "Attacks through the middle"
          TranslationKey.StyleRightCorridor, "Ataca por la derecha", "Attacks down the right"
          TranslationKey.StyleNearShots, "Busca rematar de cerca", "Looks for close-range shots"
          TranslationKey.WorldNoLeagues, "Fuera de esta partida", "Outside this career"
          TranslationKey.SaveBalanceChanged,
          "El balance del juego cambió desde que guardaste esta carrera ({count} valores distintos, por ejemplo {examples}). Desde ahora usa los valores nuevos.",
          "The game's balance has changed since you saved this career ({count} values differ, for example {examples}). It now uses the new values."
          TranslationKey.SaveRecoveredTitle, "Partida recuperada", "Save recovered"
          TranslationKey.SaveRecoveredBody,
          "El archivo principal estaba dañado. Se cargó la copia anterior y se conservó el dañado.",
          "The main file was damaged. The previous copy was loaded and the damaged one was kept."
          TranslationKey.SaveUpdatedTitle, "Carrera actualizada", "Career updated"
          TranslationKey.SaveFailedTitle, "No se pudo guardar", "Could not save"
          TranslationKey.ResultWon, "Ganaste: {score}", "Won: {score}"
          TranslationKey.ResultLost, "Perdiste: {score}", "Lost: {score}"
          TranslationKey.ResultDrawn, "Empataste: {score}", "Drew: {score}"
          TranslationKey.ConsequenceBoard, "Directiva {from} → {to}", "Board {from} → {to}"
          TranslationKey.ConsequenceFans, "Hinchada {from} → {to}", "Supporters {from} → {to}"
          TranslationKey.ConsequenceMorale, "Moral {from} → {to}", "Morale {from} → {to}"
          TranslationKey.SeasonFinish,
          "Terminaste {place}.º de {clubs} en {league}.",
          "You finished {place} of {clubs} in {league}."
          TranslationKey.SeasonComplete, "Terminó la temporada {season}", "Season {season} is over"
          TranslationKey.SeasonPromoted, "¡Ascendiste a {league}!", "Promoted to {league}!"
          TranslationKey.SeasonRelegated, "Descendiste a {league}", "Relegated to {league}"
          TranslationKey.SetupErrorCountry, "Elegí un país para seguir.", "Select a primary country before continuing."
          TranslationKey.SetupErrorLeague, "Elegí una liga para seguir.", "Select a league before continuing."
          TranslationKey.SetupErrorClub,
          "Elegí un club para crear la carrera.",
          "Select a club before creating the career."
          TranslationKey.SetupErrorData,
          "No se pudieron leer los datos del mundo. Recargá los mods y probá de nuevo.",
          "World data is unavailable. Reload the installed data and try again."
          TranslationKey.SetupErrorName,
          "Escribí tu nombre (dos letras como mínimo) para crear la carrera.",
          "Enter your name (two letters at least) to create the career."
          TranslationKey.SetupErrorManager,
          "El mundo se creó, pero falta tu entrenador. Probá crear la carrera de nuevo.",
          "The world was created but your manager is missing. Try creating the career again."
          TranslationKey.SetupErrorClubMissing,
          "Ese club no está en la liga elegida. Elegí otro.",
          "That club is not in the chosen league. Pick another one."
          TranslationKey.SetupCreatingWorld,
          "Creando el mundo: clubes, planteles y calendario...",
          "Creating the world: clubs, squads and fixtures..."
          TranslationKey.SightOwn, "Lo ves entrenar todos los días", "You watch him train every day"
          TranslationKey.SightReport,
          "Informe de ojeo · confianza {confidence}%",
          "Scout report · confidence {confidence}%"
          TranslationKey.SightHearsay,
          "Solo de oídas: nadie del club lo siguió todavía",
          "Hearsay only: nobody at the club has watched him yet"
          TranslationKey.SightScout, "Ojear", "Scout"
          TranslationKey.ScoutingSearchPlaceholder, "Buscar por nombre o club...", "Search by name or club..."
          TranslationKey.ScoutingLength, "Cuánto tiempo", "How long"
          TranslationKey.ScoutingScouts, "Quién va", "Who goes"
          TranslationKey.ScoutingBusy, "ocupado", "busy"
          TranslationKey.ScoutingJudging, "ojo {value}", "eye {value}"
          TranslationKey.ScoutingQuote,
          "{days} días · {cost} · el nivel se conocería con ±{half}",
          "{days} days · {cost} · level known to ±{half}"
          TranslationKey.ColumnUntil, "Vence", "Until"
          TranslationKey.ColumnPotential, "Potencial", "Potential"
          TranslationKey.ColumnCondition, "Estado", "Condition"
          TranslationKey.ColumnMorale, "Moral", "Morale"
          TranslationKey.ColumnDate, "Fecha", "Date"
          TranslationKey.ColumnMove, "Traspaso", "Move"
          TranslationKey.ColumnFee, "Monto", "Fee"
          TranslationKey.RivalSeenTitle, "Qué vio de tu equipo", "What he has seen of your side"
          TranslationKey.RivalSeenBody,
          "Partidos tuyos vistos: {count}. Espera que ataques sobre todo por {corridor}.",
          "Matches of yours watched: {count}. He expects you to attack mostly down {corridor}."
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
          "Avanza día a día. Se detiene si llega algo nuevo, si algo tuyo vence mañana, si perdés un jugador o si jugás.",
          "Advances day by day. Stops when something new arrives, something of yours runs out tomorrow, you lose a player or you play."
          TranslationKey.JourneyWorking, "Avanzando el día…", "Advancing the day…"
          TranslationKey.StopAfterDay, "Detener al terminar el día", "Stop after this day"
          TranslationKey.LineupReady, "Once disponible", "Lineup available"
          TranslationKey.LineupNeedsAttention, "Revisá el once antes de empezar", "Review the lineup before starting"
          TranslationKey.ReviewLineup, "Revisar once y táctica", "Review lineup and tactics"
          TranslationKey.PendingDecisions, "Mensajes por revisar: {count}", "Messages to review: {count}"
          TranslationKey.LineupCount, "{count}/11 puestos asignados", "{count}/11 positions assigned"
          TranslationKey.LineupEmpty, "Faltan {count} jugadores en el once.", "{count} starting positions are empty."
          TranslationKey.LineupTired,
          "Llegan cansados {count}: {names}. Rinden menos y se lesionan más.",
          "{count} arrive tired: {names}. They play below themselves and get hurt more."
          TranslationKey.LineupUnavailable, "No disponibles: {names}", "Unavailable: {names}"
          TranslationKey.LineupDuplicates,
          "Un jugador ocupa más de un puesto. Corrige el once.",
          "A player occupies more than one position. Review the lineup."
          TranslationKey.CurrentPlan, "Plan actual: {formation}", "Current plan: {formation}"
          TranslationKey.ChangesNextMatch,
          "Los cambios se usan en el próximo partido. Podés deshacerlos antes de empezar.",
          "Changes are used in your next match. You can undo them before starting."
          TranslationKey.StartPreparedMatch, "Confirmar once e iniciar partido", "Confirm lineup and start match"
          TranslationKey.BeforeKickoff, "Antes del inicio", "Before kickoff"
          TranslationKey.PreparationHint,
          "El partido aún no empezó. Revisá tu equipo: al empezar se usan el once y las instrucciones actuales.",
          "The match has not started. Review your team; kickoff uses your current lineup and instructions."
          TranslationKey.NoScheduledFixture,
          "No hay otro partido programado. Podés revisar el calendario o avanzar un día.",
          "No further match is scheduled. Review the calendar or advance one day."
          TranslationKey.ResultRecorded, "Resultado registrado", "Result recorded"
          TranslationKey.ResultAwaitingConfirmation,
          "Partido terminado · pendiente de registrar",
          "Match finished · awaiting confirmation"
          TranslationKey.ConfirmMatchResult, "Registrar resultado y continuar", "Record result and continue"
          TranslationKey.OpenLastResult, "Revisar último resultado", "Review last result"
          TranslationKey.ReturnHome, "Volver a Hoy", "Back to Today"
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
          TranslationKey.CauseSquadFatigue,
          "{team} se desfondó físicamente desde el {minute} ({players} sin piernas) y recibió {goals} en ese tramo.",
          "{team} ran out of legs from {minute} ({players} exhausted) and conceded {goals} over that spell."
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
          TranslationKey.CauseBeaten,
          "{team} dejó en cancha a {player}, superado una y otra vez desde el {minute}, y después recibió {goals}.",
          "{team} kept {player} on, beaten again and again from {minute}, and conceded {goals} after that."
          TranslationKey.CauseRivalRead,
          "{team} supo {answer} y marcó {goals} después.",
          "{team} chose to {answer} and scored {goals} after."
          TranslationKey.AnswerAttackTiredDefender,
          "cargar el juego sobre {name}, que estaba agotado",
          "send play at {name}, who was exhausted"
          TranslationKey.AnswerAttackBeatenDefender,
          "cargar el juego sobre {name}, a quien venían superando",
          "send play at {name}, who kept being beaten"
          TranslationKey.AnswerOverTheTop, "buscar la espalda de una línea adelantada", "play in behind a high line"
          TranslationKey.AnswerStretchDeepBlock, "abrir el campo contra un bloque bajo", "go wide against a deep block"
          TranslationKey.AnswerDropLine, "retrasar su línea", "drop its line"
          TranslationKey.AnswerGoLonger, "saltarse la presión con juego largo", "go long over the press"
          TranslationKey.AnswerShieldFlank, "cerrar la banda por la que sufría", "close the flank it suffered down"
          TranslationKey.AnswerCommitForward, "sumar gente en ataque", "send more men forward"
          TranslationKey.AdviceTired,
          "Cámbialo antes: el rival carga el juego sobre quien no puede más.",
          "Change him sooner: a rival sends play at the man who is spent."
          TranslationKey.AdviceSquadFatigue,
          "Rota el once o haz los cambios antes: con varios titulares fundidos el equipo pierde las marcas y los cierres.",
          "Rotate the XI or make changes earlier: once several starters fade, the team loses its marks and recovery runs."
          TranslationKey.AdviceBeaten,
          "Cámbialo antes o baja la línea para darle cobertura.",
          "Change him sooner, or drop the line to give him cover."
          TranslationKey.AdviceWasteful,
          "Entrena la definición o alinea a quien mejor remata.",
          "Work on finishing, or pick whoever finishes best."
          TranslationKey.AdviceSetPieces,
          "Revisa la defensa de la pelota parada en Tácticas.",
          "Review how you defend set pieces in Tactics."
          TranslationKey.AdviceManDown,
          "Saca a tiempo al amonestado y baja la presión.",
          "Take a booked player off in time and ease the press."
          TranslationKey.AdviceRivalPlan,
          "Cuando el rival cambia, responde: ajusta la altura de tu línea o la presión.",
          "When the rival changes, answer him: adjust your line height or your press."
          TranslationKey.AdviceWing,
          "Estrecha esa banda o cambia al lateral que la defiende.",
          "Close that flank, or change the full back who defends it."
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
          TranslationKey.SituationExpires,
          "Si no respondés antes del {date}, cuenta como: {choice}.",
          "If you have not answered by {date}, it counts as: {choice}."
          TranslationKey.MoraleHistoryTitle, "MORAL Y CAUSAS RECIENTES", "MORALE & RECENT CAUSES"
          TranslationKey.MoraleHistoryEmpty, "Sin cambios recientes de moral.", "No recent morale shifts."
          TranslationKey.ActivePromiseTitle, "PROMESA ACTIVA", "ACTIVE PROMISE"
          TranslationKey.ActivePromiseBy, "{what}, antes del {date}", "{what}, by {date}"
          TranslationKey.PromisesTitle, "LO QUE PROMETISTE", "WHAT YOU PROMISED"
          TranslationKey.PromiseDaysLeft, "{date} · quedan {days} días", "{date} · {days} days left"
          TranslationKey.PromiseDueToday, "Vence hoy", "Due today"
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
          TranslationKey.MoraleCauseContractRenewed, "Contrato renovado", "Contract renewed"
          TranslationKey.MoraleCauseContractPromised, "Contrato prometido", "New contract promised"
          TranslationKey.MoraleCauseMovePromised, "Salida prometida", "Move promised"
          TranslationKey.MoraleCauseOfferDeclined, "Oferta rechazada", "Offer turned down"
          TranslationKey.MoraleCauseTookHisSide, "Lo bancaste", "You backed him"
          TranslationKey.MoraleCauseTookAnotherSide, "Te pusiste en contra", "You sided against him"
          TranslationKey.MoraleCauseSettledIn, "Se adaptó", "Settled in"
          TranslationKey.MoraleCauseStillHomesick, "No se adapta", "Still homesick"
          TranslationKey.MoraleCauseFarewellSeason, "Despedida", "Farewell"
          TranslationKey.MoraleCauseFarewellDenied, "Despedida negada", "Farewell denied"
          TranslationKey.MoraleCauseDressingRoomTalk, "Clima del vestuario", "Mood of the dressing room"
          TranslationKey.MoraleCauseDerbyTalk, "Cruce con el rival en la prensa", "Words with a rival in the press"
          TranslationKey.ClubPulseTitle, "PULSO DEL VESTUARIO Y MERCADO", "DRESSING ROOM & MARKET PULSE"
          TranslationKey.ClubPulseOpenDecisions, "{count} decisiones abiertas", "{count} open decisions"
          TranslationKey.ClubPulseIncomingBids, "{count} ofertas recibidas", "{count} incoming bids"
          TranslationKey.ClubPulseUnhappyPlayers, "{count} jugadores inquietos", "{count} unsettled players"
          TranslationKey.ClubPulseMarketMoves, "{count} movimientos en el mercado", "{count} recent market moves"
          TranslationKey.ClubPulseOpenDecisionsOne, "1 decisión abierta", "1 open decision"
          TranslationKey.ClubPulseIncomingBidsOne, "1 oferta recibida", "1 incoming bid"
          TranslationKey.ClubPulseUnhappyPlayersOne, "1 jugador inquieto", "1 unsettled player"
          TranslationKey.ClubPulseMarketMovesOne, "1 movimiento en el mercado", "1 recent market move"
          TranslationKey.ClubPulseQuiet,
          "Vestuario tranquilo y sin ofertas pendientes.",
          "Calm dressing room and no pending bids."
          TranslationKey.ReviewArea, "Abrir {area}", "Open {area}"
          TranslationKey.AdvanceLastCall,
          "Esto vence mañana. Si seguís sin contestar, lo dejás pasar.",
          "This runs out tomorrow. Going on without an answer lets it pass."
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
          TranslationKey.MatchPeriodFirst, "1T", "1H"
          TranslationKey.MatchPeriodSecond, "2T", "2H"
          TranslationKey.MatchPeriodBreak, "DESC", "HT"
          TranslationKey.MatchPeriodExtraFirst, "1TE", "ET1"
          TranslationKey.MatchPeriodExtraSecond, "2TE", "ET2"
          TranslationKey.MatchPeriodShootout, "PEN", "PEN"
          TranslationKey.MatchPeriodOver, "FIN", "FT"
          TranslationKey.MatchStatusFullTime, "FINAL", "FULL-TIME"
          TranslationKey.MatchStatusFailed, "ERROR: {message}", "ERROR: {message}"
          TranslationKey.MatchKeyMoment, "MOMENTO CLAVE", "KEY MOMENT"
          TranslationKey.MatchKeyOurGoal, "¡Gol de tu equipo!", "Your team scores!"
          TranslationKey.MatchKeyRivalGoal, "Gol del rival", "The rival scores"
          TranslationKey.MatchKeyOurRed, "{name}, expulsado", "{name} is sent off"
          TranslationKey.MatchKeyRivalRed, "{name} (rival), expulsado", "{name} (rival) is sent off"
          TranslationKey.MatchKeyTiring, "{name} está agotado ({condition}%)", "{name} is exhausted ({condition}%)"
          TranslationKey.MatchKeyBeaten,
          "A {name} ya lo han superado {times} veces",
          "{name} has now been beaten {times} times"
          TranslationKey.MatchAdviceTiring,
          "Lee y decide peor. Cámbialo antes de que el rival cargue su zona",
          "He sees and decides worse. Change him before the rival goes at him"
          TranslationKey.MatchAdviceBeaten,
          "Cámbialo o baja la línea para darle cobertura",
          "Change him, or drop the line to give him cover"
          TranslationKey.MatchAnswerAttackTiredDefender,
          "El rival carga el juego sobre {name}, que está agotado",
          "The rival is sending play at {name}, who is exhausted"
          TranslationKey.MatchAnswerAttackBeatenDefender,
          "El rival carga el juego sobre {name}: ha visto que lo superan",
          "The rival is sending play at {name}: they saw him being beaten"
          TranslationKey.MatchAnswerOverTheTop,
          "El rival busca la espalda de tu línea adelantada",
          "The rival is playing in behind your high line"
          TranslationKey.MatchAnswerStretchDeepBlock,
          "El rival abre el campo contra tu bloque bajo",
          "The rival is going wide against your deep block"
          TranslationKey.MatchAnswerDropLine,
          "El rival retrasa su línea: le ganabas la espalda",
          "The rival is dropping their line: you were getting in behind"
          TranslationKey.MatchAnswerGoLonger,
          "El rival juega más largo para saltarse tu presión",
          "The rival is going longer to skip your press"
          TranslationKey.MatchAnswerShieldFlank,
          "El rival se cierra: tus centros le hacen daño",
          "The rival is narrowing up: your crosses are hurting them"
          TranslationKey.MatchAnswerCommitForward,
          "El rival suma gente arriba: no te generaba ocasiones",
          "The rival is sending men forward: they were creating nothing"
          TranslationKey.MatchAnswerAdviceAttackTiredDefender,
          "Cámbialo o baja la línea para cubrirlo",
          "Change him, or drop the line to cover him"
          TranslationKey.MatchAnswerAdviceAttackBeatenDefender,
          "Cámbialo o baja la línea para cubrirlo",
          "Change him, or drop the line to cover him"
          TranslationKey.MatchAnswerAdviceOverTheTop,
          "Baja la línea o presiona a quien lanza",
          "Drop the line, or press whoever plays the pass"
          TranslationKey.MatchAnswerAdviceStretchDeepBlock,
          "Ensancha el equipo o sal a contragolpear",
          "Widen the team, or hit them on the break"
          TranslationKey.MatchAnswerAdviceDropLine,
          "Queda menos espacio atrás: toca más en corto",
          "There is less room behind: play shorter"
          TranslationKey.MatchAnswerAdviceGoLonger,
          "Baja la línea y gana los balones largos",
          "Drop the line and win the long balls"
          TranslationKey.MatchAnswerAdviceShieldFlank,
          "Queda sitio en el otro costado: cambia de banda",
          "There is room on the far side: switch the play"
          TranslationKey.MatchAnswerAdviceCommitForward,
          "Deja espacio atrás: sal rápido",
          "They leave room behind: break quickly"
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
          TranslationKey.MatchYourTeam, "Tu equipo", "Your team"
          TranslationKey.MatchCouldNotStart, "El partido no pudo empezar", "The match could not start"
          TranslationKey.MatchFirstLoadDetail,
          "Armando el estadio. La primera vez tarda unos segundos más.",
          "Setting up the stadium. The first time takes a few seconds longer."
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
          TranslationKey.MatchSessionHint,
          "Hay un partido en curso. Se pausa al salir de su pantalla; vuelve al partido para gestionar cambios. Los cambios en Táctica de carrera se usarán en el próximo partido, no en el actual.",
          "A match is in progress. It pauses when you leave its screen; return to the match to manage changes. Career Tactics edits apply to the next match, not the current one."
          TranslationKey.AdvanceFailed,
          "El avance se detuvo. No se aplicó el paso fallido. Podés volver a intentar desde la fecha actual. Detalle: {error}",
          "Progress stopped. The failed step was not applied. You can retry from the current date. Detail: {error}"
          // Settings page
          TranslationKey.SettingsAppearance, "Apariencia", "Appearance"
          TranslationKey.SettingsMatch, "Partido", "Match"
          TranslationKey.SettingsCareer, "Carrera", "Career"
          TranslationKey.SettingsReset, "Restablecer", "Reset"
          // Transfers page
          TranslationKey.TransferTabWatchlist, "Seguimiento", "Watchlist"
          TranslationKey.TransferTabIncoming, "Recibidas", "Incoming"
          TranslationKey.TransferTabOutgoing, "Enviadas", "Outgoing"
          TranslationKey.TransferTabHistory, "Historial", "History"
          TranslationKey.TransferColPos, "POS", "POS"
          TranslationKey.TransferColCaPa, "NIVEL / POT.", "CA / PA"
          TranslationKey.TransferSearchPlaceholder, "Buscar jugadores...", "Search players..."
          TranslationKey.TransferFilterAll, "Todos", "All"
          TranslationKey.TransferFilterGk, "ARQ", "GK"
          TranslationKey.TransferFilterDef, "DEF", "DEF"
          TranslationKey.TransferFilterMid, "MED", "MID"
          TranslationKey.TransferFilterAtt, "DEL", "ATT"
          TranslationKey.TransferFilterFree, "LIBRES", "FREE"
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
          TranslationKey.TransferOnWatchlist, "Dejar de seguir", "Unfollow"
          TranslationKey.TransferAddWatchlist, "Seguir", "Follow"
          TranslationKey.TransferMakeOffer, "Hacer oferta", "Make Offer"
          TranslationKey.FreeAgentSign, "Fichar libre", "Sign free agent"
          TranslationKey.FreeAgentTerms,
          "Firma ya hasta junio de {until} por {wage}. Pide una prima de {fee}, que sale del presupuesto de fichajes.",
          "He signs now until June {until} on {wage}. He asks a signing fee of {fee}, out of the transfer budget."
          TranslationKey.FreeAgentSignedTitle, "Llegó {player}", "{player} has joined"
          TranslationKey.FreeAgentSignedBody,
          "Firmó hasta junio de {until} y cobra {wage}.",
          "He signed until June {until} on {wage}."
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
          TranslationKey.TransferUntil, "Hasta junio de {until}", "Until June {until}"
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
          // Inbox, Squad and Scouting pages
          TranslationKey.InboxUnreadCount, "{count} sin leer", "{count} unread"
          TranslationKey.InboxSelectMessage, "Elegí un mensaje", "Select a message"
          TranslationKey.InboxSelectMessageHint,
          "Elegí un mensaje de la lista para leerlo",
          "Choose a message from the list to read it"
          TranslationKey.ScoutingNewAssignment, "NUEVO ENCARGO", "NEW ASSIGNMENT"
          TranslationKey.ScoutingNewAssignmentHint,
          "Elegí a quién seguir y quién va. Cuanto más tiempo lo mire, más preciso el informe.",
          "Pick who to watch and who goes. The longer the look, the sharper the report."
          TranslationKey.ScoutingNoScout, "No hay scout disponible", "No scout available"
          TranslationKey.ScoutingNoScoutHint,
          "Contratá un scout o analista de reclutamiento para crear encargos.",
          "Hire a scout or recruitment analyst to create assignments."
          TranslationKey.ScoutingDays, "{days} días", "{days} days"
          TranslationKey.ScoutingCreateAssignment, "Crear encargo", "Create assignment"
          TranslationKey.ScoutingFreeAgent, "Libre", "Free agent"
          TranslationKey.ScoutingShortlist, "SEGUIMIENTO", "SHORTLIST"
          TranslationKey.ScoutingShortlistEmpty, "No seguís a nadie", "Shortlist empty"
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
          TranslationKey.FinanceStanding, "Situación", "Standing"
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
          TranslationKey.ContinentEurope, "Europa", "Europe"
          TranslationKey.ContinentSouthAmerica, "Sudamérica", "South America"
          TranslationKey.ContinentNorthAmerica, "Norte y Centroamérica", "North and Central America"
          TranslationKey.ContinentAfrica, "África", "Africa"
          TranslationKey.ContinentAsia, "Asia", "Asia"
          TranslationKey.ContinentOceania, "Oceanía", "Oceania"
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
          "The requested fixture is not a pending match for your club today."
          TranslationKey.SettingsSubtitle,
          "Los cambios se aplican y se guardan al instante.",
          "Changes apply and are saved right away."
          TranslationKey.SettingsLanguage, "Idioma", "Language"
          TranslationKey.SettingsLanguageHint, "Cambia todos los textos del juego.", "Changes every text in the game."
          TranslationKey.SettingsUiScale, "Tamaño de la interfaz", "Interface size"
          TranslationKey.SettingsUiScaleHint,
          "Agranda o achica todo a la vez: textos, botones y tablas.",
          "Makes everything larger or smaller together: text, buttons and tables."
          TranslationKey.SettingsAccentColor, "Color de acento", "Accent colour"
          TranslationKey.SettingsAccentHint,
          "El color de los botones y de lo que está seleccionado.",
          "The colour of buttons and of whatever is selected."
          TranslationKey.SettingsHighContrast, "Alto contraste", "High contrast"
          TranslationKey.SettingsHighContrastHint,
          "Bordes y textos secundarios más claros.",
          "Brighter borders and secondary text."
          TranslationKey.SettingsMatchPace, "Ritmo del partido", "Match pace"
          TranslationKey.SettingsMatchPaceHint,
          "Cuánto se ve de un partido en vivo a velocidad normal. También se cambia durante el partido.",
          "How much of a live match plays at normal speed. It can also be changed during the match."
          TranslationKey.SettingsQuality, "Calidad del 3D", "3D quality"
          TranslationKey.SettingsQualityHint,
          "Bajala si el partido no va fluido.",
          "Lower it if the match does not run smoothly."
          TranslationKey.SettingsQualityLow, "Baja", "Low"
          TranslationKey.SettingsQualityMedium, "Media", "Medium"
          TranslationKey.SettingsQualityHigh, "Alta", "High"
          TranslationKey.SettingsQualityUltra, "Ultra", "Ultra"
          TranslationKey.SettingsFrameRate, "Cuadros por segundo", "Frames per second"
          TranslationKey.SettingsFrameRateHint,
          "Cuántos dibuja el partido. Con un límite, la placa de video trabaja menos y calienta menos.",
          "How many the match draws. With a limit the graphics card works less and runs cooler."
          TranslationKey.SettingsFrameRateMonitor, "Los del monitor", "Match the monitor"
          TranslationKey.SettingsFrameRateUnlimited, "Sin límite", "No limit"
          TranslationKey.SettingsSound, "Sonido", "Sound"
          TranslationKey.SettingsSoundVolume, "Volumen", "Volume"
          TranslationKey.SettingsSoundVolumeHint,
          "Todo lo que se escucha durante un partido.",
          "Everything heard during a match."
          TranslationKey.SettingsSoundCrowd, "Público", "Crowd"
          TranslationKey.SettingsSoundCrowdHint,
          "Cuánto se escucha la tribuna por encima de la pelota y el silbato.",
          "How loud the stands are over the ball and the whistle."
          TranslationKey.SettingsSoundOff, "Sin sonido", "Off"
          TranslationKey.DifficultyRelaxed, "Relajada", "Relaxed"
          TranslationKey.DifficultyStandard, "Normal", "Standard"
          TranslationKey.DifficultyDemanding, "Exigente", "Demanding"
          TranslationKey.DifficultyRelaxedHint,
          "La directiva te da más margen y los rivales tardan el doble en leer cómo jugás.",
          "The board gives you more room and rivals take twice as long to read how you play."
          TranslationKey.DifficultyStandardHint,
          "La directiva te juzga como a cualquier técnico y los rivales estudian lo que te funciona.",
          "The board judges you like any other manager and rivals study what works for you."
          TranslationKey.DifficultyDemandingHint,
          "El ultimátum llega antes y los rivales responden a una receta ganadora en uno o dos partidos.",
          "The ultimatum comes sooner and rivals answer a winning recipe within one or two matches."
          TranslationKey.DifficultyMatchNote,
          "El fútbol dentro de la cancha es el mismo en las tres.",
          "The football on the pitch is the same in all three."
          TranslationKey.SettingsMods, "Mundos y mods", "Worlds and mods"
          TranslationKey.SettingsModsHint,
          "Si dos mods cambian lo mismo, vale el último de la lista.",
          "When two mods change the same thing, the last one in the list wins."
          TranslationKey.SettingsModsFrozen,
          "Esta carrera sigue con el contenido con el que empezó. Lo que cambies acá vale para la próxima.",
          "This career keeps the content it started with. What you change here applies to the next one."
          TranslationKey.SettingsModsFolder, "Carpeta de mods: {path}", "Mods folder: {path}"
          TranslationKey.SettingsModOrder, "Se carga en el puesto {order}", "Loads in place {order}"
          TranslationKey.SettingsModEarlier, "Cargar antes", "Load earlier"
          TranslationKey.SettingsModLater, "Cargar después", "Load later"
          TranslationKey.SettingsModErrors, "Hay contenido que no se pudo cargar", "Some content could not be loaded"
          TranslationKey.SettingsReloadMods, "Volver a cargar", "Reload"
          TranslationKey.SettingsSaveFailed, "No se pudieron guardar los ajustes", "The settings could not be saved" ]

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

    let attackingRoutine (r: AttackingRoutine) =
        match r with
        | AttackingRoutine.Mixed -> TranslationKey.AttackMixed, TranslationKey.AttackMixedDesc
        | AttackingRoutine.NearPost -> TranslationKey.AttackNearPost, TranslationKey.AttackNearPostDesc
        | AttackingRoutine.FarPost -> TranslationKey.AttackFarPost, TranslationKey.AttackFarPostDesc
        | AttackingRoutine.Short -> TranslationKey.AttackShort, TranslationKey.AttackShortDesc

    let defendingRoutine (r: DefendingRoutine) =
        match r with
        | DefendingRoutine.Mixed -> TranslationKey.DefendMixed, TranslationKey.DefendMixedDesc
        | DefendingRoutine.Zonal -> TranslationKey.DefendZonal, TranslationKey.DefendZonalDesc
        | DefendingRoutine.ManToMan -> TranslationKey.DefendManToMan, TranslationKey.DefendManToManDesc
        | DefendingRoutine.StayForward -> TranslationKey.DefendStayForward, TranslationKey.DefendStayForwardDesc

    let oppositionOrder (order: OppositionOrder option) =
        match order with
        | Some OppositionOrder.TightMark -> TranslationKey.OrderTightMark
        | Some OppositionOrder.PressHard -> TranslationKey.OrderPressHard
        | None -> TranslationKey.OrderNone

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
