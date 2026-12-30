namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Leaves
open Fenix.Dsl.Props
open Fenix.Controls
open Fenix.Render
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.AppMsgs
open Fenix.Icons
open FootballEngine.Client.Match3D

/// Layout and visual primitives shared by the Fenix screens. They read `Palette`, which
/// `Palette.sync` refreshes from the game's appearance settings on every view.
module Ui =

    let fill = Palette.fill
    let stroke = Palette.stroke

    let label (style: TextStyle) (content: string) (props: Prop list) : Element =
        text content ([ textStyle style; textAlign TextAlign.Left ] @ props)

    let body size color content props =
        label (Palette.body size color) content props

    let bold size color content props =
        label (Palette.bodyBold size color) content props

    /// The tone a position reads in: keepers, defenders, midfielders, forwards.
    let positionTone (position: Position) : Tone =
        match position with
        | GK -> Tone.Warning
        | DC
        | DL
        | DR
        | WBL
        | WBR -> Tone.Info
        | DM
        | MC
        | ML
        | MR -> Tone.Success
        | AMC
        | AML
        | AMR
        | ST -> Tone.Highlight

    let positionBadge (position: Position) : Element =
        Badge.create (positionTone position) (string position) [ fontSize 9.5f ]

    let buttonIcon (kind: IconKind option) = kind |> Option.map UiIcons.glyph

    let crest (kit: ClubKit) (size: float32) : Element =
        Drawing.create [ width size; height size ] (fun context ->
            FootballEngine.Client.Match3D.ClubCrest.draw context.Canvas context.Bounds kit)

    // The woven ends are a little longer than the scarf is wide, and the threads of the fringe thin enough to look loose.
    let private scarfEnd = 0.95f
    let private fringeLength = 0.22f
    let private fringeThread = 3f

    // Under this ratio the club's second colour cannot be told from its first, and the trim takes its place.
    let private weaveContrast = 1.5

    // Wool gives back less light than a lit white panel, falls darker towards its lower fold and shows its rows of
    // stitches up close.
    let private woolShade = Palette.color "#0A1020"
    let private woolTop = 0.05f
    let private woolBottom = 0.24f
    let private stitchRow = 3f
    let private stitchDepth = 0.06f

    let private drawScarf (canvas: ICanvas) (bounds: Rect) (ground: Color) (weave: Color) (pattern: KitPattern) =
        let size = bounds.Height
        let fringe = size * fringeLength
        let tip = size * scarfEnd
        let wool = bounds.Width - fringe * 2f

        let block x y w h color =
            canvas.DrawRect({ X = x; Y = y; Width = w; Height = h }, Some(fill color), None)

        block (bounds.X + fringe) bounds.Y wool size ground

        for start in [ bounds.X + fringe; bounds.Right - fringe - tip ] do
            match pattern with
            | Plain -> block (start + tip * 0.4f) bounds.Y (tip * 0.2f) size weave
            | Stripes ->
                for index in 0..2 do
                    block (start + tip * (0.12f + 0.3f * float32 index)) bounds.Y (tip * 0.16f) size weave
            | Hoops ->
                for index in 0..1 do
                    block start (bounds.Y + size * (0.2f + 0.4f * float32 index)) tip (size * 0.2f) weave
            | Band -> block start (bounds.Y + size * 0.36f) tip (size * 0.28f) weave
            | Halves -> block start (bounds.Y + size / 2f) tip (size / 2f) weave
            | Sash ->
                let point x y : Point =
                    { X = start + tip * x
                      Y = bounds.Y + size * y }

                canvas.DrawPath(
                    Path.Create(
                        NonZero,
                        [ PathCommand.MoveTo(point 0.15f 0f)
                          PathCommand.LineTo(point 0.5f 0f)
                          PathCommand.LineTo(point 0.85f 1f)
                          PathCommand.LineTo(point 0.5f 1f)
                          PathCommand.Close ]
                    ),
                    Some(fill weave),
                    None
                )

        let threads = int (size / (fringeThread * 2f))

        for start in [ bounds.X; bounds.Right - fringe ] do
            for index in 0 .. threads - 1 do
                block
                    start
                    (bounds.Y + (float32 index + 0.25f) * size / float32 threads)
                    fringe
                    fringeThread
                    (if index % 2 = 0 then ground else weave)

        for row in 1 .. int (size / stitchRow) - 1 do
            block (bounds.X + fringe) (bounds.Y + float32 row * stitchRow) wool 1f (woolShade.WithOpacity stitchDepth)

        canvas.DrawRectGradient(
            bounds,
            LinearGradient.Vertical(woolShade.WithOpacity woolTop, woolShade.WithOpacity woolBottom),
            None
        )

    // A name that would need letters under this share of the asked size is knitted in two rows instead.
    let private oneRowShare = 0.7f

    /// The name in the widest letters that fit between the woven ends: a club's name is never cut short on its scarf.
    let private drawScarfName (context: DrawContext) (name: string) (color: Color) (textSize: float32) =
        let bounds = context.Bounds
        let room = bounds.Width - 2f * bounds.Height * (scarfEnd + fringeLength) - 8f

        let widthAt size row =
            (context.Canvas.MeasureText(row, Palette.display size color)).Width

        let fitted rows =
            rows
            |> List.map (fun row -> textSize * min 1f (room / widthAt textSize row))
            |> List.min

        let rows =
            match name.Split ' ' |> List.ofArray with
            | _ :: _ :: _ as words when fitted [ name ] < textSize * oneRowShare ->
                [ 1 .. words.Length - 1 ]
                |> List.map (fun cut ->
                    [ words |> List.truncate cut |> String.concat " "
                      words |> List.skip cut |> String.concat " " ])
                |> List.minBy (List.map (widthAt textSize) >> List.max)
            | _ -> [ name ]

        let size = min (fitted rows) (bounds.Height * 0.8f / float32 rows.Length)
        let style = Palette.display size color
        let rowHeight = size * 1.05f
        let top = bounds.Y + (bounds.Height - rowHeight * float32 rows.Length) / 2f

        rows
        |> List.iteri (fun index row ->
            let metrics = context.Canvas.MeasureText(row, style)

            context.Canvas.DrawText(
                row,
                { X = bounds.X + (bounds.Width - metrics.Width) / 2f
                  Y =
                    top
                    + rowHeight * float32 index
                    + (rowHeight - metrics.Height) / 2f
                    + metrics.Baseline },
                style
            ))

    /// The colours of a club's scarf: the wool, the pattern woven into it and the letters of the name.
    let scarfColors (kit: ClubKit) (textSize: float32) : Color * Color * Color =
        let ground = Palette.color kit.Primary
        let secondary = Palette.color kit.Secondary
        let trim = Palette.color kit.Trim

        let weave =
            if Contrast.ratio secondary ground >= weaveContrast then
                secondary
            else
                trim

        // The club's own second colour when it can be read on the first, and black or white when it cannot.
        let letters =
            if Contrast.ratio weave ground >= Contrast.requiredRatio textSize true then
                weave
            else
                [ Palette.color "#FFFFFF"; Palette.color "#0A1020" ]
                |> List.maxBy (fun color -> Contrast.ratio color ground)

        ground, weave, letters

    /// A club as its supporters carry it: a scarf in the pattern of its shirt with the name knitted in the middle. It
    /// stands for a club wherever the club is the subject, so the screen takes the colours of whoever is playing.
    let scarf (kit: ClubKit) (name: string) (size: float32) (textSize: float32) (props: Prop list) : Element =
        let ground, weave, letters = scarfColors kit textSize

        Drawing.create ([ widthFill; height size; shrink 0f; accessibleName name ] @ props) (fun context ->
            drawScarf context.Canvas context.Bounds ground weave kit.Pattern
            drawScarfName context (name.ToUpperInvariant()) letters textSize)

    /// A leaf of a desk calendar: the month over the day something ends, in the colour of what is at stake.
    let calendarLeaf (month: string) (day: string) (color: Color) : Element =
        let ink =
            [ Palette.color "#FFFFFF"; Palette.color "#0A1020" ]
            |> List.maxBy (fun ink -> Contrast.ratio ink color)

        vstack
            [ width 46f
              shrink 0f
              cornerRadius 6f
              overflow Overflow.Hidden
              background (fill Palette.bgElevated) ]
            [ hstack
                  [ widthFill
                    height 16f
                    align Align.Center
                    justify Justify.Center
                    background (fill color) ]
                  [ label (Palette.bodyBold 10f ink) (month.ToUpperInvariant()) [ textMaxLines 1 ] ]
              hstack
                  [ widthFill; height 30f; align Align.Center; justify Justify.Center ]
                  [ label (Palette.display 22f Palette.textMain) day [ textMaxLines 1 ] ] ]

    let private shirtOutline: (float32 * float32) list =
        [ 16f, 4f
          10f, 6f
          2f, 13f
          7f, 21f
          12f, 18f
          12f, 44f
          36f, 44f
          36f, 18f
          41f, 21f
          46f, 13f
          38f, 6f
          32f, 4f
          28f, 6.25f
          24f, 7f
          20f, 6.25f ]

    let private kitGradient (primary: Color) (secondary: Color) (pattern: KitPattern) : LinearGradient option =
        let hardStops direction (segments: (float32 * float32 * Color) list) =
            let stops =
                [| for startOffset, endOffset, color in segments do
                       yield { Color = color; Offset = startOffset }
                       yield { Color = color; Offset = endOffset } |]

            { Direction = direction; Stops = stops }

        let alternating direction =
            [ for band in 0..4 do
                  let color = if band % 2 = 1 then secondary else primary
                  yield float32 band / 5f, float32 (band + 1) / 5f, color ]
            |> hardStops direction

        match pattern with
        | Plain -> None
        | Stripes -> Some(alternating GradientDirection.ToRight)
        | Hoops -> Some(alternating GradientDirection.ToBottom)
        | Band ->
            Some(
                hardStops GradientDirection.ToBottom [ 0f, 0.38f, primary; 0.38f, 0.60f, secondary; 0.60f, 1f, primary ]
            )
        | Halves -> Some(hardStops GradientDirection.ToRight [ 0f, 0.5f, primary; 0.5f, 1f, secondary ])
        | Sash ->
            Some(
                hardStops
                    GradientDirection.ToBottomRight
                    [ 0f, 0.40f, primary; 0.40f, 0.58f, secondary; 0.58f, 1f, primary ]
            )

    /// Draws a football shirt in `kit` with an optional squad number tag, using Fenix's path gradients.
    let drawShirt
        (canvas: ICanvas)
        (measure: string -> TextStyle -> TextMetrics)
        (rect: Rect)
        (primary: Color)
        (secondary: Color)
        (pattern: KitPattern)
        (number: string)
        (outline: Color)
        (outlineWidth: float32)
        =
        let scale = min (rect.Width / 44f) (rect.Height / 40f)
        let offsetX = rect.X + (rect.Width - 44f * scale) / 2f - 2f * scale
        let offsetY = rect.Y + (rect.Height - 40f * scale) / 2f - 4f * scale

        let at (x, y) : Point =
            { X = offsetX + x * scale
              Y = offsetY + y * scale }

        match shirtOutline with
        | [] -> ()
        | (x0, y0) :: rest ->
            let path =
                Path.Create(
                    NonZero,
                    [ PathCommand.MoveTo(at (x0, y0)) ]
                    @ (rest |> List.map (at >> PathCommand.LineTo))
                    @ [ PathCommand.Close ]
                )

            let strokeStyle =
                Some
                    { Width = outlineWidth
                      Color = outline }

            match kitGradient primary secondary pattern with
            | Some gradient -> CanvasPaths.drawPathGradient canvas path gradient strokeStyle
            | None -> canvas.DrawPath(path, Some(fill primary), strokeStyle)

        if number <> "" then
            let size = rect.Width

            let style =
                { Palette.bodyBold (size * 0.32f) (Palette.color "#0A1020") with
                    FontFamily = Palette.displayFamily }

            let metrics = measure number style
            let tagWidth = max (size * 0.32f) (metrics.Width + size * 0.12f)
            let tagHeight = metrics.Height
            let tagX = rect.X + (rect.Width - tagWidth) / 2f
            let tagY = rect.Y + rect.Height * 0.3f

            canvas.DrawRoundedRect(
                { X = tagX
                  Y = tagY
                  Width = tagWidth
                  Height = tagHeight },
                size * 0.08f,
                Some(fill (Color.rgba 255uy 255uy 255uy 242uy)),
                None
            )

            canvas.DrawText(
                number,
                ({ X = rect.X + (rect.Width - metrics.Width) / 2f
                   Y = tagY + metrics.Baseline }
                : Point),
                style
            )

    /// The face the match draws for this player, in his club's shirt. The empty frame holds its place for the moment it
    /// takes to draw.
    let portrait (gs: GameState) (player: Player) (size: float32) : Element =
        let kit =
            match Player.clubOf player with
            | _ when player.Position = GK -> ClubIdentity.keeperKit
            | Some clubId -> ClubIdentity.kitOf gs clubId
            | None ->
                { Primary = "#5A6472"
                  Secondary = "#5A6472"
                  Trim = "#3A424E"
                  Pattern = Plain }

        let face =
            Portraits.sitter player.Id (Player.physique gs.CurrentDate player) player.Look kit
            |> Portraits.tryFind

        let radius = size * 0.2f

        // A row's height leaves too few pixels for shoulders: the face alone still tells one man from another.
        let crop (ImageHandle image) : Rect option =
            if size >= 56f then
                None
            else
                Some
                    { X = float32 image.Width * 0.15f
                      Y = float32 image.Height * 0.08f
                      Width = float32 image.Width * 0.70f
                      Height = float32 image.Height * 0.70f }

        Drawing.create [ width size; height size; shrink 0f ] (fun context ->
            let bounds = context.Bounds
            context.Canvas.DrawRoundedRect(bounds, radius, Some(fill Palette.bgCardHover), None)

            face
            |> Option.iter (fun image ->
                context.Canvas.DrawImage(
                    image,
                    bounds,
                    { ImageOptions.Default with
                        Source = crop image
                        CornerRadius = radius }
                )))

    let shirtWithOutline
        (primary: Color)
        (secondary: Color)
        (pattern: KitPattern)
        (number: string)
        (outline: Color)
        (outlineWidth: float32)
        (size: float32)
        : Element =
        Drawing.create [ width size; height size; shrink 0f ] (fun context ->
            drawShirt
                context.Canvas
                (fun text style -> context.MeasureText(text, style))
                context.Bounds
                primary
                secondary
                pattern
                number
                outline
                outlineWidth)

    let shirt (kit: ClubKit) (number: int option) (size: float32) : Element =
        let primary = Palette.color kit.Primary
        let secondary = Palette.color kit.Secondary
        let trim = Palette.color kit.Trim
        let numberText = number |> Option.map string |> Option.defaultValue ""
        shirtWithOutline primary secondary kit.Pattern numberText trim 1.5f size

    let progressBar (value: float32) (maximum: float32) (color: Color) (props: Prop list) : Element =
        ProgressBar.createWith
            { ProgressBarStyle.Default with
                Fill = Some color
                Track = Some Palette.bgElevated }
            value
            maximum
            props

    /// A bar for a value that may only be known as a range: solid up to what is certain, faint up to what is
    /// possible. A known value fills it like any other bar.
    let rangeBar (range: int * int) (maximum: int) (color: Color) (props: Prop list) : Element =
        Drawing.create props (fun context ->
            let bounds = context.Bounds
            let radius = bounds.Height / 2f
            // A stub this short reads as a dash, so a squeezed column keeps its figure and drops the bar.
            let isReadable = bounds.Width >= 20f

            let bar (value: int) (fillColor: Color) =
                let share = min 1f (max 0f (float32 value / float32 (max 1 maximum)))

                if isReadable && share > 0f then
                    context.Canvas.DrawRoundedRect(
                        { bounds with
                            Width = bounds.Width * share },
                        radius,
                        Some(fill fillColor),
                        None
                    )

            bar maximum Palette.bgElevated
            bar (snd range) (color.WithOpacity 0.35f)
            bar (fst range) color)

    let stars (count: int) : Element =
        hstack
            [ gap 3f; align Align.Center ]
            [ for index in 1..5 ->
                  Drawing.create [ width 8f; height 8f ] (fun context ->
                      let bounds = context.Bounds
                      let inset = 1f

                      context.Canvas.DrawRoundedRect(
                          { X = bounds.X + inset
                            Y = bounds.Y + inset
                            Width = bounds.Width - inset * 2f
                            Height = bounds.Height - inset * 2f },
                          999f,
                          Some(
                              fill (
                                  if index <= count then
                                      Palette.warning
                                  else
                                      Palette.borderStrong
                              )
                          ),
                          None
                      )) ]

    /// Subtle monospace keycap badge for keyboard-first affordances (e.g. `Ctrl+K`, `Esc`, `Alt+3`).
    let keycap (text: string) : Element =
        hstack
            [ paddingHorizontal 6f
              paddingVertical 2f
              cornerRadius 4f
              align Align.Center
              justify Justify.Center
              background (fill Palette.bgElevated)
              border (stroke Palette.borderLight)
              shrink 0f ]
            [ label (Palette.mono 10.5f Palette.textMuted) text [ textMaxLines 1 ] ]

    /// Tabular KPI metric tile with tonal elevation and JetBrains Mono numeral readout.
    let metricTile (overlineText: string) (valueText: string) (valueColor: Color) (subText: string option) : Element =
        let pad = Palette.cardPad ()

        vstack
            [ flex 1f
              paddingHorizontal pad
              paddingVertical (pad - 2f)
              gap 4f
              cornerRadius 8f
              background (fill Palette.bgCard)
              border (stroke Palette.border) ]
            [ label (Palette.bodyBold 10.5f Palette.textMuted) (overlineText.ToUpperInvariant()) [ textMaxLines 1 ]
              label (Palette.monoBold 22f valueColor) valueText [ textMaxLines 1 ]
              match subText with
              | Some sub when sub <> "" -> label (Palette.body 11.5f Palette.textDim) sub [ textMaxLines 1 ]
              | _ -> () ]

    /// Invisible zero-size shortcut anchor for global or page-local keyboard actions.
    let shortcutAnchor (chord: KeyChord) (action: unit -> unit) : Element =
        hstack [ width 0f; height 0f; shortcut chord; onClick action ] []

    /// Adds instant ↑/↓ and J/K list navigation (and optional Enter open) to any Master-Detail workspace.
    /// Plain keys automatically yield whenever any text input has focus.
    let keyboardListBindings (onUp: unit -> unit) (onDown: unit -> unit) (onOpen: (unit -> unit) option) : Element =
        hstack
            [ width 0f; height 0f ]
            [ shortcutAnchor (KeyChord.plain Fenix.Platform.KeyJ) onDown
              shortcutAnchor (KeyChord.plain Fenix.Platform.KeyK) onUp
              shortcutAnchor (KeyChord.plain Fenix.Platform.ArrowDown) onDown
              shortcutAnchor (KeyChord.plain Fenix.Platform.ArrowUp) onUp
              match onOpen with
              | Some openSelected -> shortcutAnchor (KeyChord.plain Fenix.Platform.Enter) openSelected
              | None -> () ]

    /// Adds `[` / `]` tab cycling to any tabbed workspace.
    let keyboardTabBindings (onPrev: unit -> unit) (onNext: unit -> unit) : Element =
        hstack
            [ width 0f; height 0f ]
            [ shortcutAnchor (KeyChord.plain Fenix.Platform.LeftBracket) onPrev
              shortcutAnchor (KeyChord.plain Fenix.Platform.RightBracket) onNext ]

    let navItemCompact
        (kind: IconKind)
        (labelText: string)
        (active: bool)
        (badgeCount: int option)
        (collapsed: bool)
        (action: unit -> unit)
        : Element =
        let activeBg =
            if active then
                Palette.accent.WithOpacity(if Palette.isDark () then 0.14f else 0.10f)
            else
                Color.Transparent

        let rowH = if Palette.isCompact () then 28f else 31f

        if collapsed then
            hstack
                [ widthFill
                  height 34f
                  paddingLeft 2f
                  paddingRight 5f
                  cornerRadius 7f
                  align Align.Center
                  tooltip labelText
                  background (fill activeBg)
                  cursor Fenix.Platform.Cursor.Hand
                  onClick action ]
                [ hstack
                      [ width 3f
                        height 18f
                        cornerRadius 1.5f
                        background (fill (if active then Palette.accent else Color.Transparent)) ]
                      []
                  hstack
                      [ flex 1f; heightFill; align Align.Center; justify Justify.Center ]
                      [ UiIcons.draw kind 18f (if active then Palette.accent else Palette.textMuted) ] ]
        else
            let badgeElements =
                match badgeCount with
                | Some count when count > 0 -> [ Badge.count count [] ]
                | _ -> []

            hstack
                [ widthFill
                  height rowH
                  paddingLeft 6f
                  paddingRight 10f
                  gap 9f
                  cornerRadius 7f
                  align Align.Center
                  background (fill activeBg)
                  cursor Fenix.Platform.Cursor.Hand
                  onClick action ]
                ([ hstack
                       [ width 3f
                         height 16f
                         cornerRadius 1.5f
                         background (fill (if active then Palette.accent else Color.Transparent)) ]
                       []
                   UiIcons.draw kind 16.5f (if active then Palette.accent else Palette.textMuted)
                   label
                       ((if active then Palette.bodyBold else Palette.body)
                           13f
                           (if active then Palette.textMain else Palette.textSub))
                       labelText
                       [ grow 1f; textMaxLines 1 ] ]
                 @ badgeElements)

    let navItem
        (kind: IconKind)
        (labelText: string)
        (active: bool)
        (badgeCount: int option)
        (action: unit -> unit)
        : Element =
        navItemCompact kind labelText active badgeCount false action

    /// Density-aware page rhythm, so every screen breathes cleanly in Comfortable and packs tightly in Compact.
    let gutter = 16f
    let sectionGap () = Palette.sectionGap ()

    let scrollPage (children: Element list) : Element =
        let pad = if Palette.isCompact () then 18f else 24f

        ScrollContainer.create
            [ widthFill; heightFill ]
            [ vstack [ gap (sectionGap ()); padding pad; paddingBottom (pad + 10f); widthFill ] children ]

    /// A page whose last block takes the height the others leave, for a list and its detail that scroll apart.
    let fixedPage (children: Element list) : Element =
        let pad = if Palette.isCompact () then 18f else 24f
        vstack [ gap (sectionGap ()); padding pad; widthFill; heightFill ] children

    /// Cards of the same kind: as many per row as fit, always filling the width.
    let cards (minColumn: float32) (children: Element list) : Element =
        autoGrid minColumn [ widthFill; gap (sectionGap ()) ] children

    /// Side by side stacks of panels that drop to one column when `minColumn` no longer fits twice, which is what
    /// a small window or a large interface scale gives.
    let columns (minColumn: float32) (stacks: Element list list) : Element =
        let g = sectionGap ()

        autoGrid
            minColumn
            [ widthFill; gap g; align Align.Start ]
            [ for stack in stacks |> List.filter (List.isEmpty >> not) -> vstack [ widthFill; gap g ] stack ]

    /// One line of a table. Rows and header built from the same `tracks` line up, and proportional tracks spread the
    /// figures over the whole width instead of leaving a void between the name and the numbers.
    let tableRow (tracks: Dim list) (props: Prop list) (cells: Element list) : Element =
        let padV = if Palette.isCompact () then 6f else 9f
        let padH = if Palette.isCompact () then 12f else 16f

        grid
            tracks
            ([ widthFill
               gap 12f
               paddingHorizontal padH
               paddingVertical padV
               align Align.Center
               borderBottom (stroke (Palette.border.WithOpacity(if Palette.isDark () then 0.55f else 0.75f))) ]
             @ props)
            cells

    let tableHeader (tracks: Dim list) (titles: string list) : Element =
        tableRow
            tracks
            [ background (fill Palette.bgElevated)
              paddingVertical (if Palette.isCompact () then 7f else 9f) ]
            [ for title in titles ->
                  label (Palette.bodyBold 10f Palette.textMuted) (title.ToUpperInvariant()) [ textMaxLines 1 ] ]

    /// A result as a coloured letter, from the point of view of the club it belongs to.
    let resultChip (outcome: MatchOutcomeTag) (size: float32) : Element =
        let letter, color =
            match outcome with
            | MatchOutcomeTag.Won -> TranslationKey.ResultLetterWin, Palette.success
            | MatchOutcomeTag.Drawn -> TranslationKey.ResultLetterDraw, Palette.warning
            | MatchOutcomeTag.Lost -> TranslationKey.ResultLetterLoss, Palette.danger

        hstack
            [ width size
              height size
              cornerRadius 6f
              align Align.Center
              justify Justify.Center
              background (fill (color.WithOpacity 0.2f))
              border (stroke (color.WithOpacity 0.53f)) ]
            [ label
                  (Palette.bodyBold (size * 0.42f) color)
                  (Localization.resolve letter [])
                  [ textAlign TextAlign.Center ] ]

    let entityLink
        (text: string)
        (style: TextStyle)
        (route: Route)
        (dispatch: Msg -> unit)
        (props: Prop list)
        : Element =
        // The label is the link: a wrapper sized to its content took the props, so `flex 1f` grew the text inside
        // it and the wrapper filled the row, eliding whatever stood beside the link to a lone ellipsis.
        label
            style
            text
            ([ textMaxLines 1
               cursor Fenix.Platform.Cursor.Hand
               onClick (fun () -> dispatch (Navigate route)) ]
             @ props)

    let playerLink
        (text: string)
        (playerId: PlayerId)
        (style: TextStyle)
        (dispatch: Msg -> unit)
        (props: Prop list)
        : Element =
        entityLink text style (Route.Player playerId) dispatch props

    let clubLink
        (text: string)
        (clubId: ClubId)
        (style: TextStyle)
        (dispatch: Msg -> unit)
        (props: Prop list)
        : Element =
        entityLink text style (Route.Club clubId) dispatch props

    let staffLink
        (text: string)
        (staffId: StaffId)
        (style: TextStyle)
        (dispatch: Msg -> unit)
        (props: Prop list)
        : Element =
        entityLink text style (Route.Staff staffId) dispatch props

    let competitionLink
        (text: string)
        (competitionId: CompetitionId)
        (style: TextStyle)
        (dispatch: Msg -> unit)
        (props: Prop list)
        : Element =
        entityLink text style (Route.Competition competitionId) dispatch props

    let countryLink
        (text: string)
        (countryCode: CountryCode)
        (style: TextStyle)
        (dispatch: Msg -> unit)
        (props: Prop list)
        : Element =
        entityLink text style (Route.Country countryCode) dispatch props

    let private flagCode (flagEmoji: string option) (countryCode: string) : string =
        let decodeEmoji (value: string) =
            let scalars = value.EnumerateRunes() |> Seq.map _.Value |> Seq.toArray

            if
                scalars.Length = 2
                && scalars.[0] >= 0x1F1E6
                && scalars.[0] <= 0x1F1FF
                && scalars.[1] >= 0x1F1E6
                && scalars.[1] <= 0x1F1FF
            then
                let first = char (int 'a' + (scalars.[0] - 0x1F1E6))
                let second = char (int 'a' + (scalars.[1] - 0x1F1E6))
                Some($"{first}{second}")
            elif scalars.Length >= 5 && scalars.[0] = 0x1F3F4 then
                let tag =
                    scalars
                    |> Array.skip 1
                    |> Array.takeWhile (fun v -> v >= 0xE0061 && v <= 0xE007A)
                    |> Array.map (fun v -> char (int 'a' + (v - 0xE0061)))
                    |> System.String

                match tag with
                | "gbeng" -> Some "gb-eng"
                | "gbsct" -> Some "gb-sct"
                | "gbwls" -> Some "gb-wls"
                | _ -> None
            else
                None

        match flagEmoji |> Option.bind decodeEmoji with
        | Some iso -> iso
        | None ->
            match countryCode.Trim().ToUpperInvariant() with
            | "ARG" -> "ar"
            | "AUS" -> "au"
            | "BRA" -> "br"
            | "CHI" -> "cl"
            | "CHN" -> "cn"
            | "COL" -> "co"
            | "CRC" -> "cr"
            | "EGY" -> "eg"
            | "ENG" -> "gb-eng"
            | "ESP" -> "es"
            | "FIJ" -> "fj"
            | "FRA" -> "fr"
            | "GER" -> "de"
            | "GHA" -> "gh"
            | "GUA" -> "gt"
            | "HON" -> "hn"
            | "ITA" -> "it"
            | "JPN" -> "jp"
            | "KOR" -> "kr"
            | "KSA" -> "sa"
            | "MAR" -> "ma"
            | "MEX" -> "mx"
            | "NGA" -> "ng"
            | "NZL" -> "nz"
            | "PNG" -> "pg"
            | "RSA" -> "za"
            | "SCO" -> "gb-sct"
            | "SOL" -> "sb"
            | "URU" -> "uy"
            | "USA" -> "us"
            | "VAN" -> "vu"
            | "WAL" -> "gb-wls"
            | other when other.Length = 2 -> other.ToLowerInvariant()
            | other -> other.ToLowerInvariant()

    let flag (country: Country) (size: float32) : Element =
        Flag.create (flagCode country.Flag country.Code) [ width size ]
