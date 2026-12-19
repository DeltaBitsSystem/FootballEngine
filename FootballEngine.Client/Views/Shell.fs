namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.Views.Ui
open Fenix.Icons

module Shell =

    let private tr key = Localization.resolve key []

    let private leagueLine (gs: GameState) =
        match ClubIdentity.leagueStanding gs gs.UserClubId with
        | Some(league, Some position) ->
            Localization.resolve TranslationKey.JobsLeaguePlace [ "position", string position; "name", league ]
        | Some(league, None) -> league
        | None -> ""

    let private userLeagueId (gs: GameState) =
        gs.Competitions
        |> Map.toList
        |> List.map snd
        |> List.tryFind (fun c ->
            match c.Type with
            | NationalLeague _ -> List.contains gs.UserClubId c.ClubIds
            | _ -> false)
        |> Option.map _.Id

    let private clubCard (gs: GameState) (dispatch: Msg -> unit) : Element =
        let kit = ClubIdentity.kitOf gs gs.UserClubId
        let leagueText = leagueLine gs

        let leagueElement =
            match userLeagueId gs with
            | Some compId when leagueText <> "" ->
                Ui.competitionLink leagueText compId (Palette.body 12f Palette.textSub) dispatch []
            | _ -> label (Palette.body 12f Palette.textSub) leagueText [ textMaxLines 1 ]

        hstack
            [ widthFill
              padding 12f
              gap 12f
              cornerRadius 7f
              align Align.Center
              background (fill Palette.bgCard)
              borderLeft
                  { Width = 4f
                    Color = Palette.color kit.Primary }
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> dispatch (Navigate Route.Home)) ]
            [ Ui.crest kit 44f
              vstack
                  [ gap 2f; flex 1f ]
                  [ Ui.clubLink
                        (Formatters.clubName gs gs.UserClubId)
                        gs.UserClubId
                        (Palette.display 22f Palette.textMain)
                        dispatch
                        []
                    leagueElement ] ]

    let private unemployedCard (gs: GameState) (dispatch: Msg -> unit) : Element =
        hstack
            [ widthFill
              padding 12f
              gap 8f
              cornerRadius 7f
              align Align.Center
              background (fill Palette.bgCard)
              border (stroke Palette.borderLight)
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> dispatch (Navigate Route.Home)) ]
            [ vstack
                  [ gap 0f; flex 1f ]
                  [ label (Palette.display 20f Palette.textMain) (GameState.userManagerName gs) []
                    label (Palette.body 12f Palette.warning) (tr TranslationKey.NoClub) []
                    label
                        (Palette.body 12f Palette.textSub)
                        (Localization.resolve TranslationKey.FormerClub [ "club", Formatters.clubName gs gs.UserClubId ])
                        [ textMaxLines 1 ] ] ]

    let private sidebarNav (state: State) (dispatch: Msg -> unit) : Element =
        let game, employed =
            match state.Mode with
            | InGame(gs, Employed _) -> Some gs, true
            | InGame(gs, NotEmployed) -> Some gs, false
            | _ -> None, false

        let current = Navigation.destinationOf state.Navigation.Current

        let navItem (item: Navigation.NavItem) : Element option =
            match game with
            | None -> None
            | Some gs ->
                Navigation.target gs item.Destination
                |> Option.filter (Route.canNavigate employed)
                |> Option.map (fun route ->
                    let badge =
                        match item.Destination with
                        | Navigation.Inbox -> Some(GameState.unreadInboxCount gs)
                        | _ -> None

                    Ui.navItem item.Icon (tr item.Label) (current = Some item.Destination) badge (fun () ->
                        dispatch (Navigate route)))

        let sections =
            [ for section in Navigation.menuSections do
                  let items = section.Items |> List.choose navItem

                  if not items.IsEmpty then
                      yield Ui.sectionTitle (tr section.Title)
                      yield! items ]

        vstack
            [ width 240f
              shrink 0f
              heightFill
              background (fill Palette.bgSidebar)
              gap 1f ]
            [ hstack
                  [ widthFill; padding 14f; align Align.Center ]
                  [ match game, state.Mode with
                    | Some gs, InGame(_, NotEmployed) -> unemployedCard gs dispatch
                    | Some gs, _ -> clubCard gs dispatch
                    | None, _ -> Ui.displayColor "Football Engine" 22.0 Palette.textMain [] ]
              divider
              ScrollContainer.create (Palette.uiTheme ()) [ widthFill; flex 1f; padding 10f; gap 1f ] sections
              divider
              vstack
                  [ padding 10f; gap 1f ]
                  [ match navItem Navigation.settingsItem with
                    | Some element -> element
                    | None -> hstack [ height 0f ] []
                    label (Palette.body 10.5f Palette.textFaint) "Football Engine" [ paddingLeft 14f ] ] ]

    let private saveStatus (status: SaveStatus) =
        match status with
        | SaveIdle -> Localization.resolve TranslationKey.DraftNotSaved [], Palette.warning
        | Saving _ -> Localization.resolve TranslationKey.SaveStatusSaving [], Palette.warning
        | Saved _ -> Localization.resolve TranslationKey.SaveStatusSaved [], Palette.success
        | SaveFailed _ -> Localization.resolve TranslationKey.SaveStatusError [], Palette.danger

    let private competitionName (gs: GameState) =
        gs.Competitions
        |> Map.toSeq
        |> Seq.tryPick (fun (_, competition) ->
            match competition.Type, competition.Country with
            | NationalLeague(LeagueLevel 0, _), Some country when
                country = gs.PrimaryCountry && List.contains gs.UserClubId competition.ClubIds
                ->
                Some competition.Name
            | _ -> None)
        |> Option.defaultValue ""

    let private header (state: State) (dispatch: Msg -> unit) : Element =
        let game =
            match state.Mode with
            | InGame(gs, _) -> Some gs
            | _ -> None

        let dayText, seasonText =
            match game with
            | Some gs ->
                let day = gs.CurrentDate.ToString("dddd d MMMM", Localization.culture ())

                let competition = competitionName gs

                let season =
                    [ string gs.CurrentDate.Year; competition ]
                    |> List.filter (fun part -> part <> "")
                    |> String.concat " · "

                day, season
            | None -> "", ""

        let saveText, saveColor = saveStatus state.SaveStatus
        let canContinue = CareerJourneyText.canContinue state

        // One primary action in the whole shell: prepare the match, return to it, or
        // advance the calendar to the next event instead of making the manager click a day at a time.
        let actionLabel, actionMessage =
            match CareerFlow.continuation state with
            | CareerFlow.AdvanceDay _ ->
                (Localization.resolve TranslationKey.AdvanceNextEvent []).ToUpperInvariant(), SimMsg AdvanceToNextEvent
            | _ -> (CareerJourneyText.continueLabel state).ToUpperInvariant(), SimMsg ContinueCareer

        hstack
            [ widthFill
              shrink 0f
              height 88f
              paddingHorizontal 24f
              gap 16f
              align Align.Center
              background (fill Palette.bgMain) ]
            [ vstack
                  [ gap 1f; flex 1f ]
                  [ Ui.displayColor dayText 30.0 Palette.textMain [ textMaxLines 1 ]
                    label (Palette.body 11.5f Palette.textMuted) seasonText [ textMaxLines 1 ] ]
              TextInput.create
                  (Palette.uiTheme ())
                  state.GlobalSearchQuery
                  (tr TranslationKey.SearchPlaceholder)
                  [ width 260f
                    shrink 0f
                    height 38f
                    textStyle (Palette.body 13f Palette.textMain) ]
                  (fun query -> dispatch (SearchGlobal query))
              hstack
                  [ gap 8f; shrink 0f; align Align.Center ]
                  [ Ui.iconOnlyButtonTip IconKind.ChevronLeft 36f Palette.textSub (tr TranslationKey.Back) (fun () ->
                        dispatch GoBack)
                    Ui.iconOnlyButtonTip
                        IconKind.ChevronRight
                        36f
                        Palette.textSub
                        (tr TranslationKey.Forward)
                        (fun () -> dispatch GoForward)
                    if state.SaveStatus <> SaveIdle then
                        label (Palette.body 11.5f saveColor) saveText []
                    Ui.secondaryButton (tr TranslationKey.ManualSave) None (fun () ->
                        if state.IsProcessing then
                            ()
                        else
                            dispatch (PersistenceMsg SaveCurrent)) ]
              Ui.primaryButtonWithState
                  actionLabel
                  None
                  (if canContinue && not state.IsProcessing then
                       Ui.ControlState.Default
                   else
                       Ui.ControlState.Disabled(tr TranslationKey.DisabledTitle))
                  (fun () -> dispatch actionMessage) ]

    /// The shell around a page. `dispatch` is applied to both the shell controls and the page.
    let view (state: State) (page: Element) (dispatch: Msg -> unit) : Element =
        let main =
            vstack [ flex 1f; heightFill; gap 0f ] [ header state dispatch; divider; page ]

        hstack
            [ widthFill; heightFill; background (fill Palette.bgMain) ]
            [ sidebarNav state dispatch
              hstack [ width 1f; heightFill; background (fill Palette.border) ] []
              main ]
