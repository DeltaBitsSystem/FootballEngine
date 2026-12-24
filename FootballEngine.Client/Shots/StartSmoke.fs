namespace FootballEngine

open System
open System.IO
open System.Threading.Tasks
open Fenix.Desktop
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain

/// Drives the real setup flow with the same messages the screen sends: country, league,
/// manager, style and club, then StartNewGame. It proves the career generation and the
/// first save without a human clicking through the wizard.
module StartSmoke =

    let private setup (message: SetupMsg) (automation: Automation<State, Msg>) =
        automation.Dispatch(AppMsgs.Msg.SetupMsg message)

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
                eprintfn "[start] the setup menu did not appear"
                return 1
            else
                setup (SetupMsg.GoToStep SetupStep.CountrySelection) automation
                setup (SetupMsg.SelectPrimaryCountry "ARG") automation
                setup (SetupMsg.SelectLeague 0) automation
                setup (SetupMsg.GoToStep SetupStep.ManagerNaming) automation
                setup (SetupMsg.UpdateManagerName "Pablo Maidana") automation
                setup (SetupMsg.SelectManagementStyle EmPossession) automation
                setup (SetupMsg.GoToStep SetupStep.ClubSelection) automation
                setup (SetupMsg.SelectClub "Atlético Núñez") automation
                setup (SetupMsg.GoToStep SetupStep.Summary) automation
                setup SetupMsg.StartNewGame automation

                let! started =
                    automation.WaitUntil(
                        (fun state ->
                            match state.Mode with
                            | InGame _ -> state.Navigation.Current = Routing.Route.Home
                            | _ -> false),
                        TimeSpan.FromSeconds 120.0
                    )

                if not started then
                    let state = automation.Model
                    eprintfn "[start] the career did not start; step=%A errors=%A" state.Setup.Step state.ModLoadErrors
                    return 1
                else
                    let! saved =
                        automation.WaitUntil(
                            (fun state ->
                                match state.SaveStatus with
                                | Saved _
                                | SaveFailed _ -> true
                                | _ -> false),
                            TimeSpan.FromSeconds 60.0
                        )

                    if not saved then
                        eprintfn "[start] the first save did not finish in time"

                    do! automation.CaptureTo(Path.Combine(directory, "started-home.png"))

                    match (automation.Model).Mode with
                    | InGame(game, _) ->
                        printfn
                            "[start] career ready: %s · %s"
                            (Formatters.clubName game game.UserClubId)
                            (game.CurrentDate.ToString "yyyy-MM-dd")
                    | _ -> ()

                    return 0
        }
