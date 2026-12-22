namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open Fenix.Render
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.Client.Match3D
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.Views.Ui

/// A ground drawn from above and in front, from the same stands the match viewer builds in 3D.
module StadiumDrawing =

    type private Face =
        { Corners: (float * float * float) list
          Fill: Color
          Edge: (Color * float32) option }

    let private azimuth = -24.0 * Math.PI / 180.0
    let private tilt = 38.0 * Math.PI / 180.0

    let private turned (x: float, y: float) =
        x * Math.Cos azimuth - y * Math.Sin azimuth, x * Math.Sin azimuth + y * Math.Cos azimuth

    /// Metres across and up the page; the scale is fixed, so two grounds side by side compare true to size.
    let private pageWidth, pageHeight = 262.0, 178.0

    let private mix (t: float32) (a: Color) (b: Color) = (a.WithOpacity t).Over b

    let private wallColour (design: StadiumDesign) =
        match design.Envelope with
        | OpenFrame -> Palette.color "#A9ACAE"
        | Fins
        | Louvres
        | Lattice -> Palette.color "#22384C"
        | BrickAndSheet
        | Arcade ->
            match design.Masonry with
            | RedBrick -> Palette.color "#93513D"
            | BuffBrick -> Palette.color "#B79A70"
            | UmberBrick -> Palette.color "#6B4F40"
            | Render -> Palette.color "#CFCBC1"

    let private steelColour (design: StadiumDesign) club =
        match design.Steel with
        | WhiteSteel -> Palette.color "#E8EBED"
        | DarkSteel -> Palette.color "#3A4047"
        | ClubSteel -> club

    /// What a drawing needs that does not change from frame to frame.
    type private Scene =
        { Design: StadiumDesign
          Roof: RoofSystem
          Stands: StadiumLayout.Stand list
          Changed: StadiumLayout.Stand -> bool }

    let private sceneOf (plan: StadiumPlan) (before: StadiumPlan option) =
        let design = StadiumDesign.ofSeed plan.DesignSeed

        { Design = design
          Roof = StadiumDesign.roofOn design plan
          Stands = StadiumLayout.standsOf plan
          Changed =
            match before |> Option.map StadiumLayout.standsOf with
            | None -> fun _ -> false
            | Some old ->
                fun stand ->
                    old
                    |> List.tryFind (fun known -> known.Side = stand.Side)
                    |> Option.forall (fun known -> known.Tiers <> stand.Tiers || known.Roofed <> stand.Roofed) }

    let private draw (canvas: ICanvas) (bounds: Rect) (scene: Scene) (field: Color) (accent: Color) (mark: Color) =
        let scale = min (float bounds.Width / pageWidth) (float bounds.Height / pageHeight)
        let originX = float bounds.X + float bounds.Width / 2.0
        let originY = float bounds.Y + float bounds.Height * 0.60

        let project (x, y, z) : Point =
            let across, away = turned (x, y)

            { X = float32 (originX + across * scale)
              Y = float32 (originY - (away * Math.Sin tilt + z * Math.Cos tilt) * scale) }

        let paint (face: Face) =
            match face.Corners |> List.map project with
            | [] -> ()
            | first :: rest ->
                let path =
                    Path.Create(
                        NonZero,
                        PathCommand.MoveTo first :: List.map PathCommand.LineTo rest
                        @ [ PathCommand.Close ]
                    )

                canvas.DrawPath(
                    path,
                    Some(fill face.Fill),
                    face.Edge
                    |> Option.map (fun (colour, width) -> { Width = width; Color = colour })
                )

        let line colour (width: float32) a b =
            canvas.DrawLine(project a, project b, { Width = width; Color = colour })

        let design, stands = scene.Design, scene.Stands
        let wall, steel = wallColour design, steelColour design field

        let ground reachX reachY fill =
            paint
                { Corners =
                    [ -reachX, -reachY, 0.0
                      reachX, -reachY, 0.0
                      reachX, reachY, 0.0
                      -reachX, reachY, 0.0 ]
                  Fill = fill
                  Edge = None }

        ground 59.0 40.0 (Palette.color "#3E6B34")
        ground 52.5 34.0 (Palette.color "#4F8A3F")
        let chalk = Palette.color "#DDE8DA"

        for x in [ -52.5; 0.0; 52.5 ] do
            line chalk 1f (x, -34.0, 0.0) (x, 34.0, 0.0)

        for y in [ -34.0; 34.0 ] do
            line chalk 1f (-52.5, y, 0.0) (52.5, y, 0.0)

        for x in [ -52.5; 52.5 ] do
            let inner = x - 16.5 * float (sign x)
            line chalk 1f (inner, -20.0, 0.0) (inner, 20.0, 0.0)

            for y in [ -20.0; 20.0 ] do
                line chalk 1f (x, y, 0.0) (inner, y, 0.0)

        let segments =
            [ for stand in stands do
                  let frames =
                      StadiumLayout.frontFrames stand (if stand.Kind = StadiumLayout.Corner then 4.0 else 1000.0)

                  for index, (a, b) in Array.indexed (Array.pairwise frames) do
                      let (ax, ay), (bx, by) = fst a, fst b
                      let (nx, ny) = snd a
                      let (mx, my) = snd b

                      let middle =
                          turned ((ax + bx) / 2.0 + 14.0 * (nx + mx), (ay + by) / 2.0 + 14.0 * (ny + my))

                      snd middle, snd (turned (nx + mx, ny + my)) > 0.0, stand, index, a, b ]
            |> List.sortByDescending (fun (depth, _, _, _, _, _) -> depth)

        for _, facesUs, stand, index, a, b in segments do
            let at ((px, py), (nx, ny)) offset z = px + nx * offset, py + ny * offset, z
            let face = StadiumLayout.facadeLine design stand
            let back = StadiumLayout.backLine stand
            let top = StadiumLayout.facadeHeight stand

            let eave =
                if stand.Roofed then
                    StadiumLayout.roofHeight stand face
                else
                    top

            let edge = if scene.Changed stand then Some(mark, 1.6f) else None

            let seating () =
                for index, tier in List.indexed stand.Tiers do
                    let seats =
                        match design.SeatColours with
                        | Tiered when index % 2 = 1 -> accent
                        | _ -> field

                    // Far stands catch the light on their seats; the near ones show us their backs.
                    paint
                        { Corners =
                            [ at a tier.FrontOffset tier.BaseHeight
                              at b tier.FrontOffset tier.BaseHeight
                              at b tier.BackOffset tier.TopHeight
                              at a tier.BackOffset tier.TopHeight ]
                          Fill =
                            mix
                                (if stand.Kind = StadiumLayout.Corner then 0.80f else 0.88f)
                                seats
                                (Palette.color "#20262C")
                          Edge = edge }

                    if index > 0 then
                        paint
                            { Corners =
                                [ at a tier.FrontOffset (tier.BaseHeight - 1.6)
                                  at b tier.FrontOffset (tier.BaseHeight - 1.6)
                                  at b tier.FrontOffset tier.BaseHeight
                                  at a tier.FrontOffset tier.BaseHeight ]
                              Fill = Palette.color "#1B2026"
                              Edge = None }

            let bays =
                let (ax, ay, _), (bx, by, _) = at a face 0.0, at b face 0.0
                max 1 (int (Math.Round(Double.Hypot(bx - ax, by - ay) / design.Bay)))

            /// A point part of the way along the segment, at an offset behind the front row.
            let along t offset z =
                let (ax, ay, _), (bx, by, _) = at a offset 0.0, at b offset 0.0
                ax + (bx - ax) * t, ay + (by - ay) * t, z

            let facade () =
                let shade = if stand.Kind = StadiumLayout.Corner then 0.86f else 1.0f

                let band z0 z1 colour =
                    paint
                        { Corners = [ at a face z0; at b face z0; at b face z1; at a face z1 ]
                          Fill = mix shade colour (Palette.color "#10151A")
                          Edge = None }

                band 0.0 eave wall

                let on t z = along t face z

                let each action =
                    for i in 0 .. bays - 1 do
                        action (float i / float bays) (float (i + 1) / float bays)

                match design.Envelope with
                | OpenFrame ->
                    let mutable z, level = 5.0, 0

                    while z < eave - 2.0 do
                        band z (z + 1.3) (if level % 2 = 0 then field else Palette.color "#D9DAD7")
                        z <- z + 4.2
                        level <- level + 1

                    each (fun t _ -> line (Palette.color "#6F7477") 1f (on t 0.0) (on t eave))
                | BrickAndSheet ->
                    band (if eave < 9.0 then eave * 0.55 else 9.2) eave field
                    each (fun t _ -> line (mix 0.4f (Palette.color "#000000") wall) 1f (on t 0.0) (on t (min eave 9.0)))
                | Arcade ->
                    let orders = max 1 (int (Math.Round(eave / 11.0)))
                    let height = eave / float orders

                    each (fun t0 t1 ->
                        for order in 0 .. orders - 1 do
                            let z = height * float order
                            let inset = (t1 - t0) * 0.18

                            let arch =
                                [ for step in 0..6 do
                                      let angle = Math.PI * float step / 6.0
                                      let middle, half = (t0 + t1) / 2.0, (t1 - t0) / 2.0 - inset
                                      on (middle - half * Math.Cos angle) (z + height * (0.45 + 0.35 * Math.Sin angle)) ]

                            paint
                                { Corners = on (t0 + inset) z :: arch @ [ on (t1 - inset) z ]
                                  Fill = Palette.color "#26333D"
                                  Edge = None })
                | Fins ->
                    each (fun t0 t1 ->
                        for part in 0..2 do
                            let t = t0 + (t1 - t0) * float part / 3.0
                            line (if part = 0 then field else steel) 1.2f (on t 5.0) (on t (eave + 1.0)))
                | Louvres ->
                    for z in 5.0 .. 2.4 .. eave do
                        line (if z < eave * 0.4 then field else steel) 1.2f (on 0.0 z) (on 1.0 z)
                | Lattice ->
                    let modules = max 1 (int (Math.Round((eave - 5.0) / design.Bay)))
                    let height = (eave - 5.0) / float modules

                    each (fun t0 t1 ->
                        for level in 0 .. modules - 1 do
                            let z = 5.0 + height * float level
                            line steel 1f (on t0 z) (on t1 (z + height))
                            line steel 1f (on t1 z) (on t0 (z + height)))

                if edge.IsSome then
                    line mark 1.6f (at a face 0.0) (at b face 0.0)

            let roof () =
                if stand.Roofed then
                    let front = StadiumLayout.roofFront stand
                    let height = StadiumLayout.roofHeight stand
                    let span = back - front

                    let sheet =
                        if scene.Roof = Membrane then
                            Palette.color "#E4E7E6"
                        else
                            Palette.color "#BCC2C6"

                    paint
                        { Corners =
                            [ along 0.0 front (height front)
                              along 1.0 front (height front)
                              along 1.0 (face + 1.0) (height face)
                              along 0.0 (face + 1.0) (height face) ]
                          Fill =
                            mix
                                (if stand.Kind = StadiumLayout.Corner then 0.93f else 1.0f)
                                sheet
                                (Palette.color "#20262C")
                          Edge = None }

                    let seam = mix 0.22f (Palette.color "#20262C") sheet

                    for bay in 0..bays do
                        let t = float bay / float bays
                        line seam 1f (along t front (height front)) (along t (face + 1.0) (height face))

                    for offset in [ front; face + 1.0 ] do
                        line steel 1.4f (along 0.0 offset (height offset)) (along 1.0 offset (height offset))

                    match scene.Roof with
                    | Girders
                    | Membrane -> ()
                    | Masts ->
                        // A mast on every other axis, as the structure has them: a corner segment is one bay.
                        for bay in 1 + index % 2 .. 2 .. bays do
                            let t = (float bay - 0.5) / float bays
                            let head = along t back (height back + max 5.0 (0.42 * span))
                            line steel 2f (along t back (height back)) head
                            line steel 1f head (along t (front + 1.0) (height front))
                            line steel 1f head (along t (face + 2.0) (height face))
                    | Goalpost when stand.Kind = StadiumLayout.Corner -> ()
                    | Goalpost ->
                        let offset = front + 0.32 * span
                        let low t = along t offset (height offset)

                        let high t =
                            along t offset (height offset + (2.0 + 0.32 * span) * (0.62 + 1.52 * t * (1.0 - t)))

                        let panels = 2 * (bays / 2) + 2

                        for panel in 0 .. panels - 1 do
                            let t0, t1 = float panel / float panels, float (panel + 1) / float panels
                            line steel 1.8f (high t0) (high t1)
                            line steel 1f (low t0) (high t0)

                            if panel % 2 = 0 then
                                line steel 1f (low t0) (high t1)
                            else
                                line steel 1f (high t0) (low t1)

                        line steel 1.8f (low 0.0) (low 1.0)
                        line steel 1f (low 1.0) (high 1.0)

                    if edge.IsSome then
                        for bay in [ 0.0; 1.0 ] do
                            line mark 1.8f (along bay front (height front)) (along bay (face + 1.0) (height face))

                        for offset in [ front; face + 1.0 ] do
                            line mark 1.8f (along 0.0 offset (height offset)) (along 1.0 offset (height offset))

            let gable frame joined =
                if not joined && stand.Kind = StadiumLayout.Straight then
                    let low = StadiumLayout.lowTier stand

                    // The space under a roof that rises over its neighbour's reads as shade, not as a hole.
                    if stand.Roofed then
                        let front = StadiumLayout.roofFront stand

                        paint
                            { Corners =
                                [ at frame front (low.BaseHeight + 1.0)
                                  at frame front (StadiumLayout.roofHeight stand front)
                                  at frame face eave
                                  at frame face 0.0 ]
                              Fill = Palette.color "#1B2026"
                              Edge = None }

                    paint
                        { Corners =
                            [ at frame low.FrontOffset 0.0
                              at frame low.FrontOffset (low.BaseHeight + 1.0)
                              for tier in stand.Tiers do
                                  at frame tier.BackOffset (tier.TopHeight + 1.0)
                              at frame back eave
                              at frame face eave
                              at frame face 0.0 ]
                          Fill = mix 0.82f wall (Palette.color "#10151A")
                          Edge = None }

            let ends () =
                // Only the end turned to the page is seen past the seats.
                let first, last =
                    StadiumLayout.frontFrames stand 1000.0
                    |> fun frames -> frames[0], Array.last frames

                let depth ((x, y), _) = snd (turned (x, y))

                if a = first && depth first <= depth last then
                    gable first (fst stand.Joined)

                if b = last && depth last < depth first then
                    gable last (snd stand.Joined)

            if facesUs then
                facade ()
                seating ()
                ends ()
            else
                seating ()
                ends ()
                facade ()

            roof ()

    let view (plan: StadiumPlan) (before: StadiumPlan option) (kit: ClubKit option) props =
        let packed (hex: string) = Palette.color hex

        let field, accent =
            match kit with
            | Some kit -> packed kit.Primary, packed kit.Secondary
            | None -> Palette.accent, Palette.color "#FFFFFF"

        // A club in white seats its crowd on its darker colour, as its ground does in the match.
        let bright (c: Color) = int c.R + int c.G + int c.B > 660

        let field, accent =
            if bright field && not (bright accent) then
                accent, field
            else
                field, accent

        let scene = sceneOf plan before
        Drawing.create props (fun context -> draw context.Canvas context.Bounds scene field accent Palette.accent)

