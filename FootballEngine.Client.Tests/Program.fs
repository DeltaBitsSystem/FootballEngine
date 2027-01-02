module FootballEngine.Client.Tests.Program

open Expecto
open FootballEngine.Client.Tests.ModEditorTests
open FootballEngine.Client.Tests.PersistenceTests
open FootballEngine.Client.Tests.RoutingTests
open FootballEngine.Client.Tests.TacticsDraftTests
open FootballEngine.Client.Tests

[<EntryPoint>]
let main argv =
    // The whole Client suite already fits the edit loop, so `--fast` selects everything.
    runTestsWithCLIArgs
        []
        (argv |> Array.filter ((<>) "--fast"))
        (testList
            "FootballEngine.Client"
            [ tests
              SaveFormatTests.tests
              routingTests
              NewsPageTests.tests
              ProjectTextTests.tests
              JobsPageTests.tests
              EntityLinkTests.tests
              LocalizedTextTests.tests
              TransferOffersTests.tests
              AgendaTests.tests
              LessonsTests.tests
              SaveShapeTests.tests
              ScoutingAssignmentsTests.tests
              SituationInboxTests.tests
              ViewerQualityTests.tests
              tacticsTests
              ModEditorTests.tests
              ModEditorPackageTests.tests
              BuiltinWorldTests.tests
              LiveMatchTests.tests
              KeyMomentsTests.tests
              NavigationTests.tests
              ThemeTests.tests
              CommandPaletteTests.tests
              SetPieceClipCatalogueTests.tests
              RivalCoachPresenterTests.tests
              CharacterAnimationTests.tests
              AthleteDressTests.tests
              AthleteShapeTests.tests
              Animation.FootworkTests.tests
              Animation.BallInteractionTests.tests
              Animation.MotionRuntimeTests.tests
              Animation.MotionTimelineTests.tests
              Animation.MotionDatabaseTests.tests
              Animation.MotionMatchingTests.tests
              Animation.ThrowInArmTests.tests
              MatchOnPitchTests.tests
              Animation.FallPoseTests.tests
              Animation.CelebrationTests.tests
              Animation.SetPiecePostureTests.tests
              Animation.FootGroundingTests.tests
              Animation.BiomechanicsQaTests.tests
              HdrLightingTests.tests
              ViewerPresentationTests.tests
              PitchMarkingsTests.tests
              MatchDiagnosticsTests.tests
              MatchHudTests.tests
              StadiumLayoutTests.tests
              Match3DFoundationTests.tests
              Match3DSceneTests.tests
              StadiumGeometryTests.tests
              GoalNetClothTests.tests
              StadiumDetailTests.tests
              BoardsTests.tests
              PlayReadingTests.tests
              CrowdMeshTests.tests
              MatchSoundTests.tests
              SoundTrackTests.tests
              AppUpdaterTests.tests ])
