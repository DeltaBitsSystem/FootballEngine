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
open FootballEngine.Data
open FootballEngine.Routing
open FootballEngine.Settings
open FootballEngine.Views.Ui

/// Every option here changes something the player can see. A change applies at once and is saved as it is made.
module SettingsView =

    let private tr key = Localization.resolve key []

    let private choice (id: string) (options: (string * 'a) list) (selected: 'a) (onPick: 'a -> unit) : Element =
        ComboBox.create options (Some selected) "" [ width 240f; height 34f; key ("settings." + id) ] onPick

    let private row (title: string) (description: string) (control: Element) : Element =
        hstack
            [ widthFill
              gap 24f
              paddingHorizontal 18f
              paddingVertical 14f
              align Align.Center
              borderBottom (stroke Palette.border) ]
            [ vstack
                  [ flex 1f; gap 4f ]
                  [ label (Palette.bodyBold 14f Palette.textMain) title []
                    label (Palette.body 12f Palette.textMuted) description [ textWrap true ] ]
              hstack [ shrink 0f; align Align.Center; gap 8f ] [ control ] ]

    let private section (icon: IconKind) (title: string) (trailing: Element list) (rows: Element list) : Element =
        Panel.withHeader (Panel.header (Some(UiIcons.glyph icon)) title trailing) [] rows

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    // ---- Appearance ----

    // Curated custom accent overrides; the OKLCH engine clamps lightness per active theme so contrast stays >= AA.
    let private accents =
        [ "#E2B448"; "#38BDF8"; "#4FC3C7"; "#5DBB78"; "#B48CF2"; "#E85662" ]

    let private themeMeta (preset: ThemePreset) =
        match preset with
        | ThemePreset.StadiumNight ->
            "Stadium Night", es' "Obsidiana y oro clásico" "Obsidian slate & gold", es' "Oscuro" "Dark"
        | ThemePreset.TacticalSlate ->
            "Tactical Slate", es' "Pizarra analítica cian" "Analytical indigo & cyan", es' "Oscuro" "Dark"
        | ThemePreset.FloodlitPitch ->
            "Floodlit Pitch", es' "Césped bajo reflectores" "Turf dark & lime-gold", es' "Oscuro" "Dark"
        | ThemePreset.MatchdayPaper ->
            "Matchday Paper", es' "Editorial marfil y azul" "Editorial ivory & navy", es' "Claro" "Light"
        | ThemePreset.StudioLight ->
            "Studio Light", es' "Estudio claro esmeralda" "Clean alabaster & emerald", es' "Claro" "Light"
        | ThemePreset.ClubAdaptive ->
            es' "Colores del club" "Club Adaptive",
            es' "Se adapta a la camiseta actual" "Adapts to your club kit",
            es' "Dinámico" "Dynamic"

    let private themeCard
        (preset: ThemePreset)
        (isSelected: bool)
        (clubVariant: ThemePolarity)
        (clubPrimary: string option)
        (onPick: unit -> unit)
        : Element =
        let pal = Theme.basePaletteFor preset clubVariant clubPrimary
        let title, subtitle, polarityLabel = themeMeta preset
        let bgMain = Palette.color pal.BgMain
        let bgSidebar = Palette.color pal.BgSidebar
        let bgCard = Palette.color pal.BgCard
        let borderCol = Palette.color pal.Border
        let accentCol = Palette.color pal.Accent
        let textCol = Palette.color pal.TextMain
        let mutedCol = Palette.color pal.TextMuted

        let preview =
            hstack
                [ widthFill
                  height 58f
                  cornerRadius 6f
                  overflow Overflow.Hidden
                  background (fill bgMain)
                  border (stroke borderCol) ]
                [ // Mini sidebar
                  vstack
                      [ width 36f
                        heightFill
                        padding 6f
                        gap 5f
                        background (fill bgSidebar)
                        borderRight (stroke borderCol) ]
                      [ hstack
                            [ widthFill; height 8f; align Align.Center; gap 3f ]
                            [ hstack [ width 3f; height 8f; cornerRadius 1.5f; background (fill accentCol) ] []
                              hstack [ flex 1f; height 4f; cornerRadius 2f; background (fill textCol) ] [] ]
                        hstack
                            [ widthFill
                              height 4f
                              cornerRadius 2f
                              background (fill (mutedCol.WithOpacity 0.45f)) ]
                            []
                        hstack
                            [ width 16f
                              height 4f
                              cornerRadius 2f
                              background (fill (mutedCol.WithOpacity 0.35f)) ]
                            [] ]
                  // Mini main canvas
                  vstack
                      [ flex 1f; heightFill; padding 7f; gap 5f ]
                      [ hstack
                            [ widthFill; height 12f; align Align.Center; gap 5f ]
                            [ hstack [ flex 1f; height 5f; cornerRadius 2.5f; background (fill textCol) ] []
                              hstack [ width 22f; height 8f; cornerRadius 3f; background (fill accentCol) ] [] ]
                        hstack
                            [ widthFill; flex 1f; gap 5f ]
                            [ vstack
                                  [ flex 1f
                                    heightFill
                                    padding 5f
                                    gap 3f
                                    cornerRadius 4f
                                    background (fill bgCard)
                                    border (stroke borderCol) ]
                                  [ hstack [ width 24f; height 3.5f; cornerRadius 1.5f; background (fill accentCol) ] []
                                    hstack
                                        [ widthFill
                                          height 3.5f
                                          cornerRadius 1.5f
                                          background (fill (mutedCol.WithOpacity 0.55f)) ]
                                        [] ]
                              vstack
                                  [ flex 1f
                                    heightFill
                                    padding 5f
                                    gap 3f
                                    cornerRadius 4f
                                    background (fill bgCard)
                                    border (stroke borderCol) ]
                                  [ hstack
                                        [ width 20f
                                          height 3.5f
                                          cornerRadius 1.5f
                                          background (fill (textCol.WithOpacity 0.75f)) ]
                                        []
                                    hstack
                                        [ widthFill
                                          height 3.5f
                                          cornerRadius 1.5f
                                          background (fill (mutedCol.WithOpacity 0.45f)) ]
                                        [] ] ] ] ]

        vstack
            [ widthFill
              padding 10f
              gap 8f
              cornerRadius 8f
              background (
                  fill (
                      if isSelected then
                          Palette.accent.WithOpacity(if Palette.isDark () then 0.12f else 0.08f)
                      else
                          Palette.bgSubtle
                  )
              )
              border
                  { Width = if isSelected then 2f else 1f
                    Color = if isSelected then Palette.accent else Palette.border }
              cursor Fenix.Platform.Cursor.Hand
              key ("settings.theme." + string preset)
              onClick onPick ]
            [ preview
              vstack
                  [ widthFill; gap 2f ]
                  [ hstack
                        [ widthFill; align Align.Center; gap 6f ]
                        [ label
                              (Palette.bodyBold 12.5f (if isSelected then Palette.accent else Palette.textMain))
                              title
                              [ flex 1f; textMaxLines 1 ]
                          hstack
                              [ paddingHorizontal 6f
                                paddingVertical 2f
                                cornerRadius 4f
                                background (fill Palette.bgElevated) ]
                              [ label (Palette.bodyBold 9.5f Palette.textMuted) polarityLabel [] ] ]
                    label (Palette.body 11f Palette.textMuted) subtitle [ textMaxLines 1 ] ] ]

    let private segmented (idPrefix: string) (items: (string * 'a) list) (selected: 'a) (onPick: 'a -> unit) : Element =
        hstack
            [ gap 4f
              padding 3f
              cornerRadius 7f
              background (fill Palette.bgSubtle)
              border (stroke Palette.border) ]
            [ for textLabel, value in items ->
                  let active = value = selected

                  hstack
                      [ paddingHorizontal 12f
                        paddingVertical 6f
                        cornerRadius 5f
                        background (fill (if active then Palette.accent else Color.Transparent))
                        cursor Fenix.Platform.Cursor.Hand
                        key (idPrefix + "." + string value)
                        onClick (fun () -> onPick value) ]
                      [ label (Palette.bodyBold 12f (if active then Palette.onAccent else Palette.textSub)) textLabel [] ] ]

    let private accentPicker (selected: string option) (onPick: string option -> unit) : Element =
        hstack
            [ gap 8f; align Align.Center ]
            [ yield
                  hstack
                      [ paddingHorizontal 10f
                        paddingVertical 6f
                        cornerRadius 6f
                        background (fill (if selected.IsNone then Palette.accent else Palette.bgSubtle))
                        border (stroke (if selected.IsNone then Palette.accent else Palette.border))
                        cursor Fenix.Platform.Cursor.Hand
                        key "settings.accent.default"
                        onClick (fun () -> onPick None) ]
                      [ label
                            (Palette.bodyBold
                                11.5f
                                (if selected.IsNone then
                                     Palette.onAccent
                                 else
                                     Palette.textSub))
                            (es' "Del tema" "Theme")
                            [] ]
              for accent in accents do
                  let isSelected =
                      selected
                      |> Option.exists (fun s ->
                          System.String.Equals(accent, s, System.StringComparison.OrdinalIgnoreCase))

                  yield
                      hstack
                          [ width 28f
                            height 28f
                            cornerRadius 14f
                            padding 3f
                            border
                                { Width = 2f
                                  Color = if isSelected then Palette.textMain else Color.Transparent }
                            cursor Fenix.Platform.Cursor.Hand
                            key ("settings.accent." + accent)
                            onClick (fun () -> onPick (Some accent)) ]
                          [ hstack
                                [ widthFill
                                  heightFill
                                  cornerRadius 11f
                                  background (fill (Palette.color accent)) ]
                                [] ] ]

    let private languageNames = [ "Español", "es"; "English", "en" ]

    let private appearance (state: State) (dispatch: Msg -> unit) : Element =
        let look = state.Settings.Appearance

        let clubPrimary =
            match state.Mode with
            | InGame(gs, _) ->
                let kit = ClubIdentity.kitOf gs gs.UserClubId
                Some kit.Primary
            | _ -> None

        let update change =
            dispatch (
                SettingsMsg(
                    UpdateGlobal(fun current ->
                        { current with
                            Appearance = change current.Appearance })
                )
            )

        // Wraps with the width of the settings column: two to a row on a small window, three on a wide one.
        let themeGrid =
            autoGrid
                175f
                [ widthFill; gap 10f ]
                [ for preset in
                      [ ThemePreset.StadiumNight
                        ThemePreset.TacticalSlate
                        ThemePreset.FloodlitPitch
                        ThemePreset.MatchdayPaper
                        ThemePreset.StudioLight
                        ThemePreset.ClubAdaptive ] ->
                      themeCard preset (look.Theme = preset) look.ClubAdaptiveVariant clubPrimary (fun () ->
                          update (fun current -> { current with Theme = preset })) ]

        let gallery =
            vstack
                [ widthFill
                  paddingHorizontal 18f
                  paddingVertical 16f
                  gap 10f
                  borderBottom (stroke Palette.border) ]
                [ hstack
                      [ widthFill; align Align.Center; gap 10f ]
                      [ vstack
                            [ flex 1f; gap 3f ]
                            [ label (Palette.bodyBold 14f Palette.textMain) (es' "Tema visual" "Visual theme") []
                              label
                                  (Palette.body 12f Palette.textMuted)
                                  (es'
                                      "Seis paletas calibradas en OKLCH: tres oscuras, dos claras y una que sigue a tu club."
                                      "Six OKLCH-calibrated palettes: three dark, two light, and one adapting to your club.")
                                  [ textWrap true ] ] ]
                  themeGrid ]

        section
            IconKind.Palette
            (tr TranslationKey.SettingsAppearance)
            []
            [ gallery
              if look.Theme = ThemePreset.ClubAdaptive then
                  row
                      (es' "Polaridad del club" "Club theme polarity")
                      (es'
                          "Elegí si el tema adaptado a tu club usa superficies oscuras o claras."
                          "Choose whether your club-adapted theme uses dark or light surfaces.")
                      (segmented
                          "settings.clubPolarity"
                          [ es' "Oscuro" "Dark", ThemePolarity.Dark
                            es' "Claro" "Light", ThemePolarity.Light ]
                          look.ClubAdaptiveVariant
                          (fun polarity ->
                              update (fun current ->
                                  { current with
                                      ClubAdaptiveVariant = polarity })))
              row
                  (es' "Densidad de interfaz" "Interface density")
                  (es'
                      "Cómoda para lectura relajada; Compacta para ver más filas en plantilla, scouting y tablas."
                      "Comfortable for relaxed reading; Compact to fit more rows in squads, scouting, and tables.")
                  (segmented
                      "settings.density"
                      [ es' "Cómoda" "Comfortable", UiDensity.Comfortable
                        es' "Compacta" "Compact", UiDensity.Compact ]
                      look.Density
                      (fun density -> update (fun current -> { current with Density = density })))
              row
                  (tr TranslationKey.SettingsAccentColor)
                  (tr TranslationKey.SettingsAccentHint)
                  (accentPicker look.Accent (fun accent -> update (fun current -> { current with Accent = accent })))
              row
                  (tr TranslationKey.SettingsLanguage)
                  (tr TranslationKey.SettingsLanguageHint)
                  (choice "language" languageNames look.Language (fun code ->
                      update (fun current -> { current with Language = code })))
              row
                  (tr TranslationKey.SettingsUiScale)
                  (tr TranslationKey.SettingsUiScaleHint)
                  (choice
                      "scale"
                      (AppearanceSettings.uiScales
                       |> List.map (fun scale -> $"{int (round (scale * 100.0))} %%", scale))
                      look.UiScale
                      (fun scale -> update (fun current -> { current with UiScale = scale })))
              row
                  (tr TranslationKey.SettingsHighContrast)
                  (tr TranslationKey.SettingsHighContrastHint)
                  (Toggle.create look.HighContrast "" [ key "settings.contrast" ] (fun on ->
                      update (fun current -> { current with HighContrast = on }))) ]

    // ---- Match ----

    let private matchView (settings: GlobalSettings) (dispatch: Msg -> unit) : Element =
        let view = settings.MatchView

        let update change =
            dispatch (
                SettingsMsg(
                    UpdateGlobal(fun current ->
                        { current with
                            MatchView = change current.MatchView })
                )
            )

        let qualityName tier =
            match tier with
            | ViewerQualityTier.Low -> tr TranslationKey.SettingsQualityLow
            | ViewerQualityTier.Medium -> tr TranslationKey.SettingsQualityMedium
            | ViewerQualityTier.High -> tr TranslationKey.SettingsQualityHigh
            | ViewerQualityTier.Ultra -> tr TranslationKey.SettingsQualityUltra

        let frameRateName rate =
            match rate with
            | FrameRate.Monitor -> tr TranslationKey.SettingsFrameRateMonitor
            | FrameRate.Capped framesPerSecond -> string framesPerSecond
            | FrameRate.Unlimited -> tr TranslationKey.SettingsFrameRateUnlimited

        section
            IconKind.BallFootball
            (tr TranslationKey.SettingsMatch)
            []
            [ row
                  (tr TranslationKey.SettingsMatchPace)
                  (tr TranslationKey.SettingsMatchPaceHint)
                  (choice
                      "pace"
                      [ tr TranslationKey.MatchModeKeyMoments, KeyMoments
                        tr TranslationKey.MatchModeGoalsOnly, GoalsOnly
                        tr TranslationKey.MatchModeFullMatch, HighlightFilter.All ]
                      view.HighlightFilter
                      (fun filter ->
                          update (fun current ->
                              { current with
                                  HighlightFilter = filter })))
              row
                  (tr TranslationKey.SettingsQuality)
                  (tr TranslationKey.SettingsQualityHint)
                  (choice
                      "quality"
                      (ViewerQualityTier.all |> List.map (fun tier -> qualityName tier, tier))
                      view.ViewerQuality
                      (fun tier -> update (fun current -> { current with ViewerQuality = tier })))
              row
                  (tr TranslationKey.SettingsFrameRate)
                  (tr TranslationKey.SettingsFrameRateHint)
                  (choice
                      "frameRate"
                      (FrameRate.all |> List.map (fun rate -> frameRateName rate, rate))
                      view.FrameRate
                      (fun rate -> update (fun current -> { current with FrameRate = rate }))) ]

    // ---- Sound ----

    let private sound (settings: GlobalSettings) (dispatch: Msg -> unit) : Element =
        let update change =
            dispatch (
                SettingsMsg(
                    UpdateGlobal(fun current ->
                        { current with
                            Sound = change current.Sound })
                )
            )

        let levels =
            SoundSettings.levels
            |> List.map (fun level ->
                (if level = 0.0 then
                     tr TranslationKey.SettingsSoundOff
                 else
                     $"{int (round (level * 100.0))} %%"),
                level)

        section
            IconKind.Speakerphone
            (tr TranslationKey.SettingsSound)
            []
            [ row
                  (tr TranslationKey.SettingsSoundVolume)
                  (tr TranslationKey.SettingsSoundVolumeHint)
                  (choice "volume" levels settings.Sound.Volume (fun level ->
                      update (fun current -> { current with Volume = level })))
              row
                  (tr TranslationKey.SettingsSoundCrowd)
                  (tr TranslationKey.SettingsSoundCrowdHint)
                  (choice "crowd" levels settings.Sound.Crowd (fun level ->
                      update (fun current -> { current with Crowd = level }))) ]

    // ---- Career ----

    let difficultyName (difficulty: Difficulty) : string =
        match difficulty with
        | Difficulty.Relaxed -> tr TranslationKey.DifficultyRelaxed
        | Difficulty.Standard -> tr TranslationKey.DifficultyStandard
        | Difficulty.Demanding -> tr TranslationKey.DifficultyDemanding

    let difficultyHint (difficulty: Difficulty) : string =
        match difficulty with
        | Difficulty.Relaxed -> tr TranslationKey.DifficultyRelaxedHint
        | Difficulty.Standard -> tr TranslationKey.DifficultyStandardHint
        | Difficulty.Demanding -> tr TranslationKey.DifficultyDemandingHint

    let private career (state: State) (dispatch: Msg -> unit) : Element list =
        match state.Mode with
        | InGame _ ->
            let difficulty = state.SaveSettings.Difficulty

            [ section
                  IconKind.Tie
                  (tr TranslationKey.SettingsCareer)
                  []
                  [ row
                        (tr TranslationKey.SetupDifficulty)
                        (difficultyHint difficulty)
                        (choice
                            "difficulty"
                            (Difficulty.all |> List.map (fun level -> difficultyName level, level))
                            difficulty
                            (fun level -> dispatch (SettingsMsg(ChangeDifficulty level)))) ] ]
        | _ -> []

    // ---- Lessons and keyboard ----

    let private help (settings: GlobalSettings) (dispatch: Msg -> unit) : Element =
        let chordText (chord: KeyChord) =
            if chord = Navigation.Shortcuts.shortcutsHelp then
                "Shift+?"
            else
                KeyChord.text chord

        let keys (title: string) (chords: KeyChord list) =
            hstack
                [ widthFill
                  gap 12f
                  paddingHorizontal 18f
                  paddingVertical 8f
                  align Align.Center
                  borderBottom (stroke Palette.border) ]
                [ label (Palette.body 13f Palette.textSub) title [ flex 1f; textMaxLines 1 ]
                  hstack
                      [ gap 5f; shrink 0f; align Align.Center ]
                      [ for chord in chords -> Ui.keycap (chordText chord) ] ]

        let pageName page =
            Navigation.menuSections
            |> List.collect _.Items
            |> List.tryFind (fun item -> item.Destination = page)
            |> Option.map (fun item -> tr item.Label)
            |> Option.defaultValue ""

        section
            IconKind.InfoCircle
            (es' "Ayuda y teclado" "Help and keyboard")
            []
            [ row
                  (es' "Consejos" "Lessons")
                  (es'
                      "Unas líneas la primera vez que una página te pide decidir. Si los apagás y los volvés a prender, empiezan de nuevo."
                      "A few lines the first time a page asks you to decide. Turning them off and on again starts them over.")
                  (Toggle.create settings.Lessons.Enabled "" [ key "settings.lessons" ] (fun on ->
                      dispatch (SettingsMsg(UpdateGlobal(Lessons.turn on)))))
              keys
                  (es' "Paleta de comandos y búsqueda" "Command palette & search")
                  [ Navigation.Shortcuts.commandPalette; Navigation.Shortcuts.search ]
              keys (es' "Seguir" "Continue") [ Navigation.Shortcuts.next ]
              keys (tr TranslationKey.ManualSave) [ Navigation.Shortcuts.save ]
              keys (es' "Plegar barra lateral" "Toggle sidebar") [ Navigation.Shortcuts.toggleSidebar ]
              keys (es' "Ayuda de atajos" "Keyboard shortcuts help") [ Navigation.Shortcuts.shortcutsHelp ]
              keys
                  (es' "Mover selección en listas" "Move list selection")
                  [ Navigation.Shortcuts.listUp; Navigation.Shortcuts.listDown ]
              keys (es' "Cambiar pestaña" "Switch tabs") [ Navigation.Shortcuts.prevTab; Navigation.Shortcuts.nextTab ]
              keys
                  (es' "Atrás y adelante" "Back and forward")
                  [ Navigation.Shortcuts.back; Navigation.Shortcuts.forward ]
              keys (es' "Pausar o seguir el partido" "Pause or resume the match") [ Navigation.Shortcuts.pauseMatch ]
              for page, chord in Navigation.Shortcuts.pages do
                  keys (pageName page) [ chord ] ]

    // ---- Installed worlds and mods ----

    /// `builtin.south-korea` reads as "South Korea". The id follows it in the row, since two mods may read alike.
    let private modName (modId: string) =
        let acronyms = [ "afc"; "caf"; "concacaf"; "conmebol"; "ofc"; "uefa" ]

        modId.Substring(modId.LastIndexOf '.' + 1).Split('-', StringSplitOptions.RemoveEmptyEntries)
        |> Array.map (fun word ->
            if List.contains word acronyms then
                word.ToUpperInvariant()
            else
                word.Substring(0, 1).ToUpperInvariant() + word.Substring 1)
        |> String.concat " "

    let private mods (state: State) (dispatch: Msg -> unit) : Element =
        let data = state.Settings.Data

        let installed =
            match state.Mode with
            | InGame(gs, _) -> gs.DataLock.Packages |> List.map _.ModId
            | _ ->
                state.ResolvedData
                |> Option.map (fun resolved -> resolved.Packages |> List.map _.Manifest.ModId)
                |> Option.defaultValue []

        // An empty profile loads every installed package, so a first change starts from that full set.
        let active =
            if data.ActiveMods.IsEmpty then
                installed
            else
                data.ActiveMods

        let known = data.ModOrder @ active @ installed |> List.distinct

        let update activeMods order =
            dispatch (
                SettingsMsg(
                    UpdateGlobal(fun current ->
                        { current with
                            Data =
                                { ActiveMods = activeMods
                                  ModOrder = order } })
                )
            )

        let move index target =
            known
            |> List.permute (fun position ->
                if position = index then target
                elif position = target then index
                else position)
            |> update active

        let moveButton icon tip isEnabled action =
            Button.create
                ButtonVariant.Ghost
                (Some(UiIcons.glyph icon))
                ""
                [ width 30f
                  height 30f
                  tooltip tip
                  enabled isEnabled
                  if isEnabled then
                      onClick action ]

        let modRow index modId =
            let isOn = List.contains modId active

            row
                (modName modId)
                (modId
                 + " · "
                 + Localization.resolve TranslationKey.SettingsModOrder [ "order", string (index + 1) ])
                (hstack
                    [ gap 6f; align Align.Center ]
                    [ moveButton IconKind.ChevronUp (tr TranslationKey.SettingsModEarlier) (index > 0) (fun () ->
                          move index (index - 1))
                      moveButton
                          IconKind.ChevronDown
                          (tr TranslationKey.SettingsModLater)
                          (index < known.Length - 1)
                          (fun () -> move index (index + 1))
                      Toggle.create isOn "" [ key ("settings.mod." + modId) ] (fun on ->
                          update
                              (if on then
                                   active @ [ modId ]
                               else
                                   active |> List.filter ((<>) modId))
                              known) ])

        let inCareer =
            match state.Mode with
            | InGame _ -> true
            | _ -> false

        section
            IconKind.World
            (tr TranslationKey.SettingsMods)
            [ if not inCareer then
                  Button.secondary (tr TranslationKey.SettingsReloadMods) [ onClick (fun () -> dispatch ReloadMods) ]
              Button.secondary
                  (tr TranslationKey.SetupModEditor)
                  [ onClick (fun () -> dispatch (Navigate Route.ModEditor)) ] ]
            [ vstack
                  [ widthFill; padding 18f; gap 10f; borderBottom (stroke Palette.border) ]
                  [ label
                        (Palette.body 12f Palette.textMuted)
                        (tr (
                            if inCareer then
                                TranslationKey.SettingsModsFrozen
                            else
                                TranslationKey.SettingsModsHint
                        ))
                        [ textWrap true ]
                    label
                        (Palette.body 12f Palette.textDim)
                        (Localization.resolve TranslationKey.SettingsModsFolder [ "path", ModPaths.modsDir ])
                        [ textWrap true ]
                    if not state.ModLoadErrors.IsEmpty then
                        Banner.create
                            Tone.Danger
                            (UiIcons.glyph IconKind.AlertCircle)
                            (tr TranslationKey.SettingsModErrors)
                            (String.concat "\n" state.ModLoadErrors)
                            [] ]
              yield! known |> List.mapi modRow ]

    let private updates (state: State) (dispatch: Msg -> unit) : Element =
        let current = AppUpdater.currentVersion ()
        let runtime = AppUpdater.currentRuntimeId ()
        let packaged = AppUpdater.isPackagedInstall AppContext.BaseDirectory

        let formatSize (bytes: int64) =
            if bytes <= 0L then
                ""
            else
                let mb = float bytes / (1024.0 * 1024.0)
                $" ({mb:F1} MB)"

        let statusTitle, statusDetail, actionControls =
            match state.Update with
            | UpdateIdle ->
                es' $"Versión instalada: v{current.Format()}" $"Installed version: v{current.Format()}",
                es'
                    $"Plataforma: {runtime}. Las actualizaciones se descargan desde GitHub Releases y se verifican con SHA-256."
                    $"Platform: {runtime}. Updates are downloaded from GitHub Releases and verified with SHA-256.",
                [ Button.secondary
                      (es' "Buscar actualizaciones" "Check for updates")
                      [ onClick (fun () -> dispatch (UpdateMsg(CheckForUpdates false))) ] ]
            | CheckingUpdate ->
                es' "Buscando actualizaciones…" "Checking for updates…",
                es' "Consultando la última versión publicada en GitHub." "Querying the latest release on GitHub.",
                []
            | UpToDate ->
                es' $"Estás al día (v{current.Format()})" $"You are up to date (v{current.Format()})",
                es' "Ya tenés la última versión disponible." "You are running the latest available release.",
                [ Button.secondary
                      (es' "Volver a comprobar" "Check again")
                      [ onClick (fun () -> dispatch (UpdateMsg(CheckForUpdates false))) ] ]
            | UpdateAvailable release ->
                let sizeText =
                    release.Asset
                    |> Option.map (fun a -> formatSize a.SizeBytes)
                    |> Option.defaultValue ""

                es' $"Nueva versión disponible: {release.Tag}{sizeText}" $"Update available: {release.Tag}{sizeText}",
                (if packaged && release.Asset.IsSome then
                     es'
                         "Descargá la actualización en segundo plano y reiniciá cuando quieras. Tus partidas guardadas no se tocan."
                         "Download the update in the background and restart when ready. Your saved careers are untouched."
                 else
                     es'
                         "Estás ejecutando una compilación desde código fuente. Abrí la página del release para ver los cambios."
                         "Running from a source build. Open the release page to view or download the package."),
                [ if packaged && release.Asset.IsSome then
                      Button.primary
                          (es' "Descargar actualización" "Download update")
                          [ onClick (fun () -> dispatch (UpdateMsg(StartDownload release))) ]
                  Button.secondary
                      (es' "Ver notas" "View release")
                      [ onClick (fun () -> dispatch (UpdateMsg(OpenReleaseUrl release.HtmlUrl))) ] ]
            | DownloadingUpdate release ->
                es' $"Descargando {release.Tag}…" $"Downloading {release.Tag}…",
                es'
                    "Descargando y verificando la integridad del paquete. Podés seguir usando el juego."
                    "Downloading and verifying package integrity. You can keep using the game.",
                []
            | UpdateReadyToInstall(release, stagedDir) ->
                es' $"{release.Tag} listo para instalar" $"{release.Tag} ready to install",
                es'
                    "El paquete fue verificado correctamente. El juego se cerrará, aplicará la actualización y volverá a abrirse."
                    "Package verified. The game will close, apply the update and relaunch automatically.",
                [ Button.primary
                      (es' "Instalar y reiniciar" "Install & restart")
                      [ onClick (fun () -> dispatch (UpdateMsg(ApplyAndRestart stagedDir))) ] ]
            | UpdateFailed err ->
                es' "No se pudo completar la actualización" "Update check failed",
                err,
                [ Button.secondary
                      (es' "Reintentar" "Retry")
                      [ onClick (fun () -> dispatch (UpdateMsg(CheckForUpdates false))) ] ]

        section
            IconKind.Download
            (es' "Actualizaciones" "Updates")
            [ label (Palette.bodyBold 12f Palette.textDim) $"v{current.Format()}" [] ]
            [ row statusTitle statusDetail (hstack [ gap 8f; align Align.Center ] actionControls) ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        Ui.scrollPage
            [ PageHeader.create
                  (tr TranslationKey.Settings)
                  (Some(tr TranslationKey.SettingsSubtitle))
                  [ Button.secondary
                        (tr TranslationKey.SettingsReset)
                        [ onClick (fun () -> dispatch (SettingsMsg ResetSettings)) ] ]
                  []
              Ui.columns
                  460f
                  [ [ appearance state dispatch
                      matchView state.Settings dispatch
                      sound state.Settings dispatch
                      yield! career state dispatch ]
                    [ updates state dispatch; help state.Settings dispatch; mods state dispatch ] ] ]
