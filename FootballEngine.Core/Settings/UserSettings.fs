namespace FootballEngine.Settings

open System
open System.Text.Json
open System.Text.Json.Nodes

/// Which stretches of a live match are shown at normal speed.
type HighlightFilter =
    | All
    | GoalsOnly
    | KeyMoments

/// Core only stores the player's choice; the client maps it to render settings, so Core never depends on GPU code.
[<RequireQualifiedAccess>]
type ViewerQualityTier =
    | Low
    | Medium
    | High
    | Ultra

module ViewerQualityTier =

    let all =
        [ ViewerQualityTier.Low
          ViewerQualityTier.Medium
          ViewerQualityTier.High
          ViewerQualityTier.Ultra ]

/// How many frames a second a match draws. Every other page only draws when it changes.
[<RequireQualifiedAccess>]
type FrameRate =
    /// One for each refresh of the monitor.
    | Monitor
    | Capped of framesPerSecond: int
    /// As many as the computer can.
    | Unlimited

module FrameRate =

    /// The rates offered.
    let all =
        [ FrameRate.Monitor
          FrameRate.Capped 60
          FrameRate.Capped 120
          FrameRate.Capped 144
          FrameRate.Capped 240
          FrameRate.Unlimited ]

/// How much the world forgives. It never touches the ball or the players: a match is the same football at every level.
[<RequireQualifiedAccess>]
type Difficulty =
    | Relaxed
    | Standard
    | Demanding

module Difficulty =

    let all = [ Difficulty.Relaxed; Difficulty.Standard; Difficulty.Demanding ]

/// The six curated theme families, plus dynamic Club-Adaptive OKLCH theming.
[<RequireQualifiedAccess>]
type ThemePreset =
    | StadiumNight
    | TacticalSlate
    | FloodlitPitch
    | MatchdayPaper
    | StudioLight
    | ClubAdaptive

module ThemePreset =

    let all =
        [ ThemePreset.StadiumNight
          ThemePreset.TacticalSlate
          ThemePreset.FloodlitPitch
          ThemePreset.MatchdayPaper
          ThemePreset.StudioLight
          ThemePreset.ClubAdaptive ]

    let next (preset: ThemePreset) =
        let idx = all |> List.tryFindIndex ((=) preset) |> Option.defaultValue 0
        all[(idx + 1) % all.Length]

/// Polarity used by ClubAdaptive (the other five presets have an intrinsic Dark or Light polarity).
[<RequireQualifiedAccess>]
type ThemePolarity =
    | Dark
    | Light

module ThemePolarity =

    let all = [ ThemePolarity.Dark; ThemePolarity.Light ]

/// Orthogonal interface density: Comfortable for relaxed reading, Compact for data-dense scouting and squads.
[<RequireQualifiedAccess>]
type UiDensity =
    | Comfortable
    | Compact

module UiDensity =

    let all = [ UiDensity.Comfortable; UiDensity.Compact ]

type AppearanceSettings =
    {
        Theme: ThemePreset
        ClubAdaptiveVariant: ThemePolarity
        Density: UiDensity
        /// Optional "#RRGGBB" override. When None, the active theme preset supplies its own signature accent.
        Accent: string option
        /// Size of the whole interface; 1 is the designed size.
        UiScale: float
        /// Language code, as Localization names it.
        Language: string
        HighContrast: bool
    }

type MatchViewSettings =
    { HighlightFilter: HighlightFilter
      ViewerQuality: ViewerQualityTier
      FrameRate: FrameRate }

type SoundSettings =
    {
        /// Everything the match plays, 0 to 1.
        Volume: float
        /// The crowd's share of it, 0 to 1.
        Crowd: float
    }

/// The short explanations shown the first time a page matters.
type LessonSettings =
    {
        Enabled: bool
        /// Ids of the ones already read.
        Read: string list
    }

type DataSettings =
    { ActiveMods: string list
      ModOrder: string list }

/// Preferences of this computer, shared by every career.
type GlobalSettings =
    { Appearance: AppearanceSettings
      MatchView: MatchViewSettings
      Sound: SoundSettings
      Lessons: LessonSettings
      Data: DataSettings }

/// Choices that belong to one career and travel in its save.
type SaveSettings = { Difficulty: Difficulty }

module SaveSettings =

    let defaults: SaveSettings = { Difficulty = Difficulty.Standard }

module AppearanceSettings =

    /// The sizes offered. Below 0.9 body text stops being readable; above 1.5 a 1080p window no longer fits a page.
    let uiScales = [ 0.9; 1.0; 1.1; 1.25; 1.5 ]

    let isAccent (value: string) =
        not (isNull value)
        && value.Length = 7
        && value[0] = '#'
        && value |> Seq.skip 1 |> Seq.forall Char.IsAsciiHexDigit

    let defaults: AppearanceSettings =
        { Theme = ThemePreset.StadiumNight
          ClubAdaptiveVariant = ThemePolarity.Dark
          Density = UiDensity.Comfortable
          Accent = None
          UiScale = 1.0
          Language = "es"
          HighContrast = false }

module SoundSettings =

    /// The volumes offered.
    let levels = [ 0.0; 0.25; 0.5; 0.75; 1.0 ]

    let defaults: SoundSettings = { Volume = 0.75; Crowd = 0.75 }

