#nowarn "9" "51"

namespace FootballEngine.Client.Match3D

open System
open System.Collections.Generic
open FootballEngine
open FootballEngine.AppTypes
open FootballEngine.Client.Views.Components
open FootballEngine.Core.Match
open FootballEngine.LiveMatch
open FootballEngine.Client.Animation
open Fenix.Gpu
open Microsoft.FSharp.NativeInterop

module private PitchStadium =
    let ofFixture (fixture: FootballEngine.LiveMatch.FixtureContext) =
        let home = fixture.Home

        StadiumIdentity.create home.Stadium home.PrimaryColor home.SecondaryColor home.Locals

type private PitchBindingState =
    { Binding: MatchPitchBinding
      Stream: MatchPresentationStream
      HudStats: MatchHudStats
      HomeNames: string array
      AwayNames: string array
      HomeIds: PlayerId array
      AwayIds: PlayerId array
      HomeStarterCount: int
      AwayStarterCount: int }

module private PitchBindingState =
    let create (binding: MatchPitchBinding) (stream: MatchPresentationStream) : PitchBindingState =
        let home = binding.Fixture.HomeLineup.Players
        let away = binding.Fixture.AwayLineup.Players

        { Binding = binding
          Stream = stream
          HudStats = binding.HudStats
          HomeNames = home |> Array.map _.Name
          AwayNames = away |> Array.map _.Name
          HomeIds = home |> Array.map (fun player -> player.Id)
          AwayIds = away |> Array.map (fun player -> player.Id)
          HomeStarterCount = binding.Fixture.HomeLineup.StarterCount
          AwayStarterCount = binding.Fixture.AwayLineup.StarterCount }

    let project (state: PitchBindingState) (snapshot: FootballEngine.Core.Match.Replay.ReplaySnapshot) : RenderFrame =
        let time =
            float snapshot.Tick / float SimulationClock.defaultClock.SubTicksPerSecond

        MatchProjection.project
            state.HomeNames
            state.AwayNames
            state.HomeIds
            state.AwayIds
            state.HomeStarterCount
            state.AwayStarterCount
            state.Binding.Fixture.Home.ClubId
            state.Binding.Fixture.Away.ClubId
            state.Binding.Fixture.Home.Name
            state.Binding.Fixture.Away.Name
            (Some state.Binding.Fixture.CompetitionName)
            snapshot
            time

type private PitchProjectionCache() =
    let mutable first = None
    let mutable second = None
    let mutable fixture = None

    member _.Project(state: PitchBindingState, snapshot: FootballEngine.Core.Match.Replay.ReplaySnapshot) =
        if
            not (
                fixture
                |> Option.exists (fun source -> obj.ReferenceEquals(source, state.Binding.Fixture))
            )
        then
            first <- None
            second <- None
            fixture <- Some state.Binding.Fixture

        match first, second with
        | Some(source, frame), _ when obj.ReferenceEquals(source, snapshot) -> frame
        | _, Some(source, frame) when obj.ReferenceEquals(source, snapshot) -> frame
        | _ ->
            let frame = PitchBindingState.project state snapshot
            first <- second
            second <- Some(snapshot, frame)
            frame

