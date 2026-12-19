namespace FootballEngine.Core.Tests.World

open Expecto
open FootballEngine.Core.Match

/// A career match with cognition on its own thread, against the same match on one thread. The body once read a
/// carrier's lane perception live: on one thread it saw the perception of the tick it ran in, beside cognition the
/// one before, and corpus seed 23341 became a different match. The app plays every match threaded.
module CorpusThreadTests =

    let private events (ownThread: bool) (seed: uint64) =
        let ctx = MatchCorpus.context BalanceConfig.defaultConfig seed

        match Simulator.start Scheduler.systems ctx seed MatchRunMode.Fast with
        | Error error -> failtestf "match session rejected: %A" error
        | Ok session ->
            if ownThread then
                MatchSession.runCognitionOnOwnThread session

            match MatchSession.finish session with
            | Ok outcome -> outcome.Events |> List.map MatchEvent.id
            | Error error -> failtestf "match did not finish: %A" error

    let tests =
        testList
            "CorpusThread"
            [ testCase "a corpus match plays the same with cognition on its own thread" (fun _ ->
                  let one = events false 23341UL
                  let own = events true 23341UL
                  Expect.equal own.Length one.Length "same number of events"
                  Expect.isTrue (own = one) "every event the same, in the same order") ]
