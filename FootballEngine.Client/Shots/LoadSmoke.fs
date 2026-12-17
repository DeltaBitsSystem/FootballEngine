namespace FootballEngine

open System
open System.IO
open System.Threading.Tasks
open Fenix.Desktop
open FootballEngine.AppMsgs
open FootballEngine.AppTypes

/// Opens the setup menu, asks for the save slots and loads the first compatible one.
/// The counterpart of StartSmoke for the other way into a career.
module LoadSmoke =

    let private setup (message: SetupMsg) (automation: Automation<State, Msg>) =
        automation.Dispatch(AppMsgs.Msg.SetupMsg message)

    let private loadSlot (slot: string) (automation: Automation<State, Msg>) =
        let message: PersistenceMsg = PersistenceMsg.LoadSlot slot
        automation.Dispatch(AppMsgs.Msg.PersistenceMsg message)

    let script (directory: string) (automation: Automation<State, Msg>) : Task<int> =
        task {
            Directory.CreateDirectory directory |> ignore

            let! ready =
                automation.WaitUntil(
                    (fun state ->
                        match state.Mode with
                        | NoSave -> state.Setup.Step = SetupStep.MainMenu
                        | _ -> false),
                    TimeSpan.FromSeconds 30.0
                )

            if not ready then
                eprintfn "[load] the setup menu did not appear"
                return 1
            else
                setup SetupMsg.OpenLoadGame automation

                let! slotsReady =
                    automation.WaitUntil(
                        (fun state ->
                            match state.Setup.LoadState with
                            | SlotsReady _ -> true
                            | SlotsLoadFailed _ -> true
                            | _ -> false),
                        TimeSpan.FromSeconds 60.0
                    )

                if not slotsReady then
                    eprintfn "[load] the save slots did not load"
                    return 1
                else
                    match (automation.Model).Setup.LoadState with
                    | SlotsReady slots ->
                        match slots |> List.tryFind (fun slot -> slot.Status = CompatibleSlot) with
                        | None ->
                            eprintfn "[load] no compatible save slot found"
                            return 1
                        | Some slot ->
                            printfn "[load] loading %s (%s)" slot.SlotId (slot.ClubName |> Option.defaultValue "?")
                            loadSlot slot.SlotId automation

                            let! loaded =
                                automation.WaitUntil(
                                    (fun state ->
                                        match state.Mode with
                                        | InGame _ -> true
                                        | _ -> false),
                                    TimeSpan.FromSeconds 120.0
                                )

                            if not loaded then
                                eprintfn "[load] the career did not load"
                                return 1
                            else
                                do! automation.CaptureTo(Path.Combine(directory, "loaded-home.png"))

                                match (automation.Model).Mode with
                                | InGame(game, _) ->
                                    printfn
                                        "[load] career loaded: %s · %s"
                                        (Formatters.clubName game game.UserClubId)
                                        (game.CurrentDate.ToString "yyyy-MM-dd")
                                | _ -> ()

                                return 0
                    | SlotsLoadFailed message ->
                        eprintfn "[load] slots failed: %s" message
                        return 1
                    | _ -> return 1
        }
