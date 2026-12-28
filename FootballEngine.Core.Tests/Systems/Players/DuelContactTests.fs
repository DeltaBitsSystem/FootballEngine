namespace FootballEngine.Core.Tests.Systems.Players

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module DuelContactTests =
    let private ctx = TestBuilders.formationCtx ()

    let private system =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private buffer () : EventBuffer =
        { Events = ResizeArray()
          Applied = ResizeArray()
          Flags = { Bits = 0UL } }

    let private carrierWorld side =
        let world = MatchFactory.create ctx

        for teamSide in [ ClubSide.Home; ClubSide.Away ] do
            let team = MatchWorld.team world teamSide

            for slot in MatchWorld.activeSlots team.Frame do
                team.Frame.PosX[slot] <- if teamSide = ClubSide.Home then -30.0f else 30.0f
                team.Frame.PosY[slot] <- 15.0f + float32 slot * 2.0f

        let team = MatchWorld.team world side
        let carrier = team.RosterIds[5]
        team.Frame.PosX[5] <- 0.0f
        team.Frame.PosY[5] <- 0.0f

        world.State <-
            { world.State with
                Flow = MatchFlow.Live
                Ball =
                    { TestBuilders.emptyBall with
                        Control = BallControl.Controlled(side, carrier) } }

        world

    let private rollingTowards (distance: float32) =
        let world = MatchFactory.create ctx

        for teamSide in [ ClubSide.Home; ClubSide.Away ] do
            let team = MatchWorld.team world teamSide

            for slot in MatchWorld.activeSlots team.Frame do
                team.Frame.PosX[slot] <- if teamSide = ClubSide.Home then -30.0f else 30.0f
                team.Frame.PosY[slot] <- 15.0f + float32 slot * 2.0f

        let frame = world.Home.Frame
        frame.PosX[5] <- distance
        frame.PosY[5] <- 0.0f
        frame.SteerIntent.Kind[5] <- IntentCode.Recover
        frame.SteerIntent.Phase[5] <- IntentPhase.Executing

        world.State <-
            { world.State with
                Flow = MatchFlow.Live
                Ball =
                    { TestBuilders.emptyBall with
                        Control = BallControl.Free
                        Position =
                            { TestBuilders.emptyBall.Position with
                                Vx = 10.0<meterPerSecond> } } }

        world

    /// A home carrier shielding the ball at the centre spot, facing the away goal, and an away player running into
    /// him at `speed` from behind (or from the front). Returns the foul the away player is given, if any.
    let private charge (fromBehind: bool) (speed: float32) : FoulSeverity option =
        let world = carrierWorld ClubSide.Home
        let homeId = world.Home.RosterIds[5]
        let awayId = world.Away.RosterIds[5]
        let home = world.Home.Frame
        let away = world.Away.Frame
        home.BodyFacing[5] <- 0.0f
        let start = if fromBehind then -0.22f else 0.22f
        let run = if fromBehind then speed else -speed
        away.PosX[5] <- start
        away.PosY[5] <- 0.0f
        away.VelX[5] <- run
        away.TargetVelX[5] <- run
        away.BodyFacing[5] <- if fromBehind then 0.0f else float32 System.Math.PI

        world.State <-
            { world.State with
                Ball =
                    { world.State.Ball with
                        Position =
                            { world.State.Ball.Position with
                                X = 0.6<meter>
                                Y = 0.0<meter> } } }

        home.ContactActions[5] <-
            ValueSome
                { Id = ActionId 91UL
                  Actor = homeId
                  Generation = home.ContactGeneration[5]
                  Kind = ContactActionKind.ContactShield
                  Target = ValueSome awayId
                  Phase = ContactActionPhase.ContactActionCommitted
                  StartedAt = 0<subtick>
                  CommitAt = 0<subtick>
                  EndsAt = 20<subtick>
                  Foot = ValueNone
                  PredictedX = 0.0<meter>
                  PredictedY = 0.0<meter>
                  PredictedZ = 0.0<meter>
                  ErrorX = 0.0f
                  ErrorY = 0.0f
                  ErrorZ = 0.0f
                  Sanctioned = false }

        let events = buffer ()
        ContactDynamics.step system (Rng.ofSeed 17UL) world events |> ignore

        let touched =
            events.Events
            |> Seq.exists (fun event ->
                match event.Data with
                | EventData.PhysicalContact record -> record.Actor = homeId && record.Other = ValueSome awayId
                | _ -> false)

        if not touched then
            failtest "the two bodies did not meet"

        events.Events
        |> Seq.tryPick (fun event ->
            match event.Data with
            | EventData.Foul(offender, victim, severity, _, _) when offender = awayId && victim = homeId ->
                Some severity
            | _ -> None)

    let tests =
        testList
            "DuelContact"
            [ testCase "a trap is armed only once the ball enters his reach within the commit window" (fun _ ->
                  // At 10 m/s a ball 3 m away enters the 0.81 m reach after the 0.15 s preparation-and-commit
                  // horizon; arming then left the boot recovering as the ball rolled by, and the pass ran out.
                  let far = rollingTowards 3.0f
                  Actions.step system (Rng.ofSeed 1UL) far (buffer ()) |> ignore

                  Expect.equal
                      far.Home.Frame.ContactActions[5]
                      ValueNone
                      "a ball still too far away is not trapped yet"

                  let near = rollingTowards 1.0f
                  Actions.step system (Rng.ofSeed 1UL) near (buffer ()) |> ignore

                  match near.Home.Frame.ContactActions[5] with
                  | ValueSome action ->
                      Expect.equal action.Kind ContactActionKind.ContactTrap "the receiver sets to trap it"
                  | ValueNone -> failtest "a ball arriving inside the window is trapped")

              testCase "a ball that brushes a rival who makes no challenge stays with the man who carries it" (fun _ ->
                  let world = carrierWorld ClubSide.Home
                  let rival = world.Away.Frame
                  rival.PosX[5] <- 0.9f
                  rival.PosY[5] <- 0.15f
                  rival.BodyFacing[5] <- float32 System.Math.PI

                  MatchWorld.updateBall world (fun ball ->
                      { ball with
                          Position =
                              { ball.Position with
                                  X = 0.45<meter>
                                  Y = 0.1<meter>
                                  Vx = 2.0<meterPerSecond> } })

                  let events = buffer ()
                  let mutable rng = Rng.ofSeed 5UL
                  let mutable touch = None

                  for _ in 1..15 do
                      if touch.IsNone then
                          rng <- ContactDynamics.step system rng world events

                          touch <-
                              events.Events
                              |> Seq.tryPick (fun event ->
                                  match event.Data with
                                  | EventData.PhysicalContact record when
                                      record.BallTouched && record.Actor = world.Away.RosterIds[5]
                                      ->
                                      Some record
                                  | _ -> None)

                          world.State <-
                              { world.State with
                                  Tick = world.State.Tick + 1<subtick> }

                  Expect.isSome touch "the ball does run into the rival"

                  Expect.equal
                      world.State.Ball.Control
                      (BallControl.Controlled(ClubSide.Home, world.Home.RosterIds[5]))
                      "and it is still the carrier's to run onto")

              testCase "take-on proposes a timed shield without awarding possession" (fun _ ->
                  for side in [ ClubSide.Home; ClubSide.Away ] do
                      let world = carrierWorld side
                      let team = MatchWorld.team world side
                      let ballBefore = world.State.Ball
                      let rng = Rng.ofSeed 1UL
                      let events = buffer ()

                      let next = Duel.adjudicate system rng world events side 5

                      Expect.equal next rng "choosing a take-on is not a random duel result"
                      Expect.equal world.State.Ball ballBefore "the proposal cannot change ball control"
                      Expect.isEmpty events.Events "an action proposal is not a sporting contact"

                      match team.Frame.ContactActions[5] with
                      | ValueSome action ->
                          Expect.equal action.Kind ContactActionKind.ContactShield "take-on protects the carrier"
                          Expect.equal action.Target ValueNone "shield has no opponent winner"
                          Expect.equal action.Phase ContactActionPhase.ContactActionPreparing "protection has a windup"

                          Expect.equal
                              action.Generation
                              team.Frame.ContactGeneration[5]
                              "action belongs to this participation"
                      | ValueNone -> failtest "reachable carrier did not receive a shield action")

              testCase "unreachable or inactive carrier cannot prepare a shield" (fun _ ->
                  for kind in [ 0; 1 ] do
                      let world = carrierWorld ClubSide.Home
                      let frame = world.Home.Frame

                      if kind = 0 then
                          world.State <-
                              { world.State with
                                  Ball =
                                      { world.State.Ball with
                                          Position =
                                              { world.State.Ball.Position with
                                                  X = 3.0<meter> } } }
                      else
                          frame.Occupancy[5] <-
                              OccupancyKind.Sidelined
                                  { Id = world.Home.RosterIds[5]
                                    Reason = PlayerOutReason.Injury }

                          frame.ActiveCache.Revision <- frame.ActiveCache.Revision + 1

                      let events = buffer ()
                      let rng = Rng.ofSeed 4UL

                      Expect.equal
                          (Duel.adjudicate system rng world events ClubSide.Home 5)
                          rng
                          "rejection consumes no sporting randomness"

                      Expect.equal frame.ContactActions[5] ValueNone "rejected proposal leaves no action"
                      Expect.isEmpty events.Events "rejection emits no sporting result"

                      Expect.isTrue
                          (world.Observation.Snapshot().Entries
                           |> Array.exists (fun entry ->
                               match entry.Data with
                               | ActionRejected(_, DuelCarrierUnavailable) -> true
                               | _ -> false))
                          "rejection remains observable")

              testCase "running into the back of a man shielding the ball is a foul, a reckless one at speed" (fun _ ->
                  let cfg = ctx.Config.ContactAction

                  let careless =
                      (float32 cfg.ChargeCarelessSpeed + float32 cfg.RecklessRelativeSpeed) / 2.0f

                  let reckless = float32 cfg.RecklessRelativeSpeed + 0.5f
                  Expect.equal (charge true careless) (Some FoulSeverity.Tactical) "a careless charge from behind"
                  Expect.equal (charge true reckless) (Some FoulSeverity.YellowWorthy) "a reckless charge from behind")

              testCase "a slow step into his back, or a charge he meets face on, is not a foul" (fun _ ->
                  let cfg = ctx.Config.ContactAction
                  let slow = float32 cfg.ChargeCarelessSpeed - 1.0f
                  let fast = float32 cfg.RecklessRelativeSpeed + 0.5f
                  Expect.isNone (charge true slow) "below the careless speed it is a contest for the ball"
                  Expect.isNone (charge false fast) "met from the front he sees it coming")

              testCase "a challenge is reported only after physical player contact" (fun _ ->
                  let world = carrierWorld ClubSide.Home
                  let homeId = world.Home.RosterIds[5]
                  let awayId = world.Away.RosterIds[5]
                  let home = world.Home.Frame
                  let away = world.Away.Frame

                  for slot in MatchWorld.activeSlots home do
                      if slot <> 5 then
                          home.PosX[slot] <- -30.0f
                          home.PosY[slot] <- 20.0f + float32 slot * 2.0f

                  for slot in MatchWorld.activeSlots away do
                      if slot <> 5 then
                          away.PosX[slot] <- 30.0f
                          away.PosY[slot] <- 20.0f + float32 slot * 2.0f

                  home.PosX[5] <- -0.22f
                  home.PosY[5] <- 0.0f
                  home.VelX[5] <- 8.0f
                  home.TargetVelX[5] <- 8.0f
                  away.PosX[5] <- 0.22f
                  away.PosY[5] <- 0.0f
                  away.VelX[5] <- -8.0f
                  away.TargetVelX[5] <- -8.0f

                  world.State <-
                      { world.State with
                          Ball =
                              { world.State.Ball with
                                  Position =
                                      { world.State.Ball.Position with
                                          X = 4.0<meter>
                                          Y = 0.0<meter> } } }

                  let actionId = ActionId 77UL

                  away.ContactActions[5] <-
                      ValueSome
                          { Id = actionId
                            Actor = awayId
                            Generation = away.ContactGeneration[5]
                            Kind = ContactActionKind.ContactStandingTackle
                            Target = ValueSome homeId
                            Phase = ContactActionPhase.ContactActionCommitted
                            StartedAt = 0<subtick>
                            CommitAt = 0<subtick>
                            EndsAt = 20<subtick>
                            Foot = ValueSome ContactFoot.Right
                            PredictedX = 0.0<meter>
                            PredictedY = 0.0<meter>
                            PredictedZ = 0.0<meter>
                            ErrorX = 0.0f
                            ErrorY = 0.0f
                            ErrorZ = 0.0f
                            Sanctioned = false }

                  let events = buffer ()
                  let rng = Rng.ofSeed 17UL
                  let next = ContactDynamics.step system rng world events

                  Expect.equal next rng "the physical solver does not draw a winner"

                  let contact =
                      events.Events
                      |> Seq.tryPick (fun event ->
                          match event.Data with
                          | EventData.PhysicalContact record when record.Other = ValueSome homeId -> Some record
                          | _ -> None)
                      |> Option.defaultWith (fun () ->
                          failtest "the body collision produced no physical contact record")

                  Expect.equal contact.Actor awayId "the committed challenge actor is retained"
                  Expect.equal contact.Action (ValueSome actionId) "contact links to the committed action"

                  Expect.equal
                      contact.ActionKind
                      (ValueSome ContactActionKind.ContactStandingTackle)
                      "the action kind is evidence, not a result"

                  Expect.equal
                      world.State.Ball.Control
                      (BallControl.Controlled(ClubSide.Home, homeId))
                      "body contact alone cannot transfer the ball"

                  Expect.isFalse
                      (events.Events
                       |> Seq.exists (fun event ->
                           match event.Data with
                           | EventData.Tackle _ -> true
                           | _ -> false))
                      "contact is not automatically a successful tackle") ]
