namespace FootballEngine.Client.Match3D

open System.Diagnostics

/// Presented-frame intervals include pacing and CPU work, without blocking for GPU timestamps.
[<Sealed>]
type FramePacing(startup: Stopwatch) =
    let clock = Stopwatch.StartNew()
    let mutable lastPresentation: float option = None
    let mutable sampleMilliseconds = 0.0
    let mutable sampleFrames = 0
    let mutable performance: (float * float) option = None
    let mutable frameCount = 0

    member _.Performance = performance

    member _.Presented(width: uint32, height: uint32, cpuFrameMs: float, passes: PassTiming array) =
        let now = clock.Elapsed.TotalMilliseconds

        match lastPresentation with
        | Some previous when now - previous > 0.0 && now - previous < 2000.0 ->
            sampleMilliseconds <- sampleMilliseconds + now - previous
            sampleFrames <- sampleFrames + 1

            // Show an initial reading right away after 2 frames, then update every half-second so it stays readable.
            if sampleMilliseconds >= 500.0 || (performance.IsNone && sampleFrames >= 2) then
                let milliseconds = sampleMilliseconds / float sampleFrames
                performance <- Some(1000.0 / milliseconds, milliseconds)

                if sampleMilliseconds >= 500.0 then
                    sampleMilliseconds <- 0.0
                    sampleFrames <- 0
        | _ ->
            sampleMilliseconds <- 0.0
            sampleFrames <- 0
            performance <- None

        match lastPresentation with
        | Some previous ->
            let interval = clock.Elapsed.TotalMilliseconds - previous

            ViewerDiagnostics.record
                { FrameIndex = int64 frameCount
                  Width = int width
                  Height = int height
                  Quality = "original"
                  FrameIntervalMs = interval
                  CpuFrameMs = cpuFrameMs
                  GpuTimingAvailable = false
                  GpuTotalMs = None
                  Passes = passes }
        | None -> ()

        lastPresentation <- Some now
        frameCount <- frameCount + 1

        if frameCount = 1 then
            Trace.WriteLine(
                $"Presented the first live FootballEngine stadium frame after {startup.Elapsed.TotalMilliseconds:F1} ms."
            )
