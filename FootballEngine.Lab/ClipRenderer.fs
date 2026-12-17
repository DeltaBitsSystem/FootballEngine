namespace FootballEngine.Lab

#nowarn "9" "51"

open System
open System.Diagnostics
open System.IO
open Microsoft.FSharp.NativeInterop
open Silk.NET.WebGPU
open Fenix.Core
open Fenix.Gpu
open Fenix.Render
open Fenix.Render.WebGPU

/// Renders 2D tactical clips and native-vector 3x2 storyboards using Fenix's own
/// WebGPU 2D ICanvas + WebGpuUiRenderer (2x GPU supersampling, soft SDF shadows,
/// anti-aliased geometry, and TrueType typography).
module ClipRenderer =

    type DecisionOpt =
        { ActionCode: int
          TargetSlot: int
          Value: float }

    type PlayerSnap =
        { Side: int
          Slot: int
          X: float
          Y: float
          Vx: float
          Vy: float
          Facing: float
          Intent: string
          Action: string }

    type FrameSnap =
        { Tick: int
          Minute: int
          Second: int
          HomeScore: int
          AwayScore: int
          BallX: float
          BallY: float
          BallZ: float
          BallVx: float
          BallVy: float
          CarrierSide: int
          CarrierSlot: int
          ChosenCode: int
          ChosenTarget: int
          TopOptions: DecisionOpt[]
          Events: string[]
          Players: PlayerSnap[] }

    type ClipSpec =
        { Name: string
          Title: string
          StartFrame: int
          EndFrame: int }

    [<Literal>]
    let PitchW = 105.0f

    [<Literal>]
    let PitchH = 68.0f

    let private bgSlate = Color.hex "#0E141B"
    let private hudBg = Color.hex "#141D26"
    let private grassEven = Color.hex "#226334"
    let private grassOdd = Color.hex "#1E582D"
    let private lineWhite = Color.rgba 236uy 244uy 238uy 225uy
    let private homeBlue = Color.hex "#2563EB"
    let private awayRed = Color.hex "#DC2626"
    let private gold = Color.hex "#FACC15"
    let private emerald = Color.hex "#4ADE80"
    let private orange = Color.hex "#FB923C"
    let private cyanLine = Color.rgba 125uy 211uy 252uy 170uy
    let private amberLine = Color.rgba 253uy 186uy 116uy 170uy

    let private fontFamily = "DejaVu Sans"

    let private actionShort =
        function
        | 1 -> "P"
        | 2 -> "SH"
        | 3 -> "DR"
        | 4 -> "CL"
        | 5 -> "CR"
        | _ -> "?"

    let private drawDashedVLine (canvas: ICanvas) (x: float32) (y0: float32) (y1: float32) (stroke: StrokeStyle) =
        let mutable y = y0

        while y < y1 do
            let yEnd = min y1 (y + 8f)
            canvas.DrawLine({ X = x; Y = y }, { X = x; Y = yEnd }, stroke)
            y <- y + 15f

    let private drawDashedLine
        (canvas: ICanvas)
        (x0: float32)
        (y0: float32)
        (x1: float32)
        (y1: float32)
        (stroke: StrokeStyle)
        =
        let dx = x1 - x0
        let dy = y1 - y0
        let len = sqrt (dx * dx + dy * dy)

        if len > 1f then
            let step = 12f
            let dash = 7f
            let mutable d = 0f

            while d < len do
                let t0 = d / len
                let t1 = min 1f ((d + dash) / len)

                canvas.DrawLine({ X = x0 + dx * t0; Y = y0 + dy * t0 }, { X = x0 + dx * t1; Y = y0 + dy * t1 }, stroke)

                d <- d + step

    let private drawCircle
        (canvas: ICanvas)
        (cx: float32)
        (cy: float32)
        (r: float32)
        (fill: FillStyle option)
        (stroke: StrokeStyle option)
        =
        canvas.DrawRoundedRect(
            { X = cx - r
              Y = cy - r
              Width = r * 2f
              Height = r * 2f },
            r,
            fill,
            stroke
        )

    let private drawPanel
        (canvas: ICanvas)
        (oxPanel: float32)
        (oyPanel: float32)
        (panelW: float32)
        (panelH: float32)
        (frame: FrameSnap)
        (title: string)
        (trail: (float * float) list)
        =
        let uiScale = panelW / 640f
        let headerH = 44f * uiScale
        let margin = 18f * uiScale

        let scale =
            min ((panelW - 2f * margin) / PitchW) ((panelH - headerH - 2f * margin) / PitchH)

        let ox = oxPanel + (panelW - PitchW * scale) * 0.5f
        let oy = oyPanel + headerH + (panelH - headerH - PitchH * scale) * 0.5f

        let toPx (x: float) (y: float) =
            ox + (float32 x + PitchW * 0.5f) * scale, oy + (float32 y + PitchH * 0.5f) * scale

        canvas.PushClip
            { X = oxPanel
              Y = oyPanel
              Width = panelW
              Height = panelH }

        // Panel background + pitch grass stripes
        canvas.DrawRect(
            { X = oxPanel
              Y = oyPanel
              Width = panelW
              Height = panelH },
            Some { Color = bgSlate },
            None
        )

        let px0, py0 = toPx (float (-PitchW * 0.5f)) (float (-PitchH * 0.5f))
        let px1, py1 = toPx (float (PitchW * 0.5f)) (float (PitchH * 0.5f))
        let stripes = 12
        let sw = (px1 - px0) / float32 stripes

        for i in 0 .. stripes - 1 do
            let col = if i % 2 = 0 then grassEven else grassOdd

            canvas.DrawRect(
                { X = px0 + float32 i * sw
                  Y = py0
                  Width = sw + 0.5f
                  Height = py1 - py0 },
                Some { Color = col },
                None
            )

        // Pitch lines
        let lineStroke =
            { Width = max 1.2f (1.5f * uiScale)
              Color = lineWhite }

        canvas.DrawRect(
            { X = px0
              Y = py0
              Width = px1 - px0
              Height = py1 - py0 },
            None,
            Some lineStroke
        )

        let mx, _ = toPx 0.0 0.0
        canvas.DrawLine({ X = mx; Y = py0 }, { X = mx; Y = py1 }, lineStroke)
        let cx, cy = toPx 0.0 0.0
        drawCircle canvas cx cy (9.15f * scale) None (Some lineStroke)

        for sign in [ -1.0; 1.0 ] do
            let gx = sign * float PitchW * 0.5
            let bx0, by0 = toPx gx -20.16
            let bx1, by1 = toPx (gx - sign * 16.5) 20.16

            canvas.DrawRect(
                { X = min bx0 bx1
                  Y = min by0 by1
                  Width = abs (bx1 - bx0)
                  Height = abs (by1 - by0) },
                None,
                Some lineStroke
            )

            let sx0, sy0 = toPx gx -9.16
            let sx1, sy1 = toPx (gx - sign * 5.5) 9.16

            canvas.DrawRect(
                { X = min sx0 sx1
                  Y = min sy0 sy1
                  Width = abs (sx1 - sx0)
                  Height = abs (sy1 - sy0) },
                None,
                Some lineStroke
            )

            let gx0, gy0 = toPx gx -3.66
            let gx1, gy1 = toPx (gx + sign * 2.0) 3.66

            canvas.DrawRect(
                { X = min gx0 gx1
                  Y = min gy0 gy1
                  Width = abs (gx1 - gx0)
                  Height = abs (gy1 - gy0) },
                None,
                Some
                    { Width = max 1.5f (1.8f * uiScale)
                      Color = Color.White }
            )

        // Tactical defensive back line + midfield line + widths
        let cSide = frame.CarrierSide
        let cSlot = frame.CarrierSlot
        let mutable lineTxt = ""

        if cSide = 0 || cSide = 1 then
            let defSide = 1 - cSide
            let defDir = if defSide = 0 then 1.0 else -1.0

            let defOut =
                frame.Players |> Array.filter (fun p -> p.Side = defSide && p.Slot <> 0)

            let attOut = frame.Players |> Array.filter (fun p -> p.Side = cSide && p.Slot <> 0)

            if defOut.Length >= 8 && attOut.Length > 0 then
                let sorted = defOut |> Array.sortBy (fun p -> p.X * defDir)
                let backX = (sorted[0].X + sorted[1].X + sorted[2].X + sorted[3].X) * 0.25
                let midX = (sorted[4].X + sorted[5].X + sorted[6].X + sorted[7].X) * 0.25
                let gapM = abs (midX - backX)

                let defW =
                    (defOut |> Array.map _.Y |> Array.max) - (defOut |> Array.map _.Y |> Array.min)

                let attW =
                    (attOut |> Array.map _.Y |> Array.max) - (attOut |> Array.map _.Y |> Array.min)

                let bpx, _ = toPx backX 0.0
                let mpx, _ = toPx midX 0.0

                drawDashedVLine
                    canvas
                    bpx
                    py0
                    py1
                    { Width = max 1.2f (1.4f * uiScale)
                      Color = cyanLine }

                drawDashedVLine
                    canvas
                    mpx
                    py0
                    py1
                    { Width = max 1.2f (1.4f * uiScale)
                      Color = amberLine }

                lineTxt <- sprintf "  Gap %.1fm | DefW %.0fm | AttW %.0fm" gapM defW attW

        // Decision X-Ray pass vectors
        let mutable xrayTxt = ""

        if cSide = 0 || cSide = 1 then
            match frame.Players |> Array.tryFind (fun p -> p.Side = cSide && p.Slot = cSlot) with
            | Some carrier ->
                let cxp, cyp = toPx carrier.X carrier.Y

                for opt in frame.TopOptions do
                    if opt.ActionCode = 1 && opt.TargetSlot >= 0 then
                        match
                            frame.Players
                            |> Array.tryFind (fun p -> p.Side = cSide && p.Slot = opt.TargetSlot)
                        with
                        | Some target ->
                            let txp, typ = toPx target.X target.Y
                            let isChosen = frame.ChosenCode = 1 && frame.ChosenTarget = opt.TargetSlot

                            if isChosen then
                                canvas.DrawLine(
                                    { X = cxp; Y = cyp },
                                    { X = txp; Y = typ },
                                    { Width = max 2.0f (2.5f * uiScale)
                                      Color = gold }
                                )
                            else
                                drawDashedLine
                                    canvas
                                    cxp
                                    cyp
                                    txp
                                    typ
                                    { Width = max 1.2f (1.6f * uiScale)
                                      Color = emerald.WithOpacity 0.75f }
                        | None -> ()

                if frame.TopOptions.Length > 0 then
                    let topStr =
                        frame.TopOptions
                        |> Array.truncate 3
                        |> Array.map (fun o ->
                            if o.ActionCode = 1 then
                                sprintf "P#%d %.2f" o.TargetSlot o.Value
                            else
                                sprintf "%s %.2f" (actionShort o.ActionCode) o.Value)
                        |> String.concat "  "

                    let chStr =
                        if frame.ChosenCode = 1 then
                            sprintf "P#%d" frame.ChosenTarget
                        elif frame.ChosenCode > 0 then
                            actionShort frame.ChosenCode
                        else
                            "-"

                    xrayTxt <- sprintf "X-Ray [%s] -> %s" topStr chStr
            | None -> ()

        // Ball motion trail
        let trailArr = Array.ofList trail

        for i in 1 .. trailArr.Length - 1 do
            let x0, y0 = trailArr[i - 1]
            let x1, y1 = trailArr[i]
            let p0x, p0y = toPx x0 y0
            let p1x, p1y = toPx x1 y1
            let alpha = float32 i / float32 trailArr.Length

            canvas.DrawLine(
                { X = p0x; Y = p0y },
                { X = p1x; Y = p1y },
                { Width = max 1.5f (2.0f * uiScale)
                  Color = gold.WithOpacity(0.25f + 0.65f * alpha) }
            )

        // Players
        let pr = 8.5f * uiScale

        let numStyle =
            { FontFamily = fontFamily
              Size = max 8f (9.5f * uiScale)
              Color = Color.White
              Bold = true
              Italic = false }

        let intentStyle =
            { FontFamily = fontFamily
              Size = max 7f (8f * uiScale)
              Color = Color.hex "#DBEAFE"
              Bold = true
              Italic = false }

        for p in frame.Players do
            let px, py = toPx p.X p.Y
            let fill = if p.Side = 0 then homeBlue else awayRed

            if p.Action = "TACKLE" || p.Action = "SLIDE" then
                drawCircle
                    canvas
                    px
                    py
                    (pr + 5f * uiScale)
                    None
                    (Some
                        { Width = max 1.5f (2.2f * uiScale)
                          Color = gold })
            elif p.Action = "SHOULDER" then
                drawCircle
                    canvas
                    px
                    py
                    (pr + 5f * uiScale)
                    None
                    (Some
                        { Width = max 1.5f (2.2f * uiScale)
                          Color = orange })

            if p.Side = cSide && p.Slot = cSlot then
                drawCircle
                    canvas
                    px
                    py
                    (pr + 3.2f * uiScale)
                    None
                    (Some
                        { Width = max 1.5f (2.0f * uiScale)
                          Color = emerald })

            let fx = px + cos (float32 p.Facing) * (pr + 4.5f * uiScale)
            let fy = py + sin (float32 p.Facing) * (pr + 4.5f * uiScale)

            canvas.DrawLine(
                { X = px; Y = py },
                { X = fx; Y = fy },
                { Width = max 1.3f (1.8f * uiScale)
                  Color = Color.rgba 240uy 240uy 240uy 220uy }
            )

            canvas.DrawRoundedRectShadow(
                { X = px - pr
                  Y = py - pr
                  Width = pr * 2f
                  Height = pr * 2f },
                pr,
                Shadow.Drop(0f, 1.5f * uiScale, 3f * uiScale, Color.rgba 0uy 0uy 0uy 130uy),
                Some { Color = fill },
                Some
                    { Width = max 1f (1.2f * uiScale)
                      Color = Color.White }
            )

            let num = string p.Slot
            let m = canvas.MeasureText(num, numStyle)

            canvas.DrawText(
                num,
                { X = px - m.Width * 0.5f
                  Y = py - m.Height * 0.5f },
                numStyle
            )

            if p.Intent <> "" then
                canvas.DrawText(
                    p.Intent,
                    { X = px + pr + 2f * uiScale
                      Y = py - pr - 2f * uiScale },
                    intentStyle
                )

        // Ball
        let bx, by = toPx frame.BallX frame.BallY
        let br = (4.2f + min 3.0f (max 0.0f (float32 frame.BallZ))) * uiScale

        canvas.DrawRoundedRectShadow(
            { X = bx - br
              Y = by - br
              Width = br * 2f
              Height = br * 2f },
            br,
            Shadow.Drop(0f, 1.5f * uiScale, 2.5f * uiScale, Color.rgba 0uy 0uy 0uy 160uy),
            Some { Color = Color.White },
            Some
                { Width = max 1f (1.2f * uiScale)
                  Color = Color.hex "#0F172A" }
        )

        // Header HUD
        canvas.DrawRect(
            { X = oxPanel
              Y = oyPanel
              Width = panelW
              Height = headerH },
            Some { Color = hudBg },
            None
        )

        let hudTitleStyle =
            { FontFamily = fontFamily
              Size = max 10f (12f * uiScale)
              Color = Color.hex "#F1F5F9"
              Bold = true
              Italic = false }

        let hudSubStyle =
            { FontFamily = fontFamily
              Size = max 9f (10.5f * uiScale)
              Color = Color.hex "#FDE047"
              Bold = false
              Italic = false }

        let line1 =
            sprintf
                "%s  [%02d:%02d]  HOME %d - %d AWAY%s"
                title
                frame.Minute
                frame.Second
                frame.HomeScore
                frame.AwayScore
                lineTxt

        canvas.DrawText(
            line1,
            { X = oxPanel + 10f * uiScale
              Y = oyPanel + 6f * uiScale },
            hudTitleStyle
        )

        let evTxt =
            if frame.Events.Length > 0 then
                String.concat " | " (frame.Events |> Array.truncate 2)
            else
                ""

        let line2 =
            if xrayTxt <> "" then
                xrayTxt + (if evTxt <> "" then "  |  " + evTxt else "")
            else
                evTxt

        if line2 <> "" then
            canvas.DrawText(
                line2,
                { X = oxPanel + 10f * uiScale
                  Y = oyPanel + 24f * uiScale },
                hudSubStyle
            )

        canvas.PopClip()

    let private renderOffscreen
        (gpu: GpuDevice)
        (renderer: WebGpuUiRenderer)
        (target: GpuTexture)
        (w: int)
        (h: int)
        (paint: ICanvas -> unit)
        : byte[] =
        use encoder = GpuEncoder.Create(gpu, "ClipRenderer")
        renderer.BeginFrame(1f, w, h, NativePtr.nullPtr<TextureView>)
        let canvas = renderer :> ICanvas
        canvas.Clear bgSlate
        paint canvas
        renderer.Finish(encoder, target.View)
        encoder.Submit()
        gpu.Poll true
        gpu.ReadTexture target

    let private encodeMp4 (mp4Path: string) (w: int) (h: int) (framesRgba: byte[][]) =
        try
            let psi =
                ProcessStartInfo(
                    "ffmpeg",
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardError = true
                )

            psi.ArgumentList.Add "-y"
            psi.ArgumentList.Add "-loglevel"
            psi.ArgumentList.Add "error"
            psi.ArgumentList.Add "-f"
            psi.ArgumentList.Add "rawvideo"
            psi.ArgumentList.Add "-pix_fmt"
            psi.ArgumentList.Add "rgba"
            psi.ArgumentList.Add "-s"
            psi.ArgumentList.Add(sprintf "%dx%d" w h)
            psi.ArgumentList.Add "-r"
            psi.ArgumentList.Add "10"
            psi.ArgumentList.Add "-i"
            psi.ArgumentList.Add "pipe:0"
            psi.ArgumentList.Add "-c:v"
            psi.ArgumentList.Add "libx264"
            psi.ArgumentList.Add "-crf"
            psi.ArgumentList.Add "18"
            psi.ArgumentList.Add "-pix_fmt"
            psi.ArgumentList.Add "yuv420p"
            psi.ArgumentList.Add mp4Path

            use proc = Process.Start psi
            let stdin = proc.StandardInput.BaseStream

            for buf in framesRgba do
                stdin.Write(buf, 0, buf.Length)

            stdin.Flush()
            stdin.Close()
            proc.WaitForExit()
            proc.ExitCode = 0
        with _ ->
            false

    let renderClips (outDir: string) (clips: ClipSpec list) (frames: FrameSnap[]) : unit =
        Directory.CreateDirectory outDir |> ignore

        let panelW = 640
        let panelH = 440
        let footerH = 40
        let sheetW = panelW * 3
        let sheetH = panelH * 2 + footerH
        let videoW = 1280
        let videoH = 880

        use gpu = GpuDevice.Create()

        use sheetTarget =
            gpu.CreateTexture(
                TextureSpec.create
                    "Fenix storyboard"
                    sheetW
                    sheetH
                    TextureFormat.Rgba8Unorm
                    (TextureUsage.RenderAttachment ||| TextureUsage.CopySrc)
            )

        use videoTarget =
            gpu.CreateTexture(
                TextureSpec.create
                    "Fenix clip video"
                    videoW
                    videoH
                    TextureFormat.Rgba8Unorm
                    (TextureUsage.RenderAttachment ||| TextureUsage.CopySrc)
            )

        use renderer = new WebGpuUiRenderer(gpu, TextureFormat.Rgba8Unorm)
        renderer.Supersample <- 2f

        for clip in clips do
            let slice =
                if
                    clip.EndFrame > clip.StartFrame
                    && clip.StartFrame >= 0
                    && clip.EndFrame <= frames.Length
                then
                    frames[clip.StartFrame .. clip.EndFrame - 1]
                else
                    [||]

            if slice.Length > 0 then
                let mutable trail: (float * float) list = []

                let trails =
                    slice
                    |> Array.map (fun fr ->
                        trail <- trail @ [ (fr.BallX, fr.BallY) ]

                        if trail.Length > 12 then
                            trail <- trail |> List.skip (trail.Length - 12)

                        trail)

                // 1. Native-vector 3x2 Storyboard PNG (zero downscaling!)
                let sheetRgba =
                    renderOffscreen gpu renderer sheetTarget sheetW sheetH (fun canvas ->
                        for k in 0..5 do
                            let fi = min (slice.Length - 1) ((k * max 1 (slice.Length - 1)) / 5)
                            let oxp = float32 ((k % 3) * panelW)
                            let oyp = float32 ((k / 3) * panelH)
                            drawPanel canvas oxp oyp (float32 panelW) (float32 panelH) slice[fi] clip.Title trails[fi]

                        let divStroke =
                            { Width = 1f
                              Color = Color.rgba 51uy 65uy 85uy 255uy }

                        canvas.DrawLine(
                            { X = float32 panelW; Y = 0f },
                            { X = float32 panelW
                              Y = float32 (panelH * 2) },
                            divStroke
                        )

                        canvas.DrawLine(
                            { X = float32 (panelW * 2); Y = 0f },
                            { X = float32 (panelW * 2)
                              Y = float32 (panelH * 2) },
                            divStroke
                        )

                        canvas.DrawLine(
                            { X = 0f; Y = float32 panelH },
                            { X = float32 sheetW
                              Y = float32 panelH },
                            divStroke
                        )

                        canvas.DrawRect(
                            { X = 0f
                              Y = float32 (panelH * 2)
                              Width = float32 sheetW
                              Height = float32 footerH },
                            Some { Color = hudBg },
                            None
                        )

                        let legendStyle =
                            { FontFamily = fontFamily
                              Size = 14f
                              Color = Color.hex "#CBD5E1"
                              Bold = true
                              Italic = false }

                        let legend =
                            "Intents: S=Support  H=Hold  P=Press  C=Contain  E=Engage  R=Recover  X=Run   |   Rings: Green=Carrier  Gold=Tackle  Orange=Shoulder   |   X-Ray: Gold=Chosen  Green=Alt"

                        canvas.DrawText(
                            legend,
                            { X = 20f
                              Y = float32 (panelH * 2) + 12f },
                            legendStyle
                        ))

                let stripPath = Path.Combine(outDir, sprintf "clip_%s_strip.png" clip.Name)
                CanvasCapture.writePixels stripPath sheetW sheetH sheetRgba

                // 2. 1280x880 10fps MP4 via Fenix WebGPU 2D
                let videoFrames =
                    Array.init slice.Length (fun i ->
                        renderOffscreen gpu renderer videoTarget videoW videoH (fun canvas ->
                            drawPanel canvas 0f 0f (float32 videoW) (float32 videoH) slice[i] clip.Title trails[i]))

                let mp4Path = Path.Combine(outDir, sprintf "clip_%s.mp4" clip.Name)
                let hasMp4 = encodeMp4 mp4Path videoW videoH videoFrames

                if hasMp4 then
                    printfn "rendered %s + %s (%d frames)" mp4Path stripPath slice.Length
                else
                    printfn "rendered %s (%d frames)" stripPath slice.Length
