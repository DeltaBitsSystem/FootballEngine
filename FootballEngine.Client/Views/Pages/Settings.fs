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

    // ---- Appearance ----

    // Each stays readable on the night greys and distinct from the green, amber and red the pages use as states.
    let private accents =
        [ "#E2B448"; "#5B9EE8"; "#4FC3C7"; "#B48CF2"; "#F08BB4"; "#E8E3D8" ]

    let private accentPicker (selected: string) (onPick: string -> unit) : Element =
        hstack
            [ gap 10f; align Align.Center ]
            [ for accent in accents ->
                  let isSelected =
                      System.String.Equals(accent, selected, System.StringComparison.OrdinalIgnoreCase)

                  hstack
                      [ width 30f
                        height 30f
                        cornerRadius 15f
                        padding 4f
                        border
                            { Width = 2f
                              Color = if isSelected then Palette.textMain else Color.Transparent }
                        cursor Fenix.Platform.Cursor.Hand
                        key ("settings.accent." + accent)
                        onClick (fun () -> onPick accent) ]
                      [ hstack
                            [ widthFill
                              heightFill
                              cornerRadius 11f
                              background (fill (Palette.color accent)) ]
                            [] ] ]

    let private languageNames = [ "Español", "es"; "English", "en" ]

    let private appearance (settings: GlobalSettings) (dispatch: Msg -> unit) : Element =
        let look = settings.Appearance

        let update change =
            dispatch (
                SettingsMsg(
                    UpdateGlobal(fun current ->
                        { current with
                            Appearance = change current.Appearance })
                )
            )

        section
            IconKind.Palette
            (tr TranslationKey.SettingsAppearance)
            []
            [ row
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
                  (tr TranslationKey.SettingsAccentColor)
                  (tr TranslationKey.SettingsAccentHint)
                  (accentPicker look.Accent (fun accent -> update (fun current -> { current with Accent = accent })))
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

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private help (settings: GlobalSettings) (dispatch: Msg -> unit) : Element =
        let keys (title: string) (chords: KeyChord list) =
            hstack
                [ widthFill
                  gap 12f
                  paddingHorizontal 18f
                  paddingVertical 9f
                  align Align.Center
                  borderBottom (stroke Palette.border) ]
                [ label (Palette.body 13f Palette.textSub) title [ flex 1f; textMaxLines 1 ]
                  label
                      (Palette.bodyBold 12.5f Palette.textMain)
                      (chords |> List.map KeyChord.text |> String.concat "   ")
                      [ shrink 0f ] ]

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
              keys (es' "Seguir" "Continue") [ Navigation.Shortcuts.next ]
              keys (tr TranslationKey.ManualSave) [ Navigation.Shortcuts.save ]
              keys (es' "Buscar" "Search") [ Navigation.Shortcuts.search ]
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
                  [ [ appearance state.Settings dispatch
                      matchView state.Settings dispatch
                      sound state.Settings dispatch
                      yield! career state dispatch ]
                    [ help state.Settings dispatch; mods state dispatch ] ] ]
