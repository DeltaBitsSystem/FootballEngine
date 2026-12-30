namespace FootballEngine.Views

open Fenix.Core
open Fenix.Dsl
open FootballEngine
open FootballEngine.AppTypes
open FootballEngine.Settings

module GameTheme = FootballEngine.Theme

/// The Fenix theme built from the game's OKLCH palette, and semantic typography/density helpers.
/// `syncFor` rebuilds both whenever appearance settings or the active club (for ClubAdaptive) change.
module Palette =

    let color (hex: string) : Color = Color.hex hex

    let fill value = { Color = value }
    let stroke colorValue = { Width = 1f; Color = colorValue }

    let displayFamily = GameTheme.DisplayFont
    let bodyFamily = GameTheme.TextFontName
    let monoFamily = GameTheme.MonoFont

    let private paletteOf (source: GameTheme.ThemePalette) : ThemePalette =
        { Variant = if source.IsDark then Dark else Light
          Background = color source.BgMain
          Chrome = color source.BgSidebar
          Surface = color source.BgCard
          SurfaceRaised = color source.BgElevated
          SurfaceSunken = color source.BgSubtle
          Hover = color source.BgCardHover
          Pressed = color source.BgElevated
          Border = color source.Border
          BorderStrong = color source.BorderStrong
          Text = color source.TextMain
          TextSecondary = color source.TextSub
          TextMuted = color source.TextMuted
          TextDim = color source.TextDim
          TextFaint = color source.TextFaint
          Accent = color source.Accent
          AccentHover = color source.AccentHover
          AccentPressed = color source.AccentPressed
          OnAccent = color source.OnAccent
          Info = color source.AccentAlt
          Success = color source.Success
          Warning = color source.Warning
          Danger = color source.Danger
          Highlight = color source.Hot
          DisabledSurface = color source.DisabledSurface
          DisabledText = color source.DisabledText
          Tooltip =
            if source.IsDark then
                color source.BgElevated
            else
                color source.TextMain
          TooltipText =
            if source.IsDark then
                color source.TextMain
            else
                color source.BgCard
          UiFamily = bodyFamily
          DisplayFamily = displayFamily
          MonoFamily = monoFamily }

    let private build (source: GameTheme.ThemePalette) : Theme =
        let palette = paletteOf source
        let isCompact = source.Density = UiDensity.Compact
        let density = if isCompact then Compact else Comfortable
        let radius = if isCompact then 6f else 8f
        let theme = Theme.fromPalette source.Name density radius palette

        let style family size colorValue bold : ThemeTextStyle =
            { FontFamily = family
              Size = size
              Color = colorValue
              Bold = bold
              Italic = false }

        let btnHeight = if isCompact then 34f else 38f
        let ghostHeight = if isCompact then 30f else 34f
        let padH = if isCompact then 12f else 16f

        let sized (control: ThemeControl) height =
            { control with
                MinHeight = height
                Padding =
                    { Left = padH
                      Right = padH
                      Top = 0f
                      Bottom = 0f } }

        { theme with
            Text =
                { theme.Text with
                    Primary = style bodyFamily 14f palette.Text false
                    Secondary = style bodyFamily 13f palette.TextSecondary false
                    Muted = style bodyFamily 12f palette.TextMuted false
                    Dim = style bodyFamily 11f palette.TextDim false }
            Typography =
                { theme.Typography with
                    Display = style displayFamily 32f palette.Text true
                    Title = style displayFamily 20f palette.Text true
                    Heading = style bodyFamily 15f palette.Text true
                    Body = style bodyFamily 13f palette.Text false
                    Label = style bodyFamily 12f palette.TextSecondary false
                    Caption = style bodyFamily 11.5f palette.TextMuted false
                    Overline = style bodyFamily 10.5f palette.TextMuted true
                    Code = style monoFamily 12.5f palette.Text false
                    UppercaseTitles = true }
            Buttons =
                { Primary = sized theme.Buttons.Primary btnHeight
                  Secondary = sized theme.Buttons.Secondary btnHeight
                  Ghost = sized theme.Buttons.Ghost ghostHeight
                  Danger = sized theme.Buttons.Danger btnHeight }
            Interactive =
                { theme.Interactive with
                    HoverBorder = color source.BorderLight }
            Input =
                { theme.Input with
                    Background = palette.SurfaceSunken
                    Placeholder = palette.TextDim
                    HoverBorder = color source.BorderLight
                    Height = if isCompact then 34f else 38f }
            Table =
                { theme.Table with
                    HeaderBackground = palette.SurfaceRaised
                    HeaderText = palette.TextMuted
                    RowBackground = palette.Surface
                    AlternateRowBackground = palette.SurfaceSunken
                    RowText = palette.TextSecondary
                    Grid = palette.Border.WithOpacity(if source.IsDark then 0.45f else 0.70f)
                    SelectedBackground = palette.Accent.WithOpacity(if source.IsDark then 0.16f else 0.14f)
                    SelectedText = palette.Text } }

    let mutable private source = GameTheme.night
    let mutable private current = build GameTheme.night
    let mutable private lastKey: (AppearanceSettings * string option) option = None

    /// The Fenix Theme for the active appearance settings and club.
    let theme () = current

    let mutable bgMain = current.Background
    let mutable bgSidebar = current.Chrome.Sidebar
    let mutable bgCard = current.Surface
    let mutable bgCardHover = current.Interactive.HoverBackground
    let mutable bgElevated = current.SurfaceRaised
    let mutable bgSubtle = current.SurfaceSunken
    let mutable border = current.Border.Default
    let mutable borderLight = current.Interactive.HoverBorder
    let mutable borderStrong = current.Border.Strong
    let mutable textMain = current.Text.Primary.Color
    let mutable textSub = current.Text.Secondary.Color
    let mutable textMuted = current.Text.Muted.Color
    let mutable textDim = current.Text.Dim.Color
    let mutable textFaint = current.Text.Faint.Color
    let mutable accent = current.Accent.Primary
    let mutable onAccent = current.Text.OnAccent.Color
    let mutable accentAlt = current.Info
    let mutable success = current.Success
    let mutable warning = current.Warning
    let mutable danger = current.Danger
    let mutable hot = current.Highlight
    let mutable pitch = color GameTheme.night.Pitch
    let mutable pitchStripe = color GameTheme.night.PitchStripe
    let mutable disabledSurface = current.Interactive.DisabledBackground
    let mutable focusRing = color GameTheme.night.FocusRing

    let isDark () = source.IsDark
    let isCompact () = source.Density = UiDensity.Compact
    let activePreset () = source.Preset

    /// Density-aware layout rhythm used across lists, tables, and cards.
    let rowHeight () = if isCompact () then 34f else 44f
    let cardPad () = if isCompact () then 14f else 18f
    let sectionGap () = if isCompact () then 12f else 16f

    let text (size: float32) (colorValue: Color) (bold: bool) (family: string) : TextStyle =
        { FontFamily = family
          Size = size
          Color = colorValue
          Bold = bold
          Italic = false }

    let body size colorValue = text size colorValue false bodyFamily
    let bodyBold size colorValue = text size colorValue true bodyFamily
    let display size colorValue = text size colorValue true displayFamily
    let mono size colorValue = text size colorValue false monoFamily
    let monoBold size colorValue = text size colorValue true monoFamily

    let private applyPalette (palette: GameTheme.ThemePalette) =
        if palette <> source then
            source <- palette
            current <- build palette
            bgMain <- current.Background
            bgSidebar <- current.Chrome.Sidebar
            bgCard <- current.Surface
            bgCardHover <- current.Interactive.HoverBackground
            bgElevated <- current.SurfaceRaised
            bgSubtle <- current.SurfaceSunken
            border <- current.Border.Default
            borderLight <- current.Interactive.HoverBorder
            borderStrong <- current.Border.Strong
            textMain <- current.Text.Primary.Color
            textSub <- current.Text.Secondary.Color
            textMuted <- current.Text.Muted.Color
            textDim <- current.Text.Dim.Color
            textFaint <- current.Text.Faint.Color
            accent <- current.Accent.Primary
            onAccent <- current.Text.OnAccent.Color
            accentAlt <- current.Info
            success <- current.Success
            warning <- current.Warning
            danger <- current.Danger
            hot <- current.Highlight
            pitch <- color palette.Pitch
            pitchStripe <- color palette.PitchStripe
            disabledSurface <- current.Interactive.DisabledBackground
            focusRing <- color palette.FocusRing

    let sync () =
        applyPalette GameTheme.currentPalette.Value

    /// Syncs both `GameTheme` and Fenix `Theme` for the live model, including active club colors for ClubAdaptive.
    let syncFor (state: State) =
        let clubPrimary =
            match state.Mode with
            | InGame(gs, _) ->
                let kit = ClubIdentity.kitOf gs gs.UserClubId
                Some kit.Primary
            | _ -> None

        let key = state.Settings.Appearance, clubPrimary

        match lastKey with
        | Some prev when prev = key -> ()
        | _ ->
            lastKey <- Some key
            let palette = GameTheme.paletteFor state.Settings.Appearance clubPrimary
            GameTheme.usePalette palette
            applyPalette palette

    /// How much a player has in his legs, as every page colours it.
    let condition (value: int) : Color =
        if value >= 70 then success
        elif value >= 45 then warning
        else danger
