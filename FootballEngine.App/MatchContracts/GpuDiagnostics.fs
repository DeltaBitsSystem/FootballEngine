namespace FootballEngine.Client.Match3D

open System
open System.Threading
open Fenix.Render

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

/// Process-wide window onto the renderer for harnesses and the HUD; the renderer only writes, readers never block it.
module ViewerDiagnostics =
    let private accumulator = FrameTimingWindow 1000
    let mutable private adapter: AdapterReport option = None
    let mutable private showPassTimings = false

    /// Pass breakdown in the HUD is a profiling aid and must not appear in ordinary play.
    let enableProfilingHud () = Volatile.Write(&showPassTimings, true)

    let profilingHud () =
        Volatile.Read(&showPassTimings)
        || not (String.IsNullOrEmpty(Environment.GetEnvironmentVariable "FE_VIEWER_PROFILE"))

    let record (frame: FrameTiming) = accumulator.Add frame

    let publishAdapter (report: AdapterReport) = Volatile.Write(&adapter, Some report)

    let adapterReport () = Volatile.Read(&adapter)

    let mutable private startupFailure: string option = None

    /// The viewer could not start. The game shows the match without it; a capture has nothing left to wait for.
    let reportStartupFailure (message: string) =
        Volatile.Write(&startupFailure, Some message)

    let startupError () = Volatile.Read(&startupFailure)

    /// Captures pin the grass wind clock to the scene's match second so repeated captures compare byte-for-byte;
    /// live play leaves it unset and follows the wall clock.
    let mutable private pinnedWindSeconds: float option = None

    let pinWindSeconds (seconds: float option) =
        Volatile.Write(&pinnedWindSeconds, seconds)

    let windPin () = Volatile.Read(&pinnedWindSeconds)

    /// Captures override what the home club has built, so generated stadiums can be compared
    /// without a career whose club happens to have that profile.
    let mutable private pinnedStadium: FootballEngine.Domain.StadiumPlan option = None

    let pinStadium (stadium: FootballEngine.Domain.StadiumPlan option) = Volatile.Write(&pinnedStadium, stadium)

    let stadiumPin () = Volatile.Read(&pinnedStadium)

    /// Pictures of the match for a cover leave out the ring and arrow over the ball carrier, which help only a player
    /// who is following the game.
    let mutable private carrierMarked = true

    let markCarrier (marked: bool) = Volatile.Write(&carrierMarked, marked)

    let marksCarrier () = Volatile.Read(&carrierMarked)

    /// A capture run asks for one sky whatever the fixture drew; live play leaves it unset.
    let mutable private pinnedSky: struct (bool * bool) voption = ValueNone

    /// Night, then rain.
    let pinSky (sky: struct (bool * bool) voption) = pinnedSky <- sky

    let skyPin () = pinnedSky

    /// Asset review stands recipe athletes in a row (Showcase.fs reads the file); live play leaves it unset.
    let mutable private pinnedShowcase: string option = None

    let pinShowcase (path: string option) = Volatile.Write(&pinnedShowcase, path)

    let showcasePin () = Volatile.Read(&pinnedShowcase)

    /// Asset review places the lens beside the subject; live play leaves it unset and uses the selected camera.
    let mutable private pinnedCamera: ViewerCameraFrame option = None

    let pinCamera (camera: ViewerCameraFrame option) = Volatile.Write(&pinnedCamera, camera)

    let cameraPin () = Volatile.Read(&pinnedCamera)

    /// Motion review keeps the lens beside one subject while the match runs. The pinned camera is then read as an
    /// offset from that subject: "ball", or the player who fits the role when the sequence starts.
    let mutable private pinnedSubject: string option = None

    let pinSubject (subject: string option) = Volatile.Write(&pinnedSubject, subject)

    let subjectPin () = Volatile.Read(&pinnedSubject)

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

    let windowFrames () = accumulator.Count

    let windowAverage () = accumulator.Average()
