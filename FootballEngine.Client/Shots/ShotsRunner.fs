namespace FootballEngine

open System
open System.Diagnostics
open System.IO
open System.Threading.Tasks
open Fenix.Desktop
open Fenix.Presentation
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Core.Match
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Client.Match3D
open FootballEngine.Routing

/// Drives the Fenix window from `--shots`: pages, the live match page, viewer scenes and every video flow.
/// It reads the frames the presenter submits, UI and 3D scene together, so a still and a video frame are the
/// pixels the user would see. Dev tool: it may use exceptions.
module ShotsRunner =

    type private Auto = Automation<State, Msg>

    /// Streams presented frames to one ffmpeg encoder. It opens on the first frame because the frame size is only
    /// known then, and crops to even sides since 4:2:0 and most encoders need them.
    type private FrameRecorder(fps: int, output: string, encoderArgs: string) =
        let mutable encoder: Process = null
        let mutable input: Stream = null
        let mutable errors: Task<string> = Task.FromResult ""
        let mutable frames = 0

        member _.Frames = frames

        member _.Write(frame: CapturedFrame) =
            if isNull encoder then
                match Path.GetDirectoryName(Path.GetFullPath output) with
                | null
                | "" -> ()
                | parent -> Directory.CreateDirectory parent |> ignore

                let info =
                    ProcessStartInfo(
                        "ffmpeg",
                        UseShellExecute = false,
                        RedirectStandardInput = true,
                        RedirectStandardError = true
                    )

                info.Arguments <-
                    $"-y -hide_banner -loglevel error -f rawvideo -pix_fmt rgba -s {frame.Width}x{frame.Height} -framerate {fps} -i - -vf crop=trunc(iw/2)*2:trunc(ih/2)*2 {encoderArgs} \"{output}\""

                encoder <- Process.Start info
                // Read as it arrives: a full stderr pipe would stall the encoder and with it every write.
                errors <- encoder.StandardError.ReadToEndAsync()
                input <- encoder.StandardInput.BaseStream

            input.Write(frame.Rgba, 0, frame.Rgba.Length)
            frames <- frames + 1

        /// Closes the stream and waits for the encoder; false when no frame was written or ffmpeg failed.
        member _.Finish() : bool =
            if isNull encoder then
                false
            else
                input.Flush()
                input.Close()
                encoder.WaitForExit()

                if encoder.ExitCode <> 0 then
                    eprintfn $"[video] encoding {output} failed: {errors.GetAwaiter().GetResult()}"

                encoder.ExitCode = 0

        interface IDisposable with
            member this.Dispose() =
                if not (isNull encoder) && not encoder.HasExited then
                    try
                        this.Finish() |> ignore
                    with _ ->
                        ()

    /// The viewing encode of a real-time clip; the stepped master is lossless and encoded on its own afterwards.
    let private realtimeArgs = "-c:v libx264 -preset veryfast -crf 18 -pix_fmt yuv420p"
    let private masterArgs = "-c:v libx264rgb -preset ultrafast -qp 0"

    let private routeName (route: Route) =
        Route.toPath route
        |> fun path -> path.Trim('/').Replace('/', '-')
        |> fun path -> if path = "" then "home" else path

    let private until (condition: unit -> bool) (timeout: TimeSpan) (pollMs: int) : Task<bool> =
        task {
            let clock = Stopwatch.StartNew()

            while not (condition ()) && clock.Elapsed < timeout do
                // A shader that does not compile leaves a black page that no wait would ever see change.
                match ViewerDiagnostics.startupError () with
                | Some message ->
                    eprintfn $"[viewer] could not start: {message}"
                    exit 1
                | None -> do! Task.Delay pollMs

            return condition ()
        }

    /// Records frames at the pace of the wall clock for as long as `keepGoing` allows. A capture that takes longer
    /// than one frame interval is repeated for the slots it covers, so the clip lasts as long as the play did.
    let private recordRealtime
        (automation: Auto)
        (recorder: FrameRecorder)
        (fps: int)
        (maxFrames: int)
        (keepGoing: unit -> bool)
        : Task<unit> =
        task {
            let clock = Stopwatch.StartNew()
            let mutable written = 0

            while written < maxFrames && keepGoing () do
                let due = TimeSpan.FromSeconds(float written / float fps)

                if clock.Elapsed < due then
                    do! Task.Delay(due - clock.Elapsed)

                let! frame = automation.Capture()
                let slot = int (clock.Elapsed.TotalSeconds * float fps)
                let copies = max 1 (min (maxFrames - written) (slot - written + 1))

                for _ in 1..copies do
                    recorder.Write frame

                written <- written + copies
        }

    let private script
        (ctx: Shots.Context)
        (track: SoundTrack)
        (presented: unit -> int64)
        (automation: Auto)
        : Task<int> =
        task {
            let opts = ctx.Opts
            Directory.CreateDirectory opts.Dir |> ignore

            // Native renderer failures otherwise reach Trace only and can look like a successful blank capture.
            if isNull Trace.Listeners["shots-native"] then
                let listener = new ConsoleTraceListener(true)
                listener.Name <- "shots-native"
                Trace.Listeners.Add listener |> ignore

            let! ready = automation.WaitUntil((fun _ -> true), TimeSpan.FromSeconds 15.0)

            if not ready then
                eprintfn "[shots] the program did not produce a model in time"
                return 1
            else
                let state () = automation.Model
                let dispatch (message: Msg) = automation.Dispatch message
                let live () = (state ()).Match.Live

                // The window opens at the program's own size; shots ask for theirs, in layout units. FENIX_SCALE sets the
                // density, so a 2x still keeps the 1x layout with twice the pixels.
                let width, height = float32 opts.Width, float32 opts.Height

                if
                    abs (automation.LogicalSize.Width - width) >= 1f
                    || abs (automation.LogicalSize.Height - height) >= 1f
                then
                    let! _ = automation.ResizeAsync(width, height, TimeSpan.FromSeconds 5.0)
                    let size = automation.PixelSize
                    printfn $"[shots] window {size.Width}x{size.Height} px (asked {width}x{height})"

                // Cold start compiles shaders and lays out the first view; later pages only need one settle delay.
                do! Task.Delay 1500

                let liveRoute fallback =
                    match (state ()).Mode with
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
                    | _ -> None
                    |> Option.defaultValue fallback

                // Replaces waiting for the pitch's first presented frame: the scene counts the frames it drew from
                // a bound match, so a few more than at entry means the new match is on screen.
                let waitForPitch () =
                    task {
                        let baseline = presented ()
                        let! shown = until (fun () -> presented () >= baseline + 3L) (TimeSpan.FromSeconds 60.0) 5

                        if not shown then
                            eprintfn "[shots] the 3D pitch presented no frame within 60 s"
                    }

                // Same command path as the viewer's speed buttons, so presentation pacing stays authoritative.
                let sendLive payload =
                    match live () with
                    | Some current ->
                        let command: FootballEngine.LiveMatch.LiveMatchCommand =
                            { CommandId = FootballEngine.LiveMatch.MatchCommandId current.NextCommandId
                              SessionId = current.SessionId
                              ExpectedRevision = current.Revision
                              IssuedAt = current.Clock.Elapsed
                              Payload = payload }

                        dispatch (LiveMsg(LiveMsg.CommandSubmitted command))
                    | None -> ()

                let goals () =
                    live ()
                    |> Option.map (fun current -> fst current.Score + snd current.Score)
                    |> Option.defaultValue 0

                let matchIdOf () =
                    live ()
                    |> Option.map (fun current -> current.Fixture.MatchId)
                    |> Option.defaultValue (MatchId 1)

                let openLiveMatch () =
                    task {
                        // Any initial hold turns off key-moment pacing, whose automatic pauses would also stop a skip
                        // or a recording; one tick short of the end holds nothing a capture reaches.
                        if opts.ViewerScenesDir.IsNone && not opts.VideoLiveFull then
                            MatchRuntime.armInitialHold (MatchSession.maxTicks - 1<subtick>)

                        dispatch (Navigate(liveRoute (Route.Match(MatchId 1, MatchPhase.Live))))
                        do! Task.Delay opts.SettleMs
                        let! _ = automation.WaitUntil((fun model -> model.Match.Live.IsSome), TimeSpan.FromSeconds 60.0)
                        do! waitForPitch ()
                    }

                let liveTick () =
                    live ()
                    |> Option.map (fun current -> current.Clock.Elapsed)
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
                let skipToTick (target: int<subtick>) =
                    task {
                        sendLive (FootballEngine.LiveMatch.SkipAhead target)
                        let! _ = until (fun () -> liveTick () >= target || ended ()) (TimeSpan.FromMinutes 5.0) 20
                        ()
                    }

                let skipTo (second: int) = skipToTick (toTick second)

                let videoBase () =
                    opts.VideoPath |> Option.defaultValue (Path.Combine(opts.Dir, "goal.mp4"))

                let playedFixture () =
                    match (state ()).Mode with
                    | InGame(gs, _) ->
                        gs.Competitions
                        |> Map.toSeq
                        |> Seq.tryPick (fun (_, competition) -> Map.tryFind (matchIdOf ()) competition.Fixtures)
                    | _ -> None

                // Every video flow plays the match once: the final whistle is reached in one skip, and confirming the
                // result commits it like any played fixture, which is what gives the replays their recorded execution.
                let playMatch () =
                    task {
                        do! openLiveMatch ()
                        do! skipTo (int MatchSession.maxTicks / SimulationClock.defaultClock.SubTicksPerSecond)

                        let resultReady () = (state ()).Match.PendingResult.IsSome

                        let played () =
                            playedFixture () |> Option.exists (fun fixture -> fixture.Played)

                        let! _ = until (fun () -> resultReady () || ended ()) (TimeSpan.FromMinutes 5.0) 20
                        let readyBeforeConfirm = resultReady ()
                        let endedBeforeConfirm = ended ()
                        dispatch (LiveMsg(LiveMsg.ConfirmFinish))
                        let! _ = until played (TimeSpan.FromMinutes 5.0) 20

                        if not (played ()) then
                            let status =
                                live ()
                                |> Option.map (fun current -> $"{current.Status}")
                                |> Option.defaultValue "no live state"

                            let fixture =
                                match playedFixture () with
                                | Some fixture -> $"found, played={fixture.Played}"
                                | None -> "not found"

                            eprintfn
                                $"[video] playMatch: result ready={readyBeforeConfirm} ended={endedBeforeConfirm}; live status {status}; fixture {fixture}"

                        return played ()
                    }

                let momentLine (event: FootballEngine.Core.Match.MatchEvent) : string option =
                    if (ReplayMoments.ofEvents [ event ]).IsEmpty then
                        None
                    else
                        let at = secondOf event.Tick

                        match event.Data with
                        | EventData.SetPieceAt(kind, side, x, y) ->
                            Some $"{at} {kind} {side} x={float x:F1} y={float y:F1}"
                        | EventData.Save _ -> Some $"{at} Save"
                        | EventData.Woodwork _ -> Some $"{at} Woodwork"
                        | EventData.Goal(side, _, _, xG) -> Some $"{at} Goal {side} xG={xG:F2}"
                        | EventData.Card(_, CardColor.Yellow) -> Some $"{at} YellowCard"
                        | EventData.Card _ -> Some $"{at} RedCard"
                        | EventData.SubstitutionApplied _ -> Some $"{at} Substitution"
                        | _ -> None

                // Goal seconds and the moments around them, read from the played fixture's recorded events.
                let findGoals () : int list =
                    let events = playedFixture () |> Option.map _.Events |> Option.defaultValue []

                    let goalSeconds =
                        ReplayMoments.ofEvents events
                        |> List.filter (fun moment -> moment.Kind = ReplayMomentKind.Goal)
                        |> List.map (fun moment -> secondOf moment.Tick)

                    File.WriteAllLines(Path.Combine(opts.Dir, "goals.txt"), goalSeconds |> List.map string)

                    File.WriteAllLines(
                        Path.Combine(opts.Dir, "moments.txt"),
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
                    |> Option.iter (fun current ->
                        printfn $"[video] home {stats current.Metrics.Home} | away {stats current.Metrics.Away}")

                    printfn $"[video] goals at match seconds %A{goalSeconds}"
                    goalSeconds

                // The career summary drops contacts and restarts, so they come from a re-run of the recorded execution.
                let rerunEvents () =
                    match (state ()).Mode with
                    | InGame(gs, _) -> Shots.replayEvents (state ()).WorldClock gs (matchIdOf ())
                    | _ -> Error "the demo state is not in game"

                // Commands carry the revision they expect, so the next one waits until this one was applied.
                let sendAcked payload =
                    task {
                        let revision () =
                            live () |> Option.map _.Revision |> Option.defaultValue 0UL

                        let before = revision ()
                        sendLive payload
                        let! _ = until (fun () -> revision () > before) (TimeSpan.FromSeconds 2.0) 2
                        ()
                    }

                // Opens a recording at the second and waits until it is presented. A held one stops there until the
                // frame loop releases it, so the first frame grabbed is the clip start.
                let openReplayAt (second: int) (held: bool) (camera: ViewerCamera option) =
                    task {
                        let before = (state ()).Match.RuntimeId

                        if held then
                            MatchRuntime.armInitialHold (toTick second)

                        dispatch (LiveMsg(LiveMsg.OpenReplay(matchIdOf (), toTick second)))

                        let opened () =
                            let model = state ()

                            model.Match.RuntimeId.IsSome
                            && model.Match.RuntimeId <> before
                            && (match model.Match.Live with
                                | Some replay ->
                                    replay.Source = FootballEngine.LiveMatch.RecordedReplay
                                    && replay.Status <> FootballEngine.LiveMatch.Preparing
                                    && replay.Status <> FootballEngine.LiveMatch.Seeking
                                | None -> false)

                        let! _ = until opened (TimeSpan.FromMinutes 5.0) 10
                        do! waitForPitch ()

                        camera
                        |> Option.iter (fun camera -> dispatch (LiveMsg(LiveMsg.SelectViewerCamera camera)))

                        opts.VideoLens
                        |> Option.bind (Shots.inspectionShots >> List.tryHead)
                        |> Option.iter (fun shot ->
                            ViewerDiagnostics.pinCamera shot.Lens
                            ViewerDiagnostics.pinSubject shot.Subject
                            ViewerDiagnostics.pinSky (ValueSome(struct (shot.Night, shot.Rain))))

                        if opts.VideoReading then
                            dispatch (LiveMsg(LiveMsg.SetReadPlay true))

                        // Surface footage is the pitch alone; an open side panel would cover part of it.
                        if opts.VideoSurfaceOnly then
                            dispatch (LiveMsg(LiveMsg.SelectManagerWorkspace None))
                            dispatch (LiveMsg(LiveMsg.SetCleanView true))
                            do! Task.Delay 300
                    }

                // Goal clips keep the `01`, `02` names and the lead and tail windows around each goal.
                let goalClips (goalSeconds: int list) : Shots.Clip list =
                    goalSeconds
                    |> List.truncate opts.VideoMaxGoals
                    |> List.indexed
                    |> List.map (fun (index, goalAt) ->
                        { Name = $"%02d{index + 1}"
                          StartSecond = max 0 (goalAt - opts.VideoLeadSeconds)
                          EndSecond = goalAt + opts.VideoTailSeconds
                          Camera = opts.VideoCamera
                          Cut = None })

                // Only goal clips are expected to move the score; a set-piece clip that does not is not a failed replay.
                let isGoalClip (clip: Shots.Clip) = not (clip.Name.StartsWith "setpiece-")

                let recordClips (clips: Shots.Clip list) =
                    task {
                        let stem =
                            Path.Combine(
                                Path.GetDirectoryName(Path.GetFullPath(videoBase ())),
                                Path.GetFileNameWithoutExtension(videoBase ())
                            )

                        for clip in clips do
                            let start = clip.StartSecond
                            do! openReplayAt start true clip.Camera

                            if not opts.VideoStepped then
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

                                    // The cut is played, not seeked: a seek rebuilds motion from a recent window only,
                                    // and the injured player's minute-long fall would be lost and show him standing.
                                    if index > 0 then
                                        let resumeAt = toTick spanStart

                                        let! _ =
                                            until
                                                (fun () -> liveTick () >= resumeAt || ended ())
                                                (TimeSpan.FromMinutes 5.0)
                                                5

                                        ()

                                    use recorder = new FrameRecorder(opts.VideoFps, part, realtimeArgs)
                                    let frames = (spanEnd - spanStart) * opts.VideoFps
                                    do! sendAcked (FootballEngine.LiveMatch.HoldAt MatchSession.maxTicks)
                                    do! recordRealtime automation recorder opts.VideoFps frames (fun () -> true)

                                    if not (recorder.Finish()) then
                                        eprintfn $"[video] recording {part} failed"

                                    parts.Add part

                                if parts.Count > 1 then
                                    Shots.joinParts (List.ofSeq parts) output

                                let seconds = spans |> List.sumBy (fun (a, b) -> b - a)

                                printfn
                                    $"[video] clip {clip.Name} at {start}s: recorded {seconds}s in {wall.Elapsed.TotalSeconds:F1}s -> {output}"
                            else
                                // A slow capture must not let interpolation, wind or the boards follow the wall clock.
                                ViewerDiagnostics.pinPresentationClock true
                                // The previous clip's last frame must not satisfy this clip's first wait.
                                ViewerDiagnostics.noteSubmittedTick Double.NaN
                                // Holding before the frames makes the worker stop exactly at the clip start.
                                do! sendAcked (FootballEngine.LiveMatch.HoldAt(toTick start))

                                let scoreBefore = goals ()
                                let stopAt = toTick clip.EndSecond
                                let wall = Stopwatch.StartNew()
                                let mutable frame = 0
                                let mutable tick = max (toTick start) (liveTick ())
                                let mutable releasedTo = tick

                                // Each frame shows exactly one frame of match time once the viewer has caught up, so
                                // the clip runs at match speed however slow a capture is.
                                let firstTick = float tick

                                let step =
                                    float SimulationClock.defaultClock.SubTicksPerSecond / float opts.VideoFps

                                let master = $"{stem}-{clip.Name}-master.mkv"
                                use recorder = new FrameRecorder(opts.VideoFps, master, masterArgs)

                                // The sounds are made in the background the first time, and a clip does not open in silence.
                                let! audible = until (fun () -> track.Audible) (TimeSpan.FromSeconds 60.0) 5

                                if not audible then
                                    eprintfn "[video] warning: the ground was not heard before the clip began"

                                track.Start()

                                // Under the 64 poses the presentation stream keeps, so every frame of a chunk finds its pose.
                                let chunk = opts.VideoReleaseChunk * 1<subtick>

                                while frame < opts.VideoFrames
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
                                        releasedTo <- min stopAt (tick + chunk)
                                        do! sendAcked (FootballEngine.LiveMatch.HoldAt releasedTo)

                                    // The scene stamps each frame with the match time it drew, so the frame asked for is
                                    // known to be on its way before the presenter is asked for pixels.
                                    let! posed =
                                        until
                                            (fun () ->
                                                liveTick () >= tick
                                                && ViewerDiagnostics.submittedPresentationTick () >= target - 0.5)
                                            (TimeSpan.FromSeconds 10.0)
                                            1

                                    if not posed then
                                        eprintfn $"[video] warning: frame {frame} was not presented at tick {tick}"

                                    let! pixels = automation.Capture()
                                    recorder.Write pixels
                                    track.Advance(1.0 / float opts.VideoFps)
                                    frame <- frame + 1

                                track.Save(Path.ChangeExtension(master, ".wav"))
                                do! sendAcked (FootballEngine.LiveMatch.HoldAt MatchSession.maxTicks)
                                ViewerDiagnostics.pinPresentationTick None
                                ViewerDiagnostics.pinWindSeconds None

                                let output = $"{stem}-{clip.Name}.mp4"

                                if isGoalClip clip && goals () = scoreBefore then
                                    eprintfn $"[video] warning: no goal was scored while recording clip {clip.Name}"

                                printfn
                                    $"[video] clip {clip.Name}: {frame} frames at {opts.VideoFps} fps, captured in {wall.Elapsed.TotalSeconds:F1}s -> {output}"

                                if recorder.Finish() && not opts.VideoMasterOnly then
                                    Shots.encodeMaster output master
                    }

                // Fixed validation scenes: the same seed, match second and camera every run, so a change in the image is
                // a change in the renderer. Seconds ascend because a live match cannot be rewound.
                let viewerScenes (directory: string) =
                    task {
                        Directory.CreateDirectory directory |> ignore
                        ViewerDiagnostics.enableProfilingHud ()
                        ViewerDiagnostics.pinPresentationClock true
                        // Armed before navigation so the match is created held at tick 0; otherwise the runtime
                        // simulates until the first HoldAt below and the kickoff and goal scenes land in different modes.
                        MatchRuntime.armInitialHold 0<subtick>

                        let argument flag =
                            match opts.Args |> Array.tryFindIndex ((=) flag) with
                            | Some index when index + 1 < opts.Args.Length -> Some opts.Args[index + 1]
                            | _ -> None

                        // A showcase file carries its own shots, aimed at the row of recipe athletes it stands up. Pinned
                        // before the match opens so the row stands from the first presented frame.
                        let showcase = argument "--viewer-showcase" |> Option.map Path.GetFullPath
                        ViewerDiagnostics.pinShowcase showcase
                        do! openLiveMatch ()

                        // Scenes are the pitch alone, as the old surface grab was; a side panel would cover part of it.
                        dispatch (LiveMsg(LiveMsg.SelectManagerWorkspace None))
                        dispatch (LiveMsg(LiveMsg.SetCleanView true))

                        let standardScenes =
                            [ 1, "kickoff-tv", 1.0, ViewerCamera.Broadcast
                              3, "closeup-dribble", 95.0, ViewerCamera.CloseUp
                              2, "corner-behind-goal", 600.0, ViewerCamera.BehindGoal
                              6, "night-rain", 3000.0, ViewerCamera.Broadcast
                              4, "goal", float opts.ViewerGoalSecond, ViewerCamera.Touchline
                              // Minute 30 until pitch wear exists (F6): reaching minute 80 costs minutes per capture run.
                              5, "minute-30-above", 1800.0, ViewerCamera.Tactical ]
                            |> List.map Shots.standardStill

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
                            | None, Some path -> Shots.inspectionShots path
                            | None, None -> standardScenes
                            |> List.sortBy _.Second

                        match opts.Args |> Array.tryFindIndex ((=) "--viewer-stadium") with
                        | Some index when index + 1 < opts.Args.Length ->
                            let value = opts.Args[index + 1]

                            match value.Split(',') |> Array.map Int32.TryParse with
                            | [| true, seats; true, seed |] ->
                                ViewerDiagnostics.pinStadium (
                                    Some(FootballEngine.Domain.Stadium.forCapacity seed seats)
                                )
                            | _ -> eprintfn $"Ignoring --viewer-stadium '{value}': expected seats,seed."
                        | _ -> ()

                        let options = Text.Json.JsonWriterOptions(Indented = true)
                        use stream = new MemoryStream()
                        let writer = new Text.Json.Utf8JsonWriter(stream, options)
                        writer.WriteStartObject()
                        writer.WriteString("seed", string (defaultArg opts.MatchSeed 0UL))
                        writer.WriteNumber("framesPerScene", opts.ViewerSceneFrames)

                        let diag = automation.Diagnostics

                        match ViewerDiagnostics.adapterReport () with
                        | Some adapter ->
                            writer.WriteStartObject "adapter"
                            writer.WriteString("name", adapter.AdapterName)
                            writer.WriteString("backend", adapter.Backend)

                            if not (String.IsNullOrWhiteSpace diag.DriverDescription) then
                                writer.WriteString("driver", diag.DriverDescription)

                            writer.WriteBoolean("timestampQuery", adapter.TimestampQuery)
                            writer.WriteBoolean("textureCompressionBC", adapter.TextureCompressionBC)
                            writer.WriteBoolean("indirectFirstInstance", adapter.IndirectFirstInstance)
                            writer.WriteBoolean("float32Filterable", adapter.Float32Filterable)

                            match adapter.TimestampPeriodNs with
                            | Some period -> writer.WriteNumber("timestampPeriodNs", period)
                            | None -> writer.WriteNull "timestampPeriodNs"

                            writer.WriteEndObject()
                        | None ->
                            if not (String.IsNullOrWhiteSpace diag.AdapterName) then
                                writer.WriteStartObject "adapter"
                                writer.WriteString("name", diag.AdapterName)
                                writer.WriteString("backend", diag.Backend)

                                if not (String.IsNullOrWhiteSpace diag.DriverDescription) then
                                    writer.WriteString("driver", diag.DriverDescription)

                                writer.WriteEndObject()
                            else
                                writer.WriteNull "adapter"

                        writer.WriteStartObject "presenterPacing"
                        writer.WriteNumber("sampleCount", diag.Pacing.SampleCount)
                        writer.WriteNumber("medianMs", Math.Round(diag.Pacing.MedianMs, 3))
                        writer.WriteNumber("p95Ms", Math.Round(diag.Pacing.P95Ms, 3))
                        writer.WriteNumber("maxMs", Math.Round(diag.Pacing.MaxMs, 3))
                        writer.WriteNumber("lastMs", Math.Round(diag.Pacing.LastMs, 3))
                        writer.WriteEndObject()

                        writer.WriteStartArray "scenes"

                        let stills =
                            if recipeErrors.IsEmpty && (argument "--viewer-motion").IsNone then
                                scenes
                            else
                                []

                        for still in stills do
                            let number, name, second, camera =
                                still.Number, still.Name, still.Second, still.Camera
                            // Grass wind is the renderer's only clock input, so pinning it to the scene second keeps captures reproducible.
                            ViewerDiagnostics.pinWindSeconds (Some second)
                            // Holding first makes the worker stop exactly on the scene second instead of overshooting it.
                            let tick =
                                int (Math.Round(second * float SimulationClock.defaultClock.SubTicksPerSecond))
                                * 1<subtick>

                            do! sendAcked (FootballEngine.LiveMatch.HoldAt tick)

                            if liveTick () < tick then
                                do! skipToTick tick

                            dispatch (LiveMsg(LiveMsg.SelectViewerCamera camera))
                            ViewerDiagnostics.pinCamera still.Lens
                            ViewerDiagnostics.pinSubject (still.Subject |> Option.map (fun who -> $"{who}:{name}"))
                            ViewerDiagnostics.pinSky (ValueSome(struct (still.Night, still.Rain)))
                            do! Task.Delay 1500
                            ViewerDiagnostics.beginWindow ()

                            let! _ =
                                until
                                    (fun () -> ViewerDiagnostics.windowFrames () >= opts.ViewerSceneFrames)
                                    (TimeSpan.FromSeconds 120.0)
                                    25

                            let average = ViewerDiagnostics.windowAverage ()
                            ViewerDiagnostics.endWindow ()
                            let file = $"scene{number}-{name}.png"
                            do! automation.CaptureTo(Path.Combine(directory, file))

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
                                writer.WriteBoolean("gpuTimingAvailable", stats.GpuTotalMs.IsSome)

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

                        match argument "--viewer-motion" with
                        | None -> ()
                        | Some path ->
                            for sequence in Shots.motionSequences path do
                                do! sendAcked (FootballEngine.LiveMatch.HoldAt(toTick sequence.Second))

                                if liveTick () < toTick sequence.Second then
                                    do! skipTo sequence.Second

                                ViewerDiagnostics.pinSubject (Some $"{sequence.Subject}:{sequence.Name}")
                                ViewerDiagnostics.pinCamera (Some sequence.Camera)
                                do! Task.Delay 800
                                let first = float (liveTick ())

                                let step =
                                    float SimulationClock.defaultClock.SubTicksPerSecond
                                    / float sequence.FramesPerSecond

                                // Under the 64 poses the presentation stream keeps, so every frame finds its pose.
                                let chunk = 30
                                let mutable released = int first

                                for frame = 0 to sequence.Frames - 1 do
                                    let target = first + float (frame + 1) * step
                                    let tick = int (ceil (target - 1e-6))
                                    ViewerDiagnostics.pinPresentationTick (Some target)

                                    ViewerDiagnostics.pinWindSeconds (
                                        Some(target / float SimulationClock.defaultClock.SubTicksPerSecond)
                                    )

                                    if tick > released then
                                        released <- tick + chunk
                                        do! sendAcked (FootballEngine.LiveMatch.HoldAt(released * 1<subtick>))

                                    let! posed =
                                        until
                                            (fun () ->
                                                int (liveTick ()) >= tick
                                                && ViewerDiagnostics.submittedPresentationTick () >= target - 0.5)
                                            (TimeSpan.FromSeconds 10.0)
                                            1

                                    if not posed then
                                        eprintfn $"[motion] warning: {sequence.Name} frame {frame} was not presented"

                                    do! automation.CaptureTo(Path.Combine(directory, $"{sequence.Name}-{frame:D3}.png"))

                                ViewerDiagnostics.pinPresentationTick None
                                ViewerDiagnostics.pinSubject None
                                printfn $"[motion] {sequence.Name}: {sequence.Frames} frames from {sequence.Second}s"

                        ViewerDiagnostics.pinCamera None
                        ViewerDiagnostics.pinSubject None
                        ViewerDiagnostics.pinSky ValueNone
                        ViewerDiagnostics.pinWindSeconds None
                        writer.WriteEndObject()
                        writer.Flush()
                        File.WriteAllBytes(Path.Combine(directory, "stats.json"), stream.ToArray())
                        do! sendAcked (FootballEngine.LiveMatch.HoldAt MatchSession.maxTicks)
                    }

                // The live match from kickoff to full time at normal speed, in the default key-moments mode.
                let liveFull (output: string) =
                    task {
                        do! openLiveMatch ()
                        let fps = max 15 opts.VideoFps
                        printfn $"[video-live-full] recording the presented frames at {fps} fps -> {output}"

                        use recorder = new FrameRecorder(fps, output, realtimeArgs)
                        let wall = Stopwatch.StartNew()
                        let maxDuration = TimeSpan.FromMinutes 8.0
                        let mutable pausedSince: Stopwatch option = None
                        let mutable lastLogSec = -10.0

                        // Half time and key moments pause the match; a recording would otherwise wait on them forever.
                        let watch () =
                            let current = live ()

                            if wall.Elapsed.TotalSeconds - lastLogSec >= 10.0 then
                                lastLogSec <- wall.Elapsed.TotalSeconds

                                let text =
                                    current
                                    |> Option.map (fun l ->
                                        $"{l.Clock.DisplayMinute}' ({fst l.Score}-{snd l.Score}) {l.Status}")
                                    |> Option.defaultValue "no-live"

                                printfn $"[video-live-full] t={wall.Elapsed.TotalSeconds:F0}s match={text}"

                            match current |> Option.map _.Status with
                            | Some(FootballEngine.LiveMatch.HalfTime)
                            | Some(FootballEngine.LiveMatch.KeyMomentStop _) ->
                                match pausedSince with
                                | None -> pausedSince <- Some(Stopwatch.StartNew())
                                | Some paused when paused.Elapsed >= TimeSpan.FromSeconds 1.8 ->
                                    sendLive FootballEngine.LiveMatch.ResumeMatch
                                    pausedSince <- None
                                | _ -> ()
                            | _ -> pausedSince <- None

                            not (ended ()) && wall.Elapsed < maxDuration

                        do! recordRealtime automation recorder fps Int32.MaxValue watch

                        // Hold briefly on the final whistle so the full-time scoreboard is readable.
                        do! recordRealtime automation recorder fps (2 * fps) (fun () -> true)

                        recorder.Finish() |> ignore
                        printfn $"[video-live-full] finished in {wall.Elapsed.TotalSeconds:F1}s -> {output}"
                    }

                let writeContacts () =
                    match rerunEvents () with
                    | Ok events ->
                        let lines =
                            events
                            |> List.choose (fun event ->
                                match event.Data with
                                | EventData.PhysicalContact record ->
                                    match record.ActionKind with
                                    | ValueSome kind ->
                                        Some
                                            $"{secondOf event.Tick} {kind} actor={record.Actor} other={record.Other} ball={record.BallTouched} support={record.SupportAfter}"
                                    | ValueNone -> None
                                | EventData.PlayerDown(player, _) -> Some $"{secondOf event.Tick} Down actor={player}"
                                | _ -> None)

                        File.WriteAllLines(Path.Combine(opts.Dir, "contacts.txt"), lines)
                        printfn $"[video] {lines.Length} contacts written to contacts.txt"
                    | Error error -> eprintfn $"[video] the recorded execution could not be re-run: {error}"

                let setPieceFlow () =
                    task {
                        let! played = playMatch ()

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
                                    | EventData.Goal _ -> Some(secondOf event.Tick)
                                    | _ -> None)

                            let events =
                                match rerunEvents () with
                                | Ok events ->
                                    printfn $"[video] goals at match seconds (summary) {goalTicks summaryEvents}"
                                    printfn $"[video] goals at match seconds (re-run) {goalTicks events}"

                                    if goalTicks events <> goalTicks summaryEvents then
                                        eprintfn
                                            "[video] warning: the re-run's goals differ from the played fixture's goals"

                                    events
                                | Error error ->
                                    eprintfn $"[video] the recorded execution could not be re-run: {error}"
                                    []

                            let clips, missing =
                                Shots.setPieceClips
                                    events
                                    opts.VideoTailSeconds
                                    opts.VideoCamera
                                    opts.VideoSetPiecesKinds

                            let stem = Path.GetFileNameWithoutExtension(videoBase ())

                            let lines =
                                [ for clip in clips do
                                      yield
                                          $"{stem}-{clip.Clip.Name}.mp4 {clip.Clip.StartSecond} {clip.Clip.EndSecond} {clip.Kind} {clip.Side} {clip.Award} {clip.Completion}"

                                  for kind in missing do
                                      yield $"missing {kind}" ]

                            File.WriteAllLines(Path.Combine(opts.Dir, "setpieces.txt"), lines)

                            for line in lines do
                                printfn $"[video] {line}"

                            do! recordClips (clips |> List.map _.Clip)

                            // A set-piece run can also carry the goal flags; the goal clips then come from the same played match.
                            if opts.VideoFindGoals || opts.VideoGoals then
                                let found = findGoals ()

                                if opts.VideoGoals && not found.IsEmpty then
                                    do! recordClips (goalClips found)
                    }

                let pageFlow () =
                    task {
                        let mutable idx = 1
                        let mutable failures = 0

                        let still (name: string) =
                            task {
                                // A page asks for its faces when it first shows, and they arrive a moment later.
                                let! _ =
                                    until FootballEngine.Client.Match3D.Portraits.settled (TimeSpan.FromSeconds 10.0) 25

                                let! _ = automation.NextFrame()
                                let file = Path.Combine(opts.Dir, $"%02d{idx}_{name}.png")
                                do! automation.CaptureTo file
                                idx <- idx + 1
                                return file
                            }

                        for page in opts.Pages do
                            let route =
                                match page with
                                | Route.Match(_, phase) ->
                                    match liveRoute page with
                                    | Route.Match(id, _) -> Route.Match(id, phase)
                                    | route -> route
                                | Route.Club _ ->
                                    match (state ()).Mode with
                                    | InGame(gs, _) -> Route.Club gs.UserClubId
                                    | _ -> page
                                | Route.Country _ ->
                                    match (state ()).Mode with
                                    | InGame(gs, _) -> Route.Country gs.PrimaryCountry
                                    | _ -> page
                                | Route.Competition _ ->
                                    match (state ()).Mode with
                                    | InGame(gs, _) -> Route.Competition(SimHelpers.primaryLeagueId gs)
                                    | _ -> page
                                | Route.Player _ ->
                                    match (state ()).Mode with
                                    | InGame(gs, _) ->
                                        GameState.getUserSquad gs
                                        |> List.tryHead
                                        |> Option.map (fun player -> Route.Player player.Id)
                                        |> Option.defaultValue page
                                    | _ -> page
                                | _ -> page

                            // The live page creates the match runtime on arrival; the others are plain pages.
                            let isLive =
                                match route with
                                | Route.Match(_, MatchPhase.Live) -> true
                                | _ -> false

                            dispatch (Navigate route)

                            let! arrived =
                                automation.WaitUntil(
                                    (fun model -> model.Navigation.Current = route),
                                    TimeSpan.FromSeconds 15.0
                                )

                            if not arrived then
                                eprintfn "[shots] %A did not become current" route
                                failures <- failures + 1
                            else
                                if opts.SetupCountries && route = Route.Setup then
                                    dispatch (SetupMsg(GoToStep CountrySelection))

                                do!
                                    Task.Delay(
                                        if opts.InspectMatch then
                                            min opts.SettleMs 4500
                                        else
                                            opts.SettleMs
                                    )

                                // A wheel turn over the page centre, as a reader would scroll, to review below the fold.
                                if opts.ScrollY > 0 && not isLive then
                                    automation.Scroll(
                                        width / 2f,
                                        height / 2f,
                                        -(float32 opts.ScrollY) / Fenix.Controls.ScrollContainer.wheelStep
                                    )

                                    let! _ = automation.NextFrame()
                                    do! Task.Delay 300

                                if isLive then
                                    let! _ =
                                        automation.WaitUntil(
                                            (fun model -> model.Match.Live.IsSome),
                                            TimeSpan.FromSeconds 60.0
                                        )

                                    do! waitForPitch ()

                                if opts.InspectMatch && isLive then
                                    dispatch (
                                        LiveMsg(LiveMsg.SelectIntelligenceWorkspace FootballEngine.LiveMatch.Events)
                                    )

                                    do! Task.Delay(max 250 (opts.SettleMs - 4500))

                                // Plays the live match forward to a minute, so panels that fill up during play can be reviewed full.
                                match isLive, opts.Args |> Array.tryFindIndex ((=) "--match-minute") with
                                | true, Some index when index + 1 < opts.Args.Length ->
                                    let target =
                                        int opts.Args[index + 1]
                                        * 60
                                        * SimulationClock.defaultClock.SubTicksPerSecond
                                        * 1<subtick>

                                    sendLive (FootballEngine.LiveMatch.SkipAhead target)

                                    // A seek simulates every skipped tick; wait for the clock to arrive rather than guess a delay.
                                    let! _ = until (fun () -> liveTick () >= target) (TimeSpan.FromSeconds 60.0) 250
                                    do! Task.Delay 1500
                                | _ -> ()

                                // Opens one side panel of the live match so each workspace can be reviewed on its own.
                                match isLive, opts.Args |> Array.tryFindIndex ((=) "--match-workspace") with
                                | true, Some index when index + 1 < opts.Args.Length ->
                                    let workspace =
                                        match opts.Args[index + 1] with
                                        | "tactics" -> Some FootballEngine.LiveMatch.Tactics
                                        | "players" -> Some FootballEngine.LiveMatch.Players
                                        | "subs" -> Some FootballEngine.LiveMatch.Substitutions
                                        | "none" -> None
                                        | _ -> Some FootballEngine.LiveMatch.Overview

                                    dispatch (LiveMsg(LiveMsg.SelectManagerWorkspace workspace))
                                    do! Task.Delay 400
                                | _ -> ()

                                let! file = still (routeName route)
                                printfn "[shots] %A -> %s" page file

                                // The editor's start page alone hides almost all of it; walk the authoring journey
                                // (copy a base country, edit a club and its squad, publish) so every screen is reviewable.
                                if page = Route.ModEditor then
                                    ModEditorPackage.draftsEnabled <- false

                                    let editor msg = dispatch (ModEditorMsg msg)

                                    let shot (name: string) =
                                        task {
                                            do! Task.Delay opts.SettleMs
                                            let! stepFile = still $"ModEditor_{name}"
                                            printfn "[shots] ModEditor %s -> %s" name stepFile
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

                        return failures
                    }

                // The flows are exclusive and chosen in the order the old runner chose them.
                let finding = opts.VideoFindGoals || opts.VideoGoals

                if opts.ViewerScenesDir.IsSome then
                    do! viewerScenes opts.ViewerScenesDir.Value
                    return 0
                elif opts.VideoLiveFull && opts.VideoPath.IsSome then
                    do! liveFull opts.VideoPath.Value
                    return 0
                elif opts.VideoSetPieces then
                    do! setPieceFlow ()
                    return 0
                elif finding then
                    let! played = playMatch ()

                    if not played then
                        eprintfn "[video] the match could not be played"
                        return 1
                    else
                        let found = findGoals ()

                        if opts.VideoContacts then
                            writeContacts ()

                        if opts.VideoGoals && not found.IsEmpty then
                            do! recordClips (goalClips found)

                        return 0
                elif not opts.VideoGoalsAt.IsEmpty then
                    let! played = playMatch ()

                    if not played then
                        eprintfn "[video] the match could not be played"
                        return 1
                    else
                        do! recordClips (goalClips opts.VideoGoalsAt)
                        return 0
                elif opts.VideoPath.IsSome then
                    let! played = playMatch ()

                    if not played then
                        eprintfn "[video] the match could not be played"
                        return 1
                    else
                        // One continuous capture of the replay from kickoff, a frame every `VideoStep` ms.
                        do! openReplayAt 0 false opts.VideoCamera

                        use recorder =
                            new FrameRecorder(
                                opts.VideoFps,
                                opts.VideoPath.Value,
                                "-c:v libx264 -crf 14 -pix_fmt yuv420p"
                            )

                        let mutable frame = 0

                        while frame < opts.VideoFrames do
                            let! pixels = automation.Capture()
                            recorder.Write pixels
                            frame <- frame + 1
                            do! Task.Delay opts.VideoStep

                        recorder.Finish() |> ignore
                        printfn $"[video] {frame} frames, encoded at {opts.VideoFps} fps"
                        return 0
                else
                    let! failures = pageFlow ()
                    return (if failures = 0 then 0 else 1)
        }

    /// `presented` is the 3D scene's count of frames drawn from a bound match; the runner waits on it before it
    /// captures the pitch. `track` is what the scene plays its match into, for the clips that keep their sound.
    let run
        (ctx: Shots.Context)
        (track: SoundTrack)
        (presented: unit -> int64)
        : (Automation<State, Msg> -> Task<int>) =
        fun automation -> script ctx track presented automation
