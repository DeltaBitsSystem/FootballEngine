namespace FootballEngine.Core.Tests.Systems.Players

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Fouls come from where a challenge's boot lands, not from dice: a boot on the legs without the ball is a trip,
/// a boot that played the ball first is fair unless the follow-through is dangerous, and a boot clear of the legs
/// is nothing. A slide buys reach by putting the tackler on the ground.
module TackleFoulTests =
    let private ctx = TestBuilders.formationCtx ()

    let private system =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private buffer () : EventBuffer =
        { Events = ResizeArray()
          Applied = ResizeArray()
          Flags = { Bits = 0UL } }

    /// Home slot 5 carries at the origin; away slot 5 challenges from +x. Everyone else is far away, and the ball is
    /// placed ahead of the carrier where no boot can reach it.
    let private duelWorld
        (tacklerX: float32)
        (closingSpeed: float32)
        (phase: ContactActionPhase)
        (kind: ContactActionKind)
        =
        let world = MatchFactory.create ctx

        for side in [ ClubSide.Home; ClubSide.Away ] do
            let team = MatchWorld.team world side

            for slot in MatchWorld.activeSlots team.Frame do
                team.Frame.PosX[slot] <- if side = ClubSide.Home then -30.0f else 30.0f
                team.Frame.PosY[slot] <- 15.0f + float32 slot * 2.0f

        let home, away = world.Home.Frame, world.Away.Frame
        let carrier = world.Home.RosterIds[5]
        home.PosX[5] <- 0.0f
        home.PosY[5] <- 0.0f
        away.PosX[5] <- tacklerX
        away.PosY[5] <- 0.0f
        away.BodyFacing[5] <- float32 System.Math.PI
        away.TargetFacing[5] <- float32 System.Math.PI
        away.VelX[5] <- -closingSpeed
        away.TargetVelX[5] <- -closingSpeed

        world.State <-
            { world.State with
                Flow = MatchFlow.Live
                Ball =
                    { TestBuilders.emptyBall with
                        Position =
                            { TestBuilders.emptyBall.Position with
                                X = -6.0<meter> }
                        Control = BallControl.Controlled(ClubSide.Home, carrier) } }

        away.ContactActions[5] <-
            ValueSome
                { Id = ActionId 91UL
                  Actor = world.Away.RosterIds[5]
                  Generation = away.ContactGeneration[5]
                  Kind = kind
                  Target = ValueSome carrier
                  Phase = phase
                  StartedAt = 0<subtick>
                  CommitAt = 0<subtick>
                  EndsAt = 20<subtick>
                  Foot = ValueSome ContactFoot.Right
                  // Aimed at the carrier's feet, where the ball was when the tackle was launched.
                  PredictedX = 0.0<meter>
                  PredictedY = 0.0<meter>
                  PredictedZ = 0.0<meter>
                  ErrorX = 0.0f
                  ErrorY = 0.0f
                  ErrorZ = 0.0f
                  Sanctioned = false }

        world

    let private run world =
        let events = buffer ()
        ContactDynamics.step system (Rng.ofSeed 3UL) world events |> ignore
        events.Events |> Seq.toList

    let private legContact (events: MatchEvent list) =
        events
        |> List.tryPick (fun event ->
            match event.Data with
            | EventData.PhysicalContact record when record.SurfaceB = ContactSurface.ContactLeg -> Some record
            | _ -> None)

    let private fouls (events: MatchEvent list) =
        events
        |> List.choose (fun event ->
            match event.Data with
            | EventData.Foul(fouler, victim, severity, _, _) -> Some(fouler, victim, severity)
            | _ -> None)


    /// The fouled carrier's body state and the fall evidence published for him.
    let private victimState (world: World) = world.Home.Frame.ContactState[5]

    let private fallEvidence (world: World) =
        let records = Array.zeroCreate<MotionEvidence> 64

        let count =
            match world.Motion.Read(world.Motion.OldestSequence, world.State.Tick + 1<subtick>, records) with
            | Ok(struct (_, count)) -> count
            | Error _ -> 0

        records
        |> Array.truncate count
        |> Array.filter (fun e -> e.Actor = world.Home.RosterIds[5] && e.Family = MotionFamily.Fall)

    /// Steps contact dynamics alone, tick by tick, until `until` holds or `limit` ticks pass.
    let private stepUntil (world: World) limit until =
        let mutable n = 0

        while n < limit && not (until world) do
            world.State <-
                { world.State with
                    Tick = world.State.Tick + 1<subtick> }

            ContactDynamics.step system (Rng.ofSeed 5UL) world (buffer ()) |> ignore
            n <- n + 1

        n

    let private downSeconds closing =
        let world =
            duelWorld 0.75f closing ContactActionPhase.ContactActionCommitted ContactActionKind.ContactStandingTackle

        run world |> ignore
        let state = victimState world
        float (state.ExitsAt - state.EnteredAt) / float system.Clock.SubTicksPerSecond

    let tests =
        testList
            "TackleFoul"
            [ testCase "a man running against another's back is whistled once and not cautioned for it" (fun _ ->
                  let world =
                      duelWorld
                          0.45f
                          6.0f
                          ContactActionPhase.ContactActionCommitted
                          ContactActionKind.ContactStandingTackle

                  // The carrier takes the ball on the run with his back to the man behind him, both at one pace.
                  let home, away = world.Home.Frame, world.Away.Frame
                  home.BodyFacing[5] <- float32 System.Math.PI
                  home.TargetFacing[5] <- float32 System.Math.PI

                  home.ContactActions[5] <-
                      away.ContactActions[5]
                      |> ValueOption.map (fun action ->
                          { action with
                              Id = ActionId 92UL
                              Actor = world.Home.RosterIds[5]
                              Generation = home.ContactGeneration[5]
                              Kind = ContactActionKind.ContactTrap
                              Target = ValueNone })

                  away.ContactActions[5] <- ValueNone

                  let given = ResizeArray()

                  for _ in 1..8 do
                      for frame in [ home; away ] do
                          frame.VelX[5] <- -6.0f
                          frame.TargetVelX[5] <- -6.0f

                      // Half a stride slower, so the man behind leans on him at every step.
                      home.VelX[5] <- -5.0f
                      given.AddRange(fouls (run world))

                      world.State <-
                          { world.State with
                              Tick = world.State.Tick + 1<subtick> }

                  Expect.equal
                      (List.ofSeq given)
                      [ world.Away.RosterIds[5], world.Home.RosterIds[5], FoulSeverity.Tactical ]
                      "one careless push, given once")

              testCase "a tackle that meets the legs without the ball is a foul even at walking speed" (fun _ ->
                  // 1 m/s closing is below the careless body-charge speed: only the trip rule can whistle this.
                  let world =
                      duelWorld
                          0.75f
                          1.0f
                          ContactActionPhase.ContactActionCommitted
                          ContactActionKind.ContactStandingTackle

                  let events = run world

                  match legContact events with
                  | Some record ->
                      Expect.equal record.SurfaceA ContactSurface.ContactFoot "the boot is the striking surface"
                      Expect.equal record.Actor world.Away.RosterIds[5] "the tackler struck"
                      Expect.equal record.Other (ValueSome world.Home.RosterIds[5]) "the carrier's legs were struck"
                      Expect.isFalse record.BallTouched "the ball was nowhere near"
                  | None -> failtest "a boot planted on the carrier's feet did not meet his legs"

                  Expect.equal
                      (fouls events)
                      [ world.Away.RosterIds[5], world.Home.RosterIds[5], FoulSeverity.Tactical ]
                      "a slow trip is a careless foul by the tackler"

                  match world.Away.Frame.ContactActions[5] with
                  | ValueSome action ->
                      Expect.equal action.Phase ContactActionPhase.ContactActionRecovering "the boot is spent"
                  | ValueNone -> failtest "the spent challenge must still be recovering")

              testCase "feet that brush as two players step together are incidental contact" (fun _ ->
                  let speed = float32 ctx.Config.ContactAction.TripCarelessSpeed * 0.5f

                  let world =
                      duelWorld
                          0.75f
                          speed
                          ContactActionPhase.ContactActionCommitted
                          ContactActionKind.ContactStandingTackle

                  let events = run world

                  Expect.isSome (legContact events) "the boot still meets the legs"
                  Expect.isEmpty (fouls events) "a brush below the trip speed is play on")

              testCase "the same leg contact after playing the ball is a fair challenge" (fun _ ->
                  let world =
                      duelWorld
                          0.75f
                          1.0f
                          ContactActionPhase.ContactActionCompleted
                          ContactActionKind.ContactStandingTackle

                  let events = run world

                  Expect.isSome (legContact events) "the follow-through still meets the legs"
                  Expect.isEmpty (fouls events) "ball first at walking speed is not an offence")

              testCase "a dangerous follow-through after the ball is still a foul" (fun _ ->
                  let speed = float32 ctx.Config.ContactAction.DangerousBallFirstSpeed + 1.0f

                  let world =
                      duelWorld
                          0.75f
                          speed
                          ContactActionPhase.ContactActionCompleted
                          ContactActionKind.ContactStandingTackle

                  let events = run world

                  match fouls events with
                  | [ fouler, _, severity ] ->
                      Expect.equal fouler world.Away.RosterIds[5] "the tackler is penalised"
                      Expect.notEqual severity FoulSeverity.Minor "endangering the opponent is not trivial"
                  | other -> failtestf "expected exactly one foul, got %A" other)

              testCase "a boot that stays clear of the legs is neither a contact nor a foul" (fun _ ->
                  // Negative control: same challenge, launched from beyond any reach and not closing.
                  let world =
                      duelWorld
                          3.0f
                          0.0f
                          ContactActionPhase.ContactActionCommitted
                          ContactActionKind.ContactStandingTackle

                  let events = run world

                  Expect.isNone (legContact events) "no leg within reach"
                  Expect.isEmpty (fouls events) "no contact, no foul")

              testCase "a sliding tackle reaches further than a standing one and puts the tackler down" (fun _ ->
                  // 1.3 m is beyond a standing lunge but inside a slide's reach.
                  let standing =
                      duelWorld
                          1.3f
                          1.0f
                          ContactActionPhase.ContactActionCommitted
                          ContactActionKind.ContactStandingTackle

                  Expect.isNone (legContact (run standing)) "a standing boot cannot reach 1.3 m"

                  let world =
                      duelWorld
                          1.3f
                          1.0f
                          ContactActionPhase.ContactActionPreparing
                          ContactActionKind.ContactSlidingTackle

                  let events = run world

                  Expect.equal
                      world.Away.Frame.ContactState[5].Status
                      BodyContactStatus.BodyFalling
                      "committing to a slide takes the tackler off his feet"

                  Expect.isSome (legContact events) "the sliding boot meets the legs at 1.3 m")

              testCase "a controlled touch leaves the ball rolling with its new velocity" (fun _ ->
                  let world = MatchFactory.create ctx

                  for side in [ ClubSide.Home; ClubSide.Away ] do
                      let team = MatchWorld.team world side

                      for slot in MatchWorld.activeSlots team.Frame do
                          team.Frame.PosX[slot] <- if side = ClubSide.Home then -30.0f else 30.0f
                          team.Frame.PosY[slot] <- 15.0f + float32 slot * 2.0f

                  let home = world.Home.Frame
                  home.PosX[5] <- 0.0f
                  home.PosY[5] <- 0.0f

                  // Spin about the travel axis and a vertical axis: neither is rolling, both must be absorbed.
                  world.State <-
                      { world.State with
                          Flow = MatchFlow.Live
                          Ball =
                              { TestBuilders.emptyBall with
                                  Position =
                                      { TestBuilders.emptyBall.Position with
                                          X = 0.9<meter>
                                          Vx = -3.0<meterPerSecond> }
                                  Spin =
                                      { X = -60.0<radianPerSecond>
                                        Y = 0.0<radianPerSecond>
                                        Z = 40.0<radianPerSecond> } } }

                  home.ContactActions[5] <-
                      ValueSome
                          { Id = ActionId 92UL
                            Actor = world.Home.RosterIds[5]
                            Generation = home.ContactGeneration[5]
                            Kind = ContactActionKind.ContactTrap
                            Target = ValueNone
                            Phase = ContactActionPhase.ContactActionCommitted
                            StartedAt = 0<subtick>
                            CommitAt = 0<subtick>
                            EndsAt = 20<subtick>
                            Foot = ValueSome ContactFoot.Right
                            PredictedX = 0.45<meter>
                            PredictedY = 0.0<meter>
                            PredictedZ = 0.0<meter>
                            ErrorX = 0.0f
                            ErrorY = 0.0f
                            ErrorZ = 0.0f
                            Sanctioned = false }

                  let mutable received = false

                  for _ in 1..10 do
                      if not received then
                          run world |> ignore

                          match world.State.Ball.Control with
                          | BallControl.Receiving _ -> received <- true
                          | _ -> ()

                  Expect.isTrue received "the committed trap controls a 3 m/s ball"

                  let ball = world.State.Ball
                  let radius = float ball.Radius

                  // The boot can lift the ball a hair for the rest of the tick, and spin decays in the air by under a part
                  // in a thousand. The 60 and 40 rad/s it arrived with are what must be gone.
                  Expect.floatClose Accuracy.low (float ball.Spin.X) (-float ball.Position.Vy / radius) "rolls about x"

                  Expect.floatClose Accuracy.low (float ball.Spin.Y) (float ball.Position.Vx / radius) "rolls about y"

                  Expect.floatClose Accuracy.medium (float ball.Spin.Z) 0.0 "no spin about the vertical survives")
              testCase "a trip foul fells the victim on the tick of the foul" (fun _ ->
                  let world =
                      duelWorld
                          0.75f
                          1.0f
                          ContactActionPhase.ContactActionCommitted
                          ContactActionKind.ContactStandingTackle

                  let tick = world.State.Tick
                  let events = run world
                  let victim = world.Home.RosterIds[5]

                  Expect.exists
                      events
                      (fun e ->
                          match e.Data with
                          | EventData.Foul _ -> e.Tick = tick
                          | _ -> false)
                      "the foul is on this tick"

                  Expect.exists
                      events
                      (fun e ->
                          match e.Data with
                          | EventData.PlayerDown(player, ValueSome FoulSeverity.Tactical) ->
                              player = victim && e.Tick = tick
                          | _ -> false)
                      "and he goes down on it, with the foul that felled him"

                  let state = victimState world
                  Expect.equal state.Status BodyContactStatus.BodyFalling "his body is falling"
                  Expect.equal state.EnteredAt tick "from the foul's tick, with no delay"

                  match fallEvidence world with
                  | [| evidence |] ->
                      Expect.equal evidence.StartedAt tick "the viewer starts the fall on the foul's tick"
                      Expect.equal evidence.EndsAt state.ExitsAt "and ends it when he is back up"

                      Expect.isTrue
                          (evidence.CommitAt > tick && evidence.CommitAt < evidence.EndsAt)
                          "ground in between"
                  | other -> failtestf "expected one fall evidence, got %d" other.Length)

              testCase "a felled player slides to rest, stays down, then gets back up" (fun _ ->
                  let world =
                      duelWorld
                          0.75f
                          1.0f
                          ContactActionPhase.ContactActionCommitted
                          ContactActionKind.ContactStandingTackle

                  world.Home.Frame.VelX[5] <- -4.0f
                  world.Home.Frame.TargetVelX[5] <- -4.0f
                  run world |> ignore
                  let state = victimState world

                  let toGround =
                      int (
                          float ctx.Config.Contact.FallToGroundSeconds
                          * float system.Clock.SubTicksPerSecond
                      )

                  stepUntil world (toGround + 2) (fun _ -> false) |> ignore
                  let vx, vy = float world.Home.Frame.VelX[5], float world.Home.Frame.VelY[5]
                  Expect.isLessThan (sqrt (vx * vx + vy * vy)) 0.1 "he has stopped by the time he is on the ground"

                  let ticksDown = int (state.ExitsAt - world.State.Tick) - 1
                  stepUntil world ticksDown (fun _ -> false) |> ignore
                  Expect.equal (victimState world).Status BodyContactStatus.BodyFalling "still down before ExitsAt"

                  let rose =
                      stepUntil world (2 * system.Clock.SubTicksPerSecond) (fun w ->
                          (victimState w).Status <> BodyContactStatus.BodyFalling)

                  Expect.isLessThan rose (2 * system.Clock.SubTicksPerSecond) "and up again after it")

              testCase "a red-worthy foul keeps the victim down longer than a careless one" (fun _ ->
                  let cfg = ctx.Config.Contact

                  let careless = downSeconds 1.0f

                  let excessive =
                      downSeconds (float32 ctx.Config.ContactAction.ExcessiveRelativeSpeed + 1.0f)

                  let carelessMax =
                      float (cfg.FallToGroundSeconds + cfg.GroundSecondsMax + cfg.GetUpSeconds)

                  let excessiveMin =
                      float (
                          cfg.FallToGroundSeconds
                          + cfg.GroundSecondsMin
                          + cfg.GroundExcessiveExtra
                          + cfg.GetUpSeconds
                      )

                  Expect.isLessThanOrEqual careless (carelessMax + 0.05) "a careless trip is a short fall"
                  Expect.isGreaterThanOrEqual excessive (excessiveMin - 0.05) "an excessive one leaves him down"
                  Expect.isGreaterThan excessive careless "longer than the careless one") ]
