namespace FootballEngine.Client.Match3D

open System
open FootballEngine.Domain

/// Turns a club's building plan into stands, seats and fittings. Coordinates are metres with the pitch's centre at the
/// origin, x along the pitch, y across it with the main stand at -y, and z up.
module StadiumLayout =

    let pitchLength = Stadium.pitchLength
    // Lines are painted inside the pitch and posts are as thick as the line, so a goal stands on the line's centre.
    let goalX = pitchLength / 2.0 - 0.06
    let pitchWidth = Stadium.pitchWidth
    let seatPitch = Stadium.seatPitch
    let aisleWidth = 1.2
    // A 0.44 m shell and a finger's gap.
    let seatMinPitch = 0.46
    /// A shorter block at the end of a run joins its neighbour instead of standing as a strip.
    let minBlock = 6
    /// The concrete section is swept between frames this far apart; anything fixed to it shares the chords.
    let sectionStep = 2.0
    let railingLength = 2.0
    /// Portal, walls and handrail, plus elbow room for the seat beside them.
    let vomitoryClearHalf = 1.8
    /// Rows the 4 m deep portal reaches into.
    let vomitoryRows = 5
    /// The scoreboard case's extent above and below its origin in the kit.
    let scoreboardTop = 7.3
    /// The case hangs this far behind the roof's front edge and this far below the sheet, clear of the frames.
    let scoreboardInset = 1.6
    let scoreboardDrop = 1.9
    // Module origin ahead of the wall: its body front then stands 20 mm clear of the concrete.
    let fasciaProud = 0.04
    let scoreboardSill = 0.3
    let aisleEvery = Stadium.blockSeats
    let benchInner = 4.0
    let benchLength = 7.0
    let techZoneHalf = benchInner + benchLength + 2.0
    /// Perimeter LED cabinet width; matches CABINET_W in kit_pieces.py.
    let boardCabinet = 1.6
    /// Authored fascia module length; placements stretch it to the chord it covers.
    let ribbonLength = 10.0
    let towerHeight = 42.0

    /// Head height and structure between a tier's last row and the soffit of the tier above it.
    let tierGap = 3.6
    /// A seated eye above its own tread, and how far it sits behind the front of it.
    let eyeHeight = 1.2
    /// Clearance of each sightline over the eye in front. 60 mm is the least at which a seat still sees the touchline.
    let sightClearance = 0.06
    /// Stairs in a seating bowl may not be steeper than this.
    let steepestRake = 34.0

    let private round (x: float) (digits: int) = Math.Round(x, digits)

    let private toRadians (degrees: float) = degrees * (Math.PI / 180.0)
    let private toDegrees (radians: float) = radians * (180.0 / Math.PI)

    type StandKind =
        | Straight
        | Corner

    type Tier =
        { Rows: int
          RowDepth: float
          Riser: float
          FrontOffset: float
          BaseHeight: float }

        member t.BackOffset = t.FrontOffset + float t.Rows * t.RowDepth
        member t.TopHeight = t.BaseHeight + float t.Rows * t.Riser

        /// Underside of the raking slab at an offset from the front line.
        member t.Soffit(offset: float) =
            t.BaseHeight - 1.0 + (offset - t.FrontOffset) * t.Riser / t.RowDepth

    type Stand =
        {
            Side: string
            Kind: StandKind
            Start: float * float
            End: float * float
            Centre: float * float
            Radius: float
            A0: float
            A1: float
            Tiers: Tier list
            Roofed: bool
            Main: bool
            /// Whether a neighbour as tall as this stand continues it past its start and past its end.
            Joined: bool * bool
            /// How many of this stand's tiers, from the lowest, run on level into the corner past its start and its end.
            Level: int * int
        }

    type Piece =
        { Piece: string
          X: float
          Y: float
          Z: float
          Yaw: float
          Tint: string
          Scale: float * float * float }

    type Lighting =
        | TowerLighting
        | RoofLighting

    type Layout =
        { Plan: StadiumPlan
          Design: StadiumDesign
          Capacity: int
          Lighting: Lighting
          Stands: Stand list
          Pieces: Piece list }

    /// Least riser that keeps every row's view of the touchline `sightClearance` above the row in front. The last row
    /// decides, because each row further back looks over more heads at a flatter angle.
    let riserFor (distance: float) (baseHeight: float) (rows: int) =
        let depth = Stadium.rowDepth
        let steepest = depth * Math.Tan(toRadians steepestRake)

        let clears riser =
            let row = float (rows - 1)
            let eye = distance + row * depth
            let height = baseHeight + eyeHeight + row * riser
            eye * (height + riser) / (eye + depth) - height >= sightClearance

        Seq.initInfinite (fun step -> 0.25 + 0.01 * float step)
        |> Seq.find (fun riser -> riser >= steepest || clears riser)
        |> min steepest

    let private tiersOf (runoff: float) (rows: int list) : Tier list =
        let mutable front = 0.0
        let mutable height = 0.9

        [ for i, count in List.indexed rows do
              let depth = float count * Stadium.rowDepth

              if i > 0 then
                  front <- front - min Stadium.overhangMost (depth * Stadium.overhangShare)

              let tier =
                  { Rows = count
                    RowDepth = Stadium.rowDepth
                    Riser = round (riserFor (runoff + front) height count) 3
                    FrontOffset = round front 3
                    BaseHeight = round height 3 }

              front <- tier.BackOffset
              height <- tier.TopHeight + tierGap
              tier ]

    let length (st: Stand) =
        match st.Kind with
        | Straight -> Double.Hypot(fst st.End - fst st.Start, snd st.End - snd st.Start)
        | Corner -> toRadians (st.A1 - st.A0) * st.Radius

    // Straight runs go counter-clockwise around the pitch so the pitch is on their left; corners are arcs.
    let frontFrames (st: Stand) (step: float) : ((float * float) * (float * float))[] =
        match st.Kind with
        | Straight ->
            let (ax, ay), (bx, by) = st.Start, st.End
            let len = Double.Hypot(bx - ax, by - ay)
            let dx, dy = (bx - ax) / len, (by - ay) / len
            let n = max 1 (int (len / step))

            Array.init (n + 1) (fun i ->
                let t = float i / float n
                ((ax + (bx - ax) * t, ay + (by - ay) * t), (dy, -dx)))
        | Corner ->
            let cx, cy = st.Centre
            let sweep = toRadians (st.A1 - st.A0)
            let n = max 2 (int (sweep * st.Radius / step) + 4)

            Array.init (n + 1) (fun i ->
                let a = toRadians st.A0 + sweep * float i / float n

                ((cx + Math.Cos(a) * st.Radius, cy + Math.Sin(a) * st.Radius), (Math.Cos(a), Math.Sin(a))))

    let edgeBeam = 0.5

    let tierProfile (t: Tier) (upper: bool) : (float * float)[] =
        let fo = t.FrontOffset
        let h = t.BaseHeight
        let d = t.RowDepth
        let r = t.Riser
        let rows = t.Rows
        let pts = ResizeArray<float * float>()

        let back = fo + float rows * d + 0.6

        if upper then
            // The slab rakes with its rows behind an edge beam deep enough to carry the fascia screens.
            pts.Add((back, t.Soffit back))
            pts.Add((fo + edgeBeam, t.Soffit(fo + edgeBeam)))
            pts.Add((fo + edgeBeam, h - 1.4))
            pts.Add((fo, h - 1.4))
        else
            pts.Add((fo, 0.0))

        pts.Add((fo, h + 0.25))

        for i in 0 .. rows - 1 do
            let z = h + float i * r
            pts.Add((fo + float i * d, z))
            pts.Add((fo + float (i + 1) * d, z))
            pts.Add((fo + float (i + 1) * d, z + r))

        pts.Add((back, h + float rows * r + 1.1))
        pts.Add((back, (if upper then t.Soffit back else 0.0)))

        pts |> Seq.map (fun (o, z) -> (round o 4, round z 4)) |> Array.ofSeq

    // Every fourth aisle block hosts a vomitory in the middle rows of the tier.
    let vomitoryBlock (block: int) = block % 4 = 2

    let private hasVomitories (t: Tier) = t.Rows >= 12

    let private inVomitory (t: Tier) (row: int) (fromCentre: float) =
        let first = t.Rows / 2 - 2
        // The row below the mouth is the gangway out to both aisles.
        row = first - 1
        || (row >= first && row < first + vomitoryRows && fromCentre < vomitoryClearHalf)

    // Wedges are sized at the middle row so corner blocks match the straights'.
    let private cornerBlocks (st: Stand) (t: Tier) =
        let middle = st.Radius + t.FrontOffset + float t.Rows * t.RowDepth / 2.0
        let sweep = toRadians (st.A1 - st.A0)

        let count =
            max 1 (int (Math.Floor(sweep * middle / (float (aisleEvery + 2) * seatPitch) + 0.5)))

        count, sweep / float count

    /// The front-line frame at the centre of every block that hosts a vomitory.
    let vomitoryFrames (st: Stand) (t: Tier) : ((float * float) * (float * float))[] =
        if not (hasVomitories t) then
            [||]
        else
            match st.Kind with
            | Corner ->
                let count, wedge = cornerBlocks st t
                let cx, cy = st.Centre

                [| for block in 0 .. count - 1 do
                       if vomitoryBlock block then
                           let a = toRadians st.A0 + (float block + 0.5) * wedge
                           (cx + Math.Cos(a) * st.Radius, cy + Math.Sin(a) * st.Radius), (Math.Cos(a), Math.Sin(a)) |]
            | Straight ->
                let fr = frontFrames st seatPitch

                [| for block, i in Array.indexed [| aisleEvery / 2 .. aisleEvery + 2 .. fr.Length - 2 |] do
                       if vomitoryBlock block then
                           fr.[i] |]

    /// From the front edge of a row to the origin of its seats: the shoes of whoever sits there reach 0.51 m ahead of
    /// it, and through the parapet if there is less, and the backrest needs 0.265 m of the 0.8 m row behind it.
    let private seatOffset = 0.53

    // Each row holds as many seats as its own arc fits: spacing taken from the front line would fan out.
    let private cornerSeats (st: Stand) (t: Tier) =
        let cx, cy = st.Centre
        let count, wedge = cornerBlocks st t

        [| for row in 0 .. t.Rows - 1 do
               let o = t.FrontOffset + float row * t.RowDepth + seatOffset
               let r = st.Radius + o
               let z = t.BaseHeight + float row * t.Riser
               let usable = wedge * r - aisleWidth
               // The nearest whole count, unless that would pack seats closer than their shells allow.
               let nearest = max 0 (int (Math.Floor(usable / seatPitch + 0.5)))

               let seats =
                   if nearest > 0 && usable / float nearest < seatMinPitch then
                       nearest - 1
                   else
                       nearest

               for block in 0 .. count - 1 do
                   let centre = toRadians st.A0 + (float block + 0.5) * wedge
                   let portal = hasVomitories t && vomitoryBlock block

                   for j in 0 .. seats - 1 do
                       // The row's slack is shared between its seats, so both aisle edges run straight up the block.
                       let along = (float j + 0.5) * usable / float seats - usable / 2.0

                       if not (portal && inVomitory t row (abs along)) then
                           let a = centre + along / r
                           let yaw = toDegrees (Math.Atan2(-Math.Sin(a), -Math.Cos(a))) - 90.0

                           yield
                               (round (cx + Math.Cos(a) * r) 4,
                                round (cy + Math.Sin(a) * r) 4,
                                round z 4,
                                round yaw 3,
                                row) |]

    let seatPositions (st: Stand) (t: Tier) : (float * float * float * float * int)[] =
        if st.Kind = Corner then
            cornerSeats st t
        else
            let fr = frontFrames st seatPitch

            [| for row in 0 .. t.Rows - 1 do
                   let o = t.FrontOffset + float row * t.RowDepth + seatOffset
                   let z = t.BaseHeight + float row * t.Riser

                   for i in 0 .. fr.Length - 2 do
                       let k = i % (aisleEvery + 2)
                       let block = i / (aisleEvery + 2)

                       // Aisles fall between the seat blocks; a vomitory replaces only the seats its portal covers.
                       let aisle =
                           k >= aisleEvery && (block + 1) * (aisleEvery + 2) + minBlock <= fr.Length - 1

                       let middle = block * (aisleEvery + 2) + aisleEvery / 2

                       let vomitory =
                           hasVomitories t
                           && vomitoryBlock block
                           && middle < fr.Length - 1
                           && inVomitory t row (abs (float i + 0.5 - float middle) * seatPitch)

                       if not aisle && not vomitory then
                           let (px, py), (nx, ny) = fr.[i]
                           let (qx, qy), _ = fr.[i + 1]
                           let cx, cy = (px + qx) / 2.0, (py + qy) / 2.0
                           let yaw = toDegrees (Math.Atan2(-ny, -nx)) - 90.0

                           yield (round (cx + nx * o) 4, round (cy + ny * o) 4, round z 4, round yaw 3, row) |]

    let lowTier (st: Stand) = List.head st.Tiers
    let topTier (st: Stand) = List.last st.Tiers

    /// Offset of the back wall of the last row, where the roof's front columns stand.
    let backLine (st: Stand) = (topTier st).BackOffset + 0.6

    /// Offset of the facade. A single low tier needs no gallery: its back wall is the facade.
    let facadeLine (design: StadiumDesign) (st: Stand) =
        if st.Tiers.Length = 1 && (topTier st).Rows < 20 then
            backLine st + 1.2
        else
            backLine st + design.Gallery

    let facadeHeight (st: Stand) = (topTier st).TopHeight + 1.1

    /// Head room between the last row's parapet and the roof; a deep roof needs a deeper girder in it.
    let roofClearance = 4.6
    /// The roof falls away from the pitch, which opens the back rows' view and takes the rain behind the stand.
    let roofPitch = Math.Tan(5.0 * Math.PI / 180.0)
    /// No cantilever here reaches further than this; a deeper stand leaves its first rows in the open.
    let longestRoof = 44.0

    /// Offset of the roof's front edge: over the front row unless the reach says otherwise.
    let roofFront (st: Stand) =
        max (lowTier st).FrontOffset (backLine st - longestRoof)

    let roofHeight (st: Stand) (offset: float) =
        facadeHeight st + roofClearance + (backLine st - offset) * roofPitch

    /// Structural axes: equal bays along the front whose lines run square to it, or through a corner's centre.
    let axes (design: StadiumDesign) (st: Stand) : ((float * float) * (float * float))[] =
        match st.Kind with
        | Straight ->
            let (ax, ay), (bx, by) = st.Start, st.End
            let run = length st
            let bays = max 2 (int (Math.Round(run / design.Bay)))
            let dx, dy = (bx - ax) / run, (by - ay) / run

            Array.init (bays + 1) (fun i ->
                let t = float i / float bays
                (ax + (bx - ax) * t, ay + (by - ay) * t), (dy, -dx))
        | Corner ->
            let cx, cy = st.Centre
            let sweep = toRadians (st.A1 - st.A0)

            let bays =
                max 3 (int (Math.Round(sweep * (st.Radius + facadeLine design st) / design.Bay / 1.25)))

            Array.init (bays + 1) (fun i ->
                let a = toRadians st.A0 + sweep * float i / float bays
                (cx + Math.Cos a * st.Radius, cy + Math.Sin a * st.Radius), (Math.Cos a, Math.Sin a))

    // Emitter positions come from kit.json and are passed in, so the port has no hidden file dependency.
    let lampPositions
        (pieces: Piece list)
        (kitEmitters: Map<string, (float * float * float) list>)
        : (float * float * float)[] =
        [| for pc in pieces do
               let sx, sy, sz = pc.Scale

               for (ex0, ey0, ez0) in Map.tryFind pc.Piece kitEmitters |> Option.defaultValue [] do
                   let ex = ex0 * sx
                   let ey = ey0 * sy
                   let ez = ez0 * sz
                   let a = toRadians pc.Yaw

                   yield
                       (round (pc.X + ex * Math.Cos(a) - ey * Math.Sin(a)) 4,
                        round (pc.Y + ex * Math.Sin(a) + ey * Math.Cos(a)) 4,
                        round (pc.Z + ez) 4) |]

    let aimingTargets (lamps: (float * float * float)[]) : (float * float * float)[] =
        let cols = 13
        let rows = 7

        let grid =
            [| for j in 0 .. rows - 1 do
                   for i in 0 .. cols - 1 ->
                       (-pitchLength / 2.0 + 4.0 + (pitchLength - 8.0) * float i / float (cols - 1),
                        -pitchWidth / 2.0 + 4.0 + (pitchWidth - 8.0) * float j / float (rows - 1)) |]

        // Bearing order plus a stride co-prime with the grid size spreads neighbouring lamps over different spots.
        let order =
            Array.init lamps.Length id
            |> Array.sortBy (fun k ->
                let lx, ly, _ = lamps.[k]
                (Math.Atan2(ly, lx), k))

        let stride = 11
        let targets = Array.create lamps.Length (0.0, 0.0, 0.0)

        order
        |> Array.iteri (fun rank k ->
            let lx, ly, _ = lamps.[k]

            let pointAt step =
                grid.[(rank * stride + step) % grid.Length]

            // Far-side preference: the last step is taken unconditionally, so the search always terminates.
            let step =
                Seq.init grid.Length id
                |> Seq.find (fun s ->
                    let gx, gy = pointAt s
                    gx * lx + gy * ly <= 0.0 || s = grid.Length - 1)

            let gx, gy = pointAt step
            targets.[k] <- (round gx 3, round gy 3, 0.0))

        targets

    // A ~24 m spot at the target, clamped to real luminaire optics: far targets need narrow beams so a wide beam
    // from a corner mast does not spill its lower edge onto the stands.
    let beamHalfAngles (lamps: (float * float * float)[]) (targets: (float * float * float)[]) : float[] =
        Array.map2
            (fun (lx, ly, lz) (tx, ty, tz) ->
                let dx = lx - tx
                let dy = ly - ty
                let dz = lz - tz
                let d = Math.Sqrt(dx * dx + dy * dy + dz * dz)
                round (min 20.0 (max 6.0 (toDegrees (Math.Atan(12.0 / max d 1.0))))) 3)
            lamps
            targets

    let private yawTowardsPitch (st: Stand) =
        match st.Kind with
        | Corner ->
            let mid = toRadians ((st.A0 + st.A1) / 2.0)
            toDegrees (Math.Atan2(-Math.Sin(mid), -Math.Cos(mid))) - 90.0
        | Straight ->
            let dx = fst st.End - fst st.Start
            let dy = snd st.End - snd st.Start
            toDegrees (Math.Atan2(dy, dx))

    // Main TV position on the halfway line, in front of the main stand at 14 to 22 m; the camera rides this gantry so
    // framing follows each stadium's real geometry.
    let broadcastGantry (main: Stand) : float * float * float =
        let target = min 22.0 (14.0 + 0.1 * (topTier main).TopHeight)
        let my = snd main.Start

        match
            main.Tiers
            |> List.tryFind (fun t -> t.BaseHeight <= target && target <= t.TopHeight)
        with
        | Some t -> 0.0, my - (t.FrontOffset - 1.5), target
        | None when main.Roofed ->
            // A low roofed stand hangs the gantry under the roof so its frames stay behind the lens.
            let offset = roofFront main + 3.0
            0.0, my - offset, roofHeight main offset - 4.0
        | None -> 0.0, my - (topTier main).BackOffset, (topTier main).TopHeight + 2.5

    let private pieces (design: StadiumDesign) (radius: float) (stands: Stand list) (lighting: Lighting) : Piece list =
        let out = ResizeArray<Piece>()
        let unitScale = (1.0, 1.0, 1.0)
        // Glass balustrades belong with a glazed skin; masonry and bare frames keep tubular rails.
        let modern = design.Belly > 0.0

        let add piece x y z yaw tint (sx, sy, sz) =
            out.Add(
                { Piece = piece
                  X = round x 3
                  Y = round y 3
                  Z = round z 3
                  Yaw = round yaw 2
                  Tint = tint
                  Scale = (round sx 4, round sy 4, round sz 4) }
            )

        let put piece x y z yaw = add piece x y z yaw "none" unitScale

        // The goal's net hangs behind its local -Y; yaw +90 sends it to +X, so each net points away from the pitch.
        for sx in [ -1.0; 1.0 ] do
            put "goal" (sx * goalX) 0.0 0.0 (90.0 * sx)
            put "goal_net" (sx * goalX) 0.0 0.0 (90.0 * sx)

            for sy in [ -1.0; 1.0 ] do
                add "corner_flag" (sx * pitchLength / 2.0) (sy * pitchWidth / 2.0) 0.0 0.0 "clubPrimary" unitScale

        // Boards sit 4 m off the touchlines and 5 m behind the goal lines; the main side leaves the technical zone
        // clear, where the benches and tunnel meet the pitch.
        let boardY = pitchWidth / 2.0 + 4.0
        // One instance per 1.6 m LED cabinet, laid end to end and centred on each run.
        let sideCount = int (Math.Floor(pitchLength / boardCabinet))
        let x0 = -float sideCount * boardCabinet / 2.0

        for side in [ -1.0; 1.0 ] do
            for i in 0 .. sideCount - 1 do
                let x = x0 + float i * boardCabinet

                if not (side < 0.0 && x + boardCabinet > -techZoneHalf && x < techZoneHalf) then
                    let yaw = if side < 0.0 then 0.0 else 180.0
                    let px = if side < 0.0 then x else x + boardCabinet
                    put "adboard" px (side * boardY) 0.0 yaw

        let boardX = pitchLength / 2.0 + 5.0
        let endCount = int (Math.Floor((pitchWidth - 8.0) / boardCabinet))
        let y0 = -float endCount * boardCabinet / 2.0

        for side in [ -1.0; 1.0 ] do
            for i in 0 .. endCount - 1 do
                let y = y0 + float i * boardCabinet
                let yaw = if side < 0.0 then -90.0 else 90.0
                let py = if side < 0.0 then y + boardCabinet else y
                put "adboard" (side * boardX) py 0.0 yaw

        for st in stands do
            for (ti, t) in List.indexed st.Tiers do
                let fo = t.FrontOffset
                let rail = if ti > 0 && modern then "railing_glass" else "railing"
                let corner = st.Kind = Corner

                // An arc grows with the tier's offset, so its bays are counted on the rail's own radius.
                let railStep =
                    railingLength * (if corner then st.Radius / (st.Radius + fo) else 1.0)

                let posts =
                    frontFrames st railStep
                    |> Array.map (fun ((x, y), (nx, ny)) -> x + nx * (fo - 0.05), y + ny * (fo - 0.05))

                for ((ax, ay), (bx, by)) in Array.pairwise posts do
                    add
                        rail
                        ax
                        ay
                        (t.BaseHeight + 0.25)
                        (toDegrees (Math.Atan2(by - ay, bx - ax)))
                        "none"
                        (Double.Hypot(bx - ax, by - ay) / railingLength, 1.0, 1.0)

                if ti > 0 then
                    // Each module spans the chord between two frames, so the fascia has no gaps on straights and
                    // follows the curve in the corners.
                    let ends =
                        // In corners a module must share the wall's chords, or the wall bulges through it.
                        frontFrames st (if corner then sectionStep else ribbonLength)
                        |> Array.map (fun ((x, y), (nx, ny)) ->
                            x + nx * (fo - fasciaProud), y + ny * (fo - fasciaProud))

                    for ((ax, ay), (bx, by)) in Array.pairwise ends do
                        add
                            "led_ribbon"
                            ax
                            ay
                            (t.BaseHeight - 1.35)
                            (toDegrees (Math.Atan2(by - ay, bx - ax)))
                            "none"
                            (Double.Hypot(bx - ax, by - ay) / ribbonLength, 1.0, 1.0)

                let gapRow = t.Rows / 2 - 2

                for ((x, y), (nx, ny)) in vomitoryFrames st t do
                    let o = fo + float gapRow * t.RowDepth

                    put
                        "vomitory"
                        (x + nx * o)
                        (y + ny * o)
                        (t.BaseHeight + float gapRow * t.Riser)
                        (toDegrees (Math.Atan2(-ny, -nx)) - 90.0)

            if lighting = RoofLighting && st.Roofed then
                let front = roofFront st + 0.5

                let edge =
                    axes design st
                    |> Array.map (fun ((x, y), (nx, ny)) -> x + nx * front, y + ny * front)

                for ((ax, ay), (bx, by)) in Array.pairwise edge do
                    // A bar faces the pitch, so it runs from the bay's far end back to its near one.
                    let dx, dy = ax - bx, ay - by

                    add
                        "roof_light_bar"
                        bx
                        by
                        (roofHeight st front - 1.5)
                        (toDegrees (Math.Atan2(dy, dx)))
                        "none"
                        (Double.Hypot(dx, dy) / 10.0, 1.0, 1.0)

        // The south stand is always the first side built, so a main stand is always present.
        let main = stands |> List.find (fun s -> s.Main)
        let my = snd main.Start

        // One bench per club, symmetric about the halfway line, fronts 3 m off the touchline.
        let benchFront = -pitchWidth / 2.0 - 3.0
        put "dugout" (-benchInner - benchLength) benchFront 0.0 0.0
        put "dugout" benchInner benchFront 0.0 0.0

        // The tunnel runs from the main stand's front to just behind the bench line, never onto the pitch.
        let tunnelEnd = benchFront - 2.0
        add "tunnel" 0.0 my 0.0 0.0 "clubPrimary" (1.0, max 0.3 ((tunnelEnd - my) / 8.0), 1.0)

        let gx, gy, gz = broadcastGantry main
        put "camera_gantry" gx gy gz 0.0

        if lighting = TowerLighting then
            // Masts must clear the highest roof with margin, or their beams land on the cladding instead of the pitch.
            let highest =
                stands
                |> List.map (fun st ->
                    if st.Roofed then
                        roofHeight st (roofFront st)
                    else
                        facadeHeight st)
                |> List.max

            let zScale = max 0.6 ((highest + 12.0) / towerHeight)

            // In the open corner between two stands, or just outside the wall of a closed one.
            let reach =
                match stands |> List.tryFind (fun st -> st.Kind = Corner) with
                | Some st -> radius + facadeLine design st + 7.0
                | None -> radius + 7.0

            let cx = pitchLength / 2.0 + Stadium.endRunoff - radius
            let cy = pitchWidth / 2.0 + Stadium.sideRunoff - radius
            let along = reach * Math.Sqrt 0.5

            for sx in [ -1.0; 1.0 ] do
                for sy in [ -1.0; 1.0 ] do
                    let yaw = toDegrees (Math.Atan2(-sy, -sx)) - 90.0
                    add "floodlight_tower" (sx * (cx + along)) (sy * (cy + along)) 0.0 yaw "none" (1.0, 1.0, zScale)

        for st in stands do
            if (st.Side = "west" || st.Side = "east") && (topTier st).TopHeight > 9.0 then
                let offset, z =
                    if st.Roofed then
                        // Hangs under the roof's front edge: behind the stand, the roof hides it from the whole ground.
                        let offset = roofFront st + scoreboardInset
                        offset, roofHeight st offset - scoreboardDrop - scoreboardTop
                    else
                        // Stands on the back wall.
                        backLine st - 0.4, facadeHeight st + scoreboardSill

                let side = if st.Side = "west" then -1.0 else 1.0
                put "scoreboard" (fst st.Start + side * offset) 0.0 z (yawTowardsPitch st)

        List.ofSeq out

    /// The stands and corners of a plan, without seats or fittings: cheap enough to draw on a page.
    let standsOf (plan: StadiumPlan) : Stand list =
        let section = Stadium.section plan.DesignSeed
        let radius = section.CornerRadius
        let hx = pitchLength / 2.0 + Stadium.endRunoff
        let hy = pitchWidth / 2.0 + Stadium.sideRunoff
        let phase side = (Stadium.works plan side).Phase

        let tiers runoff at =
            tiersOf runoff (Stadium.rowsAt section at)

        // Straight runs go counter-clockwise, so each stand's start meets the previous side's corner.
        let straight =
            [ "south", MainStand, LeftEnd, RightEnd, (1.0, 0.0), (0.0, -hy)
              "east", RightEnd, MainStand, OppositeStand, (0.0, 1.0), (hx, 0.0)
              "north", OppositeStand, RightEnd, LeftEnd, (-1.0, 0.0), (0.0, hy)
              "west", LeftEnd, OppositeStand, MainStand, (0.0, -1.0), (-hx, 0.0) ]
            |> List.map (fun (name, side, before, after, (dx, dy), (mx, my)) ->
                let half = Stadium.frontLength section plan side / 2.0

                let joins other =
                    plan.CornersClosed && phase other >= phase side

                let level a b =
                    let corner = Stadium.rowsAt section (Stadium.cornerPhase plan a b)
                    let own = Stadium.rowsAt section (phase side)

                    Seq.zip own corner
                    |> Seq.takeWhile (fun (mine, theirs) -> mine = theirs)
                    |> Seq.length

                { Side = name
                  Kind = Straight
                  Start = mx - dx * half, my - dy * half
                  End = mx + dx * half, my + dy * half
                  Centre = 0.0, 0.0
                  Radius = 0.0
                  A0 = 0.0
                  A1 = 0.0
                  // Every stand shares the runoff of the long sides, so sections match where stands meet.
                  Tiers = tiers Stadium.sideRunoff (phase side)
                  Roofed = (Stadium.works plan side).Roofed
                  Main = (side = MainStand)
                  Joined = joins before, joins after
                  Level = level side before, level side after })

        let corners =
            if not plan.CornersClosed then
                []
            else
                [ "corner_se", MainStand, RightEnd, 1.0, -1.0, -90.0
                  "corner_ne", RightEnd, OppositeStand, 1.0, 1.0, 0.0
                  "corner_nw", OppositeStand, LeftEnd, -1.0, 1.0, 90.0
                  "corner_sw", LeftEnd, MainStand, -1.0, -1.0, 180.0 ]
                |> List.map (fun (name, a, b, sx, sy, a0) ->
                    { Side = name
                      Kind = Corner
                      Start = 0.0, 0.0
                      End = 0.0, 0.0
                      Centre = sx * (hx - radius), sy * (hy - radius)
                      Radius = radius
                      A0 = a0
                      A1 = a0 + 90.0
                      Tiers = tiers Stadium.sideRunoff (Stadium.cornerPhase plan a b)
                      Roofed = (Stadium.works plan a).Roofed && (Stadium.works plan b).Roofed
                      Main = false
                      Joined = true, true
                      Level = 0, 0 })

        straight @ corners

    let generate (plan: StadiumPlan) : Layout =
        let design = StadiumDesign.ofSeed plan.DesignSeed
        let radius = (Stadium.section plan.DesignSeed).CornerRadius
        let stands = standsOf plan

        // Lamps on a roof's edge need a roof all round, high enough that they do not shine in a keeper's eyes.
        let lighting =
            if
                stands
                |> List.forall (fun st -> st.Roofed && roofHeight st (roofFront st) > 20.0)
            then
                RoofLighting
            else
                TowerLighting

        { Plan = plan
          Design = design
          // Counted as built: an estimate from the front line misses the seats corner rows gain further back.
          Capacity =
            stands
            |> List.sumBy (fun st -> st.Tiers |> List.sumBy (fun tier -> (seatPositions st tier).Length))
          Lighting = lighting
          Stands = stands
          Pieces = pieces design radius stands lighting }

    /// What the main stand's roof puts between the television camera and the near touchline: its front edge and, where
    /// a long truss carries it, the truss's crown.
    let sightObstacles (layout: Layout) : SightObstacle list =
        let main = layout.Stands |> List.find _.Main

        if not main.Roofed then
            []
        else
            let front = roofFront main
            let span = backLine main - front
            let line = abs (snd main.Start)

            let obstacle offset rise =
                { Out = float32 (line + offset)
                  Height = float32 (roofHeight main offset + rise) }

            [ obstacle front 1.0

              if StadiumDesign.roofOn layout.Design layout.Plan = Goalpost then
                  obstacle (front + 0.32 * span) (2.6 + 0.32 * span) ]
