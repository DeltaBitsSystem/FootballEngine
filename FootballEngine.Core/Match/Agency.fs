namespace FootballEngine.Core.Match

open FootballEngine

/// One man's perception and reading of play, kept apart from his team's: how late he takes in a change, the rhythm
/// at which he follows play between changes, and how far off his reading of a moving ball is. Every function is pure,
/// deterministic in its inputs and allocation-free, so it can run per player per tick.
module Agency =

    /// A well-mixed 64-bit value from two keys (SplitMix64 finaliser): the per-man, per-moment spread every
    /// estimate here draws from, without touching a random stream the rest of the match depends on.
    let inline mix (a: uint64) (b: uint64) =
        let mutable z = a * 0x9E3779B97F4A7C15UL + b + 0x632BE59BD9B9E5DUL
        z <- (z ^^^ (z >>> 30)) * 0xBF58476D1CE4E5B9UL
        z <- (z ^^^ (z >>> 27)) * 0x94D049BB133111EBUL
        z ^^^ (z >>> 31)

    /// A value in [-1, 1] from two keys.
    let inline signed (a: uint64) (b: uint64) =
        float (mix a b >>> 11) / float (1UL <<< 52) - 1.0

    let inline private playerKey (PlayerId value) = uint64 (uint32 value)

    let private skillShare (rating: float32) =
        MatchMath.clamp01 (float rating / 100.0)

    /// Seconds before a man reacts to an event at (ex, ey): a visual reaction when it is close and in front of
    /// him, later when it is behind his gaze or far away, shortened by Anticipation, lengthened by a spent mind,
    /// spread a little per man and per event.
    let latency
        (cfg: AgencyConfig)
        (profile: PlayerProfile)
        (px: float)
        (py: float)
        (facing: float)
        (cognitive: float)
        (ex: float)
        (ey: float)
        (eventKey: uint64)
        : float =
        let dx = ex - px
        let dy = ey - py
        let distance = sqrt (dx * dx + dy * dy)

        // 0 straight ahead, 1 straight behind.
        let away =
            if distance < 1e-6 then
                0.0
            else
                (1.0 - (cos facing * dx + sin facing * dy) / distance) * 0.5

        let raw =
            float cfg.ReactionBase
            + float cfg.ReactionBehind * away
            + float cfg.ReactionDistance
              * MatchMath.clamp01 (distance / float cfg.ReactionFarDistance)

        let anticipation =
            1.0
            - cfg.ReactionAnticipationSpread * (float profile.Anticipation - 60.0) / 40.0

        let fatigue = 1.0 + cfg.ReactionFatigueSpread * (1.0 - MatchMath.clamp01 cognitive)
        let spread = 1.0 + cfg.ReactionJitter * signed (playerKey profile.Id) eventKey

        MatchMath.clamp (float cfg.ReactionBase * 0.8) (float cfg.ReactionMax) (raw * anticipation * fatigue * spread)

    /// Ticks between two looks at the changing play for a man of this Anticipation.
    let attentionPeriod (cfg: AgencyConfig) (profile: PlayerProfile) =
        let elite = float cfg.AttentionPeriodElite
        let poor = float cfg.AttentionPeriodPoor
        max 1 (int (round (poor + (elite - poor) * skillShare profile.Anticipation)))

    /// Ticks to his first look within his period: each man has his own phase, so a team never refreshes as one.
    let attentionPhase (period: int) (profile: PlayerProfile) =
        1 + int (mix (playerKey profile.Id) 0xA77E17UL % uint64 (max 1 period))

    let ownerKey (PlayerId value) = value

    /// Where a man believes he meets a moving ball, given where he truly would: off by a share of his distance to
    /// it, more for a fast ball, a poor reader of play, pressure and a tired mind, in a direction fixed for this ball
    /// and this man, so the error is steady along a run and fades as he closes in instead of flickering.
    let perceivedMeet
        (cfg: AgencyConfig)
        (profile: PlayerProfile)
        (px: float)
        (py: float)
        (cognitive: float)
        (pressure: float)
        (ballSpeed: float)
        (flightKey: uint64)
        (mx: float)
        (my: float)
        : struct (float * float) =
        let dx = mx - px
        let dy = my - py
        let distance = sqrt (dx * dx + dy * dy)

        if distance < 0.5 || cfg.EstimateErrorShare <= 0.0 then
            struct (mx, my)
        else
            let reading =
                0.5 * skillShare profile.Vision
                + 0.3 * skillShare profile.Positioning
                + 0.2 * skillShare profile.Anticipation

            let pace = MatchMath.clamp 0.25 2.0 (ballSpeed / float cfg.EstimateSpeedReference)

            let strain =
                (1.0 + 0.5 * MatchMath.clamp01 pressure) * (2.0 - MatchMath.clamp01 cognitive)

            let magnitude =
                min
                    (float cfg.EstimateMaxError)
                    (cfg.EstimateErrorShare * distance * pace * (1.0 - 0.8 * reading) * strain)

            let key = playerKey profile.Id
            // Mostly along the ball's line (too short or too long), less across it.
            let along = signed key flightKey
            let across = 0.5 * signed key (flightKey ^^^ 0x5DEECE66DUL)
            let ux = dx / distance
            let uy = dy / distance
            struct (mx + magnitude * (along * ux - across * uy), my + magnitude * (along * uy + across * ux))
