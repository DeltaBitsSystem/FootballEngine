namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open Fenix.Icons
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.Settings
open FootballEngine.Views.Ui

module Shell =

    let private tr key = Localization.resolve key []

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private themeDisplayName (preset: ThemePreset) =
        match preset with
        | ThemePreset.StadiumNight -> "Stadium Night"
        | ThemePreset.TacticalSlate -> "Tactical Slate"
        | ThemePreset.FloodlitPitch -> "Floodlit Pitch"
        | ThemePreset.MatchdayPaper -> "Matchday Paper"
        | ThemePreset.StudioLight -> "Studio Light"
        | ThemePreset.ClubAdaptive -> es' "Colores del club" "Club Adaptive"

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

    let private clubCard (gs: GameState) (collapsed: bool) (dispatch: Msg -> unit) : Element =
        let kit = ClubIdentity.kitOf gs gs.UserClubId
        let clubName = Formatters.clubName gs gs.UserClubId

        if collapsed then
            hstack
                [ widthFill
                  paddingVertical 4f
                  justify Justify.Center
                  align Align.Center
                  tooltip clubName
                  cursor Fenix.Platform.Cursor.Hand
                  onClick (fun () -> dispatch (Navigate(Route.Club gs.UserClubId))) ]
                [ Ui.crest kit 34f ]
        else
            let leagueText = leagueLine gs

            let leagueElement =
                match userLeagueId gs with
                | Some compId when leagueText <> "" ->
                    Ui.competitionLink leagueText compId (Palette.body 12f Palette.textSub) dispatch []
                | _ -> label (Palette.body 12f Palette.textSub) leagueText [ textMaxLines 1 ]

            vstack
                [ widthFill
                  gap 7f
                  paddingVertical 4f
                  cursor Fenix.Platform.Cursor.Hand
                  onClick (fun () -> dispatch (Navigate(Route.Club gs.UserClubId))) ]
                [ Ui.scarf kit clubName 42f 20f []
                  hstack [ widthFill; justify Justify.Center ] [ leagueElement ] ]

    let private unemployedCard (gs: GameState) (collapsed: bool) (dispatch: Msg -> unit) : Element =
        if collapsed then
            hstack
                [ widthFill
                  height 36f
                  justify Justify.Center
                  align Align.Center
                  tooltip (GameState.userManagerName gs)
                  cursor Fenix.Platform.Cursor.Hand
                  onClick (fun () -> dispatch (Navigate Route.Home)) ]
                [ UiIcons.draw IconKind.Tie 20f Palette.warning ]
        else
            hstack
                [ widthFill
                  padding 10f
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
                            (Localization.resolve
                                TranslationKey.FormerClub
                                [ "club", Formatters.clubName gs gs.UserClubId ])
                            [ textMaxLines 1 ] ] ]

    let private sidebarNav (state: State) (dispatch: Msg -> unit) : Element =
        let collapsed = state.SidebarCollapsed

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

                    Ui.navItemCompact
                        item.Icon
                        (tr item.Label)
                        (current = Some item.Destination)
                        badge
                        collapsed
                        (fun () -> dispatch (Navigate route))
                    |> fun row ->
                        match Navigation.Shortcuts.ofPage item.Destination with
                        | Some chord -> shortcut chord row
                        | None -> row)

        let sections =
            [ for section in Navigation.menuSections do
                  let items = section.Items |> List.choose navItem

                  if not items.IsEmpty then
                      if collapsed then
                          yield
                              vstack
                                  [ widthFill; paddingVertical 4f; paddingHorizontal 10f ]
                                  [ hstack [ widthFill; height 1f; background (fill Palette.border) ] [] ]
                      else
                          yield
                              Label.overline
                                  (tr section.Title)
                                  [ textColor _.Dim; paddingTop 8f; paddingBottom 2f; paddingLeft 12f ]

                      yield! items ]

        let sidebarWidth = if collapsed then 64f else 232f
        let padH = if collapsed then 8f else 10f

        let collapseTip =
            if collapsed then
                es' "Expandir barra lateral (Ctrl+B)" "Expand sidebar (Ctrl+B)"
            else
                es' "Plegar barra lateral (Ctrl+B)" "Collapse sidebar (Ctrl+B)"

        let collapseToggle =
            hstack
                [ widthFill
                  height 30f
                  paddingHorizontal (if collapsed then 0f else 10f)
                  gap 8f
                  cornerRadius 6f
                  align Align.Center
                  justify (if collapsed then Justify.Center else Justify.Start)
                  tooltip collapseTip
                  cursor Fenix.Platform.Cursor.Hand
                  shortcut Navigation.Shortcuts.toggleSidebar
                  onClick (fun () -> dispatch ToggleSidebar) ]
                [ UiIcons.draw IconKind.LayoutSidebar 16f Palette.textMuted
                  if not collapsed then
                      label (Palette.body 12f Palette.textMuted) (es' "Plegar barra" "Collapse") [ flex 1f ]
                      Ui.keycap "Ctrl+B" ]

        vstack
            [ width sidebarWidth
              shrink 0f
              heightFill
              background (fill Palette.bgSidebar)
              gap 1f ]
            [ hstack
                  [ widthFill; padding (if collapsed then 10f else 12f); align Align.Center ]
                  [ match game, state.Mode with
                    | Some gs, InGame(_, NotEmployed) -> unemployedCard gs collapsed dispatch
                    | Some gs, _ -> clubCard gs collapsed dispatch
                    | None, _ ->
                        if collapsed then
                            UiIcons.draw IconKind.BallFootball 22f Palette.accent
                        else
                            Label.title "Football Engine" [ fontSize 22f; foreground Palette.textMain ] ]
              Divider.horizontal []
              ScrollContainer.create [ widthFill; flex 1f; paddingHorizontal padH; paddingVertical 2f; gap 1f ] sections
              Divider.horizontal []
              vstack
                  [ paddingHorizontal padH; paddingVertical 6f; gap 2f ]
                  [ yield! navItem Navigation.settingsItem |> Option.toList; collapseToggle ] ]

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

        let actionLabel, actionMessage =
            match CareerFlow.continuation state with
            | CareerFlow.AdvanceDay _ ->
                (Localization.resolve TranslationKey.AdvanceNextEvent []).ToUpperInvariant(), SimMsg AdvanceToNextEvent
            | _ -> (CareerJourneyText.continueLabel state).ToUpperInvariant(), SimMsg ContinueCareer

        let currentTheme = themeDisplayName state.Settings.Appearance.Theme

        let densityLabel =
            if Palette.isCompact () then
                es' "Densidad: Compacta (clic para Cómoda)" "Density: Compact (click for Comfortable)"
            else
                es' "Densidad: Cómoda (clic para Compacta)" "Density: Comfortable (click for Compact)"

        let commandBar =
            hstack
                // It gives way in a narrow window, so the date beside it is always whole.
                [ flex 1f
                  minWidth 90f
                  maxWidth 300f
                  height 36f
                  paddingHorizontal 12f
                  gap 8f
                  cornerRadius 8f
                  align Align.Center
                  background (fill Palette.bgSubtle)
                  border (stroke Palette.border)
                  cursor Fenix.Platform.Cursor.Hand
                  tooltip (
                      es' "Paleta de comandos y búsqueda rápida (Ctrl+K)" "Command palette & quick search (Ctrl+K)"
                  )
                  shortcut Navigation.Shortcuts.commandPalette
                  onClick (fun () -> dispatch (CommandPaletteMsg OpenPalette)) ]
                [ UiIcons.draw IconKind.Search 15f Palette.textMuted
                  label
                      (Palette.body 12.5f Palette.textDim)
                      (es' "Buscar o ejecutar…" "Search or run…")
                      [ flex 1f; textMaxLines 1 ]
                  Ui.keycap "Ctrl+K" ]

        let iconTool (tip: string) (icon: IconKind) (extraProps: Prop list) (action: unit -> unit) =
            Button.icon
                tip
                (UiIcons.glyph icon)
                ([ width 34f; height 34f; foreground Palette.textSub; onClick action ]
                 @ extraProps)

        let vSep =
            hstack
                [ width 9f; height 20f; justify Justify.Center ]
                [ hstack [ width 1f; heightFill; background (fill Palette.border) ] [] ]

        hstack
            [ widthFill
              shrink 0f
              height 64f
              paddingHorizontal 20f
              gap 14f
              align Align.Center
              background (fill Palette.bgMain) ]
            [ vstack
                  [ gap 0f; shrink 0f ]
                  [ Label.title dayText [ fontSize 24f; foreground Palette.textMain; textMaxLines 1 ]
                    label (Palette.body 11.5f Palette.textMuted) seasonText [ textMaxLines 1 ] ]
              // Keeps the search and the tools to the right once the search has its full width.
              hstack [ flex 0.1f ] []
              commandBar
              hstack
                  [ gap 4f; shrink 0f; align Align.Center ]
                  [ iconTool
                        (tr TranslationKey.Back)
                        IconKind.ChevronLeft
                        [ shortcut Navigation.Shortcuts.back ]
                        (fun () -> dispatch GoBack)
                    iconTool
                        (tr TranslationKey.Forward)
                        IconKind.ChevronRight
                        [ shortcut Navigation.Shortcuts.forward ]
                        (fun () -> dispatch GoForward)
                    vSep
                    iconTool
                        (es' $"Tema: {currentTheme} (clic para cambiar)" $"Theme: {currentTheme} (click to cycle)")
                        IconKind.Palette
                        []
                        (fun () -> dispatch CycleThemePreset)
                    iconTool
                        densityLabel
                        (if Palette.isCompact () then
                             IconKind.List
                         else
                             IconKind.ListDetails)
                        []
                        (fun () -> dispatch ToggleUiDensity)
                    iconTool
                        (es' "Atajos de teclado (Shift+?)" "Keyboard shortcuts (Shift+?)")
                        IconKind.Keyboard
                        [ shortcut Navigation.Shortcuts.shortcutsHelp ]
                        (fun () -> dispatch ToggleShortcutsHelp)
                    vSep
                    match state.Update with
                    | UpdateAvailable release ->
                        Button.secondary
                            $"{release.Tag} ↑"
                            [ tooltip (es' $"Actualización {release.Tag} disponible" $"Update {release.Tag} available")
                              onClick (fun () -> dispatch (Navigate Route.Settings)) ]
                    | UpdateReadyToInstall(release, _) ->
                        Button.primary
                            (es' $"Instalar {release.Tag}" $"Install {release.Tag}")
                            [ onClick (fun () -> dispatch (Navigate Route.Settings)) ]
                    | _ -> ()
                    if state.SaveStatus <> SaveIdle then
                        label (Palette.body 11.5f saveColor) saveText [ paddingRight 4f ]
                    Button.secondary
                        (tr TranslationKey.ManualSave)
                        [ shortcut Navigation.Shortcuts.save
                          onClick (fun () ->
                              if not state.IsProcessing then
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
                      paddingHorizontal 20f
                      paddingVertical 10f
                      align Align.Center
                      background (fill (Palette.accentAlt.WithOpacity(if Palette.isDark () then 0.12f else 0.09f)))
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

    // ---- Floating Command Palette (`Ctrl+K` / `Ctrl+F`) ----

    let private categoryIcon (cat: CommandPalette.CommandCategory) : IconKind =
        match cat with
        | CommandPalette.CommandCategory.Recent -> IconKind.ClockHour4
        | CommandPalette.CommandCategory.Action -> IconKind.Bolt
        | CommandPalette.CommandCategory.Page -> IconKind.LayoutGrid
        | CommandPalette.CommandCategory.Player -> IconKind.User
        | CommandPalette.CommandCategory.Club -> IconKind.Shield
        | CommandPalette.CommandCategory.Competition -> IconKind.Trophy
        | CommandPalette.CommandCategory.Staff -> IconKind.Tie
        | CommandPalette.CommandCategory.Inbox -> IconKind.Mail

    let private withModalFlags (modalKey: string) (onClose: unit -> unit) (el: Element) : Element =
        { el with
            Key = Some modalKey
            Extra = el.Extra.Add(Dialog.ModalKey, box true)
            OnKeyDown =
                Some(fun k _ ->
                    if k = Fenix.Platform.Escape then
                        onClose ()) }

    let private commandPaletteModal (state: State) (dispatch: Msg -> unit) : Element =
        let items = CommandPalette.search state
        let selectedIdx = min state.CommandPalette.SelectedIndex (max 0 (items.Length - 1))

        let close () =
            dispatch (CommandPaletteMsg ClosePalette)

        let rawInput =
            TextInput.create
                state.CommandPalette.Query
                (es'
                    "Buscá jugadores, clubes, ligas, pantallas o acciones…"
                    "Search players, clubs, leagues, pages, or actions…")
                [ key "command-palette.input"
                  flex 1f
                  height 36f
                  textStyle (Palette.body 14f Palette.textMain)
                  onSubmit (fun () -> dispatch (CommandPaletteMsg ExecuteSelected)) ]
                (fun query -> dispatch (CommandPaletteMsg(SetQuery query)))

        let searchInput =
            { rawInput with
                OnKeyDown =
                    Some(fun k m ->
                        match k with
                        | Fenix.Platform.ArrowDown -> dispatch (CommandPaletteMsg(MoveSelection 1))
                        | Fenix.Platform.ArrowUp -> dispatch (CommandPaletteMsg(MoveSelection -1))
                        | Fenix.Platform.Escape -> close ()
                        | _ -> rawInput.OnKeyDown |> Option.iter (fun prev -> prev k m)) }

        let resultRows =
            if items.IsEmpty then
                [ hstack
                      [ widthFill; padding 28f; justify Justify.Center ]
                      [ label
                            (Palette.body 13f Palette.textMuted)
                            (es' "Sin resultados para esa búsqueda." "No matching results.")
                            [] ] ]
            else
                let mutable lastCat: CommandPalette.CommandCategory option = None

                [ for idx, item in items |> List.indexed do
                      if lastCat <> Some item.Category then
                          lastCat <- Some item.Category

                          yield
                              hstack
                                  [ widthFill; paddingHorizontal 14f; paddingTop 8f; paddingBottom 3f ]
                                  [ label
                                        (Palette.bodyBold 10.5f Palette.textDim)
                                        ((CommandPalette.categoryLabel item.Category).ToUpperInvariant())
                                        [] ]

                      let isSelected = idx = selectedIdx

                      let rowBg =
                          if isSelected then
                              Palette.accent.WithOpacity(if Palette.isDark () then 0.16f else 0.11f)
                          else
                              Color.Transparent

                      yield
                          hstack
                              [ widthFill
                                paddingHorizontal 12f
                                paddingVertical 8f
                                gap 10f
                                cornerRadius 6f
                                align Align.Center
                                background (fill rowBg)
                                cursor Fenix.Platform.Cursor.Hand
                                key ("cmd." + item.Id)
                                onClick (fun () -> dispatch (CommandPaletteMsg(Execute(item.Id, item.Action)))) ]
                              [ hstack
                                    [ width 3f
                                      height 20f
                                      cornerRadius 1.5f
                                      background (fill (if isSelected then Palette.accent else Color.Transparent)) ]
                                    []
                                UiIcons.draw
                                    (categoryIcon item.Category)
                                    16f
                                    (if isSelected then Palette.accent else Palette.textMuted)
                                vstack
                                    [ flex 1f; gap 1f ]
                                    [ label
                                          ((if isSelected then Palette.bodyBold else Palette.body)
                                              13.5f
                                              Palette.textMain)
                                          item.Title
                                          [ textMaxLines 1 ]
                                      label (Palette.body 11.5f Palette.textMuted) item.Subtitle [ textMaxLines 1 ] ]
                                match item.Badge with
                                | Some badgeText ->
                                    hstack
                                        [ paddingHorizontal 7f
                                          paddingVertical 2f
                                          cornerRadius 4f
                                          background (fill Palette.bgElevated) ]
                                        [ label (Palette.monoBold 10.5f Palette.accent) badgeText [] ]
                                | None -> ()
                                match item.ShortcutHint with
                                | Some hint -> Ui.keycap hint
                                | None -> () ] ]

        let scrim = Color.rgba 0uy 0uy 0uy (if Palette.isDark () then 155uy else 95uy)

        let card =
            vstack
                [ width 620f
                  maxHeight 520f
                  cornerRadius 12f
                  overflow Overflow.Hidden
                  background (fill Palette.bgCard)
                  border
                      { Width = 1.5f
                        Color = Palette.borderStrong }
                  onClick (fun () -> ()) ]
                [ hstack
                      [ widthFill
                        paddingHorizontal 14f
                        paddingVertical 10f
                        gap 10f
                        align Align.Center
                        borderBottom (stroke Palette.border) ]
                      [ UiIcons.draw IconKind.Search 18f Palette.accent
                        searchInput
                        Ui.keycap "Esc" ]
                  ScrollContainer.create [ widthFill; flex 1f; padding 6f; gap 2f ] resultRows
                  hstack
                      [ widthFill
                        paddingHorizontal 14f
                        paddingVertical 8f
                        gap 14f
                        align Align.Center
                        background (fill Palette.bgSubtle)
                        borderTop (stroke Palette.border) ]
                      [ hstack
                            [ gap 6f; align Align.Center ]
                            [ Ui.keycap "↑↓"
                              label (Palette.body 11f Palette.textMuted) (es' "navegar" "navigate") [] ]
                        hstack
                            [ gap 6f; align Align.Center ]
                            [ Ui.keycap "Enter"
                              label (Palette.body 11f Palette.textMuted) (es' "abrir / ejecutar" "open / run") [] ]
                        hstack
                            [ gap 6f; align Align.Center ]
                            [ Ui.keycap "Esc"
                              label (Palette.body 11f Palette.textMuted) (es' "cerrar" "close") [] ] ] ]

        vstack
            [ widthFill
              heightFill
              align Align.Center
              paddingTop 72f
              background (fill scrim)
              onClick close ]
            [ card ]
        |> withModalFlags "command-palette.modal" close

    // ---- Floating Keyboard Shortcuts Reference (`Shift+?`) ----

    let private shortcutsHelpModal (dispatch: Msg -> unit) : Element =
        let close () = dispatch ToggleShortcutsHelp

        let bindingRow (desc: string) (keys: string list) =
            hstack
                [ widthFill
                  paddingVertical 6f
                  gap 8f
                  align Align.Center
                  borderBottom (stroke (Palette.border.WithOpacity 0.6f)) ]
                [ label (Palette.body 12.5f Palette.textSub) desc [ flex 1f; textMaxLines 1 ]
                  hstack [ gap 4f; shrink 0f ] [ for k in keys -> Ui.keycap k ] ]

        let group (title: string) (rows: Element list) =
            vstack
                [ flex 1f; gap 2f ]
                (label (Palette.bodyBold 11f Palette.accent) (title.ToUpperInvariant()) [ paddingBottom 4f ]
                 :: rows)

        let scrim = Color.rgba 0uy 0uy 0uy (if Palette.isDark () then 155uy else 95uy)

        let card =
            vstack
                [ width 680f
                  maxHeight 520f
                  cornerRadius 12f
                  overflow Overflow.Hidden
                  background (fill Palette.bgCard)
                  border
                      { Width = 1.5f
                        Color = Palette.borderStrong }
                  onClick (fun () -> ()) ]
                [ hstack
                      [ widthFill
                        paddingHorizontal 18f
                        paddingVertical 12f
                        gap 10f
                        align Align.Center
                        background (fill Palette.bgSubtle)
                        borderBottom (stroke Palette.border) ]
                      [ UiIcons.draw IconKind.Keyboard 18f Palette.accent
                        label
                            (Palette.display 20f Palette.textMain)
                            (es' "ATAJOS DE TECLADO" "KEYBOARD SHORTCUTS")
                            [ flex 1f ]
                        Ui.keycap "Esc"
                        Button.icon
                            (es' "Cerrar" "Close")
                            (UiIcons.glyph IconKind.X)
                            [ width 28f; height 28f; onClick close ] ]
                  hstack
                      [ widthFill; padding 18f; gap 24f; align Align.Start ]
                      [ group
                            (es' "Comandos globales" "Global commands")
                            [ bindingRow (es' "Paleta de comandos" "Command palette") [ "Ctrl+K"; "Ctrl+F" ]
                              bindingRow (es' "Avanzar / Continuar" "Advance / Continue") [ "Ctrl+Enter" ]
                              bindingRow (es' "Guardar carrera" "Save career") [ "Ctrl+S" ]
                              bindingRow (es' "Plegar barra lateral" "Toggle sidebar") [ "Ctrl+B" ]
                              bindingRow (es' "Atrás / Adelante" "Back / Forward") [ "Alt+←"; "Alt+→" ]
                              bindingRow (es' "Cerrar modal o detalle" "Close modal or detail") [ "Esc" ]
                              bindingRow (es' "Esta ayuda" "This cheat sheet") [ "Shift+?" ] ]
                        group
                            (es' "Navegación y listas" "Navigation & lists")
                            [ bindingRow
                                  (es' "Mover selección arriba / abajo" "Move selection up / down")
                                  [ "↑ / ↓"; "J / K" ]
                              bindingRow (es' "Cambiar pestaña" "Switch tab") [ "["; "]" ]
                              bindingRow (es' "Pantallas principales" "Core pages") [ "Alt+1 … Alt+9" ]
                              bindingRow (es' "Pausar / Reanudar partido" "Pause / Resume match") [ "Space" ] ] ] ]

        vstack
            [ widthFill
              heightFill
              align Align.Center
              justify Justify.Center
              background (fill scrim)
              onClick close ]
            [ card ]
        |> withModalFlags "shortcuts-help.modal" close

    /// The shell around a page. `dispatch` is applied to both the shell controls and the page.
    let view (state: State) (page: Element) (dispatch: Msg -> unit) : Element =
        let main =
            vstack
                [ flex 1f; heightFill; gap 0f ]
                [ header state dispatch
                  Divider.horizontal []
                  yield! lessonStrip state dispatch |> Option.toList
                  page ]

        let shellBody =
            hstack
                [ widthFill; heightFill; background (fill Palette.bgMain) ]
                [ // Hidden secondary shortcuts: Ctrl+F opens Command Palette; Esc closes modals or clears detail selection.
                  Ui.shortcutAnchor Navigation.Shortcuts.search (fun () -> dispatch (CommandPaletteMsg OpenPalette))
                  Ui.shortcutAnchor Navigation.Shortcuts.escape (fun () -> dispatch HandleEscape)
                  sidebarNav state dispatch
                  hstack [ width 1f; heightFill; background (fill Palette.border) ] []
                  main ]

        if state.CommandPalette.IsOpen then
            overlay [ widthFill; heightFill ] [ shellBody; commandPaletteModal state dispatch ]
        elif state.ShortcutsHelpOpen then
            overlay [ widthFill; heightFill ] [ shellBody; shortcutsHelpModal dispatch ]
        else
            shellBody
