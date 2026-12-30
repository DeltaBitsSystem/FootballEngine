namespace FootballEngine

open System
open FootballEngine.Settings

/// Perceptual OKLCH multi-theme engine for FootballEngine.
/// Builds six distinct, accessible theme families (Dark, Light, and dynamic Club-Adaptive) plus orthogonal
/// density and high-contrast modes, all mapped cleanly into Fenix's `Theme.fromPalette`.
module Theme =

    type ThemePalette =
        { Name: string
          Preset: ThemePreset
          IsDark: bool
          Density: UiDensity
          BgMain: string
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

    let hexOf (r: byte) (g: byte) (b: byte) : string = sprintf "#%02X%02X%02X" r g b

    let private toLinear (channel: byte) =
        let value = float channel / 255.0

        if value <= 0.04045 then
            value / 12.92
        else
            Math.Pow((value + 0.055) / 1.055, 2.4)

    let private toGamma (value: float) =
        if value <= 0.0031308 then
            12.92 * value
        else
            1.055 * Math.Pow(value, 1.0 / 2.4) - 0.055

    /// Perceptual OKLCH color conversions (identical math to Fenix.Dsl.Oklch so App stays independent of GPU/UI libs).
    module Oklch =
        let ofHex (hex: string) : float * float * float =
            let rB, gB, bB = rgbOf hex
            let r, g, b = toLinear rB, toLinear gB, toLinear bB
            let l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b)
            let m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b)
            let s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)
            let lightness = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s
            let a = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s
            let bb = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s
            let hue = (Math.Atan2(bb, a) * 180.0 / Math.PI + 360.0) % 360.0
            lightness, Math.Sqrt(a * a + bb * bb), hue

        let private linearRgb lightness chroma hue =
            let radians = hue * Math.PI / 180.0
            let a = chroma * Math.Cos radians
            let b = chroma * Math.Sin radians
            let l = Math.Pow(lightness + 0.3963377774 * a + 0.2158037573 * b, 3.0)
            let m = Math.Pow(lightness - 0.1055613458 * a - 0.0638541728 * b, 3.0)
            let s = Math.Pow(lightness - 0.0894841775 * a - 1.2914855480 * b, 3.0)

            4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
            -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
            -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s

        let private inGamut (r, g, b) =
            let inside value = value >= -0.0001 && value <= 1.0001
            inside r && inside g && inside b

        let toHex (lightness: float) (chroma: float) (hue: float) : string =
            let lightness = Math.Clamp(lightness, 0.0, 1.0)
            let mutable low = 0.0
            let mutable high = max chroma 0.0

            if not (inGamut (linearRgb lightness high hue)) then
                for _ in 1..20 do
                    let middle = (low + high) / 2.0

                    if inGamut (linearRgb lightness middle hue) then
                        low <- middle
                    else
                        high <- middle

                high <- low

            let r, g, b = linearRgb lightness high hue

            let channel value =
                byte (Math.Round(Math.Clamp(toGamma value, 0.0, 1.0) * 255.0))

            hexOf (channel r) (channel g) (channel b)

    let private relativeLuminance (hex: string) : float =
        let r, g, b = rgbOf hex
        0.2126 * toLinear r + 0.7152 * toLinear g + 0.0722 * toLinear b

    let contrastRatio (foreground: string) (background: string) : float =
        let foregroundLuminance = relativeLuminance foreground
        let backgroundLuminance = relativeLuminance background
        let lighter = max foregroundLuminance backgroundLuminance
        let darker = min foregroundLuminance backgroundLuminance
        (lighter + 0.05) / (darker + 0.05)

    let meetsAaTextContrast (foreground: string) (background: string) =
        contrastRatio foreground background >= 4.5

    /// Clamps an accent hex in OKLCH lightness until it achieves at least `minRatio` against `surfaceHex`.
    let private clampAccent (isDark: bool) (surfaceHex: string) (minRatio: float) (hex: string) : string =
        let l0, c0, h0 = Oklch.ofHex hex

        if contrastRatio hex surfaceHex >= minRatio then
            hex
        else
            let step = if isDark then 0.015 else -0.015

            let rec loop l attempts =
                let candidate = Oklch.toHex l c0 h0

                if contrastRatio candidate surfaceHex >= minRatio || attempts <= 0 then
                    candidate
                else
                    loop (Math.Clamp(l + step, 0.08, 0.96)) (attempts - 1)

            loop l0 60

    let private onAccentFor (accentHex: string) : string =
        let darkInk = "#0D0F12"
        let lightInk = "#FFFFFF"

        if contrastRatio darkInk accentHex >= contrastRatio lightInk accentHex then
            darkInk
        else
            lightInk

    let private accentStates (isDark: bool) (accentHex: string) =
        let l, c, h = Oklch.ofHex accentHex
        let hoverDelta = if isDark then 0.055 else -0.055
        let pressDelta = if isDark then -0.06 else 0.05

        Oklch.toHex (Math.Clamp(l + hoverDelta, 0.12, 0.95)) c h,
        Oklch.toHex (Math.Clamp(l + pressDelta, 0.10, 0.92)) c h,
        onAccentFor accentHex

    // ---- 6 Curated OKLCH Theme Families ----

    /// 1. Stadium Night (Default Dark): warm obsidian slate, parchment ink, floodlit gold & grass green.
    let night: ThemePalette =
        { Name = "Stadium Night"
          Preset = ThemePreset.StadiumNight
          IsDark = true
          Density = UiDensity.Comfortable
          BgMain = "#0D0F12"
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
          Success = "#5DBB78"
          Warning = "#E8A838"
          Danger = "#E85662"
          Hot = "#E87A3E"
          Pitch = "#1B4A2A"
          PitchStripe = "#245C36"
          FocusRing = "#F2EFE9"
          DisabledSurface = "#1F242D"
          DisabledText = "#58554F" }

    /// 2. Tactical Slate (Analytical Dark): midnight indigo-graphite with broadcast cyan & coral accents.
    let tacticalSlate: ThemePalette =
        let n l = Oklch.toHex l 0.020 258.0
        let t l = Oklch.toHex l 0.010 250.0
        let accent = "#38BDF8"
        let ah, ap, oa = accentStates true accent

        { Name = "Tactical Slate"
          Preset = ThemePreset.TacticalSlate
          IsDark = true
          Density = UiDensity.Comfortable
          BgMain = n 0.145
          BgSidebar = n 0.168
          BgCard = n 0.195
          BgCardHover = n 0.238
          BgElevated = n 0.268
          BgSubtle = n 0.175
          Border = n 0.285
          BorderLight = n 0.345
          BorderStrong = n 0.445
          TextMain = t 0.945
          TextSub = t 0.810
          TextMuted = t 0.665
          TextDim = t 0.565
          TextFaint = t 0.445
          Accent = accent
          AccentHover = ah
          AccentPressed = ap
          OnAccent = oa
          AccentAlt = "#818CF8"
          Success = "#34D399"
          Warning = "#FBBF24"
          Danger = "#FB7185"
          Hot = "#F97316"
          Pitch = "#143D30"
          PitchStripe = "#1C4F3E"
          FocusRing = "#38BDF8"
          DisabledSurface = n 0.225
          DisabledText = t 0.460 }

    /// 3. Floodlit Pitch (Turf Heritage Dark): deep stadium forest-charcoal with warm ivory & lime-gold.
    let floodlitPitch: ThemePalette =
        let n l = Oklch.toHex l 0.016 155.0
        let t l = Oklch.toHex l 0.010 115.0
        let accent = "#C6E34B"
        let ah, ap, oa = accentStates true accent

        { Name = "Floodlit Pitch"
          Preset = ThemePreset.FloodlitPitch
          IsDark = true
          Density = UiDensity.Comfortable
          BgMain = n 0.145
          BgSidebar = n 0.168
          BgCard = n 0.195
          BgCardHover = n 0.238
          BgElevated = n 0.268
          BgSubtle = n 0.174
          Border = n 0.282
          BorderLight = n 0.342
          BorderStrong = n 0.440
          TextMain = t 0.950
          TextSub = t 0.820
          TextMuted = t 0.675
          TextDim = t 0.570
          TextFaint = t 0.450
          Accent = accent
          AccentHover = ah
          AccentPressed = ap
          OnAccent = oa
          AccentAlt = "#4CC9B0"
          Success = "#4ADE80"
          Warning = "#F5B041"
          Danger = "#F2646D"
          Hot = "#F59E0B"
          Pitch = "#194C2B"
          PitchStripe = "#226138"
          FocusRing = "#C6E34B"
          DisabledSurface = n 0.225
          DisabledText = t 0.465 }

    /// 4. Matchday Paper (Editorial Daylight Light): warm newsprint ivory, charcoal ink, royal navy & vermilion.
    let matchdayPaper: ThemePalette =
        let n l = Oklch.toHex l 0.012 82.0
        let t l = Oklch.toHex l 0.010 75.0
        let accent = "#1D4ED8"
        let ah, ap, oa = accentStates false accent

        { Name = "Matchday Paper"
          Preset = ThemePreset.MatchdayPaper
          IsDark = false
          Density = UiDensity.Comfortable
          BgMain = n 0.945
          BgSidebar = n 0.918
          BgCard = n 0.988
          BgCardHover = n 0.905
          BgElevated = n 0.930
          BgSubtle = n 0.955
          Border = n 0.845
          BorderLight = n 0.770
          BorderStrong = n 0.640
          TextMain = t 0.195
          TextSub = t 0.340
          TextMuted = t 0.470
          TextDim = t 0.545
          TextFaint = t 0.640
          Accent = accent
          AccentHover = ah
          AccentPressed = ap
          OnAccent = oa
          AccentAlt = "#0369A1"
          Success = "#15803D"
          Warning = "#B45309"
          Danger = "#C81E2B"
          Hot = "#C2410C"
          Pitch = "#23693B"
          PitchStripe = "#2B7A46"
          FocusRing = "#1D4ED8"
          DisabledSurface = n 0.905
          DisabledText = t 0.600 }

    /// 5. Studio Light (Clean Analytical Light): crisp cool alabaster, deep slate ink, tactical emerald.
    let studioLight: ThemePalette =
        let n l = Oklch.toHex l 0.007 245.0
        let t l = Oklch.toHex l 0.012 250.0
        let accent = "#047857"
        let ah, ap, oa = accentStates false accent

        { Name = "Studio Light"
          Preset = ThemePreset.StudioLight
          IsDark = false
          Density = UiDensity.Comfortable
          BgMain = n 0.955
          BgSidebar = n 0.930
          BgCard = n 0.995
          BgCardHover = n 0.915
          BgElevated = n 0.940
          BgSubtle = n 0.965
          Border = n 0.860
          BorderLight = n 0.785
          BorderStrong = n 0.660
          TextMain = t 0.185
          TextSub = t 0.335
          TextMuted = t 0.470
          TextDim = t 0.550
          TextFaint = t 0.645
          Accent = accent
          AccentHover = ah
          AccentPressed = ap
          OnAccent = oa
          AccentAlt = "#1D4ED8"
          Success = "#15803D"
          Warning = "#B45309"
          Danger = "#BE123C"
          Hot = "#C2410C"
          Pitch = "#22663A"
          PitchStripe = "#2A7745"
          FocusRing = "#047857"
          DisabledSurface = n 0.915
          DisabledText = t 0.605 }

    /// 6. Club Adaptive (Dynamic OKLCH): derives subtle neutral tint and accessible accent from the managed club's kit.
    let clubAdaptive (variant: ThemePolarity) (clubPrimaryHex: string option) : ThemePalette =
        let isDark = variant = ThemePolarity.Dark

        let baseHue, accentChroma =
            match clubPrimaryHex |> Option.filter AppearanceSettings.isAccent with
            | Some hex ->
                let _, c, h = Oklch.ofHex hex

                if c < 0.035 then
                    // Achromatic club kits (white/black/silver) keep refined slate neutrals + classic gold/royal accent.
                    245.0, (if isDark then 0.13 else 0.15)
                else
                    h, Math.Clamp(c, 0.12, 0.17)
            | None -> 240.0, (if isDark then 0.13 else 0.15)

        let accentHue =
            match clubPrimaryHex |> Option.filter AppearanceSettings.isAccent with
            | Some hex ->
                let _, c, h = Oklch.ofHex hex
                if c < 0.035 then (if isDark then 85.0 else 255.0) else h
            | None -> if isDark then 85.0 else 255.0

        if isDark then
            let n l = Oklch.toHex l 0.015 baseHue
            let t l = Oklch.toHex l 0.008 baseHue
            let card = n 0.195

            let rawAccent = Oklch.toHex 0.76 accentChroma accentHue
            let accent = clampAccent true card 5.5 rawAccent
            let ah, ap, oa = accentStates true accent

            { Name = "Club Adaptive"
              Preset = ThemePreset.ClubAdaptive
              IsDark = true
              Density = UiDensity.Comfortable
              BgMain = n 0.145
              BgSidebar = n 0.168
              BgCard = card
              BgCardHover = n 0.238
              BgElevated = n 0.268
              BgSubtle = n 0.174
              Border = n 0.285
              BorderLight = n 0.345
              BorderStrong = n 0.445
              TextMain = t 0.945
              TextSub = t 0.815
              TextMuted = t 0.670
              TextDim = t 0.565
              TextFaint = t 0.450
              Accent = accent
              AccentHover = ah
              AccentPressed = ap
              OnAccent = oa
              AccentAlt = "#5B9EE8"
              Success = "#5DBB78"
              Warning = "#E8A838"
              Danger = "#E85662"
              Hot = "#E87A3E"
              Pitch = "#1B4A2A"
              PitchStripe = "#245C36"
              FocusRing = accent
              DisabledSurface = n 0.225
              DisabledText = t 0.460 }
        else
            let n l = Oklch.toHex l 0.010 baseHue
            let t l = Oklch.toHex l 0.010 baseHue
            let card = n 0.990

            let rawAccent = Oklch.toHex 0.44 accentChroma accentHue
            let accent = clampAccent false card 5.2 rawAccent
            let ah, ap, oa = accentStates false accent

            { Name = "Club Adaptive"
              Preset = ThemePreset.ClubAdaptive
              IsDark = false
              Density = UiDensity.Comfortable
              BgMain = n 0.950
              BgSidebar = n 0.924
              BgCard = card
              BgCardHover = n 0.910
              BgElevated = n 0.935
              BgSubtle = n 0.960
              Border = n 0.855
              BorderLight = n 0.780
              BorderStrong = n 0.650
              TextMain = t 0.190
              TextSub = t 0.335
              TextMuted = t 0.470
              TextDim = t 0.548
              TextFaint = t 0.642
              Accent = accent
              AccentHover = ah
              AccentPressed = ap
              OnAccent = oa
              AccentAlt = "#0369A1"
              Success = "#15803D"
              Warning = "#B45309"
              Danger = "#C81E2B"
              Hot = "#C2410C"
              Pitch = "#23693B"
              PitchStripe = "#2B7A46"
              FocusRing = accent
              DisabledSurface = n 0.910
              DisabledText = t 0.600 }

    let basePaletteFor
        (preset: ThemePreset)
        (clubVariant: ThemePolarity)
        (clubPrimaryHex: string option)
        : ThemePalette =
        match preset with
        | ThemePreset.StadiumNight -> night
        | ThemePreset.TacticalSlate -> tacticalSlate
        | ThemePreset.FloodlitPitch -> floodlitPitch
        | ThemePreset.MatchdayPaper -> matchdayPaper
        | ThemePreset.StudioLight -> studioLight
        | ThemePreset.ClubAdaptive -> clubAdaptive clubVariant clubPrimaryHex

    /// Resolves the complete palette for user appearance settings and optional active club primary kit hex.
    let paletteFor (settings: AppearanceSettings) (clubPrimaryHex: string option) : ThemePalette =
        let basePal =
            basePaletteFor settings.Theme settings.ClubAdaptiveVariant clubPrimaryHex

        let withAccent =
            match settings.Accent |> Option.filter AppearanceSettings.isAccent with
            | Some customHex ->
                let clamped = clampAccent basePal.IsDark basePal.BgCard 4.6 customHex
                let ah, ap, oa = accentStates basePal.IsDark clamped

                { basePal with
                    Accent = clamped
                    AccentHover = ah
                    AccentPressed = ap
                    OnAccent = oa }
            | None -> basePal

        let withDensity =
            { withAccent with
                Density = settings.Density }

        if settings.HighContrast then
            if withDensity.IsDark then
                { withDensity with
                    BgMain = "#06080B"
                    BgSidebar = "#0B0E13"
                    BgCard = "#10141B"
                    Border = "#64748B"
                    BorderLight = "#8194B0"
                    BorderStrong = "#B0C0D8"
                    TextMain = "#FFFFFF"
                    TextSub = "#F0F4FA"
                    TextMuted = "#D2DCEB"
                    TextDim = "#B8C6DC"
                    TextFaint = "#94A6C4"
                    FocusRing = "#FFFFFF"
                    DisabledText = "#A3B1CC" }
            else
                { withDensity with
                    BgMain = "#F4F5F7"
                    BgSidebar = "#E6E9EE"
                    BgCard = "#FFFFFF"
                    Border = "#475569"
                    BorderLight = "#334155"
                    BorderStrong = "#0F172A"
                    TextMain = "#090B0E"
                    TextSub = "#1E293B"
                    TextMuted = "#334155"
                    TextDim = "#475569"
                    TextFaint = "#64748B"
                    FocusRing = "#090B0E"
                    DisabledText = "#475569" }
        else
            withDensity

    let paletteForSettings (settings: AppearanceSettings) : ThemePalette = paletteFor settings None

    // Runtime colour values. Views read these names at render time; `usePalette` rewrites them.
    let mutable Accent = night.Accent
    let mutable Success = night.Success
    let mutable Warning = night.Warning
    let mutable Danger = night.Danger

    let RadiusSm = 3.0
    let RadiusMd = 6.0

    /// Inter for editorial reading, Barlow Condensed for scoreboard headings, JetBrains Mono for tabular figures.
    /// All three ship with the Fenix renderer.
    let TextFontName = "Inter"
    let DisplayFont = "Barlow Condensed"
    let MonoFont = "JetBrains Mono"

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

    let private typography: TypographyTokens =
        { Family = TextFontName
          Detail = 12.0
          Body = 14.0
          Emphasis = 16.0
          Section = 22.0
          Page = 40.0
          Hero = 56.0
          LineDetail = 16.0
          LineBody = 20.0
          LineHeading = 28.0
          TabularNumerals = "tnum" }

    let tokensForSettings (settings: AppearanceSettings) : ThemeTokens =
        { Colors = colorsFromPalette (paletteForSettings settings)
          Typography = typography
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

    let moraleColor morale =
        if morale > 72 then Success
        elif morale > 45 then Warning
        else Danger
