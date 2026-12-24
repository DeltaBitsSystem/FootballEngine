namespace FootballEngine.Client.Match3D

open System
open Fenix.Core
open Fenix.Render
open FootballEngine
open FootballEngine.Client.Views.Components
open FootballEngine.LiveMatch

module MatchHudRenderer =
    let periodLabel (period: MatchPeriod) =
        match period with
        | FirstHalf -> "1T"
        | HalfTimeInterval -> "DESC"
        | SecondHalf -> "2T"
        | ExtraTimeFirstHalf -> "1TE"
        | ExtraTimeInterval -> "DESC"
        | ExtraTimeSecondHalf -> "2TE"
        | PenaltyShootout -> "PEN"
        | FullTime -> "FIN"

    /// A dark kit is lifted halfway to white, or a black bar or badge would vanish on the night panels.
    let toColor fallback packed : Color =
        let packed = if packed = 0u then fallback else packed
        let channel shift = float32 ((packed >>> shift) &&& 255u)
        let r, g, b = channel 16, channel 8, channel 0
        let luminance = (0.2126f * r + 0.7152f * g + 0.0722f * b) / 255.0f

        let lift value =
            if luminance < 0.25f then (value + 255.0f) / 2.0f else value

        Color.rgb (byte (lift r)) (byte (lift g)) (byte (lift b))

    let private initials (name: string) =
        if String.IsNullOrWhiteSpace name then
            "FC"
        else
            name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            |> Array.truncate 2
            |> Array.map (fun part -> part[0].ToString())
            |> String.concat ""

    let private abbreviation (name: string) =
        if String.IsNullOrWhiteSpace name then
            "FC"
        else
            name.Trim().ToUpperInvariant()
            |> fun text -> if text.Length > 3 then text.Substring(0, 3) else text

    let drawRegions
        (canvas: ICanvas)
        (width: int)
        (height: int)
        (insets: MatchHudInsets)
        (dirty: MatchHudDirty)
        (frame: RenderFrame)
        (stats: MatchHudStats)
        (performance: (float * float) option)
        (face: ImageHandle option)
        =
        canvas.Clear(Color.Transparent)

        let scale = MatchHudLayout.scale width
        let px value = value * scale
        let tokens = Theme.currentTokens.Value
        let colors = tokens.Colors
        let localized key = Localization.resolve key []
        let homeColor = toColor 0xC93643u stats.HomeColor
        let awayColor = toColor 0x1457A6u stats.AwayColor
        let white = Color.hex colors.TextPrimary
        let muted = Color.hex colors.TextSecondary
        let accent = Color.hex colors.Accent
        let warning = Color.hex colors.Warning
        let negative = Color.hex colors.Negative
        let border = Color.hex colors.BorderSubtle
        let panelColor = (Color.hex colors.Canvas).WithOpacity(245.0f / 255.0f)
        let miniPanelColor = (Color.hex colors.Surface1).WithOpacity(210.0f / 255.0f)
        let fontFamily = tokens.Typography.Family

        let textStyle color bold size : TextStyle =
            { FontFamily = fontFamily
              Size = px size
              Color = color
              Bold = bold
              Italic = false }

        let textAligned
            (centered: bool)
            (color: Color)
            (bold: bool)
            (size: float32)
            (x: float32)
            (baselineY: float32)
            (content: string)
            =
            let style = textStyle color bold size
            let metrics = canvas.MeasureText(content, style)
            let drawX = if centered then px x - metrics.Width * 0.5f else px x
            let drawY = px baselineY
            canvas.DrawText(content, { X = drawX; Y = drawY }, style)

        let text color bold size x y content =
            textAligned false color bold size x y content

        let fittedText color bold size x y maxWidth (content: string) =
            let style = textStyle color bold size
            let widthLimit = px maxWidth
            let mutable label = content

            while label.Length > 1 && canvas.MeasureText(label, style).Width > widthLimit do
                label <- label.Substring(0, label.Length - 1)

            text color bold size x y (if label <> content then label.TrimEnd() + "…" else label)

        let panel x y w h (fillColor: Color) =
            let bounds: Rect =
                { X = px x
                  Y = px y
                  Width = px w
                  Height = px h }

            let radius = px (float32 tokens.Radii.Panel)

            let edge: StrokeStyle =
                { Width = max 1.0f (px 1.0f)
                  Color = border.WithOpacity(190.0f / 255.0f) }

            canvas.DrawRoundedRect(bounds, radius, Some { Color = fillColor }, Some edge)

        let drawCircle x y radius fill stroke =
            let diameter = px (radius * 2.0f)

            canvas.DrawRoundedRect(
                { X = px (x - radius)
                  Y = px (y - radius)
                  Width = diameter
                  Height = diameter },
                px radius,
                fill,
                stroke
            )

        let line color thickness x1 y1 x2 y2 =
            canvas.DrawLine({ X = px x1; Y = px y1 }, { X = px x2; Y = px y2 }, { Width = px thickness; Color = color })

        let top = MatchHudLayout.top
        let scoreX = MatchHudLayout.scoreX
        let scoreY = top
        let scoreWidth = MatchHudLayout.scoreWidth
        let scoreHeight = MatchHudLayout.scoreHeight

        if dirty.All || dirty.Scoreboard then
            panel scoreX scoreY scoreWidth scoreHeight panelColor

            fittedText
                muted
                true
                11.0f
                (scoreX + 16.0f)
                (scoreY + 19.0f)
                312.0f
                (frame.CompetitionName |> Option.defaultValue "MATCH DAY")

            drawCircle (scoreX + scoreWidth - 21.0f) (scoreY + 16.0f) 3.5f (Some { Color = accent }) None

            let drawBadge cx cy (fillColor: Color) (label: string) =
                let luma =
                    0.2126f * float32 fillColor.R
                    + 0.7152f * float32 fillColor.G
                    + 0.0722f * float32 fillColor.B

                let isLight = luma > 155.0f

                // Crisp ring separates light/dark club badges from the scoreboard surface.
                let ring: StrokeStyle =
                    { Width = max 1.5f (px 1.8f)
                      Color =
                        if isLight then
                            Color.rgba 210uy 38uy 48uy 230uy
                        else
                            border.WithOpacity(210.0f / 255.0f) }

                drawCircle cx cy 17.0f (Some { Color = fillColor }) (Some ring)
                let ink = if isLight then Color.rgb 20uy 24uy 32uy else white
                textAligned true ink true 10.0f cx (cy + 3.5f) label

            let badgeY = scoreY + 43.0f
            drawBadge (scoreX + 39.0f) badgeY homeColor (initials frame.HomeName)
            text white true 19.0f (scoreX + 66.0f) (badgeY + 7.0f) (abbreviation stats.HomeShortName)
            text white true 32.0f (scoreX + 170.0f) (badgeY + 11.0f) (string frame.HomeScore)
            text muted false 25.0f (scoreX + 206.0f) (badgeY + 9.0f) "–"
            text white true 32.0f (scoreX + 232.0f) (badgeY + 11.0f) (string frame.AwayScore)

            let awayBadgeX = scoreX + scoreWidth - 36.0f
            drawBadge awayBadgeX badgeY awayColor (initials frame.AwayName)
            text white true 19.0f (scoreX + 269.0f) (badgeY + 7.0f) (abbreviation stats.AwayShortName)

        if dirty.All || dirty.Clock then
            let clock = BroadcastClock.format stats.Clock
            let clockX = scoreX + 123.0f
            let clockY = scoreY + scoreHeight
            let clockWidth = 184.0f
            panel clockX clockY clockWidth 35.0f panelColor
            text white true 23.0f (clockX + 23.0f) (clockY + 27.0f) clock

            line
                (border.WithOpacity(190.0f / 255.0f))
                1.0f
                (clockX + 133.0f)
                (clockY + 8.0f)
                (clockX + 133.0f)
                (clockY + 27.0f)

            text muted true 13.0f (clockX + 145.0f) (clockY + 24.0f) (periodLabel stats.Period)

        if dirty.All || dirty.Performance then
            match performance with
            | Some(fps, milliseconds) ->
                let fpsX = MatchHudLayout.fpsX width insets
                panel fpsX top MatchHudLayout.fpsWidth MatchHudLayout.fpsHeight miniPanelColor

                let dotColor =
                    if fps >= 55.0 then accent
                    elif fps >= 35.0 then warning
                    else negative

                drawCircle (fpsX + 14.0f) (top + 15.0f) 4.0f (Some { Color = dotColor }) None
                text white true 12.5f (fpsX + 24.0f) (top + 19.5f) (sprintf "%.0f FPS" fps)
                text muted false 11.0f (fpsX + 78.0f) (top + 19.5f) (sprintf "· %.1f ms" milliseconds)
            | None -> ()

        if dirty.All || dirty.Carrier then
            match frame.Players |> Array.tryFind _.HasBall with
            | Some carrier ->
                let cardX = scoreX
                let cardY = MatchHudLayout.carrierYWith width height insets
                let cardWidth = 350.0f
                let cardHeight = 104.0f
                panel cardX cardY cardWidth cardHeight panelColor

                let frameOf size : Rect =
                    { X = px (cardX + 47.0f - size / 2.0f)
                      Y = px (cardY + 52.0f - size / 2.0f)
                      Width = px size
                      Height = px size }

                match face with
                | Some image ->
                    canvas.DrawRoundedRect(frameOf 76.0f, px 14.0f, Some { Color = border }, None)

                    canvas.DrawImage(
                        image,
                        frameOf 76.0f,
                        { ImageOptions.Default with
                            CornerRadius = px 14.0f }
                    )
                | None -> canvas.DrawRoundedRect(frameOf 76.0f, px 14.0f, Some { Color = border }, None)

                text accent true 11.0f (cardX + 91.0f) (cardY + 23.0f) (localized TranslationKey.MatchBallCarrier)
                fittedText white true 19.0f (cardX + 91.0f) (cardY + 49.0f) 240.0f carrier.ShortName

                let tired = carrier.Condition < 65

                let conditionColor =
                    if carrier.Condition < 45 then negative
                    elif tired then warning
                    else accent

                text
                    conditionColor
                    true
                    11.0f
                    (cardX + 91.0f)
                    (cardY + 73.0f)
                    (localized (
                        if tired then
                            TranslationKey.MatchTired
                        else
                            TranslationKey.MatchFit
                    ))

                text white false 11.0f (cardX + 236.0f) (cardY + 73.0f) (sprintf "%d%%" carrier.Condition)

                let conditionY = cardY + 84.0f

                let conditionBounds: Rect =
                    { X = px (cardX + 91.0f)
                      Y = px conditionY
                      Width = px 237.0f
                      Height = px 7.0f }

                let fillWidth = 237.0f * float32 (max 0 (min 100 carrier.Condition)) / 100.0f

                let fillBounds: Rect =
                    { X = px (cardX + 91.0f)
                      Y = px conditionY
                      Width = px fillWidth
                      Height = px 7.0f }

                canvas.DrawRoundedRect(conditionBounds, px 3.5f, Some { Color = border }, None)
                canvas.DrawRoundedRect(fillBounds, px 3.5f, Some { Color = conditionColor }, None)
            | None -> ()

        if dirty.All || dirty.Minimap then
            let mapWidth = MatchHudLayout.mapWidth
            let mapHeight = MatchHudLayout.mapHeight
            let mapX = MatchHudLayout.mapXWith width insets
            let mapY = MatchHudLayout.mapYWith width height insets
            panel mapX mapY mapWidth mapHeight miniPanelColor

            let pitchX = mapX + 10.0f
            let pitchY = mapY + 12.0f
            let pitchWidth = mapWidth - 20.0f
            let pitchHeight = mapHeight - 24.0f
            let pitchColor = muted.WithOpacity(185.0f / 255.0f)

            let pitchLine x1 y1 x2 y2 = line pitchColor 1.0f x1 y1 x2 y2

            pitchLine pitchX pitchY (pitchX + pitchWidth) pitchY
            pitchLine pitchX (pitchY + pitchHeight) (pitchX + pitchWidth) (pitchY + pitchHeight)
            pitchLine pitchX pitchY pitchX (pitchY + pitchHeight)
            pitchLine (pitchX + pitchWidth) pitchY (pitchX + pitchWidth) (pitchY + pitchHeight)
            pitchLine (pitchX + pitchWidth / 2.0f) pitchY (pitchX + pitchWidth / 2.0f) (pitchY + pitchHeight)
            let boxWidth = 29.0f
            let boxTop = pitchY + pitchHeight * 0.23f
            let boxBottom = pitchY + pitchHeight * 0.77f
            pitchLine (pitchX + boxWidth) boxTop (pitchX + boxWidth) boxBottom
            pitchLine pitchX boxTop (pitchX + boxWidth) boxTop
            pitchLine pitchX boxBottom (pitchX + boxWidth) boxBottom
            pitchLine (pitchX + pitchWidth - boxWidth) boxTop (pitchX + pitchWidth - boxWidth) boxBottom
            pitchLine (pitchX + pitchWidth - boxWidth) boxTop (pitchX + pitchWidth) boxTop
            pitchLine (pitchX + pitchWidth - boxWidth) boxBottom (pitchX + pitchWidth) boxBottom

            drawCircle
                (pitchX + pitchWidth / 2.0f)
                (pitchY + pitchHeight / 2.0f)
                (pitchHeight * 0.18f)
                None
                (Some { Width = px 1.0f; Color = pitchColor })

            for player in frame.Players do
                let playerX = pitchX + float32 ((player.Position.X + 52.5) / 105.0) * pitchWidth
                let playerY = pitchY + float32 ((player.Position.Y + 34.0) / 68.0) * pitchHeight

                let fillColor = if player.IsHome then homeColor else awayColor
                drawCircle playerX playerY (if player.HasBall then 4.2f else 2.7f) (Some { Color = fillColor }) None

                if player.HasBall then
                    drawCircle playerX playerY 6.5f None (Some { Width = px 1.5f; Color = accent })

            let ballX = pitchX + float32 ((frame.Ball.Position.X + 52.5) / 105.0) * pitchWidth
            let ballY = pitchY + float32 ((frame.Ball.Position.Y + 34.0) / 68.0) * pitchHeight
            drawCircle ballX ballY 2.5f (Some { Color = Color.rgb 255uy 221uy 111uy }) None

    let draw
        (canvas: ICanvas)
        (width: int)
        (height: int)
        (frame: RenderFrame)
        (stats: MatchHudStats)
        (performance: (float * float) option)
        (face: ImageHandle option)
        =
        drawRegions canvas width height MatchHudInsets.zero MatchHudDirty.all frame stats performance face


