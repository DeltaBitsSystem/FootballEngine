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

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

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
                        dispatch (Navigate route))
                    |> fun row ->
                        match Navigation.Shortcuts.ofPage item.Destination with
                        | Some chord -> shortcut chord row
                        | None -> row)

        let sections =
            [ for section in Navigation.menuSections do
                  let items = section.Items |> List.choose navItem

                  if not items.IsEmpty then
                      yield
                          Label.overline
                              (tr section.Title)
                              [ textColor _.Dim; paddingTop 8f; paddingBottom 2f; paddingLeft 12f ]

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
                    | None, _ -> Label.title "Football Engine" [ fontSize 22f; foreground Palette.textMain ] ]
              Divider.horizontal []
              // Every page of the menu is in sight at 720 pixels of height, the smallest window the game supports.
              ScrollContainer.create [ widthFill; flex 1f; paddingHorizontal 10f; paddingVertical 2f; gap 1f ] sections
              Divider.horizontal []
              vstack
                  [ paddingHorizontal 10f; paddingVertical 6f ]
                  [ yield! navItem Navigation.settingsItem |> Option.toList ] ]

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
                  [ Label.title dayText ([ fontSize 30f; foreground Palette.textMain ] @ [ textMaxLines 1 ])
                    label (Palette.body 11.5f Palette.textMuted) seasonText [ textMaxLines 1 ] ]
              TextInput.create
                  state.GlobalSearchQuery
                  (tr TranslationKey.SearchPlaceholder)
                  [ width 260f
                    shrink 0f
                    height 38f
                    shortcut Navigation.Shortcuts.search
                    textStyle (Palette.body 13f Palette.textMain) ]
                  (fun query -> dispatch (SearchGlobal query))
              hstack
                  [ gap 8f; shrink 0f; align Align.Center ]
                  [ Button.icon
                        (tr TranslationKey.Back)
                        (UiIcons.glyph IconKind.ChevronLeft)
                        [ width 36f
                          height 36f
                          foreground Palette.textSub
                          shortcut Navigation.Shortcuts.back
                          onClick (fun () -> dispatch GoBack) ]
                    Button.icon
                        (tr TranslationKey.Forward)
                        (UiIcons.glyph IconKind.ChevronRight)
                        [ width 36f
                          height 36f
                          foreground Palette.textSub
                          shortcut Navigation.Shortcuts.forward
                          onClick (fun () -> dispatch GoForward) ]
                    if state.SaveStatus <> SaveIdle then
                        label (Palette.body 11.5f saveColor) saveText []
                    Button.secondary
                        (tr TranslationKey.ManualSave)
                        [ shortcut Navigation.Shortcuts.save
                          onClick (fun () ->
                              if state.IsProcessing then
                                  ()
                              else
                                  dispatch (PersistenceMsg SaveCurrent)) ] ]
              Button.primary
                  actionLabel
                  (if canContinue && not state.IsProcessing then
                       [ shortcut Navigation.Shortcuts.next
                         onClick (fun () -> dispatch actionMessage) ]
                   else
                       [ disabledBecause (tr TranslationKey.DisabledTitle) ]) ]

    /// Above the page, never over it: a lesson that covers what it explains teaches nothing.
    let private lessonStrip (state: State) (dispatch: Msg -> unit) : Element option =
        match state.Mode with
        | InGame(gs, _) ->
            Lessons.forPage state.Settings.Lessons gs state.Navigation.Current
            |> Option.map (fun lesson ->
                let change next =
                    dispatch (SettingsMsg(UpdateGlobal next))

                hstack
                    [ widthFill
                      shrink 0f
                      gap 14f
                      paddingHorizontal 24f
                      paddingVertical 10f
                      align Align.Center
                      background (fill (Palette.accentAlt.WithOpacity 0.12f))
                      borderBottom (stroke Palette.border) ]
                    [ UiIcons.draw IconKind.InfoCircle 20f Palette.accentAlt
                      vstack
                          [ gap 2f; flex 1f ]
                          [ label (Palette.bodyBold 13.5f Palette.textMain) lesson.Title [ textWrap true; widthFill ]
                            label (Palette.body 12.5f Palette.textSub) lesson.Text [ textWrap true; widthFill ] ]
                      hstack
                          [ gap 8f; shrink 0f; align Align.Center ]
                          [ Button.ghost
                                (es' "No mostrar más" "Stop showing these")
                                [ onClick (fun () -> change (Lessons.turn false)) ]
                            Button.secondary
                                (es' "Entendido" "Got it")
                                [ onClick (fun () -> change (Lessons.read lesson)) ] ] ])
        | _ -> None

    /// The shell around a page. `dispatch` is applied to both the shell controls and the page.
    let view (state: State) (page: Element) (dispatch: Msg -> unit) : Element =
        let main =
            vstack
                [ flex 1f; heightFill; gap 0f ]
                [ header state dispatch
                  Divider.horizontal []
                  yield! lessonStrip state dispatch |> Option.toList
                  page ]

        hstack
            [ widthFill; heightFill; background (fill Palette.bgMain) ]
            [ sidebarNav state dispatch
              hstack [ width 1f; heightFill; background (fill Palette.border) ] []
              main ]
