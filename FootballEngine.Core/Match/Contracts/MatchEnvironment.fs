namespace FootballEngine.Core.Match

open System

/// The pitch and the air of one match, fixed before kick-off. Grass length is in metres (a few centimetres),
/// moisture and firmness run 0..1, wind is the air's velocity over the pitch, temperature is in Celsius.
type MatchEnvironment =
    {
        GrassLength: float<meter>
        Moisture: float
        Firmness: float
        WindX: float<meterPerSecond>
        WindY: float<meterPerSecond>
        Temperature: float
        Altitude: float<meter>
        /// Played after dark under the floodlights. Only what is seen depends on it.
        Night: bool
    }

module MatchEnvironment =

    [<Literal>]
    let private NeutralGrass = 0.025

    [<Literal>]
    let private NeutralTemperature = 15.0

    /// Moisture from which it is raining; the drier values are dew and sprinklers.
    [<Literal>]
    let Raining = 0.4

    // Television spreads a round over the afternoon and the evening, with the evening slots a little fewer.
    [<Literal>]
    let private NightShare = 0.45

    /// Mown mid-length turf, damp ground of middling hardness, still air at 15 C at sea level.
    let neutral: MatchEnvironment =
        { GrassLength = NeutralGrass * 1.0<meter>
          Moisture = 0.0
          Firmness = 0.5
          WindX = 0.0<meterPerSecond>
          WindY = 0.0<meterPerSecond>
          Temperature = NeutralTemperature
          Altitude = 0.0<meter>
          Night = false }

    /// The ball a match flies: turf resistance and bounce from grass, moisture and firmness, air density from
    /// altitude and temperature, and the wind. Every factor is exactly 1 on the neutral environment.
    let ballConfig (env: MatchEnvironment) (b: BallConfig) : BallConfig =
        let grass = (float env.GrassLength / NeutralGrass) ** 0.6

        let density =
            exp (-(float env.Altitude) / 8434.0) * (273.15 + NeutralTemperature)
            / (273.15 + env.Temperature)

        { b with
            AirDensity = b.AirDensity * density
            RollingResistance = b.RollingResistance * grass * (1.0 - 0.15 * env.Moisture)
            SlipFriction = b.SlipFriction * (1.0 - 0.4 * env.Moisture)
            BounceRestitution = b.BounceRestitution * (0.8 + 0.4 * env.Firmness) * (1.0 - 0.1 * env.Moisture)
            BounceFriction = b.BounceFriction * (1.0 - 0.35 * env.Moisture)
            WindX = env.WindX
            WindY = env.WindY }

    /// Stud grip on this turf, 1 on the neutral pitch: wet ground loosens it, firm ground tightens it.
    let grip (env: MatchEnvironment) : float =
        (1.0 - 0.3 * env.Moisture) * (0.9 + 0.2 * env.Firmness)

    let private mix (z: uint64) : uint64 =
        let a = (z ^^^ (z >>> 30)) * 0xBF58476D1CE4E5B9UL
        let b = (a ^^^ (a >>> 27)) * 0x94D049BB133111EBUL
        b ^^^ (b >>> 31)

    /// The environment a match seed and calendar month give: northern-hemisphere temperature curve, rain on
    /// about three matches in ten, light winds more often than strong ones. Hashed from the seed alone, so it
    /// consumes no random stream and the same seed always plays on the same turf.
    let draw (seed: uint64) (month: int) : MatchEnvironment =
        let uniform (index: uint64) =
            float (mix (seed + 0x9E3779B97F4A7C15UL * (index + 1UL)) >>> 11)
            / 9007199254740992.0

        let monthIndex = ((month - 1) % 12 + 12) % 12
        let seasonal = 14.5 - 11.5 * cos (2.0 * Math.PI * float monthIndex / 12.0)
        let temperature = seasonal + (uniform 0UL - 0.5) * 8.0
        let wet = uniform 1UL < 0.3

        let moisture =
            if wet then
                Raining + (1.0 - Raining) * uniform 2UL
            else
                0.15 * uniform 2UL

        let grass = 0.02 + 0.015 * uniform 3UL
        let firmness = 0.3 + 0.5 * uniform 4UL * (1.0 - 0.5 * moisture)
        let u = uniform 5UL
        let speed = 8.0 * u * u
        let heading = 2.0 * Math.PI * uniform 6UL

        { GrassLength = grass * 1.0<meter>
          Moisture = moisture
          Firmness = firmness
          WindX = speed * cos heading * 1.0<meterPerSecond>
          WindY = speed * sin heading * 1.0<meterPerSecond>
          Temperature = temperature
          Altitude = 0.0<meter>
          Night = uniform 7UL < NightShare }
