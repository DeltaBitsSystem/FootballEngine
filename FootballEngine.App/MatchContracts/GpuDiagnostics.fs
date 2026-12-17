namespace FootballEngine.Client.Match3D

open System
open System.Threading

/// Timing of one named renderer pass; a pass that records several GPU passes reports their sum.
type PassTiming =
    {
        Name: string
        /// None when the adapter has no timestamp queries or the readback has not arrived yet.
        GpuMs: float option
        CpuMs: float
    }

type ViewerFrameStats =
    {
        FrameIndex: int64
        Width: int
        Height: int
        Quality: string
        /// Interval between presented frames, including pacing; not a GPU measurement.
        FrameIntervalMs: float
        CpuFrameMs: float
        GpuTimingAvailable: bool
        GpuTotalMs: float option
        Passes: PassTiming array
    }

type AveragedPass =
    { Name: string
      GpuMs: float option
      CpuMs: float }

type AveragedStats =
    { Frames: int
      Fps: float
      FrameIntervalMs: float
      CpuFrameMs: float
      GpuTimingAvailable: bool
      GpuTotalMs: float option
      Passes: AveragedPass array }

/// What the adapter exposed at startup; recorded so a missing optional feature is visible instead of silently ignored.
type AdapterReport =
    {
        AdapterName: string
        Backend: string
        TimestampQuery: bool
        TextureCompressionBC: bool
        IndirectFirstInstance: bool
        Float32Filterable: bool
        /// Nanoseconds per timestamp tick, when it could be determined for this adapter.
        TimestampPeriodNs: float option
    }

/// Thread-safe accumulator used by harnesses to average presented frames over an explicit window.
[<Sealed>]
type FrameStatsAccumulator() =
    let gate = obj ()
    let samples = ResizeArray<ViewerFrameStats>()

    member _.Add(stats: ViewerFrameStats) =
        lock gate (fun () ->
            if samples.Count >= 1000 then
                samples.RemoveRange(0, samples.Count - 999)

            samples.Add stats)

    member _.Reset() = lock gate (fun () -> samples.Clear())

    member _.Count = lock gate (fun () -> samples.Count)

    member _.Average() : AveragedStats option =
        let copy = lock gate (fun () -> samples.ToArray())

        if copy.Length = 0 then
            None
        else
            let mean (selector: ViewerFrameStats -> float) = copy |> Array.averageBy selector
            let intervalMs = mean _.FrameIntervalMs
            let timed = copy |> Array.filter _.GpuTimingAvailable

            let names =
                copy
                |> Array.collect (fun frame -> frame.Passes |> Array.map _.Name)
                |> Array.distinct

            let passes =
                names
                |> Array.map (fun name ->
                    let pass (frame: ViewerFrameStats) =
                        frame.Passes |> Array.tryFind (fun candidate -> candidate.Name = name)

                    let cpu =
                        copy
                        |> Array.choose pass
                        |> Array.map _.CpuMs
                        |> fun values -> if values.Length = 0 then 0.0 else Array.average values

                    let gpu =
                        timed
                        |> Array.choose (fun frame -> pass frame |> Option.bind _.GpuMs)
                        |> fun values ->
                            if values.Length = 0 then
                                None
                            else
                                Some(Array.average values)

                    { Name = name
                      GpuMs = gpu
                      CpuMs = cpu })

            Some
                { Frames = copy.Length
                  Fps = if intervalMs > 0.0 then 1000.0 / intervalMs else 0.0
                  FrameIntervalMs = intervalMs
                  CpuFrameMs = mean _.CpuFrameMs
                  GpuTimingAvailable = timed.Length > 0
                  GpuTotalMs =
                    timed
                    |> Array.choose _.GpuTotalMs
                    |> fun values ->
                        if values.Length = 0 then
                            None
                        else
                            Some(Array.average values)
                  Passes = passes }

