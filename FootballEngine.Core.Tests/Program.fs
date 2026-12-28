module FootballEngine.Core.Tests.Program

open Expecto
open FootballEngine.Core.Tests.Diagnostics.Gate0Tests
open FootballEngine.Core.Tests.Contracts.RngTests
open FootballEngine.Core.Tests.Contracts.ClockTests
open FootballEngine.Core.Tests.Contracts.EventFlagTests
open FootballEngine.Core.Tests.Contracts.ConfigTests
open FootballEngine.Core.Tests.Systems.Ball.PhysicsTests
open FootballEngine.Core.Tests.Systems.Ball.Gate1ImpulseTests
open FootballEngine.Core.Tests.Systems.Ball.ContactTests
open FootballEngine.Core.Tests.Systems.Ball.OutcomeTests
open FootballEngine.Core.Tests.Systems.Ball.PossessionTests
open FootballEngine.Core.Tests.Stepper.SchedulerTests
open FootballEngine.Core.Tests.Stepper.FlowTests
open FootballEngine.Core.Tests.Stepper.MatchClockTests
open FootballEngine.Core.Tests.Stepper.StepperTests
open FootballEngine.Core.Tests.Stepper.DeterminismTests
open FootballEngine.Core.Tests.Stepper.MatchFactoryTests
open FootballEngine.Core.Tests.Stepper.ChainSequenceTests
open FootballEngine.Core.Tests.Systems.Referee.FoulsTests
open FootballEngine.Core.Tests.Systems.Referee.VARTests
open FootballEngine.Core.Tests.Systems.Referee.CardsTests
open FootballEngine.Core.Tests.Systems.Ball.GoalDetectionTests
open FootballEngine.Core.Tests.Systems.Players.PerceptionTests
open FootballEngine.Core.Tests.Systems.Players.DecisionTests
open FootballEngine.Core.Tests.Systems.Players.PlannerTests
open FootballEngine.Core.Tests.Systems.Players.PlannerEvaluatorTests
open FootballEngine.Core.Tests.Systems.Players.SteeringTests
open FootballEngine.Core.Tests.Systems.Players.ChainIntegrationTests
open FootballEngine.Core.Tests.Systems.Players.ChainLifetimeTests
open FootballEngine.Core.Tests.Systems.Players.PlannerBudgetTests
open FootballEngine.Core.Tests.Systems.Players.Actions.PassTests
open FootballEngine.Core.Tests.Systems.Players.Actions.ShootoutTests
open FootballEngine.Core.Tests.Systems.Team.FormationTests
open FootballEngine.Core.Tests.Systems.Team.FieldEvaluatorTests
open FootballEngine.Core.Tests.Systems.Team.LateralPairsTests
open FootballEngine.Core.Tests.Systems.Team.InterceptTableTests
open FootballEngine.Core.Tests.Systems.Team.InterceptPressingTests
open FootballEngine.Core.Tests.Systems.Team.PositionTests
open FootballEngine.Core.Tests.Systems.Team.PositioningTests
open FootballEngine.Core.Tests.Systems.Team.DecideTests
open FootballEngine.Core.Tests.Systems.Team.PassInterceptTests
open FootballEngine.Core.Tests.Systems.Team.EmergentTests
open FootballEngine.Core.Tests.Systems.Team.OffsideLineTests
open FootballEngine.Core.Tests.Systems.Manager.ManagerTests
open FootballEngine.Core.Tests.Stepper.EventApplyTests
open FootballEngine.Core.Tests.Stepper.RestartContractTests
open FootballEngine.Core.Tests.Stepper.GoalkeeperSlotTests
open FootballEngine.Core.Tests.Stepper.SetPieceLawTests
open FootballEngine.Core.Tests.Stepper.SetPieceLayoutTests
open FootballEngine.Core.Tests.Stepper.SetPieceExecutionTests
open FootballEngine.Core.Tests.Contracts.StatsTests
open FootballEngine.Core.Tests.Contracts.ScoutingTests
open FootballEngine.Core.Tests.Contracts.SquadPlannerTests
open FootballEngine.Core.Tests.Contracts.ScoutingWorldTests
open FootballEngine.Core.Tests.Contracts.TrainingTests
open FootballEngine.Core.Tests.Contracts.TacticsTests
open FootballEngine.Core.Tests.Contracts.BoundaryTests
open FootballEngine.Core.Tests.Contracts.FinanceTests
open FootballEngine.Core.Tests.Contracts.MatchSessionTests
open FootballEngine.Core.Tests.Contracts.LivePresentationTests
open FootballEngine.Core.Tests.Contracts.DataLockTests
open FootballEngine.Core.Tests.GameData.ModContractTests
open FootballEngine.Core.Tests.GameData.ModResolutionTests
open FootballEngine.Core.Tests.GameData.ModPackageIoTests
open FootballEngine.Core.Tests.World.WorldKernelTests
open FootballEngine.Core.Tests.World.TransfersTests
open FootballEngine.Core.Tests.World.AiMarketTests
open FootballEngine.Core.Tests.World.CompetitionTests
open FootballEngine.Core.Tests.World.C07LongRunTests
open FootballEngine.Core.Tests.World.WorldGenerationTests
open FootballEngine.Core.Tests.World.AuthoredPlayersTests
open FootballEngine.Core.Tests.World.FreeAgentPoolTests

