namespace FootballEngine.Core.Tests.World

open Expecto
open FootballEngine.Core.Match

/// The calibration corpus: every fixture of a generated world, with squads, formations and quality gaps built the way
/// a career builds them. Calibration tools and the corpus tests play the same matches from it, so a number a tool
/// fits is the number a test checks. The test lineup crowds every base position into one quadrant, so numbers
/// measured on it describe a match no career plays.
module MatchCorpus =

    let private world =
        lazy
            (let gs = WorldGenerationTests.generate 0xC02UL []

             let fixtures =
                 gs.Competitions
                 |> Map.toSeq
                 |> Seq.collect (fun (_, c) -> c.Fixtures |> Map.toSeq |> Seq.map snd)
                 |> Seq.filter (fun fixture ->
                     FootballEngine.World.Phases.MatchContextBuilder.build gs fixture BalanceConfig.defaultConfig
                     |> Option.isSome)
                 |> Array.ofSeq

             gs, fixtures)

    /// The corpus fixture a seed plays, under `cfg`.
    let context (cfg: BalanceConfig) (seed: uint64) : MatchContext =
        let gs, fixtures = world.Value
        let fixture = fixtures[int (seed % uint64 fixtures.Length)]

        match FootballEngine.World.Phases.MatchContextBuilder.build gs fixture cfg with
        | Some ctx -> ctx
        | None -> failtestf "corpus fixture %A has no context" fixture.Id

    /// The corpus fixture a seed plays, under `cfg`, after `edit` changes the world it is built from (both clubs'
    /// lineups, say). The fixture is the one `context` would play for the same seed.
    let contextEdited
        (cfg: BalanceConfig)
        (seed: uint64)
        (edit: FootballEngine.Domain.GameState -> FootballEngine.Domain.MatchFixture -> FootballEngine.Domain.GameState)
        : MatchContext =
        let gs, fixtures = world.Value
        let fixture = fixtures[int (seed % uint64 fixtures.Length)]

        match FootballEngine.World.Phases.MatchContextBuilder.build (edit gs fixture) fixture cfg with
        | Some ctx -> ctx
        | None -> failtestf "corpus fixture %A has no context" fixture.Id

    /// Seeds of an `n` match corpus starting at `seedBase`.
    let seeds (seedBase: uint64) (n: int) : uint64[] =
        [| for i in 0 .. n - 1 -> seedBase + uint64 i * 1013UL |]

    /// A whole match of the context, handing every tick's world and applied events to `observe`. Calibration measures
    /// exactly the match a career plays, config validation included.
    let runObserved (ctx: MatchContext) (seed: uint64) (observe: World -> MatchEvent seq -> unit) : World =
        let session =
            match Simulator.start Scheduler.systems ctx seed MatchRunMode.Fast with
            | Ok session -> session
            | Error error -> failtestf "match session rejected: %A" error

        while session.World.State.Flow <> MatchFlow.MatchEnded do
            match MatchSession.advanceTo (session.World.State.Tick + 1<subtick>) session with
            | Ok advance -> observe session.World advance.Events
            | Error error -> failtestf "match did not advance: %A" error

        match MatchSession.finish session with
        | Ok outcome -> outcome.Final
        | Error error -> failtestf "match did not finish: %A" error

    /// The belief samples of an `n` match corpus, played in parallel.
    let beliefSamples (cfg: BalanceConfig) (seedBase: uint64) (n: int) =
        seeds seedBase n
        |> Array.Parallel.map (fun seed ->
            let ctx = context cfg seed
            let recorder = BeliefAudit.Recorder ctx

            let final =
                runObserved ctx seed (fun world events -> recorder.Observe(world, events))

            recorder.Finish()
            recorder, final.State.HomeScore + final.State.AwayScore)
