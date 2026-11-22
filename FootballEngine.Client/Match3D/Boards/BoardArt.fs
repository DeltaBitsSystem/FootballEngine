namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open SkiaSharp

/// What the boards are drawn for: the fixture the viewer shows and the home club's linear colours.
type BoardFixture =
    {
        Home: string
        Away: string
        Competition: string option
        HomePrimary: Vector3
        HomeSecondary: Vector3
        /// Packed 0xRRGGBB, as the match HUD receives it; zero is unknown.
        AwayPrimary: uint32
    }

/// The scoreboard's moment: redrawn only when one of these changes.
[<Struct>]
type ScoreboardMoment =
    { HomeScore: int
      AwayScore: int
      Minute: int
      GoalHome: bool voption }

type BoardTypefaces =
    { Wordmark: SKTypeface
      Label: SKTypeface }

/// RGBA8 sRGB pixels with every mip level, level-major and then layer, as `GpuTexture.UploadLevel` consumes them.
type BoardPixels =
    { Width: int
      Height: int
      Layers: int
      Levels: int
      Data: byte[] }

/// Original board artwork drawn at one texel per diode: club and competition wordmarks, the invented sponsors of
/// boards.json, goal takeovers and the scoreboard. Vector shapes and type only, so nothing here is borrowed art.
module BoardArt =
    let private linearToSrgb (value: float32) =
        let v = Math.Clamp(value, 0.0f, 1.0f)

        if v <= 0.0031308f then
            12.92f * v
        else
            1.055f * MathF.Pow(v, 1.0f / 2.4f) - 0.055f

    let private srgbToLinear (value: float32) =
        if value <= 0.04045f then
            value / 12.92f
        else
            MathF.Pow((value + 0.055f) / 1.055f, 2.4f)

    let private colourOfLinear (c: Vector3) =
        let byteOf v =
            byte (MathF.Round(linearToSrgb v * 255.0f))

        SKColor(byteOf c.X, byteOf c.Y, byteOf c.Z)

    let private hex (value: string) = SKColor.Parse value

    let private luminance (c: SKColor) =
        let l (b: byte) = srgbToLinear (float32 b / 255.0f)
        0.2126f * l c.Red + 0.7152f * l c.Green + 0.0722f * l c.Blue

    /// WCAG contrast ratio: boards are read from 60 m in motion, so ink must clear 3:1 against its ground.
    let contrast (a: SKColor) (b: SKColor) =
        let la, lb = luminance a, luminance b
        (max la lb + 0.05f) / (min la lb + 0.05f)

    let private white = SKColor(246uy, 247uy, 249uy)
    let private ink = SKColor(16uy, 20uy, 27uy)

    /// The preferred ink when it reads, else whichever of near-white and near-black reads better on the ground.
    let readableInk (ground: SKColor) (preferred: SKColor) =
        if contrast ground preferred >= 3.0f then preferred
        elif contrast ground white >= contrast ground ink then white
        else ink

    let private fill (colour: SKColor) =
        new SKPaint(Color = colour, IsAntialias = true, Style = SKPaintStyle.Fill)

    let private stroke (colour: SKColor) (width: float32) =
        new SKPaint(
            Color = colour,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = width,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round
        )

    /// The cap height at which `content` fits `maxWidth`, never above the height asked for.
    let private fittedHeight (typeface: SKTypeface) (capHeight: float32) (maxWidth: float32) (content: string) =
        use font = new SKFont(typeface, 100.0f)
        font.Size <- 100.0f * capHeight / max 1.0f (abs font.Metrics.CapHeight)
        capHeight * min 1.0f (maxWidth / max 1.0f (font.MeasureText content))

    /// Centred text scaled down to fit `maxWidth`; returns the drawn width so lockups can place a mark beside it.
    let private fittedText
        (canvas: SKCanvas)
        (typeface: SKTypeface)
        (colour: SKColor)
        (capHeight: float32)
        (maxWidth: float32)
        (centreX: float32)
        (baseline: float32)
        (content: string)
        =
        // Metrics at 100 px: at 1 px hinting rounds the cap height away.
        use font = new SKFont(typeface, 100.0f)
        font.Size <- 100.0f * capHeight / max 1.0f (abs font.Metrics.CapHeight)
        let measured = font.MeasureText content

        if measured > maxWidth then
            font.Size <- font.Size * maxWidth / measured

        let width = font.MeasureText content
        use paint = fill colour
        canvas.DrawText(content, centreX - width / 2.0f, baseline, SKTextAlign.Left, font, paint)
        width

    /// Original geometric marks named in boards.json; each fits a square of side `size` centred at (x, y).
    let private drawMark (canvas: SKCanvas) (kind: string) (colour: SKColor) (x: float32) (y: float32) (size: float32) =
        let half = size / 2.0f
        use line = stroke colour (size * 0.12f)
        use solid = fill colour

        match kind with
        | "arc" ->
            for k in 0..2 do
                let r = half * (0.45f + 0.27f * float32 k)

                canvas.DrawArc(
                    SKRect(x - r, y - r + half * 0.35f, x + r, y + r + half * 0.35f),
                    200.0f,
                    140.0f,
                    false,
                    line
                )
        | "chevron" ->
            for k in 0..1 do
                let dx = (float32 k - 0.5f) * half * 0.8f
                use path = new SKPath()
                path.MoveTo(x + dx - half * 0.35f, y - half * 0.7f)
                path.LineTo(x + dx + half * 0.35f, y)
                path.LineTo(x + dx - half * 0.35f, y + half * 0.7f)
                canvas.DrawPath(path, line)
        | "hexagon" ->
            use path = new SKPath()

            for k in 0..5 do
                let a = MathF.PI / 3.0f * float32 k + MathF.PI / 6.0f
                let px, py = x + half * 0.8f * MathF.Cos a, y + half * 0.8f * MathF.Sin a
                if k = 0 then path.MoveTo(px, py) else path.LineTo(px, py)

            path.Close()
            canvas.DrawPath(path, line)
            canvas.DrawCircle(x, y, half * 0.2f, solid)
        | "wave" ->
            use path = new SKPath()

            for k in 0..32 do
                let t = float32 k / 32.0f
                let px = x - half * 0.85f + t * size * 0.85f
                let py = y + MathF.Sin(t * MathF.PI * 2.0f) * half * 0.38f
                if k = 0 then path.MoveTo(px, py) else path.LineTo(px, py)

            canvas.DrawPath(path, line)
        | _ ->
            for k in 0..2 do
                let h = size * (0.35f + 0.25f * float32 k)
                let left = x - half * 0.8f + float32 k * half * 0.6f
                canvas.DrawRect(SKRect(left, y + half * 0.8f - h, left + half * 0.4f, y + half * 0.8f), solid)

    // Panels wider than a creative repeat its edge column, so nothing but ground may reach the first coarse texel.
    let private dividerLeft = 18.0f

    /// One centred lockup: a panel is one creative, so a wordmark is whole on every panel of every run.
    let private lockup
        (canvas: SKCanvas)
        (typefaces: BoardTypefaces)
        (ground: SKColor)
        (textColour: SKColor)
        (accent: SKColor)
        (mark: string option)
        (name: string)
        (tagline: string option)
        =
        let w = float32 BoardConfig.stripWidth
        let h = float32 BoardConfig.stripHeight
        canvas.Clear ground

        let markSize, textCentre =
            match mark with
            | Some _ -> h * 0.62f, w / 2.0f + h * 0.45f
            | None -> 0.0f, w / 2.0f

        let capHeight = if tagline.IsSome then h * 0.44f else h * 0.56f

        let baseline =
            if tagline.IsSome then
                h * 0.58f
            else
                h * 0.5f + capHeight / 2.0f

        let maxWidth = w - markSize - h * 1.4f

        let textWidth =
            fittedText canvas typefaces.Wordmark textColour capHeight maxWidth textCentre baseline name

        match mark with
        | Some kind ->
            drawMark canvas kind accent (textCentre - textWidth / 2.0f - markSize * 0.75f) (h * 0.5f) markSize
        | None -> ()

        match tagline with
        | Some line ->
            fittedText
                canvas
                typefaces.Label
                textColour
                (h * 0.18f)
                maxWidth
                textCentre
                (h * 0.86f)
                (line.ToUpperInvariant())
            |> ignore
        | None -> ()

        // Divider stroke, so consecutive copies along the ring read as separate panels.
        use divider = fill accent
        canvas.DrawRect(SKRect(dividerLeft, h * 0.18f, dividerLeft + h * 0.06f, h * 0.82f), divider)

    let private chevronTrain (canvas: SKCanvas) (colour: SKColor) (fromX: float32) (toX: float32) (pointRight: bool) =
        let h = float32 BoardConfig.stripHeight
        use paint = stroke colour (h * 0.1f)
        let step = h * 0.42f
        let mutable x = fromX

        while x + step <= toX do
            use path = new SKPath()

            let tip, tail =
                (if pointRight then
                     x + step * 0.6f, x
                 else
                     x, x + step * 0.6f)

            path.MoveTo(tail, h * 0.25f)
            path.LineTo(tip, h * 0.5f)
            path.LineTo(tail, h * 0.75f)
            canvas.DrawPath(path, paint)
            x <- x + step

    let private goalCreative
        (canvas: SKCanvas)
        (typefaces: BoardTypefaces)
        (config: BoardConfig)
        (ground: SKColor)
        (textColour: SKColor)
        (team: string)
        =
        let w = float32 BoardConfig.stripWidth
        let h = float32 BoardConfig.stripHeight
        canvas.Clear ground

        let goalWidth =
            fittedText
                canvas
                typefaces.Wordmark
                textColour
                (h * 0.54f)
                (w * 0.48f)
                (w / 2.0f)
                (h * 0.86f)
                config.GoalText

        let side = (w - goalWidth) / 2.0f - h * 0.3f
        let inset = dividerLeft + h * 0.1f
        chevronTrain canvas textColour inset side true
        chevronTrain canvas textColour (w - side) (w - inset) false

        // Accents stand a quarter of a cap above the line of capitals and must stay on the strip.
        fittedText
            canvas
            typefaces.Label
            textColour
            (h * 0.11f)
            (w * 0.4f)
            (w / 2.0f)
            (h * 0.21f)
            (team.ToUpperInvariant())
        |> ignore

    // Tables, because the scoreboard is redrawn on the render thread and a power per channel costs several frames.
    // Fourteen bits keep the steep dark end of the sRGB curve within half a level.
    let private linearSteps = 16383

    let private linearOfByte =
        Array.init 256 (fun i -> int (MathF.Round(srgbToLinear (float32 i / 255.0f) * float32 linearSteps)))

    let private byteOfLinear =
        Array.init (linearSteps + 1) (fun i ->
            byte (MathF.Round(linearToSrgb (float32 i / float32 linearSteps) * 255.0f)))

    /// The three source texels under each texel of the next level, with weights over a common total. An odd size has
    /// no exact pairs: halving it by pairs drops its last row and walks the artwork off the screen's centre.
    let private filterTaps (size: int) =
        if size = 1 then
            [| struct (1, 0, 0) |], 1
        elif size % 2 = 0 then
            Array.create (size / 2) (struct (1, 1, 0)), 2
        else
            let n = size / 2
            Array.init n (fun at -> struct (n - at, n, at + 1)), size

    /// Box-filters each level from the one above in linear light, so a mipped screen keeps its brightness and hue.
    let private withMips (width: int) (height: int) (layers: int) (level0: byte[]) : BoardPixels =
        let levels = 1 + int (Math.Floor(Math.Log2(float (max width height))))
        let chunks = ResizeArray<byte[]>()
        chunks.Add level0
        let mutable w, h = width, height
        let mutable previous = level0

        for _ in 1 .. levels - 1 do
            let across, acrossTotal = filterTaps w
            let down, downTotal = filterTaps h
            let nw, nh = across.Length, down.Length
            let total = int64 (acrossTotal * downTotal)
            let next = Array.zeroCreate<byte> (nw * nh * layers * 4)

            for layer in 0 .. layers - 1 do
                let source = layer * w * h * 4
                let target = layer * nw * nh * 4

                for y in 0 .. nh - 1 do
                    let struct (top, middle, bottom) = down[y]
                    let row0 = source + min (h - 1) (2 * y) * w * 4
                    let row1 = source + min (h - 1) (2 * y + 1) * w * 4
                    let row2 = source + min (h - 1) (2 * y + 2) * w * 4
                    let output = target + y * nw * 4

                    for x in 0 .. nw - 1 do
                        let struct (left, centre, right) = across[x]
                        let x0 = 4 * min (w - 1) (2 * x)
                        let x1 = 4 * min (w - 1) (2 * x + 1)
                        let x2 = 4 * min (w - 1) (2 * x + 2)

                        for c in 0..2 do
                            let inline along row =
                                let mutable sum =
                                    left * linearOfByte[int previous[row + x0 + c]]
                                    + centre * linearOfByte[int previous[row + x1 + c]]

                                if right > 0 then
                                    sum <- sum + right * linearOfByte[int previous[row + x2 + c]]

                                int64 sum

                            let mutable sum = int64 top * along row0 + int64 middle * along row1

                            if bottom > 0 then
                                sum <- sum + int64 bottom * along row2

                            next[output + 4 * x + c] <- byteOfLinear[int ((sum + total / 2L) / total)]

                        // Every creative clears to an opaque ground, so coverage never varies.
                        next[output + 4 * x + 3] <- 255uy

            chunks.Add next
            previous <- next
            w <- nw
            h <- nh

        { Width = width
          Height = height
          Layers = layers
          Levels = levels
          Data = Array.concat chunks }

    let private render (width: int) (height: int) (draw: SKCanvas -> unit) =
        use bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul)
        use canvas = new SKCanvas(bitmap)
        draw canvas
        canvas.Flush()
        bitmap.Bytes

    let private homeColours (fixture: BoardFixture) =
        let ground = colourOfLinear fixture.HomePrimary
        ground, readableInk ground (colourOfLinear fixture.HomeSecondary)

    // Closer than this in sRGB, two grounds read as one club from the far stand.
    let private sameClubDistance = 70.0

    /// The away club's own colour, unless it would pass for the home club's.
    let awayColours (fixture: BoardFixture) =
        let homeGround, _ = homeColours fixture
        let packed = fixture.AwayPrimary

        let own =
            if packed = 0u then
                ink
            else
                SKColor(byte (packed >>> 16), byte (packed >>> 8), byte packed)

        let apart (a: byte) (b: byte) =
            (float a - float b) * (float a - float b)

        let difference =
            sqrt (
                apart own.Red homeGround.Red
                + apart own.Green homeGround.Green
                + apart own.Blue homeGround.Blue
            )

        let ground =
            if difference >= sameClubDistance then
                own
            elif contrast homeGround ink >= contrast homeGround white then
                ink
            else
                white

        ground, readableInk ground white

    /// Every strip layer in `BoardLayers` order, with mips.
    let strips (config: BoardConfig) (typefaces: BoardTypefaces) (fixture: BoardFixture) : BoardPixels =
        let homeGround, homeInk = homeColours fixture
        let awayGround, awayInk = awayColours fixture
        let navy = SKColor(18uy, 28uy, 48uy)

        let creatives: (SKCanvas -> unit)[] =
            [| yield fun c -> lockup c typefaces homeGround homeInk homeInk None (fixture.Home.ToUpperInvariant()) None
               yield fun c -> lockup c typefaces awayGround awayInk awayInk None (fixture.Away.ToUpperInvariant()) None
               yield
                   fun c ->
                       let name = fixture.Competition |> Option.defaultValue config.MatchdayText

                       lockup
                           c
                           typefaces
                           navy
                           white
                           (readableInk navy homeGround)
                           (Some "bars")
                           (name.ToUpperInvariant())
                           None
               for sponsor in config.Sponsors do
                   let ground = hex sponsor.Ground
                   let textColour = readableInk ground (hex sponsor.Ink)

                   yield
                       fun c ->
                           lockup
                               c
                               typefaces
                               ground
                               textColour
                               (hex sponsor.Accent)
                               (Some sponsor.Mark)
                               sponsor.Name
                               (if String.IsNullOrWhiteSpace sponsor.Tagline then
                                    None
                                else
                                    Some sponsor.Tagline)
               yield fun c -> goalCreative c typefaces config homeGround homeInk fixture.Home
               yield fun c -> goalCreative c typefaces config awayGround awayInk fixture.Away |]

        let w, h = BoardConfig.stripWidth, BoardConfig.stripHeight
        let level0 = creatives |> Array.map (render w h) |> Array.concat
        withMips w h creatives.Length level0

    let private minuteLabel (minute: int) = $"{minute}'"

    let scoreboard
        (config: BoardConfig)
        (typefaces: BoardTypefaces)
        (fixture: BoardFixture)
        (moment: ScoreboardMoment)
        : BoardPixels =
        let w, h = BoardConfig.scoreboardWidth, BoardConfig.scoreboardHeight
        let fw, fh = float32 w, float32 h
        let homeGround, homeInk = homeColours fixture
        let awayGround, awayInk = awayColours fixture
        let night = SKColor(9uy, 12uy, 18uy)

        let level0 =
            render w h (fun canvas ->
                match moment.GoalHome with
                | ValueSome home ->
                    let ground, textColour, team =
                        if home then
                            homeGround, homeInk, fixture.Home
                        else
                            awayGround, awayInk, fixture.Away

                    canvas.Clear ground

                    fittedText
                        canvas
                        typefaces.Wordmark
                        textColour
                        (fh * 0.42f)
                        (fw * 0.8f)
                        (fw / 2.0f)
                        (fh * 0.62f)
                        config.GoalText
                    |> ignore

                    fittedText
                        canvas
                        typefaces.Label
                        textColour
                        (fh * 0.1f)
                        (fw * 0.8f)
                        (fw / 2.0f)
                        (fh * 0.86f)
                        (team.ToUpperInvariant())
                    |> ignore
                | ValueNone ->
                    canvas.Clear night
                    let competition = fixture.Competition |> Option.defaultValue config.MatchdayText
                    use accent = fill homeGround
                    canvas.DrawRect(SKRect(0.0f, fh * 0.2f, fw, fh * 0.2f + 6.0f), accent)

                    fittedText
                        canvas
                        typefaces.Label
                        white
                        (fh * 0.07f)
                        (fw * 0.8f)
                        (fw / 2.0f)
                        (fh * 0.14f)
                        (competition.ToUpperInvariant())
                    |> ignore

                    // A rim, or a black club's swatch disappears into the screen.
                    use rim = stroke (SKColor(150uy, 158uy, 170uy)) 4.0f

                    for left, ground in [ fw * 0.05f, homeGround; fw * 0.935f, awayGround ] do
                        use swatch = fill ground
                        let box = SKRect(left, fh * 0.34f, left + fw * 0.015f, fh * 0.66f)
                        canvas.DrawRect(box, swatch)
                        canvas.DrawRect(box, rim)

                    let home, away = fixture.Home.ToUpperInvariant(), fixture.Away.ToUpperInvariant()
                    let fit = fittedHeight typefaces.Wordmark (fh * 0.13f) (fw * 0.28f)
                    // One size for both clubs: fitting each alone makes the longer name look like the lesser team.
                    let capHeight = min (fit home) (fit away)

                    for centre, name in [ 0.22f, home; 0.78f, away ] do
                        fittedText
                            canvas
                            typefaces.Wordmark
                            white
                            capHeight
                            (fw * 0.28f)
                            (fw * centre)
                            (fh * 0.565f)
                            name
                        |> ignore

                    fittedText
                        canvas
                        typefaces.Wordmark
                        white
                        (fh * 0.3f)
                        (fw * 0.24f)
                        (fw / 2.0f)
                        (fh * 0.65f)
                        $"{moment.HomeScore} - {moment.AwayScore}"
                    |> ignore

                    use pill = fill (SKColor(30uy, 36uy, 48uy))

                    canvas.DrawRoundRect(
                        SKRect(fw * 0.44f, fh * 0.76f, fw * 0.56f, fh * 0.92f),
                        fh * 0.08f,
                        fh * 0.08f,
                        pill
                    )

                    fittedText
                        canvas
                        typefaces.Label
                        white
                        (fh * 0.09f)
                        (fw * 0.1f)
                        (fw / 2.0f)
                        (fh * 0.885f)
                        (minuteLabel moment.Minute)
                    |> ignore)

        withMips w h 1 level0
