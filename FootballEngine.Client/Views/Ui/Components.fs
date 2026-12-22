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
        let primary = Palette.color kit.Primary
        let secondary = Palette.color kit.Secondary
        let trim = Palette.color kit.Trim

        Drawing.create [ width size; height size ] (fun context ->
            let bounds = context.Bounds
            let radius = size * 0.24f
            context.Canvas.DrawRoundedRect(bounds, radius, Some(fill primary), Some(stroke trim))

            context.Canvas.PushClip(
                { X = bounds.X + 1.5f
                  Y = bounds.Y + 1.5f
                  Width = bounds.Width - 3f
                  Height = bounds.Height - 3f }
            )

            match kit.Pattern with
            | Plain -> ()
            | Stripes ->
                for index in 1..3 do
                    let stripeWidth = bounds.Width / 7f

                    context.Canvas.DrawRect(
                        { X = bounds.X + float32 index * stripeWidth * 2f - stripeWidth / 2f
                          Y = bounds.Y
                          Width = stripeWidth
                          Height = bounds.Height },
                        Some(fill secondary),
                        None
                    )
            | Hoops ->
                for index in 1..3 do
                    let hoopHeight = bounds.Height / 7f

                    context.Canvas.DrawRect(
                        { X = bounds.X
                          Y = bounds.Y + float32 index * hoopHeight * 2f - hoopHeight / 2f
                          Width = bounds.Width
                          Height = hoopHeight },
                        Some(fill secondary),
                        None
                    )
            | Band ->
                context.Canvas.DrawRect(
                    { X = bounds.X
                      Y = bounds.Y + bounds.Height * 0.38f
                      Width = bounds.Width
                      Height = bounds.Height * 0.24f },
                    Some(fill secondary),
                    None
                )
            | Halves ->
                context.Canvas.DrawRect(
                    { X = bounds.X + bounds.Width / 2f
                      Y = bounds.Y
                      Width = bounds.Width / 2f
                      Height = bounds.Height },
                    Some(fill secondary),
                    None
                )
            | Sash ->
                let sashPath =
                    Path.Create(
                        NonZero,
                        [ PathCommand.MoveTo { X = bounds.X; Y = bounds.Y }
                          PathCommand.LineTo
                              { X = bounds.X + bounds.Width * 0.24f
                                Y = bounds.Y }
                          PathCommand.LineTo
                              { X = bounds.Right
                                Y = bounds.Y + bounds.Height * 0.76f }
                          PathCommand.LineTo { X = bounds.Right; Y = bounds.Bottom }
                          PathCommand.LineTo
                              { X = bounds.X + bounds.Width * 0.76f
                                Y = bounds.Bottom }
                          PathCommand.LineTo
                              { X = bounds.X
                                Y = bounds.Y + bounds.Height * 0.24f }
                          PathCommand.Close ]
                    )

                context.Canvas.DrawPath(sashPath, Some(fill secondary), None)

            context.Canvas.PopClip())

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

    let navItem
        (kind: IconKind)
        (labelText: string)
        (active: bool)
        (badgeCount: int option)
        (action: unit -> unit)
        : Element =
        let badgeElements =
            match badgeCount with
            | Some count when count > 0 -> [ Badge.count count [] ]
            | _ -> []

        hstack
            [ widthFill
              height 38f
              paddingLeft 10f
              paddingRight 10f
              gap 10f
              cornerRadius 7f
              align Align.Center
              background (fill (if active then Palette.bgCardHover else Color.Transparent))
              cursor Fenix.Platform.Cursor.Hand
              onClick action ]
            ([ hstack
                   [ width 3f
                     height 20f
                     cornerRadius 2f
                     background (fill (if active then Palette.accent else Color.Transparent)) ]
                   []
               UiIcons.draw kind 17f (if active then Palette.accent else Palette.textMuted)
               label
                   (Palette.body 13f (if active then Palette.textMain else Palette.textSub))
                   labelText
                   [ grow 1f; textMaxLines 1 ] ]
             @ badgeElements)

    /// The one distance between the blocks of a page, so every screen breathes the same.
    let gutter = 16f

    let scrollPage (children: Element list) : Element =
        ScrollContainer.create
            [ widthFill; heightFill ]
            [ vstack [ gap gutter; padding 24f; paddingBottom 34f; widthFill ] children ]

    /// A page whose last block takes the height the others leave, for a list and its detail that scroll apart.
    let fixedPage (children: Element list) : Element =
        vstack [ gap gutter; padding 24f; widthFill; heightFill ] children

    /// Cards of the same kind: as many per row as fit, always filling the width.
    let cards (minColumn: float32) (children: Element list) : Element =
        autoGrid minColumn [ widthFill; gap gutter ] children

    /// Side by side stacks of panels that drop to one column when `minColumn` no longer fits twice, which is what
    /// a small window or a large interface scale gives.
    let columns (minColumn: float32) (stacks: Element list list) : Element =
        autoGrid
            minColumn
            [ widthFill; gap gutter; align Align.Start ]
            [ for stack in stacks |> List.filter (List.isEmpty >> not) -> vstack [ widthFill; gap gutter ] stack ]

    /// One line of a table. Rows and header built from the same `tracks` line up, and proportional tracks spread the
    /// figures over the whole width instead of leaving a void between the name and the numbers.
    let tableRow (tracks: Dim list) (props: Prop list) (cells: Element list) : Element =
        grid
            tracks
            ([ widthFill
               gap 12f
               paddingHorizontal 16f
               paddingVertical 8f
               align Align.Center
               borderBottom (stroke Palette.border) ]
             @ props)
            cells

    let tableHeader (tracks: Dim list) (titles: string list) : Element =
        tableRow
            tracks
            [ background (fill Palette.bgElevated); paddingVertical 9f ]
            [ for title in titles ->
                  label (Palette.bodyBold 10f Palette.textDim) (title.ToUpperInvariant()) [ textMaxLines 1 ] ]

    /// The accent edge that marks the selected line of a list.
    let selectionMark (selected: bool) (markHeight: float32) : Element =
        hstack
            [ width 3f
              height markHeight
              cornerRadius 2f
              shrink 0f
              background (fill (if selected then Palette.accent else Color.Transparent)) ]
            []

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
