namespace FootballEngine.Core.Tests.Systems.Players

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Tiredness is paid in seconds of running: the clock decides how much, never how many events the match had.
module FatigueTests =

    let private ctx = TestBuilders.formationCtx ()
    let private movement = ctx.Config.Movement

    let private sctx =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private fatigue =
        Scheduler.systems |> List.filter (fun spec -> spec.Name = "PlayerFatigue")

    let private slot = 5

    /// The world after `seconds` with man 5 running at `speed`, with a pass launched every `passEvery` ticks.
    let private after (seconds: float) (speed: float) (reserve: float) (passEvery: int) =
        let world = TestBuilders.formationWorld ()
        let frame = world.Home.Frame

        world.State <-
            { world.State with
                Flow = MatchFlow.Live
                Clock =
                    { world.State.Clock with
                        Tick = 1<subtick> } }

        frame.Reserve[slot] <- float32 reserve
        frame.Condition[slot] <- 1.0f

        let ticks = int (seconds * float sctx.Clock.SubTicksPerSecond)

        let buffer =
            { Events = ResizeArray()
              Flags = { EventFlags.Bits = 0UL }
              Applied = ResizeArray() }

        let mutable rng = Rng.ofSeed 3UL
        let mutable world = world

        for tick in 1..ticks do
            frame.VelX[slot] <- float32 speed
            frame.VelY[slot] <- 0.0f

            if passEvery > 0 && tick % passEvery = 0 then
                buffer.Events.Add
                    { Tick = world.State.Tick
                      Data = EventData.Possession(ClubSide.Home, world.Home.RosterIds[slot]) }

            let struct (next, stepped, _) =
                let r, w, e = Stepper.step fatigue sctx rng world buffer
                struct (r, w, e)

            rng <- next
            world <- stepped

        struct (float frame.Reserve[slot], float frame.Condition[slot])

    let tests =
        testList
            "Fatigue"
            [ testCase "a sprint spends the reserve metre by metre over critical speed" (fun _ ->
                  let speed = float movement.CriticalSpeed + 2.0
                  let struct (reserve, _) = after 20.0 speed 1.0 0
                  let expected = 1.0 - 2.0 * 20.0 / float movement.ReserveDistance
                  Expect.isLessThan (abs (reserve - expected)) 0.01 "twenty seconds two metres a second over it")

              testCase "standing still for the refill time gives back two thirds of an empty reserve" (fun _ ->
                  let struct (reserve, _) = after (float movement.ReserveRefillSeconds) 0.0 0.0 0
                  Expect.isLessThan (abs (reserve - (1.0 - exp -1.0))) 0.01 "one time constant")

              testCase "how much happens in the match does not tire anybody" (fun _ ->
                  let speed = float movement.CriticalSpeed + 1.0
                  Expect.equal (after 10.0 speed 1.0 3) (after 10.0 speed 1.0 0) "the same run, busy or quiet") ]
