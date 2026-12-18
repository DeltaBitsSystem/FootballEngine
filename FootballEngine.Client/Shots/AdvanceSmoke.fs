namespace FootballEngine

open System
open System.IO
open System.Threading.Tasks
open Fenix.Desktop
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Routing

/// Loads a career and drives the primary action the way the shell does: advance to the
/// next event, answer or review whatever the inbox asks, and confirm the fixture arrives.
/// It is the regression guard for the calendar getting stuck behind pending messages.
module AdvanceSmoke =

    let private setup (message: SetupMsg) (automation: Automation<State, Msg>) =
        automation.Dispatch(AppMsgs.Msg.SetupMsg message)

    let private settle (automation: Automation<State, Msg>) =
        task {
            do! Task.Delay 200
            let! done' = automation.WaitUntil((fun state -> not state.IsProcessing), TimeSpan.FromSeconds 120.0)
            return done'
        }

    let private clearPending
        (gs: GameState)
        (message: InboxMessage)
        (automation: Automation<State, Msg>)
        (directory: string)
        =
        task {
            do! automation.CaptureTo(Path.Combine(directory, "pending-message.png"))

            let situation =
                gs.Situations
                |> List.tryFind (fun situation -> situation.MessageId = message.Id && SituationRules.isOpen situation)

            printfn
                "[advance] inbox blocks: #%d %s (%A, read=%b, situation=%b)"
                (MessageId.value message.Id)
                (let struct (_, subject, _) = InboxText.text gs message in subject)
                message.Category
                message.IsRead
                situation.IsSome

            match situation with
            | Some openSituation ->
                match openSituation.Options with
                | choice :: _ ->
                    automation.Dispatch(InboxMsg(AnswerSituation(openSituation.Id, choice)))
                    return! settle automation
                | [] ->
                    eprintfn "[advance] the open situation has no options"
                    return false
            | None ->
                automation.Dispatch(InboxMsg(MarkActionTaken message.Id))
                return! settle automation
        }

    let rec private drive (directory: string) (automation: Automation<State, Msg>) steps =
        task {
            if steps = 0 then
                eprintfn "[advance] the calendar never reached the fixture"
                return 1
            else
                let state = automation.Model

                match state.Mode with
                | InGame(gs, _) ->
                    match CareerFlow.continuation state with
                    | CareerFlow.PrepareMatch matchId ->
                        printfn "[advance] fixture ready: %A on %s" matchId (gs.CurrentDate.ToString "yyyy-MM-dd")

                        do! automation.CaptureTo(Path.Combine(directory, "ready-prematch.png"))
                        return 0
                    | CareerFlow.AdvanceDay _ ->
                        let pending =
                            gs.Inbox
                            |> List.tryFind (fun message -> message.RequiresAction && message.ActionTaken <> Some true)

                        match pending with
                        | Some message when state.Inbox.SelectedMessageId = Some message.Id ->
                            if not message.IsRead then
                                eprintfn "[advance] the pending message was not marked read when it opened"

                                return 1
                            else
                                let! cleared = clearPending gs message automation directory

                                if not cleared then
                                    return 1
                                else
                                    return! drive directory automation (steps - 1)
                        | Some message ->
                            automation.Dispatch(SimMsg AdvanceToNextEvent)
                            do! Task.Delay 300

                            let routed = automation.Model

                            if routed.Inbox.SelectedMessageId <> Some message.Id then
                                eprintfn
                                    "[advance] pressing advance did not open pending message #%d (selected=%A)"
                                    (MessageId.value message.Id)
                                    routed.Inbox.SelectedMessageId

                                return 1
                            else
                                return! drive directory automation (steps - 1)
                        | None ->
                            automation.Dispatch(SimMsg AdvanceToNextEvent)
                            let! settled = settle automation

                            if not settled then
                                eprintfn "[advance] the simulation did not settle"
                                return 1
                            else
                                return! drive directory automation (steps - 1)
                    | other ->
                        printfn "[advance] waiting on %A" other
                        do! Task.Delay 300
                        return! drive directory automation (steps - 1)
                | _ ->
                    do! Task.Delay 300
                    return! drive directory automation (steps - 1)
        }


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
                eprintfn "[advance] the setup menu did not appear"
                return 1
            else
                setup SetupMsg.OpenLoadGame automation

                let! slotsReady =
                    automation.WaitUntil(
                        (fun state ->
                            match state.Setup.LoadState with
                            | SlotsReady _
                            | SlotsLoadFailed _ -> true
                            | _ -> false),
                        TimeSpan.FromSeconds 60.0
                    )

                if not slotsReady then
                    eprintfn "[advance] the save slots did not load"
                    return 1
                else
                    match automation.Model.Setup.LoadState with
                    | SlotsReady slots ->
                        match slots |> List.tryFind (fun slot -> slot.Status = CompatibleSlot) with
                        | None ->
                            eprintfn "[advance] no compatible save slot found"
                            return 1
                        | Some slot ->
                            printfn "[advance] loading %s (%s)" slot.SlotId (slot.ClubName |> Option.defaultValue "?")
                            automation.Dispatch(PersistenceMsg(PersistenceMsg.LoadSlot slot.SlotId))

                            let! loaded =
                                automation.WaitUntil(
                                    (fun state ->
                                        match state.Mode with
                                        | InGame _ -> true
                                        | _ -> false),
                                    TimeSpan.FromSeconds 120.0
                                )

                            if not loaded then
                                eprintfn "[advance] the career did not load"
                                return 1
                            else
                                let! result = drive directory automation 60

                                match automation.Model.Mode with
                                | InGame(gs, _) ->
                                    printfn
                                        "[advance] career at %s: %s"
                                        (gs.CurrentDate.ToString "yyyy-MM-dd")
                                        (Formatters.clubName gs gs.UserClubId)
                                | _ -> ()

                                return result
                    | SlotsLoadFailed message ->
                        eprintfn "[advance] slots failed: %s" message
                        return 1
                    | _ -> return 1
        }
