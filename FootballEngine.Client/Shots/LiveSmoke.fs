namespace FootballEngine

open System
open System.IO
open System.Threading.Tasks
open Fenix.Desktop
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.LiveMatch
open FootballEngine.Routing

/// Opens the demo career, starts the next fixture in the live viewer, skips to the end,
/// captures the presented frames, confirms the result and exits. A cheap end-to-end check
/// of the match runtime, the 3D scene and the real AppState loop without watching 90 minutes.
module LiveSmoke =

    /// How long each part of the match may take before it counts as stuck. A release runner draws the stadium without a
    /// graphics card: compiling its shaders can take more than a minute there, and the match several.
    let private patience = TimeSpan.FromMinutes 12.0

    let private skipAhead (state: State) =
        match state.Match.Live with
        | Some live ->
            let command: LiveMatchCommand =
                { CommandId = MatchCommandId live.NextCommandId
                  SessionId = live.SessionId
                  ExpectedRevision = live.Revision
                  IssuedAt = live.Clock.Elapsed
                  Payload = SkipAhead(Int32.MaxValue * 1<subtick>) }

            Some(LiveMsg(LiveMsg.CommandSubmitted command))
        | None -> None

    let script (directory: string) (automation: Automation<State, Msg>) : Task<int> =
        task {
            Directory.CreateDirectory directory |> ignore

            let! started =
                automation.WaitUntil(
                    (fun state ->
                        match state.Mode with
                        | InGame _ -> true
                        | _ -> false),
                    TimeSpan.FromSeconds 20.0
                )

            if not started then
                eprintfn "[live] the career did not start in time"
                return 1
            else
                let state = automation.Model

                let matchId =
                    match state.Mode with
                    | InGame(gs, _) -> GameState.getUserNextFixture gs |> Option.map fst
                    | _ -> None

                match matchId with
                | None ->
                    eprintfn "[live] there is no user fixture to play"
                    return 1
                | Some matchId ->
                    automation.Dispatch(Navigate(Route.Match(matchId, MatchPhase.Live)))

                    let! live =
                        automation.WaitUntil(
                            (fun state ->
                                match state.Match.Live with
                                | Some live -> live.Status <> Preparing
                                | None -> false),
                            patience
                        )

                    if not live then
                        eprintfn "[live] the match did not start"
                        return 1
                    else
                        do! Task.Delay 1500
                        do! automation.CaptureTo(Path.Combine(directory, "live-kickoff.png"))

                        match skipAhead (automation.Model) with
                        | Some message -> automation.Dispatch message
                        | None -> ()

                        let! finished = automation.WaitUntil((fun state -> state.Match.PendingResult.IsSome), patience)

                        if not finished then
                            eprintfn "[live] the match did not finish"
                            return 1
                        else
                            let result = (automation.Model).Match.PendingResult

                            // The pitch must still be there for whoever reads the result before confirming it.
                            do! Task.Delay 1500
                            do! automation.CaptureTo(Path.Combine(directory, "live-final.png"))
                            automation.Dispatch(LiveMsg ConfirmFinish)

                            let! committed =
                                automation.WaitUntil(
                                    (fun state -> state.Match.PendingResult.IsNone && state.Match.RuntimeId.IsNone),
                                    patience
                                )

                            match result with
                            | Some result ->
                                printfn
                                    "[live] %d - %d captured, result committed: %b"
                                    result.HomeScore
                                    result.AwayScore
                                    committed
                            | None -> ()

                            return (if committed then 0 else 1)
        }
