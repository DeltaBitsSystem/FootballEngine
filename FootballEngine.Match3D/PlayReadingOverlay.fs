namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open Fenix.Core
open Fenix.Render
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Client.Views.Components

/// Draws the play reading over the 3D picture: lines on the grass are projected through the camera, captions sit
/// in the free band at the top centre, between the scoreboard and the right-hand panel.
module PlayReadingOverlay =

    // Ground marks float a few centimetres up so they never sink into the projected grass.
    let private groundLift = 0.04f

    /// Ring radius around a player's feet, in metres: wide enough to clear his shadow.
    let private ringMetres = 1.15f

    let private captionTop = 18.0f
    let private captionWidth = 420.0f
    let private captionHeight = 34.0f

    let private project
        (viewProjection: Matrix4x4)
        (width: float32)
        (height: float32)
        (x: float32)
        (y: float32)
        z
        : Point option =
        let clip = Vector4.Transform(Vector4(x, z, -y, 1.0f), viewProjection)

        // Points behind or at the lens have no place on screen.
        if clip.W <= 0.05f then
            None
        else
            Some
                { X = (clip.X / clip.W + 1.0f) * 0.5f * width
                  Y = (1.0f - clip.Y / clip.W) * 0.5f * height }

    let private patternKey =
        function
        | AttackPattern.ThirdMan -> TranslationKey.ReadPatternThirdMan
        | AttackPattern.AttractSwitch -> TranslationKey.ReadPatternAttractSwitch
        | AttackPattern.ExploitDepth -> TranslationKey.ReadPatternExploitDepth
        | AttackPattern.SecureProgression -> TranslationKey.ReadPatternSecureProgression

    let private stageKey =
        function
        | AttackStage.Preparing -> TranslationKey.ReadStagePreparing
        | AttackStage.Connected -> TranslationKey.ReadStageConnected
        | AttackStage.Exploiting -> TranslationKey.ReadStageExploiting

    let private reasonKey =
        function
        | TransitionReason.AwaitingAssessment -> None
        | TransitionReason.LocalAdvantage -> Some TranslationKey.ReadReasonLocalAdvantage
        | TransitionReason.ArrivalTooLate -> Some TranslationKey.ReadReasonArrivalTooLate
        | TransitionReason.Outnumbered -> Some TranslationKey.ReadReasonOutnumbered
        | TransitionReason.MissingCover -> Some TranslationKey.ReadReasonMissingCover
        | TransitionReason.DepthThreat -> Some TranslationKey.ReadReasonDepthThreat
        | TransitionReason.TacticalRestraint -> Some TranslationKey.ReadReasonTacticalRestraint
        | TransitionReason.PressureBroken -> Some TranslationKey.ReadReasonPressureBroken
        | TransitionReason.PressWindowElapsed -> Some TranslationKey.ReadReasonPressWindowElapsed

    let draw
        (canvas: ICanvas)
        (width: int)
        (height: int)
        (frame: RenderFrame)
        (stats: MatchHudStats)
        (reading: PlayReadingView)
        (viewProjection: Matrix4x4)
        =
        let scale = MatchHudLayout.scale width
        let px value = value * scale
        let w, h = float32 width, float32 height
        let tr key = Localization.resolve key []
        let tokens = Theme.currentTokens.Value
        let homeColor = MatchHudRenderer.toColor 0xC93643u stats.HomeColor
        let awayColor = MatchHudRenderer.toColor 0x1457A6u stats.AwayColor
        let sideColor home = if home then homeColor else awayColor
        let white = Color.White
        let family = tokens.Typography.Family

        let textStyle color bold size : TextStyle =
            { FontFamily = family
              Size = px size
              Color = color
              Bold = bold
              Italic = false }

        let ground x y =
            project viewProjection w h x y groundLift

        // Fading by age keeps the newest pass and the newest decision the brightest thing on the grass.
        let fade (age: float) (life: float) =
            float32 (max 70.0 (235.0 * (1.0 - 0.65 * min 1.0 (age / life)))) / 255.0f

        let groundRing (x: float32) (y: float32) (color: Color) (stroke: float32) (dashed: bool) =
            let segments = 28
            let strokeStyle: StrokeStyle = { Width = px stroke; Color = color }
            let path = PathBuilder()
            let mutable started = false

            for i in 0..segments do
                let angle = 2.0f * MathF.PI * float32 i / float32 segments

                match ground (x + ringMetres * MathF.Cos angle) (y + ringMetres * MathF.Sin angle) with
                | Some point ->
                    if started then
                        path.LineTo point
                    else
                        path.MoveTo point
                        started <- true
                | None -> ()

            let built = path.Build()

            if not built.IsEmpty then
                let options =
                    if dashed then
                        PathStrokeOptions.Dashed [| px 7.0f; px 5.0f |]
                    else
                        PathStrokeOptions.Default

                CanvasPaths.drawPathStroked canvas built None strokeStyle options

        let label (text: string) (anchor: Point) (color: Color) =
            let style = textStyle white true 17.0f
            let metrics = canvas.MeasureText(text, style)
            let pad = px 7.0f

            let box: Rect =
                { X = anchor.X - metrics.Width * 0.5f - pad
                  Y = anchor.Y - px 24.0f
                  Width = metrics.Width + pad * 2.0f
                  Height = px 24.0f }

            canvas.DrawRoundedRect(
                box,
                px 5.0f,
                Some { Color = Color.rgba 10uy 14uy 20uy 200uy },
                Some { Width = px 1.5f; Color = color }
            )

            canvas.DrawText(
                text,
                { X = anchor.X - metrics.Width * 0.5f
                  Y = anchor.Y - px 7.0f },
                style
            )

        let playerAt (id: PlayerId) =
            frame.Players |> Array.tryFind (fun p -> p.Id = id && not p.IsSidelined)

        // The back line of the side without the ball: four defenders the attack has to beat, drawn as one line.
        match reading.MoveHome with
        | Some attackingHome ->
            let defenders = PlayReading.backLine frame (not attackingHome) 4

            let points =
                defenders
                |> Array.choose (fun p -> ground (float32 p.Position.X) (float32 p.Position.Y))

            if points.Length >= 2 then
                let lineStroke: StrokeStyle =
                    { Width = px 2.5f
                      Color = (sideColor (not attackingHome)).WithOpacity(150.0f / 255.0f) }

                let path = PathBuilder()
                path.MoveTo points[0]

                for i in 1 .. points.Length - 1 do
                    path.LineTo points[i]

                CanvasPaths.drawPathStroked
                    canvas
                    (path.Build())
                    None
                    lineStroke
                    (PathStrokeOptions.Dashed [| px 12.0f; px 8.0f |])
        | None -> ()

        let arrow (a: Point) (b: Point) (color: Color) (opacity: float32) (order: int option) =
            canvas.DrawLine(
                a,
                b,
                { Width = px 6.0f
                  Color = Color.rgba 0uy 0uy 0uy (byte (opacity * 127.0f)) }
            )

            let arrowColor = color.WithOpacity opacity
            canvas.DrawLine(a, b, { Width = px 3.5f; Color = arrowColor })

            let dx, dy = b.X - a.X, b.Y - a.Y
            let length = MathF.Sqrt(dx * dx + dy * dy)

            if length > px 14.0f then
                let ux, uy = dx / length, dy / length
                let size = px 13.0f
                let head = PathBuilder()
                head.MoveTo b
                head.LineTo(b.X - ux * size - uy * size * 0.55f, b.Y - uy * size + ux * size * 0.55f)
                head.LineTo(b.X - ux * size + uy * size * 0.55f, b.Y - uy * size - ux * size * 0.55f)
                head.Close()
                canvas.DrawPath(head.Build(), Some { Color = arrowColor }, None)

            match order with
            | Some order ->
                let r = px 10.0f

                canvas.DrawRoundedRect(
                    { X = a.X - r
                      Y = a.Y - r
                      Width = r * 2.0f
                      Height = r * 2.0f },
                    r,
                    Some { Color = (Color.rgb 10uy 14uy 20uy).WithOpacity opacity },
                    Some { Width = px 2.0f; Color = arrowColor }
                )

                let numStyle = textStyle (white.WithOpacity opacity) true 13.0f
                let numText = string order
                let metrics = canvas.MeasureText(numText, numStyle)

                canvas.DrawText(
                    numText,
                    { X = a.X - metrics.Width * 0.5f
                      Y = a.Y + px 4.5f },
                    numStyle
                )
            | None -> ()

        // The move in progress: each completed pass as a numbered arrow on the grass.
        match reading.MoveHome with
        | Some home ->
            let color = sideColor home

            // Each pass links the two players where they stand now, so the web of the move follows them as smoothly
            // as the defending line; a player who left the pitch keeps the spot of the pass.
            let spot (id: PlayerId) (x: float) (y: float) =
                match playerAt id with
                | Some p -> ground (float32 p.Position.X) (float32 p.Position.Y)
                | None -> ground (float32 x) (float32 y)

            for pass in reading.Passes do
                let receiver =
                    match pass.Receiver with
                    | Some id -> spot id pass.ToX pass.ToY
                    | None -> ground (float32 pass.ToX) (float32 pass.ToY)

                match spot pass.Passer pass.FromX pass.FromY, receiver with
                | Some a, Some b -> arrow a b color (fade pass.Age PlayReading.passLifeSeconds) (Some pass.Order)
                | _ -> ()

            // The pass in the air, from the passer to the ball, from the moment it leaves the foot.
            match reading.Flight with
            | Some flight when flight.Home = home ->
                match
                    spot flight.Passer flight.FromX flight.FromY,
                    ground (float32 frame.Ball.Position.X) (float32 frame.Ball.Position.Y)
                with
                | Some a, Some b ->
                    let order = (reading.Passes |> List.map _.Order |> List.fold max 0) + 1
                    arrow a b color (235.0f / 255.0f) (Some order)
                | _ -> ()
            | _ -> ()
        | None -> ()

        // The defending decision: who presses, who covers, and why.
        match reading.Transition with
        | Some transition ->
            let color = sideColor transition.Home

            transition.Presser
            |> Option.bind playerAt
            |> Option.iter (fun p ->
                let x, y = float32 p.Position.X, float32 p.Position.Y
                groundRing x y color 3.5f false

                project viewProjection w h x y 2.35f
                |> Option.iter (fun head -> label (tr TranslationKey.ReadPresser) head color))

            transition.Cover
            |> Option.bind playerAt
            |> Option.iter (fun p ->
                let x, y = float32 p.Position.X, float32 p.Position.Y
                groundRing x y (color.WithOpacity(200.0f / 255.0f)) 2.5f true

                project viewProjection w h x y 2.35f
                |> Option.iter (fun head -> label (tr TranslationKey.ReadCover) head color))
        | None -> ()

        match reading.Regain with
        | Some regain ->
            playerAt regain.Player
            |> Option.iter (fun p ->
                let x, y = float32 p.Position.X, float32 p.Position.Y
                let color = sideColor p.IsHome
                groundRing x y white 3.0f false

                let text =
                    match regain.Kind with
                    | RegainInterception -> tr TranslationKey.ReadInterception
                    | RegainTackle -> tr TranslationKey.ReadTackleWon

                project viewProjection w h x y 2.35f
                |> Option.iter (fun head -> label text head color))
        | None -> ()

        // Captions: the attacking side's pattern on the first line, the defending decision on the second.
        let captionX = (w / scale - captionWidth) / 2.0f

        let caption (row: int) (color: Color) (title: string) (detail: string) =
            let y = captionTop + float32 row * (captionHeight + 6.0f)

            let box: Rect =
                { X = px captionX
                  Y = px y
                  Width = px captionWidth
                  Height = px captionHeight }

            canvas.DrawRoundedRect(box, px 6.0f, Some { Color = Color.rgba 10uy 14uy 20uy 215uy }, None)

            canvas.DrawRect(
                { X = box.X
                  Y = box.Y
                  Width = px 6.0f
                  Height = box.Height },
                Some { Color = color },
                None
            )

            let titleStyle = textStyle white true 18.0f
            let detailStyle = textStyle (Color.rgb 200uy 208uy 220uy) false 16.0f
            let titleText = title.ToUpperInvariant()
            let titleMetrics = canvas.MeasureText(titleText, titleStyle)
            let baseline = box.Y + px 23.0f

            canvas.DrawText(titleText, { X = box.X + px 18.0f; Y = baseline }, titleStyle)

            let detailX = box.X + px 18.0f + titleMetrics.Width + px 12.0f

            canvas.DrawText(detail, { X = detailX; Y = baseline }, detailStyle)

        let mutable row = 0

        match reading.Pattern with
        | Some pattern ->
            let detail =
                match pattern.Ended with
                | Some AttackEnd.Completed -> tr TranslationKey.ReadAttackCompleted
                | Some _ -> tr TranslationKey.ReadAttackBroken
                | None -> tr (stageKey pattern.Stage)

            let passes =
                match reading.MoveHome with
                | Some home when home = pattern.Home && not reading.Passes.IsEmpty ->
                    let count = reading.Passes |> List.map _.Order |> List.max
                    " · " + Localization.resolve TranslationKey.ReadPasses [ "count", string count ]
                | _ -> ""

            caption row (sideColor pattern.Home) (tr (patternKey pattern.Pattern)) (detail + passes)
            row <- row + 1
        | None -> ()

        match reading.Transition with
        | Some transition ->
            let title =
                match transition.Ended, transition.Mode with
                | Some TransitionEnd.Recovered, _ -> tr TranslationKey.ReadRecovered
                | Some TransitionEnd.PressureBeaten, _ -> tr TranslationKey.ReadPressureBeaten
                | _, TransitionMode.Counterpress -> tr TranslationKey.ReadCounterpress
                | _, TransitionMode.Retreat -> tr TranslationKey.ReadRetreat
                | _, TransitionMode.Assessing -> tr TranslationKey.ReadAssessing

            let detail =
                transition.Reason
                |> Option.bind reasonKey
                |> Option.map tr
                |> Option.defaultValue ""

            caption row (sideColor transition.Home) title detail
        | None -> ()
