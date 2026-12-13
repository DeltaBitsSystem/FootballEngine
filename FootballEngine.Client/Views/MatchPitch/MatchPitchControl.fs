namespace FootballEngine.Client.Views.MatchPitch

open System
open System.Diagnostics
open Avalonia
open Avalonia.Controls
open Avalonia.FuncUI.Builder
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Types
open FootballEngine
open FootballEngine.AppTypes
open FootballEngine.Client.Views.Components
open FootballEngine.Client.Match3D
open FootballEngine.Core.Match
open FootballEngine.LiveMatch
open FootballEngine.Client.Animation

/// The club id seeds the layout, so a club plays every home match in the same ground.
module private PitchStadium =
    let ofFixture (fixture: FootballEngine.LiveMatch.FixtureContext) =
        let home = fixture.Home

        StadiumIdentity.create
            home.Reputation
            (defaultArg home.LeagueLevel 2)
            (int home.ClubId)
            home.PrimaryColor
            home.SecondaryColor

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

type MatchPitchControl() as this =
    inherit Control()

    static let bindingProperty =
        AvaloniaProperty.Register<MatchPitchControl, MatchPitchBinding option>("Binding", None)

    static let cameraProperty =
        AvaloniaProperty.Register<MatchPitchControl, ViewerCamera>("Camera", ViewerCamera.Broadcast)

    static let rightOverlayWidthProperty =
        AvaloniaProperty.Register<MatchPitchControl, float>("RightOverlayWidth", 0.0)

    static let readPlayProperty =
        AvaloniaProperty.Register<MatchPitchControl, bool>("ReadPlay", false)

    let mutable worker
        : RenderWorker<PixelRect * ViewerCamera * PitchBindingState option * int * bool, WebGpuStadiumRenderer> option =
        None

    let mutable state: PitchBindingState option = None
    let mutable presentation: PresentationLoop option = None

    let mutable firstPresented =
        Threading.Tasks.TaskCompletionSource<unit>(Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously)

    let currentFrame (cache: PitchProjectionCache) state =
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

    let publishLayout () =
        let visibleState = if this.IsEffectivelyVisible then state else None

        let overlayPx =
            if this.RightOverlayWidth <= 0.0 then
                0
            else
                match TopLevel.GetTopLevel(this) with
                | null -> int (Math.Round this.RightOverlayWidth)
                | topLevel -> int (Math.Round(this.RightOverlayWidth * topLevel.RenderScaling))

        worker
        |> Option.iter (fun active ->
            active.Publish(MatchPitchNative.bounds this, this.Camera, visibleState, overlayPx, this.ReadPlay))

    static member BindingProperty = bindingProperty
    static member CameraProperty = cameraProperty
    static member RightOverlayWidthProperty = rightOverlayWidthProperty
    static member ReadPlayProperty = readPlayProperty

    member this.ReadPlay
        with get () = this.GetValue readPlayProperty
        and set value = this.SetValue(readPlayProperty, value) |> ignore

    member this.Camera
        with get () = this.GetValue cameraProperty
        and set value = this.SetValue(cameraProperty, value) |> ignore

    member this.RightOverlayWidth
        with get () = this.GetValue rightOverlayWidthProperty
        and set value = this.SetValue(rightOverlayWidthProperty, value) |> ignore

    member this.Binding
        with get () = this.GetValue bindingProperty
        and set value = this.SetValue(bindingProperty, value) |> ignore

    override this.OnPropertyChanged change =
        base.OnPropertyChanged change

        if
            change.Property = cameraProperty
            || change.Property = rightOverlayWidthProperty
            || change.Property = readPlayProperty
        then
            publishLayout ()

        if change.Property = bindingProperty then
            let mutable changed = true

            state <-
                match this.Binding with
                | Some binding ->
                    match state with
                    | Some previous when
                        previous.Binding.RuntimeId = binding.RuntimeId
                        && obj.ReferenceEquals(previous.Binding.Fixture, binding.Fixture)
                        ->
                        changed <- previous.HudStats <> binding.HudStats

                        Some
                            { previous with
                                Binding = binding
                                HudStats = binding.HudStats }
                    | _ ->
                        // Warm both the stadium geometry and CPU viewer assets in the background as soon as the match is bound.
                        ViewerAssets.prefetch MatchPitchNative.assetDirectory
                        StadiumPrefetch.request MatchPitchNative.assetDirectory (PitchStadium.ofFixture binding.Fixture)

                        MatchRuntime.presentationStream binding.RuntimeId
                        |> Option.map (PitchBindingState.create binding)
                | None -> None

            if changed then
                publishLayout ()

    override this.OnAttachedToVisualTree args =
        base.OnAttachedToVisualTree args

        firstPresented <-
            Threading.Tasks.TaskCompletionSource<unit>(
                Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously
            )

        let ready = firstPresented

        try
            match TopLevel.GetTopLevel(this), MatchPitchNative.rendererFactory this with
            | null, _
            | _, None -> ()
            | topLevel, Some create ->
                let cache = PitchProjectionCache()

                let mutable evaluator: MotionPaletteEvaluator option = None

                let mutable dressed: (FootballEngine.LiveMatch.FixtureContext * string option * FixtureDress) option =
                    None

                let mutable showcased: (string * Showcase option) option = None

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
                // Asset review moves the pinned lens and swaps the showcase while paused on one frame; both belong to the key.
                let mutable lastPresented
                    : (PixelRect *
                      ViewerCamera *
                      ViewerCameraFrame option *
                      string option *
                      int *
                      MatchRuntimeId *
                      MotionTime *
                      MatchHudStats *
                      bool) voption =
                    ValueNone

                // Every event the stream has published for this match, kept by id: a seek clears the stream and
                // replays events, and the reading must neither lose the move in progress nor count a pass twice.
                let readingEvents = ResizeArray<FootballEngine.Core.Match.MatchEvent>()
                let readingSeen = Collections.Generic.HashSet<MatchEventId>()
                let mutable readingSequence = 0UL
                let mutable readingRuntime: MatchRuntimeId option = None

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

                let render
                    (renderer: WebGpuStadiumRenderer)
                    ((bounds: PixelRect), camera, state, rightOverlayPx, readPlay)
                    =
                    // Reuse the renderer's validated rig instead of decoding the entire player again on the UI thread.
                    let activeEvaluator =
                        match evaluator with
                        | Some value -> value
                        | None ->
                            let matcher =
                                match
                                    MotionMatcher.Create(
                                        renderer.MotionDatabase,
                                        renderer.CharacterRig,
                                        AnimationConfig.defaultConfig,
                                        MatchingConfig.defaultConfig
                                    )
                                with
                                | Ok matcher -> Some matcher
                                | Error message ->
                                    // A database that does not fit the rig leaves the procedural body rather than no players.
                                    Diagnostics.Trace.WriteLine($"Motion matching disabled: {message}")
                                    None

                            let value =
                                MotionPaletteEvaluator(renderer.CharacterRig, AnimationConfig.defaultConfig, matcher)

                            evaluator <- Some value
                            value

                    renderer.SetCamera camera

                    match state with
                    | Some state when bounds.Width > 0 && bounds.Height > 0 ->
                        renderer.SetStadium(PitchStadium.ofFixture state.Binding.Fixture)

                        match dressed with
                        | Some(fixture, pin, _) when
                            obj.ReferenceEquals(fixture, state.Binding.Fixture)
                            && pin = ViewerDiagnostics.showcasePin ()
                            ->
                            ()
                        | _ ->
                            let fixture = state.Binding.Fixture
                            let dress = MatchDress.ofFixture renderer.Dress fixture

                            let dress =
                                showcase renderer.Dress
                                |> Option.fold (fun dress row -> Showcase.dress row fixture dress) dress

                            renderer.SetDress dress
                            dressed <- Some(state.Binding.Fixture, ViewerDiagnostics.showcasePin (), dress)

                        match currentFrame cache state with
                        | Some(frame, time) ->
                            let frame =
                                showcase renderer.Dress
                                |> Option.fold (fun frame row -> Showcase.stand row state.Binding.Fixture frame) frame

                            let frameKey =
                                bounds,
                                camera,
                                ViewerDiagnostics.cameraPin (),
                                ViewerDiagnostics.showcasePin (),
                                rightOverlayPx,
                                state.Binding.RuntimeId,
                                time,
                                state.HudStats,
                                readPlay

                            // Skip full 3D evaluation and GPU submission when paused on an unchanged frame,
                            // so idle/paused matches drop to ~0% CPU and GPU instead of re-rendering at 60-120 Hz.
                            let unchanged =
                                ready.Task.IsCompleted
                                && not (ViewerDiagnostics.isMeasuring ())
                                && (match lastPresented with
                                    | ValueSome prev -> prev = frameKey
                                    | ValueNone -> false)

                            if unchanged then
                                false
                            else
                                match activeEvaluator with
                                | evaluator when
                                    state.Stream.WithMotionReadLock(
                                        evaluator.RigHash,
                                        (fun source ->
                                            let source =
                                                showcase renderer.Dress
                                                |> Option.fold
                                                    (fun source row ->
                                                        Showcase.motion row state.Binding.Fixture source)
                                                    source

                                            evaluator.Evaluate(source, frame, time)),
                                        false
                                    )
                                    ->
                                    let cutouts =
                                        if rightOverlayPx > 0 && bounds.Width > rightOverlayPx then
                                            [| PixelRect(
                                                   bounds.Width - rightOverlayPx,
                                                   0,
                                                   rightOverlayPx,
                                                   bounds.Height
                                               ) |]
                                        else
                                            [||]

                                    let reading = if readPlay then Some(readingOf state frame time) else None

                                    let presented =
                                        renderer.Render(
                                            bounds,
                                            frame,
                                            evaluator.Palettes,
                                            cutouts,
                                            state.HudStats,
                                            reading
                                        )

                                    if presented then
                                        lastPresented <- ValueSome frameKey
                                        // A capture pins the clock and waits for its frame; finishing the GPU work
                                        // first means the noted tick is the picture the window now holds.
                                        if (ViewerDiagnostics.presentationTickPin ()).IsSome then
                                            renderer.WaitForGpu()

                                        ViewerDiagnostics.noteSubmittedTick (float time.Tick + float time.Fraction)

                                        if not ready.Task.IsCompleted then
                                            // SurfacePresent queues work; capture readiness must also wait for the first GPU submission.
                                            renderer.WaitForGpu()
                                            ready.TrySetResult(()) |> ignore

                                    presented
                                | _ -> false
                        | None -> false
                    | _ -> false

                let onError error =
                    ready.TrySetException(error: exn) |> ignore
                    Diagnostics.Trace.WriteLine($"WebGPU match viewer stopped after a render error: {error}")

                worker <- Some(new RenderWorker<_, _>((fun (bounds, _, _, _, _) -> create bounds), render, onError))
                publishLayout ()

                let loop =
                    new PresentationLoop(topLevel.RequestAnimationFrame, publishLayout, onError)

                presentation <- Some loop
                loop.Start()
        with error ->
            ready.TrySetException error |> ignore
            Diagnostics.Trace.WriteLine($"WebGPU match viewer could not initialize: {error}")

    member _.FirstPresented = firstPresented.Task

    interface IPitchPresentationSource with
        member _.FirstPresented = firstPresented.Task

    override this.OnDetachedFromVisualTree args =
        firstPresented.TrySetCanceled() |> ignore
        presentation |> Option.iter _.Stop()
        presentation <- None
        worker |> Option.iter (fun value -> (value :> IDisposable).Dispose())
        worker <- None
        state <- None
        base.OnDetachedFromVisualTree args

