namespace FootballEngine.Core.Tests.Systems.Players

open Expecto
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module KeeperSaveTests =

    let private ctx = TestBuilders.defaultCtx ()

    let private sctx =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private buffer () =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    type private Outcome =
        { Dived: bool
          Saved: bool
          Crossed: bool
          Speed: float
          Trace: string list }

    /// A home striker shoots, rising at `lift` m/s, from `distance` metres straight out from the away goal, aimed
    /// `aimY` metres beside the away keeper who stands on his line; everyone else is far away. Keeper and contact
    /// systems run as in a match until the ball is saved or crosses the line.
    let private strikeWith
        (intentOf: PlayerId -> TrajectoryIntent)
        (config: BalanceConfig)
        (distance: float)
        (aimY: float)
        (speed: float)
        (lift: float)
        =
        let ctx = { ctx with Config = config }
        let sctx = { sctx with Ctx = ctx }
        let world = MatchFactory.create ctx

        world.State <-
            { world.State with
                Flow = MatchFlow.Live }

        let away = world.Away
        // The keeper slot is set by MatchFactory, the same way a match gets it; the shot must find him there.
        let keeper =
            ctx.AwayLineup.Profiles
            |> Array.findIndex (fun p -> p.Role = SlotRole.Goalkeeper)

        Expect.equal away.GoalkeeperSlot (Some keeper) "the keeper slot is set at kick-off"
        let goalX = float (MatchMath.ownGoalX ClubSide.Away)
        let towardGoal = float (sign goalX)

        for slot in MatchWorld.activeSlots away.Frame do
            away.Frame.PosX[slot] <- 0.0f
            away.Frame.PosY[slot] <- float32 slot

        for slot in MatchWorld.activeSlots world.Home.Frame do
            world.Home.Frame.PosX[slot] <- float32 (-20.0 * towardGoal)
            world.Home.Frame.PosY[slot] <- float32 slot

        away.Frame.PosX[keeper] <- float32 (goalX - 0.3 * towardGoal)
        away.Frame.PosY[keeper] <- 0.0f
        away.Frame.BodyFacing[keeper] <- float32 (if towardGoal > 0.0 then System.Math.PI else 0.0)

        let shooter = ctx.HomeLineup.Profiles[9].Id
        let originX = goalX - distance * towardGoal
        let dx, dy = goalX - originX, aimY
        let length = sqrt (dx * dx + dy * dy)

        world.State <-
            { world.State with
                Ball =
                    { world.State.Ball with
                        Position =
                            { world.State.Ball.Position with
                                X = originX * 1.0<meter>
                                Y = 0.0<meter>
                                Z = 0.0<meter>
                                Vx = 0.0<meterPerSecond>
                                Vy = 0.0<meterPerSecond>
                                Vz = 0.0<meterPerSecond> }
                        Control = BallControl.Free } }

        let impulse =
            BallPhysics.createImpulse
                shooter
                { X = originX * 1.0<meter>
                  Y = 0.0<meter>
                  Z = 0.0<meter> }
                { X = dx / length * speed * 1.0<meterPerSecond>
                  Y = dy / length * speed * 1.0<meterPerSecond>
                  Z = lift * 1.0<meterPerSecond> }
                { Top = 0.0<radianPerSecond>
                  Side = 0.0<radianPerSecond>
                  Roll = 0.0<radianPerSecond> }
                (Some
                    { X = goalX * 1.0<meter>
                      Y = aimY * 1.0<meter> })
                StrikeKind.Shot
                (SimTick.ofSubTicks world.State.Tick)
                ExecutionContext.OpenPlay

        BallPhysics.applyImpulse world impulse (intentOf shooter) None

        let mutable dived, saved, crossed = false, false, false
        let trace = ResizeArray<string>()

        for _ in 1..60 do
            if not saved && not crossed then
                world.State <-
                    { world.State with
                        Tick = world.State.Tick + 1<subtick> }

                let events = buffer ()
                KeeperSave.step sctx (Rng.ofSeed 1UL) world events |> ignore
                ContactDynamics.step sctx (Rng.ofSeed 1UL) world events |> ignore
                let ball = world.State.Ball

                for event in events.Events do
                    match event.Data with
                    | EventData.KeeperDive _ -> dived <- true
                    | EventData.PhysicalContact record when
                        record.BallTouched && record.SurfaceA = ContactSurface.ContactHand
                        ->
                        saved <- true
                    | _ -> ()

                if (float ball.Position.X - goalX) * towardGoal >= 0.0 then
                    crossed <- true

                trace.Add(
                    sprintf
                        "t%d ball (%.2f, %.2f, %.2f) trajectory %s dive %b"
                        (int world.State.Tick)
                        (float ball.Position.X)
                        (float ball.Position.Y)
                        (float ball.Position.Z)
                        (match ball.Trajectory with
                         | Some(TrajectoryIntent.Struck _) -> "struck"
                         | other -> sprintf "%A" other)
                        away.Dive.IsSome
                )

        let v = world.State.Ball.Position

        { Dived = dived
          Saved = saved
          Crossed = crossed
          Speed = sqrt (float v.Vx * float v.Vx + float v.Vy * float v.Vy)
          Trace = List.ofSeq trace }

    let private shootWith config distance aimY speed lift =
        strikeWith
            (fun shooter ->
                TrajectoryIntent.Struck(shooter, speed * 1.0<meterPerSecond>, Vec2.create 0.0<meter> 0.0<meter>, 0.3))
            config
            distance
            aimY
            speed
            lift

    let private shoot = shootWith BalanceConfig.defaultConfig

    let private explain outcome = String.concat "\n" outcome.Trace

    /// The away keeper stands 4 m off his line; the ball sits `gap` metres in front of him, at `speed` m/s toward
    /// the goal, either at a home carrier's boot or loose. Only the keeper system runs, for two seconds.
    let private contestFrom (config: BalanceConfig) (gap: float) (carried: bool) (speed: float) (atFeet: bool) =
        let ctx = { ctx with Config = config }
        let sctx = { sctx with Ctx = ctx }
        let world = MatchFactory.create ctx

        world.State <-
            { world.State with
                Flow = MatchFlow.Live }

        let away = world.Away
        let keeper = away.GoalkeeperSlot |> Option.defaultValue 0
        let goalX = float (MatchMath.ownGoalX ClubSide.Away)
        let towardGoal = float (sign goalX)
        let keeperX = goalX - 4.0 * towardGoal
        away.Frame.PosX[keeper] <- float32 keeperX
        away.Frame.PosY[keeper] <- 0.0f
        let carrier = ctx.HomeLineup.Profiles[9].Id
        let ballX = keeperX - gap * towardGoal

        if atFeet then
            let home = world.Home
            let carrierSlot = 9
            home.Frame.PosX[carrierSlot] <- float32 ballX
            home.Frame.PosY[carrierSlot] <- 0.0f

        world.State <-
            { world.State with
                Ball =
                    { world.State.Ball with
                        Position =
                            { world.State.Ball.Position with
                                X = ballX * 1.0<meter>
                                Y = 0.0<meter>
                                Z = 0.0<meter>
                                Vx = speed * towardGoal * 1.0<meterPerSecond>
                                Vy = 0.0<meterPerSecond>
                                Vz = 0.0<meterPerSecond> }
                        Control =
                            if carried then
                                BallControl.Controlled(ClubSide.Home, carrier)
                            else
                                BallControl.Free } }

        let won = ResizeArray<EventData>()
        let mutable rng = Rng.ofSeed 7UL

        for _ in 1 .. 2 * SimulationClock.defaultClock.SubTicksPerSecond do
            if won.Count = 0 then
                world.State <-
                    { world.State with
                        Tick = world.State.Tick + 1<subtick> }

                let events = buffer ()
                rng <- KeeperSave.step sctx rng world events

                for event in events.Events do
                    match event.Data with
                    | EventData.Tackle _
                    | EventData.Possession _ -> won.Add event.Data
                    | _ -> ()

        let held =
            match world.State.Ball.Control with
            | BallControl.Controlled(ClubSide.Away, pid) -> pid = away.RosterIds[keeper]
            | _ -> false

        List.ofSeq won, held

    let private contestWith config gap carried speed =
        contestFrom config gap carried speed false

    let private contest = contestWith BalanceConfig.defaultConfig

    /// The carrier stands on the ball he carries, `gap` metres from the keeper.
    let private contestAtFeet gap =
        contestFrom BalanceConfig.defaultConfig gap true 0.0 true

    let keeperSaveTests =
        testList
            "FootballEngine.Core.Systems.Players.KeeperSaveTests"
            [ testCase "a keeper dives to and saves a shot he has time to reach" (fun _ ->
                  // 18 m at 22 m/s leaves ~0.8 s: reaction, set-up and a 1.2 m dive fit with time to spare.
                  let outcome = shoot 18.0 1.2 22.0 1.5
                  Expect.isTrue outcome.Dived $"he commits his gloves to the shot\n{explain outcome}"
                  Expect.isTrue outcome.Saved $"and they meet the ball\n{explain outcome}")

              testCase
                  "a keeper saves a ball that is going in though nobody shot it, and leaves one going wide"
                  (fun _ ->
                      // The same flights as a cross: one inside the post that he has time to reach, one that passes outside.
                      let cross aimY =
                          strikeWith
                              (fun crosser -> TrajectoryIntent.Aimed(crosser, ctx.HomeLineup.Profiles[10].Id, 0.5))
                              BalanceConfig.defaultConfig
                              18.0
                              aimY
                              22.0
                              1.5

                      let goingIn = cross 1.2
                      Expect.isTrue goingIn.Saved $"a cross that goes in is his to stop\n{explain goingIn}"
                      Expect.isFalse (cross 5.0).Dived "a cross that misses the goal is no dive")

              testCase
                  "a keeper waits for a high ball that is going in instead of diving while it is in the air"
                  (fun _ ->
                      // About 1.4 s of flight: he has reacted long before the dive is due.
                      let outcome =
                          strikeWith
                              (fun crosser -> TrajectoryIntent.Aimed(crosser, ctx.HomeLineup.Profiles[10].Id, 0.5))
                              BalanceConfig.defaultConfig
                              28.0
                              1.2
                              21.0
                              6.5

                      let firstDive =
                          outcome.Trace |> List.findIndex (fun line -> line.EndsWith "dive true")

                      let remaining =
                          float (outcome.Trace.Length - firstDive)
                          / float SimulationClock.defaultClock.SubTicksPerSecond

                      let keeper = BalanceConfig.defaultConfig.Keeper

                      let longestDive =
                          float keeper.DiveSetup + float keeper.MaxDive / (0.75 * float keeper.DiveSpeed)

                      Expect.isLessThan
                          remaining
                          (longestDive + 0.1)
                          $"he commits only when a dive needs it\n{explain outcome}"

                      Expect.isFalse outcome.Crossed $"and he still stops it\n{explain outcome}")

              testCase "a keeper gets down to a low shot beside him" (fun _ ->
                  // A ground shot 1.6 m wide from 16 m at 22 m/s arrives in ~0.75 s: a routine save, made by
                  // collapsing sideways. Reach measured only from a standing shoulder put it 2 m away and out of reach.
                  // A clean push-off: the reach is what this measures, not the scatter of a dive.
                  let outcome =
                      shootWith
                          { BalanceConfig.defaultConfig with
                              Keeper =
                                  { BalanceConfig.defaultConfig.Keeper with
                                      PushOffError = 0.0 } }
                          16.0
                          1.6
                          22.0
                          0.0

                  Expect.isTrue outcome.Dived $"he goes down to it\n{explain outcome}"
                  Expect.isTrue outcome.Saved $"and gets his gloves on it\n{explain outcome}")

              testCase "a shot into the corner from close range beats the keeper" (fun _ ->
                  // 8 m at 28 m/s leaves under 0.3 s, about a keeper's reaction time, for a ball 3 m to his side.
                  let outcome = shoot 8.0 3.2 28.0 1.5
                  Expect.isFalse outcome.Saved $"no keeper covers 3 m in that time\n{explain outcome}"
                  Expect.isTrue outcome.Crossed "the ball reaches the line")
              testCase "a quicker reaction turns a goal into a save" (fun _ ->
                  // 9 m at 26 m/s leaves 0.35 s for a ball 1.8 m wide: the default reaction leaves too little dive,
                  // a keeper who reads the strike 0.2 s sooner covers it.
                  // A clean push-off in both, so only the reaction differs.
                  let exact =
                      { BalanceConfig.defaultConfig with
                          Keeper =
                              { BalanceConfig.defaultConfig.Keeper with
                                  PushOffError = 0.0 } }

                  let shot config = shootWith config 9.0 1.8 26.0 0.5
                  let slow = shot exact

                  let quick =
                      shot
                          { exact with
                              Keeper =
                                  { exact.Keeper with
                                      ReactionBase = exact.Keeper.ReactionBase - 0.2<second> } }

                  Expect.isFalse slow.Saved $"the default keeper is beaten\n{explain slow}"
                  Expect.isTrue quick.Saved $"the quicker keeper saves it\n{explain quick}")
              testCase "a shot straight at the keeper is blocked by his body" (fun _ ->
                  // 7 m at 28 m/s arrives in 0.25 s, inside his reaction, but the ball flies into his chest and loses
                  // its pace there: what is left is a loose ball for him to gather.
                  let outcome = shoot 7.0 0.1 28.0 0.6

                  Expect.isLessThan
                      outcome.Speed
                      (float BalanceConfig.defaultConfig.Keeper.LooseBallGatherSpeed)
                      $"his body kills the shot\n{explain outcome}"

                  let noBody =
                      shootWith
                          { BalanceConfig.defaultConfig with
                              Keeper =
                                  { BalanceConfig.defaultConfig.Keeper with
                                      BodyBlockHalfWidth = 0.0<meter> } }
                          7.0
                          0.1
                          28.0
                          0.6

                  // Without the set body the shot waits on his reaction: his hands are late, and only whatever part of
                  // him the ball strikes in the contact solver decides where it goes.
                  Expect.isFalse noBody.Saved $"without his set body his hands do not stop it\n{explain noBody}")

              testCase "a keeper smothers a carrier's ball at his feet in his box" (fun _ ->
                  let won, held = contest 1.0 true 1.0

                  Expect.exists
                      won
                      (function
                      | EventData.Tackle _ -> true
                      | _ -> false)
                      "he wins it from the carrier"

                  Expect.isTrue held "and holds it in his hands")

              testCase "a keeper does not smother a ball out of his reach" (fun _ ->
                  let won, held = contest 4.0 true 0.0
                  Expect.isEmpty won "nothing to win 4 m away"
                  Expect.isFalse held "the carrier keeps the ball"

                  let never, _ = contestAtFeet 1.0
                  Expect.isEmpty never "a carrier with the ball at his feet is never beaten to it")

              testCase "a keeper gathers a slow loose ball in his box but not a driven one" (fun _ ->
                  let slow, held = contest 1.0 false 2.0

                  Expect.exists
                      slow
                      (function
                      | EventData.Possession _ -> true
                      | _ -> false)
                      "he gathers the loose ball"

                  Expect.isTrue held "and holds it"
                  let fast, _ = contest 1.0 false 15.0
                  Expect.isEmpty fast "a driven ball is a shot for him to save, not to gather") ]