[<Sealed>]
type RetainedMatchHud(width: int, height: int) =
    let mutable previous: MatchHudSnapshot option = None
    let mutable tokens = Theme.currentTokens.Value
    let mutable locale = Localization.active ()
    let mutable overlayShown = false
    let mutable lastInsets = MatchHudInsets.zero

    /// `overlay` draws over the whole picture after the widgets. It moves with the camera every frame, so while it is
    /// on, and on the frame it goes off, the whole HUD is redrawn instead of its dirty widgets.
    member _.Update
        (
            canvas: ICanvas,
            frame,
            stats,
            performance,
            face: ImageHandle option,
            overlay: (ICanvas -> unit) option,
            ?insets: MatchHudInsets
        ) : HudRect[] =
        let activeInsets = defaultArg insets MatchHudInsets.zero

        let current =
            { Frame = frame
              Stats = stats
              Performance = performance
              Face = face }

        let nextTokens = Theme.currentTokens.Value
        let nextLocale = Localization.active ()

        if
            tokens <> nextTokens
            || locale <> nextLocale
            || overlay.IsSome
            || overlayShown
            || activeInsets <> lastInsets
        then
            previous <- None

        overlayShown <- overlay.IsSome
        lastInsets <- activeInsets

        let _, regions =
            MatchHudInvalidation.evaluate width height activeInsets previous current

        if regions.Length > 0 then
            MatchHudRenderer.drawRegions canvas width height activeInsets MatchHudDirty.all frame stats performance face
            overlay |> Option.iter (fun draw -> draw canvas)

        tokens <- nextTokens
        locale <- nextLocale
        previous <- Some current
        regions

    interface IDisposable with
        member _.Dispose() = ()
