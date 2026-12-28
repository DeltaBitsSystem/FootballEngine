namespace FootballEngine.Core.Tests.Systems.Players

open FootballEngine

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Aerial play on a real match world: a ball is struck into the air and the systems that move it run tick by tick.
/// Players outside a scenario are parked far from the flight, so only the scenario can contest it.
module AerialPlayTests =

    let private baseCtx = TestBuilders.defaultCtx ()

    let private emptyBuffer () : EventBuffer =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    let private zeroSpin: AngularVelocity =
        { Top = 0.0<radianPerSecond>
          Side = 0.0<radianPerSecond>
          Roll = 0.0<radianPerSecond> }

    let private vec (x: float) (y: float) (z: float) : Vec3 =
        { X = x * 1.0<meter>
          Y = y * 1.0<meter>
          Z = z * 1.0<meter> }

    /// A match in live play with every player parked at x = -45 m, out of reach of any scenario.
    let private arena (ctx: MatchContext) : World * SystemContext =
        let world = MatchFactory.create ctx

        world.State <-
            { world.State with
                Flow = MatchFlow.Live }

        for side in MatchWorld.sides do
            let frame = (MatchWorld.team world side).Frame

            for slot in MatchWorld.activeSlots frame do
                frame.PosX[slot] <- -45.0f
                frame.PosY[slot] <- float32 (slot * 2 - 20)
                frame.PosZ[slot] <- 0.0f
                frame.VelX[slot] <- 0.0f
                frame.VelY[slot] <- 0.0f

        world,
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private place (world: World) (side: ClubSide) (slot: int) (x: float) (y: float) =
        let frame = (MatchWorld.team world side).Frame
        frame.PosX[slot] <- float32 x
        frame.PosY[slot] <- float32 y

    /// Strikes the ball from `origin` so that it arrives at `target` (underside height) at `speed`.
    let private strike
        (sctx: SystemContext)
        (world: World)
        (actor: PlayerId)
        (origin: Vec3)
        (target: Vec3)
        (speed: float)
        (kind: StrikeKind)
        (trajectory: TrajectoryIntent)
        =
        let solved =
            BallFlight.solve
                sctx.Ctx.Config.Ball
                (float (SimulationClock.dt sctx.Clock))
                origin
                target
                (speed * 1.0<meterPerSecond>)
                zeroSpin

        let impulse =
            BallPhysics.createImpulse
                actor
                origin
                solved.Velocity
                zeroSpin
                None
                kind
                (SimTick.ofSubTicks world.State.Tick)
                ExecutionContext.OpenPlay

        BallPhysics.applyImpulse world impulse trajectory None

    /// A cross from the Home left wing (slot 7) to `(x, y)` at `height`. Struck at 18 m/s, a cross must stay within the
    /// ~33 m a 18 m/s ball can carry to a height of 2 m, so the wing is placed about 25 m from the target.
    let private cross (world: World) (sctx: SystemContext) (x: float) (y: float) (height: float) =
        let winger = sctx.Ctx.HomeLineup.Profiles[7].Id
        place world ClubSide.Home 7 30.0 -20.0

        strike sctx world winger (vec 30.0 -20.0 0.0) (vec x y height) 18.0 StrikeKind.Cross TrajectoryIntent.Cleared

    /// One live tick in the order the scheduler runs these systems. `aerial` leaves AerialPlay out as a control.
    let private tick
        (sctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        (seed: uint64)
        (aerial: bool)
        (actions: bool)
        =
        world.State <-
            { world.State with
                Tick = world.State.Tick + 1<subtick> }

        let rng = Rng.ofSeed seed

        if aerial then
            AerialPlay.step sctx rng world buffer |> ignore

        if actions then
            Actions.step sctx rng world buffer |> ignore

        BallFootContact.step sctx rng world buffer |> ignore
        KeeperSave.step sctx rng world buffer |> ignore
        ContactDynamics.step sctx rng world buffer |> ignore
        BallOutcome.step sctx rng world buffer |> ignore
        BallPossession.step sctx rng world buffer |> ignore

    let private run
        (sctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        (seed: uint64)
        (aerial: bool)
        (ticks: int)
        =
        for _ in 1..ticks do
            tick sctx world buffer seed aerial false

    let private headsBy (buffer: EventBuffer) (player: PlayerId) =
        buffer.Events
        |> Seq.filter (fun e ->
            match e.Data with
            | EventData.FootContact(p, _, FootTouchKind.Kick StrikeKind.Header, _, _, _) -> p = player
            | _ -> false)
        |> Seq.length

    let private duelWinners (buffer: EventBuffer) : PlayerId list =
        buffer.Events
        |> Seq.choose (fun e ->
            match e.Data with
            | EventData.AerialDuel(winner, _) -> Some winner
            | _ -> None)
        |> List.ofSeq

    let private shotsBy (buffer: EventBuffer) (player: PlayerId) =
        buffer.Events
        |> Seq.filter (fun e ->
            match e.Data with
            | EventData.Shot(shooter, _, _, _, _, _) -> shooter = player
            | _ -> false)
        |> Seq.length

    let private withProfiles (ctx: MatchContext) (side: ClubSide) (edit: int -> PlayerProfile -> PlayerProfile) =
        let lineup =
            if side = ClubSide.Home then
                ctx.HomeLineup
            else
                ctx.AwayLineup

        let lineup =
            { lineup with
                Profiles = lineup.Profiles |> Array.mapi edit }

        if side = ClubSide.Home then
            { ctx with HomeLineup = lineup }
        else
            { ctx with AwayLineup = lineup }

    let private keeperOf (profiles: PlayerProfile[]) =
        profiles |> Array.findIndex (fun p -> p.Role = SlotRole.Goalkeeper)

    let private strikerSlot = 9
    let private defenderSlot = 4

    /// Forty contests at one meeting point. The striker is the header specialist (tall, strong, heads well) and the
    /// defender the weak one when `strikerIsSpecialist`; the two swap roles otherwise.
    let private contestsWith (strikerIsSpecialist: bool) : PlayerId list list =
        let specialist = (90.0f, 90.0f, 90.0f, 1.95f)
        let weak = (10.0f, 10.0f, 10.0f, 1.65f)

        let striking, defending =
            if strikerIsSpecialist then
                specialist, weak
            else
                weak, specialist

        let build (p: PlayerProfile) (heading, jumping, strength, height) =
            { p with
                Heading = heading
                JumpingReach = jumping
                Strength = strength
                Morphology = { p.Morphology with Height = height } }

        let ctx =
            baseCtx
            |> fun c -> withProfiles c ClubSide.Home (fun i p -> if i = strikerSlot then build p striking else p)
            |> fun c -> withProfiles c ClubSide.Away (fun i p -> if i = defenderSlot then build p defending else p)

        [ for seed in 1UL .. 40UL do
              let world, sctx = arena ctx
              let buffer = emptyBuffer ()
              place world ClubSide.Home strikerSlot 40.0 0.0
              place world ClubSide.Away defenderSlot 40.3 -0.3
              cross world sctx 40.15 -0.15 1.5
              run sctx world buffer seed true 220
              yield duelWinners buffer ]

    /// Twenty contests at one meeting point between an average striker and defender, with the aerial foul chance
    /// set; each seed's events.
    let private foulContests (chance: float) : ResizeArray<MatchEvent> list =
        let aerial =
            { baseCtx.Config.Aerial with
                AerialFoulChance = chance
                AerialFoulRecklessShare = 0.0 }

        let ctx =
            { baseCtx with
                Config = { baseCtx.Config with Aerial = aerial } }

        [ for seed in 1UL .. 20UL do
              let world, sctx = arena ctx
              let buffer = emptyBuffer ()
              // Inside HeaderShotRange, so the winner's header is a shot and the flight ends with the one duel.
              place world ClubSide.Home strikerSlot 42.0 0.0
              place world ClubSide.Away defenderSlot 42.3 -0.3
              cross world sctx 42.15 -0.15 1.5
              run sctx world buffer seed true 220
              yield buffer.Events ]

    let aerialPlayTests =
        testList
            "FootballEngine.Core.Tests.Systems.Players.AerialPlayTests"
            [ testCase "a cross met by an unmarked striker eight metres out is headed at goal and shot" (fun _ ->
                  let world, sctx = arena baseCtx
                  let buffer = emptyBuffer ()
                  let striker = baseCtx.HomeLineup.Profiles[strikerSlot].Id
                  place world ClubSide.Home strikerSlot 44.5 0.0
                  cross world sctx 44.5 0.0 2.0
                  run sctx world buffer 1UL true 220

                  Expect.isGreaterThan (headsBy buffer striker) 0 "the striker heads the cross"
                  Expect.isGreaterThan (shotsBy buffer striker) 0 "the header is a shot at goal")

              testCase
                  "a cross met in the box beyond header range is knocked down toward the penalty spot, not shot"
                  (fun _ ->
                      let world, sctx = arena baseCtx
                      let buffer = emptyBuffer ()
                      let striker = baseCtx.HomeLineup.Profiles[strikerSlot].Id
                      let goalLine = float Pitch.HalfLength
                      let meetX = goalLine - float sctx.Ctx.Config.Aerial.HeaderShotRange - 2.0
                      place world ClubSide.Home strikerSlot meetX 0.0
                      cross world sctx meetX 0.0 2.0
                      let mutable headed = false
                      let mutable landed = None

                      for _ in 1..220 do
                          tick sctx world buffer 1UL true false

                          if headsBy buffer striker > 0 then
                              headed <- true

                          let ball = world.State.Ball.Position

                          if headed && landed.IsNone && float ball.Z < 0.2 && float ball.Vz <= 0.0 then
                              landed <- Some(float ball.X, float ball.Y)

                      Expect.isTrue headed "the striker heads the cross"
                      Expect.equal (shotsBy buffer striker) 0 "the header is not a shot"

                      match landed with
                      | Some(x, y) ->
                          let spotX = goalLine - float Pitch.PenaltySpotDistance
                          let off = sqrt ((x - spotX) ** 2.0 + y * y)
                          // Flicked on toward goal it came down about 10 m further on, a shot the keeper never read.
                          Expect.isLessThan off 3.0 $"it comes down near the penalty spot ({x:F1}, {y:F1})"
                      | None -> failtest "the header never came down")

              testCase "without aerial play the same cross is not headed and no shot follows" (fun _ ->
                  let world, sctx = arena baseCtx
                  let buffer = emptyBuffer ()
                  let striker = baseCtx.HomeLineup.Profiles[strikerSlot].Id
                  place world ClubSide.Home strikerSlot 44.5 0.0
                  cross world sctx 44.5 0.0 2.0
                  run sctx world buffer 1UL false 220

                  Expect.equal (headsBy buffer striker) 0 "nobody heads it when aerial play is absent"
                  Expect.equal (shotsBy buffer striker) 0 "and the striker has no shot")

              testCase "a tall, strong header specialist beats a small, weak defender in most of 40 contests" (fun _ ->
                  let attacker = baseCtx.HomeLineup.Profiles[strikerSlot].Id
                  let contests = contestsWith true
                  let contested = contests |> List.filter (fun winners -> not winners.IsEmpty)

                  let attackerWins =
                      contested |> List.filter (fun winners -> winners.Head = attacker) |> List.length

                  Expect.isGreaterThanOrEqual contested.Length 30 "the two players contest the flight in most seeds"

                  Expect.isGreaterThan
                      (float attackerWins / float contested.Length)
                      0.7
                      $"the header specialist wins most contests ({attackerWins} of {contested.Length})")

              testCase "with the attributes reversed the same contest goes to the defender" (fun _ ->
                  let attacker = baseCtx.HomeLineup.Profiles[strikerSlot].Id
                  let defender = baseCtx.AwayLineup.Profiles[defenderSlot].Id
                  let contests = contestsWith false
                  let contested = contests |> List.filter (fun winners -> not winners.IsEmpty)

                  let defenderWins =
                      contested |> List.filter (fun winners -> winners.Head = defender) |> List.length

                  Expect.isGreaterThanOrEqual contested.Length 30 "the two players contest the flight in most seeds"

                  Expect.isGreaterThan
                      (float defenderWins / float contested.Length)
                      0.7
                      $"the defender now wins most contests ({defenderWins} of {contested.Length}, attacker {attacker})")

              testCase "a beaten rival who fouls in an aerial duel is whistled on the winner when they meet" (fun _ ->
                  let contested = ref 0

                  for events in foulContests 1.0 do
                      let duel =
                          events
                          |> Seq.tryPick (fun e ->
                              match e.Data with
                              | EventData.AerialDuel(winner, loser) -> Some(e.Tick, winner, loser)
                              | _ -> None)

                      let fouls =
                          events
                          |> Seq.choose (fun e ->
                              match e.Data with
                              | EventData.Foul(offender, victim, severity, _, _) ->
                                  Some(e.Tick, offender, victim, severity)
                              | _ -> None)
                          |> List.ofSeq

                      match duel with
                      | Some(duelTick, winner, loser) ->
                          contested.Value <- contested.Value + 1

                          match fouls with
                          | [ (foulTick, offender, victim, severity) ] ->
                              Expect.equal offender loser "the beaten rival commits it"
                              Expect.equal victim winner "on the man who won the ball"
                              Expect.equal severity FoulSeverity.Tactical "a push, with no reckless share"
                              // The contest is settled before the players meet; the whistle comes when they do.
                              Expect.isGreaterThan foulTick duelTick "it is whistled at the contact, not the decision"
                          | other -> failtestf "one foul per contested duel, got %A" other
                      | None -> Expect.isEmpty fouls "no duel, no aerial foul"

                  Expect.isGreaterThanOrEqual contested.Value 15 "the two players contest the flight in most seeds")

              testCase "with no aerial foul chance a contested duel is never a foul" (fun _ ->
                  let all = foulContests 0.0

                  let duels =
                      all
                      |> List.filter (
                          Seq.exists (fun e ->
                              match e.Data with
                              | EventData.AerialDuel _ -> true
                              | _ -> false)
                      )

                  Expect.isGreaterThanOrEqual duels.Length 15 "the two players contest the flight in most seeds"

                  for events in all do
                      Expect.isFalse
                          (events
                           |> Seq.exists (fun e ->
                               match e.Data with
                               | EventData.Foul _ -> true
                               | _ -> false))
                          "no foul")

              testCase "a defender who meets a cross in his own box heads it away from his goal" (fun _ ->
                  let world, sctx = arena baseCtx
                  let buffer = emptyBuffer ()
                  let defender = baseCtx.AwayLineup.Profiles[defenderSlot].Id
                  place world ClubSide.Away defenderSlot 47.5 1.0
                  cross world sctx 47.0 0.0 1.9

                  let mutable vx = None

                  for _ in 1..220 do
                      if vx.IsNone then
                          tick sctx world buffer 1UL true false

                          if headsBy buffer defender > 0 then
                              vx <- Some(float world.State.Ball.Position.Vx)

                  Expect.isGreaterThan (headsBy buffer defender) 0 "the defender heads it"

                  match vx with
                  | Some v -> Expect.isLessThan v 0.0 "the header leaves toward the other end, away from his goal"
                  | None -> failtest "no header ball velocity was observed")

              testCase "a keeper inside his box claims a cross against an outfielder in most seeds" (fun _ ->
                  let keeper = keeperOf baseCtx.AwayLineup.Profiles
                  let keeperId = baseCtx.AwayLineup.Profiles[keeper].Id

                  let results =
                      [ for seed in 1UL .. 40UL do
                            let world, sctx = arena baseCtx
                            let buffer = emptyBuffer ()
                            place world ClubSide.Away keeper 50.6 0.0
                            place world ClubSide.Home strikerSlot 49.3 -0.8
                            cross world sctx 49.5 0.0 1.9
                            run sctx world buffer seed true 220
                            yield duelWinners buffer ]

                  let contested = results |> List.filter (fun winners -> not winners.IsEmpty)

                  let keeperWins =
                      contested |> List.filter (fun winners -> winners.Head = keeperId) |> List.length

                  Expect.isGreaterThanOrEqual
                      contested.Length
                      30
                      "the keeper and the outfielder contest the cross in most seeds"

                  Expect.isGreaterThan
                      (float keeperWins / float contested.Length)
                      0.7
                      $"the keeper wins the claim in most contests ({keeperWins} of {contested.Length})")

              testCase "a keeper outside his box never claims with his hands" (fun _ ->
                  let keeper = keeperOf baseCtx.AwayLineup.Profiles
                  let keeperId = baseCtx.AwayLineup.Profiles[keeper].Id
                  let world, sctx = arena baseCtx
                  let buffer = emptyBuffer ()
                  place world ClubSide.Away keeper 28.0 0.0
                  cross world sctx 28.5 0.0 1.9
                  let mutable heldAtAnyTick = false

                  for _ in 1..220 do
                      tick sctx world buffer 1UL true false

                      if world.State.Ball.GKHoldSince.IsSome then
                          heldAtAnyTick <- true

                  Expect.isFalse heldAtAnyTick "the ball is never caught in his hands"

                  let punched =
                      buffer.Events
                      |> Seq.exists (fun e ->
                          match e.Data with
                          | EventData.FootContact(p, _, FootTouchKind.Kick StrikeKind.Clearance, _, _, _) ->
                              p = keeperId
                          | _ -> false)

                  Expect.isFalse punched "and never punched")

              testCase "a man alone in midfield lets a high ball drop and heads it only with a rival on him" (fun _ ->
                  let headed withRival =
                      let world, sctx = arena baseCtx
                      let buffer = emptyBuffer ()
                      place world ClubSide.Away defenderSlot 0.0 0.0

                      if withRival then
                          place world ClubSide.Home strikerSlot 0.6 0.6

                      let kicker = baseCtx.HomeLineup.Profiles[7].Id
                      place world ClubSide.Home 7 -20.0 -15.0

                      strike
                          sctx
                          world
                          kicker
                          (vec -20.0 -15.0 0.0)
                          (vec 0.0 0.0 1.9)
                          18.0
                          StrikeKind.Clearance
                          TrajectoryIntent.Cleared

                      run sctx world buffer 1UL true 220

                      buffer.Events
                      |> Seq.exists (fun e ->
                          match e.Data with
                          | EventData.AerialDuel _ -> true
                          | _ -> false)
                      || headsBy buffer baseCtx.AwayLineup.Profiles[defenderSlot].Id > 0

                  Expect.isFalse (headed false) "nothing hurries him, so he takes it down"
                  Expect.isTrue (headed true) "with a rival there it is won in the air")

              testCase "a ball passing at 0.3 m is received by foot and not headed" (fun _ ->
                  let world, sctx = arena baseCtx
                  let buffer = emptyBuffer ()
                  let striker = baseCtx.HomeLineup.Profiles[strikerSlot].Id
                  let frame = (MatchWorld.team world ClubSide.Home).Frame
                  place world ClubSide.Home strikerSlot 40.0 0.0
                  frame.SteerIntent.Kind[strikerSlot] <- IntentCode.Recover
                  let passer = baseCtx.HomeLineup.Profiles[7].Id
                  place world ClubSide.Home 7 30.0 0.0

                  let impulse =
                      BallPhysics.createImpulse
                          passer
                          (vec 30.0 0.0 0.3)
                          { X = 12.0<meterPerSecond>
                            Y = 0.0<meterPerSecond>
                            Z = 0.0<meterPerSecond> }
                          zeroSpin
                          None
                          StrikeKind.Pass
                          (SimTick.ofSubTicks world.State.Tick)
                          ExecutionContext.OpenPlay

                  BallPhysics.applyImpulse world impulse TrajectoryIntent.Cleared None

                  let mutable trapped = false
                  let mutable claimed = false

                  for _ in 1..120 do
                      tick sctx world buffer 1UL true true

                      match frame.ContactActions[strikerSlot] with
                      | ValueSome action when action.Kind = ContactActionKind.ContactTrap -> trapped <- true
                      | _ -> ()

                      if world.AerialClaim.IsSome then
                          claimed <- true

                  Expect.equal (headsBy buffer striker) 0 "no header at head height"
                  Expect.isFalse claimed "AerialPlay makes no claim on a ball at the boot"
                  Expect.isTrue trapped "the striker arms a foot reception")

              testCase "a header at a ball above standing head height leaves the ground before the contact" (fun _ ->
                  let world, sctx = arena baseCtx
                  let buffer = emptyBuffer ()
                  let striker = baseCtx.HomeLineup.Profiles[strikerSlot].Id
                  let frame = (MatchWorld.team world ClubSide.Home).Frame
                  place world ClubSide.Home strikerSlot 44.5 0.0
                  // A short, high lob: at 12 m/s the ball is still above his standing head where he meets it.
                  let winger = sctx.Ctx.HomeLineup.Profiles[7].Id
                  place world ClubSide.Home 7 38.0 -6.0

                  strike
                      sctx
                      world
                      winger
                      (vec 38.0 -6.0 0.0)
                      (vec 44.5 0.0 2.2)
                      12.0
                      StrikeKind.Cross
                      TrajectoryIntent.Cleared

                  let mutable jumpedBeforeHeader = false
                  let mutable headed = false

                  for _ in 1..220 do
                      if not headed then
                          let before = frame.JumpSequence[strikerSlot]
                          tick sctx world buffer 1UL true false

                          if frame.JumpSequence[strikerSlot] > before then
                              jumpedBeforeHeader <- true

                          if headsBy buffer striker > 0 then
                              headed <- true

                  Expect.isTrue headed "the striker heads the ball"
                  Expect.isTrue jumpedBeforeHeader "he leaves the ground before he meets it") ]