/// The board page's stadium: the ground as it stands, the works on offer and the designs for a new one.
module StadiumView =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private envelope (plan: StadiumPlan) =
        match Stadium.envelope plan.DesignSeed with
        | OpenFrame -> es' "Estructura de hormigón a la vista" "Bare concrete frame"
        | BrickAndSheet -> es' "Ladrillo y chapa" "Brick and steel sheet"
        | Arcade -> es' "Fachada de arcos" "Arcaded front"
        | Fins -> es' "Piel de aletas verticales" "Skin of vertical fins"
        | Louvres -> es' "Piel de lamas horizontales" "Skin of horizontal louvres"
        | Lattice -> es' "Malla de acero en rombos" "Diamond steel lattice"

    let private roof (plan: StadiumPlan) =
        match StadiumDesign.roofOn (StadiumDesign.ofSeed plan.DesignSeed) plan with
        | Girders -> es' "techo en voladizo" "cantilevered roof"
        | Goalpost -> es' "techo colgado de grandes cerchas" "roof hung from long trusses"
        | Masts -> es' "techo de mástiles y tensores" "roof on masts and cables"
        | Membrane -> es' "techo de membrana tensada" "tensioned membrane roof"

    let private character (plan: StadiumPlan) = $"{envelope plan}, {roof plan}"

    let private fact (title: string) (value: string) =
        vstack
            [ gap 2f ]
            [ Label.overline title [ textColor _.Dim ]
              label (Palette.display 22f Palette.textMain) value [ textMaxLines 1 ] ]

    let private offer (considered: StadiumWork option) dispatch (club: Club) (quote: StadiumQuote) : Element =
        let title =
            match quote.Work with
            | MoveTo _ -> envelope quote.Result
            | work -> StadiumText.work work

        let gains =
            match quote.Work with
            | MoveTo _ ->
                let total = StadiumText.seats (Stadium.capacity quote.Result)
                es' $"{total} lugares" $"{total} seats"
            | RoofStand _ -> es' "Cubre las butacas de la tribuna" "Covers the seats of the stand"
            | _ -> es' $"+{StadiumText.seats quote.SeatsGained} lugares" $"+{StadiumText.seats quote.SeatsGained} seats"

        let before =
            match quote.Work with
            | MoveTo _ -> None
            | _ -> Some club.Stadium

        Card.create
            [ flex 1f; minWidth 300f; maxWidth 380f; padding 16f; gap 10f ]
            [ StadiumDrawing.view quote.Result before club.Kit [ widthFill; height 178f ]
              label (Palette.bodyBold 15f Palette.textMain) title [ textMaxLines 1 ]
              label (Palette.body 13f Palette.textSub) gains [ textMaxLines 1 ]
              match quote.Work with
              | MoveTo _ -> Label.muted (roof quote.Result) [ textMaxLines 1 ]
              | _ -> ()
              label
                  (Palette.body 13f Palette.textMuted)
                  $"{Formatters.money quote.Cost} · {StadiumText.days quote.Days}"
                  [ textMaxLines 1 ]
              match StadiumWorks.check club quote with
              | Error refusal ->
                  label (Palette.body 13f Palette.warning) (StadiumText.refusal refusal) [ textMaxLines 1 ]
              | Ok() when considered = Some quote.Work ->
                  hstack
                      [ gap 8f ]
                      [ Button.primary
                            (es' $"Pagar {Formatters.money quote.Cost}" $"Pay {Formatters.money quote.Cost}")
                            [ onClick (fun () -> dispatch (StadiumMsg(StadiumMsg.OrderWork quote.Work))) ]
                        Button.ghost
                            (es' "Cancelar" "Cancel")
                            [ onClick (fun () -> dispatch (StadiumMsg(StadiumMsg.ConsiderWork None))) ] ]
              | Ok() ->
                  Button.secondary
                      (es' "Construir" "Build")
                      [ onClick (fun () -> dispatch (StadiumMsg(StadiumMsg.ConsiderWork(Some quote.Work)))) ] ]

    let sections
        (config: WorldEngineConfig)
        (considered: StadiumWork option)
        (dispatch: Msg -> unit)
        (gs: GameState)
        (club: Club)
        : Element list =
        let seats = Stadium.capacity club.Stadium
        let crowd = min seats (int (Economy.ordinaryCrowd config.Economy club.Reputation))
        let offers = StadiumWorks.offers config.Stadium club

        let isMove (quote: StadiumQuote) =
            match quote.Work with
            | MoveTo _ -> true
            | _ -> false

        let moves, works = offers |> List.partition isMove

        let row quotes =
            hstack [ widthFill; gap 12f; wrap Wrap ] (quotes |> List.map (offer considered dispatch club))

        [ Panel.create
              (es' "Estadio" "Stadium")
              [ padding 22f ]
              [ hstack
                    [ widthFill; gap 28f ]
                    [ StadiumDrawing.view club.Stadium None club.Kit [ flex 1f; height 340f ]
                      vstack
                          [ width 320f; gap 18f; alignSelf Align.Center ]
                          [ fact (es' "Capacidad" "Capacity") (StadiumText.seats seats)
                            fact
                                (es' "Público de un partido común" "Crowd on an ordinary day")
                                $"{StadiumText.seats crowd} ({100 * crowd / max 1 seats}%%)"
                            Label.muted (character club.Stadium) [ textWrap true; widthFill ]
                            match club.StadiumProject with
                            | Some project ->
                                let opening = Formatters.fullDate project.Opens
                                let days = max 1 (project.Opens - project.Started).Days
                                let passed = (gs.CurrentDate - project.Started).Days

                                vstack
                                    [ widthFill; gap 8f ]
                                    [ label (Palette.bodyBold 14f Palette.accent) (StadiumText.work project.Work) []
                                      Ui.progressBar
                                          (float32 passed)
                                          (float32 days)
                                          Palette.accent
                                          [ widthFill; height 8f ]
                                      Label.muted (es' $"Se inaugura el {opening}" $"Opens on {opening}") [] ]
                            | None -> () ] ] ]
          if club.StadiumProject.IsNone then
              if not works.IsEmpty then
                  Panel.create (es' "Obras posibles" "Possible works") [ padding 22f ] [ row works ]

              Panel.create
                  (es' "Mudarse a un estadio nuevo" "Move to a new stadium")
                  [ padding 22f ]
                  [ Label.muted
                        (es'
                            "Proyectos hechos para el club, cada uno distinto. Al elegir uno, los otros no vuelven."
                            "Designs drawn for the club, no two alike. Once you choose one, the others will not come back.")
                        [ textWrap true; widthFill ]
                    row moves ] ]
