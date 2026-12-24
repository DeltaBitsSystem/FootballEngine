namespace FootballEngine

open System
open System.Diagnostics
open System.IO
open Fenix.Core
open Fenix.Render.Testing
open Fenix.Layout
open Fenix.Dsl
open Fenix.Elmish
open FootballEngine.AppTypes
open FootballEngine.Database
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.Settings
open FootballEngine.World

/// Times what the player waits for outside a match: a day passing, a save, a load and each page. The world benches
/// time the simulation alone, so a slow save or page would not show in them.
module FlowBench =

    let private timed (action: unit -> 'T) : 'T * float * float =
        let bytes = GC.GetTotalAllocatedBytes true
        let watch = Stopwatch.StartNew()
        let value = action ()
        value, watch.Elapsed.TotalMilliseconds, float (GC.GetTotalAllocatedBytes true - bytes) / 1048576.0

    let private report (name: string) (samples: (float * float) list) =
        let times = samples |> List.map fst |> List.sort |> List.toArray

        printfn
            "  %-22s median %8.1f ms   worst %8.1f ms   %7.2f MB"
            name
            times[times.Length / 2]
            times[times.Length - 1]
            (samples |> List.averageBy snd)

    let rec private countElements (element: Element) =
        1 + (element.Children |> List.sumBy countElements)

    let private pages (gs: GameState) =
        let player = GameState.getUserSquad gs |> List.tryHead |> Option.map _.Id

        [ "home", Route.Home
          "inbox", Route.Inbox(InboxRoute None)
          "squad", Route.Squad SquadRoute.All
          "tactics", Route.Tactics TacticsRoute.Overview
          "training", Route.Training TrainingRoute.Overview
          "academy", Route.Academy
          "national-squad", Route.NationalSquad
          "scouting", Route.Scouting ScoutingRoute.Overview
          "transfers", Route.Transfers TransferRoute.Market
          "finances", Route.Finances FinanceRoute.Overview
          "calendar", Route.Calendar
          "news", Route.News
          "board", Route.Board
          "career", Route.Career
          "world", Route.World
          "competition", Route.Competition(SimHelpers.primaryLeagueId gs)
          "club", Route.Club gs.UserClubId
          match player with
          | Some id -> "player", Route.Player id
          | None -> ()
          match GameState.getUserNextFixture gs with
          | Some(id, _) -> "prematch", Route.Match(id, Prematch)
          | None -> () ]

    /// Runs `days` days as the client does (a day, then the save it queues) and then opens every page.
    let run (days: int) (demo: State) : int =
        match demo.Mode with
        | InGame(start, _) ->
            let directory =
                Path.Combine(Path.GetTempPath(), "fe-flow-bench-" + Guid.NewGuid().ToString("N"))

            Directory.CreateDirectory directory |> ignore
            Db.configureStorageDirectoryForTests directory

            try
                let mutable gs = start
                let mutable clock = demo.WorldClock
                let advances = ResizeArray()
                let slowest = ResizeArray()
                let saves = ResizeArray()

                for _ in 1..days do
                    let result, advanceMs, advanceMb =
                        timed (fun () ->
                            WorldRunner.advanceDaysWithBalance
                                (FootballEngine.Core.Match.CareerBalance.forSave (Some demo.SaveSettings))
                                1
                                clock
                                gs)

                    gs <- result.GameState
                    clock <- result.WorldClock
                    advances.Add(advanceMs, advanceMb)
                    slowest.Add(advanceMs, gs.CurrentDate)

                    let (), saveMs, saveMb =
                        timed (fun () ->
                            Db.saveGameWithSettings gs clock demo.SaveSettings
                            |> Async.AwaitTask
                            |> Async.RunSynchronously)

                    saves.Add(saveMs, saveMb)

                printfn
                    "[flow] %d days, %d clubs, %d players, save file %.1f MB"
                    days
                    gs.Clubs.Count
                    gs.Players.Count
                    (float (
                        Directory.GetFiles(directory, "*.db3")
                        |> Array.sumBy (fun path -> FileInfo(path).Length)
                     )
                     / 1048576.0)

                report "advance a day" (List.ofSeq advances)

                for ms, date in slowest |> Seq.sortByDescending fst |> Seq.truncate 4 do
                    let day = date.ToString "ddd yyyy-MM-dd"
                    printfn $"    slow day {day}: {ms:F0} ms"

                report "save" (List.ofSeq saves)

                let loaded, loadMs, loadMb =
                    timed (fun () -> Db.loadGame () |> Async.AwaitTask |> Async.RunSynchronously)

                report "load" [ loadMs, loadMb ]

                // Twenty years of history reach fields a fresh career leaves empty, so the round trip is judged here too.
                let intact =
                    match loaded with
                    | Ok(state, savedClock, settings, _) when state = gs && savedClock = clock ->
                        let (), saveMs, saveMb =
                            timed (fun () ->
                                Db.saveGameWithSettings state savedClock settings
                                |> Async.AwaitTask
                                |> Async.RunSynchronously)

                        report "first save after it" [ saveMs, saveMb ]
                        true
                    | Ok _ ->
                        eprintfn "[flow] the loaded career differs from the saved one"
                        false
                    | Error error ->
                        eprintfn "[flow] the career did not load: %A" error
                        false

                let theme = Views.Palette.theme ()

                for name, route in pages gs do
                    let state =
                        { demo with
                            Mode = InGame(gs, managerEmployment gs)
                            WorldClock = clock
                            Navigation = { demo.Navigation with Current = route } }

                    let mutable elements = 0

                    let passes =
                        [ for _ in 1..8 do
                              let element, viewMs, viewMb = timed (fun () -> AppViews.mainView state ignore)
                              elements <- countElements element

                              let _, layoutMs, layoutMb =
                                  timed (fun () ->
                                      element
                                      |> Render.injectTheme theme
                                      |> ToLayout.toLayoutNode (fun text style ->
                                          RecordingCanvas.MeasureText(text, style))
                                      |> LayoutCompute.compute { Width = 1600f; Height = 1000f })

                              (viewMs, viewMb), (layoutMs, layoutMb) ]

                    // The first pass compiles the page: it is the wait a player feels the first time he opens it.
                    let (firstView, _), (firstLayout, _) = passes.Head
                    let view, layout = passes |> List.skip 2 |> List.unzip
                    printfn "  %-22s first open %6.1f ms" name (firstView + firstLayout)
                    report $"{name} view" view
                    report $"{name} layout ({elements})" layout

                if intact then 0 else 1
            finally
                Directory.Delete(directory, true)
        | _ ->
            eprintfn "[flow] the demo career did not start"
            1
