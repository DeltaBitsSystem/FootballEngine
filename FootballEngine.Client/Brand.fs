namespace FootballEngine.Client

open System
open System.IO
open Fenix.Core
open Fenix.Gpu
open Fenix.Render
open Fenix.Render.WebGPU

/// The game's own mark and name, drawn rather than stored: the window icon, and the lettering of the shop pictures.
/// The mark is a pitch's centre circle opened where the halfway line comes in, which makes it the sign on a start
/// button; the ball waits on the centre spot.
module Brand =
    let private chalk = Color.hex "#F2EFE9"
    let private ball = Color.hex "#E2B448"
    let private grass = Color.hex "#2C7043"
    let private shade = Color.hex "#11301C"
    let private night = Color.hex "#0D0F12"

    let private point x y : Point = { X = x; Y = y }

    // Half the opening of the circle, wide enough to stay open at sixteen pixels.
    let private gap = 0.62f

    /// The circle, the line and the ball, without a ground, inside a square.
    let private sign (canvas: ICanvas) (x: float32) (y: float32) (size: float32) =
        let at u v = point (x + u * size) (y + v * size)
        let width = 0.092f * size
        let circle = PathBuilder()
        let centre = at 0.5f 0.53f
        let radius = 0.29f * size
        let first = -MathF.PI / 2.0f + gap
        circle.MoveTo(point (centre.X + radius * cos first) (centre.Y + radius * sin first))
        circle.ArcTo(centre, radius, radius, first, 2.0f * (MathF.PI - gap))
        canvas.DrawPath(circle.Build(), None, Some { Color = chalk; Width = width })
        canvas.DrawLine(at 0.5f 0.13f, at 0.5f 0.53f, { Color = chalk; Width = width })
        canvas.DrawPath(Path.Circle(centre, 0.105f * size), Some { Color = ball }, None)

    let private icon (size: float32) (canvas: ICanvas) =
        let ground: Rect =
            { X = 0.0f
              Y = 0.0f
              Width = size
              Height = size }

        canvas.DrawRoundedRectGradient(ground, 0.2f * size, LinearGradient.Vertical(grass, shade), None)
        sign canvas 0.0f 0.0f size

    let private lettering size : TextStyle =
        { FontFamily = FootballEngine.Theme.DisplayFont
          Size = size
          Color = chalk
          Bold = true
          Italic = false }

    /// The sign and the name on two lines, `height` tall with its left edge at `x`; returns its width.
    let private name (canvas: ICanvas) (x: float32) (y: float32) (height: float32) =
        let style = lettering (0.60f * height)
        let left = x + height * 0.86f
        let top = canvas.MeasureText("FOOTBALL", style)
        canvas.DrawText("FOOTBALL", point left (y + 0.47f * height), style)
        canvas.DrawText("ENGINE", point left (y + 0.94f * height), { style with Color = ball })
        sign canvas (x - 0.10f * height) (y - 0.02f * height) (0.98f * height)
        height * 0.86f + top.Width

    let private nameWidth (canvas: ICanvas) (height: float32) =
        height * 0.86f
        + canvas.MeasureText("FOOTBALL", lettering (0.60f * height)).Width

    /// The name over a night sky that thins into the picture under it. A wide picture takes the name on its left, a
    /// tall one along its top.
    let private title (width: float32) (height: float32) (canvas: ICanvas) =
        let clear = night.WithOpacity 0.0f

        let whole: Rect =
            { X = 0.0f
              Y = 0.0f
              Width = width
              Height = height }

        if width > height then
            // The smallest picture of a shop list is a long strip, where the name needs more of the width to be read.
            let share = if width > 2.4f * height then 0.56f else 0.50f

            let tall =
                min (0.86f * height) (share * width / (nameWidth canvas 1000.0f / 1000.0f))

            canvas.DrawRectGradient(
                { whole with Width = 0.72f * width },
                { Direction = GradientDirection.ToRight
                  Stops =
                    [| { Color = night.WithOpacity 0.92f
                         Offset = 0.0f }
                       { Color = night.WithOpacity 0.70f
                         Offset = 0.5f }
                       { Color = clear; Offset = 1.0f } |] },
                None
            )

            name canvas (0.05f * width) (0.5f * (height - tall)) tall |> ignore
        else
            let tall = 0.86f * width / (nameWidth canvas 1000.0f / 1000.0f)

            canvas.DrawRectGradient(
                { whole with Height = 0.55f * height },
                { Direction = GradientDirection.ToBottom
                  Stops =
                    [| { Color = night.WithOpacity 0.92f
                         Offset = 0.0f }
                       { Color = night.WithOpacity 0.72f
                         Offset = 0.55f }
                       { Color = clear; Offset = 1.0f } |] },
                None
            )

            name canvas (0.07f * width) (0.07f * height) tall |> ignore

    /// The name alone on a clear ground, as large as the picture allows.
    let private logo (width: float32) (height: float32) (canvas: ICanvas) =
        let tall =
            min (0.9f * height) (0.94f * width / (nameWidth canvas 1000.0f / 1000.0f))

        name canvas (0.5f * (width - nameWidth canvas tall)) (0.5f * (height - tall)) tall
        |> ignore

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
    /// `<kind>:<file>:<width>x<height>`, the kind being icon, ico, title or logo; an ico holds every size up to the one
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
            | [| kind; file; size |] ->
                let side = size.Split 'x' |> Array.map int
                let width, height = float32 side[0], float32 side[1]

                let paint =
                    match kind with
                    | "icon" -> icon width
                    | "title" -> title width height
                    | _ -> logo width height

                let image = offscreen.RenderPixels(side[0], side[1], 1.0f, Color.Transparent, paint)
                CanvasCapture.writePixels (Path.Combine(directory, file)) image.Width image.Height image.Pixels
            | _ -> eprintfn $"[brand] '{request}' is not <kind>:<file>:<width>x<height>"
