namespace FootballEngine.Client.Match3D

open System
open System.IO
open System.Text.Json

/// The visual signature of an invented sponsor; colours are sRGB hex as authored.
type BoardSponsor =
    { Name: string
      Tagline: string
      Ground: string
      Ink: string
      Accent: string
      Mark: string }

/// One entry of the rotation: a club or competition creative, or a sponsor by name.
type BoardSlot =
    | HomeClub
    | AwayClub
    | Competition
    | Sponsor of index: int

type BoardConfig =
    {
        /// Seconds of viewing, not of match time: a fast-forwarded match must not turn the ring into a strobe.
        SlotSeconds: float
        SlideSeconds: float
        GoalTakeoverSeconds: float
        /// Fascias run this many slots ahead of the perimeter so the two rings never show the same creative.
        FasciaPhaseSlots: int
        GoalText: string
        /// Shown when the fixture has no competition name.
        MatchdayText: string
        Sponsors: BoardSponsor[]
        Rotation: BoardSlot[]
    }

/// A goal as the boards see it, in viewing seconds: when it was first seen and when it was taken back, if it was.
[<Struct>]
type BoardGoal =
    { Seconds: float
      Home: bool
      Withdrawn: float }

/// Layer numbers of the strip array. Club and competition creatives come first, then one per sponsor, then the two
/// goal takeovers; `BoardArt` renders them in this order.
module BoardLayers =
    let home = 0
    let away = 1
    let competition = 2
    let firstSponsor = 3
    let goalHome (config: BoardConfig) = firstSponsor + config.Sponsors.Length
    let goalAway (config: BoardConfig) = goalHome config + 1
    let count (config: BoardConfig) = goalAway config + 1

    let ofSlot slot =
        match slot with
        | HomeClub -> home
        | AwayClub -> away
        | Competition -> competition
        | Sponsor index -> firstSponsor + index

/// What one channel shows this frame: the current layer, the layer sliding in and how far the slide has gone.
[<Struct>]
type BoardChannelState =
    { Current: int
      Next: int
      Progress: float32 }

module BoardConfig =
    /// One creative at one texel per diode: 8 m of a 0.9 m screen at 10 mm pitch. Shallower screens show it smaller.
    let stripWidth = 800
    let stripHeight = 90

    /// Metres a creative covers on a screen this high without stretching.
    let creativeLength (screenHeight: float32) =
        screenHeight * float32 stripWidth / float32 stripHeight

    /// The 16 x 6.4 m scoreboard at one texel per 10 mm diode.
    let scoreboardWidth = 1600
    let scoreboardHeight = 640

    /// Real hex: six digits, no alpha, so an authored colour can never make a screen translucent.
    let private hexColour (value: string) =
        value.Length = 7
        && value[0] = '#'
        && value.Substring 1 |> Seq.forall Uri.IsHexDigit

    let private marks = set [ "arc"; "chevron"; "hexagon"; "wave"; "bars" ]
    let private markNames = String.Join(", ", marks)

    let validate (config: BoardConfig) : Result<BoardConfig, string> =
        let sponsorErrors =
            config.Sponsors
            |> Array.collect (fun sponsor ->
                [| if String.IsNullOrWhiteSpace sponsor.Name then
                       "a sponsor has no name"
                   for colour in [ sponsor.Ground; sponsor.Ink; sponsor.Accent ] do
                       if not (hexColour colour) then
                           $"sponsor '{sponsor.Name}' colour '{colour}' is not #RRGGBB"
                   if not (marks.Contains sponsor.Mark) then
                       $"sponsor '{sponsor.Name}' mark '{sponsor.Mark}' is not one of {markNames}" |])

        let errors =
            [| // A slot shorter than a few slides would strobe; real perimeter rotations hold for tens of seconds.
               if not (config.SlideSeconds > 0.0 && config.SlotSeconds >= 4.0 * config.SlideSeconds) then
                   "slotSeconds must be at least four slides long"
               if not (config.GoalTakeoverSeconds >= 2.0 * config.SlideSeconds) then
                   "goalTakeoverSeconds must cover the slide in and out"
               if config.FasciaPhaseSlots < 0 then
                   "fasciaPhaseSlots cannot be negative"
               elif
                   config.Rotation.Length > 1
                   && Array.exists
                       (fun slot ->
                           // While both rings slide, each shows a neighbouring slot too.
                           [ config.FasciaPhaseSlots - 1 .. config.FasciaPhaseSlots + 1 ]
                           |> List.exists (fun ahead ->
                               let count = config.Rotation.Length
                               config.Rotation[slot] = config.Rotation[((slot + ahead) % count + count) % count]))
                       [| 0 .. config.Rotation.Length - 1 |]
               then
                   "fasciaPhaseSlots puts the same creative on both rings"
               if String.IsNullOrWhiteSpace config.GoalText then
                   "goalText is empty"
               if String.IsNullOrWhiteSpace config.MatchdayText then
                   "matchdayText is empty"
               if config.Rotation.Length = 0 then
                   "the rotation is empty"
               yield! sponsorErrors |]

        if errors.Length = 0 then
            Ok config
        else
            Error(String.Join("; ", errors))

    let private slotOf (sponsors: BoardSponsor[]) (name: string) =
        match name with
        | "home" -> Ok HomeClub
        | "away" -> Ok AwayClub
        | "competition" -> Ok Competition
        | sponsor ->
            match sponsors |> Array.tryFindIndex (fun s -> s.Name = sponsor) with
            | Some index -> Ok(Sponsor index)
            | None -> Error $"rotation names '{sponsor}', which is neither home, away, competition nor a sponsor"

    let parse (json: string) : Result<BoardConfig, string> =
        try
            use document = JsonDocument.Parse json
            let root = document.RootElement
            // A JSON null reads as empty, which validation names; left as null it would throw there instead.
            let text (element: JsonElement) (name: string) =
                element.GetProperty(name).GetString() |> Option.ofObj |> Option.defaultValue ""

            let sponsors =
                root.GetProperty("sponsors").EnumerateArray()
                |> Seq.map (fun s ->
                    { Name = text s "name"
                      Tagline = text s "tagline"
                      Ground = text s "ground"
                      Ink = text s "ink"
                      Accent = text s "accent"
                      Mark = text s "mark" })
                |> Array.ofSeq

            let rotation =
                root.GetProperty("rotation").EnumerateArray()
                |> Seq.map (fun entry -> slotOf sponsors (entry.GetString()))
                |> Array.ofSeq

            match
                rotation
                |> Array.tryPick (function
                    | Error e -> Some e
                    | Ok _ -> None)
            with
            | Some error -> Error error
            | None ->
                validate
                    { SlotSeconds = root.GetProperty("slotSeconds").GetDouble()
                      SlideSeconds = root.GetProperty("slideSeconds").GetDouble()
                      GoalTakeoverSeconds = root.GetProperty("goalTakeoverSeconds").GetDouble()
                      FasciaPhaseSlots = root.GetProperty("fasciaPhaseSlots").GetInt32()
                      GoalText = text root "goalText"
                      MatchdayText = text root "matchdayText"
                      Sponsors = sponsors
                      Rotation =
                        rotation
                        |> Array.choose (function
                            | Ok slot -> Some slot
                            | Error _ -> None) }
        with
        | :? JsonException as error -> Error $"boards.json is not valid JSON: {error.Message}"
        | :? Collections.Generic.KeyNotFoundException as error ->
            Error $"boards.json is missing a field: {error.Message}"
        | :? InvalidOperationException as error -> Error $"boards.json has a field of the wrong type: {error.Message}"
        | :? FormatException as error -> Error $"boards.json has a malformed number: {error.Message}"

    let load (path: string) : Result<BoardConfig, string> =
        if File.Exists path then
            parse (File.ReadAllText path)
        else
            Error $"The board content file was not found: {path}"

