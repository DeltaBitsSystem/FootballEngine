module FootballEngine.Client.Tests.Animation.SetPiecePostureTests

open System
open Expecto
open FootballEngine
open FootballEngine.Client.Animation
open FootballEngine.Client.Views.Components

let private config = SetPiecePostureConfig.defaultConfig

let private mkPlayer (id: int) (isHome: bool) (role: RestartRoleVisual) : RenderPlayer =
    { Id = PlayerId id
      Position = Vector2.zero
      Height = 0.0
      VelocityZ = 0.0
      Velocity = Vector2.zero
      Acceleration = Vector2.zero
      BodyFacing = 0.0
      AngularVelocity = 0.0
      TravelDistance = 0.0
      State = Idle
      VisualSlot = id % 11
      ShortName = $"P{id}"
      Condition = 95
      IsHome = isHome
      HasBall = false
      IsSidelined = false
      RestartRole = role }

let private mkRestart (id: uint64) (kind: RestartVisual) (phase: RestartPhaseVisual) (executor: int) : RenderRestart =
    { Id = id
      Kind = kind
      Phase = phase
      Home = true
      Executor = ValueSome(PlayerId executor)
      SinceSeconds = 0.0
      Spot = Vector2.zero }

let private weightOf (pose: SetPiecePose voption) =
    match pose with
    | ValueSome p -> p.Weight
    | ValueNone -> 0.0f

let private routineOf (pose: SetPiecePose voption) =
    match pose with
    | ValueSome p -> p.Routine
    | ValueNone -> NoRoutine

