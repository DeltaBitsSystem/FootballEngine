namespace FootballEngine

open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open Fenix.Icons
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Routing
open FootballEngine.Views
open FootballEngine.Views.Ui

module AppViews =

    let private loadingPage () : Element =
        vstack
            [ widthFill
              heightFill
              gap 12f
              justify Justify.Center
              align Align.Center
              background (fill Palette.bgMain) ]
            [ label (Palette.display 40f Palette.textMain) "FOOTBALL ENGINE" []
              EmptyState.loading (UiIcons.glyph IconKind.ClockHour4) (Localization.resolve TranslationKey.Loading []) [] ]

    let private fullPage (element: Element) : Element =
        vstack [ widthFill; heightFill; background (fill Palette.bgMain) ] [ element ]

    let page (state: State) (route: Route) (dispatch: Msg -> unit) : Element =
        let unemployed =
            match state.Mode with
            | InGame(_, NotEmployed) -> true
            | _ -> false

        match route with
        | Route.Home when unemployed -> JobsView.view state dispatch
        | route when unemployed && Route.requiresEmployment route -> JobsView.view state dispatch
        | Route.Home -> Home.view state dispatch
        | Route.Inbox _ -> InboxView.view state dispatch
        | Route.Squad _ -> SquadView.view state dispatch
        | Route.Tactics _ -> TacticsView.view state dispatch
        | Route.Training _ -> TrainingView.view state dispatch
        | Route.Academy -> AcademyPage.view state dispatch
        | Route.NationalSquad -> NationalSquadPage.view state dispatch
        | Route.Scouting _ -> ScoutingView.view state dispatch
        | Route.Transfers _ -> TransfersView.view state dispatch
        | Route.Finances _ -> FinancesView.view state dispatch
        | Route.Calendar -> CalendarView.view state dispatch
        | Route.Match(id, phase) -> MatchView.view state id phase dispatch
        | Route.Board -> BoardView.view state dispatch
        | Route.Career -> CareerView.view state dispatch
        | Route.News -> NewsView.view state dispatch
        | Route.Settings -> SettingsView.view state dispatch
        | Route.Loading -> fullPage (loadingPage ())
        | Route.Setup -> SetupView.view state dispatch
        | Route.ModEditor -> ModEditorView.view state dispatch
        | Route.World ->
            match state.Mode with
            | InGame(gs, _) -> EntityProfiles.worldView gs dispatch
            | _ -> fullPage (loadingPage ())
        | Route.Country code ->
            match state.Mode with
            | InGame(gs, _) -> EntityProfiles.countryView gs code dispatch
            | _ -> fullPage (loadingPage ())
        | Route.Competition id ->
            match state.Mode with
            | InGame(gs, _) -> EntityProfiles.competitionView gs id dispatch
            | _ -> fullPage (loadingPage ())
        | Route.Club id ->
            match state.Mode with
            | InGame(gs, _) -> EntityProfiles.clubView gs id dispatch
            | _ -> fullPage (loadingPage ())
        | Route.Player id ->
            match state.Mode with
            | InGame(gs, _) -> EntityProfiles.playerView gs id dispatch
            | _ -> fullPage (loadingPage ())
        | Route.Staff id ->
            match state.Mode with
            | InGame(gs, _) -> EntityProfiles.staffView gs id dispatch
            | _ -> fullPage (loadingPage ())

    /// The Elmish view. `Palette.sync` makes appearance changes from Settings reach every
    /// screen on the next model, without rebuilding the modules.
    let mainView (state: State) (dispatch: Msg -> unit) : Element =
        Palette.syncFor state

        let fullscreen =
            match state.Mode, state.Navigation.Current with
            | Initializing, _ -> true
            | _, (Route.Loading | Route.Setup) -> true
            | InGame _, Route.Match(_, (MatchPhase.Live | MatchPhase.Replay)) -> true
            | _ -> false

        let content = page state state.Navigation.Current dispatch

        if fullscreen then
            content
        else
            Shell.view state content dispatch