/// One goal's hold on the boards. It takes over straight from the previous one when that one's stop is its start.
[<Struct>]
type BoardTakeover =
    { Start: float
      Stop: float
      Layer: int }

/// Pure: what every channel shows at a viewing time, given the goals so far. Nothing depends on the previous call.
/// A takeover pauses the rotation, so each slide begins on the creative that was on screen and none is cut short.
module BoardSchedule =
    let private hold layer =
        { Current = layer
          Next = layer
          Progress = 0.0f }

    let private slide fromLayer toLayer (elapsed: float) (config: BoardConfig) =
        if fromLayer = toLayer then
            hold toLayer
        else
            { Current = fromLayer
              Next = toLayer
              Progress = float32 (Math.Clamp(elapsed / config.SlideSeconds, 0.0, 1.0)) }

    let private rotationLayer (config: BoardConfig) (slot: int64) =
        let length = int64 config.Rotation.Length
        BoardLayers.ofSlot config.Rotation[int (((slot % length) + length) % length)]

    /// Each slot holds its creative and spends its last `SlideSeconds` sliding to the next one.
    let rotation (config: BoardConfig) (phaseSlots: int) (seconds: float) =
        let slot = int64 (Math.Floor(seconds / config.SlotSeconds))
        let intoSlot = seconds - float slot * config.SlotSeconds
        let current = rotationLayer config (slot + int64 phaseSlots)
        let slideStart = config.SlotSeconds - config.SlideSeconds

        if intoSlot >= slideStart then
            slide current (rotationLayer config (slot + 1L + int64 phaseSlots)) (intoSlot - slideStart) config
        else
            hold current

    let private goalLayer config (goal: BoardGoal) =
        if goal.Home then
            BoardLayers.goalHome config
        else
            BoardLayers.goalAway config

    /// The creative that dominates a screen in this state.
    let showing (state: BoardChannelState) =
        if state.Progress >= 0.5f then state.Next else state.Current

    /// Goals in the order seen, each waiting for the slide under way to finish before it starts its own.
    let takeovers (config: BoardConfig) (goals: BoardGoal list) : BoardTakeover[] =
        let result = ResizeArray<BoardTakeover>()
        let mutable paused = 0.0
        let mutable pausedSince = 0.0

        for goal in List.sortBy _.Seconds goals do
            let mutable chained = false
            let mutable start = goal.Seconds

            if result.Count > 0 then
                let last = result[result.Count - 1]
                let next = max start (last.Start + config.SlideSeconds)

                if next <= last.Stop then
                    chained <- true
                    start <- next
                else
                    start <- max start (last.Stop + config.SlideSeconds)

            if not chained then
                let closed =
                    if result.Count > 0 then
                        paused + result[result.Count - 1].Stop + config.SlideSeconds - pausedSince
                    else
                        0.0

                let clock = start - closed
                let intoSlot = clock - Math.Floor(clock / config.SlotSeconds) * config.SlotSeconds

                if intoSlot > config.SlotSeconds - config.SlideSeconds then
                    start <- start + config.SlotSeconds - intoSlot

                if goal.Withdrawn > start then
                    paused <- closed
                    pausedSince <- start

            if goal.Withdrawn > start then
                if chained then
                    result[result.Count - 1] <-
                        { result[result.Count - 1] with
                            Stop = start }

                result.Add
                    { Start = start
                      // A goal taken back still finishes sliding in before it slides out.
                      Stop = min (start + config.GoalTakeoverSeconds) (max goal.Withdrawn (start + config.SlideSeconds))
                      Layer = goalLayer config goal }

        result.ToArray()

    let channel (config: BoardConfig) (phaseSlots: int) (goals: BoardGoal list) (seconds: float) =
        let items = takeovers config goals
        let mutable paused = 0.0
        let mutable pausedSince = 0.0
        let mutable shown = ValueNone

        for index in 0 .. items.Length - 1 do
            let item = items[index]
            let chained = index > 0 && items[index - 1].Stop = item.Start
            let handsOver = index + 1 < items.Length && items[index + 1].Start = item.Stop

            if item.Start <= seconds then
                if not chained then
                    pausedSince <- item.Start

                let resting () =
                    showing (rotation config phaseSlots (pausedSince - paused))

                if seconds < item.Start + config.SlideSeconds then
                    let from = if chained then items[index - 1].Layer else resting ()
                    shown <- ValueSome(slide from item.Layer (seconds - item.Start) config)
                elif seconds < item.Stop then
                    shown <- ValueSome(hold item.Layer)
                elif not handsOver then
                    if seconds < item.Stop + config.SlideSeconds then
                        shown <- ValueSome(slide item.Layer (resting ()) (seconds - item.Stop) config)
                    else
                        paused <- paused + item.Stop + config.SlideSeconds - pausedSince

        match shown with
        | ValueSome state -> state
        | ValueNone -> rotation config phaseSlots (seconds - paused)

    /// Per ring (current layer, next layer, slide progress, unused) for the camera uniform.
    let pack (config: BoardConfig) (goals: BoardGoal list) (seconds: float) =
        let vector (state: BoardChannelState) =
            Numerics.Vector4(float32 state.Current, float32 state.Next, state.Progress, 0.0f)

        struct (vector (channel config 0 goals seconds), vector (channel config config.FasciaPhaseSlots goals seconds))