module MatchPitch =
    /// The statistics live in the side panel; the pitch carries only the scoreboard, the carrier and the map.
    let private hudStats (live: LiveMatchState) =
        let fixture = live.Fixture

        { HomeShortName = fixture.Home.ShortName
          AwayShortName = fixture.Away.ShortName
          Period = live.Clock.Period
          HomeColor = fixture.Home.PrimaryColor
          AwayColor = fixture.Away.PrimaryColor
          Clock = BroadcastClock.fromLiveClock live.Clock }

    let view
        (runtimeId: MatchRuntimeId)
        (live: LiveMatchState)
        (camera: ViewerCamera)
        (readPlay: bool)
        (rightOverlayWidth: float)
        : IView =
        let binding =
            { RuntimeId = runtimeId
              Fixture = live.Fixture
              HudStats = hudStats live }

        ViewBuilder.Create<MatchPitchControl>(
            [ AttrBuilder<MatchPitchControl>
                  .CreateProperty<MatchPitchBinding option>(MatchPitchControl.BindingProperty, Some binding, ValueNone)
              AttrBuilder<MatchPitchControl>
                  .CreateProperty<ViewerCamera>(MatchPitchControl.CameraProperty, camera, ValueNone)
              AttrBuilder<MatchPitchControl>
                  .CreateProperty<bool>(MatchPitchControl.ReadPlayProperty, readPlay, ValueNone)
              AttrBuilder<MatchPitchControl>
                  .CreateProperty<float>(MatchPitchControl.RightOverlayWidthProperty, rightOverlayWidth, ValueNone) ]
        )
        :> IView
