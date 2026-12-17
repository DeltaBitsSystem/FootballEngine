namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Settings
open FootballEngine.Core.Match
open FootballEngine.Data
open FootballEngine.Views.Ui

/// Settings: a category rail, one card per category with its rows, and a preview of what differs from the defaults.
module SettingsView =

    // why module-level draft: the import text is not part of SettingsState (it is never persisted), so it lives here
    // as the Avalonia original kept it
    let mutable private importJsonDraft = ""

    // why fallback: a half-typed hex in the accent box must not throw while the player is still typing it
    let private safeColor (hex: string) : Color =
        try
            Palette.color hex
        with _ ->
            Palette.accent

    type private SettingRow =
        { Key: string
          Label: string
          Description: string
          Impact: string
          Control: Element }

    let private categoryLabel (category: SettingsCategory) : string =
        match category with
        | SettingsCategory.Appearance -> Localization.resolve TranslationKey.SettingsAppearance []
        | SettingsCategory.MatchView -> Localization.resolve TranslationKey.SettingsMatch []
        | SettingsCategory.Simulation -> Localization.resolve TranslationKey.SettingsSimulation []
        | SettingsCategory.Career -> Localization.resolve TranslationKey.SettingsCareer []
        | SettingsCategory.Data -> Localization.resolve TranslationKey.SettingsData []
        | SettingsCategory.Scouting -> Localization.resolve TranslationKey.SettingsScouting []
        | SettingsCategory.Advanced -> Localization.resolve TranslationKey.SettingsAdvanced []
        | SettingsCategory.All -> Localization.resolve TranslationKey.SettingsAll []

    let private categoryIcon (category: SettingsCategory) : IconKind =
        match category with
        | SettingsCategory.Appearance -> IconKind.CogOutline
        | SettingsCategory.MatchView -> IconKind.Soccer
        | SettingsCategory.Simulation -> IconKind.ChartBar
        | SettingsCategory.Career -> IconKind.AccountTieOutline
        | SettingsCategory.Data -> IconKind.FileDocumentEditOutline
        | SettingsCategory.Scouting -> IconKind.Binoculars
        | SettingsCategory.Advanced -> IconKind.Dumbbell
        | SettingsCategory.All -> IconKind.FilterOutline

    let private impactColor (impact: string) : Color =
        match impact with
        | "🎨" -> Palette.accent
        | "⚡" -> Palette.warning
        | "🎯" -> Palette.accentAlt
        | _ -> Palette.textMuted

    let private impactIcon (impact: string) : IconKind =
        match impact with
        | "🎨" -> IconKind.Palette
        | "⚡" -> IconKind.LightningBolt
        | "🎯" -> IconKind.Target
        | _ -> IconKind.InformationOutline

    let private errorForKey (prefix: string) (state: State) : string option =
        state.Settings.ValidationErrors
        |> Map.tryFind prefix
        |> Option.orElseWith (fun () ->
            state.Settings.ValidationErrors
            |> Map.toSeq
            |> Seq.tryFind (fun (k, _) -> k.Contains(prefix))
            |> Option.map snd)
        |> Option.orElseWith (fun () ->
            state.Settings.ValidationErrors
            |> Map.toSeq
            |> Seq.tryFind (fun (k, _) -> k.ToLower().Contains(prefix.ToLower()))
            |> Option.map snd)

    let private matchesSearch (query: string) (label: string) (description: string) : bool =
        if String.IsNullOrWhiteSpace query then
            true
        else
            let q = query.ToLowerInvariant()

            label.ToLowerInvariant().Contains(q)
            || description.ToLowerInvariant().Contains(q)

    // why per category: the rail's dot should only light for the section that was changed
    let private isCategoryDirty (category: SettingsCategory) (state: State) : bool =
        let settings = state.Settings

        match category with
        | SettingsCategory.Appearance -> settings.Global.Appearance <> AppearanceSettings.defaults
        | SettingsCategory.MatchView -> settings.Global.MatchView <> MatchViewSettings.defaults
        | SettingsCategory.Career -> settings.Global.Career <> CareerSettings.defaults
        | SettingsCategory.Data -> settings.Global.Data <> DataSettings.defaults
        | SettingsCategory.Advanced -> settings.Global.Advanced <> AdvancedSettings.defaults
        | SettingsCategory.Simulation -> settings.Save.Simulation <> SimulationSettings.defaults
        | SettingsCategory.Scouting -> settings.Save.Scouting <> ScoutingSettings.defaults
        | SettingsCategory.All -> settings.Dirty

    let private updateGlobal (dispatch: Msg -> unit) (change: GlobalSettings -> GlobalSettings) : unit =
        dispatch (SettingsMsg(UpdateGlobal change))

    let private updateSave (dispatch: Msg -> unit) (change: SaveSettings -> SaveSettings) : unit =
        dispatch (SettingsMsg(UpdateSave change))

    // ─── Controls ──────────────────────────────────────────────────────────

    // why keyed controls: several rows share a label (every mod has "Active"), so each control gets its own key
    let private toggleControl (id: string) (isOn: bool) (isEnabled: bool) (onToggle: bool -> unit) : Element =
        Toggle.create
            isOn
            (if isOn then
                 Localization.resolve TranslationKey.SettingsOn []
             else
                 Localization.resolve TranslationKey.SettingsOff [])
            [ key ("settings." + id); enabled isEnabled ]
            (fun on ->
                if isEnabled then
                    onToggle on)

    let private sliderControl
        (id: string)
        (minValue: float)
        (maxValue: float)
        (value: float)
        (isEnabled: bool)
        (format: float -> string)
        (onChange: float -> unit)
        : Element =
        hstack
            [ gap 12f
              align Align.Center
              shrink 0f
              opacity (if isEnabled then 1f else 0.5f) ]
            [ Slider.create
                  (Palette.uiTheme ())
                  (float32 value)
                  (float32 minValue)
                  (float32 maxValue)
                  [ width 160f; height 20f; key ("settings." + id); enabled isEnabled ]
                  (fun v ->
                      if isEnabled then
                          onChange (float v))
              hstack
                  [ background (fill Palette.bgElevated)
                    cornerRadius 6f
                    paddingHorizontal 10f
                    paddingVertical 4f
                    minWidth 64f
                    align Align.Center
                    justify Justify.Center ]
                  [ label (Palette.bodyBold 12f Palette.textMain) (format value) [] ] ]

    let private intSliderControl
        (id: string)
        (minValue: int)
        (maxValue: int)
        (value: int)
        (onChange: int -> unit)
        : Element =
        sliderControl
            id
            (float minValue)
            (float maxValue)
            (float value)
            true
            (fun v -> string (int (Math.Round v)))
            (fun v -> onChange (int (Math.Round v)))

    let private textControl
        (id: string)
        (value: string)
        (placeholder: string)
        (controlWidth: float32)
        (onChange: string -> unit)
        : Element =
        TextInput.create
            (Palette.uiTheme ())
            value
            placeholder
            [ width controlWidth; height 34f; key ("settings." + id) ]
            onChange

    let private choiceControl (id: string) (choices: (string * 'a) list) (selected: 'a) (onPick: 'a -> unit) : Element =
        Choice.create choices (Some selected) "" [ width 240f; height 34f; key ("settings." + id) ] onPick

    let private readOnlyValue (labelText: string) (value: string) : Element =
        hstack
            [ widthFill; align Align.Center; gap 10f; paddingVertical 4f ]
            [ label (Palette.body 11f Palette.textMuted) labelText [ grow 1f ]
              hstack
                  [ background (fill Palette.bgCard)
                    cornerRadius 6f
                    paddingHorizontal 10f
                    paddingVertical 4f ]
                  [ label (Palette.bodyBold 11f Palette.textDim) value [] ] ]

    // why pill: a read-only value in a control column must stay as small as its text, a full-width row would overlap its neighbours
    let private readOnlyPill (value: string) : Element =
        hstack
            [ background (fill Palette.bgCard)
              cornerRadius 6f
              paddingHorizontal 10f
              paddingVertical 4f
              align Align.Center
              shrink 0f ]
            [ label (Palette.bodyBold 11f Palette.textDim) value [] ]

    let private noteBanner (color: Color) (kind: IconKind) (message: string) : Element =
        hstack
            [ widthFill
              gap 8f
              padding 12f
              cornerRadius 8f
              align Align.Start
              background (fill (color.WithOpacity 0.09f))
              border (stroke (color.WithOpacity 0.35f)) ]
            [ UiIcons.draw kind 14f color
              label (Palette.body 12f Palette.textSub) message [ grow 1f; textWrap true ] ]

    let private errorNote (message: string) : Element =
        hstack
            [ widthFill
              paddingHorizontal 8f
              paddingVertical 6f
              cornerRadius 6f
              background (fill (Palette.danger.WithOpacity 0.08f))
              border (stroke (Palette.danger.WithOpacity 0.3f)) ]
            [ label (Palette.body 11f Palette.danger) message [ grow 1f; textWrap true ] ]

    let private impactChip (impact: string) : Element =
        let color = impactColor impact

        hstack
            [ background (fill (color.WithOpacity 0.09f))
              border (stroke (color.WithOpacity 0.3f))
              cornerRadius 4f
              paddingHorizontal 6f
              paddingVertical 2f
              align Align.Center ]
            [ UiIcons.draw (impactIcon impact) 12f color ]

    let private settingRow (row: SettingRow) (state: State) : Element =
        let errorElements =
            match errorForKey row.Key state with
            | Some message when not (String.IsNullOrWhiteSpace message) -> [ errorNote message ]
            | _ -> []

        vstack
            [ widthFill
              gap 8f
              paddingHorizontal 16f
              paddingVertical 14f
              borderBottom (stroke Palette.border) ]
            ([ hstack
                   [ widthFill; gap 16f; align Align.Center ]
                   [ vstack
                         [ flex 1f; gap 4f ]
                         [ hstack
                               [ gap 8f; align Align.Center ]
                               [ label (Palette.bodyBold 13f Palette.textMain) row.Label []
                                 impactChip row.Impact ]
                           label (Palette.body 11f Palette.textMuted) row.Description [ textWrap true ] ]
                     hstack [ shrink 0f; align Align.Center ] [ row.Control ] ] ]
             @ errorElements)

    let private visibleRows (query: string) (state: State) (rows: SettingRow list) : Element list =
        rows
        |> List.filter (fun row -> matchesSearch query row.Label row.Description)
        |> List.map (fun row -> settingRow row state)

    let private iconButton (kind: IconKind) (tip: string) (isEnabled: bool) (action: unit -> unit) : Element =
        let command = if isEnabled then [ onClick action ] else [ enabled false ]

        IconButton.create
            (Some(UiIcons.glyph kind))
            ""
            ([ width 28f
               height 28f
               cornerRadius 6f
               background (fill Color.Transparent)
               border (stroke Palette.border)
               textStyle (Palette.body 13f Palette.textSub)
               tooltip tip
               align Align.Center
               justify Justify.Center ]
             @ command)

    /// The card's header carries the category icon, its title and the reset that reverts only this section.
    let private cardHeader (title: string) (icon: IconKind) (onReset: unit -> unit) : Element =
        hstack
            [ widthFill
              paddingHorizontal 16f
              paddingVertical 11f
              align Align.Center
              borderBottom (stroke Palette.border) ]
            [ hstack
                  [ gap 8f; align Align.Center; flex 1f ]
                  [ UiIcons.draw icon 14f Palette.accent
                    Ui.eyebrowColor title Palette.textMuted [] ]
              iconButton IconKind.Refresh (Localization.resolve TranslationKey.SettingsResetThisSection []) true onReset ]

    /// A card with no visible rows disappears entirely, as the Avalonia original did.
    let private card
        (title: string)
        (icon: IconKind)
        (category: SettingsCategory)
        (rows: Element list)
        (dispatch: Msg -> unit)
        : Element list =
        if rows.IsEmpty then
            []
        else
            [ vstack
                  [ widthFill
                    background (fill Palette.bgCard)
                    border (stroke Palette.border)
                    cornerRadius 10f
                    overflow Overflow.Hidden ]
                  [ cardHeader title icon (fun () -> dispatch (SettingsMsg(ResetCategory category)))
                    vstack [ widthFill ] rows ] ]

    let private subsection (title: string) (rows: Element list) : Element =
        vstack
            [ widthFill
              gap 6f
              padding 12f
              cornerRadius 8f
              background (fill Palette.bgElevated) ]
            ([ label (Palette.bodyBold 10.5f Palette.textMuted) (title.ToUpperInvariant()) [] ]
             @ rows)

    // ─── Cards: one per category ────────────────────────────────────────────

    let private appearanceRows (state: State) (dispatch: Msg -> unit) : SettingRow list =
        let appearance = state.Settings.Global.Appearance

        let update (change: AppearanceSettings -> AppearanceSettings) =
            updateGlobal dispatch (fun gs ->
                { gs with
                    Appearance = change gs.Appearance })

        [ { Key = "Accent"
            Label = Localization.resolve TranslationKey.SettingsAccentColor []
            Description = Localization.resolve TranslationKey.SettingsHexLikeE2B448UsedOnButtons []
            Impact = "🎨"
            Control =
              textControl "Accent" appearance.Accent "#00d492" 140f (fun text ->
                  update (fun a -> { a with Accent = text })) }
          { Key = "Density"
            Label = Localization.resolve TranslationKey.SettingsDensity []
            Description = Localization.resolve TranslationKey.SettingsComfortableLeavesRoomCompactTightensLists []
            Impact = "🎨"
            Control =
              toggleControl "Density" (appearance.Density = Density.Compact) true (fun on ->
                  update (fun a ->
                      { a with
                          Density = (if on then Density.Compact else Density.Comfortable) })) }
          { Key = "FontScale"
            Label = Localization.resolve TranslationKey.SettingsFontScale []
            Description = Localization.resolve TranslationKey.Settings07xTo15xGlobal []
            Impact = "🎨"
            Control =
              sliderControl "FontScale" 0.7 1.5 appearance.FontScale true (fun v -> sprintf "%.2fx" v) (fun v ->
                  let clamped = Math.Clamp(v, 0.7, 1.5)
                  update (fun a -> { a with FontScale = clamped })) }
          { Key = "Language"
            Label = Localization.resolve TranslationKey.SettingsLanguage []
            Description = Localization.resolve TranslationKey.SettingsEspaOlEnglishFullTranslationIs []
            Impact = "🎨"
            Control =
              choiceControl "Language" [ ("es", "es"); ("en", "en") ] appearance.Language (fun language ->
                  update (fun a -> { a with Language = language })) }
          { Key = "Animations"
            Label = Localization.resolve TranslationKey.SettingsAnimations []
            Description = Localization.resolve TranslationKey.SettingsTurnsOnTransitionsTurningThemOff []
            Impact = "⚡"
            Control =
              toggleControl "Animations" appearance.Animations true (fun on ->
                  update (fun a -> { a with Animations = on })) }
          { Key = "HighContrast"
            Label = Localization.resolve TranslationKey.SettingsHighContrast []
            Description = Localization.resolve TranslationKey.SettingsStrongerBordersAndTextForWCAG []
            Impact = "🎨"
            Control =
              toggleControl "HighContrast" appearance.HighContrast true (fun on ->
                  update (fun a -> { a with HighContrast = on })) }
          { Key = "PitchPalette"
            Label = Localization.resolve TranslationKey.SettingsPitchPalette []
            Description = Localization.resolve TranslationKey.SettingsGrassColorSchemeInTheTactical []
            Impact = "🎨"
            Control =
              choiceControl
                  "PitchPalette"
                  [ ("default", "default")
                    ("dark", "dark")
                    ("light", "light")
                    ("vivid", "vivid") ]
                  appearance.PitchPalette
                  (fun palette -> update (fun a -> { a with PitchPalette = palette })) } ]

    let private matchViewRows (state: State) (dispatch: Msg -> unit) : SettingRow list =
        let view = state.Settings.Global.MatchView

        let update (change: MatchViewSettings -> MatchViewSettings) =
            updateGlobal dispatch (fun gs ->
                { gs with
                    MatchView = change gs.MatchView })

        let filterChoices =
            [ (Localization.resolve TranslationKey.SettingsKeyMomentsRecommended [], HighlightFilter.KeyMoments)
              (Localization.resolve TranslationKey.SettingsGoalsOnly [], HighlightFilter.GoalsOnly)
              (Localization.resolve TranslationKey.SettingsFullMatch [], HighlightFilter.All) ]

        [ { Key = "PlaybackSpeed"
            Label = Localization.resolve TranslationKey.SettingsPlaybackSpeed []
            Description = Localization.resolve TranslationKey.Settings5To60TicksPerSecond []
            Impact = "⚡"
            Control =
              intSliderControl "PlaybackSpeed" 5 60 view.PlaybackSpeed (fun v ->
                  update (fun m -> { m with PlaybackSpeed = v })) }
          { Key = "AutoPlay"
            Label = "Auto-play"
            Description = Localization.resolve TranslationKey.SettingsStartsWhenTheViewerOpensHandy []
            Impact = "⚡"
            Control = toggleControl "AutoPlay" view.AutoPlay true (fun on -> update (fun m -> { m with AutoPlay = on })) }
          { Key = "HighlightFilter"
            Label = Localization.resolve TranslationKey.SettingsMatchPacing []
            Description = Localization.resolve TranslationKey.SettingsTheMatchFastForwardsAndStops []
            Impact = "🎯"
            Control =
              choiceControl "HighlightFilter" filterChoices view.HighlightFilter (fun filter ->
                  update (fun m -> { m with HighlightFilter = filter })) }
          { Key = "ViewerQuality"
            Label = Localization.resolve TranslationKey.Settings3DQuality []
            Description = Localization.resolve TranslationKey.SettingsLowMediumHighUltraAppliesWhen []
            Impact = "🎮"
            Control =
              choiceControl
                  "ViewerQuality"
                  (ViewerQualityTier.all |> Seq.map (fun tier -> string tier, tier) |> List.ofSeq)
                  view.ViewerQuality
                  (fun tier -> update (fun m -> { m with ViewerQuality = tier })) }
          { Key = "TickRate"
            Label = "Tick rate"
            Description = Localization.resolve TranslationKey.Settings1To100MsEngineInterval []
            Impact = "⚡"
            Control =
              intSliderControl "TickRate" 1 100 view.TickRate (fun v -> update (fun m -> { m with TickRate = v })) }
          { Key = "ShowXG"
            Label = Localization.resolve TranslationKey.SettingsShowXG []
            Description = Localization.resolve TranslationKey.SettingsShowsExpectedGoalsOverTheScoreboard []
            Impact = "🎯"
            Control = toggleControl "ShowXG" view.ShowXG true (fun on -> update (fun m -> { m with ShowXG = on })) }
          { Key = "ShowPossession"
            Label = Localization.resolve TranslationKey.SettingsShowPossession []
            Description = Localization.resolve TranslationKey.SettingsPossessionBarPerTeamInThe []
            Impact = "🎯"
            Control =
              toggleControl "ShowPossession" view.ShowPossession true (fun on ->
                  update (fun m -> { m with ShowPossession = on })) }
          { Key = "ShowOverlays"
            Label = Localization.resolve TranslationKey.SettingsShowOverlays []
            Description = Localization.resolve TranslationKey.SettingsTacticalLayersAndArrowsTurnOff []
            Impact = "🎨"
            Control =
              toggleControl "ShowOverlays" view.ShowOverlays true (fun on ->
                  update (fun m -> { m with ShowOverlays = on })) }
          { Key = "SoundEnabled"
            Label = Localization.resolve TranslationKey.SettingsSound []
            Description = Localization.resolve TranslationKey.SettingsWhistleAndCrowdEffectsNeedsAudio []
            Impact = "🎨"
            Control =
              toggleControl "SoundEnabled" view.SoundEnabled true (fun on ->
                  update (fun m -> { m with SoundEnabled = on })) }
          { Key = "PauseOnGoal"
            Label = Localization.resolve TranslationKey.SettingsPauseOnGoal []
            Description = Localization.resolve TranslationKey.SettingsStopsPlaybackWhenAGoalIs []
            Impact = "🎯"
            Control =
              toggleControl "PauseOnGoal" view.PauseOnGoal true (fun on ->
                  update (fun m -> { m with PauseOnGoal = on })) }
          { Key = "PauseOnRed"
            Label = Localization.resolve TranslationKey.SettingsPauseOnRedCard []
            Description = Localization.resolve TranslationKey.SettingsStopsOnARedCardSo []
            Impact = "🎯"
            Control =
              toggleControl "PauseOnRed" view.PauseOnRed true (fun on -> update (fun m -> { m with PauseOnRed = on })) } ]

    let private careerRows (state: State) (dispatch: Msg -> unit) : SettingRow list =
        let career = state.Settings.Global.Career

        let update (change: CareerSettings -> CareerSettings) =
            updateGlobal dispatch (fun gs -> { gs with Career = change gs.Career })

        [ { Key = "AutoSaveDays"
            Label = Localization.resolve TranslationKey.SettingsDaysBetweenAutosaves []
            Description = Localization.resolve TranslationKey.Settings1To30HowManyWorld []
            Impact = "⚡"
            Control =
              intSliderControl "AutoSaveDays" 1 30 career.AutoSaveDays (fun v ->
                  update (fun c -> { c with AutoSaveDays = v })) }
          { Key = "NewsFreq"
            Label = Localization.resolve TranslationKey.SettingsNewsFrequency []
            Description = Localization.resolve TranslationKey.SettingsLowNormalHighControlsHowNoisy []
            Impact = "🎯"
            Control =
              choiceControl
                  "NewsFreq"
                  ([ NewsFreq.Low; NewsFreq.Normal; NewsFreq.High ]
                   |> List.map (fun freq -> string freq, freq))
                  career.NewsFreq
                  (fun freq -> update (fun c -> { c with NewsFreq = freq })) }
          { Key = "InboxGrouping"
            Label = Localization.resolve TranslationKey.SettingsGroupInbox []
            Description = Localization.resolve TranslationKey.SettingsGroupsMessagesByTopicToAvoid []
            Impact = "🎨"
            Control =
              toggleControl "InboxGrouping" career.InboxGrouping true (fun on ->
                  update (fun c -> { c with InboxGrouping = on })) }
          { Key = "Tutorial"
            Label = Localization.resolve TranslationKey.SettingsTutorial []
            Description = Localization.resolve TranslationKey.SettingsShowsContextualHintsUntilYouKnow []
            Impact = "🎨"
            Control =
              toggleControl "Tutorial" career.Tutorial true (fun on -> update (fun c -> { c with Tutorial = on })) } ]

    let private presetLabel (preset: DifficultyPreset) : string =
        match preset with
        | DifficultyPreset.Classic -> Localization.resolve TranslationKey.SettingsClassic []
        | DifficultyPreset.Realistic -> Localization.resolve TranslationKey.SettingsRealistic []
        | DifficultyPreset.Arcade -> Localization.resolve TranslationKey.SettingsArcade []
        | DifficultyPreset.Custom -> Localization.resolve TranslationKey.SettingsCustom []

    let private simulationRows (state: State) (dispatch: Msg -> unit) : Element list =
        let simulation = state.Settings.Save.Simulation
        let isCustom = simulation.DifficultyPreset = DifficultyPreset.Custom
        // why effective via BalanceResolver: a preset sets BalanceOverrides, so the display must show the merged config
        let effective = BalanceResolver.effectiveBalance (Some state.Settings.Save)

        let updateSim (change: SimulationSettings -> SimulationSettings) =
            updateSave dispatch (fun save ->
                { save with
                    Simulation = change save.Simulation })

        let updateBalance (change: BalanceConfig -> BalanceConfig) =
            updateSave dispatch (fun save ->
                let current =
                    save.Simulation.BalanceOverrides
                    |> Option.defaultValue BalanceConfig.defaultConfig

                { save with
                    Simulation =
                        { save.Simulation with
                            BalanceOverrides = Some(change current) } })

        let currentBalance =
            simulation.BalanceOverrides |> Option.defaultValue BalanceConfig.defaultConfig

        let presetChoices =
            [ DifficultyPreset.Classic
              DifficultyPreset.Realistic
              DifficultyPreset.Arcade
              DifficultyPreset.Custom ]
            |> List.map (fun preset -> presetLabel preset, preset)

        let maxShotControl =
            if isCustom then
                sliderControl
                    "MaxShotSpeed"
                    20.0
                    40.0
                    (float currentBalance.Ball.MaxShotSpeed)
                    true
                    (fun x -> sprintf "%.1f m/s" x)
                    (fun nv ->
                        let clamped = Math.Clamp(nv, 20.0, 40.0) * 1.0<meterPerSecond>

                        updateBalance (fun b ->
                            { b with
                                Ball = { b.Ball with MaxShotSpeed = clamped } }))
            else
                readOnlyPill (sprintf "%.1f m/s" (float effective.Ball.MaxShotSpeed))

        let sprintControl =
            if isCustom then
                sliderControl
                    "SprintSpeed"
                    6.0
                    11.0
                    (float currentBalance.Movement.SprintSpeed)
                    true
                    (fun x -> sprintf "%.1f m/s" x)
                    (fun nv ->
                        let clamped = Math.Clamp(nv, 6.0, 11.0) * 1.0<meterPerSecond>

                        updateBalance (fun b ->
                            { b with
                                Movement =
                                    { b.Movement with
                                        SprintSpeed = clamped } }))
            else
                readOnlyPill (sprintf "%.1f m/s" (float effective.Movement.SprintSpeed))

        let rows =
            [ { Key = "DifficultyPreset"
                Label = Localization.resolve TranslationKey.SettingsDifficultyPreset []
                Description = Localization.resolve TranslationKey.SettingsClSicoDefaultsRealistaLowersShot []
                Impact = "🎯"
                Control =
                  choiceControl "DifficultyPreset" presetChoices simulation.DifficultyPreset (fun preset ->
                      dispatch (SettingsMsg(ApplyPreset preset))) }
              { Key = "RefStrictness"
                Label = Localization.resolve TranslationKey.SettingsRefereeStrictness []
                Description = Localization.resolve TranslationKey.Settings0LenientTo3StrictScales []
                Impact = "🎯"
                Control =
                  sliderControl
                      "RefStrictness"
                      0.0
                      3.0
                      simulation.RefStrictness
                      isCustom
                      (fun v -> sprintf "%.2f" v)
                      (fun v ->
                          let clamped = Math.Clamp(v, 0.0, 3.0)
                          updateSim (fun s -> { s with RefStrictness = clamped })) }
              { Key = "InjuryFreq"
                Label = Localization.resolve TranslationKey.SettingsInjuryFrequency []
                Description = Localization.resolve TranslationKey.Settings0NeverTo3FrequentMultiplies []
                Impact = "🎯"
                Control =
                  sliderControl
                      "InjuryFreq"
                      0.0
                      3.0
                      simulation.InjuryFreq
                      isCustom
                      (fun v -> sprintf "%.2f" v)
                      (fun v ->
                          let clamped = Math.Clamp(v, 0.0, 3.0)
                          updateSim (fun s -> { s with InjuryFreq = clamped })) }
              { Key = "FatigueFactor"
                Label = Localization.resolve TranslationKey.SettingsFatigueFactor []
                Description = Localization.resolve TranslationKey.Settings0NoFatigueTo3Extreme []
                Impact = "🎯"
                Control =
                  sliderControl
                      "FatigueFactor"
                      0.0
                      3.0
                      simulation.FatigueFactor
                      isCustom
                      (fun v -> sprintf "%.2f" v)
                      (fun v ->
                          let clamped = Math.Clamp(v, 0.0, 3.0)
                          updateSim (fun s -> { s with FatigueFactor = clamped })) }
              { Key = "WeatherEnabled"
                Label = Localization.resolve TranslationKey.SettingsWeatherOn []
                Description = Localization.resolve TranslationKey.SettingsTurnsOnWindAndRainAffects []
                Impact = "🎯"
                Control =
                  toggleControl "WeatherEnabled" simulation.WeatherEnabled isCustom (fun on ->
                      updateSim (fun s -> { s with WeatherEnabled = on })) }
              { Key = "HomeAdvantage"
                Label = Localization.resolve TranslationKey.SettingsHomeAdvantage []
                Description = Localization.resolve TranslationKey.Settings0NoneTo2DoubledScales []
                Impact = "🎯"
                Control =
                  sliderControl
                      "HomeAdvantage"
                      0.0
                      2.0
                      simulation.HomeAdvantage
                      isCustom
                      (fun v -> sprintf "%.2f" v)
                      (fun v ->
                          let clamped = Math.Clamp(v, 0.0, 2.0)
                          updateSim (fun s -> { s with HomeAdvantage = clamped })) }
              { Key = "MaxShotSpeed"
                Label = Localization.resolve TranslationKey.SettingsMaxShotSpeedBalance []
                Description = Localization.resolve TranslationKey.Settings2040MSEditsBall []
                Impact = "🎯"
                Control = maxShotControl }
              { Key = "SprintSpeed"
                Label = Localization.resolve TranslationKey.SettingsSprintSpeedBalance []
                Description = Localization.resolve TranslationKey.Settings611MSEditsMovement []
                Impact = "🎯"
                Control = sprintControl } ]

        let banner =
            if isCustom then
                []
            else
                [ noteBanner
                      Palette.accentAlt
                      IconKind.InformationOutline
                      (Localization.resolve TranslationKey.SettingsThePresetControlsTheseValuesSwitch []) ]

        let effectivePanel =
            if isCustom then
                []
            else
                [ subsection
                      (Localization.resolve TranslationKey.SettingsEffectiveBalanceReadOnly [])
                      [ readOnlyValue
                            (Localization.resolve TranslationKey.SettingsMaxShot [])
                            (sprintf "%.1f m/s" (float effective.Ball.MaxShotSpeed))
                        readOnlyValue "Sprint" (sprintf "%.1f m/s" (float effective.Movement.SprintSpeed)) ] ]

        banner @ (visibleRows state.Settings.SearchQuery state rows) @ effectivePanel

    let private scoutingRows (state: State) (dispatch: Msg -> unit) : SettingRow list =
        let scouting = state.Settings.Save.Scouting

        let update (change: ScoutingSettings -> ScoutingSettings) =
            updateSave dispatch (fun save ->
                { save with
                    Scouting = change save.Scouting })

        [ { Key = "AiNoise"
            Label = Localization.resolve TranslationKey.SettingsAINoise []
            // why AiNoise 0-1: feeds ScoutConfig.AiReportNoise, where 0 is exact and 1 is fully biased
            Description = Localization.resolve TranslationKey.Settings0ExactTo1FullyBiased []
            Impact = "🎯"
            Control =
              sliderControl "AiNoise" 0.0 1.0 scouting.AiNoise true (fun v -> sprintf "%.2f" v) (fun v ->
                  let clamped = Math.Clamp(v, 0.0, 1.0)
                  update (fun s -> { s with AiNoise = clamped })) }
          { Key = "HalfLifeDays"
            Label = Localization.resolve TranslationKey.SettingsMemoryHalfLife []
            // why HalfLifeDays 1-30: maps to ScoutConfig.MemoryHalfLifeDays, rival patterns decay and prune after 200 days
            Description = Localization.resolve TranslationKey.Settings130DaysHalfLifeOf []
            Impact = "🎯"
            Control =
              intSliderControl "HalfLifeDays" 1 30 (int (Math.Round scouting.HalfLifeDays)) (fun v ->
                  let clamped = Math.Clamp(v, 1, 30)
                  update (fun s -> { s with HalfLifeDays = float clamped })) }
          { Key = "MinConfidence"
            Label = Localization.resolve TranslationKey.SettingsMinimumConfidence []
            // why MinConfidence 0-1: gates CounterConfig, under the threshold the report is withheld
            Description = Localization.resolve TranslationKey.Settings01ThresholdBelowItNothing []
            Impact = "🎯"
            Control =
              sliderControl "MinConfidence" 0.0 1.0 scouting.MinConfidence true (fun v -> sprintf "%.2f" v) (fun v ->
                  let clamped = Math.Clamp(v, 0.0, 1.0)
                  update (fun s -> { s with MinConfidence = clamped })) } ]

    let private advancedRows (state: State) (dispatch: Msg -> unit) : Element list =
        let advanced = state.Settings.Global.Advanced

        let updateAdvanced (change: AdvancedSettings -> AdvancedSettings) =
            updateGlobal dispatch (fun gs ->
                { gs with
                    Advanced = change gs.Advanced })

        let baseRows =
            [ { Key = "UnlockMotorEditor"
                Label = Localization.resolve TranslationKey.SettingsUnlockEngineEditor []
                Description = Localization.resolve TranslationKey.SettingsOpensTheRawBalanceConfigEditorFor []
                Impact = "⚡"
                Control =
                  toggleControl "UnlockMotorEditor" advanced.UnlockMotorEditor true (fun on ->
                      updateAdvanced (fun a -> { a with UnlockMotorEditor = on })) }
              { Key = "ShowDebug"
                Label = Localization.resolve TranslationKey.SettingsShowDebug []
                Description = Localization.resolve TranslationKey.SettingsOverlaysIDsAndTicksUsefulFor []
                Impact = "⚡"
                Control =
                  toggleControl "ShowDebug" advanced.ShowDebug true (fun on ->
                      updateAdvanced (fun a -> { a with ShowDebug = on })) }
              { Key = "LogLevel"
                Label = Localization.resolve TranslationKey.SettingsLogLevel []
                Description = Localization.resolve TranslationKey.SettingsSilentNormalVerboseControlsLogLevelAnd []
                Impact = "⚡"
                Control =
                  choiceControl
                      "LogLevel"
                      ([ LogLevel.Silent; LogLevel.Normal; LogLevel.Verbose ]
                       |> List.map (fun level -> string level, level))
                      advanced.LogLevel
                      (fun level -> updateAdvanced (fun a -> { a with LogLevel = level })) } ]

        let visibleBase = visibleRows state.Settings.SearchQuery state baseRows

        // why locked view early: with the editor locked only the switches show, the motor sliders stay hidden
        if not advanced.UnlockMotorEditor then
            let lockedInfo =
                if visibleBase.IsEmpty then
                    []
                else
                    [ noteBanner
                          Palette.accentAlt
                          IconKind.InformationOutline
                          (Localization.resolve TranslationKey.SettingsTurnOnToEditTheEngine []) ]

            lockedInfo @ visibleBase
        else
            let curBalance =
                state.Settings.Save.Simulation.BalanceOverrides
                |> Option.defaultValue BalanceConfig.defaultConfig

            let effective = BalanceResolver.effectiveBalance (Some state.Settings.Save)

            let updateBalance (change: BalanceConfig -> BalanceConfig) =
                updateSave dispatch (fun save ->
                    let current =
                        save.Simulation.BalanceOverrides
                        |> Option.defaultValue BalanceConfig.defaultConfig

                    { save with
                        Simulation =
                            { save.Simulation with
                                BalanceOverrides = Some(change current) } })

            let warning =
                noteBanner
                    Palette.warning
                    IconKind.AlertOutline
                    (Localization.resolve TranslationKey.SettingsEngineEditorUnlockedChangesAffectThe [])

            let validationErrors: Element list =
                match ConfigValidation.validateAll effective with
                | Result.Ok _ -> []
                | Result.Error errors ->
                    [ vstack
                          [ widthFill
                            gap 6f
                            padding 12f
                            cornerRadius 8f
                            background (fill (Palette.danger.WithOpacity 0.08f))
                            border (stroke (Palette.danger.WithOpacity 0.3f)) ]
                          ([ label
                                 (Palette.bodyBold 11f Palette.danger)
                                 (Localization.resolve TranslationKey.SettingsBalanceConfigValidationErrors [])
                                 [] ]
                           @ (errors |> List.map errorNote)) ]

            // why sliders by section: each motor row belongs to one section, so the grouping does not depend on the search filter
            let motor
                (section: string)
                (id: string)
                (label: string)
                (description: string)
                (impact: string)
                (control: Element)
                : string * SettingRow =
                section,
                { Key = id
                  Label = label
                  Description = description
                  Impact = impact
                  Control = control }

            let ballRows =
                [ motor
                      "ball"
                      "Gravity"
                      "Ball.Gravity"
                      (Localization.resolve TranslationKey.Settings020MS981 [])
                      "🎯"
                      (sliderControl
                          "Gravity"
                          0.0
                          20.0
                          (float curBalance.Ball.Gravity)
                          true
                          (fun v -> sprintf "%.2f m/s²" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 0.0, 20.0) * 1.0<meterPerSecondSquared>

                              updateBalance (fun b ->
                                  { b with
                                      Ball = { b.Ball with Gravity = clamped } })))
                  motor
                      "ball"
                      "DragSupercritical"
                      "Ball.DragSupercritical"
                      (Localization.resolve TranslationKey.SettingsAirDragAtHighSpeedAbout [])
                      "⚡"
                      (sliderControl
                          "DragSupercritical"
                          0.1
                          0.45
                          curBalance.Ball.DragSupercritical
                          true
                          (fun v -> sprintf "%.3f" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 0.1, min 0.45 curBalance.Ball.DragSubcritical)

                              updateBalance (fun b ->
                                  { b with
                                      Ball =
                                          { b.Ball with
                                              DragSupercritical = clamped } })))
                  motor
                      "ball"
                      "MaxShotSpeed"
                      "Ball.MaxShotSpeed"
                      (Localization.resolve TranslationKey.Settings1040MS32Default [])
                      "🎯"
                      (sliderControl
                          "AdvMaxShotSpeed"
                          10.0
                          40.0
                          (float curBalance.Ball.MaxShotSpeed)
                          true
                          (fun v -> sprintf "%.1f m/s" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 10.0, 40.0) * 1.0<meterPerSecond>

                              updateBalance (fun b ->
                                  { b with
                                      Ball = { b.Ball with MaxShotSpeed = clamped } })))
                  motor
                      "ball"
                      "BounceRestitution"
                      "Ball.BounceRestitution"
                      (Localization.resolve TranslationKey.Settings01BounceAbove1Creates [])
                      "⚡"
                      (sliderControl
                          "BounceRestitution"
                          0.0
                          1.0
                          curBalance.Ball.BounceRestitution
                          true
                          (fun v -> sprintf "%.2f" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 0.0, 1.0)

                              updateBalance (fun b ->
                                  { b with
                                      Ball =
                                          { b.Ball with
                                              BounceRestitution = clamped } }))) ]

            let movementRows =
                [ motor
                      "movement"
                      "SprintSpeed"
                      "Movement.SprintSpeed"
                      (Localization.resolve TranslationKey.Settings512MSTopSpeed [])
                      "⚡"
                      (sliderControl
                          "AdvSprintSpeed"
                          5.0
                          12.0
                          (float curBalance.Movement.SprintSpeed)
                          true
                          (fun v -> sprintf "%.1f m/s" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 5.0, 12.0) * 1.0<meterPerSecond>

                              updateBalance (fun b ->
                                  { b with
                                      Movement =
                                          { b.Movement with
                                              SprintSpeed = clamped } })))
                  motor
                      "movement"
                      "Acceleration"
                      "Movement.Acceleration"
                      (Localization.resolve TranslationKey.Settings0510MS4 [])
                      "⚡"
                      (sliderControl
                          "Acceleration"
                          0.5
                          10.0
                          (float curBalance.Movement.Acceleration)
                          true
                          (fun v -> sprintf "%.2f m/s²" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 0.5, 10.0) * 1.0<meterPerSecondSquared>

                              updateBalance (fun b ->
                                  { b with
                                      Movement =
                                          { b.Movement with
                                              Acceleration = clamped } }))) ]

            let actionRows =
                [ motor
                      "actions"
                      "DecisionSoftmaxTemperature"
                      "Actions.DecisionSoftmaxTemperature"
                      (Localization.resolve TranslationKey.Settings0151Default0 [])
                      "🎯"
                      (sliderControl
                          "DecisionSoftmaxTemperature"
                          0.1
                          5.0
                          curBalance.Actions.DecisionSoftmaxTemperature
                          true
                          (fun v -> sprintf "%.2f" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 0.1, 5.0)

                              updateBalance (fun b ->
                                  { b with
                                      Actions =
                                          { b.Actions with
                                              DecisionSoftmaxTemperature = clamped } })))
                  motor
                      "actions"
                      "PassBaseQuality"
                      "Actions.PassBaseQuality"
                      (Localization.resolve TranslationKey.Settings01BasePassQuality0 [])
                      "🎯"
                      (sliderControl
                          "PassBaseQuality"
                          0.0
                          1.0
                          curBalance.Actions.PassBaseQuality
                          true
                          (fun v -> sprintf "%.2f" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 0.0, 1.0)

                              updateBalance (fun b ->
                                  { b with
                                      Actions =
                                          { b.Actions with
                                              PassBaseQuality = clamped } }))) ]

            let teamRows =
                [ motor
                      "team"
                      "UrgencyMaxDeficit"
                      "Team.UrgencyMaxDeficit"
                      (Localization.resolve TranslationKey.Settings05MaxGoalDeficitFor [])
                      "🎯"
                      (intSliderControl "UrgencyMaxDeficit" 0 5 curBalance.Team.UrgencyMaxDeficit (fun v ->
                          let clamped = Math.Clamp(v, 0, 5)

                          updateBalance (fun b ->
                              { b with
                                  Team =
                                      { b.Team with
                                          UrgencyMaxDeficit = clamped } })))
                  motor
                      "team"
                      "DirectiveHysteresis"
                      "Team.DirectiveHysteresis"
                      (Localization.resolve TranslationKey.Settings01DirectiveHysteresis008 [])
                      "🎯"
                      (sliderControl
                          "DirectiveHysteresis"
                          0.0
                          1.0
                          curBalance.Team.DirectiveHysteresis
                          true
                          (fun v -> sprintf "%.2f" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 0.0, 1.0)

                              updateBalance (fun b ->
                                  { b with
                                      Team =
                                          { b.Team with
                                              DirectiveHysteresis = clamped } }))) ]

            let refereeRows =
                [ motor
                      "referee"
                      "FoulYellowWorthyChance"
                      "Referee.FoulYellowWorthyChance"
                      (Localization.resolve TranslationKey.Settings01YellowCardChanceFor [])
                      "🎯"
                      (sliderControl
                          "FoulYellowWorthyChance"
                          0.0
                          1.0
                          curBalance.Referee.FoulYellowWorthyChance
                          true
                          (fun v -> sprintf "%.3f" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 0.0, 1.0)

                              updateBalance (fun b ->
                                  { b with
                                      Referee =
                                          { b.Referee with
                                              FoulYellowWorthyChance = clamped } })))
                  motor
                      "referee"
                      "FoulRedWorthyChance"
                      "Referee.FoulRedWorthyChance"
                      (Localization.resolve TranslationKey.Settings01RedCardChanceFor [])
                      "🎯"
                      (sliderControl
                          "FoulRedWorthyChance"
                          0.0
                          1.0
                          curBalance.Referee.FoulRedWorthyChance
                          true
                          (fun v -> sprintf "%.3f" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 0.0, 1.0)

                              updateBalance (fun b ->
                                  { b with
                                      Referee =
                                          { b.Referee with
                                              FoulRedWorthyChance = clamped } })))
                  motor
                      "referee"
                      "HomeCardBonus"
                      "Referee.HomeCardBonus"
                      (Localization.resolve TranslationKey.Settings01HomeCardBias0 [])
                      "🎯"
                      (sliderControl
                          "HomeCardBonus"
                          0.0
                          1.0
                          curBalance.Referee.HomeCardBonus
                          true
                          (fun v -> sprintf "%.3f" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 0.0, 1.0)

                              updateBalance (fun b ->
                                  { b with
                                      Referee =
                                          { b.Referee with
                                              HomeCardBonus = clamped } }))) ]

            let environmentRows =
                [ motor
                      "environment"
                      "HomeAdvantageStrength"
                      "Environment.HomeAdvantageStrength"
                      (Localization.resolve TranslationKey.Settings01HomeAdvantageStrength0 [])
                      "🎯"
                      (sliderControl
                          "HomeAdvantageStrength"
                          0.0
                          1.0
                          curBalance.Environment.HomeAdvantageStrength
                          true
                          (fun v -> sprintf "%.2f" v)
                          (fun v ->
                              let clamped = Math.Clamp(v, 0.0, 1.0)

                              updateBalance (fun b ->
                                  { b with
                                      Environment =
                                          { b.Environment with
                                              HomeAdvantageStrength = clamped } }))) ]

            let motorRows =
                ballRows @ movementRows @ actionRows @ teamRows @ refereeRows @ environmentRows

            let sectionTitles =
                [ "ball", Localization.resolve TranslationKey.SettingsBallPhysicsAndShooting []
                  "movement", Localization.resolve TranslationKey.SettingsMovementSpeedAndAcceleration []
                  "actions", Localization.resolve TranslationKey.SettingsActionsDecisionsAndFouls []
                  "team", Localization.resolve TranslationKey.SettingsTeamUrgencyAndHysteresis []
                  "referee", Localization.resolve TranslationKey.SettingsRefereeCardsAndHomeBias []
                  "environment", Localization.resolve TranslationKey.SettingsEnvironmentHomeAdvantage [] ]

            let motorSections =
                sectionTitles
                |> List.choose (fun (section, title) ->
                    let rows =
                        motorRows
                        |> List.filter (fun (rowSection, _) -> rowSection = section)
                        |> List.map snd
                        |> visibleRows state.Settings.SearchQuery state

                    if rows.IsEmpty then None else Some(subsection title rows))

            let restoreButton =
                primaryButton (Localization.resolve TranslationKey.SettingsRestoreDefaultBalance []) None (fun () ->
                    updateSave dispatch (fun save ->
                        { save with
                            Simulation =
                                { save.Simulation with
                                    BalanceOverrides = None } }))

            let importExport =
                vstack
                    [ widthFill
                      gap 8f
                      padding 12f
                      cornerRadius 8f
                      background (fill Palette.bgElevated) ]
                    [ label (Palette.bodyBold 11f Palette.textMain) "Import / Export JSON" []
                      TextArea.create
                          importJsonDraft
                          (Localization.resolve TranslationKey.SettingsPasteExportedJSONHereToImport [])
                          [ widthFill; height 110f; key "settings.ImportJson" ]
                          (fun text -> importJsonDraft <- text)
                      hstack
                          [ gap 8f ]
                          [ primaryButton (Localization.resolve TranslationKey.SettingsExport []) None (fun () ->
                                dispatch (SettingsMsg Export))
                            secondaryButton (Localization.resolve TranslationKey.SettingsImport []) None (fun () ->
                                dispatch (SettingsMsg(Import importJsonDraft))) ]
                      label
                          (Palette.body 10f Palette.textDim)
                          (Localization.resolve TranslationKey.SettingsExportCopiesJSONToTheClipboard [])
                          [ textWrap true ] ]

            let motorBlock = motorSections

            [ yield warning
              yield! validationErrors
              yield! visibleBase
              yield! motorBlock
              yield restoreButton
              yield importExport ]

    // ─── Data and mods ──────────────────────────────────────────────────────

    let private dataModsCard (state: State) (dispatch: Msg -> unit) : Element list =
        let query = state.Settings.SearchQuery
        let data = state.Settings.Global.Data
        let order = data.ModOrder
        let active = data.ActiveMods

        let resolvedIds =
            match state.Mode with
            | InGame(gs, _) -> gs.DataLock.Packages |> List.map _.ModId
            | _ ->
                state.ResolvedData
                |> Option.map (fun resolved -> resolved.Packages |> List.map (fun p -> p.Manifest.ModId))
                |> Option.defaultValue []

        let displayIds =
            if not order.IsEmpty then order
            elif not active.IsEmpty then active
            elif not resolvedIds.IsEmpty then resolvedIds
            else []

        let filteredIds =
            displayIds |> List.filter (fun id -> matchesSearch query id ("mod " + id))

        let swap (i: int) (j: int) (items: string list) =
            items
            |> List.mapi (fun k v ->
                if k = i then List.item j items
                elif k = j then List.item i items
                else v)

        let updateData (change: DataSettings -> DataSettings) =
            updateGlobal dispatch (fun gs -> { gs with Data = change gs.Data })

        let modRows: Element list =
            filteredIds
            |> List.mapi (fun index modId ->
                // why effective active: an empty profile loads every installed package, so toggling one mod must start from that full set
                let effectiveActive = if active.IsEmpty then resolvedIds else active
                let isOn = List.contains modId effectiveActive
                let isFirst = index = 0
                let isLast = index = filteredIds.Length - 1

                let toggle =
                    Toggle.create
                        isOn
                        (if isOn then
                             Localization.resolve TranslationKey.SettingsActive []
                         else
                             Localization.resolve TranslationKey.SettingsInactive [])
                        [ key ("settings.mod." + modId) ]
                        (fun on ->
                            updateData (fun d ->
                                let current = if d.ActiveMods.IsEmpty then resolvedIds else d.ActiveMods

                                if on then
                                    let nextActive = (modId :: current) |> List.distinct

                                    let nextOrder =
                                        if List.contains modId d.ModOrder then
                                            d.ModOrder
                                        else
                                            d.ModOrder @ [ modId ]

                                    { d with
                                        ActiveMods = nextActive
                                        ModOrder = nextOrder }
                                else
                                    { d with
                                        ActiveMods = current |> List.filter ((<>) modId) }))

                let moveButton (kind: IconKind) (isDisabled: bool) (target: int) =
                    IconButton.create
                        (Some(UiIcons.glyph kind))
                        ""
                        ([ width 28f
                           height 28f
                           cornerRadius 6f
                           background (fill Color.Transparent)
                           border (stroke Palette.border)
                           textStyle (Palette.body 13f Palette.textSub)
                           align Align.Center
                           justify Justify.Center ]
                         @ (if isDisabled then
                                [ enabled false ]
                            else
                                [ onClick (fun () ->
                                      let currentOrder = if order.IsEmpty then filteredIds else order
                                      let nextOrder = swap index target currentOrder
                                      updateData (fun d -> { d with ModOrder = nextOrder })) ]))

                let rowControl =
                    hstack
                        [ gap 8f; align Align.Center ]
                        [ toggle
                          moveButton IconKind.ChevronUp isFirst (index - 1)
                          moveButton IconKind.ChevronDown isLast (index + 1) ]

                let row =
                    { Key = modId
                      Label = modId
                      Description =
                        Localization.resolve
                            TranslationKey.SettingsModRowDescription
                            [ ("id", modId); ("order", string (index + 1)) ]
                      Impact = "🎯"
                      Control = rowControl }

                settingRow row state)

        let headerActions: Element =
            hstack
                [ widthFill
                  gap 8f
                  paddingHorizontal 16f
                  paddingVertical 12f
                  borderBottom (stroke Palette.border) ]
                [ primaryButton (Localization.resolve TranslationKey.SettingsReloadMods []) None (fun () ->
                      dispatch ReloadMods)
                  secondaryButton (Localization.resolve TranslationKey.SettingsOpenModsFolder []) None (fun () ->
                      dispatch (
                          NotificationMsg(
                              PushNotification
                                  { Id = 0
                                    Icon = IconKind.FolderOutline
                                    Title = Localization.resolve TranslationKey.SettingsModsFolder []
                                    Body = ModPaths.modsDir
                                    IsRead = false }
                          )
                      )) ]

        let errorPanel: Element list =
            if state.ModLoadErrors.IsEmpty then
                []
            else
                [ vstack
                      [ widthFill
                        gap 6f
                        padding 12f
                        cornerRadius 8f
                        background (fill (Palette.danger.WithOpacity 0.08f))
                        border (stroke (Palette.danger.WithOpacity 0.3f)) ]
                      ([ label
                             (Palette.bodyBold 11f Palette.danger)
                             (Localization.resolve TranslationKey.SettingsLoadErrors [])
                             [] ]
                       @ (state.ModLoadErrors |> List.map errorNote)) ]

        let emptyInfo: Element list =
            if modRows.IsEmpty then
                [ noteBanner
                      Palette.textMuted
                      IconKind.InformationOutline
                      (Localization.resolve TranslationKey.SettingsNoModsConfiguredAddFoldersIn []) ]
            else
                []

        let searchMatch =
            matchesSearch query (Localization.resolve TranslationKey.SettingsData []) "Mods"
            || matchesSearch query "mods" ""
            || query = ""

        if not searchMatch && filteredIds.IsEmpty && query <> "" then
            []
        else
            [ vstack
                  [ widthFill
                    background (fill Palette.bgCard)
                    border (stroke Palette.border)
                    cornerRadius 10f
                    overflow Overflow.Hidden ]
                  [ cardHeader
                        (Localization.resolve TranslationKey.SettingsDataAndMods [])
                        IconKind.FileDocumentEditOutline
                        (fun () -> dispatch (SettingsMsg(ResetCategory SettingsCategory.Data)))
                    vstack [ widthFill ] ([ headerActions ] @ errorPanel @ emptyInfo @ modRows) ] ]

    // ─── Layout ─────────────────────────────────────────────────────────────

    let private scopePill (text: string) (color: Color) : Element =
        hstack
            [ background (fill (color.WithOpacity 0.1f))
              border (stroke (color.WithOpacity 0.45f))
              cornerRadius 999f
              paddingHorizontal 10f
              paddingVertical 4f
              align Align.Center
              shrink 0f ]
            [ label (Palette.bodyBold 10.5f color) text [] ]

    let private headerBar (state: State) (dispatch: Msg -> unit) : Element =
        let settings = state.Settings

        let resetAction =
            if settings.SelectedCategory = SettingsCategory.All then
                ResetAll
            else
                ResetCategory settings.SelectedCategory

        let statusColor = if settings.Dirty then Palette.warning else Palette.accent

        let statusText =
            if settings.Dirty then
                Localization.resolve TranslationKey.SettingsUnsavedChanges []
            else
                Localization.resolve TranslationKey.SettingsSynced []

        hstack
            [ widthFill
              shrink 0f
              align Align.Center
              gap 12f
              paddingHorizontal 16f
              paddingVertical 10f
              background (fill Palette.bgSidebar)
              borderBottom (stroke Palette.border) ]
            [ TextInput.create
                  (Palette.uiTheme ())
                  settings.SearchQuery
                  (Localization.resolve TranslationKey.SettingsSearchSettingsEGThemeSound [])
                  [ width 280f; height 36f; shrink 0f; key "settings.search" ]
                  (fun text -> dispatch (SettingsMsg(SetSearch text)))
              scopePill statusText statusColor
              scopePill (Localization.resolve TranslationKey.SettingsGlobalCareer []) Palette.textMuted
              hstack [ grow 1f ] []
              hstack
                  [ gap 6f; shrink 0f; align Align.Center ]
                  [ secondaryButton (Localization.resolve TranslationKey.SettingsImport []) None (fun () ->
                        dispatch (SettingsMsg(Import importJsonDraft)))
                    secondaryButton (Localization.resolve TranslationKey.SettingsExport []) None (fun () ->
                        dispatch (SettingsMsg Export))
                    secondaryButton (Localization.resolve TranslationKey.SettingsReset []) None (fun () ->
                        dispatch (SettingsMsg resetAction))
                    secondaryButtonWithState
                        (Localization.resolve TranslationKey.SettingsUndo [])
                        None
                        (if settings.History.IsEmpty then
                             ControlState.Disabled ""
                         else
                             ControlState.Default)
                        (fun () -> dispatch (SettingsMsg Undo))
                    secondaryButtonWithState
                        (Localization.resolve TranslationKey.SettingsRedo [])
                        None
                        (if settings.Future.IsEmpty then
                             ControlState.Disabled ""
                         else
                             ControlState.Default)
                        (fun () -> dispatch (SettingsMsg Redo)) ] ]

    let private navButton (category: SettingsCategory) (state: State) (dispatch: Msg -> unit) : Element =
        let isActive = state.Settings.SelectedCategory = category
        let dirty = isCategoryDirty category state
        let foreground = if isActive then Palette.accent else Palette.textSub

        hstack
            [ widthFill
              height 38f
              paddingHorizontal 10f
              gap 10f
              cornerRadius 8f
              align Align.Center
              background (fill (if isActive then Palette.bgCardHover else Color.Transparent))
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> dispatch (SettingsMsg(SelectCategory category))) ]
            [ hstack
                  [ width 3f
                    height 20f
                    cornerRadius 2f
                    background (fill (if isActive then Palette.accent else Color.Transparent)) ]
                  []
              UiIcons.draw (categoryIcon category) 16f foreground
              label
                  (Palette.body 13f (if isActive then Palette.textMain else Palette.textSub))
                  (categoryLabel category)
                  [ grow 1f; textMaxLines 1 ]
              if dirty then
                  label (Palette.display 18f Palette.warning) "·" []
              else
                  hstack [ width 0f ] [] ]

    let private navRail (state: State) (dispatch: Msg -> unit) : Element =
        let item (category: SettingsCategory) = navButton category state dispatch

        vstack
            [ width 200f
              heightFill
              shrink 0f
              padding 8f
              background (fill Palette.bgSidebar)
              borderRight (stroke Palette.border) ]
            [ Ui.sectionTitle (Localization.resolve TranslationKey.SettingsCategories [])
              vstack
                  [ widthFill; gap 2f ]
                  [ item SettingsCategory.All
                    item SettingsCategory.Appearance
                    item SettingsCategory.MatchView
                    item SettingsCategory.Career
                    hstack [ height 8f ] []
                    item SettingsCategory.Simulation
                    item SettingsCategory.Data
                    item SettingsCategory.Scouting
                    item SettingsCategory.Advanced ] ]

    let rec private cardsFor (state: State) (dispatch: Msg -> unit) (category: SettingsCategory) : Element list =
        let query = state.Settings.SearchQuery

        let scoped (title: string) (icon: IconKind) (cardCategory: SettingsCategory) (rows: Element list) =
            card title icon cardCategory rows dispatch

        match category with
        | SettingsCategory.Appearance ->
            scoped
                (Localization.resolve TranslationKey.SettingsAppearance [])
                IconKind.CogOutline
                SettingsCategory.Appearance
                (visibleRows query state (appearanceRows state dispatch))
        | SettingsCategory.MatchView ->
            scoped
                (Localization.resolve TranslationKey.SettingsMatchViewer [])
                IconKind.Soccer
                SettingsCategory.MatchView
                (visibleRows query state (matchViewRows state dispatch))
        | SettingsCategory.Career ->
            scoped
                (Localization.resolve TranslationKey.SettingsCareer [])
                IconKind.AccountTieOutline
                SettingsCategory.Career
                (visibleRows query state (careerRows state dispatch))
        | SettingsCategory.Simulation ->
            scoped
                (Localization.resolve TranslationKey.SettingsSimulation [])
                IconKind.ChartBar
                SettingsCategory.Simulation
                (simulationRows state dispatch)
        | SettingsCategory.Data -> dataModsCard state dispatch
        | SettingsCategory.Scouting ->
            let info =
                [ noteBanner
                      Palette.accentAlt
                      IconKind.InformationOutline
                      (Localization.resolve
                          TranslationKey.SettingsTheseValuesFeedScoutConfigMemoryHalfLifeDaysMinConfidenceToReport
                          []) ]

            scoped
                (Localization.resolve TranslationKey.SettingsScouting [])
                IconKind.Binoculars
                SettingsCategory.Scouting
                (info @ visibleRows query state (scoutingRows state dispatch))
        | SettingsCategory.Advanced ->
            scoped
                (Localization.resolve TranslationKey.SettingsAdvanced [])
                IconKind.Dumbbell
                SettingsCategory.Advanced
                (advancedRows state dispatch)
        | SettingsCategory.All ->
            [ yield! cardsFor state dispatch SettingsCategory.Appearance
              yield! cardsFor state dispatch SettingsCategory.MatchView
              yield! cardsFor state dispatch SettingsCategory.Career
              yield! cardsFor state dispatch SettingsCategory.Simulation
              yield! cardsFor state dispatch SettingsCategory.Data
              yield! cardsFor state dispatch SettingsCategory.Scouting
              yield! cardsFor state dispatch SettingsCategory.Advanced ]

    let private centerContent (state: State) (dispatch: Msg -> unit) : Element =
        let cards = cardsFor state dispatch state.Settings.SelectedCategory

        ScrollContainer.create
            (Palette.uiTheme ())
            [ widthFill; heightFill; flex 1f ]
            [ vstack [ widthFill; maxWidth 780f; padding 16f; gap 16f ] cards ]

    let private diffRow (labelText: string) (value: string) : Element =
        hstack
            [ widthFill; align Align.Center; paddingVertical 3f; gap 8f ]
            [ label (Palette.body 11f Palette.textMuted) labelText [ grow 1f; textWrap true ]
              label (Palette.bodyBold 11f Palette.textMain) value [] ]

    let private divider: Element =
        hstack [ widthFill; height 1f; background (fill Palette.border) ] []

    let private diffs (g: GlobalSettings) (state: State) : (string * string) list =
        let m = g.MatchView
        let c = g.Career
        let sim = state.Settings.Save.Simulation
        let scout = state.Settings.Save.Scouting
        let data = g.Data
        let adv = g.Advanced

        [ if g.Appearance <> AppearanceSettings.defaults then
              if g.Appearance.Accent <> AppearanceSettings.defaults.Accent then
                  yield
                      (Localization.resolve TranslationKey.SettingsAccent [],
                       $"{AppearanceSettings.defaults.Accent} → {g.Appearance.Accent}")

              if g.Appearance.FontScale <> AppearanceSettings.defaults.FontScale then
                  yield
                      (Localization.resolve TranslationKey.SettingsFont [],
                       $"{AppearanceSettings.defaults.FontScale:F2} → {g.Appearance.FontScale:F2}")

              if g.Appearance.Density <> AppearanceSettings.defaults.Density then
                  yield
                      (Localization.resolve TranslationKey.SettingsDensity [],
                       $"{AppearanceSettings.defaults.Density} → {g.Appearance.Density}")

              if g.Appearance.Language <> AppearanceSettings.defaults.Language then
                  yield
                      (Localization.resolve TranslationKey.SettingsLanguage [],
                       $"{AppearanceSettings.defaults.Language} → {g.Appearance.Language}")

          if m <> MatchViewSettings.defaults then
              if m.PlaybackSpeed <> MatchViewSettings.defaults.PlaybackSpeed then
                  yield
                      (Localization.resolve TranslationKey.SettingsPlayback [],
                       $"{MatchViewSettings.defaults.PlaybackSpeed} → {m.PlaybackSpeed}")

              if m.TickRate <> MatchViewSettings.defaults.TickRate then
                  yield ("Tick rate", $"{MatchViewSettings.defaults.TickRate} → {m.TickRate}")

              if m.HighlightFilter <> MatchViewSettings.defaults.HighlightFilter then
                  yield ("Highlights", $"{MatchViewSettings.defaults.HighlightFilter} → {m.HighlightFilter}")

          if c <> CareerSettings.defaults then
              if c.AutoSaveDays <> CareerSettings.defaults.AutoSaveDays then
                  yield
                      (Localization.resolve TranslationKey.SettingsAutosave [],
                       $"{CareerSettings.defaults.AutoSaveDays}d → {c.AutoSaveDays}d")

              if c.NewsFreq <> CareerSettings.defaults.NewsFreq then
                  yield
                      (Localization.resolve TranslationKey.SettingsNews [],
                       $"{CareerSettings.defaults.NewsFreq} → {c.NewsFreq}")

          if sim <> SimulationSettings.defaults then
              if sim.DifficultyPreset <> SimulationSettings.defaults.DifficultyPreset then
                  yield ("Preset", $"{SimulationSettings.defaults.DifficultyPreset} → {sim.DifficultyPreset}")

              if sim.RefStrictness <> SimulationSettings.defaults.RefStrictness then
                  yield
                      (Localization.resolve TranslationKey.SettingsReferee [],
                       $"{SimulationSettings.defaults.RefStrictness:F2} → {sim.RefStrictness:F2}")

              if sim.InjuryFreq <> SimulationSettings.defaults.InjuryFreq then
                  yield
                      (Localization.resolve TranslationKey.SettingsInjuries [],
                       $"{SimulationSettings.defaults.InjuryFreq:F2} → {sim.InjuryFreq:F2}")

              if sim.FatigueFactor <> SimulationSettings.defaults.FatigueFactor then
                  yield
                      (Localization.resolve TranslationKey.SettingsFatigue [],
                       $"{SimulationSettings.defaults.FatigueFactor:F2} → {sim.FatigueFactor:F2}")

              if sim.WeatherEnabled <> SimulationSettings.defaults.WeatherEnabled then
                  yield
                      (Localization.resolve TranslationKey.SettingsWeather [],
                       $"{SimulationSettings.defaults.WeatherEnabled} → {sim.WeatherEnabled}")

              if sim.HomeAdvantage <> SimulationSettings.defaults.HomeAdvantage then
                  yield
                      (Localization.resolve TranslationKey.SettingsHomeAdv [],
                       $"{SimulationSettings.defaults.HomeAdvantage:F2} → {sim.HomeAdvantage:F2}")

              if
                  sim.BalanceOverrides.IsSome
                  <> SimulationSettings.defaults.BalanceOverrides.IsSome
              then
                  yield
                      ("Balance",
                       if sim.BalanceOverrides.IsSome then
                           Localization.resolve TranslationKey.SettingsOverrideOn []
                       else
                           Localization.resolve TranslationKey.SettingsNoOverride [])

          if scout <> ScoutingSettings.defaults then
              if scout.AiNoise <> ScoutingSettings.defaults.AiNoise then
                  yield
                      (Localization.resolve TranslationKey.SettingsAINoise [],
                       $"{ScoutingSettings.defaults.AiNoise:F2} → {scout.AiNoise:F2}")

              if scout.HalfLifeDays <> ScoutingSettings.defaults.HalfLifeDays then
                  yield ("Half-life", $"{ScoutingSettings.defaults.HalfLifeDays:F1}d → {scout.HalfLifeDays:F1}d")

              if scout.MinConfidence <> ScoutingSettings.defaults.MinConfidence then
                  yield
                      (Localization.resolve TranslationKey.SettingsMinConfidence [],
                       $"{ScoutingSettings.defaults.MinConfidence:F2} → {scout.MinConfidence:F2}")

          if data <> DataSettings.defaults then
              if data.ActiveMods <> DataSettings.defaults.ActiveMods then
                  yield
                      (Localization.resolve TranslationKey.SettingsActiveMods [],
                       Localization.resolve
                           TranslationKey.SettingsActiveModsCount
                           [ ("count", string data.ActiveMods.Length) ])

              if data.ModOrder <> DataSettings.defaults.ModOrder then
                  yield (Localization.resolve TranslationKey.SettingsModOrder [], String.concat ", " data.ModOrder)

          if adv <> AdvancedSettings.defaults then
              if adv.UnlockMotorEditor <> AdvancedSettings.defaults.UnlockMotorEditor then
                  yield ("Motor", $"{AdvancedSettings.defaults.UnlockMotorEditor} → {adv.UnlockMotorEditor}")

              if adv.ShowDebug <> AdvancedSettings.defaults.ShowDebug then
                  yield ("Debug", $"{AdvancedSettings.defaults.ShowDebug} → {adv.ShowDebug}")

              if adv.LogLevel <> AdvancedSettings.defaults.LogLevel then
                  yield ("Log", $"{AdvancedSettings.defaults.LogLevel} → {adv.LogLevel}") ]

    let private previewPanel (state: State) (dispatch: Msg -> unit) : Element =
        let g = state.Settings.Global
        let changes = diffs g state
        let accent = safeColor g.Appearance.Accent

        let swatch =
            vstack
                [ widthFill
                  gap 8f
                  padding 12f
                  cornerRadius 8f
                  background (fill Palette.bgElevated) ]
                [ label
                      (Palette.bodyBold 10.5f Palette.textMuted)
                      (Localization.resolve TranslationKey.SettingsLiveSwatch [])
                      []
                  hstack
                      [ widthFill
                        height 36f
                        cornerRadius 6f
                        background (fill accent)
                        align Align.Center
                        justify Justify.Center ]
                      [ label (Palette.bodyBold 11f Palette.onAccent) g.Appearance.Accent [] ]
                  hstack
                      [ widthFill; gap 8f ]
                      [ vstack
                            [ widthFill; gap 2f ]
                            [ label
                                  (Palette.body 9f Palette.textDim)
                                  (Localization.resolve TranslationKey.SettingsFont [])
                                  []
                              label (Palette.bodyBold 11f Palette.textMain) (sprintf "%.2fx" g.Appearance.FontScale) [] ]
                        vstack
                            [ widthFill; gap 2f ]
                            [ label
                                  (Palette.body 9f Palette.textDim)
                                  (Localization.resolve TranslationKey.SettingsAccent [])
                                  []
                              label (Palette.bodyBold 11f Palette.textMain) g.Appearance.Accent [] ] ] ]

        let diffBlock =
            vstack
                [ widthFill; gap 6f ]
                ([ label
                       (Palette.bodyBold 11f Palette.textMain)
                       (Localization.resolve TranslationKey.SettingsChangesVsDefault [])
                       [] ]
                 @ (if changes.IsEmpty then
                        [ label
                              (Palette.body 11f Palette.textMuted)
                              (Localization.resolve TranslationKey.SettingsNoChangesEverythingAtDefaultValues [])
                              [ textWrap true ] ]
                    else
                        changes |> List.map (fun (labelText, value) -> diffRow labelText value)))

        let validationBlock: Element list =
            if state.Settings.ValidationErrors.IsEmpty then
                []
            else
                [ divider
                  vstack
                      [ widthFill; gap 6f ]
                      ([ label
                             (Palette.bodyBold 11f Palette.danger)
                             (Localization.resolve TranslationKey.SettingsValidation [])
                             [] ]
                       @ (state.Settings.ValidationErrors
                          |> Map.toList
                          |> List.map (fun (k, v) -> errorNote (if k = v then k else $"{k}: {v}")))) ]

        let actions =
            vstack
                [ widthFill; gap 8f ]
                [ label
                      (Palette.bodyBold 11f Palette.textMain)
                      (Localization.resolve TranslationKey.SettingsQuickActions [])
                      []
                  primaryButton (Localization.resolve TranslationKey.SettingsSaveNow []) None (fun () ->
                      dispatch (SettingsMsg SaveSettings))
                  ghostButton (Localization.resolve TranslationKey.SettingsRestoreAll []) None (fun () ->
                      dispatch (SettingsMsg ResetAll)) ]

        vstack
            [ width 250f
              heightFill
              shrink 0f
              background (fill Palette.bgCard)
              borderLeft (stroke Palette.border) ]
            [ hstack
                  [ widthFill
                    paddingHorizontal 16f
                    paddingVertical 11f
                    gap 8f
                    align Align.Center
                    borderBottom (stroke Palette.border) ]
                  [ UiIcons.draw IconKind.InformationOutline 14f Palette.accent
                    Ui.eyebrowColor (Localization.resolve TranslationKey.SettingsPreview []) Palette.textMuted [] ]
              ScrollContainer.create
                  (Palette.uiTheme ())
                  [ widthFill; heightFill; flex 1f ]
                  [ vstack
                        [ widthFill; gap 12f; padding 16f ]
                        ([ swatch; divider; diffBlock ] @ validationBlock @ [ divider; actions ]) ] ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        vstack
            [ widthFill; heightFill; background (fill Palette.bgMain) ]
            [ headerBar state dispatch
              hstack
                  [ widthFill; heightFill; flex 1f ]
                  [ navRail state dispatch
                    centerContent state dispatch
                    previewPanel state dispatch ] ]
