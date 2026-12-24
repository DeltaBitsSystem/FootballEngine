namespace FootballEngine.Core.Tests.Systems.Ball

open Expecto
open FootballEngine.Core.Match

/// The pitch and the air as state the ball reads: neutral changes nothing, wetter and longer turf slows a roll,
/// wind and thin air carry a lofted ball, and prediction flies the same ball as the integrator.
module EnvironmentTests =

    let private dt = 0.025
    let private baseBall = BalanceConfig.defaultBall

    let private neutral = MatchEnvironment.neutral

    let private ballIn env =
        MatchEnvironment.ballConfig env baseBall

    let private motion speed elevation z0 wy : BallDynamics.Motion =
        { X = 0.0
          Y = 0.0
          Z = z0
          Vx = speed * cos elevation
          Vy = 0.0
          Vz = speed * sin elevation
          Wx = 0.0
          Wy = wy
          Wz = 0.0 }

    let private rollSpeedAt (cfg: BallConfig) distance =
        let mutable m = motion 18.0 0.0 0.0 (18.0 / float cfg.Radius)
        let mutable steps = 0

        while m.X < distance && steps < 1000 do
            BallDynamics.advance cfg dt 0<subtick> &m |> ignore
            steps <- steps + 1

        sqrt (m.Vx * m.Vx + m.Vy * m.Vy)

    let private firstLanding (cfg: BallConfig) =
        let mutable m = motion 25.0 0.5 0.3 0.0
        let mutable previousVz = m.Vz
        let mutable steps = 0
        let mutable landed = false

        while not landed && steps < 400 do
            BallDynamics.advance cfg dt 0<subtick> &m |> ignore
            landed <- previousVz < -0.5 && m.Vz > 0.0
            previousVz <- m.Vz
            steps <- steps + 1

        m.X

    let private windy =
        { neutral with
            WindX = -5.0<meterPerSecond>
            WindY = 4.0<meterPerSecond> }

    let private wetLong =
        { neutral with
            GrassLength = 0.035<meter>
            Moisture = 0.9
            Firmness = 0.3 }

    let private dryShort =
        { neutral with
            GrassLength = 0.02<meter>
            Moisture = 0.0
            Firmness = 0.8 }

    [<Tests>]
    let tests =
        testList
            "MatchEnvironment"
            [ test "the neutral environment leaves the ball unchanged" {
                  Expect.equal (ballIn neutral) baseBall "every field equal"
                  Expect.floatClose Accuracy.high (MatchEnvironment.grip neutral) 1.0 "neutral grip is 1"
              }

              test "a wet long pitch slows a ground pass more than a dry short one" {
                  let wet = rollSpeedAt (ballIn wetLong) 30.0
                  let dry = rollSpeedAt (ballIn dryShort) 30.0
                  Expect.isGreaterThan dry (wet + 0.1) "the dry pass arrives faster"
              }

              test "a tail wind carries a lofted ball further than a head wind" {
                  let tail =
                      firstLanding (
                          ballIn
                              { neutral with
                                  WindX = 6.0<meterPerSecond> }
                      )

                  let calm = firstLanding (ballIn neutral)

                  let head =
                      firstLanding (
                          ballIn
                              { neutral with
                                  WindX = -6.0<meterPerSecond> }
                      )

                  Expect.isGreaterThan tail (calm + 1.0) "tail beats calm"
                  Expect.isGreaterThan calm (head + 1.0) "calm beats head"
              }

              test "thin air at altitude carries a lofted ball further" {
                  let high =
                      firstLanding (
                          ballIn
                              { neutral with
                                  Altitude = 2200.0<meter> }
                      )

                  Expect.isGreaterThan high (firstLanding (ballIn neutral) + 0.5) "less drag, more carry"
              }

              test "wind pushes a ball in the air along the wind" {
                  let cfg = ballIn windy
                  let struct (ax, ay, _) = BallAero.acceleration cfg 0.0 0.0 0.0 0.0 0.0 0.0
                  Expect.isLessThan ax 0.0 "a wind towards -x pushes a still ball towards -x"
                  Expect.isGreaterThan ay 0.0 "and a wind towards +y towards +y"
              }

              test "BallFlight prediction lands where BallDynamics integration does under wind" {
                  let cfg = ballIn windy
                  let mutable m = motion 25.0 0.5 0.3 0.0
                  m.Wz <- 20.0

                  for _ in 1..40 do
                      BallDynamics.advance cfg dt 0<subtick> &m |> ignore

                  let arrival =
                      BallFlight.fly
                          cfg
                          dt
                          { X = 0.0<meter>
                            Y = 0.0<meter>
                            Z = 0.3<meter> }
                          { X = 25.0 * cos 0.5 * 1.0<meterPerSecond>
                            Y = 0.0<meterPerSecond>
                            Z = 25.0 * sin 0.5 * 1.0<meterPerSecond> }
                          { X = 0.0<radianPerSecond>
                            Y = 0.0<radianPerSecond>
                            Z = 20.0<radianPerSecond> }
                          1.0
                          0.0
                          m.X

                  Expect.floatClose Accuracy.veryHigh arrival.Height m.Z "height at the plane"
                  Expect.floatClose Accuracy.veryHigh arrival.Lateral m.Y "lateral offset at the plane"
                  Expect.floatClose Accuracy.veryHigh arrival.Seconds (40.0 * dt) "time at the plane"
              }

              test "a drawn environment is deterministic and stays within its ranges" {
                  Expect.equal (MatchEnvironment.draw 7UL 3) (MatchEnvironment.draw 7UL 3) "same seed, same pitch"
                  Expect.notEqual (MatchEnvironment.draw 7UL 3) (MatchEnvironment.draw 8UL 3) "other seed, other pitch"

                  let mutable wet = 0
                  let mutable nights = 0
                  let mutable wetNights = 0
                  let total = 2400

                  for i in 0 .. total - 1 do
                      let month = 1 + i % 12
                      let env = MatchEnvironment.draw (uint64 i * 7919UL + 1UL) month
                      let wind = sqrt (float env.WindX ** 2.0 + float env.WindY ** 2.0)
                      Expect.isTrue (env.Temperature >= -2.0 && env.Temperature <= 31.0) "temperature"
                      Expect.isTrue (env.Moisture >= 0.0 && env.Moisture <= 1.0) "moisture"
                      Expect.isTrue (float env.GrassLength >= 0.02 && float env.GrassLength <= 0.035) "grass"
                      Expect.isTrue (env.Firmness >= 0.3 && env.Firmness <= 0.8) "firmness"
                      Expect.isTrue (wind <= 8.0 + 1e-9) "wind speed"
                      Expect.equal env.Altitude 0.0<meter> "sea level"

                      if env.Moisture >= MatchEnvironment.Raining then
                          wet <- wet + 1

                      if env.Night then
                          nights <- nights + 1

                          if env.Moisture >= MatchEnvironment.Raining then
                              wetNights <- wetNights + 1

                  let share = float wet / float total
                  Expect.isTrue (share > 0.2 && share < 0.4) $"rain share {share}"
                  let nightShare = float nights / float total
                  Expect.isTrue (nightShare > 0.4 && nightShare < 0.5) $"night share {nightShare}"
                  // One hash for both would only ever show rain by day or only by night.
                  let together = float wetNights / float total
                  Expect.floatClose { absolute = 0.03; relative = 0.0 } together (share * nightShare) "independent"

                  let mean month =
                      [ for i in 0..199 -> (MatchEnvironment.draw (uint64 i + 1000UL) month).Temperature ]
                      |> List.average

                  Expect.isGreaterThan (mean 7) (mean 1 + 15.0) "summer is warmer than winter"
              } ]
