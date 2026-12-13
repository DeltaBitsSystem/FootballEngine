namespace FootballEngine

open System
open System.IO
open System.Diagnostics
open System.Runtime.InteropServices
open Avalonia
open Avalonia.Controls
open Avalonia.Media.Imaging
open Avalonia.Threading
open Avalonia.VisualTree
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
type IPitchPresentationSource =
    abstract FirstPresented: System.Threading.Tasks.Task<unit>

module Shots =

    // Navigation fires Db saves when leaving Tactics/Training; threading a flag through
    // every Msg would touch the whole update pipeline for a dev-only tool.
    let mutable Enabled = false

    type Options =
        {
            Dir: string
            Width: float
            Height: float
            /// Grab pages from the X11 window: with AVALONIA_GLOBAL_SCALE_FACTOR that is the only true high density
            /// image, since the offscreen bitmap misplaces shadowed and transformed layers at any other DPI.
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
            /// Pixels every scrolling page is moved down before capture, to review what lies below the fold.
            ScrollY: int
            /// Capture the career right after a dismissal, so the job hunt is reviewable.
            Unemployed: bool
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

    // Training/Scouting/Settings collide with PhaseTag and SettingsCategory cases opened
    // for the demo builder; qualification keeps it unambiguous.
    let allPages =
        [ Route.Loading
          Route.Setup
          Route.Home
          Route.Calendar
          Route.News
          Route.Board
          Route.Inbox(InboxRoute None)
          Route.Squad SquadRoute.All
          Route.Tactics TacticsRoute.Overview
          Route.Training TrainingRoute.Overview
          Route.Scouting ScoutingRoute.Overview
          Route.Transfers TransferRoute.Market
          Route.Finances FinanceRoute.Overview
          Route.Settings SettingsRoute.Overview
          Route.Match(MatchId 1, MatchPhase.Live)
          Route.ModEditor ]

    let private parsePage (s: string) : Route option =
        match s.Trim().ToLowerInvariant() with
        | "loading" -> Some Route.Loading
        | "setup" -> Some Route.Setup
        | "home"
        | "homepage" -> Some Route.Home
        | "calendar" -> Some Route.Calendar
        | "news" -> Some Route.News
        | "board" -> Some Route.Board
        | "inbox" -> Some(Route.Inbox(InboxRoute None))
        | "squad" -> Some(Route.Squad SquadRoute.All)
        | "tactics" -> Some(Route.Tactics TacticsRoute.Overview)
        | "training" -> Some(Route.Training TrainingRoute.Overview)
        | "scouting" -> Some(Route.Scouting ScoutingRoute.Overview)
        | "transfers" -> Some(Route.Transfers TransferRoute.Market)
        | "finances" -> Some(Route.Finances FinanceRoute.Overview)
        | "settings" -> Some(Route.Settings SettingsRoute.Overview)
        | "match" -> Some(Route.Match(MatchId 1, MatchPhase.Live))
        | "prematch" -> Some(Route.Match(MatchId 1, MatchPhase.Prematch))
        | "postmatch" -> Some(Route.Match(MatchId 1, MatchPhase.Postmatch))
        | "modeditor" -> Some Route.ModEditor
        | _ -> None

    /// A shot list for `--viewer-inspect`: fixed lenses in pitch metres (x along the pitch, y up, z towards the main
    /// stand), kept in the repository so a before and an after are the same photograph.
    let private inspectionShots (path: string) =
        use document = Text.Json.JsonDocument.Parse(File.ReadAllText path)

        document.RootElement.GetProperty("shots").EnumerateArray()
        |> Seq.mapi (fun index shot ->
            let point (name: string) =
                let values =
                    shot.GetProperty(name).EnumerateArray() |> Seq.map _.GetSingle() |> Array.ofSeq

                Numerics.Vector3(values[0], values[1], values[2])

            index + 1,
            shot.GetProperty("name").GetString(),
            shot.GetProperty("second").GetInt32(),
            ViewerCamera.Broadcast,
            Some(ViewerCamera.inspection (point "eye") (point "target") (shot.GetProperty("fov").GetSingle())))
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
                  ScrollY = nonNegativeValue "--shots-scroll" 0
                  Unemployed = args |> Array.contains "--shots-unemployed"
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
                        match ViewerQualityTier.tryParse value with
                        | Ok tier -> Some tier
                        | Error _ -> None)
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
                  VideoCamera =
                    getValue "--viewer-camera"
                    |> Option.bind (fun value ->
                        ViewerCamera.all
                        |> Array.tryFind (fun camera ->
                            String.Equals(string camera, value, StringComparison.OrdinalIgnoreCase)))
                  Args = args }

    // Sync replica of UpdateTransfer.buildCacheAsync: the async Load races the screenshot
    // timer; pre-populating keeps Transfers deterministic and spinner-free.
    let private transferCacheOf (gs: GameState) =
        let clubNames =
            gs.Players
            |> Map.toSeq
            |> Seq.choose (fun (_, p) ->
                Player.clubOf p
                |> Option.bind (fun clubId -> gs.Clubs |> Map.tryFind clubId |> Option.map (fun c -> p.Id, c.Name)))
            |> Map.ofSeq

        let players =
            gs.Players
            |> Map.toList
            |> List.map snd
            |> List.filter (fun p -> Player.clubOf p |> Option.forall (fun clubId -> clubId <> gs.UserClubId))
            |> List.sortByDescending _.CurrentSkill

        players, clubNames

    let buildDemoState (opts: Options) (globalSettings: GlobalSettings) (resolved: ResolvedDataSet) : State =
        // generateNewGame needs a primary country with a level-0 league; ARG is the
        // flagship builtin dataset.
        let gs0 =
            match generateNewGame resolved 0x53484F5453UL (DateTime(2026, 7, 1)) "ARG" "Demo Manager" [] with
            | Ok gameState -> gameState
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
                    "Board"
                    "Season expectations"
                    "The board expects a top-4 finish. Attacking football is preferred, but results come first."
                    InboxMessageCategory.BoardUpdate
                    false
            )
            |> GameState.addInboxMessage (
                Inbox.create
                    gs0.CurrentDate
                    "Chief Scout"
                    "Transfer target: left back"
                    "We flagged a promising left back. Open Transfers to make an offer before rivals move."
                    InboxMessageCategory.Transfer
                    true
            )

        let gs =
            if opts.WorldDays = 0 then
                gs
            else
                (WorldRunner.advanceDays opts.WorldDays (WorldClockOps.init ()) gs).GameState

        let gs =
            if opts.Unemployed then
                Career.dismiss gs.CurrentDate "Board confidence collapsed" gs.UserStaffId gs
                |> FootballEngine.World.Pulse.JobMarket.refresh WorldPulseConfig.defaults true gs.CurrentDate
            else
                gs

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
                ClubNameCache = clubNames }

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
                    AppTypes.initSettingsState
                        (match opts.ViewerQualityTier with
                         | Some tier ->
                             FootballEngine.Client.Match3D.ViewerQualitySelection.select tier

                             { globalSettings with
                                 MatchView =
                                     { globalSettings.MatchView with
                                         ViewerQuality = tier } }
                         | None -> globalSettings)
                        SaveSettings.defaults
                SaveSettings = SaveSettings.defaults
                ResolvedData = Some resolved }

        let withNotes =
            inGame
            |> AppTypes.pushNotification
                NotificationIcons.win
                "River Plate 2-0 Boca Juniors"
                "Demo Manager · Liga Profesional"
            |> AppTypes.pushNotification
                NotificationIcons.swap
                "Transfer window opens soon"
                "Scouts flagged 3 targets in your inbox"
            |> AppTypes.pushNotification
                NotificationIcons.seasonComplete
                "Season preview"
                "Board expects a top-4 finish"

        match opts.Pages with
        | [ Route.Match(_, MatchPhase.Postmatch) ] ->
            // A real batch result lets the review screen be checked without waiting through real-time playback.
            match GameState.getUserNextFixture gs with
            | Some(id, _) ->
                let balance =
                    WeightMergeSettings.mergeWithOverridesSave (Some withNotes.SaveSettings)

                let result =
                    WorldRunner.prepareUserMatchJobWithBalance balance withNotes.WorldClock gs id
                    |> Result.bind (fun job ->
                        Simulator.runMatch Scheduler.systems job.Input.Context job.Input.Seed Simulator.RunMode.Fast
                        |> Result.mapError (sprintf "%A")
                        |> Result.map (WorldRunner.matchJobResult job []))

                match result with
                | Ok result ->
                    { withNotes with
                        Match =
                            { withNotes.Match with
                                RequestedMatchId = Some id
                                PendingResult = Some result } }
                | Error error -> failwithf "Cannot prepare postmatch screenshot: %s" error
            | None -> withNotes
        | _ -> withNotes

    let private waitForPitch (window: Window) =
        async {
            let attached =
                System.Threading.Tasks.TaskCompletionSource<System.Threading.Tasks.Task<unit>>(
                    System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously
                )

            let findPitch () =
                window.GetVisualDescendants()
                |> Seq.map box
                |> Seq.tryPick (function
                    | :? IPitchPresentationSource as pitch -> Some pitch.FirstPresented
                    | _ -> None)
                |> Option.iter (fun ready -> attached.TrySetResult ready |> ignore)

            let handler = EventHandler(fun _ _ -> findPitch ())

            Dispatcher.UIThread.Invoke(fun () ->
                window.LayoutUpdated.AddHandler handler
                findPitch ())

            try
                let deadline = Diagnostics.Stopwatch.StartNew()
                let! ready = attached.Task.WaitAsync(TimeSpan.FromSeconds 15.0) |> Async.AwaitTask
                let remaining = TimeSpan.FromSeconds 15.0 - deadline.Elapsed

                // Attachment and GPU presentation share one deadline, not two fixed settling delays.
                do! ready.WaitAsync(max TimeSpan.Zero remaining) |> Async.AwaitTask
            finally
                Dispatcher.UIThread.Invoke(fun () -> window.LayoutUpdated.RemoveHandler handler)
        }

    /// Joins recorded spans into one clip without re-encoding: every span comes from the same recorder settings, so
    /// the streams match and the concat demuxer can copy them. The parts are removed once joined.
    let private joinParts (parts: string list) (output: string) =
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

    /// Records one X11 window as a video while the match plays: a clip costs its own length, where grabbing one
    /// window image per frame cost half a second each. A window id, not a screen region: under a Wayland desktop
    /// the root window shows nothing of the viewer.
    let private startWindowRecording (windowId: uint64) (seconds: float) (fps: int) (output: string) =
        let parent = Path.GetDirectoryName output

        if not (String.IsNullOrWhiteSpace parent) then
            Directory.CreateDirectory(parent) |> ignore

        let display =
            Environment.GetEnvironmentVariable "DISPLAY"
            |> Option.ofObj
            |> Option.defaultValue ":0"

        let info =
            ProcessStartInfo("ffmpeg", UseShellExecute = false, RedirectStandardError = true)

        for argument in
            [ "-y"
              "-loglevel"
              "error"
              "-f"
              "x11grab"
              "-draw_mouse"
              "0"
              "-window_id"
              string windowId
              "-framerate"
              string fps
              "-i"
              display
              "-t"
              seconds.ToString(Globalization.CultureInfo.InvariantCulture)
              "-vf"
              "crop=trunc(iw/2)*2:trunc(ih/2)*2"
              "-c:v"
              "libx264"
              "-preset"
              "veryfast"
              "-crf"
              "18"
              "-pix_fmt"
              "yuv420p"
              output ] do
            info.ArgumentList.Add argument

        Process.Start info

    /// X11 import of one window id; the native WebGPU child is invisible to Avalonia's own offscreen renderer.
    /// Grabs a native window's pixels in process and streams them to one ffmpeg encoder. Writing a PNG per frame
    /// through ImageMagick cost most of a stepped capture; raw frames on a pipe cost a copy.
    module private WindowGrab =
        [<DllImport("libX11.so.6", EntryPoint = "XOpenDisplay")>]
        extern nativeint openDisplay(nativeint name)

        [<DllImport("libX11.so.6", EntryPoint = "XCloseDisplay")>]
        extern int closeDisplay(nativeint display)

        [<DllImport("libX11.so.6", EntryPoint = "XGetGeometry")>]
        extern int getGeometry(
            nativeint display,
            unativeint drawable,
            unativeint& root,
            int& x,
            int& y,
            uint32& width,
            uint32& height,
            uint32& border,
            uint32& depth
        )

        [<DllImport("libX11.so.6", EntryPoint = "XGetImage")>]
        extern nativeint getImage(
            nativeint display,
            unativeint drawable,
            int x,
            int y,
            uint32 width,
            uint32 height,
            unativeint planeMask,
            int format
        )

        [<DllImport("libX11.so.6", EntryPoint = "XDestroyImage")>]
        extern int destroyImage(nativeint image)

        // XImage field offsets on 64-bit Linux: data pointer, bytes_per_line, bits_per_pixel.
        let private dataOffset = 16
        let private strideOffset = 44
        let private bitsOffset = 48
        let private zPixmap = 2

        type Recorder(window: uint64, fps: int, output: string, encoderArgs: string) =
            let display = openDisplay 0n

            let width, height =
                let mutable root = 0un
                let mutable x = 0
                let mutable y = 0
                let mutable w = 0u
                let mutable h = 0u
                let mutable border = 0u
                let mutable depth = 0u

                if display = 0n then
                    invalidOp "No X display for window capture."

                if getGeometry (display, unativeint window, &root, &x, &y, &w, &h, &border, &depth) = 0 then
                    invalidOp "The capture window has no geometry."

                // H.264 in 4:2:0 needs even dimensions.
                int w &&& ~~~1, int h &&& ~~~1

            let encoder =
                let info =
                    ProcessStartInfo("ffmpeg", UseShellExecute = false, RedirectStandardInput = true)

                info.RedirectStandardError <- true

                info.Arguments <-
                    $"-y -hide_banner -loglevel error -f rawvideo -pix_fmt bgr0 -s {width}x{height} -framerate {fps} -i - {encoderArgs} \"{output}\""

                Process.Start info

            let errors = encoder.StandardError.ReadToEndAsync()
            let input = encoder.StandardInput.BaseStream
            let row = Array.zeroCreate<byte> (width * 4)

            member _.Width = width
            member _.Height = height

            member _.Grab() =
                let image =
                    getImage (display, unativeint window, 0, 0, uint32 width, uint32 height, ~~~0un, zPixmap)

                if image = 0n then
                    invalidOp "XGetImage returned no image."

                try
                    let data = Marshal.ReadIntPtr(image, dataOffset)
                    let stride = Marshal.ReadInt32(image, strideOffset)
                    let bits = Marshal.ReadInt32(image, bitsOffset)

                    if bits <> 32 then
                        invalidOp $"Window capture expects 32-bit pixels, got {bits}."

                    for y in 0 .. height - 1 do
                        Marshal.Copy(data + nativeint (y * stride), row, 0, row.Length)
                        input.Write(row, 0, row.Length)
                finally
                    destroyImage image |> ignore

            member _.Finish() =
                input.Flush()
                input.Close()
                encoder.WaitForExit()
                closeDisplay display |> ignore

                if encoder.ExitCode <> 0 then
                    invalidOp $"Encoding the capture failed: {errors.GetAwaiter().GetResult()}"

            interface IDisposable with
                member this.Dispose() =
                    if not encoder.HasExited then
                        try
                            this.Finish()
                        with _ ->
                            ()

    let private importWindow (id: uint64) (path: string) =
        let info =
            ProcessStartInfo("import", UseShellExecute = false, RedirectStandardError = true)

        info.ArgumentList.Add("-window")
        info.ArgumentList.Add(string id)
        info.ArgumentList.Add(path)
        use capture = Process.Start info
        let errors = capture.StandardError.ReadToEndAsync()

        if not (capture.WaitForExit 15000) then
            capture.Kill(true)
            capture.WaitForExit()
            invalidOp "Native match capture timed out."

        if capture.ExitCode <> 0 then
            invalidOp $"Native match capture failed: {errors.GetAwaiter().GetResult()}"

    let private captureTo (window: Window) (path: string) native =
        if native then
            // Avalonia's offscreen bitmap omits native WebGPU children and can falsely certify a blank pitch.
            match window.TryGetPlatformHandle() with
            | null -> invalidOp "Native match capture requires a realized window."
            | handle when handle.HandleDescriptor <> "XID" ->
                invalidOp "Native WebGPU match capture currently requires X11/XWayland."
            | handle -> importWindow (uint64 handle.Handle) path
        else
            let size = window.ClientSize
            let w = max 1 (int size.Width)
            let h = max 1 (int size.Height)
            use bmp = new RenderTargetBitmap(PixelSize(w, h), Vector(96.0, 96.0))
            bmp.Render(window)
            bmp.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default)

    /// The viewing copy of a lossless master: the same frames in 4:2:0 at a quality that hides the conversion.
    let private encodeMaster (output: string) (master: string) =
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

    let private encodeVideo (output: string) (fps: int) framesDir =
        do
            let parent = Path.GetDirectoryName output

            if not (String.IsNullOrWhiteSpace parent) then
                Directory.CreateDirectory(parent) |> ignore

            let info = ProcessStartInfo("ffmpeg", UseShellExecute = false)

            for argument in
                [ "-y"
                  "-framerate"
                  string fps
                  "-i"
                  Path.Combine(framesDir, "%06d.png")
                  // A surface capture keeps the panel's odd pixel height, and 4:2:0 needs even sides.
                  "-vf"
                  "crop=trunc(iw/2)*2:trunc(ih/2)*2"
                  "-c:v"
                  "libx264"
                  "-crf"
                  "14"
                  "-pix_fmt"
                  "yuv420p"
                  output ] do
                info.ArgumentList.Add argument

            use encoder = Process.Start info
            encoder.WaitForExit()

            if encoder.ExitCode <> 0 then
                failwith $"ffmpeg failed with exit code {encoder.ExitCode}"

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

    type private SetPieceClip =
        { Clip: Clip
          Kind: string
          Side: string
          Award: string
          Completion: string }

    let private restartKindName (kind: FootballEngine.Core.Match.SetPieceKind) =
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
    let private setPieceClips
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
    let private replayEvents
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
                    let balance = WeightMergeSettings.mergeWithOverridesSave None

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
                let balance = WeightMergeSettings.mergeWithOverridesSave (Some state.SaveSettings)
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

    let runLoop
        (window: Window)
        (getDispatch: unit -> (Msg -> unit) option)
        (getState: unit -> State option)
        (ctx: Context)
        : Async<unit> =
        async {
            // Native renderer failures otherwise reach Trace only and can look like a successful blank capture.
            if isNull Trace.Listeners["shots-native"] then
                let listener = new ConsoleTraceListener(true)
                listener.Name <- "shots-native"
                Trace.Listeners.Add listener |> ignore

            let liveRoute fallback =
                getState ()
                |> Option.bind (fun state ->
                    match state.Mode with
                    | InGame(gs, _) ->
                        gs.Competitions
                        |> Map.toSeq
                        |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
                        |> Seq.tryPick (fun (matchId, fixture) ->
                            if
                                fixture.ScheduledDate.Date = gs.CurrentDate.Date
                                && MatchFixture.isPending fixture
                                && MatchFixture.involves gs.UserClubId fixture
                            then
                                Some(Route.Match(matchId, MatchPhase.Live))
                            else
                                None)
                    | _ -> None)
                |> Option.defaultValue fallback

            Directory.CreateDirectory(ctx.Opts.Dir) |> ignore
            // Cold start still compiles shaders and lays out the first view; later pages
            // only need a FuncUI diff + one render.
            do! Async.Sleep 1500

            let live () =
                getState () |> Option.bind (fun state -> state.Match.Live)

            // Same command path as the viewer's speed buttons, so presentation pacing stays authoritative.
            let sendLive dispatch payload =
                match live () with
                | Some state ->
                    let command: FootballEngine.LiveMatch.LiveMatchCommand =
                        { CommandId = FootballEngine.LiveMatch.MatchCommandId state.NextCommandId
                          SessionId = state.SessionId
                          ExpectedRevision = state.Revision
                          IssuedAt = state.Clock.Elapsed
                          Payload = payload }

                    Dispatcher.UIThread.Invoke(fun () -> dispatch (LiveMsg(LiveMsg.CommandSubmitted command)))
                | None -> ()

            let goals () =
                live ()
                |> Option.map (fun state -> fst state.Score + snd state.Score)
                |> Option.defaultValue 0

            let matchIdOf () =
                live ()
                |> Option.map (fun state -> state.Fixture.MatchId)
                |> Option.defaultValue (MatchId 1)

            let openLiveMatch dispatch =
                async {
                    // Any initial hold turns off key-moment pacing, whose automatic pauses would also stop a skip
                    // or a recording; one tick short of the end holds nothing a capture reaches.
                    if ctx.Opts.ViewerScenesDir.IsNone && not ctx.Opts.VideoLiveFull then
                        MatchRuntime.armInitialHold (MatchSession.maxTicks - 1<subtick>)

                    Dispatcher.UIThread.Invoke(fun () ->
                        dispatch (Navigate(liveRoute (Route.Match(MatchId 1, MatchPhase.Live)))))

                    do! Async.Sleep ctx.Opts.SettleMs
                    do! waitForPitch window
                }

            let liveTick () =
                live ()
                |> Option.map (fun state -> state.Clock.Elapsed)
                |> Option.defaultValue 0<subtick>

            let ended () =
                match live () |> Option.map _.Status with
                | Some FootballEngine.LiveMatch.Finished
                | Some(FootballEngine.LiveMatch.Failed _) -> true
                | _ -> false

            let toTick (second: int) =
                second * SimulationClock.defaultClock.SubTicksPerSecond * 1<subtick>

            let secondOf (tick: int<subtick>) =
                int tick / SimulationClock.defaultClock.SubTicksPerSecond

            // The match is deterministic, so skipping the wall-clock wait reaches the same state the
            // paced viewer would; the worker advances unpaced and publishes only the newest pose.
            let skipTo dispatch (second: int) =
                async {
                    let target = toTick second
                    sendLive dispatch (FootballEngine.LiveMatch.SkipAhead target)
                    let deadline = Stopwatch.StartNew()

                    while liveTick () < target
                          && not (ended ())
                          && deadline.Elapsed < TimeSpan.FromMinutes 5.0 do
                        do! Async.Sleep 20
                }

            let videoBase () =
                ctx.Opts.VideoPath
                |> Option.defaultValue (Path.Combine(ctx.Opts.Dir, "goal.mp4"))

            let playedFixture () =
                getState ()
                |> Option.bind (fun state ->
                    match state.Mode with
                    | InGame(gs, _) ->
                        gs.Competitions
                        |> Map.toSeq
                        |> Seq.tryPick (fun (_, competition) -> Map.tryFind (matchIdOf ()) competition.Fixtures)
                    | _ -> None)

            // Every video flow plays the match once: the final whistle is reached in one skip, and confirming the
            // result commits it like any played fixture, which is what gives the replays their recorded execution.
            let playMatch dispatch =
                async {
                    do! openLiveMatch dispatch
                    do! skipTo dispatch (int MatchSession.maxTicks / SimulationClock.defaultClock.SubTicksPerSecond)

                    let deadline = Stopwatch.StartNew()

                    let resultReady () =
                        getState () |> Option.exists (fun state -> state.Match.PendingResult.IsSome)

                    let played () =
                        playedFixture () |> Option.exists (fun fixture -> fixture.Played)

                    while not (resultReady ())
                          && not (ended ())
                          && deadline.Elapsed < TimeSpan.FromMinutes 5.0 do
                        do! Async.Sleep 20

                    let readyBeforeConfirm = resultReady ()
                    let endedBeforeConfirm = ended ()
                    Dispatcher.UIThread.Invoke(fun () -> dispatch (LiveMsg(LiveMsg.ConfirmFinish)))

                    while not (played ()) && deadline.Elapsed < TimeSpan.FromMinutes 5.0 do
                        do! Async.Sleep 20

                    if not (played ()) then
                        let status =
                            live ()
                            |> Option.map (fun state -> $"{state.Status}")
                            |> Option.defaultValue "no live state"

                        let fixture =
                            match playedFixture () with
                            | Some fixture -> $"found, played={fixture.Played}"
                            | None -> "not found"

                        eprintfn
                            $"[video] playMatch: result ready={readyBeforeConfirm} ended={endedBeforeConfirm} after {deadline.Elapsed.TotalSeconds:F0}s; live status {status}; fixture {fixture}"

                    return played ()
                }

            let momentLine (event: FootballEngine.Core.Match.MatchEvent) : string option =
                if (ReplayMoments.ofEvents [ event ]).IsEmpty then
                    None
                else
                    let at = secondOf event.Tick

                    match event.Data with
                    | EventData.SetPieceAt(kind, side, x, y) -> Some $"{at} {kind} {side} x={float x:F1} y={float y:F1}"
                    | EventData.Save _ -> Some $"{at} Save"
                    | EventData.Woodwork _ -> Some $"{at} Woodwork"
                    | EventData.Goal(side, _, _, xG) -> Some $"{at} Goal {side} xG={xG:F2}"
                    | EventData.Card(_, CardColor.Yellow) -> Some $"{at} YellowCard"
                    | EventData.Card _ -> Some $"{at} RedCard"
                    | EventData.SubstitutionApplied _ -> Some $"{at} Substitution"
                    | _ -> None

            // Goal seconds and the moments around them, read from the played fixture's recorded events.
            let findGoals () =
                async {
                    let events = playedFixture () |> Option.map _.Events |> Option.defaultValue []

                    let goalSeconds =
                        ReplayMoments.ofEvents events
                        |> List.filter (fun moment -> moment.Kind = ReplayMomentKind.Goal)
                        |> List.map (fun moment -> secondOf moment.Tick)

                    File.WriteAllLines(Path.Combine(ctx.Opts.Dir, "goals.txt"), goalSeconds |> List.map string)

                    File.WriteAllLines(
                        Path.Combine(ctx.Opts.Dir, "moments.txt"),
                        events |> List.choose momentLine |> Seq.distinct
                    )

                    match playedFixture () with
                    | Some fixture ->
                        let home = fixture.HomeScore |> Option.defaultValue 0
                        let away = fixture.AwayScore |> Option.defaultValue 0

                        if home + away <> goalSeconds.Length then
                            eprintfn
                                $"[video] warning: final score {home}-{away} but {goalSeconds.Length} goal events were read"
                    | None -> ()

                    let stats (team: TeamStats) =
                        $"shots {team.Shots} on target {team.OnTarget} xG {team.XgSum:F2} passes {team.PassesCompleted}/{team.Passes}"

                    live ()
                    |> Option.iter (fun state ->
                        printfn $"[video] home {stats state.Metrics.Home} | away {stats state.Metrics.Away}")

                    printfn $"[video] goals at match seconds %A{goalSeconds}"
                    return goalSeconds
                }

            // A frame already being encoded when the pose lands still shows the previous one, and Mailbox keeps one more.
            // Between two steps nothing else paces the capture, and a loaded GPU can then be one more frame behind.
            let framesUntilShown = 5

            // Frames still to present after the asked-for frame was submitted: the swapchain shows it one or two
            // frames later. Counting frames alone repeated frames at the ultra tier, where the GPU falls further behind.
            let framesAfterSubmit = 3

            // Under the 64 poses the presentation stream keeps, so every frame of a chunk still finds its pose.
            let videoReleaseChunk = ctx.Opts.VideoReleaseChunk * 1<subtick>

            // Commands carry the revision they expect, so the next one waits until this one was applied.
            let sendAcked dispatch payload =
                async {
                    let revision () =
                        live () |> Option.map _.Revision |> Option.defaultValue 0UL

                    let before = revision ()
                    sendLive dispatch payload
                    let deadline = Stopwatch.StartNew()

                    while revision () <= before && deadline.ElapsedMilliseconds < 2000L do
                        do! Async.Sleep 2
                }

            // Opens a recording at the second and waits until it is presented. A held one stops there until the
            // frame loop releases it, so the first frame grabbed is the clip start.
            let openReplayAt dispatch (second: int) (held: bool) (camera: ViewerCamera option) =
                async {
                    let before = getState () |> Option.bind (fun state -> state.Match.RuntimeId)

                    if held then
                        MatchRuntime.armInitialHold (toTick second)

                    Dispatcher.UIThread.Invoke(fun () ->
                        dispatch (LiveMsg(LiveMsg.OpenReplay(matchIdOf (), toTick second))))

                    let opened () =
                        getState ()
                        |> Option.exists (fun state ->
                            state.Match.RuntimeId.IsSome
                            && state.Match.RuntimeId <> before
                            && (match state.Match.Live with
                                | Some replay ->
                                    replay.Source = FootballEngine.LiveMatch.RecordedReplay
                                    && replay.Status <> FootballEngine.LiveMatch.Preparing
                                    && replay.Status <> FootballEngine.LiveMatch.Seeking
                                | None -> false))

                    let deadline = Stopwatch.StartNew()

                    while not (opened ()) && deadline.Elapsed < TimeSpan.FromMinutes 5.0 do
                        do! Async.Sleep 10

                    do! waitForPitch window

                    camera
                    |> Option.iter (fun camera ->
                        Dispatcher.UIThread.Invoke(fun () -> dispatch (LiveMsg(LiveMsg.SelectViewerCamera camera))))

                    if ctx.Opts.VideoReading then
                        Dispatcher.UIThread.Invoke(fun () -> dispatch (LiveMsg(LiveMsg.SetReadPlay true)))

                    // Surface footage is the pitch alone; an open side panel would leave its cut-out as a black band.
                    if ctx.Opts.VideoSurfaceOnly then
                        Dispatcher.UIThread.Invoke(fun () ->
                            dispatch (LiveMsg(LiveMsg.SelectManagerWorkspace None))
                            dispatch (LiveMsg(LiveMsg.SetCleanView true)))
                }

            // Goal clips keep the `01`, `02` names and the lead and tail windows around each goal.
            let goalClips (goalSeconds: int list) : Clip list =
                goalSeconds
                |> List.truncate ctx.Opts.VideoMaxGoals
                |> List.indexed
                |> List.map (fun (index, goalAt) ->
                    { Name = $"%02d{index + 1}"
                      StartSecond = max 0 (goalAt - ctx.Opts.VideoLeadSeconds)
                      EndSecond = goalAt + ctx.Opts.VideoTailSeconds
                      Camera = ctx.Opts.VideoCamera
                      Cut = None })

            // Only goal clips are expected to move the score; a set-piece clip that does not is not a failed replay.
            let isGoalClip (clip: Clip) = not (clip.Name.StartsWith "setpiece-")

            let recordClips dispatch (clips: Clip list) =
                async {
                    let stem =
                        Path.Combine(
                            Path.GetDirectoryName(Path.GetFullPath(videoBase ())),
                            Path.GetFileNameWithoutExtension(videoBase ())
                        )

                    for clip in clips do
                        // Kept after encoding: published media is scaled and encoded from lossless frames, never from the mp4.
                        let framesDir = $"{stem}-{clip.Name}-frames"

                        if ctx.Opts.VideoStepped && Directory.Exists framesDir then
                            for stale in Directory.EnumerateFiles(framesDir, "*.png") do
                                File.Delete stale

                        let start = clip.StartSecond
                        do! openReplayAt dispatch start true clip.Camera

                        if not ctx.Opts.VideoStepped then
                            let output = $"{stem}-{clip.Name}.mp4"

                            let spans =
                                match clip.Cut with
                                | Some(cutFrom, cutTo) -> [ start, cutFrom; cutTo, clip.EndSecond ]
                                | None -> [ start, clip.EndSecond ]

                            let wall = Stopwatch.StartNew()
                            let parts = ResizeArray<string>()

                            for index, (spanStart, spanEnd) in List.indexed spans do
                                let part =
                                    if spans.Length = 1 then
                                        output
                                    else
                                        $"{stem}-{clip.Name}-part{index}.mp4"

                                // The cut is played, not seeked: a seek rebuilds motion from a recent window only, and
                                // the injured player's minute-long fall would be lost and show him standing.
                                if index > 0 then
                                    let resumeAt = toTick spanStart

                                    while liveTick () < resumeAt && not (ended ()) do
                                        do! Async.Sleep 5

                                use recorder =
                                    startWindowRecording
                                        (ViewerDiagnostics.nativeWindowId ())
                                        (float (spanEnd - spanStart))
                                        ctx.Opts.VideoFps
                                        part
                                // ffmpeg opens the display before the first frame; releasing the hold earlier loses the clip start.
                                do! Async.Sleep 400
                                do! sendAcked dispatch (FootballEngine.LiveMatch.HoldAt MatchSession.maxTicks)
                                let! errors = recorder.StandardError.ReadToEndAsync() |> Async.AwaitTask
                                recorder.WaitForExit()

                                if recorder.ExitCode <> 0 then
                                    eprintfn $"[video] screen recording failed: {errors}"

                                parts.Add part

                            if parts.Count > 1 then
                                joinParts (List.ofSeq parts) output

                            let seconds = spans |> List.sumBy (fun (a, b) -> b - a)

                            printfn
                                $"[video] clip {clip.Name} at {start}s: recorded {seconds}s in {wall.Elapsed.TotalSeconds:F1}s -> {output}"
                        else
                            // A slow capture must not let interpolation, wind or the boards follow the wall clock.
                            ViewerDiagnostics.pinPresentationClock true
                            // Holding before the frames makes the worker stop exactly at the clip start.
                            do! sendAcked dispatch (FootballEngine.LiveMatch.HoldAt(toTick start))

                            let scoreBefore = goals ()
                            let stopAt = toTick clip.EndSecond
                            let wall = Stopwatch.StartNew()
                            let mutable frame = 0
                            let mutable tick = max (toTick start) (liveTick ())
                            let mutable releasedTo = tick

                            // Each frame shows exactly one frame of match time once the viewer has caught up, so the
                            // clip runs at match speed however slow a capture is.
                            let firstTick = float tick

                            let step =
                                float SimulationClock.defaultClock.SubTicksPerSecond / float ctx.Opts.VideoFps

                            let grabSurface =
                                ctx.Opts.VideoSurfaceOnly && ViewerDiagnostics.nativeWindowId () <> 0UL

                            if not grabSurface then
                                Directory.CreateDirectory(framesDir) |> ignore

                            // The surface is grabbed in process into a lossless master; the PNG route stays for
                            // captures of the whole window. The recorder opens on the first frame, once the layout
                            // that hides the dock has given the surface its final size.
                            let mutable recorder: WindowGrab.Recorder option = None

                            while frame < ctx.Opts.VideoFrames
                                  && firstTick + float frame * step < float stopAt - 1e-6
                                  && not (ended ()) do
                                let target = firstTick + float (frame + 1) * step
                                tick <- int (ceil (target - 1e-6)) * 1<subtick>
                                ViewerDiagnostics.pinPresentationTick (Some target)

                                ViewerDiagnostics.pinWindSeconds (
                                    Some(target / float SimulationClock.defaultClock.SubTicksPerSecond)
                                )

                                // The match is released a chunk at a time: a hold per frame cost a runtime round trip
                                // each, and the pinned tick still picks the pose, from the poses the stream keeps.
                                if tick > releasedTo then
                                    releasedTo <- min stopAt (tick + videoReleaseChunk)
                                    do! sendAcked dispatch (FootballEngine.LiveMatch.HoldAt releasedTo)

                                let deadline = Stopwatch.StartNew()

                                while liveTick () < tick
                                      && not (ended ())
                                      && deadline.Elapsed < TimeSpan.FromSeconds 10.0 do
                                    do! Async.Sleep 1

                                ViewerDiagnostics.beginWindow ()

                                if grabSurface then
                                    while ViewerDiagnostics.submittedPresentationTick () < target - 0.5
                                          && deadline.Elapsed < TimeSpan.FromSeconds 10.0 do
                                        do! Async.Sleep 1

                                    ViewerDiagnostics.beginWindow ()

                                    // XWayland completes the 3D child's present when the top-level window commits; a
                                    // paused page commits nothing, so each frame repaints it to let the picture through.
                                    while ViewerDiagnostics.windowFrames () < framesAfterSubmit
                                          && deadline.Elapsed < TimeSpan.FromSeconds 10.0 do
                                        do!
                                            Dispatcher.UIThread
                                                .InvokeAsync(
                                                    (fun () ->
                                                        window.InvalidateVisual()
                                                        window.UpdateLayout()),
                                                    DispatcherPriority.Render
                                                )
                                                .GetTask()
                                            |> Async.AwaitTask

                                        do! Async.Sleep 1
                                else
                                    while ViewerDiagnostics.windowFrames () < framesUntilShown
                                          && deadline.Elapsed < TimeSpan.FromSeconds 10.0 do
                                        do! Async.Sleep 1

                                ViewerDiagnostics.endWindow ()

                                if deadline.Elapsed >= TimeSpan.FromSeconds 10.0 then
                                    eprintfn $"[video] warning: frame {frame} was not presented at tick {tick}"

                                if grabSurface then
                                    let active =
                                        match recorder with
                                        | Some active -> active
                                        | None ->
                                            let created =
                                                new WindowGrab.Recorder(
                                                    ViewerDiagnostics.nativeWindowId (),
                                                    ctx.Opts.VideoFps,
                                                    $"{stem}-{clip.Name}-master.mkv",
                                                    "-c:v libx264rgb -preset ultrafast -qp 0"
                                                )

                                            recorder <- Some created
                                            created

                                    active.Grab()
                                else
                                    do!
                                        Dispatcher.UIThread
                                            .InvokeAsync((fun () -> window.UpdateLayout()), DispatcherPriority.Render)
                                            .GetTask()
                                        |> Async.AwaitTask

                                    let framePath = Path.Combine(framesDir, $"%06d{frame}.png")
                                    Dispatcher.UIThread.Invoke(fun () -> captureTo window framePath true)

                                frame <- frame + 1

                            do! sendAcked dispatch (FootballEngine.LiveMatch.HoldAt MatchSession.maxTicks)
                            let fps = ctx.Opts.VideoFps
                            ViewerDiagnostics.pinPresentationTick None

                            let output = $"{stem}-{clip.Name}.mp4"

                            if isGoalClip clip && goals () = scoreBefore then
                                eprintfn $"[video] warning: no goal was scored while recording clip {clip.Name}"

                            printfn
                                $"[video] clip {clip.Name}: {frame} frames at {fps} fps, captured in {wall.Elapsed.TotalSeconds:F1}s -> {output}"

                            ViewerDiagnostics.pinWindSeconds None

                            match recorder with
                            | Some active ->
                                active.Finish()

                                if not ctx.Opts.VideoMasterOnly then
                                    encodeMaster output $"{stem}-{clip.Name}-master.mkv"
                            | None -> encodeVideo output fps framesDir
                }

            // Fixed validation scenes: the same seed, match second and camera every run, so a change in the image is
            // a change in the renderer. Seconds ascend because a live match cannot be rewound.
            let viewerScenes dispatch (directory: string) =
                async {
                    Directory.CreateDirectory directory |> ignore
                    ViewerDiagnostics.enableProfilingHud ()
                    ViewerDiagnostics.pinPresentationClock true
                    // Armed before navigation so the match is created held at tick 0; otherwise the runtime
                    // simulates until the first HoldAt below and the kickoff and goal scenes land in different modes.
                    MatchRuntime.armInitialHold 0<subtick>

                    let argument flag =
                        match ctx.Opts.Args |> Array.tryFindIndex ((=) flag) with
                        | Some index when index + 1 < ctx.Opts.Args.Length -> Some ctx.Opts.Args[index + 1]
                        | _ -> None

                    // A showcase file carries its own shots, aimed at the row of recipe athletes it stands up. Pinned
                    // before the match opens so the row stands from the first presented frame.
                    let showcase = argument "--viewer-showcase" |> Option.map Path.GetFullPath
                    ViewerDiagnostics.pinShowcase showcase
                    do! openLiveMatch dispatch

                    let standardScenes =
                        [ 1, "kickoff-tv", 1, ViewerCamera.Broadcast
                          3, "closeup-dribble", 95, ViewerCamera.CloseUp
                          2, "corner-behind-goal", 600, ViewerCamera.BehindGoal
                          6, "night-rain-PLACEHOLDER-day", 3000, ViewerCamera.Broadcast
                          4, "goal", ctx.Opts.ViewerGoalSecond, ViewerCamera.Touchline
                          // Minute 30 until pitch wear exists (F6): reaching minute 80 costs minutes per capture run.
                          5, "minute-30-above", 1800, ViewerCamera.Tactical ]
                        |> List.map (fun (number, name, second, camera) -> number, name, second, camera, None)


                    // The renderer would only trace a bad recipe; the bench must say what is wrong before it captures.
                    let recipeErrors =
                        showcase
                        |> Option.map (fun path ->
                            use document = Text.Json.JsonDocument.Parse(File.ReadAllText path)

                            document.RootElement.GetProperty("recipes").EnumerateArray()
                            |> Seq.collect (fun entry ->
                                let recipe = Path.Combine(Path.GetDirectoryName path, entry.GetString())
                                use parsed = Text.Json.JsonDocument.Parse(File.ReadAllText recipe)

                                match
                                    FootballEngine.Data.ResolvedWorldData.parseAppearanceRecipe
                                        (FootballEngine.Data.ContentId(Path.GetFileName recipe))
                                        parsed.RootElement
                                with
                                | Ok _ -> []
                                | Error diagnostics ->
                                    diagnostics
                                    |> List.map (fun d ->
                                        $"{recipe}{defaultArg d.JsonPath String.Empty}: {d.Message} {d.SuggestedAction}"))
                            |> List.ofSeq)
                        |> Option.defaultValue []

                    for error in recipeErrors do
                        eprintfn $"[showcase] invalid recipe: {error}"

                    let scenes =
                        match showcase, argument "--viewer-inspect" with
                        | Some path, _
                        | None, Some path -> inspectionShots path
                        | None, None -> standardScenes
                        |> List.sortBy (fun (_, _, second, _, _) -> second)

                    match ctx.Opts.Args |> Array.tryFindIndex ((=) "--viewer-stadium") with
                    | Some index when index + 1 < ctx.Opts.Args.Length ->
                        let value = ctx.Opts.Args[index + 1]

                        match value.Split(',') |> Array.map Int32.TryParse with
                        | [| true, reputation; true, level; true, seed |] ->
                            ViewerDiagnostics.pinStadium (Some(reputation, level, seed))
                        | _ -> eprintfn $"Ignoring --viewer-stadium '{value}': expected reputation,level,seed."
                    | _ -> ()

                    let options = Text.Json.JsonWriterOptions(Indented = true)
                    use stream = new MemoryStream()
                    let writer = new Text.Json.Utf8JsonWriter(stream, options)
                    writer.WriteStartObject()
                    writer.WriteString("seed", string (defaultArg ctx.Opts.MatchSeed 0UL))
                    writer.WriteNumber("framesPerScene", ctx.Opts.ViewerSceneFrames)

                    match ViewerDiagnostics.adapterReport () with
                    | Some adapter ->
                        writer.WriteStartObject "adapter"
                        writer.WriteString("name", adapter.AdapterName)
                        writer.WriteString("backend", adapter.Backend)
                        writer.WriteBoolean("timestampQuery", adapter.TimestampQuery)
                        writer.WriteBoolean("textureCompressionBC", adapter.TextureCompressionBC)
                        writer.WriteBoolean("indirectFirstInstance", adapter.IndirectFirstInstance)
                        writer.WriteBoolean("float32Filterable", adapter.Float32Filterable)

                        match adapter.TimestampPeriodNs with
                        | Some period -> writer.WriteNumber("timestampPeriodNs", period)
                        | None -> writer.WriteNull "timestampPeriodNs"

                        writer.WriteEndObject()
                    | None -> writer.WriteNull "adapter"

                    writer.WriteStartArray "scenes"

                    for number, name, second, camera, inspection in (if recipeErrors.IsEmpty then scenes else []) do
                        // Grass wind is the renderer's only clock input, so pinning it to the scene second keeps captures reproducible.
                        ViewerDiagnostics.pinWindSeconds (Some(float second))
                        // Holding first makes the worker stop exactly on the scene second instead of overshooting it.
                        do! sendAcked dispatch (FootballEngine.LiveMatch.HoldAt(toTick second))

                        if liveTick () < toTick second then
                            do! skipTo dispatch second

                        Dispatcher.UIThread.Invoke(fun () -> dispatch (LiveMsg(LiveMsg.SelectViewerCamera camera)))
                        ViewerDiagnostics.pinCamera inspection
                        do! Async.Sleep 1500
                        ViewerDiagnostics.beginWindow ()
                        let deadline = Stopwatch.StartNew()

                        while ViewerDiagnostics.windowFrames () < ctx.Opts.ViewerSceneFrames
                              && deadline.Elapsed < TimeSpan.FromSeconds 120.0 do
                            do! Async.Sleep 25

                        let average = ViewerDiagnostics.windowAverage ()
                        ViewerDiagnostics.endWindow ()
                        let file = $"scene{number}-{name}.png"
                        let native = ViewerDiagnostics.nativeWindowId ()

                        if native = 0UL then
                            Dispatcher.UIThread.Invoke(fun () -> captureTo window (Path.Combine(directory, file)) true)
                        else
                            importWindow native (Path.Combine(directory, file))

                        writer.WriteStartObject()
                        writer.WriteNumber("scene", number)
                        writer.WriteString("name", name)
                        writer.WriteString("file", file)
                        writer.WriteNumber("matchSecond", second)
                        writer.WriteString("camera", string camera)

                        match average with
                        | Some stats ->
                            writer.WriteNumber("frames", stats.Frames)
                            writer.WriteNumber("fps", Math.Round(stats.Fps, 1))
                            writer.WriteNumber("frameIntervalMs", Math.Round(stats.FrameIntervalMs, 3))
                            writer.WriteNumber("cpuFrameMs", Math.Round(stats.CpuFrameMs, 3))
                            writer.WriteBoolean("gpuTimingAvailable", stats.GpuTimingAvailable)

                            match stats.GpuTotalMs with
                            | Some total -> writer.WriteNumber("gpuTotalMs", Math.Round(total, 3))
                            | None -> writer.WriteString("gpuTotalMs", "GPU timing unavailable")

                            writer.WriteStartArray "passes"

                            for pass in stats.Passes do
                                writer.WriteStartObject()
                                writer.WriteString("name", pass.Name)

                                match pass.GpuMs with
                                | Some value -> writer.WriteNumber("gpuMs", Math.Round(value, 3))
                                | None -> writer.WriteNull "gpuMs"

                                writer.WriteNumber("cpuMs", Math.Round(pass.CpuMs, 3))
                                writer.WriteEndObject()

                            writer.WriteEndArray()
                        | None -> writer.WriteString("error", "the renderer produced no frames")

                        writer.WriteEndObject()
                        printfn $"[viewer] scene {number} {name} at {second}s -> {file}"

                    writer.WriteEndArray()
                    ViewerDiagnostics.pinCamera None
                    ViewerDiagnostics.pinWindSeconds None
                    writer.WriteEndObject()
                    writer.Flush()
                    File.WriteAllBytes(Path.Combine(directory, "stats.json"), stream.ToArray())
                    do! sendAcked dispatch (FootballEngine.LiveMatch.HoldAt MatchSession.maxTicks)
                }

            match
                ctx.Opts.VideoFindGoals || ctx.Opts.VideoGoals,
                ctx.Opts.VideoGoalsAt,
                ctx.Opts.VideoPath,
                getDispatch ()
            with
            | _, _, _, Some dispatch when ctx.Opts.ViewerScenesDir.IsSome ->
                do! viewerScenes dispatch ctx.Opts.ViewerScenesDir.Value
            | _, _, Some output, Some dispatch when ctx.Opts.VideoLiveFull ->
                do! openLiveMatch dispatch
                // Let the WebGPU stadium present its first frame before starting x11grab.
                do! Async.Sleep 1500

                let windowId =
                    Dispatcher.UIThread.Invoke(fun () ->
                        match window.TryGetPlatformHandle() with
                        | null -> 0UL
                        | handle -> uint64 handle.Handle)

                let display =
                    match Environment.GetEnvironmentVariable("DISPLAY") with
                    | null
                    | "" -> ":0"
                    | value -> value

                let fps = max 15 ctx.Opts.VideoFps
                let dir = Path.GetDirectoryName output

                if not (String.IsNullOrEmpty dir) then
                    Directory.CreateDirectory dir |> ignore

                let xidHex = $"0x{windowId:x}"

                let psi =
                    ProcessStartInfo(
                        FileName = "ffmpeg",
                        Arguments =
                            $"-y -f x11grab -framerate {fps} -window_id {xidHex} -i {display} -vf \"crop=trunc(iw/2)*2:trunc(ih/2)*2\" -c:v libx264 -preset fast -crf 18 -pix_fmt yuv420p \"{output}\"",
                        RedirectStandardInput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false
                    )

                use recorder = Process.Start(psi)
                let stderrTask = recorder.StandardError.ReadToEndAsync()
                let wall = Stopwatch.StartNew()
                printfn $"[video-live-full] recording window {xidHex}@{fps}fps on {display} -> {output}"

                let mutable pausedSince: Stopwatch option = None
                let mutable lastLogSec = -10.0
                let maxDuration = TimeSpan.FromMinutes 8.0

                while not (ended ()) && wall.Elapsed < maxDuration do
                    let currentLive = live ()
                    let status = currentLive |> Option.map _.Status

                    if wall.Elapsed.TotalSeconds - lastLogSec >= 10.0 then
                        lastLogSec <- wall.Elapsed.TotalSeconds

                        let minStr =
                            currentLive
                            |> Option.map (fun l ->
                                $"{l.Clock.DisplayMinute}' ({fst l.Score}-{snd l.Score}) {l.Status}")
                            |> Option.defaultValue "no-live"

                        printfn $"[video-live-full] t={wall.Elapsed.TotalSeconds:F0}s match={minStr}"

                    match status with
                    | Some(FootballEngine.LiveMatch.HalfTime)
                    | Some(FootballEngine.LiveMatch.KeyMomentStop _) ->
                        match pausedSince with
                        | None -> pausedSince <- Some(Stopwatch.StartNew())
                        | Some sw when sw.Elapsed >= TimeSpan.FromSeconds 1.8 ->
                            sendLive dispatch FootballEngine.LiveMatch.ResumeMatch
                            pausedSince <- None
                        | _ -> ()
                    | _ -> pausedSince <- None

                    do! Async.Sleep 100

                // Hold briefly on the final whistle so the full-time scoreboard is readable.
                do! Async.Sleep 2000

                try
                    recorder.StandardInput.WriteLine("q")
                    recorder.StandardInput.Flush()
                with _ ->
                    ()

                if not (recorder.WaitForExit(15000)) then
                    try
                        recorder.Kill()
                    with _ ->
                        ()

                let _ = stderrTask.GetAwaiter().GetResult()
                printfn $"[video-live-full] finished in {wall.Elapsed.TotalSeconds:F1}s -> {output}"
            | _, _, _, Some dispatch when ctx.Opts.VideoSetPieces ->
                let! played = playMatch dispatch

                if not played then
                    eprintfn "[video] the match could not be played"
                else
                    // The fixture keeps the career summary, so restarts come from the re-run of the recorded execution.
                    let summaryEvents =
                        playedFixture () |> Option.map _.Events |> Option.defaultValue []

                    let goalTicks (events: FootballEngine.Core.Match.MatchEvent list) =
                        events
                        |> List.choose (fun event ->
                            match event.Data with
                            | FootballEngine.Core.Match.EventData.Goal _ -> Some(secondOf event.Tick)
                            | _ -> None)

                    let rerun =
                        match getState () with
                        | Some state ->
                            match state.Mode with
                            | InGame(gs, _) -> replayEvents state.WorldClock gs (matchIdOf ())
                            | _ -> Error "the demo state is not in game"
                        | None -> Error "no state"

                    let events =
                        match rerun with
                        | Ok events ->
                            printfn $"[video] goals at match seconds (summary) {goalTicks summaryEvents}"
                            printfn $"[video] goals at match seconds (re-run) {goalTicks events}"

                            if goalTicks events <> goalTicks summaryEvents then
                                eprintfn "[video] warning: the re-run's goals differ from the played fixture's goals"

                            events
                        | Error error ->
                            eprintfn $"[video] the recorded execution could not be re-run: {error}"
                            []

                    let clips, missing =
                        setPieceClips events ctx.Opts.VideoTailSeconds ctx.Opts.VideoCamera ctx.Opts.VideoSetPiecesKinds

                    let stem = Path.GetFileNameWithoutExtension(videoBase ())

                    let lines =
                        [ for clip in clips do
                              yield
                                  $"{stem}-{clip.Clip.Name}.mp4 {clip.Clip.StartSecond} {clip.Clip.EndSecond} {clip.Kind} {clip.Side} {clip.Award} {clip.Completion}"

                          for kind in missing do
                              yield $"missing {kind}" ]

                    File.WriteAllLines(Path.Combine(ctx.Opts.Dir, "setpieces.txt"), lines)

                    for line in lines do
                        printfn $"[video] {line}"

                    do! recordClips dispatch (clips |> List.map _.Clip)

                    // A set-piece run can also carry the goal flags; the goal clips then come from the same played match.
                    if ctx.Opts.VideoFindGoals || ctx.Opts.VideoGoals then
                        let! found = findGoals ()

                        if ctx.Opts.VideoGoals && not found.IsEmpty then
                            do! recordClips dispatch (goalClips found)
            | true, _, _, Some dispatch ->
                let! played = playMatch dispatch

                if not played then
                    eprintfn "[video] the match could not be played"
                else
                    let! found = findGoals ()

                    // The career summary drops contacts, so they come from a re-run of the recorded execution.
                    if ctx.Opts.VideoContacts then
                        let rerun =
                            match getState () with
                            | Some state ->
                                match state.Mode with
                                | InGame(gs, _) -> replayEvents state.WorldClock gs (matchIdOf ())
                                | _ -> Error "the demo state is not in game"
                            | None -> Error "no state"

                        match rerun with
                        | Ok events ->
                            let lines =
                                events
                                |> List.choose (fun event ->
                                    match event.Data with
                                    | FootballEngine.Core.Match.EventData.PhysicalContact record ->
                                        record.ActionKind
                                        |> Option.map (fun kind ->
                                            $"{secondOf event.Tick} {kind} actor={record.Actor} other={record.Other} ball={record.BallTouched} support={record.SupportAfter}")
                                    | _ -> None)

                            File.WriteAllLines(Path.Combine(ctx.Opts.Dir, "contacts.txt"), lines)
                            printfn $"[video] {lines.Length} contacts written to contacts.txt"
                        | Error error -> eprintfn $"[video] the recorded execution could not be re-run: {error}"

                    if ctx.Opts.VideoGoals && not found.IsEmpty then
                        do! recordClips dispatch (goalClips found)
            | false, (_ :: _ as goalSeconds), _, Some dispatch ->
                let! played = playMatch dispatch

                if not played then
                    eprintfn "[video] the match could not be played"
                else
                    do! recordClips dispatch (goalClips goalSeconds)
            | false, [], Some output, Some dispatch ->
                let! played = playMatch dispatch

                if not played then
                    eprintfn "[video] the match could not be played"
                else
                    do! openReplayAt dispatch 0 false ctx.Opts.VideoCamera
                    let framesDir = Path.Combine(ctx.Opts.Dir, "frames")

                    if Directory.Exists framesDir then
                        Directory.Delete(framesDir, true)

                    Directory.CreateDirectory(framesDir) |> ignore
                    let mutable frame = 0

                    while frame < ctx.Opts.VideoFrames do
                        do!
                            Dispatcher.UIThread
                                .InvokeAsync((fun () -> window.UpdateLayout()), DispatcherPriority.Render)
                                .GetTask()
                            |> Async.AwaitTask

                        Dispatcher.UIThread.Invoke(fun () ->
                            captureTo window (Path.Combine(framesDir, $"%06d{frame}.png")) true)

                        frame <- frame + 1
                        do! Async.Sleep ctx.Opts.VideoStep

                    printfn $"[video] {frame} frames, encoded at {ctx.Opts.VideoFps} fps"
                    encodeVideo output ctx.Opts.VideoFps framesDir
                    Directory.Delete(framesDir, true)
            | true, _, _, None
            | false, _ :: _, _, None
            | false, [], Some _, None -> eprintfn "[video] no dispatch available"
            | false, [], None, _ ->
                let mutable idx = 0

                for page in ctx.Opts.Pages do
                    match getDispatch () with
                    | None -> eprintfn $"[shots] no dispatch yet, skipping %A{page}"
                    | Some dispatch ->
                        let route =
                            match page with
                            | Route.Match(_, phase) ->
                                match liveRoute page with
                                | Route.Match(id, _) -> Route.Match(id, phase)
                                | route -> route
                            | _ -> page

                        Dispatcher.UIThread.Invoke(fun () -> dispatch (Navigate route))

                        if ctx.Opts.SetupCountries && route = Route.Setup then
                            Dispatcher.UIThread.Invoke(fun () -> dispatch (SetupMsg(GoToStep CountrySelection)))

                        do!
                            Async.Sleep(
                                if ctx.Opts.InspectMatch then
                                    min ctx.Opts.SettleMs 4500
                                else
                                    ctx.Opts.SettleMs
                            )

                        if ctx.Opts.InspectMatch then
                            match page with
                            | Route.Match _ ->
                                Dispatcher.UIThread.Invoke(fun () ->
                                    dispatch (
                                        LiveMsg(LiveMsg.SelectIntelligenceWorkspace FootballEngine.LiveMatch.Events)
                                    ))

                                do! Async.Sleep(max 250 (ctx.Opts.SettleMs - 4500))
                            | _ -> ()

                        // Plays the live match forward to a minute, so panels that fill up during play can be reviewed full.
                        match page, ctx.Opts.Args |> Array.tryFindIndex ((=) "--match-minute") with
                        | Route.Match _, Some index when index + 1 < ctx.Opts.Args.Length ->
                            match getState () |> Option.bind (fun state -> state.Match.Live) with
                            | Some live ->
                                let target =
                                    int ctx.Opts.Args[index + 1]
                                    * 60
                                    * SimulationClock.defaultClock.SubTicksPerSecond
                                    * 1<subtick>

                                let command: FootballEngine.LiveMatch.LiveMatchCommand =
                                    { CommandId = FootballEngine.LiveMatch.MatchCommandId live.NextCommandId
                                      SessionId = live.SessionId
                                      ExpectedRevision = live.Revision
                                      IssuedAt = live.Clock.Elapsed
                                      Payload = FootballEngine.LiveMatch.SkipAhead target }

                                Dispatcher.UIThread.Invoke(fun () ->
                                    dispatch (LiveMsg(LiveMsg.CommandSubmitted command)))

                                // A seek simulates every skipped tick; wait for the clock to arrive rather than guess a delay.
                                let rec arrive attempts =
                                    async {
                                        let reached =
                                            getState ()
                                            |> Option.bind (fun state -> state.Match.Live)
                                            |> Option.exists (fun state -> state.Clock.Elapsed >= target)

                                        if not reached && attempts > 0 then
                                            do! Async.Sleep 250
                                            return! arrive (attempts - 1)
                                    }

                                do! arrive 240
                                do! Async.Sleep 1500
                            | None -> ()
                        | _ -> ()

                        // Opens one side panel of the live match so each workspace can be reviewed on its own.
                        match page, ctx.Opts.Args |> Array.tryFindIndex ((=) "--match-workspace") with
                        | Route.Match _, Some index when index + 1 < ctx.Opts.Args.Length ->
                            let workspace =
                                match ctx.Opts.Args[index + 1] with
                                | "tactics" -> Some FootballEngine.LiveMatch.Tactics
                                | "players" -> Some FootballEngine.LiveMatch.Players
                                | "subs" -> Some FootballEngine.LiveMatch.Substitutions
                                | "none" -> None
                                | _ -> Some FootballEngine.LiveMatch.Overview

                            Dispatcher.UIThread.Invoke(fun () ->
                                dispatch (LiveMsg(LiveMsg.SelectManagerWorkspace workspace)))

                            do! Async.Sleep 400
                        | _ -> ()

                        let file = Path.Combine(ctx.Opts.Dir, $"%02d{idx}_{page}.png")

                        let native =
                            match route with
                            | Route.Match(_, MatchPhase.Live) -> true
                            | _ -> false

                        if native then
                            do! waitForPitch window

                        if ctx.Opts.ScrollY > 0 then
                            Dispatcher.UIThread.Invoke(fun () ->
                                for viewer in
                                    window.GetVisualDescendants()
                                    |> Seq.choose (function
                                        | :? ScrollViewer as v -> Some v
                                        | _ -> None) do
                                    viewer.Offset <- Vector(viewer.Offset.X, float ctx.Opts.ScrollY))

                            do! Async.Sleep 400

                        Dispatcher.UIThread.Invoke(fun () -> captureTo window file (native || ctx.Opts.WindowCapture))
                        printfn $"[shots] %A{page} -> {file}"
                        idx <- idx + 1

                        // The editor's start page alone hides almost all of it; walk the authoring journey
                        // (copy a base country, edit a club and its squad, publish) so every screen is reviewable.
                        if page = Route.ModEditor then
                            ModEditorPackage.draftsEnabled <- false

                            let editor msg =
                                Dispatcher.UIThread.Invoke(fun () -> dispatch (ModEditorMsg msg))

                            let shot (name: string) =
                                async {
                                    do! Async.Sleep ctx.Opts.SettleMs
                                    let stepFile = Path.Combine(ctx.Opts.Dir, $"%02d{idx}_ModEditor_{name}.png")

                                    Dispatcher.UIThread.Invoke(fun () ->
                                        captureTo window stepFile ctx.Opts.WindowCapture)

                                    printfn $"[shots] ModEditor {name} -> {stepFile}"
                                    idx <- idx + 1
                                }

                            let argentina = Path.Combine(ModPaths.builtinsDir, "builtin.argentina-1.0.0.femod")

                            editor (ModEditorMsg.OpenPackage(argentina, true))
                            editor (ModEditorMsg.SetSubTab ModEditorTypes.Clubs)
                            editor (ModEditorMsg.SelectEditorClub(Some 0))

                            editor (
                                ModEditorMsg.UpdateCountry(
                                    "ARG",
                                    fun country ->
                                        { country with
                                            Clubs =
                                                country.Clubs
                                                |> List.mapi (fun index club ->
                                                    if index = 0 then
                                                        { club with
                                                            Players =
                                                                [ { Name = "Demo Keeper"
                                                                    Position = "GK"
                                                                    Age = 31
                                                                    Rating = 78
                                                                    Potential = 80
                                                                    PreferredFoot = Some "Right"
                                                                    Nationality = None
                                                                    Height = None
                                                                    Weight = None
                                                                    Look = None }
                                                                  { Name = "Demo Striker"
                                                                    Position = "ST"
                                                                    Age = 20
                                                                    Rating = 66
                                                                    Potential = 88
                                                                    PreferredFoot = Some "Left"
                                                                    Nationality = Some "URU"
                                                                    Height = None
                                                                    Weight = None
                                                                    Look = None } ] }
                                                    else
                                                        club) }
                                )
                            )

                            do! shot "club"
                            editor (ModEditorMsg.SetSubTab ModEditorTypes.Leagues)
                            do! shot "leagues"
                            editor (ModEditorMsg.SetTab ModEditorTypes.Details)
                            do! shot "details"
                            editor (ModEditorMsg.SetTab ModEditorTypes.Publish)
                            do! shot "publish"
                            editor ModEditorMsg.CloseDocument
                            do! shot "library"

            Dispatcher.UIThread.Invoke(fun () -> window.Close())
        }