[<EntryPoint>]
let main argv =
    // Suites that simulate full matches, match corpora or seasons. The default run and the gate include them;
    // `--fast` (scripts/test.fsx --fast) leaves them out for the edit loop and never certifies a change.
    let fullOnly =
        [ FootballEngine.Core.Tests.Diagnostics.Gate0Tests.tests
          FootballEngine.Core.Tests.World.BeliefCalibrationTests.tests
          FootballEngine.Core.Tests.World.CorpusThreadTests.tests
          FootballEngine.Core.Tests.Systems.Players.OwnGoalSafetyTests.matchTests
          FootballEngine.Core.Tests.Systems.Players.StoppageRoamTests.matchTests
          FootballEngine.Core.Tests.Contracts.MotionEvidenceTests.tests
          FootballEngine.Core.Tests.Contracts.AttentionTests.tests
          FootballEngine.Core.Tests.Contracts.PlayerLookTests.tests
          FootballEngine.Core.Tests.Contracts.ObservationTests.tests
          determinismTests
          chainSequenceTests
          steeringTests
          FootballEngine.Core.Tests.Systems.Players.AgencyTests.tests
          plannerBudgetTests
          FootballEngine.Core.Tests.Kernels.RaceTests.tests
          FootballEngine.Core.Tests.Kernels.DetMathTests.tests
          FootballEngine.Core.Tests.Kernels.RollTableTests.tests
          FootballEngine.Core.Tests.Systems.Team.DefensiveTransitionTests.tests
          FootballEngine.Core.Tests.Systems.Team.CollectiveAttackTests.tests
          positioningTests
          restartContractTests
          FootballEngine.Core.Tests.Stepper.GoalkeeperSlotTests.goalkeeperSlotTests
          lawTests
          layoutAndTakerTests
          FootballEngine.Core.Tests.Stepper.SetPieceExecutionTests.setPieceExecutionTests
          FootballEngine.Core.Tests.Stepper.CognitionThreadTests.matchTests
          FootballEngine.Core.Tests.Contracts.MatchSessionTests.tests
          FootballEngine.Core.Tests.Contracts.LiveSquadTests.tests
          FootballEngine.Core.Tests.Contracts.LivePresentationTests.tests
          worldGenerationTests
          FootballEngine.Core.Tests.World.LeagueProfileTests.tests
          authoredPlayersTests
          freeAgentPoolTests
          FootballEngine.Core.Tests.World.RivalManagersTests.integration
          FootballEngine.Core.Tests.Systems.Manager.ManagerBrainTests.matchTests
          FootballEngine.Core.Tests.World.Pulse.MatchStoriesTests.tests
          FootballEngine.Core.Tests.World.Pulse.ProjectStoriesTests.tests
          FootballEngine.Core.Tests.World.Pulse.PressureTests.tests
          FootballEngine.Core.Tests.World.Pulse.JobMarketTests.tests
          FootballEngine.Core.Tests.World.Pulse.PlayerStoriesTests.tests
          FootballEngine.Core.Tests.World.Pulse.SeasonCeremonyTests.tests
          FootballEngine.Core.Tests.World.WorldAdvanceTests.tests
          FootballEngine.Core.Tests.World.PromotionChainTests.tests
          FootballEngine.Core.Tests.World.QualificationTests.tests
          FootballEngine.Core.Tests.World.RosterTests.seasonTests ]

    let everyRun =
        [ FootballEngine.Core.Tests.World.CoachLearningTests.tests
          FootballEngine.Core.Tests.World.QuickMatchTests.tests
          rngTests
          FootballEngine.Core.Tests.Contracts.SimdKernelsTests.simdKernelTests
          FootballEngine.Core.Tests.Contracts.ClockTests.clockTests
          eventFlagTests
          configTests
          physicsTests
          FootballEngine.Core.Tests.Systems.Ball.FootMotionTests.tests
          gate1ImpulseTests
          contactTests
          outcomeTests
          possessionTests
          FootballEngine.Core.Tests.Systems.Ball.StrikeTechniqueTests.strikeTechniqueTests
          FootballEngine.Core.Tests.Systems.Ball.SwingTests.swingTests
          FootballEngine.Core.Tests.Systems.Players.KeeperSaveTests.keeperSaveTests
          FootballEngine.Core.Tests.Systems.Players.KeeperSaveTests.aimTests
          FootballEngine.Core.Tests.Systems.Players.CarrierBeliefTests.tests
          FootballEngine.Core.Tests.Systems.Players.FatigueTests.tests
          FootballEngine.Core.Tests.Systems.Players.ShotBlockTests.shotBlockTests
          FootballEngine.Core.Tests.Systems.Team.MarkingTests.tests
          FootballEngine.Core.Tests.Systems.Team.MovementTests.tests
          FootballEngine.Core.Tests.Systems.Team.CollectiveAndIndividualIntelligenceTests.tests
          FootballEngine.Core.Tests.Systems.Players.AerialPlayTests.aerialPlayTests
          schedulerTests
          FootballEngine.Core.Tests.Stepper.CognitionThreadTests.ownershipTests
          flowTests
          matchClockTests
          stepperTests
          matchFactoryTests
          foulsTests
          varTests
          cardsTests
          goalDetectionTests
          FootballEngine.Core.Tests.Systems.Ball.BallFlightTests.tests
          FootballEngine.Core.Tests.Systems.Ball.EnvironmentTests.tests
          FootballEngine.Core.Tests.Systems.Players.LocomotionTests.tests
          perceptionTests
          FootballEngine.Core.Tests.Systems.Players.MentalMapTests.tests
          decisionTests
          plannerTests
          plannerEvaluatorTests
          FootballEngine.Core.Tests.Systems.Players.PlannerEquivalenceTests.tests
          chainIntegrationTests
          chainLifetimeTests
          FootballEngine.Core.Tests.Systems.Players.DuelContactTests.tests
          FootballEngine.Core.Tests.Systems.Players.DuelPhysicsTests.tests
          FootballEngine.Core.Tests.Contracts.ShotBeliefTests.tests
          FootballEngine.Core.Tests.Systems.Players.TackleFoulTests.tests
          FootballEngine.Core.Tests.Systems.Players.InjuryTests.tests
          FootballEngine.Core.Tests.Systems.MatchCausesTests.tests
          FootballEngine.Core.Tests.Systems.GoalCatalogTests.tests
          FootballEngine.Core.Tests.Systems.MatchReportTests.tests
          FootballEngine.Core.Tests.Systems.Players.OfficialsTests.tests
          FootballEngine.Core.Tests.Systems.Players.StoppageRoamTests.tests
          FootballEngine.Core.Tests.Systems.Players.RestartWaitTests.tests
          FootballEngine.Core.Tests.Systems.Players.ReactionCoherenceTests.tests
          FootballEngine.Core.Tests.Systems.Players.OwnGoalSafetyTests.tests
          FootballEngine.Core.Tests.Systems.Players.DeliberationTests.tests
          passTests
          shootoutTests
          formationTests
          fieldEvaluatorTests
          lateralPairsTests
          interceptTableTests
          interceptPressingTests
          positionTests
          FootballEngine.Core.Tests.Systems.Players.PlannerTests.temporalTests
          decideTests
          passInterceptTests
          emergentTests
          offsideLineTests
          FootballEngine.Core.Tests.Systems.Team.TacticalStaffAnalysisTests.tests
          managerTests
          FootballEngine.Core.Tests.Systems.Manager.ManagerBrainTests.brainTests
          FootballEngine.Core.Tests.Systems.Manager.ManagerBrainTests.systemTests
          FootballEngine.Core.Tests.World.RivalManagersTests.tests
          FootballEngine.Core.Tests.World.RivalManagersTests.quickMatchTests
          eventApplyTests
          statsTests
          scoutingTests
          squadPlannerTests
          scoutingWorldTests
          trainingTests
          tacticalPlanTests
          tacticsTests
          FootballEngine.Core.Tests.Contracts.BoundaryTests.tests
          FootballEngine.Core.Tests.Contracts.FinanceTests.tests
          dataLockTests
          FootballEngine.Core.Tests.GameData.ModContractTests.tests
          FootballEngine.Core.Tests.GameData.ModResolutionTests.modResolutionTests
          FootballEngine.Core.Tests.GameData.ModPackageIoTests.tests
          worldKernelTests
          FootballEngine.Core.Tests.World.TransfersTests.tests
          FootballEngine.Core.Tests.World.AiMarketTests.tests
          FootballEngine.Core.Tests.World.ClubIdentityTests.tests
          FootballEngine.Core.Tests.World.LiveMarketTests.tests
          FootballEngine.Core.Tests.World.MarketDramaTests.tests
          FootballEngine.Core.Tests.World.MarketMoneyTests.tests
          competitionTests
          FootballEngine.Core.Tests.World.CompetitionProgressTests.tests
          c07Tests
          FootballEngine.Core.Tests.World.WorldInvariantsTests.tests
          FootballEngine.Core.Tests.World.RosterTests.tests
          FootballEngine.Core.Tests.World.ManagerCommandsTests.tests
          FootballEngine.Core.Tests.World.AcademyTests.tests
          FootballEngine.Core.Tests.World.StadiumWorksTests.tests
          FootballEngine.Core.Tests.World.GameStateTests.tests
          FootballEngine.Core.Tests.World.SeasonCalendarTests.tests
          FootballEngine.Core.Tests.World.NationalTeamTests.tests
          FootballEngine.Core.Tests.World.WorldAgendaTests.tests
          FootballEngine.Core.Tests.World.WorldCostTests.tests
          FootballEngine.Core.Tests.World.PopulationTests.tests
          FootballEngine.Core.Tests.World.EconomyTests.tests
          FootballEngine.Core.Tests.World.ReputationTests.tests
          FootballEngine.Core.Tests.World.Pulse.WorldPulseTests.tests
          FootballEngine.Core.Tests.World.Pulse.MarketStoriesTests.tests
          FootballEngine.Core.Tests.World.PeopleTests.tests
          FootballEngine.Core.Tests.World.SituationTests.tests
          FootballEngine.Core.Tests.World.ManagerMemoryTests.tests
          FootballEngine.Core.Tests.World.ManagerCharacterTests.tests
          FootballEngine.Core.Tests.World.SituationKindTests.tests
          FootballEngine.Core.Tests.World.ClubFacilitiesTests.tests
          FootballEngine.Core.Tests.World.YouthPriorityTests.tests
          FootballEngine.Core.Tests.World.WorldScoutingTests.tests
          FootballEngine.Core.Tests.World.RivalryTests.tests ]

    let fast = argv |> Array.contains "--fast"
    let expectoArgs = argv |> Array.filter ((<>) "--fast")

    let tests =
        testList "FootballEngine.Core" (if fast then everyRun else everyRun @ fullOnly)

    runTestsWithCLIArgs [] expectoArgs tests
