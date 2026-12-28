namespace FootballEngine.Core.Tests.Systems.Players

open Expecto
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// The body and duel laws a defender's job rests on: a body runs fastest the way it faces, and a challenge on a
/// carrier ends in an event that says who won it.
module DuelPhysicsTests =
    let private ctx = TestBuilders.formationCtx ()

    let private system =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private buffer () : EventBuffer =
        { Events = ResizeArray()
          Applied = ResizeArray()
          Flags = { Bits = 0UL } }

    /// Everyone parked far apart, the ball live and free on the far wing, so only the bodies a test places interact.
    let private quietWorld () =
        let world = MatchFactory.create ctx

        for side in [ ClubSide.Home; ClubSide.Away ] do
            let team = MatchWorld.team world side

            for slot in MatchWorld.activeSlots team.Frame do
                team.Frame.PosX[slot] <- if side = ClubSide.Home then -40.0f else 40.0f
                team.Frame.PosY[slot] <- -30.0f + float32 slot * 5.0f
                team.Frame.VelX[slot] <- 0.0f
                team.Frame.VelY[slot] <- 0.0f
                team.Frame.TargetVelX[slot] <- 0.0f
                team.Frame.TargetVelY[slot] <- 0.0f

        world.State <-
            { world.State with
                Flow = MatchFlow.Live
                Ball =
                    { TestBuilders.emptyBall with
                        Control = BallControl.Free
                        Position =
                            { TestBuilders.emptyBall.Position with
                                X = 0.0<meter>
                                Y = 33.0<meter> } } }

        world

    /// Top speed a body reaches when asked to run at sprint pace toward -X for two seconds while facing `facing`.
    let private speedFacing (facing: float32) =
        let world = quietWorld ()
        let frame = world.Home.Frame
        frame.PosX[5] <- 0.0f
        frame.PosY[5] <- 0.0f
        frame.BodyFacing[5] <- facing
        let mutable fastest = 0.0
        let mutable rng = Rng.ofSeed 7UL

        for _ in 1..80 do
            frame.TargetFacing[5] <- facing
            frame.TargetVelX[5] <- -float32 ctx.Config.Movement.SprintSpeed
            frame.TargetVelY[5] <- 0.0f
            rng <- ContactDynamics.step system rng world (buffer ())

            world.State <-
                { world.State with
                    Tick = world.State.Tick + 1<subtick> }

            fastest <- max fastest (abs (float frame.VelX[5]))

        fastest

    /// A carrier at the origin with the ball at his boot, and a defender in front of him already committing a standing
    /// tackle at it.
    let private challengeWorld (defenderX: float32) =
        let world = quietWorld ()
        let carrierFrame = world.Home.Frame
        let carrier = world.Home.RosterIds[5]
        carrierFrame.PosX[5] <- 0.0f
        carrierFrame.PosY[5] <- 0.0f
        carrierFrame.BodyFacing[5] <- 0.0f
        carrierFrame.TargetFacing[5] <- 0.0f

        let defenders = world.Away.Frame
        defenders.PosX[5] <- defenderX
        defenders.PosY[5] <- 0.0f
        defenders.BodyFacing[5] <- float32 System.Math.PI
        defenders.TargetFacing[5] <- float32 System.Math.PI

        world.State <-
            { world.State with
                Ball =
                    { TestBuilders.emptyBall with
                        Control = BallControl.Controlled(ClubSide.Home, carrier)
                        Position =
                            { TestBuilders.emptyBall.Position with
                                X = 0.45<meter>
                                Y = 0.0<meter> } } }

        let prepared =
            ContactActionPlanner.prepare
                system
                world
                ClubSide.Away
                5
                ContactActionKind.ContactStandingTackle
                (ValueSome carrier)

        Expect.isTrue prepared.IsSome "a defender with the ball at his boot can prepare a standing tackle"
        world, carrier, world.Away.RosterIds[5]

    /// Steps contact physics until the challenge is over and returns every event it emitted.
    let private playOut (world: World) =
        let events = buffer ()
        let mutable rng = Rng.ofSeed 11UL

        for _ in 1..40 do
            rng <- ContactDynamics.step system rng world events

            world.State <-
                { world.State with
                    Tick = world.State.Tick + 1<subtick> }

        events.Events |> Seq.map _.Data |> List.ofSeq

    let tests =
        testList
            "DuelPhysics"
            [ testCase "a body backpedals and shuffles slower than it runs forward" (fun _ ->
                  let movement = ctx.Config.Movement
                  let forward = speedFacing (float32 System.Math.PI)
                  let backward = speedFacing 0.0f
                  let sideways = speedFacing (float32 (System.Math.PI / 2.0))

                  Expect.isGreaterThan
                      forward
                      (float movement.SidestepSpeed + 1.0)
                      "facing his run a player reaches sprint pace"

                  Expect.isLessThanOrEqual
                      backward
                      (float movement.BackpedalSpeed + 0.05)
                      "backward he is held to a backpedal"

                  Expect.isGreaterThan backward (float movement.BackpedalSpeed - 0.5) "but he does backpedal"

                  Expect.isLessThanOrEqual
                      sideways
                      (float movement.SidestepSpeed + 0.05)
                      "square to his body he is held to a shuffle")

              testCase "a challenge that takes the ball from the carrier is a tackle he lost" (fun _ ->
                  let world, carrier, defender = challengeWorld 1.05f
                  let events = playOut world

                  Expect.contains events (EventData.Tackle(defender, carrier)) "the defender is credited the tackle"

                  Expect.exists
                      events
                      (function
                      | EventData.Dribble(player, false, _, _) -> player = carrier
                      | _ -> false)
                      "the carrier is debited the duel"

                  Expect.isFalse
                      (events
                       |> List.exists (function
                           | EventData.Dribble(_, true, _, _) -> true
                           | _ -> false))
                      "a duel has one outcome")

              testCase "a challenge whose boot finds nothing is a dribble the carrier won" (fun _ ->
                  // The defender commits from beyond his reach, so the leg comes back empty.
                  let world, carrier, _ = challengeWorld 2.2f
                  let events = playOut world

                  Expect.exists
                      events
                      (function
                      | EventData.Dribble(player, true, _, _) -> player = carrier
                      | _ -> false)
                      "the carrier is credited the duel"

                  Expect.isFalse
                      (events
                       |> List.exists (function
                           | EventData.Tackle _ -> true
                           | _ -> false))
                      "nobody won a ball nobody touched")

              testCase "an empty challenge on a ball that has left the carrier credits no dribble" (fun _ ->
                  let world, _, _ = challengeWorld 2.2f

                  world.State <-
                      { world.State with
                          Ball =
                              { world.State.Ball with
                                  Control = BallControl.Free } }

                  let events = playOut world

                  Expect.isFalse
                      (events
                       |> List.exists (function
                           | EventData.Dribble _ -> true
                           | _ -> false))
                      "a loose ball is nobody's duel") ]
