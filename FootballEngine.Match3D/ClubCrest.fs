namespace FootballEngine.Client.Match3D

open System
open Fenix.Core
open Fenix.Render
open FootballEngine.Domain

/// A club's badge drawn from its kit, the same on the scoreboards and every page, so a club is known by one sign.
module ClubCrest =
    // Height of the shield over its width.
    let private tall = 1.16f

    // Rec. 709 luminance apart, out of 255, under which two colours of a badge cannot be told from each other small.
    let private apart = 45.0

    let private night = Color.rgb 20uy 26uy 38uy
    let private chalk = Color.rgb 244uy 243uy 238uy

    let private luminance (c: Color) =
        0.2126 * float c.R + 0.7152 * float c.G + 0.0722 * float c.B

    let private difference (a: Color) (b: Color) =
        let channel (x: byte) (y: byte) = abs (float x - float y)
        max (abs (luminance a - luminance b)) ((channel a.R b.R + channel a.G b.G + channel a.B b.B) / 3.0)

    let private readsOn ground colours =
        colours
        |> List.tryFind (fun colour -> difference colour ground >= apart)
        |> Option.defaultValue (if luminance ground > 128.0 then night else chalk)

    let private fillOf (colour: Color) : FillStyle option = Some { Color = colour }

    let private path commands =
        { Commands = commands
          FillRule = FillRule.NonZero }

    let private polygon (points: (float32 * float32) list) =
        [ match points with
          | (x, y) :: rest ->
              PathCommand.MoveTo { X = x; Y = y }

              for x, y in rest do
                  PathCommand.LineTo { X = x; Y = y }

              PathCommand.Close
          | [] -> () ]
        |> path

    let private shield (b: Rect) =
        let at x y =
            { X = b.X + b.Width * x
              Y = b.Y + b.Height * y }

        path
            [ PathCommand.MoveTo(at 0.0f 0.06f)
              PathCommand.QuadraticTo(at 0.27f 0.09f, at 0.5f 0.0f)
              PathCommand.QuadraticTo(at 0.73f 0.09f, at 1.0f 0.06f)
              PathCommand.LineTo(at 1.0f 0.5f)
              PathCommand.CubicTo(at 1.0f 0.76f, at 0.78f 0.9f, at 0.5f 1.0f)
              PathCommand.CubicTo(at 0.22f 0.9f, at 0.0f 0.76f, at 0.0f 0.5f)
              PathCommand.Close ]

    /// Drawn as large as `bounds` holds, in its middle.
    let draw (canvas: ICanvas) (bounds: Rect) (kit: ClubKit) =
        let field = Color.hex kit.Primary
        let second, trim = Color.hex kit.Secondary, Color.hex kit.Trim
        let charge = readsOn field [ second; trim ]
        let rim = readsOn field [ trim; second ]
        let height = min bounds.Height (bounds.Width * tall)
        let width = height / tall

        let outer =
            { X = bounds.X + (bounds.Width - width) / 2.0f
              Y = bounds.Y + (bounds.Height - height) / 2.0f
              Width = width
              Height = height }

        let border = max 1.0f (width * 0.055f)

        let inner =
            { X = outer.X + border
              Y = outer.Y + border
              Width = outer.Width - 2.0f * border
              Height = outer.Height - 2.0f * border }

        canvas.DrawPath(shield outer, fillOf rim, None)
        CanvasPaths.pushClipPath canvas (shield inner)

        let block x y w h colour =
            canvas.DrawRect(
                { X = inner.X + inner.Width * x
                  Y = inner.Y + inner.Height * y
                  Width = inner.Width * w
                  Height = inner.Height * h },
                fillOf colour,
                None
            )

        block 0.0f 0.0f 1.0f 1.0f field

        match kit.Pattern with
        | Plain -> block 0.0f 0.0f 1.0f 0.27f charge
        | Stripes ->
            for index in 0..2 do
                block (0.09f + 0.32f * float32 index) 0.0f 0.18f 1.0f charge
        | Hoops ->
            for index in 0..2 do
                block 0.0f (0.12f + 0.28f * float32 index) 1.0f 0.14f charge
        | Band -> block 0.0f 0.33f 1.0f 0.28f charge
        | Halves -> block 0.5f 0.0f 0.5f 1.0f charge
        | Sash ->
            let point x y =
                inner.X + inner.Width * x, inner.Y + inner.Height * y

            canvas.DrawPath(
                polygon
                    [ point 1.0f 0.0f
                      point 1.0f 0.30f
                      point 0.10f 1.0f
                      point 0.0f 1.0f
                      point 0.0f 0.70f
                      point 0.72f 0.0f ],
                fillOf charge,
                None
            )

        canvas.PopClip()

        // A ball at the heart of the shield, ringed so it reads over any charge.
        let x, y = inner.X + inner.Width / 2.0f, inner.Y + inner.Height * 0.47f
        let radius = inner.Width * 0.225f

        let disc r colour =
            canvas.DrawRoundedRect(
                { X = x - r
                  Y = y - r
                  Width = 2.0f * r
                  Height = 2.0f * r },
                r,
                fillOf colour,
                None
            )

        disc (radius * 1.22f) night
        disc radius chalk

        let ring r turn =
            [ for k in 0..4 ->
                  let angle = MathF.Tau * float32 k / 5.0f - MathF.PI / 2.0f + turn
                  x + r * MathF.Cos angle, y + r * MathF.Sin angle ]

        canvas.DrawPath(polygon (ring (radius * 0.42f) 0.0f), fillOf night, None)

        // The seams from the middle panel to the edge; on a badge a few pixels high they would only grey the ball.
        if radius > 5.0f then
            for (ax, ay), (bx, by) in List.zip (ring (radius * 0.42f) 0.0f) (ring radius 0.0f) do
                canvas.DrawLine(
                    { X = ax; Y = ay },
                    { X = bx; Y = by },
                    { Width = radius * 0.11f
                      Color = night }
                )
