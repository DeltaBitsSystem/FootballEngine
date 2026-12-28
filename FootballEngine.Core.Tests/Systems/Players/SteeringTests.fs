namespace FootballEngine.Core.Tests.Systems.Players

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module SteeringTests =

    let private ctx = TestBuilders.formationCtx ()

    let private systemContext =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private buffer () =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    let private stepIntent world =
        PlayerIntent.step systemContext (Rng.ofSeed 1UL) world (buffer ()) |> ignore

    let private stepSteering world =
        CognitionLatch.step systemContext (Rng.ofSeed 0UL) world (buffer ()) |> ignore
        PlayerSteering.step systemContext (Rng.ofSeed 1UL) world (buffer ()) |> ignore

    let private stepContact world =
        ContactDynamics.step systemContext (Rng.ofSeed 1UL) world (buffer ()) |> ignore

    let steeringTests =
        testList
            "FootballEngine.Core.Systems.Players.SteeringTests"
            [ testCase "settled players attend the ball instead of orbiting small shape corrections" (fun _ ->
                  let world = TestBuilders.formationWorld ()
                  let frame = world.Home.Frame
                  let slot = 5
                  frame.PosX[slot] <- 0.0f
                  frame.PosY[slot] <- 0.0f
                  frame.BodyFacing[slot] <- -1.0f
                  frame.Intent.Kind[slot] <- IntentCode.HoldPosition
                  frame.Intent.Phase[slot] <- IntentPhase.Executing

                  world.State <-
                      { world.State with
                          Flow = MatchFlow.Live
                          Ball =
                              { world.State.Ball with
                                  Position =
                                      { world.State.Ball.Position with
                                          X = 15.0<meter>
                                          Y = 0.0<meter> } } }

                  for teammate = 0 to frame.PosX.Length - 1 do
                      if teammate <> slot then
                          frame.PosX[teammate] <- float32 (10 + teammate)
                          frame.PosY[teammate] <- 15.0f

                  for opponent in MatchWorld.activeSlots world.Away.Frame do
                      world.Away.Frame.PosX[opponent] <- 30.0f + float32 opponent
                      world.Away.Frame.PosY[opponent] <- 20.0f

                  for tick = 0 to 159 do
                      let angle = float tick * 0.1
                      frame.Intent.TargetX[slot] <- frame.PosX[slot] + float32 (cos angle * 0.1)
                      frame.Intent.TargetY[slot] <- frame.PosY[slot] + float32 (sin angle * 0.1)
                      stepSteering world
                      stepContact world

                  let expected = atan2 (-float frame.PosY[slot]) (15.0 - float frame.PosX[slot])

                  let error =
                      atan2
                          (sin (float frame.BodyFacing[slot] - expected))
                          (cos (float frame.BodyFacing[slot] - expected))

                  Expect.isLessThan (abs error) 0.03 "body settles toward play, not the rotating micro target")
              testCase "continuous intent refreshes its target" (fun _ ->
                  let world = TestBuilders.formationWorld ()
                  let intent = world.Home.Frame.Intent
                  world.State <- { world.State with Tick = 100<subtick> }
                  intent.Kind[0] <- IntentCode.HoldPosition
                  intent.TargetX[0] <- 0.0f
                  intent.TargetY[0] <- 12.0f
                  intent.Phase[0] <- IntentPhase.Executing

                  TeamPosition.step systemContext (Rng.ofSeed 1UL) world (buffer ()) |> ignore
                  let expectedX = world.Home.Shape.TargetsX[0]
                  let expectedY = world.Home.Shape.TargetsY[0]
                  stepIntent world

                  Expect.equal intent.TargetX[0] expectedX "target follows role"
                  Expect.equal intent.TargetY[0] expectedY "stale target is replaced"
                  Expect.equal intent.CommittedAt[0] 100<subtick> "refresh is recorded")

              testCase "body flight emits one takeoff and landing without consuming randomness" (fun _ ->
                  let world = TestBuilders.formationWorld ()

                  world.State <-
                      { world.State with
                          Flow = MatchFlow.Live }

                  let frame = world.Home.Frame
                  let events = buffer ()
                  let rng = Rng.ofSeed 1UL
                  frame.JumpRequested[5] <- true
                  let result = ContactDynamics.step systemContext rng world events
                  Expect.equal result rng "body integration cannot affect random decisions"
                  Expect.isGreaterThan frame.PosZ[5] 0.0f "takeoff raises the body"
                  Expect.isFalse frame.JumpRequested[5] "request is consumed once"
                  frame.JumpRequested[5] <- true

                  for _ in 1..200 do
                      ContactDynamics.step systemContext rng world events |> ignore

                  Expect.equal frame.PosZ[5] 0.0f "landing never penetrates the pitch"
                  Expect.equal frame.VelZ[5] 0.0f "landing stops vertical motion"
                  Expect.equal frame.JumpSequence[5] 1UL "an airborne request cannot start a second jump"

                  Expect.equal
                      (events.Events
                       |> Seq.map _.Data
                       |> Seq.filter (function
                           | EventData.PlayerBodyFlight _ -> true
                           | _ -> false)
                       |> Seq.toList)
                      [ EventData.PlayerBodyFlight(world.Home.RosterIds[5], 1UL, true)
                        EventData.PlayerBodyFlight(world.Home.RosterIds[5], 1UL, false) ]
                      "takeoff and landing share a stable flight identity")

              testCase "continuous intent remains executing at its target" (fun _ ->
                  let world = TestBuilders.formationWorld ()
                  let frame = world.Home.Frame
                  let slot = 5
                  frame.Intent.Kind[slot] <- IntentCode.Support
                  frame.Intent.TargetX[slot] <- frame.PosX[slot]
                  frame.Intent.TargetY[slot] <- frame.PosY[slot]
                  frame.Intent.Phase[slot] <- IntentPhase.Executing

                  stepSteering world

                  Expect.equal
                      frame.Intent.Phase[slot]
                      IntentPhase.Executing
                      "arrival does not end continuous movement"

                  Expect.equal frame.Intent.ExitTrigger[slot] ExitTrigger.None "arrival does not fire an exit trigger")

              testCase "arrival proposes a stop and physical integration removes stale velocity" (fun _ ->
                  let world = TestBuilders.formationWorld ()
                  let frame = world.Home.Frame
                  let slot = 5
                  frame.PosX[slot] <- 0.0f
                  frame.PosY[slot] <- 0.0f
                  frame.VelX[slot] <- 6.0f
                  frame.VelY[slot] <- -3.0f
                  frame.Intent.Kind[slot] <- IntentCode.Support
                  frame.Intent.TargetX[slot] <- frame.PosX[slot]
                  frame.Intent.TargetY[slot] <- frame.PosY[slot]
                  frame.Intent.Phase[slot] <- IntentPhase.Executing

                  for teammate in 0 .. frame.PosX.Length - 1 do
                      if teammate <> slot then
                          frame.PosX[teammate] <- float32 (10 + teammate)
                          frame.PosY[teammate] <- float32 (10 + teammate)

                  stepSteering world

                  Expect.equal frame.TargetVelX[slot] 0.0f "arrival proposes zero x velocity"
                  Expect.equal frame.TargetVelY[slot] 0.0f "arrival proposes zero y velocity"

                  for _ in 1..100 do
                      stepContact world

                  Expect.isLessThan (abs frame.VelX[slot]) 0.001f "body solver decelerates x"
                  Expect.isLessThan (abs frame.VelY[slot]) 0.001f "body solver decelerates y")

              testCase "overlapping stationary teammates separate" (fun _ ->
                  let world = TestBuilders.formationWorld ()
                  let frame = world.Home.Frame
                  let x = frame.PosX[1]
                  let y = frame.PosY[1]
                  frame.PosX[2] <- x
                  frame.PosY[2] <- y

                  for slot in [ 1; 2 ] do
                      frame.Intent.Kind[slot] <- IntentCode.HoldPosition
                      frame.Intent.TargetX[slot] <- x
                      frame.Intent.TargetY[slot] <- y
                      frame.Intent.Phase[slot] <- IntentPhase.Executing

                  stepContact world

                  Expect.isTrue
                      (frame.PosX[1] <> frame.PosX[2] || frame.PosY[1] <> frame.PosY[2])
                      "static overlap receives a bounded positional correction")

              testCase "head-on body impact emits deterministic physical evidence" (fun _ ->
                  let world = TestBuilders.formationWorld ()
                  let events = buffer ()

                  for side, team in [ ClubSide.Home, world.Home; ClubSide.Away, world.Away ] do
                      for slot in MatchWorld.activeSlots team.Frame do
                          if not (side = ClubSide.Home && slot = 5) && not (side = ClubSide.Away && slot = 5) then
                              team.Frame.PosX[slot] <- if side = ClubSide.Home then -30.0f else 30.0f
                              team.Frame.PosY[slot] <- -20.0f + float32 slot * 4.0f

                  let home = world.Home.Frame
                  let away = world.Away.Frame
                  home.PosX[5] <- -0.22f
                  home.PosY[5] <- 0.0f
                  home.VelX[5] <- 8.0f
                  home.TargetVelX[5] <- 8.0f
                  away.PosX[5] <- 0.22f
                  away.PosY[5] <- 0.0f
                  away.VelX[5] <- -8.0f
                  away.TargetVelX[5] <- -8.0f

                  let distantBall =
                      { TestBuilders.emptyBall with
                          Position =
                              { TestBuilders.emptyBall.Position with
                                  X = 15.0<meter>
                                  Y = 20.0<meter>
                                  Z = 10.0<meter> } }

                  world.State <-
                      { world.State with
                          Flow = MatchFlow.Live
                          Ball = distantBall }

                  let rng = Rng.ofSeed 17UL
                  let next = ContactDynamics.step systemContext rng world events

                  Expect.equal next rng "physical resolution does not consume randomness"

                  let contact =
                      events.Events
                      |> Seq.tryPick (fun event ->
                          match event.Data with
                          | EventData.PhysicalContact contact -> Some contact
                          | _ -> None)
                      |> Option.defaultWith (fun () -> failtest "head-on collision emitted no physical record")

                  Expect.equal contact.Other (ValueSome world.Away.RosterIds[5]) "the opposing participant is recorded"
                  Expect.isGreaterThan contact.NormalImpulse 0.0 "closing velocity produces a normal impulse"

                  Expect.equal
                      contact.SupportBefore
                      BodySupport.DoubleFootSupport
                      "record preserves support before the impulse"

                  Expect.equal contact.SupportAfter BodySupport.NoBodySupport "falling response removes support"
                  Expect.isGreaterThan contact.Fraction 0.0 "impact occurs inside the swept subtick"
                  Expect.isLessThan contact.Fraction 1.0 "impact is not deferred past the subtick")

              testCase "steering cannot move a player beyond the pitch" (fun _ ->
                  let world = TestBuilders.formationWorld ()
                  let frame = world.Home.Frame
                  let slot = 5
                  frame.PosX[slot] <- float32 Pitch.HalfLength - 0.01f
                  frame.PosY[slot] <- float32 Pitch.HalfWidth - 0.01f
                  frame.Intent.Kind[slot] <- IntentCode.BallCarry
                  frame.Intent.TargetX[slot] <- 100.0f
                  frame.Intent.TargetY[slot] <- 100.0f
                  frame.Intent.Phase[slot] <- IntentPhase.Executing

                  stepSteering world
                  stepContact world

                  Expect.isLessThanOrEqual frame.PosX[slot] (float32 Pitch.HalfLength) "x remains in bounds"
                  Expect.isLessThanOrEqual frame.PosY[slot] (float32 Pitch.HalfWidth) "y remains in bounds")

              testCase "a carrier runs in the open and slows for a man in his way, not for one behind him" (fun _ ->
                  let paceWith rivalX =
                      let world = TestBuilders.formationWorld ()
                      let frame, rivals = world.Home.Frame, world.Away.Frame
                      let slot = 5

                      for other in MatchWorld.activeSlots frame do
                          frame.PosX[other] <- -45.0f
                          frame.PosY[other] <- float32 (other * 3 - 15)

                      for other in MatchWorld.activeSlots rivals do
                          rivals.PosX[other] <- -48.0f
                          rivals.PosY[other] <- float32 (other * 3 - 15)

                      rivals.PosX[4] <- rivalX
                      rivals.PosY[4] <- 0.0f
                      frame.PosX[slot] <- 0.0f
                      frame.PosY[slot] <- 0.0f
                      frame.Intent.Kind[slot] <- IntentCode.BallCarry
                      frame.Intent.Phase[slot] <- IntentPhase.Executing
                      frame.Intent.TargetX[slot] <- 20.0f
                      frame.Intent.TargetY[slot] <- 0.0f

                      world.State <-
                          { world.State with
                              Flow = MatchFlow.Live }

                      MatchWorld.updateBall world (fun ball ->
                          { ball with
                              Position =
                                  { ball.Position with
                                      X = 0.0<meter>
                                      Y = 0.0<meter> }
                              Control = BallControl.Controlled(ClubSide.Home, world.Home.RosterIds[slot]) })

                      stepSteering world
                      frame.TargetVelX[slot]

                  let crowded, chased, opened = paceWith 5.0f, paceWith -5.0f, paceWith -48.0f
                  Expect.isGreaterThan opened (crowded + 1.0f) "open ground is run at"
                  Expect.floatClose Accuracy.medium (float chased) (float opened) "a man behind him slows nobody")

              testCase "the body steers by the intention latched at the start of the tick" (fun _ ->
                  let world = TestBuilders.formationWorld ()
                  let frame = world.Home.Frame
                  let slot = 5
                  frame.PosX[slot] <- 0.0f
                  frame.PosY[slot] <- 0.0f
                  frame.Intent.Kind[slot] <- IntentCode.BallCarry
                  frame.Intent.TargetX[slot] <- 10.0f
                  frame.Intent.TargetY[slot] <- 0.0f
                  frame.Intent.Phase[slot] <- IntentPhase.Executing
                  CognitionLatch.step systemContext (Rng.ofSeed 0UL) world (buffer ()) |> ignore

                  // A decision taken during this tick reaches the body on the next one.
                  frame.Intent.TargetX[slot] <- -10.0f
                  PlayerSteering.step systemContext (Rng.ofSeed 1UL) world (buffer ()) |> ignore

                  Expect.isGreaterThan frame.TargetVelX[slot] 0.0f "this tick follows the latched target"

                  CognitionLatch.step systemContext (Rng.ofSeed 0UL) world (buffer ()) |> ignore
                  PlayerSteering.step systemContext (Rng.ofSeed 1UL) world (buffer ()) |> ignore

                  Expect.isLessThan frame.TargetVelX[slot] 0.0f "the next tick follows the new decision")

              testCase
                  "a carrier whose ball is out of his boot's reach runs to it before he goes to his target"
                  (fun _ ->
                      let steeredWith ballX =
                          let world = TestBuilders.formationWorld ()
                          let frame = world.Home.Frame
                          let slot = 5

                          for other in MatchWorld.activeSlots frame do
                              frame.PosX[other] <- -40.0f
                              frame.PosY[other] <- float32 (other * 3 - 15)

                          for other in MatchWorld.activeSlots world.Away.Frame do
                              world.Away.Frame.PosX[other] <- 40.0f
                              world.Away.Frame.PosY[other] <- float32 (other * 3 - 15)

                          frame.PosX[slot] <- 0.0f
                          frame.PosY[slot] <- 0.0f
                          frame.Intent.Kind[slot] <- IntentCode.BallCarry
                          frame.Intent.Phase[slot] <- IntentPhase.Executing
                          frame.Intent.TargetX[slot] <- 20.0f
                          frame.Intent.TargetY[slot] <- 0.0f

                          world.State <-
                              { world.State with
                                  Flow = MatchFlow.Live }

                          MatchWorld.updateBall world (fun ball ->
                              { ball with
                                  Position =
                                      { ball.Position with
                                          X = ballX * 1.0<meter>
                                          Y = 0.0<meter> }
                                  Control = BallControl.Controlled(ClubSide.Home, world.Home.RosterIds[slot]) })

                          stepSteering world
                          frame.TargetVelX[slot]

                      let reach = float ctx.Config.Ball.FootReach

                      Expect.isLessThan
                          (steeredWith (-(reach + 0.4)))
                          0.0f
                          "with the ball left behind him he turns back for it"

                      Expect.isGreaterThan
                          (steeredWith (-(reach - 0.2)))
                          0.0f
                          "with the ball at his boot he goes where he meant to")

              testCase
                  "a receiver with time slows to stop on the line of the pass, and a late one runs through it"
                  (fun _ ->
                      let distance = 2.0

                      let wantedWith secondsLeft =
                          let world = TestBuilders.formationWorld ()
                          let frame = world.Home.Frame
                          let slot = 5

                          for other in MatchWorld.activeSlots frame do
                              frame.PosX[other] <- -40.0f
                              frame.PosY[other] <- float32 (other * 3 - 15)

                          frame.PosX[slot] <- 0.0f
                          frame.PosY[slot] <- 0.0f
                          frame.Intent.Kind[slot] <- IntentCode.ExecuteRun
                          frame.Intent.Phase[slot] <- IntentPhase.Committed
                          frame.Intent.TargetX[slot] <- float32 distance
                          frame.Intent.TargetY[slot] <- 0.0f

                          world.State <-
                              { world.State with
                                  Flow = MatchFlow.Live }

                          let ticks =
                              int (secondsLeft * float systemContext.Clock.SubTicksPerSecond) * 1<subtick>

                          MatchWorld.updateBall world (fun ball ->
                              { ball with
                                  Control = BallControl.Free
                                  ArrivalGate = Some(world.State.Tick + ticks) })

                          stepSteering world
                          float frame.TargetVelX[slot]

                      let movement = ctx.Config.Movement

                      let braking =
                          Locomotion.grip movement (MatchEnvironment.grip ctx.Environment)
                          * movement.BrakeStepShare

                      let early = wantedWith 2.0
                      Expect.isGreaterThan early 1.0 "he still goes to it"

                      Expect.isLessThanOrEqual
                          (early * early / (2.0 * braking))
                          (distance + 0.05)
                          "at the speed he is asked for his legs can stop him before the line"

                      Expect.isGreaterThan (wantedWith 0.4) (early + 0.5) "with no time to spare he does not brake")

              testCase "body facing turns with bounded angular speed and acceleration" (fun _ ->
                  let world = TestBuilders.formationWorld ()
                  let frame = world.Home.Frame
                  let slot = 5
                  frame.PosX[slot] <- 0.0f
                  frame.PosY[slot] <- 0.0f
                  frame.BodyFacing[slot] <- 1.5707964f
                  frame.Intent.Kind[slot] <- IntentCode.BallCarry
                  frame.Intent.TargetX[slot] <- 10.0f
                  frame.Intent.TargetY[slot] <- 0.0f
                  frame.Intent.Phase[slot] <- IntentPhase.Executing

                  for teammate in 0 .. frame.PosX.Length - 1 do
                      if teammate <> slot then
                          frame.PosX[teammate] <- float32 (20 + teammate)
                          frame.PosY[teammate] <- float32 (20 + teammate)

                  stepSteering world
                  stepContact world

                  Expect.isLessThan
                      frame.BodyFacing[slot]
                      1.5707964f
                      "facing begins rotating toward the movement target"

                  Expect.isLessThan
                      frame.BodyAngularVelocity[slot]
                      0.0f
                      "turn direction follows the shortest angular path"

                  Expect.isLessThanOrEqual
                      (abs frame.BodyAngularVelocity[slot])
                      (float32 ctx.Config.Movement.StandingTurnRate)
                      "angular velocity respects its configured limit"

                  Expect.isLessThanOrEqual
                      (abs frame.BodyAngularAcceleration[slot])
                      (float32 ctx.Config.Movement.TurningAcceleration + 0.001f)
                      "angular acceleration respects its configured limit")

              testCase
                  "half a turn takes two quick steps standing and far longer at a sprint, and ends without swinging past"
              <| fun _ ->
                  let movement = ctx.Config.Movement
                  let dt = 1.0 / 40.0

                  // Seconds to face the other way, the fastest turn on the way, and how far past it he went.
                  let half speed =
                      let mutable angle = 0.0
                      let mutable rate = 0.0
                      let mutable fastest = 0.0
                      let mutable past = 0.0
                      let mutable ticks = 0

                      while ticks < 400 && (abs (System.Math.PI - angle) > 0.02 || abs rate > 0.05) do
                          rate <- Locomotion.turnRate movement speed dt rate (System.Math.PI - angle)
                          angle <- angle + rate * dt
                          fastest <- max fastest rate
                          past <- max past (angle - System.Math.PI)
                          ticks <- ticks + 1

                      float ticks * dt, fastest, past

                  let standing, _, past = half 0.0
                  Expect.isGreaterThan standing 0.6 "nobody spins round in an instant"
                  Expect.isLessThan standing 0.95 "nor does he need a second on the spot"
                  Expect.isLessThan past 0.03 "he stops where he meant to"
                  let sprinting, fastest, _ = half (float movement.SprintSpeed)
                  Expect.isGreaterThan sprinting (1.5 * standing) "a sprinter comes round in a curve"

                  Expect.isLessThanOrEqual fastest (float movement.SprintTurnRate + 1e-9) "at the pace his steps allow"

              testCase "a replay never freezes for a full match minute" (fun _ ->
                  let outcome =
                      Simulator.runMatch Scheduler.systems ctx 0x53484F5453UL (Simulator.RunMode.Archive 20<tickDelta>)
                      |> TestBuilders.requireMatchOutcome

                  let replay = outcome.Replay |> Option.get
                  let mutable previous = Replay.readFrame replay 0
                  let mutable frozenCount = 0
                  let mutable frozenStart = previous
                  let mutable longestCount = 0
                  let mutable longestStart = previous
                  let mutable longestEnd = previous
                  let mutable stationaryBallCount = 0
                  let mutable longestStationaryBallCount = 0

                  let samePositions (left: Replay.ReplaySnapshot) (right: Replay.ReplaySnapshot) =
                      left.BallX = right.BallX
                      && left.BallY = right.BallY
                      && left.HomeX = right.HomeX
                      && left.HomeY = right.HomeY
                      && left.AwayX = right.AwayX
                      && left.AwayY = right.AwayY

                  for index = 1 to replay.Count - 1 do
                      let current = Replay.readFrame replay index

                      if previous.Flow = 0uy && current.Flow = 0uy && samePositions previous current then
                          if frozenCount = 0 then
                              frozenStart <- previous

                          frozenCount <- frozenCount + 1

                          if frozenCount > longestCount then
                              longestCount <- frozenCount
                              longestStart <- frozenStart
                              longestEnd <- current
                      else
                          frozenCount <- 0

                      if
                          previous.Flow = 0uy
                          && current.Flow = 0uy
                          && previous.BallX = current.BallX
                          && previous.BallY = current.BallY
                      then
                          stationaryBallCount <- stationaryBallCount + 1
                          longestStationaryBallCount <- max longestStationaryBallCount stationaryBallCount
                      else
                          stationaryBallCount <- 0

                      previous <- current

                  Expect.isLessThan
                      longestCount
                      120
                      (sprintf
                          "world frozen for %d snapshots from tick %d (flow %d) to %d (flow %d)"
                          longestCount
                          (int longestStart.Tick)
                          longestStart.Flow
                          (int longestEnd.Tick)
                          longestEnd.Flow)

                  Expect.isLessThan
                      longestStationaryBallCount
                      120
                      (sprintf "ball stationary during live play for %d snapshots" longestStationaryBallCount)) ]
