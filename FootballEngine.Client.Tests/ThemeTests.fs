namespace FootballEngine.Client.Tests

open Expecto
open FootballEngine
open FootballEngine.Settings

module ThemeTests =

    let private assertReadablePalette (label: string) (pal: Theme.ThemePalette) =
        let mainRatio = Theme.contrastRatio pal.TextMain pal.BgCard
        let subRatio = Theme.contrastRatio pal.TextSub pal.BgCard
        let mutedRatio = Theme.contrastRatio pal.TextMuted pal.BgCard
        let accentRatio = Theme.contrastRatio pal.Accent pal.BgCard
        let onAccentRatio = Theme.contrastRatio pal.OnAccent pal.Accent
        let sidebarRatio = Theme.contrastRatio pal.TextMain pal.BgSidebar

        Expect.isGreaterThanOrEqual
            mainRatio
            7.0
            $"{label}: TextMain ({pal.TextMain}) on BgCard ({pal.BgCard}) should exceed 7:1 (got {mainRatio:F2})"

        Expect.isGreaterThanOrEqual
            subRatio
            5.0
            $"{label}: TextSub ({pal.TextSub}) on BgCard ({pal.BgCard}) should exceed 5:1 (got {subRatio:F2})"

        Expect.isGreaterThanOrEqual
            mutedRatio
            4.5
            $"{label}: TextMuted ({pal.TextMuted}) on BgCard ({pal.BgCard}) should meet AA 4.5:1 (got {mutedRatio:F2})"

        Expect.isGreaterThanOrEqual
            accentRatio
            4.5
            $"{label}: Accent ({pal.Accent}) on BgCard ({pal.BgCard}) should meet AA 4.5:1 (got {accentRatio:F2})"

        Expect.isGreaterThanOrEqual
            onAccentRatio
            4.5
            $"{label}: OnAccent ({pal.OnAccent}) on Accent ({pal.Accent}) should meet AA 4.5:1 (got {onAccentRatio:F2})"

        Expect.isGreaterThanOrEqual
            sidebarRatio
            7.0
            $"{label}: TextMain on BgSidebar should exceed 7:1 (got {sidebarRatio:F2})"

    let tests =
        testList
            "Theme"
            [ test "all 6 curated themes meet WCAG AA/AAA contrast in normal and high-contrast modes" {
                  for preset in ThemePreset.all do
                      for hc in [ false; true ] do
                          let settings =
                              { AppearanceSettings.defaults with
                                  Theme = preset
                                  HighContrast = hc }

                          let pal = Theme.paletteFor settings (Some "#C8102E")
                          assertReadablePalette $"{preset} (HC={hc})" pal
              }

              test "ClubAdaptive stays accessible across extreme kit colours in both Dark and Light polarities" {
                  let kits =
                      [ "black", "#050505"
                        "white", "#FFFFFF"
                        "yellow", "#F7E338"
                        "navy", "#0D1B3E"
                        "crimson", "#C8102E"
                        "sky", "#6CACE4"
                        "green", "#0B5D3B" ]

                  for polarity in ThemePolarity.all do
                      for name, hex in kits do
                          let settings =
                              { AppearanceSettings.defaults with
                                  Theme = ThemePreset.ClubAdaptive
                                  ClubAdaptiveVariant = polarity }

                          let pal = Theme.paletteFor settings (Some hex)
                          assertReadablePalette $"ClubAdaptive/{polarity}/{name}" pal
              }

              test "custom accent overrides are OKLCH-clamped to stay legible on both dark and light surfaces" {
                  let customAccents = [ "#E2B448"; "#38BDF8"; "#10141A"; "#F8FAFC"; "#E85662" ]

                  for preset in [ ThemePreset.StadiumNight; ThemePreset.MatchdayPaper; ThemePreset.StudioLight ] do
                      for accent in customAccents do
                          let settings =
                              { AppearanceSettings.defaults with
                                  Theme = preset
                                  Accent = Some accent }

                          let pal = Theme.paletteFor settings None
                          assertReadablePalette $"{preset} + override {accent}" pal
              }

              test "OKLCH round-trip preserves colour accurately" {
                  for hex in [ "#E2B448"; "#38BDF8"; "#1D4ED8"; "#047857"; "#C8102E"; "#F2EFE9" ] do
                      let l, c, h = Theme.Oklch.ofHex hex
                      let back = Theme.Oklch.toHex l c h
                      let r1, g1, b1 = Theme.rgbOf hex
                      let r2, g2, b2 = Theme.rgbOf back
                      Expect.isLessThanOrEqual (abs (int r1 - int r2)) 2 $"R round-trip {hex} -> {back}"
                      Expect.isLessThanOrEqual (abs (int g1 - int g2)) 2 $"G round-trip {hex} -> {back}"
                      Expect.isLessThanOrEqual (abs (int b1 - int b2)) 2 $"B round-trip {hex} -> {back}"
              }

              test "ThemePreset.next cycles cleanly through all six presets" {
                  let cycled =
                      [ 1..6 ]
                      |> List.scan (fun acc _ -> ThemePreset.next acc) ThemePreset.StadiumNight

                  Expect.equal (cycled |> List.take 6) ThemePreset.all "visits every preset once"
                  Expect.equal (List.last cycled) ThemePreset.StadiumNight "wraps back to start"
              } ]