[<Tests>]
let tests =
    testList
        "FootballEngine.Client.SetPiecePosture"
        [ test "default config validates and rejects inverted speed thresholds" {
              Expect.isTrue (SetPiecePostureConfig.validate config) "default config holds"

              Expect.isFalse
                  (SetPiecePostureConfig.validate
                      { config with
                          MoveFadeEndSpeed = config.MoveFadeStartSpeed })
                  "end speed must exceed start speed"
          }

          test "kickoff waiting players display natural variety of stretches and warm-up routines" {
              let restart = mkRestart 1UL RestartVisual.KickOff RestartPhaseVisual.Positioning 9

              let routines =
                  [ 1..22 ]
                  |> List.filter (fun id -> id <> 9)
                  |> List.map (fun id ->
                      let role =
                          if id = 1 || id = 12 then
                              RestartRoleVisual.Goalkeeper
                          else
                              RestartRoleVisual.Support

                      let p = mkPlayer id (id <= 11) role
                      routineOf (SetPiecePosture.select config restart p 1.8f 0.0f 20.0f 0.0f))
                  |> List.filter (fun r -> r <> NoRoutine)

              let distinct = List.distinct routines

              Expect.isGreaterThanOrEqual
                  distinct.Length
                  5
                  "kickoff shows multiple distinct stretches and warm-up habits"

              Expect.contains distinct QuadStretch "some waiting players stretch their quads"
              Expect.contains distinct GroinLungeStretch "some waiting players do a groin lunge stretch"
              Expect.contains distinct ToeBounceWarmup "some waiting players bounce lightly on their toes"
          }

          test "free-kick wall players adopt WallProtect and keep it while stationary" {
              let restart = mkRestart 7UL RestartVisual.FreeKick RestartPhaseVisual.Positioning 10
              let wall = mkPlayer 4 false RestartRoleVisual.Wall
              let p1 = SetPiecePosture.select config restart wall 2.0f 0.0f 9.2f 0.0f
              Expect.equal (routineOf p1) WallProtect "wall defender clasps hands protectively"
              Expect.isGreaterThan (weightOf p1) 0.95f "wall posture is fully engaged"

              let authRestart =
                  { restart with
                      Phase = RestartPhaseVisual.Authorized }

              let p2 = SetPiecePosture.select config authRestart wall 4.0f 0.0f 9.2f 0.0f
              Expect.equal (routineOf p2) WallProtect "wall stays disciplined through authorization"
          }

          test "corner taker signals overhead during setup and releases when authorized to run up" {
              let setup = mkRestart 12UL RestartVisual.Corner RestartPhaseVisual.Positioning 7
              let taker = mkPlayer 7 true RestartRoleVisual.Executor
              let pSetup = SetPiecePosture.select config setup taker 2.5f 0.0f 2.5f 0.0f
              Expect.equal (routineOf pSetup) CornerSignalRaise "corner taker raises arm to signal"
              Expect.isGreaterThan (weightOf pSetup) 0.95f "signal is clearly visible"

              let runUp =
                  { setup with
                      Phase = RestartPhaseVisual.Authorized }

              let pRunUp = SetPiecePosture.select config runUp taker 5.0f 2.5f 1.2f 0.0f
              Expect.equal (weightOf pRunUp) 0.0f "taker cleanly releases signal once running up"
          }

          test "throw-in taker holds and scans near the touchline when holding the ball while receivers call" {
              let restart = mkRestart 19UL RestartVisual.ThrowIn RestartPhaseVisual.Positioning 2
              let taker = mkPlayer 2 true RestartRoleVisual.Executor
              let receiver = mkPlayer 8 true RestartRoleVisual.Receiver
              let pTakerHeld = SetPiecePosture.select config restart taker 2.0f 0.0f 0.4f 1.24f
              let pTakerGround = SetPiecePosture.select config restart taker 2.0f 0.0f 0.4f 0.0f
              let pRec = SetPiecePosture.select config restart receiver 2.0f 0.0f 6.0f 1.24f

              Expect.equal
                  (routineOf pTakerHeld)
                  ThrowInHoldAndScan
                  "thrower holds elevated ball at chest and scans options"

              Expect.equal
                  (routineOf pTakerGround)
                  FocusedBreath
                  "thrower never mimes holding an invisible ball on the grass"

              Expect.equal (routineOf pRec) CallForBall "short receiver beckons for the throw"
          }

          test "set-piece posture blends smoothly over time and yields cleanly to movement" {
              let restart = mkRestart 5UL RestartVisual.KickOff RestartPhaseVisual.Positioning 9
              let player = mkPlayer 5 true RestartRoleVisual.Support

              for tick in 0..240 do
                  let t0 = float32 tick / 40.0f
                  let t1 = float32 (tick + 1) / 40.0f
                  let w0 = weightOf (SetPiecePosture.select config restart player t0 0.0f 18.0f 0.0f)
                  let w1 = weightOf (SetPiecePosture.select config restart player t1 0.0f 18.0f 0.0f)
                  Expect.isLessThan (abs (w1 - w0)) 0.12f $"smooth blend across tick {tick}"

              let moving = SetPiecePosture.select config restart player 1.8f 2.2f 18.0f 0.0f
              Expect.equal (weightOf moving) 0.0f "jogging player yields set-piece stretch cleanly to locomotion"
          }

          test "penalty goalkeeper keeps GoalkeeperSetReady crouched stance during lateral line shuffle" {
              let restart = mkRestart 23UL RestartVisual.Penalty RestartPhaseVisual.Positioning 9
              let keeper = mkPlayer 12 false RestartRoleVisual.Goalkeeper
              let pStill = SetPiecePosture.select config restart keeper 3.0f 0.0f 11.0f 0.0f
              let pShuffle = SetPiecePosture.select config restart keeper 3.0f 0.50f 11.0f 0.0f
              let pDive = SetPiecePosture.select config restart keeper 3.0f 2.4f 11.0f 0.0f

              Expect.equal (routineOf pStill) GoalkeeperSetReady "keeper adopts crouched ready stance"
              Expect.isGreaterThan (weightOf pStill) 0.95f "stationary keeper is fully engaged"
              Expect.equal (routineOf pShuffle) GoalkeeperSetReady "keeper stays in ready stance while shuffling"
              Expect.isGreaterThan (weightOf pShuffle) 0.95f "lateral line shuffle never drops ready stance"
              Expect.equal (weightOf pDive) 0.0f "fast dive or sprint releases set-piece stance cleanly"
          } ]
