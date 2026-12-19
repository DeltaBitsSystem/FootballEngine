namespace FootballEngine.Core.Tests.Systems.Players

open Expecto
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module AgencyTests =

    let private ctx = TestBuilders.formationCtx ()
    let private agency = ctx.Config.Agency
    let private clock = SimulationClock.defaultClock
    let private perSecond = clock.SubTicksPerSecond

    let private systemContext = { Ctx = ctx; Clock = clock }

    let private buffer (flags: EventFlags) =
        { Events = ResizeArray()
          Flags = flags
          Applied = ResizeArray() }

    let private quiet = { EventFlags.Bits = 0UL }

    let private advance (world: World) =
        world.State <-
            { world.State with
                Tick = world.State.Tick + 1<subtick> }

    let private latch (world: World) (flags: EventFlags) =
        CognitionLatch.step systemContext (Rng.ofSeed 0UL) world (buffer flags)
        |> ignore

    let private stepContact (world: World) =
        ContactDynamics.step systemContext (Rng.ofSeed 1UL) world (buffer quiet)
        |> ignore

    let private planEveryone (world: World) (x: float32) =
        for side in MatchWorld.sides do
            let frame = (MatchWorld.team world side).Frame

            for slot in MatchWorld.activeSlots frame do
                frame.Intent.Kind.[slot] <- IntentCode.HoldPosition
                frame.Intent.TargetX.[slot] <- x
                frame.Intent.TargetY.[slot] <- float32 slot
                frame.Intent.Phase.[slot] <- IntentPhase.Executing
                frame.Intent.CommittedUntil.[slot] <- world.State.Tick + 400<subtick>

    /// Ticks after `start` at which each active outfielder's body first follows the new plan (x), -1 if never.
    let private adoption (world: World) (x: float32) (start: int<subtick>) (ticks: int) (salientFirst: bool) =
        let result = System.Collections.Generic.Dictionary<struct (ClubSide * int), int>()

        for t in 0 .. ticks - 1 do
            latch
                world
                (if salientFirst && t = 0 then
                     CognitionLatch.salientEvents
                 else
                     quiet)

            for side in MatchWorld.sides do
                let frame = (MatchWorld.team world side).Frame

                for slot in MatchWorld.activeSlots frame do
                    if
                        frame.SlotRoles.[slot] <> SlotRole.Goalkeeper
                        && not (result.ContainsKey(struct (side, slot)))
                        && frame.SteerIntent.TargetX.[slot] = x
                    then
                        result[struct (side, slot)] <- int (world.State.Tick - start)

            advance world

        result

    /// A live world whose bodies have taken their first plan, with one home player close to the ball and looking at
    /// it, and one away player far from it with his back to it.
    let private waveWorld () =
        let world = TestBuilders.formationWorld ()

        world.State <-
            { world.State with
                Flow = MatchFlow.Live }

        world.State <-
            { world.State with
                Ball =
                    { world.State.Ball with
                        Position =
                            { world.State.Ball.Position with
                                X = 0.0<meter>
                                Y = 0.0<meter> } } }

        let near = 5
        let far = 9
        world.Home.Frame.PosX.[near] <- 3.0f
        world.Home.Frame.PosY.[near] <- 0.0f
        world.Home.Frame.BodyFacing.[near] <- float32 System.Math.PI
        world.Away.Frame.PosX.[far] <- 48.0f
        world.Away.Frame.PosY.[far] <- 28.0f
        world.Away.Frame.BodyFacing.[far] <- 0.4f
        planEveryone world 0.0f
        latch world quiet
        advance world
        world, near, far

    let private session (seed: uint64) =
        let defaults = TestBuilders.defaultCtx ()

        let input =
            { MatchId = seed
              Context = defaults
              Seed = seed
              EffectiveConfig =
                match EffectiveConfig.fromBalance defaults.Config with
                | Ok config -> config
                | Error error -> failwithf "%A" error
              EngineVersion = "tests" }

        match MatchSession.create Scheduler.systems input MatchRunMode.Fast with
        | Ok session -> session
        | Error error -> failwithf "%A" error

    let private run (session: MatchSession) (ticks: int) =
        match MatchSession.advanceTo (session.World.State.Tick + ticks * 1<subtick>) session with
        | Ok _ -> ()
        | Error error -> failwithf "%A" error

    /// A lone player in open space, the rest of the pitch far from him and the ball.
    let private runner (vx: float32) (vy: float32) (targetX: float32) (targetY: float32) =
        let world = TestBuilders.formationWorld ()

        world.State <-
            { world.State with
                Flow = MatchFlow.Live }

        let slot = 5

        for side in MatchWorld.sides do
            let frame = (MatchWorld.team world side).Frame

            for other in MatchWorld.activeSlots frame do
                if side <> ClubSide.Home || other <> slot then
                    frame.PosX.[other] <- float32 (-50 + other)
                    frame.PosY.[other] <- if side = ClubSide.Home then 30.0f else -30.0f
                    frame.VelX.[other] <- 0.0f
                    frame.VelY.[other] <- 0.0f
                    frame.TargetVelX.[other] <- 0.0f
                    frame.TargetVelY.[other] <- 0.0f

        let frame = world.Home.Frame
        frame.PosX.[slot] <- 0.0f
        frame.PosY.[slot] <- 0.0f
        frame.VelX.[slot] <- vx
        frame.VelY.[slot] <- vy
        frame.BodyFacing.[slot] <- float32 (atan2 (float vy) (float vx))
        frame.TargetVelX.[slot] <- targetX
        frame.TargetVelY.[slot] <- targetY
        frame.TargetFacing.[slot] <- frame.BodyFacing.[slot]

        world.State <-
            { world.State with
                Ball =
                    { world.State.Ball with
                        Position =
                            { world.State.Ball.Position with
                                X = 40.0<meter>
                                Y = -25.0<meter> } } }

        world, slot

    let tests =
        testList
            "FootballEngine.Core.Systems.Players.Agency"
            [ testCase "after a change of possession the pitch reacts in a wave, not as one block" (fun _ ->
                  let world, near, far = waveWorld ()
                  let start = world.State.Tick
                  planEveryone world 30.0f
                  let adopted = adoption world 30.0f start (2 * perSecond) true

                  let seconds side slot =
                      float adopted[struct (side, slot)] / float perSecond

                  Expect.isLessThanOrEqual
                      (seconds ClubSide.Home near)
                      0.25
                      "the man beside the ball, facing it, reacts first"

                  Expect.isGreaterThanOrEqual
                      (seconds ClubSide.Away far)
                      0.5
                      "the man far away with his back to it reacts late"

                  Expect.isLessThanOrEqual
                      (seconds ClubSide.Away far)
                      (float agency.ReactionMax + 0.25)
                      "but he does react"

                  Expect.equal adopted.Count 20 "every outfielder takes in the change"

                  let groups = adopted.Values |> Seq.countBy id |> Seq.map snd |> Seq.toArray
                  Expect.isGreaterThanOrEqual groups.Length 8 "the reactions spread over many moments"
                  Expect.isLessThanOrEqual (Array.max groups) 5 "no large group reacts on the same tick")

              testCase "a man still reacting keeps running the plan he had" (fun _ ->
                  let world, _, far = waveWorld ()
                  planEveryone world 30.0f
                  latch world CognitionLatch.salientEvents
                  advance world
                  latch world quiet

                  Expect.equal world.Away.Frame.SteerIntent.TargetX.[far] 0.0f "his body still follows the old plan"
                  Expect.equal world.Away.Frame.Intent.TargetX.[far] 30.0f "though his team has already moved on")

              testCase "between events a team takes in the play man by man, never all on one tick" (fun _ ->
                  let world, _, _ = waveWorld ()
                  let start = world.State.Tick
                  planEveryone world 12.0f
                  let adopted = adoption world 12.0f start perSecond false

                  Expect.equal adopted.Count 20 "every outfielder takes in the change within a second"
                  let groups = adopted.Values |> Seq.countBy id |> Seq.map snd |> Seq.toArray
                  Expect.isLessThanOrEqual (Array.max groups) 8 "no team-wide refresh on one tick"

                  Expect.isLessThanOrEqual
                      (adopted.Values |> Seq.max)
                      (int agency.AttentionPeriodPoor)
                      "each looks within his own period")

              testCase "a cut back across the run at sprint plants the body on the wrong foot" (fun _ ->
                  let world, slot = runner 7.0f 0.0f -7.0f 0.0f
                  let frame = world.Home.Frame

                  for _ in 1 .. perSecond / 5 do
                      stepContact world
                      advance world

                  Expect.isGreaterThan frame.VelX.[slot] 3.0f "after 0.2 s he is still carried forward"
                  Expect.isGreaterThan frame.MotorCommitUntil.[slot] 0<subtick> "the cut planted him"

                  let world2, slot2 = runner 7.0f 0.0f 0.0f 0.0f
                  let frame2 = world2.Home.Frame

                  for _ in 1 .. perSecond / 5 do
                      stepContact world2
                      advance world2

                  Expect.isLessThan
                      frame2.VelX.[slot2]
                      frame.VelX.[slot]
                      "a stop he chose sheds pace faster than a wrong foot")

              testCase "a sharp turn at pace bends into an arc instead of a corner" (fun _ ->
                  let world, slot = runner 7.0f 0.0f 0.0f 7.0f
                  let frame = world.Home.Frame
                  let steps = perSecond / 5

                  for _ in 1..steps do
                      stepContact world
                      advance world

                  let heading = atan2 (float frame.VelY.[slot]) (float frame.VelX.[slot])
                  Expect.isLessThan heading (System.Math.PI / 4.0) "after 0.2 s he has turned less than half way"

                  Expect.isLessThanOrEqual
                      (float frame.VelY.[slot])
                      (Locomotion.grip ctx.Config.Movement (MatchEnvironment.grip ctx.Environment)
                       * float steps
                       / float perSecond
                       + 0.05)
                      "the turn is bounded by his grip"

                  Expect.isGreaterThan frame.PosY.[slot] 0.0f "but he is already bending toward it")

              testCase "a slow man steps any way at once, with no plant" (fun _ ->
                  let world, slot = runner 1.0f 0.0f -1.0f 0.0f
                  let frame = world.Home.Frame

                  for _ in 1 .. perSecond / 2 do
                      stepContact world
                      advance world

                  Expect.isLessThan frame.VelX.[slot] 0.0f "he has turned back"
                  Expect.equal frame.MotorCommitUntil.[slot] 0<subtick> "a walking pace plants nobody")

              testCase "a strike commits the body to its follow-through" (fun _ ->
                  let world, slot = runner 0.0f 0.0f 7.0f 0.0f
                  let frame = world.Home.Frame
                  let id = world.Home.RosterIds.[slot]

                  let kick =
                      { Tick = world.State.Tick
                        Data =
                          EventData.FootContact(
                              id,
                              ContactFoot.Right,
                              FootTouchKind.Kick StrikeKind.Pass,
                              0.0<meter>,
                              0.0<meter>,
                              0.1<meter>
                          ) }

                  EventApply.applyBuffered ctx world (buffer quiet) kick |> ignore

                  Expect.isGreaterThan frame.MotorCommitUntil.[slot] world.State.Tick "the strike opens a window"

                  stepContact world
                  let committed = frame.VelX.[slot]
                  let world2, slot2 = runner 0.0f 0.0f 7.0f 0.0f
                  stepContact world2

                  Expect.floatClose
                      Accuracy.low
                      (float committed)
                      (float world2.Home.Frame.VelX.[slot2] * agency.KickCommitScale)
                      "inside it he accelerates at the committed share")

              testCase "a reading of a moving ball is off by a bounded error that fades as he closes in" (fun _ ->
                  let profile = MatchWorld.profileOf ctx ClubSide.Home 5

                  let errorAt distance =
                      let struct (x, y) =
                          Agency.perceivedMeet agency profile 0.0 0.0 0.6 0.5 18.0 77UL distance 0.0

                      sqrt ((x - distance) ** 2.0 + y ** 2.0)

                  let far = errorAt 30.0
                  let close = errorAt 3.0
                  Expect.isGreaterThan far 0.0 "he does not read the exact point"
                  Expect.isLessThanOrEqual far (float agency.EstimateMaxError) "the error is bounded"
                  Expect.isLessThan close far "it shrinks as he closes in"
                  Expect.equal (errorAt 30.0) far "the same moment reads the same way"

                  let struct (x1, _) =
                      Agency.perceivedMeet agency profile 0.0 0.0 0.6 0.5 18.0 77UL 20.0 0.0

                  let struct (x2, _) =
                      Agency.perceivedMeet agency profile 0.0 0.0 0.6 0.5 18.0 78UL 20.0 0.0

                  Expect.notEqual x1 x2 "a new flight is read afresh")

              testCase "the same seed moves every body the same way" (fun _ ->
                  let a = session 11UL
                  let b = session 11UL
                  run a (90 * perSecond)
                  run b (90 * perSecond)

                  for side in MatchWorld.sides do
                      let fa = (MatchWorld.team a.World side).Frame
                      let fb = (MatchWorld.team b.World side).Frame
                      Expect.sequenceEqual fa.PosX fb.PosX $"{side} x"
                      Expect.sequenceEqual fa.PosY fb.PosY $"{side} y"
                      Expect.sequenceEqual fa.ReactAt fb.ReactAt $"{side} reactions"
                      Expect.sequenceEqual fa.MotorCommitUntil fb.MotorCommitUntil $"{side} commitments"

                      Expect.isTrue
                          (Array.forall System.Single.IsFinite fa.PosX
                           && Array.forall System.Single.IsFinite fa.VelX
                           && Array.forall System.Single.IsFinite fa.VelY)
                          $"{side} bodies stay finite")

              testCase "the latch allocates nothing per tick" (fun _ ->
                  let world, _, _ = waveWorld ()

                  for i in 1..200 do
                      latch world (if i % 10 = 0 then CognitionLatch.salientEvents else quiet)
                      advance world

                  let before = System.GC.GetAllocatedBytesForCurrentThread()

                  for i in 1..2000 do
                      CognitionLatch.latchAll
                          ctx
                          perSecond
                          world
                          (if i % 10 = 0 then CognitionLatch.salientEvents else quiet)

                  Expect.equal (System.GC.GetAllocatedBytesForCurrentThread() - before) 0L "no allocation") ]
