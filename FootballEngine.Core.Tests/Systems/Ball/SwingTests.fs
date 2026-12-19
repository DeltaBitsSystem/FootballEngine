namespace FootballEngine.Core.Tests.Systems.Ball

open System
open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module SwingTests =

    let private ctx = TestBuilders.defaultCtx ()
    let private cfg = ctx.Config.Swing
    let private ball = ctx.Config.Ball

    let private rest: Swing.Incoming =
        { BallVelocity = Swing.zero
          BallSpin = Swing.zero }

    let private angleBetween (a: Swing.Vector) (b: Swing.Vector) =
        let dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z

        acos (max -1.0 (min 1.0 (dot / (Swing.length a * Swing.length b)))) * 180.0
        / Math.PI

    /// Wanted ball, as the decisions ask for it: a rolling pass, a lofted cross and a driven shot.
    let private wanted =
        [ "ground pass",
          Swing.Surface.Inside,
          Swing.vector 15.0 0.0 0.0,
          Swing.vector 0.0 (15.0 / float ball.Radius * ball.PassRollingSpinRatio) 0.0
          "cross", Swing.Surface.Instep, Swing.vector 19.0 3.0 11.0, Swing.vector 0.0 -0.4 6.0
          "shot", Swing.Surface.Instep, Swing.vector 27.0 -3.0 2.5, Swing.vector 0.0 0.0 8.0 ]

    let private roundTrip surface velocity spin =
        let swing = Swing.solve cfg ball surface rest velocity spin
        Swing.contact cfg ball surface swing.Foot swing.Contact rest

    let private kicker (strength: float32) =
        let profiles = Array.copy ctx.HomeLineup.Profiles

        profiles[5] <-
            { profiles[5] with
                Strength = strength
                Passing = 50.0f
                Finishing = 50.0f
                Composure = 50.0f }

        let c =
            { ctx with
                HomeLineup =
                    { ctx.HomeLineup with
                        Profiles = profiles } }

        let world = TestBuilders.minimalWorld ()

        for side in [ ClubSide.Home; ClubSide.Away ] do
            let frame = (MatchWorld.team world side).Frame

            for slot in MatchWorld.activeSlots frame do
                frame.PosX[slot] <- if side = ClubSide.Home then -40.0f else 40.0f
                frame.PosY[slot] <- float32 slot * 3.0f - 15.0f

        world.Home.Frame.PosX[5] <- 0.0f
        world.Home.Frame.PosY[5] <- 0.0f
        c, world

    let private shot (speed: float) =
        BallPhysics.createImpulse
            ctx.HomeLineup.Profiles.[5].Id
            { X = 0.0<meter>
              Y = 0.0<meter>
              Z = 0.0<meter> }
            { X = speed * 1.0<meterPerSecond>
              Y = 0.0<meterPerSecond>
              Z = 0.5<meterPerSecond> }
            { Top = 0.0<radianPerSecond>
              Side = 0.0<radianPerSecond>
              Roll = 0.0<radianPerSecond> }
            None
            StrikeKind.Shot
            (SimTick.ofSubTicks 0<subtick>)
            ExecutionContext.OpenPlay

    let private strike (c: MatchContext) world impulse seed =
        let struct (leaves, point, _) =
            StrikeTechnique.strike
                c
                world
                ClubSide.Home
                5
                ContactFoot.Right
                StrikeSurface.Instep
                impulse
                (Rng.ofSeed seed)

        leaves, point

    let private speedOf (impulse: BallImpulse) =
        sqrt (
            float impulse.LinearVelocity.X ** 2.0
            + float impulse.LinearVelocity.Y ** 2.0
            + float impulse.LinearVelocity.Z ** 2.0
        )

    let swingTests =
        testList
            "FootballEngine.Core.Systems.Ball.SwingTests"
            [ testCase "the inverse and the forward model agree on passes, crosses and shots" (fun _ ->
                  for name, surface, velocity, spin in wanted do
                      let out = roundTrip surface velocity spin

                      Expect.isLessThan
                          (abs (Swing.length out.Velocity / Swing.length velocity - 1.0))
                          0.01
                          $"{name}: speed within 1 %%"

                      Expect.isLessThan
                          (angleBetween out.Velocity velocity)
                          0.5
                          $"{name}: direction within 0.5 degrees")

              testCase "a contact off the centre line curves the ball and gives it side spin" (fun _ ->
                  let swing =
                      Swing.solve cfg ball Swing.Surface.Instep rest (Swing.vector 25.0 0.0 0.0) Swing.zero

                  let centred =
                      Swing.contact cfg ball Swing.Surface.Instep swing.Foot swing.Contact rest

                  let offset millimetres =
                      let moved =
                          Swing.vector swing.Contact.X (swing.Contact.Y + millimetres / 1000.0) swing.Contact.Z

                      let k = float ball.Radius / Swing.length moved

                      Swing.contact
                          cfg
                          ball
                          Swing.Surface.Instep
                          swing.Foot
                          (Swing.vector (moved.X * k) (moved.Y * k) (moved.Z * k))
                          rest

                  let near, far = offset 5.0, offset 15.0
                  Expect.isLessThan (abs centred.Velocity.Y) 0.05 "a centred strike goes straight"
                  Expect.isLessThan near.Velocity.Y -0.1 "contact on the +y side sends the ball toward -y"
                  Expect.isLessThan far.Velocity.Y near.Velocity.Y "a larger offset turns it further"
                  Expect.isLessThan (abs centred.Spin.Z) 0.5 "a centred strike has no side spin"
                  Expect.isLessThan near.Spin.Z -1.0 "the off-centre impulse turns the ball about the vertical"
                  Expect.isLessThan far.Spin.Z near.Spin.Z "more offset, more spin")

              testCase "a weak player cannot strike a 33 m/s shot, and a strong one strikes harder" (fun _ ->
                  let weakCtx, weakWorld = kicker 30.0f
                  let strongCtx, strongWorld = kicker 90.0f
                  let weak, _ = strike weakCtx weakWorld (shot 33.0) 1UL
                  let strong, _ = strike strongCtx strongWorld (shot 33.0) 1UL
                  Expect.isLessThan (speedOf weak) 30.0 "the ball comes out slower than asked"
                  Expect.isGreaterThan (speedOf strong) (speedOf weak + 2.0) "strength shows in the ball")

              testCase "the same seed gives the same strike and another seed another" (fun _ ->
                  let c, world = kicker 60.0f
                  let first, firstPoint = strike c world (shot 26.0) 5UL
                  let again, againPoint = strike c world (shot 26.0) 5UL
                  let other, _ = strike c world (shot 26.0) 6UL
                  Expect.equal first again "same seed, same ball"
                  Expect.equal firstPoint againPoint "same seed, same contact point"
                  Expect.notEqual first other "another seed, another ball")

              testCase "contact and solve allocate nothing" (fun _ ->
                  let swing =
                      Swing.solve cfg ball Swing.Surface.Instep rest (Swing.vector 25.0 0.0 0.0) Swing.zero

                  let mutable sink = 0.0

                  for _ in 1..100 do
                      let out = Swing.contact cfg ball Swing.Surface.Instep swing.Foot swing.Contact rest
                      sink <- sink + out.Velocity.X

                  let wantedVelocity = Swing.vector 25.0 1.0 0.5
                  let before = GC.GetAllocatedBytesForCurrentThread()

                  for _ in 1..10000 do
                      let solved =
                          Swing.solve cfg ball Swing.Surface.Instep rest wantedVelocity Swing.zero

                      let out =
                          Swing.contact cfg ball Swing.Surface.Instep solved.Foot solved.Contact rest

                      sink <- sink + out.Velocity.X

                  let after = GC.GetAllocatedBytesForCurrentThread()
                  Expect.isTrue (sink > 0.0) "the loop ran"
                  Expect.equal (after - before) 0L "no allocation in 10000 solves and contacts") ]
