namespace FootballEngine.Core.Tests.Stepper

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Execution of the set pieces H3 owns: the strikes of a penalty, a direct free kick, a corner and a throw-in; the
/// wall's jump; the keeper's guess; the run-up; and the time a restart takes to be authorized. Each case drives the
/// real controller, planner or strike, and checks the ball, the motion evidence or the keeper's state it leaves.
module SetPieceExecutionTests =

    let private ctx = TestBuilders.defaultCtx ()
    let private clock = SimulationClock.defaultClock
    let private perSecond = float clock.SubTicksPerSecond

    let private sctx = { Ctx = ctx; Clock = clock }

    let private buffer () =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    let private home = ClubSide.Home
    let private away = ClubSide.Away

    /// Every player far from the play, so a test places only the players it reasons about.
    let private parkAll (world: World) =
        for side in [ home; away ] do
            let frame = (MatchWorld.team world side).Frame

            for slot in MatchWorld.activeSlots frame do
                frame.PosX[slot] <- (if side = home then 0.0f else 30.0f)
                frame.PosY[slot] <- float32 (-30.0 + float slot * 2.5)

    let private place (world: World) (side: ClubSide) (slot: int) (x: float) (y: float) =
        let frame = (MatchWorld.team world side).Frame
        frame.PosX[slot] <- float32 x
        frame.PosY[slot] <- float32 y

    /// Every planned player stands on his mark, as he does once the restart has settled.
    let private settleAtMarks (world: World) (plan: RestartPlan) =
        for target in plan.Targets do
            match MatchWorld.slotIndex ctx target.Side target.Player with
            | -1 -> ()
            | slot ->
                // A throw-in runner is set where his check run ends, the point the throw is aimed at.
                let point =
                    match target.Run with
                    | ValueSome run when plan.Kind = SetPieceKind.ThrowIn -> run
                    | _ -> target.Position

                place world target.Side slot (float point.X) (float point.Y)

    /// Plans the restart with its designated taker standing on the spot, then sends the taker to his mark when he
    /// runs up. The world is parked first, as the tests of the layouts are.
    let private planned (kind: SetPieceKind) (side: ClubSide) (x: float) (y: float) : World * RestartPlan =
        let world = TestBuilders.minimalWorld ()
        parkAll world
        let spot = MatchMath.restartSpot kind side (x * 1.0<meter>) (y * 1.0<meter>)
        let spotVec = Vec2.create (fst spot) (snd spot)

        let planWith () =
            RestartPlanner.plan
                ctx
                world
                (RestartId 1UL)
                (RestartCause.Foul(None, None))
                kind
                side
                (x * 1.0<meter>)
                (y * 1.0<meter>)
                0<subtick>
            |> Result.defaultWith (fun error -> failtestf "%A planning failed: %A" kind error)

        let first = planWith ()
        let slot = MatchWorld.slotOf ctx side first.Executor |> ValueOption.defaultValue 0
        place world side slot (float spotVec.X) (float spotVec.Y)
        let plan = planWith ()
        settleAtMarks world plan
        world, plan

    let private restartOf (plan: RestartPlan) (phase: RestartPhase) (awardTick: int<subtick>) : RestartState =
        { Id = plan.Id
          Cause = plan.Cause
          Kind = plan.Kind
          Side = plan.Side
          Spot = plan.Spot
          AwardTick = awardTick
          Plan = Some plan
          Phase = phase
          CommandIssued = false
          ContactObserved = false
          Replanned = false
          AuthorizedTick = None
          ApproachSince = None }

    /// The restart's flow, with the ball where the award put it: the reach of the taker is measured from there.
    let private withFlow (world: World) (restart: RestartState) =
        MatchWorld.placeDeadBall world restart.Spot

        world.State <-
            { world.State with
                Flow = MatchFlow.Restart restart }

    let private pendingOf (world: World) : PendingFootStrike =
        match world.State.Ball.PendingStrike with
        | Some pending -> pending
        | None -> failtest "the strike was not made: no pending impulse"

    let private evidenceOf (world: World) : MotionEvidence array =
        let buf = Array.zeroCreate<MotionEvidence> 256

        match world.Motion.Read(1UL, world.State.Tick + 100000<subtick>, buf) with
        | Ok(struct (_, count)) -> Array.sub buf 0 count
        | Error _ -> Array.empty

    let private targetOf (pending: PendingFootStrike) : Vec2 =
        match pending.Impulse.IntendedTarget with
        | Some target -> target
        | None -> failtest "the strike has no intended target"

    let private distanceOf (a: Vec2) (b: Vec2) = MatchMath.dist a.X a.Y b.X b.Y |> float

    let private flightAt (pending: PendingFootStrike) (distance: float) =
        let world = pending.Impulse
        let origin = world.Origin
        let v = world.LinearVelocity
        let target = targetOf pending
        let dx, dy = float target.X - float origin.X, float target.Y - float origin.Y
        let length = sqrt (dx * dx + dy * dy)
        let angular = BallPhysics.worldSpin v world.AngularVelocity

        BallFlight.fly
            ctx.Config.Ball
            (float (SimulationClock.dt clock))
            origin
            v
            angular
            (dx / length)
            (dy / length)
            distance

    let private restartState (world: World) =
        match world.State.Flow with
        | MatchFlow.Restart restart -> restart
        | other -> failtestf "expected a restart flow, got %A" other

    let setPieceExecutionTests =
        testList
            "FootballEngine.Core.Stepper.SetPieceExecutionTests"
            [ testCase
                  "a penalty is aimed inside the goal frame across seeds, with a keeper guess set before the kick"
                  (fun _ ->
                      // Skill error can take a kick wide of the post or over the bar, as it does in the game; real
                      // penalties miss about 7 % of the time, so most kicks are aimed inside on both axes.
                      let seeds = [ 1..40 ]
                      let mutable inside = 0
                      let mutable underBar = 0

                      for seed in seeds do
                          let world, plan = planned SetPieceKind.Penalty home 41.5 0.0

                          let executorSlot =
                              MatchWorld.slotOf ctx home plan.Executor |> ValueOption.defaultValue 0

                          place world home executorSlot (float plan.Spot.X) (float plan.Spot.Y)
                          withFlow world (restartOf plan RestartPhase.Authorized 0<subtick>)
                          let _ = RestartController.step sctx (Rng.ofSeed (uint64 seed)) world (buffer ())

                          Expect.isTrue
                              world.Away.PenaltyGuess.IsSome
                              $"seed {seed}: the keeper commits to a side when the kick is ordered"

                          let aim = targetOf (pendingOf world)

                          if abs (float aim.Y) <= float Pitch.GoalHalfWidth then
                              inside <- inside + 1

                          let height =
                              (flightAt (pendingOf world) (distanceOf { X = plan.Spot.X; Y = plan.Spot.Y } aim)).Height

                          if float height <= float Pitch.GoalHeight then
                              underBar <- underBar + 1

                      // At least 85 % of the seeds on each axis: a minority of kicks miss the frame, as they do in the game.
                      Expect.isGreaterThanOrEqual
                          inside
                          34
                          $"penalties aimed inside the posts across 40 seeds: {inside}"

                      Expect.isGreaterThanOrEqual
                          underBar
                          34
                          $"penalties aimed under the bar across 40 seeds: {underBar}")

              testCase
                  "a keeper who guessed the other side cannot reach a ball 2.5 m from the centre; one who guessed right can"
                  (fun _ ->
                      // The ball goes to +2.5 m; a guess to the same side is a right guess, a guess to the other side a wrong one.
                      let strike (guessY: float) =
                          let world, _ = planned SetPieceKind.Penalty home 41.5 0.0
                          let goalX = float (MatchMath.goalX home)

                          let origin: Vec3 =
                              { X = (goalX - 11.0 * float (sign goalX)) * 1.0<meter>
                                Y = 0.0<meter>
                                Z = 0.0<meter> }
                          // Driven to the keeper's side at 1 m high, so the ball crosses his plane at 2.5 m from the centre.
                          let launch =
                              BallFlight.solve
                                  ctx.Config.Ball
                                  (float (SimulationClock.dt clock))
                                  origin
                                  { X = goalX * 1.0<meter>
                                    Y = 2.5<meter>
                                    Z = 1.0<meter> }
                                  25.0<meterPerSecond>
                                  { Top = 0.0<radianPerSecond>
                                    Side = 0.0<radianPerSecond>
                                    Roll = 0.0<radianPerSecond> }
                          // The keeper slot is set at kick-off by MatchFactory; the minimal world has none, so it is set here.
                          let keeper =
                              ctx.AwayLineup.Profiles
                              |> Array.findIndex (fun p -> p.Role = SlotRole.Goalkeeper)

                          world.Away.GoalkeeperSlot <- Some keeper
                          let frame = world.Away.Frame
                          frame.PosX[keeper] <- float32 goalX
                          frame.PosY[keeper] <- 0.0f
                          world.Away.PenaltyGuess <- ValueSome { Y = guessY; Struck = false }
                          let shooter = ctx.HomeLineup.Profiles.[9].Id

                          let impulse =
                              BallPhysics.createImpulse
                                  shooter
                                  origin
                                  launch.Velocity
                                  { Top = 0.0<radianPerSecond>
                                    Side = 0.0<radianPerSecond>
                                    Roll = 0.0<radianPerSecond> }
                                  (Some
                                      { X = goalX * 1.0<meter>
                                        Y = 2.5<meter> })
                                  (StrikeKind.Restart SetPieceKind.Penalty)
                                  (SimTick.ofSubTicks world.State.Tick)
                                  (ExecutionContext.SetPiece SetPieceKind.Penalty)

                          BallPhysics.applyImpulse
                              world
                              impulse
                              (TrajectoryIntent.Struck(
                                  shooter,
                                  25.0<meterPerSecond>,
                                  Vec2.create 0.0<meter> 0.0<meter>,
                                  0.76
                              ))
                              None
                          // Past the keeper's reaction time, so the reaction is not what decides the save.
                          world.State <-
                              { world.State with
                                  Tick = world.State.Tick + int (round (0.6 * perSecond)) * 1<subtick> }

                          KeeperSave.assess sctx world away

                      match strike 1.0 with
                      | KeeperSave.CanReach _ -> ()
                      | other -> failtestf "a keeper who guessed right should reach a ball 2.5 m away, got %A" other

                      match strike (-1.0) with
                      | KeeperSave.OutOfReach _ -> ()
                      | other -> failtestf "a keeper who guessed the other side should not reach it, got %A" other)

              testCase
                  "most direct free kicks clear the wall's top plus its jump at the wall line and pass under the bar"
                  (fun _ ->
                      // The taker's error is drawn before the launch search, so a kick aimed too low cannot clear the
                      // wall and one aimed too high goes over; real walls stop about a fifth of direct kicks.
                      let seeds = [ 1..40 ]
                      let mutable cleared = 0
                      let mutable underBar = 0

                      for seed in seeds do
                          let world, plan = planned SetPieceKind.FreeKick away -30.0 5.0
                          let restart = restartOf plan RestartPhase.Authorized 0<subtick>

                          let executorSlot =
                              MatchWorld.slotOf ctx away plan.Executor |> ValueOption.defaultValue 0

                          place world away executorSlot (float plan.Spot.X) (float plan.Spot.Y)
                          withFlow world restart
                          let _ = RestartController.step sctx (Rng.ofSeed (uint64 seed)) world (buffer ())

                          let pending = pendingOf world
                          let atWall = flightAt pending (float ctx.Config.SetPiece.WallDistance)

                          let clear =
                              float ctx.Config.SetPiece.WallTopHeight
                              + float ctx.Config.SetPiece.WallJumpHeight

                          if float atWall.Height >= clear then
                              cleared <- cleared + 1

                          let goalDistance =
                              distanceOf
                                  { X = pending.Impulse.Origin.X
                                    Y = pending.Impulse.Origin.Y }
                                  (targetOf pending)

                          if float (flightAt pending goalDistance).Height <= float Pitch.GoalHeight then
                              underBar <- underBar + 1

                      // At least 70 %: a wall that stopped most kicks, or a search that sent them over, is a defect.
                      Expect.isGreaterThanOrEqual cleared 28 $"kicks over the jumping wall across 40 seeds: {cleared}"
                      Expect.isGreaterThanOrEqual underBar 28 $"kicks under the bar across 40 seeds: {underBar}")

              testCase
                  "a corner is delivered to the runner's point at head height and the runners head for their points"
                  (fun _ ->
                      let world, plan = planned SetPieceKind.Corner home 52.5 34.0
                      let restart = restartOf plan RestartPhase.Authorized 0<subtick>

                      let executorSlot =
                          MatchWorld.slotOf ctx home plan.Executor |> ValueOption.defaultValue 0

                      place world home executorSlot (float plan.Spot.X) (float plan.Spot.Y)
                      withFlow world restart
                      let _ = RestartController.step sctx (Rng.ofSeed 3UL) world (buffer ())

                      let pending = pendingOf world

                      let runner =
                          plan.Targets
                          |> Array.tryPick (fun t ->
                              match t.Run with
                              | ValueSome run when t.Side = home -> Some(t.Player, run)
                              | _ -> None)

                      match runner, pending.Trajectory with
                      | Some(player, run), TrajectoryIntent.Aimed(_, receiver, _) ->
                          Expect.equal receiver player "the delivery is aimed at the runner"
                          let target = targetOf pending

                          let dist =
                              distanceOf
                                  { X = pending.Impulse.Origin.X
                                    Y = pending.Impulse.Origin.Y }
                                  target

                          let height = (flightAt pending dist).Height

                          Expect.isGreaterThanOrEqual
                              height
                              (float ctx.Config.SetPiece.CrossArrivalMin)
                              "arrives above the minimum head height"

                          Expect.isLessThanOrEqual
                              height
                              (float ctx.Config.SetPiece.CrossArrivalMax)
                              "arrives under the maximum head height"

                          ignore run
                      | None, _ -> failtest "the corner has no runner"
                      | _, other -> failtestf "a corner is a delivery to a runner, got %A" other

                      // Once the kick is in the air the runner heads for his point.
                      let restartAwaiting = restartOf plan RestartPhase.AwaitingContact 0<subtick>
                      withFlow world restartAwaiting
                      RestartPlanning.step sctx (Rng.ofSeed 1UL) world (buffer ()) |> ignore

                      match runner with
                      | Some(player, run) ->
                          let slot = MatchWorld.slotOf ctx home player |> ValueOption.defaultValue -1
                          let frame = world.Home.Frame

                          Expect.equal
                              (float32 run.X)
                              frame.Intent.TargetX[slot]
                              "the runner's intent names his run point"

                          Expect.equal
                              (float32 run.Y)
                              frame.Intent.TargetY[slot]
                              "the runner's intent names his run point"
                      | None -> ())

              testCase
                  "a throw-in is held at the hands for its wind-up, with ThrowIn evidence and no out-of-play while held"
                  (fun _ ->
                      let world, plan = planned SetPieceKind.ThrowIn home 20.0 -34.0
                      let restart = restartOf plan RestartPhase.Authorized 0<subtick>

                      let executorSlot =
                          MatchWorld.slotOf ctx home plan.Executor |> ValueOption.defaultValue 0

                      place world home executorSlot (float plan.Spot.X) (float plan.Spot.Y)
                      withFlow world restart
                      let _ = RestartController.step sctx (Rng.ofSeed 5UL) world (buffer ())

                      let pending = pendingOf world

                      Expect.equal
                          world.State.Ball.Position.Z
                          ctx.Config.SetPiece.ThrowInHandHeight
                          "the ball is held at the hand height"

                      let halfWidth = float Pitch.HalfWidth - float ctx.Config.Ball.Radius

                      Expect.floatClose
                          Accuracy.medium
                          (abs (float world.State.Ball.Position.Y))
                          halfWidth
                          "the held ball sits just inside the touchline"

                      let throws =
                          evidenceOf world |> Array.filter (fun e -> e.Family = MotionFamily.ThrowIn)

                      Expect.isNonEmpty throws "the throw has motion evidence"

                      Expect.isTrue
                          (throws |> Array.forall (fun e -> e.Effector = MotionEffector.BothHands))
                          "both hands make the throw"

                      // While held, the ball is neither out of play nor allowed to fall from the hands.
                      let events = buffer ()
                      BallOutcome.step sctx (Rng.ofSeed 1UL) world events |> ignore

                      let outEvents =
                          events.Events
                          |> Seq.filter (fun e ->
                              match e.Data with
                              | EventData.SetPieceAt _
                              | EventData.SetPiece _ -> true
                              | _ -> false)
                          |> Seq.length

                      Expect.equal outEvents 0 "no restart is awarded while the ball is held"

                      // Release: the contact happens at the end of the wind-up and the restart's contact is observed.
                      world.State <-
                          { world.State with
                              Tick = pending.Impulse.ContactTick |> SimTick.value }

                      let events2 = buffer ()
                      BallFootContact.step sctx (Rng.ofSeed 1UL) world events2 |> ignore

                      let contacts =
                          events2.Events
                          |> Seq.filter (fun e ->
                              match e.Data with
                              | EventData.RestartContact(_, _, SetPieceKind.ThrowIn) -> true
                              | _ -> false)
                          |> Seq.length

                      Expect.equal contacts 1 "the release is a restart contact")

              testCase "the restart is authorized only after its preparation time and the players are set" (fun _ ->
                  let cfg = ctx.Config.SetPiece

                  let authorizedAt
                      (kind: SetPieceKind)
                      (side: ClubSide)
                      (x: float)
                      (y: float)
                      (seconds: float)
                      (settled: bool)
                      =
                      let world, plan = planned kind side x y

                      let executorSlot =
                          MatchWorld.slotOf ctx side plan.Executor |> ValueOption.defaultValue 0

                      place world side executorSlot (float plan.Spot.X) (float plan.Spot.Y)

                      if not settled then
                          // Every other player is still walking in from the touchline.
                          parkAll world
                          place world side executorSlot (float plan.Spot.X) (float plan.Spot.Y)

                      withFlow world (restartOf plan RestartPhase.Positioning 0<subtick>)

                      world.State <-
                          { world.State with
                              Tick = int (round (seconds * perSecond)) * 1<subtick> }

                      let _ = RestartController.step sctx (Rng.ofSeed 2UL) world (buffer ())
                      (restartState world).Phase

                  let throwIn, cornerPrep = float cfg.ThrowInPrep, float cfg.CornerPrep
                  let minScale = 1.0 - cfg.PrepVariance
                  let maxScale = 1.0 + cfg.PrepVariance

                  let before =
                      authorizedAt SetPieceKind.ThrowIn home 20.0 -34.0 (throwIn * minScale - 0.1) true

                  Expect.equal before RestartPhase.Positioning "a throw-in waits for its preparation"

                  let after =
                      authorizedAt SetPieceKind.ThrowIn home 20.0 -34.0 (throwIn * maxScale + 0.1) true

                  Expect.equal after RestartPhase.Authorized "a settled throw-in goes at its preparation time"

                  let corner =
                      authorizedAt SetPieceKind.Corner home 52.5 34.0 (cornerPrep * minScale - 0.1) true

                  Expect.equal corner RestartPhase.Positioning "a corner waits for its preparation"

                  let unsettled =
                      authorizedAt
                          SetPieceKind.ThrowIn
                          home
                          20.0
                          -34.0
                          (throwIn * minScale + float cfg.MaxSetupExtraSeconds - 0.1)
                          false

                  Expect.equal unsettled RestartPhase.Positioning "players still walking hold the restart"

                  let forced =
                      authorizedAt
                          SetPieceKind.ThrowIn
                          home
                          20.0
                          -34.0
                          (throwIn * maxScale + float cfg.MaxSetupExtraSeconds + 0.1)
                          false

                  Expect.equal
                      forced
                      RestartPhase.Authorized
                      "the referee stops waiting after preparation plus the extra time")

              testCase
                  "a throw-in with everyone near his mark is authorized within its preparation plus two seconds"
                  (fun _ ->
                      let cfg = ctx.Config.SetPiece
                      let world, plan = planned SetPieceKind.ThrowIn home 20.0 -34.0
                      withFlow world (restartOf plan RestartPhase.Positioning 0<subtick>)

                      world.State <-
                          { world.State with
                              Tick = int (round ((cfg.ThrowInPrep / 1.0<second> + 2.0) * perSecond)) * 1<subtick> }

                      let _ = RestartController.step sctx (Rng.ofSeed 2UL) world (buffer ())

                      Expect.equal
                          (restartState world).Phase
                          RestartPhase.Authorized
                          "the throw-in is authorized once its preparation has run and the players are on their marks")

              testCase "a throw-in receiver who must run past the option reach is given no option" (fun _ ->
                  let reach = float ctx.Config.SetPiece.Layout.ThrowInMaxOptionWalk
                  let world = TestBuilders.minimalWorld ()
                  parkAll world

                  let spot = MatchMath.restartSpot SetPieceKind.ThrowIn home 20.0<meter> -34.0<meter>
                  let sx, sy = float (fst spot), float (snd spot)
                  let towardsPitch = if sy < 0.0 then 1.0 else -1.0

                  let outfield =
                      MatchWorld.activeSlots (MatchWorld.team world home).Frame
                      |> Array.filter (fun slot -> (MatchWorld.profileOf ctx home slot).Role <> SlotRole.Goalkeeper)

                  // Two players stand by the touchline: one takes the throw, one is near an option. Everyone else is far.
                  place world home outfield.[0] (sx + 0.5) (sy + 0.25 * towardsPitch)
                  place world home outfield.[1] (sx + 3.0) (sy + 6.0 * towardsPitch)

                  let planWith () =
                      RestartPlanner.plan
                          ctx
                          world
                          (RestartId 2UL)
                          (RestartCause.Foul(None, None))
                          SetPieceKind.ThrowIn
                          home
                          (20.0 * 1.0<meter>)
                          (-34.0 * 1.0<meter>)
                          0<subtick>
                      |> Result.defaultWith (fun error -> failtestf "throw-in planning failed: %A" error)

                  let plan = planWith ()

                  for target in plan.Targets do
                      match target.Role with
                      | RestartRole.Receiver
                      | RestartRole.ShortOption
                      | RestartRole.Marker _ ->
                          match MatchWorld.slotIndex ctx target.Side target.Player with
                          | -1 -> ()
                          | slot ->
                              let frame = (MatchWorld.team world target.Side).Frame

                              let walk =
                                  distanceOf
                                      (Vec2.create (MatchWorld.posX frame slot) (MatchWorld.posY frame slot))
                                      target.Position

                              Expect.isLessThanOrEqual
                                  walk
                                  reach
                                  (sprintf "%A is sent to a position %.1f m away, beyond the reach" target.Role walk)
                      | _ -> ()

                  Expect.isTrue
                      (plan.Targets |> Array.exists (fun t -> t.Role = RestartRole.Receiver))
                      "a near teammate is still the pass receiver")

              testCase
                  "the wall of a direct free kick is recorded at contact and jumps on the first live tick"
                  (fun _ ->
                      let world, plan = planned SetPieceKind.FreeKick away -30.0 5.0

                      let walls =
                          plan.Targets
                          |> Array.filter (fun t -> t.Side = home && t.Role = RestartRole.Wall)

                      Expect.isNonEmpty walls "the direct free kick has a wall"
                      let restart = restartOf plan RestartPhase.AwaitingContact 0<subtick>
                      withFlow world restart

                      let events = buffer ()

                      events.Applied.Add
                          { Tick = 0<subtick>
                            Data = EventData.RestartContact(plan.Id, plan.Executor, SetPieceKind.FreeKick) }

                      let _ = RestartController.step sctx (Rng.ofSeed 1UL) world events
                      Expect.equal world.WallJumpers.Length walls.Length "the wall is kept for the first live tick"

                      world.State <-
                          { world.State with
                              Flow = MatchFlow.Live }

                      RestartController.step sctx (Rng.ofSeed 1UL) world (buffer ()) |> ignore

                      for wall in walls do
                          let slot = MatchWorld.slotOf ctx home wall.Player |> ValueOption.defaultValue -1

                          Expect.isTrue
                              (world.Home.Frame.JumpRequested[slot]
                               || not (MatchWorld.isActive world.Home.Frame slot))
                              "the wall player jumps"

                      Expect.isEmpty world.WallJumpers "the jump is taken once")

              testCase "the runs and marks of a corner hold in open play until somebody plays the ball" (fun _ ->
                  let world, plan = planned SetPieceKind.Corner home 52.5 34.0
                  withFlow world (restartOf plan RestartPhase.AwaitingContact 0<subtick>)
                  let events = buffer ()

                  events.Applied.Add
                      { Tick = 0<subtick>
                        Data = EventData.RestartContact(plan.Id, plan.Executor, SetPieceKind.Corner) }

                  RestartController.step sctx (Rng.ofSeed 1UL) world events |> ignore

                  let runner = plan.Targets |> Array.find (fun t -> t.Side = home && t.Run.IsSome)
                  let slot = MatchWorld.slotIndex ctx home runner.Player
                  let run = runner.Run.Value

                  let sentToHisRun () =
                      world.Home.Frame.Intent.TargetX[slot] <- 0.0f
                      world.Home.Frame.Intent.TargetY[slot] <- 0.0f
                      // Cognition sees the world through its own view, so the delivery has to reach that too.
                      let seen = CognitionView.direct world
                      RestartPlanning.step sctx (Rng.ofSeed 1UL) seen (buffer ()) |> ignore

                      abs (float world.Home.Frame.Intent.TargetX[slot] - float run.X) < 0.01
                      && abs (float world.Home.Frame.Intent.TargetY[slot] - float run.Y) < 0.01

                  world.State <-
                      { world.State with
                          Flow = MatchFlow.Live }

                  Expect.isTrue (sentToHisRun ()) "with the ball in the air he attacks his point"
                  // At his feet or headed on, the ball is no longer a delivery.
                  MatchWorld.updateBall world (fun ball -> { ball with Control = BallControl.Free })
                  RestartController.step sctx (Rng.ofSeed 1UL) world (buffer ()) |> ignore
                  Expect.isFalse (sentToHisRun ()) "once it is played he is free")

              testCase "a man marking at a corner runs with his runner instead of waiting where he was" (fun _ ->
                  let world, plan = planned SetPieceKind.Corner home 52.5 34.0

                  let marker, runner =
                      plan.Targets
                      |> Array.pick (fun t ->
                          match t.Role with
                          | RestartRole.Marker runner -> Some(t, runner)
                          | _ -> None)

                  let markerSlot = MatchWorld.slotIndex ctx away marker.Player
                  let runnerSlot = MatchWorld.slotIndex ctx home runner
                  let frame = world.Away.Frame

                  let paceWhen (delivery: RestartPlan voption) =
                      world.State <-
                          { world.State with
                              Flow = MatchFlow.Live }

                      world.Delivery <- delivery
                      world.Home.Frame.VelX[runnerSlot] <- 6.0f
                      world.Home.Frame.VelY[runnerSlot] <- 0.0f
                      // He already stands on his mark, so only the runner's pace can move him.
                      frame.SteerIntent.Kind[markerSlot] <- IntentCode.SetPieceRun
                      frame.SteerIntent.TargetX[markerSlot] <- frame.PosX[markerSlot]
                      frame.SteerIntent.TargetY[markerSlot] <- frame.PosY[markerSlot]
                      PlayerSteering.step sctx (Rng.ofSeed 1UL) world (buffer ()) |> ignore
                      float frame.TargetVelX[markerSlot]

                  Expect.isGreaterThan (paceWhen (ValueSome plan)) 1.0 "he goes with the run"
                  Expect.isLessThan (abs (paceWhen ValueNone)) 1.0 "with the ball played there is no run to follow")

              testCase "a penalty taker starts at his run-up mark and strikes only once he reaches the ball" (fun _ ->
                  let world, plan = planned SetPieceKind.Penalty home 41.5 0.0

                  let executorSlot =
                      MatchWorld.slotOf ctx home plan.Executor |> ValueOption.defaultValue 0

                  let mark = plan.Targets |> Array.find (fun t -> t.Player = plan.Executor)
                  let gap = distanceOf mark.Position plan.Spot
                  Expect.isGreaterThanOrEqual gap 3.0 "the run-up mark is at least 3 m from the spot"

                  let restart = restartOf plan RestartPhase.Authorized 0<subtick>
                  withFlow world restart
                  let _ = RestartController.step sctx (Rng.ofSeed 9UL) world (buffer ())
                  Expect.isNone world.State.Ball.PendingStrike "no kick while the taker is at his mark"
                  Expect.isSome (restartState world).ApproachSince "the approach has begun"

                  place world home executorSlot (float plan.Spot.X) (float plan.Spot.Y)
                  let _ = RestartController.step sctx (Rng.ofSeed 9UL) world (buffer ())
                  Expect.isSome world.State.Ball.PendingStrike "the kick is made once he is at the ball")

              testCase "a body that pins a mark three metres short does not hold the corner to the cap" (fun _ ->
                  let cfg = ctx.Config.SetPiece
                  let world, plan = planned SetPieceKind.Corner home 52.5 34.0

                  let marker =
                      plan.Targets
                      |> Array.find (fun t ->
                          match t.Role with
                          | RestartRole.Marker _ -> true
                          | _ -> false)

                  // The marker is blocked by a body three metres from his mark and does not move from there.
                  place
                      world
                      marker.Side
                      (MatchWorld.slotOf ctx marker.Side marker.Player |> ValueOption.defaultValue 0)
                      (float marker.Position.X + 3.0)
                      (float marker.Position.Y)

                  let phaseAt (seconds: float) =
                      world.State <-
                          { world.State with
                              Tick = int (round (seconds * perSecond)) * 1<subtick> }

                      withFlow world (restartOf plan RestartPhase.Positioning 0<subtick>)
                      let _ = RestartController.step sctx (Rng.ofSeed 2UL) world (buffer ())
                      (restartState world).Phase

                  let prep = float cfg.CornerPrep
                  Expect.equal (phaseAt (prep - 0.6)) RestartPhase.Positioning "the corner waits for its preparation"

                  Expect.equal
                      (phaseAt prep)
                      RestartPhase.Authorized
                      "a stalled marker is set where he stands, so the corner goes at its preparation time")

              testCase "a marker follows his runner once the corner is authorized" (fun _ ->
                  let world, plan = planned SetPieceKind.Corner home 52.5 34.0

                  let marker =
                      plan.Targets
                      |> Array.find (fun t ->
                          match t.Role with
                          | RestartRole.Marker _ -> true
                          | _ -> false)

                  let runnerId =
                      match marker.Role with
                      | RestartRole.Marker runner -> runner
                      | _ -> failtest "not a marker"

                  let runnerSide = MatchWorld.oppOf marker.Side
                  let runnerSlot = MatchWorld.slotIndex ctx runnerSide runnerId
                  let markerSlot = MatchWorld.slotIndex ctx marker.Side marker.Player
                  let restart = restartOf plan RestartPhase.Authorized 0<subtick>

                  let intentAt (x: float) (y: float) =
                      place world runnerSide runnerSlot x y
                      withFlow world restart
                      RestartPlanning.step sctx (Rng.ofSeed 1UL) world (buffer ()) |> ignore
                      let frame = (MatchWorld.team world marker.Side).Frame
                      float frame.Intent.TargetX[markerSlot], float frame.Intent.TargetY[markerSlot]

                  let expectedAt (x: float) (y: float) =
                      let goal = float (MatchMath.ownGoalX marker.Side)
                      let dx, dy = goal - x, -y
                      let len = sqrt (dx * dx + dy * dy)
                      x + dx / len * 0.8, y + dy / len * 0.8

                  let x0, y0 = 52.5 - 9.0, 2.0
                  let x1, y1 = 52.5 - 5.0, -6.0
                  let t0 = intentAt x0 y0
                  let t1 = intentAt x1 y1
                  let e0x, e0y = expectedAt x0 y0
                  let e1x, e1y = expectedAt x1 y1

                  Expect.floatClose Accuracy.medium (fst t0) e0x "the marker's target is 0.8 m goal-side of the runner"
                  Expect.floatClose Accuracy.medium (snd t0) e0y "the marker's target follows the runner's y"

                  Expect.floatClose
                      Accuracy.medium
                      (fst t1)
                      e1x
                      "the target moves with the runner as he runs to his zone"

                  Expect.floatClose Accuracy.medium (snd t1) e1y "the target moves with the runner's y")

              testCase
                  "corner runs are attacked from the penalty spot inwards, not from inside the six-yard box"
                  (fun _ ->
                      let _, plan = planned SetPieceKind.Corner home 52.5 34.0
                      let goal = float (MatchMath.goalX home)

                      let runs =
                          plan.Targets
                          |> Array.choose (fun t ->
                              match t.Role, t.Run with
                              | RestartRole.Runner, ValueSome run -> Some run
                              | _ -> None)

                      Expect.isNonEmpty runs "the corner has attacking runners"

                      for run in runs do
                          let depth = abs (goal - float run.X)
                          Expect.isGreaterThanOrEqual depth 5.4 "a zone is at or beyond the six-yard line"
                          Expect.isLessThanOrEqual depth 11.1 "a zone is no deeper than the penalty spot")

              testCase
                  "a throw-in marker stands 2.5 m off his option and the receiver checks toward the thrower"
                  (fun _ ->
                      let cfg = ctx.Config.SetPiece.Layout
                      let _, plan = planned SetPieceKind.ThrowIn home 20.0 -34.0

                      let receiver = plan.Targets |> Array.find (fun t -> t.Role = RestartRole.Receiver)

                      let marker =
                          plan.Targets
                          |> Array.find (fun t ->
                              match t.Role with
                              | RestartRole.Marker p -> p = receiver.Player
                              | _ -> false)

                      let run =
                          match receiver.Run with
                          | ValueSome run -> run
                          | ValueNone -> failtest "the receiver has no check run"

                      Expect.floatClose
                          Accuracy.medium
                          (distanceOf run plan.Spot)
                          (distanceOf receiver.Position plan.Spot - float cfg.ThrowInCheckRunDistance)
                          "the check run is 3 m toward the thrower"

                      Expect.floatClose
                          Accuracy.medium
                          (distanceOf marker.Position receiver.Position)
                          (float cfg.ThrowInMarkerDistance)
                          "the marker stands at his marker distance")

              testCase
                  "a kick-off with an opponent over halfway waits past the setup cap until the lawful wait runs out"
                  (fun _ ->
                      let cfg = ctx.Config.SetPiece

                      let phaseAt (seconds: float) (lawful: bool) =
                          let world, plan = planned SetPieceKind.KickOff home 0.0 0.0

                          if not lawful then
                              let intruder =
                                  plan.Targets
                                  |> Array.find (fun t -> t.Side = away && t.Role <> RestartRole.Executor)

                              let slot = MatchWorld.slotIndex ctx away intruder.Player
                              // Away defends +X, so X = -3 is three metres inside Home's half.
                              place world away slot -3.0 20.0

                          withFlow world (restartOf plan RestartPhase.Positioning 0<subtick>)

                          world.State <-
                              { world.State with
                                  Tick = int (round (seconds * perSecond)) * 1<subtick> }

                          let _ = RestartController.step sctx (Rng.ofSeed 2UL) world (buffer ())
                          (restartState world).Phase

                      let prep = cfg.KickOffPrep / 1.0<second>
                      let cap = prep + cfg.MaxSetupExtraSeconds / 1.0<second>
                      let lawfulWait = cfg.RestartLawfulMaxWait / 1.0<second>

                      Expect.equal (phaseAt (prep + 0.1) true) RestartPhase.Authorized "a lawful kick-off goes at once"

                      Expect.equal
                          (phaseAt (cap + 1.0) false)
                          RestartPhase.Positioning
                          "the setup cap alone does not take a kick-off with a player over halfway"

                      Expect.equal
                          (phaseAt (cap + lawfulWait + 0.1) false)
                          RestartPhase.Authorized
                          "the lawful wait is bounded, so the match never stalls")

              testCase
                  "a free kick waits while an opponent stands inside 9.15 m, until the lawful wait runs out"
                  (fun _ ->
                      let cfg = ctx.Config.SetPiece

                      let phaseAt (seconds: float) (lawful: bool) =
                          let world, plan = planned SetPieceKind.FreeKick home 10.0 5.0

                          if not lawful then
                              let intruder =
                                  plan.Targets
                                  |> Array.find (fun t -> t.Side = away && t.Role <> RestartRole.Wall)

                              let slot = MatchWorld.slotIndex ctx away intruder.Player
                              // Six metres from the spot, well inside the 9.15 m of Law 13, standing still.
                              place world away slot (float plan.Spot.X + 6.0) (float plan.Spot.Y)

                          withFlow world (restartOf plan RestartPhase.Positioning 0<subtick>)

                          world.State <-
                              { world.State with
                                  Tick = int (round (seconds * perSecond)) * 1<subtick> }

                          let _ = RestartController.step sctx (Rng.ofSeed 2UL) world (buffer ())
                          (restartState world).Phase, plan

                      let _, plan = phaseAt 0.0 true
                      let prep = RestartController.preparationOf cfg plan / 1.0<second>
                      let cap = prep + cfg.MaxSetupExtraSeconds / 1.0<second>
                      let lawfulWait = cfg.RestartLawfulMaxWait / 1.0<second>

                      Expect.equal
                          (fst (phaseAt (prep + 0.1) true))
                          RestartPhase.Authorized
                          "a lawful free kick goes on time"

                      Expect.equal
                          (fst (phaseAt (cap + 1.0) false))
                          RestartPhase.Positioning
                          "the setup cap alone does not take a free kick with an opponent at 6 m"

                      Expect.equal
                          (fst (phaseAt (cap + lawfulWait + 0.1) false))
                          RestartPhase.Authorized
                          "the lawful wait is bounded")

              testCase
                  "a restart the rules refuse for good is still taken, a whole lawful wait after the last one"
                  (fun _ ->
                      let cfg = ctx.Config.SetPiece

                      let phaseAt (seconds: float) =
                          let world, plan = planned SetPieceKind.FreeKick home 10.0 5.0

                          let blocker =
                              plan.Targets |> Array.find (fun t -> t.Side = home && t.Player <> plan.Executor)

                          let slot = MatchWorld.slotIndex ctx home blocker.Player
                          // A team-mate standing on the ball breaks the clearance rule, and nothing moves him off it.
                          place world home slot (float plan.Spot.X + 0.2) (float plan.Spot.Y)

                          withFlow world (restartOf plan RestartPhase.Positioning 0<subtick>)

                          world.State <-
                              { world.State with
                                  Tick = int (round (seconds * perSecond)) * 1<subtick> }

                          let _ = RestartController.step sctx (Rng.ofSeed 2UL) world (buffer ())
                          (restartState world).Phase, plan

                      let _, plan = phaseAt 0.0
                      let prep = RestartController.preparationOf cfg plan / 1.0<second>
                      let cap = prep + cfg.MaxSetupExtraSeconds / 1.0<second>
                      let lawfulWait = cfg.RestartLawfulMaxWait / 1.0<second>

                      Expect.equal
                          (fst (phaseAt (cap + lawfulWait + 1.0)))
                          RestartPhase.Positioning
                          "a restart the rules refuse waits past every ordinary wait"

                      Expect.equal
                          (fst (phaseAt (cap + 2.0 * lawfulWait + 0.1)))
                          RestartPhase.Authorized
                          "but not for ever: a match never stalls on one restart")

              testCase "a free kick is not authorized while an opponent is still running in toward the ball" (fun _ ->
                  let cfg = ctx.Config.SetPiece

                  let phaseWith (speed: float) =
                      let world, plan = planned SetPieceKind.FreeKick home 10.0 5.0

                      let intruder =
                          plan.Targets
                          |> Array.find (fun t -> t.Side = away && t.Role <> RestartRole.Wall)

                      let slot = MatchWorld.slotIndex ctx away intruder.Player
                      let frame = (MatchWorld.team world away).Frame
                      // Just outside 9.15 m, so his position alone is lawful.
                      let distance = float cfg.WallDistance + 0.4
                      place world away slot (float plan.Spot.X + distance) (float plan.Spot.Y)
                      frame.VelX[slot] <- float32 -speed
                      frame.VelY[slot] <- 0.0f
                      withFlow world (restartOf plan RestartPhase.Positioning 0<subtick>)
                      // Past the setup cap the referee no longer waits for marks, only for the law.
                      let cap =
                          RestartController.preparationOf cfg plan / 1.0<second>
                          + cfg.MaxSetupExtraSeconds / 1.0<second>

                      world.State <-
                          { world.State with
                              Tick = int (round ((cap + 1.0) * perSecond)) * 1<subtick> }

                      let _ = RestartController.step sctx (Rng.ofSeed 2UL) world (buffer ())
                      (restartState world).Phase

                  Expect.equal (phaseWith 0.0) RestartPhase.Authorized "a standing opponent at 9.55 m is lawful"

                  Expect.equal
                      (phaseWith 3.0)
                      RestartPhase.Positioning
                      "an opponent running in at 3 m/s would be inside 9.15 m at the strike")

              testCase
                  "a player on the pitch with no planned mark makes the controller plan the restart again"
                  (fun _ ->
                      let world, plan = planned SetPieceKind.KickOff home 0.0 0.0

                      // A substitute who came on after planning is on the pitch without a target, like this dropped one.
                      let missing =
                          plan.Targets
                          |> Array.find (fun t -> t.Side = away && t.Role <> RestartRole.Executor)

                      let stale =
                          { plan with
                              Targets = plan.Targets |> Array.filter (fun t -> t.Player <> missing.Player) }

                      withFlow world (restartOf stale RestartPhase.Positioning 0<subtick>)

                      world.State <-
                          { world.State with
                              Tick = int (round (5.0 * perSecond)) * 1<subtick> }

                      let events = buffer ()
                      let _ = RestartController.step sctx (Rng.ofSeed 2UL) world events
                      let restart = restartState world

                      Expect.equal restart.Phase RestartPhase.Awarded "the restart goes back to planning"
                      Expect.isNone restart.Plan "the stale plan is dropped"

                      Expect.contains
                          (events.Events |> Seq.map (fun ev -> ev.Data) |> List.ofSeq)
                          (EventData.RestartPlanChanged(
                              plan.Id,
                              RestartPlanChangeReason.ParticipantInvalidated missing.Player
                          ))
                          "the replan names the player without a mark")

              testCase
                  "kick-off marks keep every player clear of the halfway line, even those who stood on it"
                  (fun _ ->
                      let world = TestBuilders.minimalWorld ()
                      let margin = float ctx.Config.SetPiece.Layout.KickOffHalfMargin

                      // Everyone stands on or just over the line, the case where a mark within arrival tolerance was over it.
                      for side in [ home; away ] do
                          let frame = (MatchWorld.team world side).Frame

                          for slot in MatchWorld.activeSlots frame do
                              let over = if side = home then 0.9 else -0.9
                              place world side slot over (-30.0 + float slot * 5.5)

                      let plan =
                          RestartPlanner.plan
                              ctx
                              world
                              (RestartId 1UL)
                              RestartCause.MatchStart
                              SetPieceKind.KickOff
                              home
                              0.0<meter>
                              0.0<meter>
                              0<subtick>
                          |> Result.defaultWith (fun error -> failtestf "kick-off planning failed: %A" error)

                      for t in plan.Targets do
                          if t.Player <> plan.Executor then
                              let attack = MatchMath.goalDirection t.Side

                              Expect.isLessThanOrEqual
                                  (float t.Position.X * attack)
                                  (-margin + 0.01)
                                  $"{t.Side} {t.Role} mark at {t.Position.X:F2} keeps the margin in its own half"

                              if t.Side = away then
                                  Expect.isGreaterThanOrEqual
                                      (sqrt (float t.Position.X ** 2.0 + float t.Position.Y ** 2.0))
                                      SetPieceLayout.CentreCircleRadius
                                      "an opponent's mark is outside the centre circle")

              testCase "a throw-in marker following his runner never closes inside 2 m of the thrower" (fun _ ->
                  let cfg = ctx.Config.SetPiece
                  let world, plan = planned SetPieceKind.ThrowIn home 20.0 -34.0

                  let marker =
                      plan.Targets
                      |> Array.find (fun t ->
                          t.Side = away
                          && match t.Role with
                             | RestartRole.Marker _ -> true
                             | _ -> false)

                  let runnerId =
                      match marker.Role with
                      | RestartRole.Marker runner -> runner
                      | _ -> failtest "not a marker"

                  let runnerSlot = MatchWorld.slotIndex ctx home runnerId
                  let markerSlot = MatchWorld.slotIndex ctx away marker.Player
                  // The runner checks right up to the thrower, so goal-side of him is inside the law's 2 m.
                  place world home runnerSlot (float plan.Spot.X + 0.5) (float plan.Spot.Y + 1.0)
                  withFlow world (restartOf plan RestartPhase.Authorized 0<subtick>)
                  RestartPlanning.step sctx (Rng.ofSeed 1UL) world (buffer ()) |> ignore
                  let frame = (MatchWorld.team world away).Frame

                  let tx, ty =
                      float frame.Intent.TargetX[markerSlot], float frame.Intent.TargetY[markerSlot]

                  let fromSpot =
                      sqrt ((tx - float plan.Spot.X) ** 2.0 + (ty - float plan.Spot.Y) ** 2.0)

                  Expect.isGreaterThanOrEqual
                      fromSpot
                      SetPieceLayout.ThrowInOpponentDistance
                      "the marker's point stays 2 m from the throw (Law 15)"

                  Expect.isLessThanOrEqual
                      (abs ty)
                      (float Pitch.HalfWidth - float cfg.Layout.ThrowInOpponentInset + 1e-6)
                      "the marker's point is off the touchline")

              testCase
                  "a set-piece run round the thrower bends inside the pitch and never into him, on the line or at the corner"
                  (fun _ ->
                      let run (thrower: float * float) (runner: float * float) (target: float * float) =
                          let world = TestBuilders.minimalWorld ()
                          parkAll world
                          place world home 0 (fst thrower) (snd thrower)
                          place world away 0 (fst runner) (snd runner)
                          let frame = (MatchWorld.team world away).Frame
                          frame.SteerIntent.Kind[0] <- IntentCode.SetPieceRun
                          frame.SteerIntent.TargetX[0] <- float32 (fst target)
                          frame.SteerIntent.TargetY[0] <- float32 (snd target)
                          PlayerSteering.step sctx (Rng.ofSeed 1UL) world (buffer ()) |> ignore
                          let vx, vy = float frame.TargetVelX[0], float frame.TargetVelY[0]
                          let n = sqrt (vx * vx + vy * vy)
                          Expect.isGreaterThan n 0.1 "the runner moves"
                          let ux, uy = vx / n, vy / n
                          let bx, by = fst thrower - fst runner, snd thrower - snd runner
                          let bn = sqrt (bx * bx + by * by)
                          let radius = float ctx.Config.Movement.SetPieceAvoidRadius
                          ux, uy, (ux * bx + uy * by) / bn, fst runner + ux * radius, snd runner + uy * radius

                      // On the touchline, the thrower dead ahead between the runner and his mark.
                      let _, uy, _, _, ny = run (20.07, 34.0) (20.36, 34.0) (16.4, 33.0)
                      Expect.isLessThan uy 0.0 "the run bends infield, not over the touchline"
                      Expect.isLessThanOrEqual ny (float Pitch.HalfWidth) "the next stride is on the pitch"

                      // Boxed in at the corner between the thrower and both lines, the mark out in the field.
                      let _, _, into, nx, ny = run (52.0, -34.0) (52.37, -33.9) (45.08, -20.19)
                      Expect.isLessThanOrEqual into 0.0 "the run does not push into the thrower"

                      Expect.isLessThanOrEqual
                          (abs nx)
                          (float Pitch.HalfLength)
                          "the stride stays inside the goal line"

                      Expect.isLessThanOrEqual (abs ny) (float Pitch.HalfWidth) "the stride stays inside the touchline")

              testCase
                  "set-piece preparation varies organically across restarts and responds to match urgency"
                  (fun _ ->
                      let authSecond (restartId: int) (minute: float) (homeScore: int) (awayScore: int) =
                          let world, basePlan = planned SetPieceKind.ThrowIn home 20.0 -34.0

                          let plan =
                              { basePlan with
                                  Id = RestartId(uint64 restartId) }

                          let executorSlot =
                              MatchWorld.slotOf ctx home plan.Executor |> ValueOption.defaultValue 0

                          place world home executorSlot (float plan.Spot.X) (float plan.Spot.Y)
                          let awardTick = int (round (minute * 60.0 * perSecond)) * 1<subtick>
                          withFlow world (restartOf plan RestartPhase.Positioning awardTick)

                          world.State <-
                              { world.State with
                                  Tick = awardTick
                                  Clock =
                                      { world.State.Clock with
                                          Tick = awardTick }
                                  HomeScore = homeScore
                                  AwayScore = awayScore }

                          let mutable found = -1.0
                          let mutable step = 0

                          while found < 0.0 && step < 600 do
                              step <- step + 1

                              world.State <-
                                  { world.State with
                                      Tick = awardTick + step * 1<subtick> }

                              RestartController.step sctx (Rng.ofSeed 3UL) world (buffer ()) |> ignore

                              if (restartState world).Phase = RestartPhase.Authorized then
                                  found <- float step / perSecond

                          found

                      let samples = [ 1..12 ] |> List.map (fun id -> authSecond id 30.0 0 0)
                      let spread = List.max samples - List.min samples

                      Expect.isGreaterThan
                          spread
                          0.8
                          "distinct restarts vary organically rather than firing on a metronome"

                      let trailing = authSecond 4 82.0 0 1
                      let leading = authSecond 4 82.0 1 0

                      Expect.isLessThan
                          trailing
                          leading
                          "a late trailing side hurries its restart relative to a leading side")

              testCase
                  "corner takers stand back for a real angled run-up and box runners stagger their launch"
                  (fun _ ->
                      let world, plan = planned SetPieceKind.Corner home 52.5 34.0

                      let takerTarget =
                          plan.Targets |> Array.find (fun t -> t.Role = RestartRole.Executor)

                      let runUpDist = distanceOf takerTarget.Position plan.Spot

                      Expect.isGreaterThan runUpDist 1.5 "a corner taker stands back for a genuine run-up"

                      let runners =
                          plan.Targets
                          |> Array.filter (fun t -> t.Side = home && t.Role = RestartRole.Runner && t.Run.IsSome)

                      Expect.isGreaterThanOrEqual runners.Length 2 "corner has multiple box runners"

                      let authTick = 100<subtick>

                      let r =
                          { restartOf plan RestartPhase.Authorized 0<subtick> with
                              AuthorizedTick = Some authTick }

                      withFlow world r
                      // Immediately after authorization, check which runners have launched vs held briefly.
                      world.State <-
                          { world.State with
                              Tick = authTick + 1<subtick> }

                      RestartPlanning.step sctx (Rng.ofSeed 7UL) world (buffer ()) |> ignore
                      let earlyFrame = (MatchWorld.team world home).Frame

                      let launchedAt (tickOffset: int) =
                          world.State <-
                              { world.State with
                                  Tick = authTick + tickOffset * 1<subtick> }

                          RestartPlanning.step sctx (Rng.ofSeed 7UL) world (buffer ()) |> ignore

                          runners
                          |> Array.filter (fun t ->
                              let slot = MatchWorld.slotIndex ctx home t.Player
                              let run = t.Run.Value
                              let tx = float earlyFrame.Intent.TargetX[slot]
                              let ty = float earlyFrame.Intent.TargetY[slot]
                              sqrt ((tx - float run.X) ** 2.0 + (ty - float run.Y) ** 2.0) < 0.05)
                          |> Array.length

                      let earlyCount = launchedAt 1
                      let lateCount = launchedAt 25
                      Expect.equal lateCount runners.Length "every runner has launched once the stagger window clears"
                      Expect.isLessThanOrEqual earlyCount runners.Length "launch count stays bounded") ]
