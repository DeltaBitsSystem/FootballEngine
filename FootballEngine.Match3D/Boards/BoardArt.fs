namespace FootballEngine.Client.Match3D

#nowarn "9" "51"

open System
open System.Numerics
open Microsoft.FSharp.NativeInterop
open Silk.NET.WebGPU
open Fenix.Core
open Fenix.Gpu
open Fenix.Render
open Fenix.Render.WebGPU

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
        /// Whose badges the scoreboard shows; none before the match has dressed its players.
        Kits: struct (FootballEngine.Domain.ClubKit * FootballEngine.Domain.ClubKit) voption
    }

/// The scoreboard's moment: redrawn only when one of these changes.
[<Struct>]
type ScoreboardMoment =
    { HomeScore: int
      AwayScore: int
      Minute: int
      GoalHome: bool voption }

type BoardTypefaces = { Wordmark: string; Label: string }

/// RGBA8 sRGB pixels with every mip level, level-major and then layer, as `GpuTexture.UploadLevel` consumes them.
type BoardPixels =
    { Width: int
      Height: int
      Layers: int
      Levels: int
      Data: byte[] }

/// Original board artwork drawn at one texel per diode via Fenix ICanvas + WebGpuUiRenderer:
/// club and competition wordmarks, the invented sponsors of boards.json, goal takeovers and the scoreboard.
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

        Color.rgb (byteOf c.X) (byteOf c.Y) (byteOf c.Z)

    let private hex (value: string) = Color.hex value

    let private luminance (c: Color) =
        let l (b: byte) = srgbToLinear (float32 b / 255.0f)
        0.2126f * l c.R + 0.7152f * l c.G + 0.0722f * l c.B

    /// WCAG contrast ratio: boards are read from 60 m in motion, so ink must clear 3:1 against its ground.
    let contrast (a: Color) (b: Color) =
        let la, lb = luminance a, luminance b
        (max la lb + 0.05f) / (min la lb + 0.05f)

    let private white = Color.rgb 246uy 247uy 249uy
    let private ink = Color.rgb 16uy 20uy 27uy

    /// The preferred ink when it reads, else whichever of near-white and near-black reads better on the ground.
    let readableInk (ground: Color) (preferred: Color) =
        if contrast ground preferred >= 3.0f then preferred
        elif contrast ground white >= contrast ground ink then white
        else ink

    let private fillOf (colour: Color) : FillStyle option = Some { Color = colour }

    let private strokeOf (colour: Color) (width: float32) : StrokeStyle = { Width = width; Color = colour }

    let private textStyle (family: string) (size: float32) (colour: Color) (bold: bool) : TextStyle =
        { FontFamily = family
          Size = size
          Color = colour
          Bold = bold
          Italic = false }

    /// The font size at which `content` fits `maxWidth`, never above `capHeight * 1.15`.
    let private fittedSize
        (canvas: ICanvas)
        (family: string)
        (capHeight: float32)
        (maxWidth: float32)
        (content: string)
        =
        let baseSize = capHeight * 1.15f
        let m = canvas.MeasureText(content, textStyle family baseSize white true)

        if m.Width > maxWidth && m.Width > 1.0f then
            baseSize * maxWidth / m.Width
        else
            baseSize

    /// Centred text scaled down to fit `maxWidth`; returns the drawn width so lockups can place a mark beside it.
    let private fittedText
        (canvas: ICanvas)
        (family: string)
        (colour: Color)
        (capHeight: float32)
        (maxWidth: float32)
        (centreX: float32)
        (baseline: float32)
        (content: string)
        =
        let size = fittedSize canvas family capHeight maxWidth content
        let style = textStyle family size colour true
        let m = canvas.MeasureText(content, style)

        canvas.DrawText(
            content,
            { X = centreX - m.Width / 2.0f
              Y = baseline },
            style
        )

        m.Width

    /// Original geometric marks named in boards.json; each fits a square of side `size` centred at (x, y).
    let private drawMark (canvas: ICanvas) (kind: string) (colour: Color) (x: float32) (y: float32) (size: float32) =
        let half = size / 2.0f
        let line = strokeOf colour (size * 0.12f)
        let solid = fillOf colour

        match kind with
        | "arc" ->
            for k in 0..2 do
                let r = half * (0.45f + 0.27f * float32 k)

                let path =
                    { Commands =
                        [ PathCommand.ArcTo(
                              { X = x; Y = y + half * 0.35f },
                              r,
                              r,
                              200.0f * MathF.PI / 180.0f,
                              140.0f * MathF.PI / 180.0f
                          ) ]
                      FillRule = FillRule.NonZero }

                canvas.DrawPath(path, None, Some line)
        | "chevron" ->
            for k in 0..1 do
                let dx = (float32 k - 0.5f) * half * 0.8f

                let path =
                    { Commands =
                        [ PathCommand.MoveTo
                              { X = x + dx - half * 0.35f
                                Y = y - half * 0.7f }
                          PathCommand.LineTo { X = x + dx + half * 0.35f; Y = y }
                          PathCommand.LineTo
                              { X = x + dx - half * 0.35f
                                Y = y + half * 0.7f } ]
                      FillRule = FillRule.NonZero }

                canvas.DrawPath(path, None, Some line)
        | "hexagon" ->
            let cmds =
                [ for k in 0..5 do
                      let a = MathF.PI / 3.0f * float32 k + MathF.PI / 6.0f

                      let pt =
                          { X = x + half * 0.8f * MathF.Cos a
                            Y = y + half * 0.8f * MathF.Sin a }

                      if k = 0 then
                          PathCommand.MoveTo pt
                      else
                          PathCommand.LineTo pt
                  PathCommand.Close ]

            canvas.DrawPath(
                { Commands = cmds
                  FillRule = FillRule.NonZero },
                None,
                Some line
            )

            let cr = half * 0.2f

            canvas.DrawRoundedRect(
                { X = x - cr
                  Y = y - cr
                  Width = cr * 2f
                  Height = cr * 2f },
                cr,
                solid,
                None
            )
        | "wave" ->
            let cmds =
                [ for k in 0..32 do
                      let t = float32 k / 32.0f

                      let pt =
                          { X = x - half * 0.85f + t * size * 0.85f
                            Y = y + MathF.Sin(t * MathF.PI * 2.0f) * half * 0.38f }

                      if k = 0 then
                          PathCommand.MoveTo pt
                      else
                          PathCommand.LineTo pt ]

            canvas.DrawPath(
                { Commands = cmds
                  FillRule = FillRule.NonZero },
                None,
                Some line
            )
        | _ ->
            for k in 0..2 do
                let h = size * (0.35f + 0.25f * float32 k)
                let left = x - half * 0.8f + float32 k * half * 0.6f

                canvas.DrawRect(
                    { X = left
                      Y = y + half * 0.8f - h
                      Width = half * 0.4f
                      Height = h },
                    solid,
                    None
                )

    // Panels wider than a creative repeat its edge column, so nothing but ground may reach the first coarse texel.
    let private dividerLeft = 18.0f

    /// One centred lockup: a panel is one creative, so a wordmark is whole on every panel of every run.
    let private lockup
        (canvas: ICanvas)
        (typefaces: BoardTypefaces)
        (ground: Color)
        (textColour: Color)
        (accent: Color)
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
        canvas.DrawRect(
            { X = dividerLeft
              Y = h * 0.18f
              Width = h * 0.06f
              Height = h * 0.64f },
            fillOf accent,
            None
        )

    let private chevronTrain (canvas: ICanvas) (colour: Color) (fromX: float32) (toX: float32) (pointRight: bool) =
        let h = float32 BoardConfig.stripHeight
        let paint = strokeOf colour (h * 0.1f)
        let step = h * 0.42f
        let mutable x = fromX

        while x + step <= toX do
            let tip, tail =
                if pointRight then
                    x + step * 0.6f, x
                else
                    x, x + step * 0.6f

            let path =
                { Commands =
                    [ PathCommand.MoveTo { X = tail; Y = h * 0.25f }
                      PathCommand.LineTo { X = tip; Y = h * 0.5f }
                      PathCommand.LineTo { X = tail; Y = h * 0.75f } ]
                  FillRule = FillRule.NonZero }

            canvas.DrawPath(path, None, Some paint)
            x <- x + step

    let private goalCreative
        (canvas: ICanvas)
        (typefaces: BoardTypefaces)
        (config: BoardConfig)
        (ground: Color)
        (textColour: Color)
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

    let private linearSteps = 16383

    let private linearOfByte =
        Array.init 256 (fun i -> int (MathF.Round(srgbToLinear (float32 i / 255.0f) * float32 linearSteps)))

    let private byteOfLinear =
        Array.init (linearSteps + 1) (fun i ->
            byte (MathF.Round(linearToSrgb (float32 i / float32 linearSteps) * 255.0f)))

    let private filterTaps (size: int) =
        if size = 1 then
            [| struct (1, 0, 0) |], 1
        elif size % 2 = 0 then
            Array.create (size / 2) (struct (1, 1, 0)), 2
        else
            let n = size / 2
            Array.init n (fun at -> struct (n - at, n, at + 1)), size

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

    let private renderBatch (width: int) (height: int) (draws: (ICanvas -> unit)[]) : byte[] =
        use gpu = GpuDevice.Create()
        use offscreen = new OffscreenCanvasRenderer(gpu, TextureFormat.Rgba8Unorm)

        draws
        |> Array.map (fun paint -> offscreen.RenderPixels(width, height, 1f, Color.Transparent, paint).Pixels)
        |> Array.concat

    let private homeColours (fixture: BoardFixture) =
        let ground = colourOfLinear fixture.HomePrimary
        ground, readableInk ground (colourOfLinear fixture.HomeSecondary)

    let private sameClubDistance = 70.0

    /// The away club's own colour, unless it would pass for the home club's.
    let awayColours (fixture: BoardFixture) =
        let homeGround, _ = homeColours fixture
        let packed = fixture.AwayPrimary

        let own =
            if packed = 0u then
                ink
            else
                Color.rgb (byte (packed >>> 16)) (byte (packed >>> 8)) (byte packed)

        let apart (a: byte) (b: byte) =
            (float a - float b) * (float a - float b)

        let difference =
            sqrt (apart own.R homeGround.R + apart own.G homeGround.G + apart own.B homeGround.B)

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
        let navy = Color.rgb 18uy 28uy 48uy

        let creatives: (ICanvas -> unit)[] =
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
        let level0 = renderBatch w h creatives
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
        let night = Color.rgb 9uy 12uy 18uy

        let level0 =
            renderBatch
                w
                h
                [| fun canvas ->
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

                           canvas.DrawRect(
                               { X = 0.0f
                                 Y = fh * 0.2f
                                 Width = fw
                                 Height = 6.0f },
                               fillOf homeGround,
                               None
                           )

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

                           match fixture.Kits with
                           | ValueNone -> ()
                           | ValueSome(struct (home, away)) ->
                               for centre, kit in [ 0.2f, home; 0.8f, away ] do
                                   let size = fh * 0.4f

                                   ClubCrest.draw
                                       canvas
                                       { X = fw * centre - size / 2.0f
                                         Y = fh * 0.255f
                                         Width = size
                                         Height = size }
                                       kit

                           let home, away = fixture.Home.ToUpperInvariant(), fixture.Away.ToUpperInvariant()
                           let fit = fittedSize canvas typefaces.Wordmark (fh * 0.12f) (fw * 0.32f)
                           let capHeight = min (fit home) (fit away)

                           for centre, name in [ 0.2f, home; 0.8f, away ] do
                               fittedText
                                   canvas
                                   typefaces.Wordmark
                                   white
                                   capHeight
                                   (fw * 0.32f)
                                   (fw * centre)
                                   (fh * 0.81f)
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

                           canvas.DrawRoundedRect(
                               { X = fw * 0.44f
                                 Y = fh * 0.76f
                                 Width = fw * 0.12f
                                 Height = fh * 0.16f },
                               fh * 0.08f,
                               fillOf (Color.rgb 30uy 36uy 48uy),
                               None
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
                           |> ignore |]

        withMips w h 1 level0