module GlobalSettings =

    let defaults: GlobalSettings =
        { Appearance = AppearanceSettings.defaults
          MatchView =
            { HighlightFilter = KeyMoments
              // Quality first: cheaper tiers are derived from it.
              ViewerQuality = ViewerQualityTier.Ultra
              FrameRate = FrameRate.Unlimited }
          Sound = SoundSettings.defaults
          Lessons = { Enabled = true; Read = [] }
          Data = { ActiveMods = []; ModOrder = [] } }

    let private highlightFilters = [ All; GoalsOnly; KeyMoments ]

    let toJson (settings: GlobalSettings) : string =
        let list (values: string list) =
            JsonArray(
                values
                |> List.map (fun value -> JsonValue.Create value :> JsonNode)
                |> Array.ofList
            )

        let root = JsonObject()
        root["theme"] <- JsonValue.Create(string settings.Appearance.Theme)
        root["clubAdaptiveVariant"] <- JsonValue.Create(string settings.Appearance.ClubAdaptiveVariant)
        root["density"] <- JsonValue.Create(string settings.Appearance.Density)

        match settings.Appearance.Accent with
        | Some accent -> root["accent"] <- JsonValue.Create accent
        | None -> ()

        root["uiScale"] <- JsonValue.Create settings.Appearance.UiScale
        root["language"] <- JsonValue.Create settings.Appearance.Language
        root["highContrast"] <- JsonValue.Create settings.Appearance.HighContrast
        root["highlightFilter"] <- JsonValue.Create(string settings.MatchView.HighlightFilter)
        root["viewerQuality"] <- JsonValue.Create(string settings.MatchView.ViewerQuality)
        root["frameRate"] <- JsonValue.Create(string settings.MatchView.FrameRate)
        root["soundVolume"] <- JsonValue.Create settings.Sound.Volume
        root["crowdVolume"] <- JsonValue.Create settings.Sound.Crowd
        root["lessons"] <- JsonValue.Create settings.Lessons.Enabled
        root["lessonsRead"] <- list settings.Lessons.Read
        root["activeMods"] <- list settings.Data.ActiveMods
        root["modOrder"] <- list settings.Data.ModOrder
        root.ToJsonString(JsonSerializerOptions(WriteIndented = true))

    /// Reads a preferences file. A preference that is missing or no longer valid takes its default and leaves the others
    /// alone; only a file that is not a JSON object is an error.
    let fromJson (json: string) : Result<GlobalSettings, string> =
        try
            use document = JsonDocument.Parse json
            let root = document.RootElement

            if root.ValueKind <> JsonValueKind.Object then
                Error "The settings file must hold a JSON object"
            else
                let property (name: string) =
                    match root.TryGetProperty name with
                    | true, value -> Some value
                    | _ -> None

                let text name =
                    property name
                    |> Option.filter (fun value -> value.ValueKind = JsonValueKind.String)
                    |> Option.map _.GetString()

                let oneOf name (choices: 'a list) fallback =
                    text name
                    |> Option.bind (fun value -> choices |> List.tryFind (fun choice -> string choice = value))
                    |> Option.defaultValue fallback

                let numberOf name (choices: float list) fallback =
                    property name
                    |> Option.filter (fun value -> value.ValueKind = JsonValueKind.Number)
                    |> Option.map _.GetDouble()
                    |> Option.filter (fun value -> List.contains value choices)
                    |> Option.defaultValue fallback

                let texts name =
                    match property name with
                    | Some value when value.ValueKind = JsonValueKind.Array ->
                        [ for item in value.EnumerateArray() do
                              if item.ValueKind = JsonValueKind.String then
                                  item.GetString() ]
                    | _ -> []

                Ok
                    { Appearance =
                        { Theme = oneOf "theme" ThemePreset.all defaults.Appearance.Theme
                          ClubAdaptiveVariant =
                            oneOf "clubAdaptiveVariant" ThemePolarity.all defaults.Appearance.ClubAdaptiveVariant
                          Density = oneOf "density" UiDensity.all defaults.Appearance.Density
                          Accent = text "accent" |> Option.filter AppearanceSettings.isAccent
                          UiScale = numberOf "uiScale" AppearanceSettings.uiScales defaults.Appearance.UiScale
                          Language = text "language" |> Option.defaultValue defaults.Appearance.Language
                          HighContrast =
                            property "highContrast"
                            |> Option.exists (fun value -> value.ValueKind = JsonValueKind.True) }
                      MatchView =
                        { HighlightFilter = oneOf "highlightFilter" highlightFilters defaults.MatchView.HighlightFilter
                          ViewerQuality = oneOf "viewerQuality" ViewerQualityTier.all defaults.MatchView.ViewerQuality
                          FrameRate = oneOf "frameRate" FrameRate.all defaults.MatchView.FrameRate }
                      Sound =
                        { Volume = numberOf "soundVolume" SoundSettings.levels defaults.Sound.Volume
                          Crowd = numberOf "crowdVolume" SoundSettings.levels defaults.Sound.Crowd }
                      Lessons =
                        { Enabled =
                            property "lessons"
                            |> Option.forall (fun value -> value.ValueKind <> JsonValueKind.False)
                          Read = texts "lessonsRead" }
                      Data =
                        { ActiveMods = texts "activeMods"
                          ModOrder = texts "modOrder" } }
        with :? JsonException as error ->
            Error $"The settings file is not valid JSON: {error.Message}"
