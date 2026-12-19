namespace FootballEngine.Core.Match

/// xoshiro256** — pure, seeded, no global state. Same seed -> same stream, always.
type Rng = Fenix.Engine.Core.Rng

module Rng =
    let ofSeed seed = Fenix.Engine.Core.Rng.ofSeed seed
    let nextU64 rng = Fenix.Engine.Core.Rng.nextU64 rng
    let keyOf name = Fenix.Engine.Core.Rng.keyOf name

    let stream stepKey consumerKey =
        Fenix.Engine.Core.Rng.stream stepKey consumerKey

    let double rng = Fenix.Engine.Core.Rng.double rng
    let uniform lo hi rng = Fenix.Engine.Core.Rng.uniform lo hi rng
    let intIn lo hi rng = Fenix.Engine.Core.Rng.intIn lo hi rng

    // Fenix's `normal` and `beta` draw the same uniforms but take log, cos, exp and powers from the platform's C library,
    // which rounds differently on Windows and Linux. These draw in the same order and compute with DetMath.

    /// Box-Muller, two uniforms per sample and no cached spare, so the stream stays positionally pure.
    let normal (mean: float) (std: float) (rng: Rng) : struct (float * Rng) =
        let struct (u1, rng1) = double rng
        let struct (u2, rng2) = double rng1
        let u1 = max u1 1.0e-12
        let z = sqrt (-2.0 * log u1) * cos (2.0 * System.Math.PI * u2)
        struct (mean + std * z, rng2)

    let bernoulli p rng = Fenix.Engine.Core.Rng.bernoulli p rng

    /// Cheng (1978) BB for a, b > 1; Johnk's exact sampler otherwise.
    let beta (alpha: float) (beta: float) (rng: Rng) : struct (float * Rng) =
        let a = max alpha 1.0e-9
        let b = max beta 1.0e-9
        let mutable state = rng

        if min a b > 1.0 then
            let aa = min a b
            let bb = max a b
            let alpha = aa + bb
            let betaC = sqrt ((alpha - 2.0) / (2.0 * aa * bb - alpha))
            let gamma = aa + 1.0 / betaC
            let log4 = 1.3862943611198906
            let mutable accepted = false
            let mutable w = 0.0

            while not accepted do
                let struct (u1, r1) = double state
                let struct (u2, r2) = double r1
                state <- r2

                let v = betaC * log (u1 / (1.0 - u1))
                w <- aa * exp v
                let z = u1 * u1 * u2
                let r = gamma * v - log4
                let s = aa + r - w

                if s + 2.609438 >= 5.0 * z then
                    accepted <- true
                else
                    let t = log z

                    if s > t || r + alpha * log (alpha / (bb + w)) >= t then
                        accepted <- true

            struct ((if a > b then bb / (bb + w) else w / (bb + w)), state)
        else
            let mutable accepted = false
            let mutable x = 0.0

            while not accepted do
                let struct (u1, r1) = double state
                let struct (u2, r2) = double r1
                state <- r2

                let x1 = u1 ** (1.0 / a)
                let x2 = u2 ** (1.0 / b)

                if x1 + x2 <= 1.0 then
                    x <- x1 / (x1 + x2)
                    accepted <- true

            struct (x, state)

    let weightedPick weights rng =
        Fenix.Engine.Core.Rng.weightedPick weights rng

/// Deterministic match seed: hash(matchId, configFingerprint, userSeed).
module MatchSeed =

    let ofMatch (matchId: uint64) (configFingerprint: uint64) (userSeed: uint64) : uint64 =
        Fenix.Engine.Core.Rng.mixSeed
            userSeed
            (Fenix.Engine.Core.Rng.mixSeed
                configFingerprint
                (Fenix.Engine.Core.Rng.mixSeed matchId 0x9E3779B97F4A7C15UL))