/// Process-wide window onto the renderer for harnesses and the HUD; the renderer only writes, readers never block it.
module ViewerDiagnostics =
    let private accumulator = FrameStatsAccumulator()
    let mutable private latest: ViewerFrameStats option = None
    let mutable private adapter: AdapterReport option = None
    let mutable private showPassTimings = false
    let mutable private nativeWindow = 0UL

    /// Pass breakdown in the HUD is a profiling aid and must not appear in ordinary play.
    let enableProfilingHud () = Volatile.Write(&showPassTimings, true)

    let profilingHud () =
        Volatile.Read(&showPassTimings)
        || not (String.IsNullOrEmpty(Environment.GetEnvironmentVariable "FE_VIEWER_PROFILE"))

    let record (stats: ViewerFrameStats) =
        Volatile.Write(&latest, Some stats)
        accumulator.Add stats

    let latestStats () = Volatile.Read(&latest)

    let publishAdapter (report: AdapterReport) = Volatile.Write(&adapter, Some report)

    let adapterReport () = Volatile.Read(&adapter)

    /// X11 id of the renderer's child window, so a harness can capture the 3D frame without the surrounding UI.
    let publishNativeWindow (window: uint64) = Volatile.Write(&nativeWindow, window)

    let nativeWindowId () = Volatile.Read(&nativeWindow)

    /// Captures pin the grass wind clock to the scene's match second so repeated captures compare byte-for-byte;
    /// live play leaves it unset and follows the wall clock.
    let mutable private pinnedWindSeconds: float option = None

    let pinWindSeconds (seconds: float option) =
        Volatile.Write(&pinnedWindSeconds, seconds)

    let windPin () = Volatile.Read(&pinnedWindSeconds)

    /// Captures override the home ground (reputation, league level, seed) so generated stadiums can be compared
    /// without a career whose club happens to have that profile.
    let mutable private pinnedStadium: (int * int * int) option = None

    let pinStadium (stadium: (int * int * int) option) = Volatile.Write(&pinnedStadium, stadium)

    let stadiumPin () = Volatile.Read(&pinnedStadium)

    /// Asset review stands recipe athletes in a row (Showcase.fs reads the file); live play leaves it unset.
    let mutable private pinnedShowcase: string option = None

    let pinShowcase (path: string option) = Volatile.Write(&pinnedShowcase, path)

    let showcasePin () = Volatile.Read(&pinnedShowcase)

    /// Asset review places the lens beside the subject; live play leaves it unset and uses the selected camera.
    let mutable private pinnedCamera: ViewerCameraFrame option = None

    let pinCamera (camera: ViewerCameraFrame option) = Volatile.Write(&pinnedCamera, camera)

    let cameraPin () = Volatile.Read(&pinnedCamera)

    /// Interpolation between published poses follows the wall clock, so a capture taken mid-catch-up shows
    /// whichever pose the scheduler reached. Each pull while pinned moves the sample clock an hour ahead,
    /// which always clamps presentation to the newest pose; the pull count keeps timestamps increasing.
    /// Stays pinned for the rest of the capture process: returning to wall time would rewind the clock.
    let mutable private presentationPinned = false
    let mutable private presentationPulls = 0L

    let pinPresentationClock (pinned: bool) =
        Volatile.Write(&presentationPinned, pinned)

    let presentationTimestamp () =
        if Volatile.Read(&presentationPinned) then
            let pull = Interlocked.Increment(&presentationPulls)

            Diagnostics.Stopwatch.GetTimestamp()
            + pull * 3600L * Diagnostics.Stopwatch.Frequency
        else
            Diagnostics.Stopwatch.GetTimestamp()

    // A recording faster than the engine needs poses between two steps, as live play shows.
    let mutable private pinnedPresentationTick: float option = None

    let pinPresentationTick (tick: float option) =
        Volatile.Write(&pinnedPresentationTick, tick)

    let presentationTickPin () = Volatile.Read(&pinnedPresentationTick)

    // A frame-by-frame capture on a headless compositor gets no vertical blank to wait for, so its presents would
    // queue forever; captures ask for immediate presentation instead. Read once, when the surface is configured.
    let mutable private immediatePresent = false

    let preferImmediatePresent (enabled: bool) =
        Volatile.Write(&immediatePresent, enabled)

    let wantsImmediatePresent () = Volatile.Read(&immediatePresent)

    // The match time of the last frame handed to the swapchain, so a capture can wait for the frame it asked for
    // instead of guessing how many frames the GPU is behind.
    let mutable private submittedTick = Double.NaN

    let noteSubmittedTick (tick: float) = Volatile.Write(&submittedTick, tick)

    let submittedPresentationTick () = Volatile.Read(&submittedTick)

    // A measurement window counts presented frames, so the viewer must keep presenting a paused, unchanged frame
    // while one is open instead of skipping it.
    let mutable private measuring = false

    let beginWindow () =
        accumulator.Reset()
        Volatile.Write(&measuring, true)

    let endWindow () = Volatile.Write(&measuring, false)

    let isMeasuring () = Volatile.Read(&measuring)

    let windowFrames () = accumulator.Count

    let windowAverage () = accumulator.Average()
