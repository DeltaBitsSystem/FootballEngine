namespace FootballEngine

open System
open System.IO
open System.Diagnostics
open System.Runtime.InteropServices
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Data
open FootballEngine.Generation.WorldGen
open FootballEngine.Core.Match
open FootballEngine.World
open FootballEngine.World.Phases
open FootballEngine.Settings
open FootballEngine.Client.Match3D
open FootballEngine.Icons
open FootballEngine.Routing

// Spectacle + manual clicking can't drive a fast autonomous UI loop on KDE/Wayland.
// `--shots` renders every page in-process with a fixed demo career and fixed window
// size, so `dotnet run -- --shots <dir>` + reading the PNGs is the whole review cycle.
// No new packages, no Xvfb required (works on XWayland :0, and under xvfb-run
// unchanged for background runs).
module Shots =

    // Navigation fires Db saves when leaving Tactics/Training; threading a flag through
    // every Msg would touch the whole update pipeline for a dev-only tool.
    let mutable Enabled = false

    type Options =
        {
            Dir: string
            Width: float
            Height: float
            /// Parsed for old command lines and ignored: Fenix captures the presented frame, never an X11 window.
            WindowCapture: bool
            Pages: Route list
            SettleMs: int
            VideoPath: string option
            VideoFps: int
            VideoStep: int
            VideoFrames: int
            MatchIndex: int
            /// Days the demo world runs before capture, so world pages (news, board) show real stories, not empty states.
            WorldDays: int
            /// Playable countries beside the demo's own, to look at and time a world of the size a long career has.
            SecondaryCountries: string list
            /// Pixels every scrolling page is moved down before capture, to review what lies below the fold.
            ScrollY: int
            /// Transfers lists the players without a club; `signed` signs the best of them first, so the page has a
            /// refusal to show.
            FreeAgents: string option
            /// Capture the career right after a dismissal, so the job hunt is reviewable.
            Unemployed: bool
            /// Give the user the post of his club's country, so the national coach's pages are reviewable.
            NationalJob: bool
            /// Give the career promises, players with a past and an open decision of this kind (see PeopleDemo).
            People: string option
            /// Show the lessons a new manager sees above each page.
            Lessons: bool
            /// Put the career in the middle of its transfer talks, this one on show (see MarketDemo).
            Market: string option
            InspectMatch: bool
            /// Setup is captured at its country step, the screen that lists every installed country.
            SetupCountries: bool
            MatchSeed: uint64 option
            /// Play the chosen fixture as a single-leg knockout tie, so a level score goes to extra time and a
            /// shootout; the demo career has no cup tie of its own before the season is well under way.
            VideoKnockout: bool
            /// Skip through the live match unpaced and write the match second of every goal; captures nothing.
            VideoFindGoals: bool
            /// Find every goal, then record each in a fresh run of the same seeded match.
            VideoGoals: bool
            /// With a goal search, also write the match second and kind of every physical contact to contacts.txt, so
            /// tackles and challenges can be recorded with --video-goal-at.
            VideoContacts: bool
            /// Skip unpaced to just before each of these match seconds, then record the move at normal speed.
            VideoGoalsAt: int list
            VideoMaxGoals: int
            VideoLeadSeconds: int
            VideoTailSeconds: int
            /// Render the fixed validation scenes into this directory, with per-pass timings.
            ViewerScenesDir: string option
            /// Forces the 3D quality tier for this run instead of the saved setting.
            ViewerQualityTier: ViewerQualityTier option
            ViewerSceneFrames: int
            /// Match second of the goal used by the goal scene; it depends on the match seed.
            ViewerGoalSecond: int
            /// Camera for recorded clips; the viewer default when absent.
            VideoCamera: ViewerCamera option
            /// A shot list whose first lens and sky the clips are filmed with instead of a camera of the game.
            VideoLens: string option
            /// Record clips with the play reading drawn over the pitch.
            VideoReading: bool
            /// Keep only the lossless master, for a caller that encodes its own outputs from it.
            VideoMasterOnly: bool
            /// Match ticks a stepped capture releases at once; the presentation stream keeps 64 poses.
            VideoReleaseChunk: int
            /// Record only the native 3D surface instead of the whole window.
            VideoSurfaceOnly: bool
            /// Frame by frame capture: exact match time per frame however slow the render, keeping the lossless frames.
            VideoStepped: bool
            /// Record the live match from kickoff to full time in real time via ffmpeg x11grab in default KeyMoments mode.
            VideoLiveFull: bool
            /// One clip per set-piece kind of the played match, instead of goal clips.
            VideoSetPieces: bool
            /// Kebab-case kind names restricting `VideoSetPieces`; empty records every kind.
            VideoSetPiecesKinds: string list
            /// Optional theme override for visual review across all 6 OKLCH palettes.
            ShotsTheme: (ThemePreset * ThemePolarity option) option
            /// Optional UI density override (`comfortable` or `compact`).
            ShotsDensity: UiDensity option
            /// Optional Command Palette open with initial query for visual review.
            ShotsPaletteQuery: string option
            /// Open the Shortcuts Help modal for visual review.
            ShotsShortcutsHelp: bool
            /// Start with the sidebar collapsed into its 64px icon rail.
            ShotsSidebarCollapsed: bool
            Args: string[]
        }

    /// A recorded span of the played match. Its name becomes the file stem suffix, so goal clips stay `01`, `02`.
    type Clip =
        {
            Name: string
            StartSecond: int
            EndSecond: int
            Camera: ViewerCamera option
            /// A stretch left out, as a broadcast cuts away from a long stoppage; the two sides are joined.
            Cut: (int * int) option
        }

    type Context = { Opts: Options; Demo: State }

    // Training and Scouting are also PhaseTag cases opened for the demo builder; qualified, they stay unambiguous.
    let allPages =
        [ Route.Loading
          Route.Setup
          Route.Home
          Route.Calendar
          Route.News
          Route.Board
          Route.Career
          Route.Inbox(InboxRoute None)
          Route.Squad SquadRoute.All
          Route.Tactics TacticsRoute.Overview
          Route.Training TrainingRoute.Overview
          Route.Academy
          Route.Scouting ScoutingRoute.Overview
          Route.Transfers TransferRoute.Market
          Route.Finances FinanceRoute.Overview
          Route.Settings
          Route.Match(MatchId 1, MatchPhase.Live)
          Route.ModEditor ]

    let internal parsePage (s: string) : Route option =
        match s.Trim().ToLowerInvariant() with
        | "loading" -> Some Route.Loading
        | "setup" -> Some Route.Setup
        | "home"
        | "homepage" -> Some Route.Home
        | "calendar" -> Some Route.Calendar
        | "news" -> Some Route.News
        | "board" -> Some Route.Board
        | "career" -> Some Route.Career
        | "inbox" -> Some(Route.Inbox(InboxRoute None))
        | "squad" -> Some(Route.Squad SquadRoute.All)
        | "tactics" -> Some(Route.Tactics TacticsRoute.Overview)
        | "training" -> Some(Route.Training TrainingRoute.Overview)
        | "academy" -> Some Route.Academy
        | "national-squad" -> Some Route.NationalSquad
        | "scouting" -> Some(Route.Scouting ScoutingRoute.Overview)
        | "transfers" -> Some(Route.Transfers TransferRoute.Market)
        | "talks" -> Some(Route.Transfers TransferRoute.Negotiations)
        | "offers" -> Some(Route.Transfers TransferRoute.IncomingOffers)
        | "finances" -> Some(Route.Finances FinanceRoute.Overview)
        | "settings" -> Some Route.Settings
        | "world" -> Some Route.World
        // Resolved against the demo career on arrival: the user's club, its first player, country and league.
        | "club" -> Some(Route.Club(ClubId 0))
        | "player" -> Some(Route.Player(PlayerId 0))
        | "country" -> Some(Route.Country "")
        | "competition" -> Some(Route.Competition(CompetitionId 0))
        | "match" -> Some(Route.Match(MatchId 1, MatchPhase.Live))
        | "prematch" -> Some(Route.Match(MatchId 1, MatchPhase.Prematch))
        | "postmatch" -> Some(Route.Match(MatchId 1, MatchPhase.Postmatch))
        | "modeditor" -> Some Route.ModEditor
        | _ -> None

    /// One photograph of the match, always under the sky it names, whatever the fixture drew.
    type ViewerStill =
        {
            Number: int
            Name: string
            /// Match time; a strike is over within a fifth of a second.
            Second: float
            Camera: ViewerCamera
            Lens: FootballEngine.Client.Match3D.ViewerCameraFrame option
            /// Whom the lens stands beside, in the words of `ViewerDiagnostics.pinSubject`; the pitch when absent.
            Subject: string option
            Night: bool
            Rain: bool
        }

    /// The game's own cameras; a scene is played under the sky in its name.
    let internal standardStill (number, name: string, second, camera) =
        { Number = number
          Name = name
          Second = second
          Camera = camera
          Lens = None
          Subject = None
          Night = name.StartsWith("night", StringComparison.Ordinal)
          Rain = name.EndsWith("rain", StringComparison.Ordinal) }

    /// A shot list for `--viewer-inspect`: fixed lenses in pitch metres (x along the pitch, y up, z towards the main
    /// stand), kept in the repository so a before and an after are the same photograph. With a `subject` the lens is
    /// measured from the ball or that player.
    let internal inspectionShots (path: string) =
        use document = Text.Json.JsonDocument.Parse(File.ReadAllText path)

        document.RootElement.GetProperty("shots").EnumerateArray()
        |> Seq.mapi (fun index shot ->
            let point (name: string) =
                let values =
                    shot.GetProperty(name).EnumerateArray() |> Seq.map _.GetSingle() |> Array.ofSeq

                Numerics.Vector3(values[0], values[1], values[2])

            let flag (name: string) =
                match shot.TryGetProperty name with
                | true, value -> value.GetBoolean()
                | _ -> false

            { Number = index + 1
              Name = shot.GetProperty("name").GetString()
              Second = shot.GetProperty("second").GetDouble()
              Camera = ViewerCamera.Broadcast
              Subject =
                match shot.TryGetProperty "subject" with
                | true, value -> Some(value.GetString())
                | _ -> None
              Lens = Some(ViewerCamera.inspection (point "eye") (point "target") (shot.GetProperty("fov").GetSingle()))
              Night = flag "night"
              Rain = flag "rain" })
        |> List.ofSeq

    /// One player or the ball followed for consecutive frames of match time, for `--viewer-motion`. Motion cannot be
    /// judged on a still: a foot that slides or a body that shakes only shows from one frame to the next.
    type MotionSequence =
        { Name: string
          Second: int
          Subject: string
          Camera: FootballEngine.Client.Match3D.ViewerCameraFrame
          Frames: int
          FramesPerSecond: int }

    let internal motionSequences (path: string) =
        use document = Text.Json.JsonDocument.Parse(File.ReadAllText path)

        document.RootElement.GetProperty("sequences").EnumerateArray()
        |> Seq.map (fun entry ->
            let point (name: string) =
                let values =
                    entry.GetProperty(name).EnumerateArray() |> Seq.map _.GetSingle() |> Array.ofSeq

                Numerics.Vector3(values[0], values[1], values[2])

            { Name = entry.GetProperty("name").GetString()
              Second = entry.GetProperty("second").GetInt32()
              Subject = entry.GetProperty("subject").GetString()
              Camera = ViewerCamera.inspection (point "eye") (point "target") (entry.GetProperty("fov").GetSingle())
              Frames = entry.GetProperty("frames").GetInt32()
              FramesPerSecond = entry.GetProperty("fps").GetInt32() })
        |> Seq.sortBy _.Second
        |> List.ofSeq

    let tryParse (args: string[]) : Options option =
        let getValue (flag: string) =
            args
            |> Array.tryFindIndex (fun a -> a = flag)
            |> Option.bind (fun i -> if i + 1 < args.Length then Some args.[i + 1] else None)

        let findGoals = args |> Array.contains "--video-find-goals"
        let allGoals = args |> Array.contains "--video-goals"
        let setPieces = args |> Array.contains "--video-set-pieces"
        let findGoal = findGoals || allGoals || setPieces

        let viewerScenes = getValue "--viewer-scenes"

        match
            (match getValue "--shots" with
             | Some dir -> Some dir
             | None -> viewerScenes),
            getValue "--match-video"
        with
        | None, None when not findGoal && not (args |> Array.contains "--video-goal-at") -> None
        | shotsDir, videoPath ->
            let dir =
                shotsDir
                |> Option.defaultValue (Path.Combine(Path.GetTempPath(), "football-engine-video"))

            let width, height =
                match getValue "--shots-size" with
                | Some s ->
                    match s.Split('x') with
                    | [| w; h |] ->
                        match Double.TryParse w, Double.TryParse h with
                        | (true, wv), (true, hv) -> wv, hv
                        | _ -> 1600.0, 900.0
                    | _ -> 1600.0, 900.0
                | None -> 1600.0, 900.0

            let settle =
                match getValue "--shots-settle" with
                | Some s ->
                    match Int32.TryParse s with
                    | true, v -> v
                    | _ -> 700
                | None -> 700

            let pages =
                match getValue "--shots-pages" with
                | Some s ->
                    let ps = s.Split(',') |> Array.choose parsePage |> List.ofArray
                    if ps.IsEmpty then allPages else ps
                | None when videoPath.IsSome || findGoal || viewerScenes.IsSome ->
                    [ Route.Match(MatchId 1, MatchPhase.Live) ]
                | None -> allPages

            let positiveValue flag fallback =
                match getValue flag with
                | Some value ->
                    match Int32.TryParse value with
                    | true, parsed when parsed > 0 -> parsed
                    | _ -> fallback
                | None -> fallback

            let nonNegativeValue flag fallback =
                match getValue flag with
                | Some value ->
                    match Int32.TryParse value with
                    | true, parsed when parsed >= 0 -> parsed
                    | _ -> fallback
                | None -> fallback

            let matchSeed =
                match getValue "--match-seed" with
                | Some value ->
                    match UInt64.TryParse value with
                    | true, parsed -> Some parsed
                    | _ -> None
                | None -> None

            Some
                { Dir = dir
                  Width = width
                  Height = height
                  WindowCapture = args |> Array.contains "--shots-window"
                  Pages = pages
                  SettleMs = settle
                  VideoPath = videoPath |> Option.map Path.GetFullPath
                  VideoFps = positiveValue "--video-fps" 20
                  VideoStep = positiveValue "--video-step" 4
                  VideoFrames = positiveValue "--video-frames" 3600
                  MatchIndex = nonNegativeValue "--match-index" 0
                  WorldDays = nonNegativeValue "--shots-days" 0
                  People = getValue "--shots-people"
                  Lessons = args |> Array.contains "--shots-lessons"
                  Market = getValue "--shots-market"
                  SecondaryCountries =
                    getValue "--shots-countries"
                    |> Option.map (fun codes -> codes.Split(',', StringSplitOptions.RemoveEmptyEntries) |> List.ofArray)
                    |> Option.defaultValue []
                  ScrollY = nonNegativeValue "--shots-scroll" 0
                  FreeAgents = getValue "--shots-free-agents"
                  Unemployed = args |> Array.contains "--shots-unemployed"
                  NationalJob = args |> Array.contains "--shots-national"
                  InspectMatch = args |> Array.contains "--match-evidence"
                  SetupCountries = args |> Array.contains "--shots-setup-countries"
                  MatchSeed = matchSeed
                  VideoKnockout = args |> Array.contains "--video-knockout"
                  VideoFindGoals = findGoals
                  VideoGoals = allGoals
                  VideoContacts = args |> Array.contains "--video-contacts"
                  VideoGoalsAt =
                    getValue "--video-goal-at"
                    |> Option.map (fun value ->
                        value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                        |> Array.choose (fun item ->
                            match Int32.TryParse(item.Trim()) with
                            | true, parsed when parsed >= 0 -> Some parsed
                            | _ -> None)
                        |> Array.sort
                        |> List.ofArray)
                    |> Option.defaultValue []
                  VideoMaxGoals = positiveValue "--video-max-goals" Int32.MaxValue
                  VideoLeadSeconds = positiveValue "--video-lead" 12
                  VideoTailSeconds = positiveValue "--video-tail" 5
                  ViewerScenesDir = viewerScenes |> Option.map Path.GetFullPath
                  ViewerQualityTier =
                    getValue "--viewer-quality"
                    |> Option.bind (fun value ->
                        ViewerQualityTier.all
                        |> List.tryFind (fun tier ->
                            String.Equals(string tier, value, StringComparison.OrdinalIgnoreCase)))
                  ViewerSceneFrames = positiveValue "--viewer-frames" 120
                  ViewerGoalSecond = nonNegativeValue "--viewer-goal-at" 0
                  VideoSurfaceOnly = args |> Array.contains "--video-surface"
                  VideoReading = args |> Array.contains "--video-reading"
                  VideoMasterOnly = args |> Array.contains "--video-master-only"
                  VideoReleaseChunk = min 60 (positiveValue "--video-chunk" 30)
                  VideoStepped = args |> Array.contains "--video-stepped"
                  VideoLiveFull = args |> Array.contains "--video-live-full"
                  VideoSetPieces = setPieces
                  VideoSetPiecesKinds =
                    getValue "--video-set-pieces-kinds"
                    |> Option.map (fun value ->
                        value.Split(',', StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
                        |> Array.map _.ToLowerInvariant()
                        |> List.ofArray)
                    |> Option.defaultValue []
                  VideoLens = getValue "--video-lens"
                  VideoCamera =
                    getValue "--viewer-camera"
                    |> Option.bind (fun value ->
                        ViewerCamera.all
                        |> Array.tryFind (fun camera ->
                            String.Equals(string camera, value, StringComparison.OrdinalIgnoreCase)))
                  ShotsTheme =
                    getValue "--shots-theme"
                    |> Option.bind (fun value ->
                        match value.Trim().ToLowerInvariant() with
                        | "stadiumnight"
                        | "night" -> Some(ThemePreset.StadiumNight, None)
                        | "tacticalslate"
                        | "slate" -> Some(ThemePreset.TacticalSlate, None)
                        | "floodlitpitch"
                        | "pitch" -> Some(ThemePreset.FloodlitPitch, None)
                        | "matchdaypaper"
                        | "paper" -> Some(ThemePreset.MatchdayPaper, None)
                        | "studiolight"
                        | "studio" -> Some(ThemePreset.StudioLight, None)
                        | "clubadaptive"
                        | "club"
                        | "club-dark" -> Some(ThemePreset.ClubAdaptive, Some ThemePolarity.Dark)
                        | "clubadaptive-light"
                        | "club-light" -> Some(ThemePreset.ClubAdaptive, Some ThemePolarity.Light)
                        | _ -> None)
                  ShotsDensity =
                    getValue "--shots-density"
                    |> Option.bind (fun value ->
                        match value.Trim().ToLowerInvariant() with
                        | "compact" -> Some UiDensity.Compact
                        | "comfortable" -> Some UiDensity.Comfortable
                        | _ -> None)
                  ShotsPaletteQuery =
                    if args |> Array.contains "--shots-palette" then
                        Some(getValue "--shots-palette-query" |> Option.defaultValue "")
                    else
                        None
                  ShotsShortcutsHelp = args |> Array.contains "--shots-shortcuts"
                  ShotsSidebarCollapsed = args |> Array.contains "--shots-sidebar-collapsed"
                  Args = args }

    // The async Load races the screenshot timer; pre-populating keeps Transfers deterministic and spinner-free.
    let internal transferCacheOf (gs: GameState) =
        let players, clubNames = UpdateTransfer.marketOf gs

        players
        |> List.sortByDescending (fun sight -> FootballEngine.World.Supervisors.PlayerSight.middle sight.Skill),
        clubNames

    let private nationalCoach (gs: GameState) : GameState =
        let country = gs.Clubs[gs.UserClubId].Nationality

        let team =
            gs.Clubs.Values |> Seq.tryFind (fun c -> c.Kind = ClubKind.NationalTeam country)

        match team with
        | None -> failwith $"{country} has no national team in this world"
        | Some team ->
            let free = Career.resign gs.CurrentDate gs.UserStaffId gs

            let offer =
                { Id = JobOfferId 1
                  ClubId = team.Id
                  Offered = gs.CurrentDate
                  Expires = gs.CurrentDate.AddDays 1.0
                  Salary = 60_000m<eur>
                  ContractYears = 2
                  Approach = false
                  Because = None }

            match
                FootballEngine.World.Pulse.JobMarket.accept
                    WorldPulseConfig.defaults
                    gs.CurrentDate
                    offer.Id
                    { free with JobOffers = [ offer ] }
            with
            | Ok hired -> hired
            | Error error -> failwith error

    let buildDemoState (opts: Options) (globalSettings: GlobalSettings) (resolved: ResolvedDataSet) : State =
        // A lesson on top of every page would hide the page being looked at, so it is asked for.
        let globalSettings = Lessons.turn opts.Lessons globalSettings

        // generateNewGame needs a primary country with a level-0 league; ARG is the
        // flagship builtin dataset.
        let gs0 =
            match
                generateNewGame
                    resolved
                    0x53484F5453UL
                    (DateTime(2026, 7, 1))
                    "ARG"
                    "Demo Manager"
                    opts.SecondaryCountries
            with
            | Ok gameState ->
                ManagerCommands.startCareer gameState.UserClubId None gameState
                |> Result.defaultValue gameState
            | Error error ->
                let details =
                    error.Diagnostics
                    |> List.map (fun d -> d.Code + ": " + d.Message)
                    |> String.concat " | "

                failwith ("Cannot build screenshot demo career: " + details)

        // Two inbox messages so the Inbox list/detail split renders with real content;
        // the empty state is covered by simply clearing them in a scratch run.
        let gs =
            gs0
            |> GameState.addInboxMessage (
                Inbox.create
                    gs0.CurrentDate
                    (InboxContent.SeasonStart gs0.Season)
                    InboxMessageCategory.BoardUpdate
                    false
            )
            |> fun gs ->
                match
                    gs.Players
                    |> Map.values
                    |> Seq.tryFind (fun p -> Player.clubOf p <> Some gs.UserClubId && Player.clubOf p <> None)
                with
                | Some target ->
                    GameState.addInboxMessage
                        (Inbox.create
                            gs.CurrentDate
                            (InboxContent.ScoutingReport(
                                target.Id,
                                (target.CurrentSkill - 6, target.CurrentSkill + 6),
                                (max (target.CurrentSkill - 6) (target.PotentialSkill - 8),
                                 max (target.CurrentSkill + 6) (target.PotentialSkill + 8)),
                                72,
                                false
                            ))
                            InboxMessageCategory.Transfer
                            true)
                        gs
                | None -> gs

        let gs =
            if opts.WorldDays = 0 then
                gs
            else
                (WorldRunner.advanceDaysWithBalance
                    (CareerBalance.forSave None)
                    opts.WorldDays
                    (WorldClockOps.init ())
                    gs)
                    .GameState

        let gs =
            if opts.Unemployed then
                Career.dismiss gs.CurrentDate "Board confidence collapsed" gs.UserStaffId gs
                |> FootballEngine.World.Pulse.JobMarket.refresh
                    WorldEngineConfig.defaults.Character
                    WorldPulseConfig.defaults
                    true
                    gs.CurrentDate
            else
                gs

        let gs = if opts.NationalJob then nationalCoach gs else gs

        // An advanced world already sits on its own date; jumping to a fixture would hide the days just simulated.
        let gs =
            let fixtures =
                gs.Competitions
                |> Map.toSeq
                |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
                |> Seq.filter (fun (_, fixture) ->
                    MatchFixture.isPending fixture && MatchFixture.involves gs.UserClubId fixture)
                |> Seq.sortBy (fun (_, fixture) -> fixture.ScheduledDate)
                |> Seq.filter (fun _ -> opts.WorldDays = 0)
                |> Seq.toArray

            fixtures
            |> Array.tryItem opts.MatchIndex
            |> Option.orElseWith (fun () -> fixtures |> Array.tryHead)
            |> Option.map (fun (id, fixture) ->
                let competitions =
                    if opts.VideoKnockout then
                        gs.Competitions
                        |> Map.map (fun _ competition ->
                            match Map.tryFind id competition.Fixtures with
                            | Some f ->
                                { competition with
                                    Fixtures = Map.add id { f with Round = Some Final } competition.Fixtures }
                            | None -> competition)
                    else
                        gs.Competitions

                { gs with
                    CurrentDate = fixture.ScheduledDate.Date
                    Competitions = competitions })
            |> Option.defaultValue gs

        let gs =
            match opts.People with
            | Some kind -> PeopleDemo.furnish kind gs
            | None -> gs

        let gs, shownTalk =
            match opts.Market with
            | Some talk -> MarketDemo.furnish talk gs
            | None -> gs, None

        let cachedPlayers, clubNames = transferCacheOf gs

        // Showcase the training rewrite: pick a youngster with headroom, put him on a
        // Develop plan and select him so the detail panel renders with real content.
        let demoPupil =
            GameState.getSquad gs.UserClubId gs
            |> List.filter (fun p -> Player.age gs.CurrentDate p <= 21 && p.PotentialSkill > p.CurrentSkill)
            |> List.sortBy (fun p -> Player.age gs.CurrentDate p)
            |> List.tryHead

        let gs =
            match demoPupil with
            | None -> gs
            | Some pupil ->
                { gs with
                    Players =
                        gs.Players
                        |> Map.add
                            pupil.Id
                            { pupil with
                                TrainingPlan = Develop Physical } }

        let transfer =
            { initTransferState with
                CachedPlayers = cachedPlayers
                FilteredPlayers = cachedPlayers
                ClubNameCache = clubNames
                ActiveNegotiationId = shownTalk }

        let baseState = AppTypes.initialState ()

        let inbox =
            { AppTypes.initInboxState with
                SelectedMessageId = Some(MessageId(gs.Ids.Message - 1)) }

        let inGame =
            { baseState with
                Mode = InGame(gs, AppTypes.managerEmployment gs)
                Navigation =
                    { Current = Route.Loading
                      Back = []
                      Forward = [] }
                IsProcessing = false
                SelectedLeagueId = SimHelpers.primaryLeagueId gs
                WorldClock = WorldClockOps.init ()
                Transfer = transfer
                Inbox = inbox
                Tactics =
                    { DraggedPlayer = None
                      SelectedSlot = None
                      History = [] }
                Training = { SelectedPlayer = demoPupil |> Option.map _.Id }
                Settings =
                    (let s1 =
                        match opts.ViewerQualityTier with
                        | Some tier ->
                            FootballEngine.Client.Match3D.ViewerQualitySelection.select tier

                            { globalSettings with
                                MatchView =
                                    { globalSettings.MatchView with
                                        ViewerQuality = tier } }
                        | None -> globalSettings

                     let app1 =
                         match opts.ShotsTheme with
                         | Some(preset, Some polarity) ->
                             { s1.Appearance with
                                 Theme = preset
                                 ClubAdaptiveVariant = polarity }
                         | Some(preset, None) -> { s1.Appearance with Theme = preset }
                         | None -> s1.Appearance

                     let app2 =
                         match opts.ShotsDensity with
                         | Some density -> { app1 with Density = density }
                         | None -> app1

                     { s1 with Appearance = app2 })
                CommandPalette =
                    match opts.ShotsPaletteQuery with
                    | Some query ->
                        { AppTypes.initCommandPaletteState with
                            IsOpen = true
                            Query = query }
                    | None -> AppTypes.initCommandPaletteState
                ShortcutsHelpOpen = opts.ShotsShortcutsHelp
                SidebarCollapsed = opts.ShotsSidebarCollapsed
                SaveSettings = SaveSettings.defaults
                ResolvedData = Some resolved }

        let inGame =
            let send msg state = UpdateTransfer.handle msg state |> fst

            match opts.FreeAgents with
            | None -> inGame
            | Some stage ->
                let listed = inGame |> send (AppMsgs.FilterChange FreeAgents)

                match listed.Transfer.FilteredPlayers with
                | best :: _ when stage = "signed" -> listed |> send (AppMsgs.SignFreeAgent best.Player.Id)
                | _ -> listed

        match opts.Pages with
        | [ Route.Match(_, MatchPhase.Postmatch) ] ->
            // A real batch result lets the review screen be checked without waiting through real-time playback.
            match GameState.getUserNextFixture gs with
            | Some(id, _) ->
                let balance = CareerBalance.forSave (Some inGame.SaveSettings)

                let result =
                    WorldRunner.prepareUserMatchJobWithBalance balance inGame.WorldClock gs id
                    |> Result.bind (fun job ->
                        Simulator.runMatch Scheduler.systems job.Input.Context job.Input.Seed Simulator.RunMode.Fast
                        |> Result.mapError (sprintf "%A")
                        |> Result.map (WorldRunner.matchJobResult job []))

                match result with
                | Ok result ->
                    { inGame with
                        Match =
                            { inGame.Match with
                                RequestedMatchId = Some id
                                PendingResult = Some result } }
                | Error error -> failwithf "Cannot prepare postmatch screenshot: %s" error
            | None -> inGame
        | _ -> inGame

    let joinParts (parts: string list) (output: string) =
        let list = output + ".parts.txt"

        File.WriteAllLines(list, parts |> List.map (fun part -> $"file '{Path.GetFullPath part}'"))

        let info =
            ProcessStartInfo("ffmpeg", UseShellExecute = false, RedirectStandardError = true)

        for argument in
            [ "-y"
              "-loglevel"
              "error"
              "-f"
              "concat"
              "-safe"
              "0"
              "-i"
              list
              "-c"
              "copy"
              output ] do
            info.ArgumentList.Add argument

        use joiner = Process.Start info
        let errors = joiner.StandardError.ReadToEnd()
        joiner.WaitForExit()

        if joiner.ExitCode <> 0 then
            eprintfn $"[video] joining clip parts failed: {errors}"
        else
            File.Delete list

            for part in parts do
                File.Delete part

    let encodeMaster (output: string) (master: string) =
        let info =
            ProcessStartInfo("ffmpeg", UseShellExecute = false, RedirectStandardError = true)

        for argument in
            [ "-y"
              "-hide_banner"
              "-loglevel"
              "error"
              "-i"
              master
              "-c:v"
              "libx264"
              "-crf"
              "14"
              "-pix_fmt"
              "yuv420p"
              output ] do
            info.ArgumentList.Add argument

        use encoder = Process.Start info
        let errors = encoder.StandardError.ReadToEnd()
        encoder.WaitForExit()

        if encoder.ExitCode <> 0 then
            eprintfn $"[video] encoding {output} failed: {errors}"

    /// The set-piece clip names in recording order; the file stem gets `-setpiece-<name>` after it. A test holds this
    /// list to every restart kind and every free-kick play, so a new one cannot go without a clip.
    let setPieceKinds =
        [ "kick-off"
          "throw-in"
          "goal-kick"
          "corner"
          "free-kick-direct"
          "free-kick-crossed"
          "free-kick-short"
          "indirect-free-kick"
          "penalty"
          "dropped-ball"
          "shootout" ]

    type private PlannedRestart =
        { Planned: FootballEngine.Core.Match.MatchEvent
          Plan: FootballEngine.Core.Match.RestartPlan
          Completed: FootballEngine.Core.Match.MatchEvent }

    type internal SetPieceClip =
        { Clip: Clip
          Kind: string
          Side: string
          Award: string
          Completion: string }

    let internal restartKindName (kind: FootballEngine.Core.Match.SetPieceKind) =
        match kind with
        | FootballEngine.Core.Match.SetPieceKind.KickOff -> "kick-off"
        | FootballEngine.Core.Match.SetPieceKind.ThrowIn -> "throw-in"
        | FootballEngine.Core.Match.SetPieceKind.GoalKick -> "goal-kick"
        | FootballEngine.Core.Match.SetPieceKind.Corner -> "corner"
        | FootballEngine.Core.Match.SetPieceKind.FreeKick -> "free-kick"
        | FootballEngine.Core.Match.SetPieceKind.Penalty -> "penalty"
        | FootballEngine.Core.Match.SetPieceKind.IndirectFreeKick -> "indirect-free-kick"
        | FootballEngine.Core.Match.SetPieceKind.DroppedBall -> "dropped-ball"

    /// Chooses the clips of a played match and the selected kinds it did not produce. Restarts are matched by the
    /// RestartCompleted that closes the plan, since a plan alone does not show the restart was actually taken.
    let internal setPieceClips
        (events: FootballEngine.Core.Match.MatchEvent list)
        (tailSeconds: int)
        (cameraOverride: ViewerCamera option)
        (requested: string list)
        : SetPieceClip list * string list =
        let secondOf (tick: int<subtick>) =
            int tick / SimulationClock.defaultClock.SubTicksPerSecond

        let matchEnd = secondOf FootballEngine.Core.Match.MatchSession.maxTicks

        let restarts =
            events
            |> List.choose (fun planned ->
                match planned.Data with
                | FootballEngine.Core.Match.EventData.RestartPlanned plan ->
                    events
                    |> List.tryFind (fun later ->
                        later.Tick >= planned.Tick
                        && (match later.Data with
                            | FootballEngine.Core.Match.EventData.RestartCompleted id -> id = plan.Id
                            | _ -> false))
                    |> Option.map (fun completed ->
                        { Planned = planned
                          Plan = plan
                          Completed = completed })
                | _ -> None)

        let goalTick =
            events
            |> List.tryPick (fun event ->
                match event.Data with
                | FootballEngine.Core.Match.EventData.Goal _ -> Some event.Tick
                | _ -> None)

        let shootoutTick =
            events
            |> List.tryPick (fun event ->
                match event.Data with
                | FootballEngine.Core.Match.EventData.ShootoutStarted -> Some event.Tick
                | _ -> None)

        let isShot action =
            match action with
            | FootballEngine.Core.Match.RestartShot _ -> true
            | _ -> false

        let isCross action =
            match action with
            | FootballEngine.Core.Match.RestartCross _ -> true
            | _ -> false

        let ofKind (kind: FootballEngine.Core.Match.SetPieceKind) =
            restarts |> List.filter (fun restart -> restart.Plan.Kind = kind)

        let select (kind: string) =
            match kind with
            | "kick-off" ->
                // The restart after a goal is the one a viewer has not already seen at the match start, which is only
                // the fallback when no goal was scored.
                let kickOffs = ofKind FootballEngine.Core.Match.SetPieceKind.KickOff

                kickOffs
                |> List.tryFind (fun restart -> goalTick |> Option.exists (fun goal -> restart.Planned.Tick > goal))
                |> Option.orElse (List.tryHead kickOffs)
            | "free-kick-direct" ->
                // Only a shot: the short play has its own clip, so standing in for the shot would show it twice.
                ofKind FootballEngine.Core.Match.SetPieceKind.FreeKick
                |> List.tryFind (fun restart -> isShot restart.Plan.Action)
            | "free-kick-crossed" ->
                ofKind FootballEngine.Core.Match.SetPieceKind.FreeKick
                |> List.tryFind (fun restart -> isCross restart.Plan.Action)
            | "free-kick-short" ->
                ofKind FootballEngine.Core.Match.SetPieceKind.FreeKick
                |> List.tryFind (fun restart -> not (isShot restart.Plan.Action) && not (isCross restart.Plan.Action))
            | _ ->
                restarts
                |> List.tryFind (fun restart -> restartKindName restart.Plan.Kind = kind)

        // Penalties, corners and the shootout are read from behind the goal, where the kick and its outcome sit in frame.
        let cameraOf (kind: string) =
            match kind with
            | "penalty"
            | "corner"
            | "shootout" -> ViewerCamera.BehindGoal
            | _ -> ViewerCamera.Broadcast

        let build (kind: string) : SetPieceClip option =
            let camera = Some(defaultArg cameraOverride (cameraOf kind))
            let name = $"setpiece-{kind}"

            if kind = "shootout" then
                shootoutTick
                |> Option.map (fun tick ->
                    let start = max 0 (secondOf tick - 1)

                    // The kicks are played one by one about twenty seconds apart; three show the walk-up, the
                    // alternation and both goals in use, and the window ends as the third is decided.
                    let thirdKick =
                        events
                        |> List.choose (fun event ->
                            match event.Data with
                            | FootballEngine.Core.Match.EventData.ShootoutKick _ -> Some(secondOf event.Tick)
                            | _ -> None)
                        |> List.tryItem 2
                        |> Option.defaultValue (start + 60)

                    { Clip =
                        { Name = name
                          StartSecond = start
                          EndSecond = min matchEnd (min (start + 80) (thirdKick + 3))
                          Camera = camera
                          Cut = None }
                      Kind = kind
                      Side = "-"
                      Award = "-"
                      Completion = "-" })
            else
                select kind
                |> Option.map (fun restart ->
                    // The window reaches back to the award so the set-up shows, and is capped at 50 s for the viewer.
                    // A dropped ball follows the injury that stopped play; the clip opens on the fall, so the player
                    // is seen down through the stoppage, not only the restart after he was carried off.
                    let opening =
                        if restart.Plan.Kind = FootballEngine.Core.Match.SetPieceKind.DroppedBall then
                            events
                            |> List.filter (fun event ->
                                event.Tick <= restart.Plan.AwardTick
                                && (match event.Data with
                                    | FootballEngine.Core.Match.EventData.Injury _ -> true
                                    | _ -> false))
                            |> List.tryLast
                            |> Option.map _.Tick
                            |> Option.defaultValue restart.Plan.AwardTick
                        else
                            restart.Plan.AwardTick

                    let start = max 0 (secondOf opening - 2)
                    // The injury pause alone is a minute, so a dropped ball needs longer to reach its restart.
                    let cap =
                        if restart.Plan.Kind = FootballEngine.Core.Match.SetPieceKind.DroppedBall then
                            80
                        else
                            50

                    let finish = min (start + cap) (secondOf restart.Completed.Tick + tailSeconds)

                    // The minute of injury treatment is cut as a broadcast cuts it: the fall and the player down, then
                    // the last seconds before the drop, where he is still down and the others wait 4 m away.
                    let cut =
                        let fallEnd = start + 10
                        let resume = secondOf restart.Plan.AwardTick - 8

                        if
                            restart.Plan.Kind = FootballEngine.Core.Match.SetPieceKind.DroppedBall
                            && resume - fallEnd > 5
                        then
                            Some(fallEnd, resume)
                        else
                            None

                    { Clip =
                        { Name = name
                          StartSecond = start
                          EndSecond = min matchEnd finish
                          Camera = camera
                          Cut = cut }
                      Kind = kind
                      Side = string restart.Plan.Side
                      Award = string (int restart.Plan.AwardTick)
                      Completion = string (int restart.Completed.Tick) })

        let unknown =
            requested |> List.filter (fun kind -> not (List.contains kind setPieceKinds))

        if not unknown.IsEmpty then
            let names = String.concat ", " unknown
            eprintfn $"[video] unknown set-piece kinds ignored: {names}"

        let selected =
            setPieceKinds
            |> List.filter (fun kind -> requested.IsEmpty || List.contains kind requested)
            |> List.map (fun kind -> kind, build kind)

        let clips = selected |> List.choose snd
        let missing = selected |> List.filter (snd >> Option.isNone) |> List.map fst
        clips, missing

    /// The full event stream of a played match. The fixture keeps only its summary events, so the recorded execution
    /// is re-run: the same input, the recorded commands applied at their ticks, and slices that stop at each command.
    let internal replayEvents
        (clock: WorldClock)
        (gs: GameState)
        (matchId: MatchId)
        : Result<FootballEngine.Core.Match.MatchEvent list, string> =
        WorldRunner.prepareReplayJob clock gs matchId
        |> Result.bind (fun job ->
            let mutable pending =
                match Map.tryFind matchId clock.MatchExecutions with
                | Some(_, commands) -> commands
                | None -> []

            match MatchSession.create Scheduler.systems job.Input MatchRunMode.Fast with
            | Error error -> Error(sprintf "%A" error)
            | Ok session ->
                let mutable failure: string option = None

                while failure.IsNone && session.World.State.Flow <> MatchFlow.MatchEnded do
                    let tick = session.World.State.Tick
                    let mutable receiving = true

                    while receiving && failure.IsNone do
                        match pending with
                        | command :: rest when command.EffectiveTick <= tick ->
                            match MatchSession.receive command session with
                            | Ok() -> pending <- rest
                            | Error error -> failure <- Some(sprintf "%A" error)
                        | _ -> receiving <- false

                    if failure.IsNone then
                        let slice = min MatchSession.maxTicks (tick + 400<subtick>)

                        let target =
                            match pending with
                            | command :: _ when command.EffectiveTick > tick && command.EffectiveTick < slice ->
                                command.EffectiveTick
                            | _ -> slice

                        match MatchSession.advanceTo target session with
                        | Error error -> failure <- Some(sprintf "%A" error)
                        | Ok _ when session.World.State.Tick = tick -> failure <- Some "the re-run did not advance"
                        | Ok _ -> ()

                match failure with
                | Some error -> Error error
                | None ->
                    MatchSession.finish session
                    |> Result.map (fun outcome -> outcome.Events)
                    |> Result.mapError (sprintf "%A"))

    /// Headless corpus over the demo career's real squads and the game's own context builder, so match
    /// calibration is measured on the data a player sees rather than on test fixtures.
    let runCorpus (count: int) (state: State) =
        match state.Mode with
        | InGame(gs, _) ->
            let fixtures =
                gs.Competitions
                |> Map.toSeq
                |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
                |> Seq.filter (fun (_, fixture) -> MatchFixture.isPending fixture)
                |> Seq.sortBy (fun (id, fixture) -> fixture.ScheduledDate, id)
                |> Seq.truncate count
                |> Seq.toList

            let mutable goals = 0
            let mutable shots = 0
            let mutable played = 0

            for id, fixture in fixtures do
                match MatchContextBuilder.build gs fixture BalanceConfig.defaultConfig with
                | None -> printfn $"[corpus] fixture {id}: no context"
                | Some ctx ->
                    let seed = MatchContextBuilder.seedOf gs.ExecutionSeed id

                    match Simulator.runMatch Scheduler.systems ctx seed MatchRunMode.Fast with
                    | Error error -> printfn $"[corpus] fixture {id}: %A{error}"
                    | Ok outcome ->
                        let world = outcome.Final
                        let home, away = world.Home.Stats, world.Away.Stats
                        played <- played + 1
                        goals <- goals + world.State.HomeScore + world.State.AwayScore
                        shots <- shots + home.Shots + away.Shots

                        printfn
                            $"[corpus] {ctx.HomeClub.Name} {world.State.HomeScore}-{world.State.AwayScore} {ctx.AwayClub.Name} | shots {home.Shots}-{away.Shots} on target {home.OnTarget}-{away.OnTarget} xG {home.XgSum:F2}-{away.XgSum:F2} passes {home.PassesCompleted}/{home.Passes} {away.PassesCompleted}/{away.Passes}"

            if played > 0 then
                printfn
                    $"[corpus] {played} matches: {float goals / float played:F2} goals and {float shots / float played:F1} shots per match"
        | _ -> eprintfn "[corpus] demo state is not in game"

    /// Headless search for a recording: the user's pending fixtures in order (their `--match-index`) against
    /// execution seeds (their `--match-seed`), reporting which play a shootout or a dropped ball. A shootout needs a
    /// level single-leg knockout tie, too rare to meet by chance on the first fixture.
    let findScenes (seeds: int) (state: State) =
        match state.Mode with
        | InGame(gs, _) ->
            let fixtures =
                gs.Competitions
                |> Map.toSeq
                |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
                |> Seq.filter (fun (_, fixture) ->
                    MatchFixture.isPending fixture && MatchFixture.involves gs.UserClubId fixture)
                |> Seq.sortBy (fun (_, fixture) -> fixture.ScheduledDate)
                |> Seq.toArray

            let knockouts =
                fixtures |> Array.filter (snd >> MatchFixture.isKnockout) |> Array.length

            printfn $"[scenes] {fixtures.Length} pending user fixtures, {knockouts} knockout"

            for index, (id, fixture) in Array.indexed fixtures do
                if MatchFixture.isKnockout fixture || index = 0 || index = 1 then
                    // The same preparation the live match uses: the rival's plan, the lineups and the merged
                    // balance all change the match a seed produces.
                    let balance = CareerBalance.forSave None

                    for executionSeed in 1UL .. uint64 seeds do
                        let gsAt =
                            { gs with
                                ExecutionSeed = executionSeed
                                CurrentDate = fixture.ScheduledDate.Date }

                        match WorldRunner.prepareUserMatchJobWithBalance balance state.WorldClock gsAt id with
                        | Error _ -> ()
                        | Ok job ->
                            match MatchSession.create Scheduler.systems job.Input MatchRunMode.Fast with
                            | Error _ -> ()
                            | Ok session ->
                                while session.World.State.Flow <> MatchFlow.MatchEnded
                                      && session.World.State.Tick < MatchSession.maxTicks do
                                    MatchSession.advanceTo (session.World.State.Tick + 4000<subtick>) session
                                    |> ignore

                                let has pred =
                                    session.Events |> Seq.exists (fun ev -> pred ev.Data)

                                let shootout =
                                    has (function
                                        | FootballEngine.Core.Match.EventData.ShootoutStarted -> true
                                        | _ -> false)

                                let dropped =
                                    has (function
                                        | FootballEngine.Core.Match.EventData.RestartPlanned plan ->
                                            plan.Kind = FootballEngine.Core.Match.SetPieceKind.DroppedBall
                                        | _ -> false)

                                let directShot =
                                    has (function
                                        | FootballEngine.Core.Match.EventData.RestartPlanned plan ->
                                            plan.Kind = FootballEngine.Core.Match.SetPieceKind.FreeKick
                                            && (match plan.Action with
                                                | FootballEngine.Core.Match.RestartShot _ -> true
                                                | _ -> false)
                                        | _ -> false)

                                let indirect =
                                    has (function
                                        | FootballEngine.Core.Match.EventData.RestartPlanned plan ->
                                            plan.Kind = FootballEngine.Core.Match.SetPieceKind.IndirectFreeKick
                                        | _ -> false)

                                let penalty =
                                    has (function
                                        | FootballEngine.Core.Match.EventData.RestartPlanned plan ->
                                            plan.Kind = FootballEngine.Core.Match.SetPieceKind.Penalty
                                            && (match plan.Cause with
                                                | FootballEngine.Core.Match.RestartCause.ShootoutKick _ -> false
                                                | _ -> true)
                                        | _ -> false)

                                if shootout || dropped || directShot || indirect || penalty then
                                    printfn
                                        $"[scenes] --match-index {index} --match-seed {executionSeed} shootout={shootout} dropped-ball={dropped} free-kick-direct={directShot} indirect-free-kick={indirect} penalty={penalty}"
        | _ -> eprintfn "[scenes] demo state is not in game"

    /// Headless goal search for recording: the demo fixture played under execution seeds 1..`seeds` (their
    /// `--match-seed`), every goal read as a move by `GoalCatalog` and written to `path` as tab separated rows, the
    /// most interesting first. Each row carries the arguments that record it.
    let goalCatalog (seeds: int) (path: string) (state: State) =
        match state.Mode with
        | InGame(gs, _) ->
            match GameState.getUserNextFixture gs with
            | None -> eprintfn "[catalog] the demo career has no pending user fixture"
            | Some(fixtureId, _) ->
                // The same balance and preparation the live match uses, so a row's seed replays the same goal.
                let balance = CareerBalance.forSave (Some state.SaveSettings)
                let wall = Stopwatch.StartNew()
                let secondsPerTick = 1.0 / float SimulationClock.defaultClock.SubTicksPerSecond

                let nameOf (player: PlayerId option) =
                    player
                    |> Option.bind (fun id -> Map.tryFind id gs.Players)
                    |> Option.map _.Name
                    |> Option.defaultValue "-"

                let originText =
                    function
                    | Intercepted -> "interception"
                    | Tackled -> "tackle"
                    | Counterpressed -> "counterpress"
                    | FromRestart kind -> $"restart:{kind}"
                    | LooseBall -> "loose-ball"

                let rows =
                    [| 1UL .. uint64 seeds |]
                    |> Array.Parallel.collect (fun executionSeed ->
                        match
                            WorldRunner.prepareUserMatchJobWithBalance
                                balance
                                state.WorldClock
                                { gs with
                                    ExecutionSeed = executionSeed }
                                fixtureId
                        with
                        | Error error ->
                            eprintfn $"[catalog] seed {executionSeed}: {error}"
                            [||]
                        | Ok job ->
                            match
                                Simulator.runMatch Scheduler.systems job.Input.Context job.Input.Seed MatchRunMode.Fast
                            with
                            | Error error ->
                                eprintfn $"[catalog] seed {executionSeed}: %A{error}"
                                [||]
                            | Ok outcome ->
                                outcome.Events
                                |> GoalCatalog.ofEvents (GoalCatalog.sideIn job.Input.Context)
                                |> List.map (fun move -> executionSeed, move)
                                |> Array.ofList)
                    |> Array.sortByDescending (fun (_, move) -> move.Interest)

                let line (executionSeed: uint64, move: GoalMove) =
                    let goalSecond = int (float move.Tick * secondsPerTick)
                    let startSecond = int (float move.MoveStart * secondsPerTick)

                    let patterns =
                        match move.Patterns with
                        | [] -> "-"
                        | patterns -> patterns |> List.map string |> String.concat ","

                    String.concat
                        "\t"
                        [ $"{move.Interest:F1}"
                          string executionSeed
                          string goalSecond
                          string (goalSecond - startSecond)
                          string move.Side
                          nameOf move.Scorer
                          nameOf move.Assist
                          originText move.Origin
                          string move.Passes
                          string move.Players
                          $"{move.StartDistance:F0}"
                          $"{move.ShotDistance:F0}"
                          string move.Dribbles
                          (if move.Crossed then "cross" else "-")
                          patterns
                          $"{move.XG:F2}" ]

                let header =
                    "interest\tseed\tsecond\tmove-seconds\tside\tscorer\tassist\torigin\tpasses\tplayers\tstart-m\tshot-m\tdribbles\tcross\tpatterns\txg"

                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath path))
                |> ignore

                File.WriteAllLines(path, Array.append [| header |] (rows |> Array.map line))

                printfn $"[catalog] {rows.Length} goals from {seeds} seeds in {wall.Elapsed.TotalSeconds:F1}s -> {path}"

                for row in rows |> Array.truncate 10 do
                    printfn $"[catalog] {line row}"
        | _ -> eprintfn "[catalog] demo state is not in game"
