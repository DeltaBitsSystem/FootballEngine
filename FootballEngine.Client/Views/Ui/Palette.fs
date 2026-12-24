namespace FootballEngine.Views

open Fenix.Core
open Fenix.Dsl

module GameTheme = FootballEngine.Theme

/// The Fenix theme built from the game's palette, and the colours views still read directly.
/// `sync` rebuilds both when Settings changes the palette; otherwise it is a reference check.
module Palette =

    let color (hex: string) : Color = Color.hex hex

    let fill value = { Color = value }
    let stroke colorValue = { Width = 1f; Color = colorValue }

    let displayFamily = GameTheme.DisplayFont
    let bodyFamily = GameTheme.TextFontName

    let private paletteOf (source: GameTheme.ThemePalette) : ThemePalette =
        { Variant = Dark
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
          Tooltip = color source.BgElevated
          TooltipText = color source.TextMain
          UiFamily = bodyFamily
          DisplayFamily = displayFamily
          MonoFamily = "JetBrains Mono" }

    let private build (source: GameTheme.ThemePalette) : Theme =
        let palette = paletteOf source
        let theme = Theme.fromPalette "Stadium Night" Comfortable 8f palette

        let style family size colorValue bold : ThemeTextStyle =
            { FontFamily = family
              Size = size
              Color = colorValue
              Bold = bold
              Italic = false }

        let sized (control: ThemeControl) height =
            { control with
                MinHeight = height
                Padding =
                    { Left = 16f
                      Right = 16f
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
                    UppercaseTitles = true }
            Buttons =
                { Primary = sized theme.Buttons.Primary 40f
                  Secondary = sized theme.Buttons.Secondary 40f
                  Ghost = sized theme.Buttons.Ghost 34f
                  Danger = sized theme.Buttons.Danger 40f }
            Interactive =
                { theme.Interactive with
                    HoverBorder = color source.BorderLight }
            Input =
                { theme.Input with
                    Background = palette.SurfaceSunken
                    Placeholder = palette.TextDim
                    HoverBorder = color source.BorderLight
                    Height = 38f }
            Table =
                { theme.Table with
                    HeaderBackground = palette.SurfaceRaised
                    HeaderText = palette.TextMuted
                    RowBackground = palette.Surface
                    AlternateRowBackground = palette.SurfaceSunken
                    RowText = palette.TextSecondary
                    Grid = palette.Border.WithOpacity 0.47f
                    SelectedBackground = palette.Accent.WithOpacity 0.16f
                    SelectedText = palette.Text } }

    let mutable private source = GameTheme.night
    let mutable private current = build GameTheme.night

    /// The theme for the current appearance settings.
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

    let text (size: float32) (colorValue: Color) (bold: bool) (family: string) : TextStyle =
        { FontFamily = family
          Size = size
          Color = colorValue
          Bold = bold
          Italic = false }

    let body size colorValue = text size colorValue false bodyFamily
    let bodyBold size colorValue = text size colorValue true bodyFamily
    let display size colorValue = text size colorValue true displayFamily

    let sync () =
        let palette = GameTheme.currentPalette.Value

        if not (obj.ReferenceEquals(palette, source)) then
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

    /// How much a player has in his legs, as every page colours it.
    let condition (value: int) : Color =
        if value >= 70 then success
        elif value >= 45 then warning
        else danger