/// The 3D match as a Fenix scene: the presenter calls Render once per frame with its encoder and scene texture, and
/// the Fenix UI composes the match dock and panels over it. The scene owns sampling the live presentation stream,
/// motion evaluation and the fixture's dress; the stadium renderer owns the GPU work.
[<Sealed>]
type StadiumScene(gpu: GpuDevice, assetDirectory: string, sound: FootballEngine.Client.Audio.MatchSound option) =
    let mutable renderer: WebGpuStadiumRenderer option = None
    let mutable failure: string option = None
    let mutable state: PitchBindingState option = None
    let mutable camera = ViewerCamera.Broadcast
    let mutable readPlay = false
    let mutable showFps = true
    let mutable showPitchControl = false
    let mutable covered: unit -> MatchHudInsets = fun () -> MatchHudInsets.zero
    let cache = PitchProjectionCache()
    let mutable evaluator: MotionPaletteEvaluator option = None

    let mutable dressed: (FootballEngine.LiveMatch.FixtureContext * string option * FixtureDress) option =
        None

    let mutable showcased: (string * Showcase option) option = None
    let mutable presentedFrames = 0L

    // Every event the stream has published for this match, kept by id: a seek clears the stream and replays events,
    // and the reading must neither lose the move in progress nor count a pass twice.
    let readingEvents = ResizeArray<FootballEngine.Core.Match.MatchEvent>()
    let readingSeen = HashSet<MatchEventId>()
    let mutable readingSequence = 0UL
    let mutable readingRuntime: MatchRuntimeId option = None

    // The scene texture is sRGB: the HDR output pass writes linear light and the hardware encodes it, as it did for
    // the sRGB window surface of the standalone viewer.
    let targetFormat = TextureFormat.RGBA8UnormSrgb

    let showcase (catalogue: DressCatalogue) =
        match ViewerDiagnostics.showcasePin (), showcased with
        | None, _ -> None
        | Some path, Some(loaded, value) when loaded = path -> value
        | Some path, _ ->
            let value =
                match Showcase.load catalogue path with
                | Ok value -> Some value
                | Error message ->
                    Diagnostics.Trace.WriteLine($"Showcase ignored: {message}")
                    None

            showcased <- Some(path, value)
            value

    let currentFrame state =
        let sample =
            match ViewerDiagnostics.presentationTickPin () with
            | Some tick -> state.Stream.SampleAt tick
            | None -> state.Stream.Sample(ViewerDiagnostics.presentationTimestamp ())

        match sample with
        | None -> None
        | Some(Hold pose) ->
            Some(
                cache.Project(state, pose.Snapshot),
                { Tick = int pose.Tick
                  Fraction = 0.0f }
            )
        | Some(Between(first, second, t)) ->
            let left = cache.Project(state, first.Snapshot)
            let right = cache.Project(state, second.Snapshot)
            let dt = right.TimeSeconds - left.TimeSeconds

            let time =
                MotionTime.ofTicks (float first.Tick + float (second.Tick - first.Tick) * t)

            Some(MatchInterp.hermite left right t dt, time)

    let readingOf (state: PitchBindingState) (frame: RenderFrame) (time: MotionTime) =
        if readingRuntime <> Some state.Binding.RuntimeId then
            readingEvents.Clear()
            readingSeen.Clear()
            readingSequence <- 0UL
            readingRuntime <- Some state.Binding.RuntimeId

        for item in state.Stream.ReadEventsAfter readingSequence do
            readingSequence <- item.Sequence

            if readingSeen.Add item.Id then
                readingEvents.Add item.Event

        let sides = frame.Players |> Array.map (fun p -> p.Id, p.IsHome) |> dict

        let isHome id =
            match sides.TryGetValue id with
            | true, home -> Some home
            | _ -> None

        PlayReading.view isHome readingEvents (float time.Tick + float time.Fraction)

    // Asset loading takes a moment, so the renderer is built on the first frame that has a match, not at startup.
    let ensureRenderer width height =
        match renderer, failure with
        | Some active, _ -> Some active
        | None, Some _ -> None
        | None, None ->
            try
                let created =
                    new WebGpuStadiumRenderer(gpu, targetFormat, width, height, assetDirectory)

                renderer <- Some created
                Some created
            with error ->
                failure <- Some error.Message
                ViewerDiagnostics.reportStartupFailure error.Message
                Diagnostics.Trace.WriteLine($"WebGPU match viewer could not initialize: {error}")
                None

    let evaluatorFor (active: WebGpuStadiumRenderer) =
        match evaluator with
        | Some value -> Some value
        | None ->
            match
                MotionMatcher.Create(
                    active.MotionDatabase,
                    active.CharacterRig,
                    AnimationConfig.defaultConfig,
                    MatchingConfig.defaultConfig
                )
            with
            | Ok matcher ->
                let value =
                    MotionPaletteEvaluator(active.CharacterRig, AnimationConfig.defaultConfig, matcher)

                evaluator <- Some value
                Some value
            | Error message ->
                // A motion database that does not fit the rig is a broken install, not a match to show.
                failure <- Some message
                Diagnostics.Trace.WriteLine($"The match viewer has no motion: {message}")
                None

    // Without a match the scene target still has to hold a defined picture for the UI to compose over.
    let clear (frame: SceneFrame) =
        let pass =
            frame.Encoder.BeginRenderPass(
                "empty scene",
                ColorAttachment.clear frame.Target.View 0.0 0.0 0.0 1.0,
                ValueNone
            )

        pass.End()

    let render (frame: SceneFrame) =
        match state with
        | None -> false
        | Some state ->
            match
                ensureRenderer frame.Width frame.Height
                |> Option.bind (fun active ->
                    evaluatorFor active |> Option.map (fun evaluator -> struct (active, evaluator)))
            with
            | None -> false
            | Some(struct (active, activeEvaluator)) ->
                active.SetCamera camera
                active.SetShowFps showFps
                active.SetShowPitchControl showPitchControl

                let covered = covered ()

                active.SetHudInsets
                    { Right = covered.Right * float32 frame.Width
                      Bottom = covered.Bottom * float32 frame.Height }

                active.SetStadium(PitchStadium.ofFixture state.Binding.Fixture)
                active.SetSky(MatchSky.shown state.Binding.Fixture.Environment)

                let dress =
                    match dressed with
                    | Some(fixture, pin, dress) when
                        obj.ReferenceEquals(fixture, state.Binding.Fixture)
                        && pin = ViewerDiagnostics.showcasePin ()
                        ->
                        dress
                    | _ ->
                        let fixture = state.Binding.Fixture
                        let dress = MatchDress.ofFixture active.Dress fixture

                        let dress =
                            showcase active.Dress
                            |> Option.fold (fun dress row -> Showcase.dress row fixture dress) dress

                        dressed <- Some(state.Binding.Fixture, ViewerDiagnostics.showcasePin (), dress)
                        dress

                match currentFrame state with
                | None -> false
                | Some(renderFrame, time) ->
                    let renderFrame =
                        showcase active.Dress
                        |> Option.fold (fun frame row -> Showcase.stand row state.Binding.Fixture frame) renderFrame

                    active.Embody(dress, renderFrame, activeEvaluator.Bodies)

                    let evaluated =
                        state.Stream.WithMotionReadLock(
                            activeEvaluator.RigHash,
                            (fun source ->
                                let source =
                                    showcase active.Dress
                                    |> Option.fold
                                        (fun source row -> Showcase.motion row state.Binding.Fixture source)
                                        source

                                activeEvaluator.Evaluate(source, renderFrame, time)),
                            false
                        )

                    if not evaluated then
                        false
                    else
                        let reading =
                            if readPlay then
                                Some(readingOf state renderFrame time)
                            else
                                None

                        let presented =
                            active.Render(
                                frame.Encoder,
                                frame.Target.View,
                                frame.Width,
                                frame.Height,
                                dress,
                                renderFrame,
                                activeEvaluator.Palettes,
                                activeEvaluator.Places,
                                activeEvaluator.Ball,
                                state.HudStats,
                                reading
                            )

                        if presented then
                            presentedFrames <- presentedFrames + 1L
                            sound |> Option.iter _.Show(renderFrame, active.SoundPlace)
                            ViewerDiagnostics.noteSubmittedTick (float time.Tick + float time.Fraction)

                        presented

    /// Shows the match a runtime publishes, or nothing. Rebinding the same runtime and fixture only updates the HUD.
    member _.Bind(binding: MatchPitchBinding option) =
        state <-
            match binding with
            | Some binding ->
                match state with
                | Some previous when
                    previous.Binding.RuntimeId = binding.RuntimeId
                    && obj.ReferenceEquals(previous.Binding.Fixture, binding.Fixture)
                    ->
                    Some
                        { previous with
                            Binding = binding
                            HudStats = binding.HudStats }
                | _ ->
                    // Warm the stadium geometry and CPU viewer assets in the background as soon as a match is bound.
                    ViewerAssets.prefetch assetDirectory
                    StadiumPrefetch.request assetDirectory (PitchStadium.ofFixture binding.Fixture)
                    sound |> Option.iter _.Prepare()

                    MatchRuntime.presentationStream binding.RuntimeId
                    |> Option.map (PitchBindingState.create binding)
            | None ->
                sound |> Option.iter _.Rest()
                None

    member _.SetCamera(mode: ViewerCamera) = camera <- mode
    member _.SetReadPlay(enabled: bool) = readPlay <- enabled
    member _.SetShowFps(enabled: bool) = showFps <- enabled
    member _.SetShowPitchControl(enabled: bool) = showPitchControl <- enabled
    /// What the page covers of the picture on the right and at the bottom, as shares of its size. Asked on every frame:
    /// a window changes size while the match stands still.
    member _.SetCovered(shares: unit -> MatchHudInsets) = covered <- shares

    member _.SetVolume(volume: float, crowd: float) =
        sound |> Option.iter _.SetVolume(volume, crowd)

    member _.IsBound = state.IsSome
    member _.PresentedFrames = presentedFrames
    member _.Failure = failure

    interface ISceneRenderer with
        member _.TargetFormat = targetFormat
        member _.WantsNextFrame = state.IsSome

        member _.Render(frame) =
            if frame.Width > 0 && frame.Height > 0 && not (render frame) then
                // A seek or a key-moment replay empties the stream for a moment; the scene texture persists between
                // frames, so the last picture stays up, as the standalone viewer's window kept its last present.
                if state.IsNone || presentedFrames = 0L then
                    clear frame

    interface IDisposable with
        member _.Dispose() =
            renderer |> Option.iter (fun active -> (active :> IDisposable).Dispose())
            renderer <- None
            sound |> Option.iter (fun playing -> (playing :> IDisposable).Dispose())

module StadiumScene =
    /// The statistics live in the side panel; the pitch carries only the scoreboard, the carrier and the map.
    let hudStats (live: LiveMatchState) =
        let fixture = live.Fixture
        let home, away = MatchDress.kitOf fixture.Home, MatchDress.kitOf fixture.Away
        let struct (homeColour, awayColour) = MatchDress.sideColours home away

        { HomeShortName = fixture.Home.ShortName
          AwayShortName = fixture.Away.ShortName
          Period = live.Clock.Period
          HomeColor = MatchDress.packed homeColour
          AwayColor = MatchDress.packed awayColour
          HomeKit = home
          AwayKit = away
          Clock = BroadcastClock.fromLiveClock live.Clock }

    let binding (runtimeId: MatchRuntimeId) (live: LiveMatchState) : MatchPitchBinding =
        { RuntimeId = runtimeId
          Fixture = live.Fixture
          HudStats = hudStats live }
