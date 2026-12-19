namespace FootballEngine.Lab

open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Runs headless matches against the Core engine. Deterministic: the seed
/// controls the whole match, so the same config always yields the same metrics.
module SimulatorRunner =

    /// Calibration measures exactly the match a career plays, config validation included; a tool may stop on an
    /// invalid config.
    let private sessionOf (systems: SystemSpec list) (ctx: MatchContext) (seed: uint64) =
        match Simulator.start systems ctx seed MatchRunMode.Fast with
        | Ok session -> session
        | Error error -> failwithf "match session rejected: %A" error

    /// Set by `--weather`: corpus matches are played on the environment their seed draws instead of the neutral one.
    let mutable weather = false

    /// The corpus fixture a seed plays, under `cfg` (MatchCorpus owns the corpus).
    let corpusContext (cfg: BalanceConfig) (seed: uint64) : MatchContext =
        if weather then
            FootballEngine.Core.Tests.World.MatchCorpus.contextDrawn cfg seed
        else
            FootballEngine.Core.Tests.World.MatchCorpus.context cfg seed

    let private session (systems: SystemSpec list) (cfg: BalanceConfig) (seed: uint64) =
        sessionOf systems (corpusContext cfg seed) seed

    /// A whole match between the context's lineups, with every event it recorded.
    let runContext (ctx: MatchContext) (seed: uint64) : MatchOutcome =
        match MatchSession.finish (sessionOf Scheduler.systems ctx seed) with
        | Ok outcome -> outcome
        | Error error -> failwithf "match did not finish: %A" error

    let private finish (session: MatchSession) =
        match MatchSession.finish session with
        | Ok outcome -> outcome.Final
        | Error error -> failwithf "match did not finish: %A" error

    /// Ticks played, for per-tick timings.
    let runWith (ownThread: bool) (systems: SystemSpec list) (cfg: BalanceConfig) (seed: uint64) : int =
        let session = session systems cfg seed

        if ownThread then
            MatchSession.runCognitionOnOwnThread session

        int (finish session).State.Tick

    let runOne (cfg: BalanceConfig) (seed: uint64) : World =
        finish (session Scheduler.systems cfg seed)

    /// Same match as `runOne`, handing every tick's applied events to `observe`.
    let runObservedOn
        (ownThread: bool)
        (cfg: BalanceConfig)
        (seed: uint64)
        (observe: World -> MatchEvent seq -> unit)
        : World =
        let session = session Scheduler.systems cfg seed

        if ownThread then
            MatchSession.runCognitionOnOwnThread session

        while session.World.State.Flow <> MatchFlow.MatchEnded do
            match MatchSession.advanceTo (session.World.State.Tick + 1<subtick>) session with
            | Ok advance -> observe session.World advance.Events
            | Error error -> failwithf "match did not advance: %A" error

        finish session

    /// A whole match between the context's lineups, handing every tick's applied events to `observe`.
    let runContextObserved (ctx: MatchContext) (seed: uint64) (observe: World -> MatchEvent seq -> unit) : World =
        FootballEngine.Core.Tests.World.MatchCorpus.runObserved ctx seed observe

    let runObserved cfg seed observe = runObservedOn false cfg seed observe

    /// Runs `n` matches with different seeds and returns their metrics.
    /// Matches are independent (own world/buffer/rng), so they run in parallel.
    let runMatches (cfg: BalanceConfig) (seedBase: uint64) (n: int) : MatchMetrics list =
        let seeds = [| for i in 0 .. n - 1 -> seedBase + uint64 i * 1013UL |]
        let worlds = seeds |> Array.Parallel.map (fun s -> runOne cfg s)
        worlds |> Array.map Metrics.ofWorld |> Array.toList

    /// Quick evaluation: 1 match (deterministic seed) for fast iterations.
    let evalQuick (cfg: BalanceConfig) (seedBase: uint64) : float =
        let m = runMatches cfg seedBase 1 |> List.head
        ErrorCalculator.error [ m ]

    /// Stable evaluation: `n` matches averaged.
    let evalStable (cfg: BalanceConfig) (seedBase: uint64) (n: int) : float =
        let ms = runMatches cfg seedBase n
        ErrorCalculator.error ms
