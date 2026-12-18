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

/// Layout and visual primitives shared by the Fenix screens. They read `Palette`, which
/// `Palette.sync` refreshes from the game's appearance settings on every view.
module Ui =

    [<RequireQualifiedAccess>]
    type ControlState =
        | Default
        | Hover
        | Pressed
        | Focused
        | Disabled of reason: string
        | Loading
        | Error of message: string

    [<RequireQualifiedAccess>]
    type BannerLevel =
        | Info
        | Success
        | Warning
        | Error

    let fill = Palette.fill
    let stroke = Palette.stroke

    let label (style: TextStyle) (content: string) (props: Prop list) : Element =
        text content ([ textStyle style; textAlign TextAlign.Left ] @ props)

    let body size color content props =
        label (Palette.body size color) content props

    let bold size color content props =
        label (Palette.bodyBold size color) content props

    /// Scoreboard type: condensed, heavy and upper case. The historical argument order is
    /// kept so the page ports read like their Avalonia originals.
    let display (content: string) (size: float) (color: string) props =
        label (Palette.display (float32 size) (Palette.color color)) (content.ToUpperInvariant()) props

    let displayColor (content: string) (size: float) (color: Color) props =
        label (Palette.display (float32 size) color) (content.ToUpperInvariant()) props

    let eyebrow (content: string) (color: string) props =
        label (Palette.bodyBold 10.5f (Palette.color color)) (content.ToUpperInvariant()) props

    let eyebrowColor (content: string) (color: Color) props =
        label (Palette.bodyBold 10.5f color) (content.ToUpperInvariant()) props

    let muted content props =
        label (Palette.body 12f Palette.textMuted) content props

    let card (props: Prop list) (children: Element list) : Element =
        vstack
            ([ background (fill Palette.bgCard)
               border (stroke Palette.border)
               cornerRadius 10f ]
             @ props)
            children

    let panelCard (header: Element) (content: Element) : Element =
        vstack
            [ widthFill
              background (fill Palette.bgCard)
              border (stroke Palette.border)
              cornerRadius 10f
              overflow Overflow.Hidden ]
            [ header; content ]

    let chip (labelText: string) (foregroundColor: Color) (backgroundColor: Color) (borderColor: Color) : Element =
        hstack
            [ background (fill backgroundColor)
              border (stroke borderColor)
              cornerRadius 999f
              paddingHorizontal 11f
              paddingVertical 5f
              shrink 0f
              align Align.Center
              alignSelf Align.Start ]
            [ label (Palette.bodyBold 10.5f foregroundColor) (labelText.ToUpperInvariant()) [ height 14f ] ]

    let badge (text: string) (color: Color) : Element =
        chip text color (color.WithOpacity 0.16f) color

    let countBadge (count: int) : Element =
        hstack
            [ background (fill Palette.hot)
              cornerRadius 5f
              paddingHorizontal 7f
              height 20f
              align Align.Center ]
            [ label (Palette.bodyBold 11f Palette.onAccent) (string count) [ height 14f ] ]

    let positionBadge (position: Position) : Element =
        let color =
            match position with
            | GK -> Palette.warning
            | DC
            | DL
            | DR
            | WBL
            | WBR -> Palette.accentAlt
            | DM
            | MC
            | ML
            | MR -> Palette.success
            | AMC
            | AML
            | AMR
            | ST -> Palette.hot

        hstack
            [ background (fill (color.WithOpacity 0.16f))
              cornerRadius 4f
              paddingHorizontal 6f
              height 18f
              align Align.Center ]
            [ label (Palette.bodyBold 9.5f color) (string position) [ height 12f ] ]

    let private buttonColor (variant: string) (state: ControlState) =
        match variant, state with
        | "primary", (ControlState.Disabled _ | ControlState.Loading) ->
            Palette.disabledSurface, Palette.disabledText, Palette.border
        | "primary", _ -> Palette.accent, Palette.onAccent, Palette.accent
        | "secondary", (ControlState.Disabled _ | ControlState.Loading) ->
            Palette.disabledSurface, Palette.disabledText, Palette.border
        | "secondary", _ -> Palette.bgElevated, Palette.textMain, Palette.borderStrong
        | "ghost", (ControlState.Disabled _ | ControlState.Loading) ->
            Color.Transparent, Palette.disabledText, Color.Transparent
        | "ghost", _ -> Color.Transparent, Palette.textSub, Color.Transparent
        | "danger", (ControlState.Disabled _ | ControlState.Loading) ->
            Palette.disabledSurface, Palette.disabledText, Palette.border
        | "danger", _ -> Palette.danger, Palette.textMain, Palette.danger
        | _ -> Palette.accent, Palette.onAccent, Palette.accent

    let private stateEnabled =
        function
        | ControlState.Disabled _
        | ControlState.Loading -> false
        | _ -> true

    let private button
        (variant: string)
        (labelText: string)
        (iconKind: IconKind option)
        (state: ControlState)
        (action: unit -> unit)
        (props: Prop list)
        : Element =
        let isEnabled = stateEnabled state
        let backgroundValue, foreground, borderColor = buttonColor variant state
        let heightValue = if variant = "ghost" then 34f else 40f

        let tooltipProps =
            match state with
            | ControlState.Disabled reason when reason <> "" -> [ tooltip reason ]
            | ControlState.Error message -> [ tooltip message ]
            | _ -> []

        let glyph = iconKind |> Option.map UiIcons.glyph
        let command = if isEnabled then [ onClick action ] else [ enabled false ]

        IconButton.create
            glyph
            labelText
            ([ textStyle (Palette.bodyBold 13f foreground)
               background (fill backgroundValue)
               border (stroke borderColor)
               cornerRadius 8f
               paddingHorizontal 16f
               height heightValue
               shrink 0f
               justify Justify.Center
               align Align.Center ]
             @ tooltipProps
             @ command
             @ props)

    let primaryButtonWithState label icon state onClick =
        button "primary" label icon state onClick []

    let primaryButton label icon onClick =
        primaryButtonWithState label icon ControlState.Default onClick

    let secondaryButtonWithState label icon state onClick =
        button "secondary" label icon state onClick []

    let secondaryButton label icon onClick =
        secondaryButtonWithState label icon ControlState.Default onClick

    let ghostButtonWithState label icon state onClick =
        button "ghost" label icon state onClick []

    let ghostButton label icon onClick =
        ghostButtonWithState label icon ControlState.Default onClick

    let dangerButtonWithState label icon state onClick =
        button "danger" label icon state onClick []

    let dangerButton label icon onClick =
        dangerButtonWithState label icon ControlState.Default onClick

    let iconOnlyButtonTip
        (kind: IconKind)
        (size: float32)
        (color: Color)
        (tooltipText: string)
        (action: unit -> unit)
        : Element =
        IconButton.createIconOnly
            tooltipText
            (UiIcons.glyph kind)
            [ width size
              height size
              cornerRadius 6f
              background (fill Color.Transparent)
              border (stroke Color.Transparent)
              textStyle (Palette.body 13f color)
              onClick action ]

    let iconOnlyButton (kind: IconKind) (size: float32) (color: Color) (action: unit -> unit) : Element =
        iconOnlyButtonTip kind size color (string kind) action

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

    let divider: Element =
        hstack [ widthFill; height 1f; background (fill Palette.border) ] []

    let statSized (size: float32) (title: string) (value: string) (color: Color) : Element =
        vstack
            [ gap 3f ]
            [ label (Palette.bodyBold 10.5f Palette.textMuted) (title.ToUpperInvariant()) []
              label (Palette.display size color) value [ textMaxLines 1 ] ]

    let stat (title: string) (value: string) (color: Color) : Element = statSized 22f title value color

    let sectionTitle (title: string) : Element =
        label
            (Palette.bodyBold 10.5f Palette.textDim)
            (title.ToUpperInvariant())
            [ paddingTop 14f; paddingBottom 4f; paddingLeft 12f ]

    let navItem
        (kind: IconKind)
        (labelText: string)
        (active: bool)
        (badgeCount: int option)
        (action: unit -> unit)
        : Element =
        let badgeElements =
            match badgeCount with
            | Some count when count > 0 -> [ countBadge count ]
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

    let pageHeader
        (title: string)
        (context: string option)
        (primaryAction: Element option)
        (secondaryActions: Element list)
        : Element =
        hstack
            [ widthFill; align Align.Center; paddingBottom 18f ]
            [ vstack
                  [ gap 2f; flex 1f ]
                  [ label (Palette.display 32f Palette.textMain) (title.ToUpperInvariant()) []
                    match context with
                    | Some text -> label (Palette.body 12.5f Palette.textMuted) text []
                    | None -> () ]
              hstack
                  [ gap 10f; shrink 0f; align Align.Center ]
                  ([ yield! secondaryActions
                     match primaryAction with
                     | Some action -> yield action
                     | None -> () ]) ]

    let sectionHeaderContent (title: string) (description: string option) (action: Element option) : Element =
        hstack
            [ widthFill
              paddingVertical 12f
              borderBottom (stroke Palette.border)
              align Align.Center ]
            [ vstack
                  [ gap 2f; flex 1f ]
                  [ label (Palette.display 20f Palette.textMain) (title.ToUpperInvariant()) []
                    match description with
                    | Some text -> label (Palette.body 12f Palette.textSub) text []
                    | None -> () ]
              match action with
              | Some view -> view
              | None -> () ]

    let emptyState (kind: IconKind) (title: string) (subtitle: string) : Element =
        vstack
            [ widthFill; gap 8f; padding 28f; align Align.Center; justify Justify.Center ]
            [ UiIcons.draw kind 28f Palette.textDim
              label (Palette.bodyBold 15f Palette.textMain) title [ textAlign TextAlign.Center ]
              label (Palette.body 12.5f Palette.textMuted) subtitle [ textAlign TextAlign.Center; textWrap true ] ]

    let loadingState (message: string) : Element =
        vstack
            [ widthFill; heightFill; gap 10f; align Align.Center; justify Justify.Center ]
            [ UiIcons.draw IconKind.ProgressClock 26f Palette.accent
              label (Palette.body 13f Palette.textSub) message [] ]

    let banner (level: BannerLevel) (title: string) (message: string) (kind: IconKind) : Element =
        let color =
            match level with
            | BannerLevel.Info -> Palette.accentAlt
            | BannerLevel.Success -> Palette.success
            | BannerLevel.Warning -> Palette.warning
            | BannerLevel.Error -> Palette.danger

        hstack
            [ widthFill
              gap 12f
              padding 14f
              cornerRadius 8f
              align Align.Start
              background (fill (color.WithOpacity 0.12f))
              border (stroke (color.WithOpacity 0.45f)) ]
            [ UiIcons.draw kind 18f color
              vstack
                  [ gap 3f; flex 1f ]
                  [ label (Palette.bodyBold 13f color) title []
                    label (Palette.body 12.5f Palette.textSub) message [ textWrap true ] ] ]

    let scrollPage (children: Element list) : Element =
        ScrollContainer.create
            (Palette.uiTheme ())
            [ widthFill; heightFill ]
            [ vstack [ gap 16f; padding 24f; paddingBottom 34f; widthFill ] children ]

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
