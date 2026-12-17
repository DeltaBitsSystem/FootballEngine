namespace FootballEngine.Views

open Fenix.Core
open Fenix.Dsl

module GameTheme = FootballEngine.Theme

/// Fenix colours and type styles built from the game's own palette. `sync` runs once per
/// view so an appearance change in Settings reaches every screen without rebuilding modules.
module Palette =

    /// The game writes alpha first (#AARRGGBB); Fenix reads #RRGGBB or #RRGGBBAA.
    let color (hex: string) : Color =
        let value = hex.TrimStart('#')

        if value.Length = 8 then
            let channel index =
                System.Convert.ToByte(value.Substring(index * 2, 2), 16)

            Color.rgba (channel 1) (channel 2) (channel 3) (channel 0)
        else
            Color.hex hex

    let fill value = { Color = value }
    let stroke colorValue = { Width = 1f; Color = colorValue }

    let mutable bgMain = color GameTheme.night.BgMain
    let mutable bgSidebar = color GameTheme.night.BgSidebar
    let mutable bgCard = color GameTheme.night.BgCard
    let mutable bgCardHover = color GameTheme.night.BgCardHover
    let mutable bgElevated = color GameTheme.night.BgElevated
    let mutable bgSubtle = color GameTheme.night.BgSubtle
    let mutable border = color GameTheme.night.Border
    let mutable borderLight = color GameTheme.night.BorderLight
    let mutable borderStrong = color GameTheme.night.BorderStrong
    let mutable textMain = color GameTheme.night.TextMain
    let mutable textSub = color GameTheme.night.TextSub
    let mutable textMuted = color GameTheme.night.TextMuted
    let mutable textDim = color GameTheme.night.TextDim
    let mutable textFaint = color GameTheme.night.TextFaint
    let mutable accent = color GameTheme.night.Accent
    let mutable accentHover = color GameTheme.night.AccentHover
    let mutable accentPressed = color GameTheme.night.AccentPressed
    let mutable onAccent = color GameTheme.night.OnAccent
    let mutable accentAlt = color GameTheme.night.AccentAlt
    let mutable success = color GameTheme.night.Success
    let mutable warning = color GameTheme.night.Warning
    let mutable danger = color GameTheme.night.Danger
    let mutable hot = color GameTheme.night.Hot
    let mutable pitch = color GameTheme.night.Pitch
    let mutable pitchStripe = color GameTheme.night.PitchStripe
    let mutable focusRing = color GameTheme.night.FocusRing
    let mutable disabledSurface = color GameTheme.night.DisabledSurface
    let mutable disabledText = color GameTheme.night.DisabledText

    let displayFamily = GameTheme.DisplayFont
    let bodyFamily = GameTheme.TextFontName

    let text (size: float32) (colorValue: Color) (bold: bool) (family: string) : TextStyle =
        { FontFamily = family
          Size = size
          Color = colorValue
          Bold = bold
          Italic = false }

    let body size colorValue = text size colorValue false bodyFamily
    let bodyBold size colorValue = text size colorValue true bodyFamily
    let display size colorValue = text size colorValue true displayFamily

    let displayLight size colorValue =
        text size colorValue false displayFamily

    let sync () =
        let palette = GameTheme.currentPalette.Value

        bgMain <- color palette.BgMain
        bgSidebar <- color palette.BgSidebar
        bgCard <- color palette.BgCard
        bgCardHover <- color palette.BgCardHover
        bgElevated <- color palette.BgElevated
        bgSubtle <- color palette.BgSubtle
        border <- color palette.Border
        borderLight <- color palette.BorderLight
        borderStrong <- color palette.BorderStrong
        textMain <- color palette.TextMain
        textSub <- color palette.TextSub
        textMuted <- color palette.TextMuted
        textDim <- color palette.TextDim
        textFaint <- color palette.TextFaint
        accent <- color palette.Accent
        accentHover <- color palette.AccentHover
        accentPressed <- color palette.AccentPressed
        onAccent <- color palette.OnAccent
        accentAlt <- color palette.AccentAlt
        success <- color palette.Success
        warning <- color palette.Warning
        danger <- color palette.Danger
        hot <- color palette.Hot
        pitch <- color palette.Pitch
        pitchStripe <- color palette.PitchStripe
        focusRing <- color palette.FocusRing
        disabledSurface <- color palette.DisabledSurface
        disabledText <- color palette.DisabledText

    let uiTheme () =
        let dark = Themes.dark

        { dark with
            Name = "Stadium Night"
            Background = bgMain
            Surface = bgCard
            SurfaceRaised = bgElevated
            Accent =
                { dark.Accent with
                    Primary = accent
                    Hover = accentHover
                    Subtle =
                        { R = accent.R
                          G = accent.G
                          B = accent.B
                          A = 56uy } }
            Text =
                { dark.Text with
                    Primary =
                        { dark.Text.Primary with
                            FontFamily = bodyFamily
                            Size = 14f
                            Color = textMain }
                    Secondary =
                        { dark.Text.Secondary with
                            FontFamily = bodyFamily
                            Size = 13f
                            Color = textSub }
                    Muted =
                        { dark.Text.Muted with
                            FontFamily = bodyFamily
                            Size = 12f
                            Color = textMuted }
                    Dim =
                        { dark.Text.Dim with
                            FontFamily = bodyFamily
                            Size = 11f
                            Color = textDim }
                    OnAccent =
                        { dark.Text.OnAccent with
                            FontFamily = bodyFamily
                            Color = onAccent } }
            Danger = danger
            Success = success
            Warning = warning
            Info = accentAlt
            Border = { Default = border; Width = 1f }
            CornerRadius = 8f
            Chrome =
                { dark.Chrome with
                    MenuBar = bgSidebar
                    Toolbar = bgCard
                    Sidebar = bgSidebar
                    StatusBar = bgSidebar
                    Canvas = bgMain
                    Border = border }
            Interactive =
                { dark.Interactive with
                    HoverBackground = bgCardHover
                    PressedBackground = bgElevated
                    HoverBorder = borderLight
                    PressedBorder = borderStrong }
            Input =
                { dark.Input with
                    Background = bgSubtle
                    Border = border
                    Text = textMain
                    Placeholder = textDim
                    Caret = accent
                    Selection =
                        { R = accent.R
                          G = accent.G
                          B = accent.B
                          A = 64uy }
                    SelectionText = textMain
                    HoverBorder = borderLight
                    FocusBorder = accent
                    Height = 38f
                    Radius = 8f }
            Table =
                { dark.Table with
                    HeaderBackground = bgElevated
                    HeaderText = textMuted
                    RowBackground = bgCard
                    AlternateRowBackground = bgSubtle
                    RowText = textSub
                    Grid =
                        { R = border.R
                          G = border.G
                          B = border.B
                          A = 120uy }
                    SelectedBackground =
                        { R = accent.R
                          G = accent.G
                          B = accent.B
                          A = 40uy }
                    SelectedText = textMain } }
