namespace FootballEngine.Client

open System
open System.IO
open Fenix.Core
open Fenix.Gpu
open Fenix.Render
open Fenix.Render.WebGPU

/// The game's own mark and name, drawn rather than stored: the window icon, and the lettering of the shop pictures.
/// The mark is a shot bending into the top corner of the goal, and the same shot runs round the name.
module Brand =
    let private chalk = Color.hex "#F4F1EA"
    let private gold = Color.hex "#F2B33D"
    let private ember = Color.hex "#E07A1F"
    let private deep = Color.hex "#12384A"
    let private night = Color.hex "#050B12"

    let private point x y : Point = { X = x; Y = y }

    let private box x y width height : Rect =
        { X = x
          Y = y
          Width = width
          Height = height }

    /// The trail of a shot along a cubic: a point where it was struck, `width` wide where the ball is.
    let private trail (a: Point) (b: Point) (c: Point) (d: Point) (width: float32) =
        // Enough pieces for the curve to stay smooth across a picture four thousand pixels wide.
        let pieces = 96

        let edge side step =
            let t = float32 step / float32 pieces
            let u = 1.0f - t

            let mix p q r s =
                u * u * u * p + 3.0f * u * u * t * q + 3.0f * u * t * t * r + t * t * t * s

            let slope p q r s =
                u * u * (q - p) + 2.0f * u * t * (r - q) + t * t * (s - r)

            let dx, dy = slope a.X b.X c.X d.X, slope a.Y b.Y c.Y d.Y
            let reach = side * 0.5f * width * MathF.Pow(t, 0.8f) / MathF.Sqrt(dx * dx + dy * dy)
            point (mix a.X b.X c.X d.X - dy * reach) (mix a.Y b.Y c.Y d.Y + dx * reach)

        let path = PathBuilder()
        path.MoveTo(edge 1.0f 0)

        for step in 1..pieces do
            path.LineTo(edge 1.0f step)

        for step in pieces .. -1 .. 0 do
            path.LineTo(edge -1.0f step)

        path.Close()
        path.Build()

    let private icon (size: float32) (canvas: ICanvas) =
        let at u v = point (u * size) (v * size)
        // A small icon has no room for the net, and needs a heavier post.
        let small = size < 40.0f
        let post = if small then 0.115f else 0.085f

        canvas.DrawRoundedRectGradient(
            box 0.0f 0.0f size size,
            0.22f * size,
            LinearGradient.Vertical(deep, night),
            None
        )

        CanvasPaths.pushClipPath
            canvas
            (let ground = PathBuilder()
             let r = 0.22f * size
             ground.MoveTo(r, 0.0f)
             ground.LineTo(size - r, 0.0f)
             ground.QuadraticTo(size, 0.0f, size, r)
             ground.LineTo(size, size - r)
             ground.QuadraticTo(size, size, size - r, size)
             ground.LineTo(r, size)
             ground.QuadraticTo(0.0f, size, 0.0f, size - r)
             ground.LineTo(0.0f, r)
             ground.QuadraticTo(0.0f, 0.0f, r, 0.0f)
             ground.Close()
             ground.Build())

        if not small then
            let cord: StrokeStyle =
                { Color = chalk.WithOpacity 0.16f
                  Width = 0.010f * size }

            for i in 1..8 do
                let step = 0.20f + 0.10f * float32 i
                canvas.DrawLine(at step 0.20f, at step 1.0f, cord)
                canvas.DrawLine(at 0.20f step, at 1.0f step, cord)

        let frame = PathBuilder()
        frame.MoveTo(at 0.20f 1.05f)
        frame.LineTo(at 0.20f 0.20f)
        frame.LineTo(at 1.05f 0.20f)

        canvas.DrawPath(frame.Build(), None, Some { Color = chalk; Width = post * size })

        let ball = at 0.435f 0.435f

        CanvasPaths.drawPathGradient
            canvas
            (trail (at 0.62f 1.02f) (at 0.98f 0.86f) (at 0.90f 0.44f) ball (0.21f * size))
            (LinearGradient.Vertical(gold, ember))
            None

        canvas.DrawPath(Path.Circle(ball, 0.155f * size), Some { Color = gold }, None)
        canvas.PopClip()

    let private lettering size color : TextStyle =
        { FontFamily = FootballEngine.Theme.DisplayFont
          Size = size
          Color = color
          Bold = true
          Italic = false }

    // The height of a capital of the display face, as a share of its size.
    let private capital = 0.70f

    // The box of the name and the shot round it, for a name one unit wide.
    let private boxWidth = 1.18f
    let private boxHeight = 0.62f

    /// The name on two lines set to one width, with the shot running under it and up its far side.
    /// `width` is that of the whole lockup.
    let private name (canvas: ICanvas) (x: float32) (y: float32) (width: float32) =
        let unit = width / boxWidth

        let share text =
            canvas.MeasureText(text, lettering 1000.0f chalk).Width / 1000.0f

        let first, second = unit / share "FOOTBALL", unit / share "ENGINE"
        let top = 0.055f * unit + capital * first
        let bottom = top + 0.035f * unit + capital * second

        canvas.DrawText("FOOTBALL", point x (y + top), lettering first chalk)
        canvas.DrawText("ENGINE", point x (y + bottom), lettering second gold)

        let at u v = point (x + u * unit) (y + v * unit)
        let ball = at 1.12f 0.065f

        let under = bottom / unit

        let shot =
            trail (at 0.0f (under + 0.075f)) (at 1.0f (under + 0.11f)) (at 1.16f (under + 0.16f)) ball (0.050f * unit)

        let warming =
            { Direction = GradientDirection.ToRight
              Stops =
                [| { Color = ember.WithOpacity 0.0f
                     Offset = 0.0f }
                   { Color = ember; Offset = 0.45f }
                   { Color = gold; Offset = 1.0f } |] }

        CanvasPaths.drawPathGradient canvas shot warming None
        canvas.DrawPath(Path.Circle(ball, 0.050f * unit), Some { Color = chalk }, None)

    /// The name over the dark part of a cover: the left of a wide one, the coat at the foot of a tall one.
    let private title (width: float32) (height: float32) (canvas: ICanvas) =
        let veil direction rect =
            canvas.DrawRectGradient(
                rect,
                { Direction = direction
                  Stops =
                    [| { Color = night.WithOpacity 0.0f
                         Offset = 0.0f }
                       { Color = night.WithOpacity 0.62f
                         Offset = 0.55f }
                       { Color = night.WithOpacity 0.90f
                         Offset = 1.0f } |] },
                None
            )

        if width > height then
            // The smallest picture of a shop list is a long strip, where the name needs all the height there is.
            let strip = width > 2.4f * height

            let across =
                min
                    ((if strip then 0.58f else 0.55f) * width)
                    ((if strip then 0.88f else 0.72f) * height * boxWidth / boxHeight)

            veil GradientDirection.ToLeft (box 0.0f 0.0f (0.74f * width) height)
            name canvas (0.045f * width) (0.5f * (height - across * boxHeight / boxWidth)) across
        else
            let across = 0.80f * width
            let tall = across * boxHeight / boxWidth
            veil GradientDirection.ToBottom (box 0.0f (0.52f * height) width (0.48f * height))
            name canvas (0.5f * (width - across)) (height - tall - 0.05f * width) across

    /// A line of the trailer, low on the left where the play leaves room, with a short shot under it.
    let private caption (text: string) (width: float32) (height: float32) (canvas: ICanvas) =
        let size = 0.105f * height
        let left, foot = 0.06f * width, 0.86f * height

        canvas.DrawRectGradient(
            box 0.0f (0.58f * height) width (0.42f * height),
            { Direction = GradientDirection.ToBottom
              Stops =
                [| { Color = night.WithOpacity 0.0f
                     Offset = 0.0f }
                   { Color = night.WithOpacity 0.78f
                     Offset = 1.0f } |] },
            None
        )

        canvas.DrawText(text, point left foot, lettering size chalk)
        let far = left + canvas.MeasureText(text, lettering size chalk).Width
        let under = foot + 0.036f * height

        let part share =
            point (left + share * (far - left)) under

        let line = trail (part 0.0f) (part 0.33f) (part 0.67f) (part 1.0f)

        let warming =
            { Direction = GradientDirection.ToRight
              Stops =
                [| { Color = ember.WithOpacity 0.0f
                     Offset = 0.0f }
                   { Color = gold; Offset = 1.0f } |] }

        CanvasPaths.drawPathGradient canvas (line (0.010f * height)) warming None
        canvas.DrawPath(Path.Circle(point far under, 0.011f * height), Some { Color = chalk }, None)

    /// The name alone on a clear ground, as large as the picture allows.
    let private logo (width: float32) (height: float32) (canvas: ICanvas) =
        let across = min (0.96f * width) (0.94f * height * boxWidth / boxHeight)
        name canvas (0.5f * (width - across)) (0.5f * (height - across * boxHeight / boxWidth)) across

    /// A Windows icon file: a table of sizes followed by one PNG for each.
    let private writeIco (path: string) (pictures: (int * byte[]) list) =
        use file = new BinaryWriter(File.Create path)
        file.Write 0us
        file.Write 1us
        file.Write(uint16 pictures.Length)
        let mutable offset = 6 + 16 * pictures.Length

        for side, png in pictures do
            // One byte holds the side, so 256 is written as 0.
            file.Write(byte side)
            file.Write(byte side)
            file.Write 0us
            file.Write 1us
            file.Write 32us
            file.Write png.Length
            file.Write offset
            offset <- offset + png.Length

        for _, png in pictures do
            file.Write png

    /// Writes the icons and the overlays `media.fsx capsules` lays on the photographs. Each request is
    /// `<kind>:<file>:<width>x<height>`, the kind being icon, ico, title, logo or caption, which takes its words after a last colon; an ico holds every size up to the one
    /// asked for.
    let write (directory: string) (requests: string list) =
        use gpu = GpuDevice.Create()
        use offscreen = new OffscreenCanvasRenderer(gpu)

        for request in requests do
            match request.Split ':' with
            | [| "ico"; file; size |] ->
                let largest = int (size.Split('x')[0])

                [ 16; 24; 32; 48; 64; 128; 256 ]
                |> List.filter (fun side -> side <= largest)
                |> List.map (fun side ->
                    let image =
                        offscreen.RenderPixels(side, side, 1.0f, Color.Transparent, icon (float32 side))

                    side, Png.encode image.Width image.Height image.Pixels)
                |> writeIco (Path.Combine(directory, file))
            | [| kind; file; size |]
            | [| kind; file; size; _ |] ->
                let side = size.Split 'x' |> Array.map int
                let width, height = float32 side[0], float32 side[1]

                let paint =
                    match kind with
                    | "icon" -> icon width
                    | "title" -> title width height
                    | "caption" -> caption (request.Substring(request.LastIndexOf ':' + 1)) width height
                    | _ -> logo width height

                let image = offscreen.RenderPixels(side[0], side[1], 1.0f, Color.Transparent, paint)
                CanvasCapture.writePixels (Path.Combine(directory, file)) image.Width image.Height image.Pixels
            | _ -> eprintfn $"[brand] '{request}' is not <kind>:<file>:<width>x<height>"
