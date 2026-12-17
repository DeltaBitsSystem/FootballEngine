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

    let normal mean std rng =
        Fenix.Engine.Core.Rng.normal mean std rng

    let bernoulli p rng = Fenix.Engine.Core.Rng.bernoulli p rng
    let beta alpha b rng = Fenix.Engine.Core.Rng.beta alpha b rng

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
