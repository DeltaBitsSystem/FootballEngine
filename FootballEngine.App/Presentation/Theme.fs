namespace FootballEngine

open System
open FootballEngine.Settings

/// "Stadium at night": a night sky, cards lit from above, one gold accent for actions, the grass
/// of a floodlit pitch, and broadcast-style condensed numerals. Every view reads colours from the
/// values below, and `usePalette` swaps them at runtime, so an accent or contrast change reaches
/// the whole app.
module Theme =

    type ThemePalette =
        { BgMain: string
          BgSidebar: string
          BgCard: string
          BgCardHover: string
          BgElevated: string
          BgSubtle: string
          Border: string
          BorderLight: string
          BorderStrong: string
          TextMain: string
          TextSub: string
          TextMuted: string
          TextDim: string
          TextFaint: string
          Accent: string
          AccentHover: string
          AccentPressed: string
          OnAccent: string
          AccentAlt: string
          Success: string
          Warning: string
          Danger: string
          Hot: string
          Pitch: string
          PitchStripe: string
          FocusRing: string
          DisabledSurface: string
          DisabledText: string }

    /// Red, green and blue bytes of "#RRGGBB" or "#AARRGGBB".
    let rgbOf (hex: string) : byte * byte * byte =
        let value = hex.TrimStart('#')
        let rgb = if value.Length = 8 then value.Substring(2, 6) else value

        let channel index =
            Convert.ToByte(rgb.Substring(index * 2, 2), 16)

        channel 0, channel 1, channel 2

    let private relativeLuminance (hex: string) =
        let r, g, b = rgbOf hex

        let channel (value: byte) =
            let normalized = float value / 255.0

            if normalized <= 0.03928 then
                normalized / 12.92
            else
                ((normalized + 0.055) / 1.055) ** 2.4

        0.2126 * channel r + 0.7152 * channel g + 0.0722 * channel b

    let contrastRatio (foreground: string) (background: string) : float =
        let foregroundLuminance = relativeLuminance foreground
        let backgroundLuminance = relativeLuminance background
        let lighter = max foregroundLuminance backgroundLuminance
        let darker = min foregroundLuminance backgroundLuminance
        (lighter + 0.05) / (darker + 0.05)

    let meetsAaTextContrast (foreground: string) (background: string) =
        contrastRatio foreground background >= 4.5

    let night: ThemePalette =
        { BgMain = "#0D0F12"
          BgSidebar = "#111418"
          BgCard = "#161A20"
          BgCardHover = "#1F242D"
          BgElevated = "#252B36"
          BgSubtle = "#13161B"
          Border = "#252A33"
          BorderLight = "#323844"
          BorderStrong = "#4A5262"
          TextMain = "#F2EFE9"
          TextSub = "#D0CCC4"
          TextMuted = "#969188"
          TextDim = "#7A766E"
          TextFaint = "#58554F"
          Accent = "#E2B448"
          AccentHover = "#ECC66B"
          AccentPressed = "#C79A32"
          OnAccent = "#0D0F12"
          AccentAlt = "#5B9EE8"
          // Floodlit grass rather than mint: the status green belongs to the same pitch as Pitch,
          // light enough for 7:1 on cards.
          Success = "#5DBB78"
          Warning = "#E8A838"
          Danger = "#E85662"
          Hot = "#E87A3E"
          // Mowing stripes of a pitch under floodlights, darkened to sit beside the night greys.
          Pitch = "#1B4A2A"
          PitchStripe = "#245C36"
          FocusRing = "#F2EFE9"
          DisabledSurface = "#1F242D"
          DisabledText = "#58554F" }

    // Accents shipped before the redesign were defaults, not choices; they map to the new default.
    let private retiredDefaultAccents = set [ "#00d492"; "#19d3a2"; "#c8f031" ]

    let paletteForSettings (settings: AppearanceSettings) : ThemePalette =
        let configured =
            if isNull settings.Accent then
                ""
            else
                settings.Accent.Trim()

        let accent =
            let valid =
                configured.StartsWith "#"
                && (try
                        rgbOf configured |> ignore
                        configured.Length = 7 || configured.Length = 9
                    with _ ->
                        false)

            if not valid || retiredDefaultAccents.Contains(configured.ToLowerInvariant()) then
                night.Accent
            else
                configured

        let custom = accent <> night.Accent

        // A custom accent keeps text on it readable: dark ink on light accents, white on dark ones.
        let onAccent =
            if meetsAaTextContrast night.OnAccent accent then
                night.OnAccent
            else
                "#FFFFFF"

        let palette =
            { night with
                Accent = accent
                AccentHover = if custom then accent else night.AccentHover
                AccentPressed = if custom then accent else night.AccentPressed
                OnAccent = onAccent }

        if settings.HighContrast then
            { palette with
                Border = "#5C7099"
                BorderLight = "#7487B0"
                BorderStrong = "#A3B1CC"
                TextMain = "#FFFFFF"
                TextSub = "#EEF2F6"
                TextMuted = "#CDD7EA"
                TextDim = "#BCC8DE"
                TextFaint = "#93A3C4"
                FocusRing = "#FFFFFF"
                DisabledText = "#A3B1CC" }
        else
            palette

    // Runtime colour values. Views read these names at render time; `usePalette` rewrites them.
    let mutable Accent = night.Accent
    let mutable Success = night.Success
    let mutable Warning = night.Warning
    let mutable Danger = night.Danger

    // Crisp editorial geometry: sharp architectural corners (2-6 px) instead of bubbly SaaS pills.
    let RadiusXs = 2.0
    let RadiusSm = 3.0
    let RadiusMd = 4.0
    let RadiusLg = 4.0
    let RadiusXl = 6.0
    let RadiusPill = 3.0

    /// Inter for reading, Barlow Condensed for scoreboard numerals and headings.
    /// Both ship with the Fenix renderer, so no font asset is registered here.
    let TextFontName = "Inter"
    let DisplayFont = "Barlow Condensed"

    type ColorTokens =
        { Canvas: string
          Surface1: string
          Surface2: string
          Surface3: string
          BorderSubtle: string
          TextPrimary: string
          TextSecondary: string
          TextMuted: string
          Accent: string
          AccentStrong: string
          Positive: string
          Warning: string
          Negative: string
          Info: string
          FocusRing: string
          OnAccent: string
          DisabledSurface: string
          DisabledText: string }

    type TypographyTokens =
        { Family: string
          Detail: float
          Body: float
          Emphasis: float
          Section: float
          Page: float
          Hero: float
          LineDetail: float
          LineBody: float
          LineHeading: float
          TabularNumerals: string }

    type RadiusTokens =
        { Control: float
          Panel: float
          Hero: float
          Pill: float }

    type ThemeTokens =
        { Colors: ColorTokens
          Typography: TypographyTokens
          Radii: RadiusTokens }

    let private colorsFromPalette (palette: ThemePalette) : ColorTokens =
        { Canvas = palette.BgMain
          Surface1 = palette.BgSidebar
          Surface2 = palette.BgCard
          Surface3 = palette.BgCardHover
          BorderSubtle = palette.Border
          TextPrimary = palette.TextMain
          TextSecondary = palette.TextSub
          TextMuted = palette.TextMuted
          Accent = palette.Accent
          AccentStrong = palette.AccentPressed
          Positive = palette.Success
          Warning = palette.Warning
          Negative = palette.Danger
          Info = palette.AccentAlt
          FocusRing = palette.FocusRing
          OnAccent = palette.OnAccent
          DisabledSurface = palette.DisabledSurface
          DisabledText = palette.DisabledText }

    let private typographyFor (fontScale: float) : TypographyTokens =
        let scale =
            if Double.IsNaN fontScale then
                1.0
            else
                max 0.7 (min 1.5 fontScale)

        let readable minimum baseSize = max minimum (baseSize * scale)

        { Family = TextFontName
          Detail = readable 12.0 12.0
          Body = readable 12.0 14.0
          Emphasis = readable 12.0 16.0
          Section = readable 20.0 22.0
          Page = readable 30.0 40.0
          Hero = readable 40.0 56.0
          LineDetail = readable 16.0 16.0
          LineBody = readable 20.0 20.0
          LineHeading = readable 26.0 28.0
          TabularNumerals = "tnum" }

    let tokensForSettings (settings: AppearanceSettings) : ThemeTokens =
        { Colors = colorsFromPalette (paletteForSettings settings)
          Typography = typographyFor settings.FontScale
          Radii =
            { Control = RadiusSm
              Panel = RadiusMd
              Hero = RadiusMd
              Pill = RadiusSm } }

    let defaultTokens = tokensForSettings AppearanceSettings.defaults
    let currentTokens: ThemeTokens ref = ref defaultTokens

    let currentPalette: ThemePalette ref =
        ref (paletteForSettings AppearanceSettings.defaults)

    /// Makes the palette current everywhere: the named colours views read and the token record.
    let usePalette (palette: ThemePalette) =
        currentPalette.Value <- palette

        currentTokens.Value <-
            { currentTokens.Value with
                Colors = colorsFromPalette palette }

        Accent <- palette.Accent
        Success <- palette.Success
        Warning <- palette.Warning
        Danger <- palette.Danger


    let applySettings (settings: AppearanceSettings) : unit =
        currentTokens.Value <- tokensForSettings settings
        usePalette (paletteForSettings settings)

    let moraleColor morale =
        if morale > 72 then Success
        elif morale > 45 then Warning
        else Danger
