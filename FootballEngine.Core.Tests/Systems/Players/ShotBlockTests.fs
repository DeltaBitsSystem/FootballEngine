namespace FootballEngine.Core.Tests.Systems.Players

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module ShotBlockTests =

    let private ctx = TestBuilders.defaultCtx ()

    let private buffer () =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    type private Outcome = { Lunged: bool; Touched: bool }

    /// A home striker drives a ground shot from 22 m at the away goal. One player of `blockerSide` stands 7 m down
    /// the lane, `offLane` metres to its side; everyone else, keeper included, is far away. ShotBlock and
    /// ContactDynamics run as in a match for one second.
    let private shootPast (config: BalanceConfig) (blockerSide: ClubSide) (offLane: float) =
        let ctx = { ctx with Config = config }

        let sctx =
            { Ctx = ctx
              Clock = SimulationClock.defaultClock }

        let world = MatchFactory.create ctx

        world.State <-
            { world.State with
                Flow = MatchFlow.Live }

        let goalX = float (MatchMath.ownGoalX ClubSide.Away)
        let toward = float (sign goalX)
        let originX = goalX - 22.0 * toward

        for team in [ world.Home; world.Away ] do
            for slot in MatchWorld.activeSlots team.Frame do
                team.Frame.PosX[slot] <- float32 (-goalX * 0.5)
                team.Frame.PosY[slot] <- float32 (20 + slot)

        let blockerTeam = MatchWorld.team world blockerSide
        let blocker = 4
        blockerTeam.Frame.PosX[blocker] <- float32 (originX + 7.0 * toward)
        blockerTeam.Frame.PosY[blocker] <- float32 offLane
        let blockerId = blockerTeam.RosterIds[blocker]

        let shooter = ctx.HomeLineup.Profiles[9].Id
        let speed = 24.0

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
                { X = toward * speed * 1.0<meterPerSecond>
                  Y = 0.0<meterPerSecond>
                  Z = 0.0<meterPerSecond> }
                { Top = 0.0<radianPerSecond>
                  Side = 0.0<radianPerSecond>
                  Roll = 0.0<radianPerSecond> }
                (Some
                    { X = goalX * 1.0<meter>
                      Y = 0.0<meter> })
                StrikeKind.Shot
                (SimTick.ofSubTicks world.State.Tick)
                ExecutionContext.OpenPlay

        BallPhysics.applyImpulse
            world
            impulse
            (TrajectoryIntent.Struck(shooter, speed * 1.0<meterPerSecond>, Vec2.create 0.0<meter> 0.0<meter>, 0.1))
            None

        let mutable lunged, touched = false, false

        for _ in 1..40 do
            world.State <-
                { world.State with
                    Tick = world.State.Tick + 1<subtick> }

            let events = buffer ()
            ShotBlock.step sctx (Rng.ofSeed 3UL) world events |> ignore
            ContactDynamics.step sctx (Rng.ofSeed 3UL) world events |> ignore

            for event in events.Events do
                match event.Data with
                | EventData.BlockLunge(player, _, _, _, _) when player = blockerId -> lunged <- true
                | EventData.PhysicalContact record when record.BallTouched && record.Actor = blockerId ->
                    touched <- true
                | _ -> ()

        { Lunged = lunged; Touched = touched }

    let private noReach =
        let d = BalanceConfig.defaultConfig

        { d with
            ContactAction =
                { d.ContactAction with
                    BlockReach = 0.0<meter> } }

    let shotBlockTests =
        testList
            "ShotBlock"
            [ test "a defender beside the lane of a low shot throws a leg at it and gets a touch on the ball" {
                  let outcome = shootPast BalanceConfig.defaultConfig ClubSide.Away 0.6
                  Expect.isTrue outcome.Lunged "he lunges at a ball passing within his reach"
                  Expect.isTrue outcome.Touched "the boot he threw meets the ball"
              }

              test "without a lunge the same defender lets the shot past him" {
                  let outcome = shootPast noReach ClubSide.Away 0.6
                  Expect.isFalse outcome.Lunged "no reach, no lunge"
                  Expect.isFalse outcome.Touched "standing 0.6 m off the lane his body never meets a ground shot"
              }

              test "a team-mate of the shooter never lunges at his shot" {
                  let outcome = shootPast BalanceConfig.defaultConfig ClubSide.Home 0.6
                  Expect.isFalse outcome.Lunged "only the defending side blocks"
              }

              test "a defender well wide of the lane does not lunge" {
                  let outcome = shootPast BalanceConfig.defaultConfig ClubSide.Away 2.0
                  Expect.isFalse outcome.Lunged "two metres off the lane is beyond a leg's reach"
              } ]