/// Turns the score the viewer is shown into goal moments on the viewer's clock. Match time going back, or a new pair
/// of names, is a rewind or another match: the history restarts from that frame instead of inventing goals. A score
/// that rose across a skip was scored at an unknown moment, so it gets no takeover either.
[<Sealed>]
type BoardGoalTracker() =
    // Live playback advances well under a second of match time per frame even at top speed; more is a seek.
    let seekGapSeconds = 10.0
    let mutable home = 0
    let mutable away = 0
    let mutable fixture = ""
    let mutable latest = Double.NegativeInfinity
    let mutable goals: BoardGoal list = []

    let withdraw (forHome: bool) (viewing: float) =
        let standing (goal: BoardGoal) =
            goal.Home = forHome && goal.Withdrawn = Double.PositiveInfinity

        match List.tryFindIndex standing goals with
        | Some found ->
            goals <-
                List.updateAt
                    found
                    { goals[found] with
                        Withdrawn = viewing }
                    goals
        | None -> ()

    member _.Goals = goals

    member _.Observe(matchSeconds: float, viewing: float, homeScore: int, awayScore: int, fixtureKey: string) =
        let scored forHome =
            goals <-
                { Seconds = viewing
                  Home = forHome
                  Withdrawn = Double.PositiveInfinity }
                :: goals

        if fixtureKey <> fixture || matchSeconds < latest - seekGapSeconds then
            fixture <- fixtureKey
            goals <- []
        else
            // A disallowed goal slides off; clearing it would cut every screen at once.
            if homeScore < home then
                withdraw true viewing

            if awayScore < away then
                withdraw false viewing

            if matchSeconds - latest <= seekGapSeconds then
                if homeScore > home then
                    scored true

                if awayScore > away then
                    scored false

        home <- homeScore
        away <- awayScore
        latest <- matchSeconds
