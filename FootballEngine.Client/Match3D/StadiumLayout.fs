namespace FootballEngine.Client.Match3D

open System
open System.Globalization
open System.Numerics

// Port of Tools/MatchViewer3D/StadiumKit/stadium_layout.py. Every float operation keeps the Python order of
// evaluation because the golden digests compare against Python output at sub-millimetre precision.
module StadiumLayout =

    let pitchLength = 105.0
    let pitchWidth = 68.0
    let seatPitch = 0.5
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
    // Spreader beam and posts between that case and the truss.
    let scoreboardHanger = 0.35
    let trussChordRadius = 0.18
    // Module origin ahead of the wall: its body front then stands 20 mm clear of the concrete.
    let fasciaProud = 0.04
    let scoreboardSill = 0.3
    let aisleEvery = 14
    let benchInner = 4.0
    let benchLength = 7.0
    let techZoneHalf = benchInner + benchLength + 2.0
    /// Perimeter LED cabinet width; matches CABINET_W in kit_pieces.py.
    let boardCabinet = 1.6
    /// Authored fascia module length; placements stretch it to the chord it covers.
    let ribbonLength = 10.0
    let roofClearance = 6.5
    let towerHeight = 42.0
    let trussSpacing = 10.0
    let cornerRadius = 14.0

    // Python's round(x, digits) rounds the exact binary value half-to-even. Math.Round scales by a power of ten
    // in floating point first, which can move a value across a tie, so the rounding is done on the exact fraction.
    let pyRound (x: float) (digits: int) : float =
        if Double.IsNaN x || Double.IsInfinity x then
            x
        else
            let bits = BitConverter.DoubleToInt64Bits x
            let negative = bits < 0L
            let biased = int ((bits >>> 52) &&& 0x7FFL)
            let fraction = bits &&& 0xFFFFFFFFFFFFFL

            let mantissa, exponent =
                if biased = 0 then
                    fraction, -1074
                else
                    (fraction ||| (1L <<< 52)), biased - 1075

            let scale = BigInteger.Pow(BigInteger 10, digits)

            let numerator, denominator =
                if exponent >= 0 then
                    BigInteger mantissa * BigInteger.Pow(BigInteger 2, exponent) * scale, BigInteger.One
                else
                    BigInteger mantissa * scale, BigInteger.Pow(BigInteger 2, -exponent)

            let quotient = BigInteger.Divide(numerator, denominator)
            let remainder = BigInteger.Remainder(numerator, denominator)
            let twice = remainder * BigInteger 2

            let rounded =
                if twice > denominator || (twice = denominator && not quotient.IsEven) then
                    quotient + BigInteger.One
                else
                    quotient

            let digitsText =
                rounded.ToString(CultureInfo.InvariantCulture).PadLeft(digits + 1, '0')

            let text =
                if digits = 0 then
                    digitsText
                else
                    digitsText.Insert(digitsText.Length - digits, ".")

            let value = Double.Parse(text, CultureInfo.InvariantCulture)
            if negative then -value else value

    // Python's math.radians/degrees multiply by these exact constants; using the same form keeps the last bit.
    let private toRadians (degrees: float) = degrees * (Math.PI / 180.0)
    let private toDegrees (radians: float) = radians * (180.0 / Math.PI)

    // SplitMix64 with explicit wrapping: Python masks every step to 64 bits, which uint64 arithmetic reproduces.
    type Rng(seed: uint64) =
        let mutable state = seed

        member _.NextU64() =
            state <- state + 0x9E3779B97F4A7C15UL
            let z1 = (state ^^^ (state >>> 30)) * 0xBF58476D1CE4E5B9UL
            let z2 = (z1 ^^^ (z1 >>> 27)) * 0x94D049BB133111EBUL
            z2 ^^^ (z2 >>> 31)

        member this.Unit() =
            float (this.NextU64() >>> 11) / float (1UL <<< 53)

        member this.Chance(p: float) = this.Unit() < p

    type StandKind =
        | Straight
        | Corner

    type Roof =
        | NoRoof
        | Truss20
        | Truss30
        | Truss40

    type Shape =
        | Bowl
        | Closed
        | Open

    type Lighting =
        | TowerLighting
        | RoofLighting

    type Facade =
        | Fins
        | Panels

    type SeatColours =
        | Solid
        | Tiered
        | Blocks

    type Tier =
        { Rows: int
          RowDepth: float
          Riser: float
          FrontOffset: float
          BaseHeight: float
          VipBand: bool }

        member t.BackOffset = t.FrontOffset + float t.Rows * t.RowDepth
        member t.TopHeight = t.BaseHeight + float t.Rows * t.Riser

    type Stand =
        { Side: string
          Kind: StandKind
          Start: float * float
          End: float * float
          Centre: float * float
          Radius: float
          A0: float
          A1: float
          Tiers: Tier list
          Roof: Roof
          Seated: bool
          Main: bool }

    type Piece =
        { Piece: string
          X: float
          Y: float
          Z: float
          Yaw: float
          Tint: string
          Scale: float * float * float }

    type Layout =
        { Schema: int
          Prestige: float
          Capacity: int
          Shape: Shape
          Lighting: Lighting
          Facade: Facade
          SeatColours: SeatColours
          Stands: Stand list
          Pieces: Piece list }

    // Golden digests and the renderer address these by their Python spelling, so the names are part of the contract.
    let kindName kind =
        match kind with
        | Straight -> "straight"
        | Corner -> "corner"

    let roofName roof =
        match roof with
        | NoRoof -> "none"
        | Truss20 -> "truss_20"
        | Truss30 -> "truss_30"
        | Truss40 -> "truss_40"

    // NoRoof has no span; callers check for a roof before asking, so 0.0 is never used as a real span.
    let roofSpan roof =
        match roof with
        | NoRoof -> 0.0
        | Truss20 -> 20.0
        | Truss30 -> 30.0
        | Truss40 -> 40.0

    let shapeName shape =
        match shape with
        | Bowl -> "bowl"
        | Closed -> "closed"
        | Open -> "open"

    let lightingName lighting =
        match lighting with
        | TowerLighting -> "towers"
        | RoofLighting -> "roof"

    let facadeName facade =
        match facade with
        | Fins -> "fins"
        | Panels -> "panels"

    let seatColoursName seatColours =
        match seatColours with
        | Solid -> "solid"
        | Tiered -> "tiered"
        | Blocks -> "blocks"

    let prestigeOf (reputation: int) (leagueLevel: int) =
        // The division adds a floor so a top-flight minnow still looks top-flight.
        let division =
            match leagueLevel with
            | 0 -> 0.18
            | 1 -> 0.07
            | _ -> 0.0

        max 0.0 (min 1.0 (float reputation / 9999.0 * 0.82 + division))

    let private tiersFor (p: float) (rng: Rng) (main: bool) (sideScale: float) : Tier list =
        let baseCount =
            if p < 0.3 then 1
            elif p < 0.68 then 2
            else 3

        let count =
            if main && p >= 0.22 then
                min 3 (baseCount + (if p < 0.68 then 1 else 0))
            else
                baseCount

        let tiers = ResizeArray<Tier>()
        let mutable front = 0.0
        let mutable height = 0.6

        for t in 0 .. count - 1 do
            // Lower bowls rake shallower for sightlines near the pitch; upper tiers steepen so the back still sees.
            let rake = toRadians (20.0 + 7.0 * float t + 3.0 * rng.Unit())

            let rows0 =
                Math.Round((8.0 + 30.0 * p) * sideScale * (if t = 0 then 1.0 else 0.85) + rng.Unit() * 3.0)
                |> int

            let rows = max 6 rows0
            let depth = 0.8

            // The stored (rounded) tier drives the next tier's position, so the stack matches the emitted geometry.
            let tier =
                { Rows = rows
                  RowDepth = depth
                  Riser = pyRound (depth * Math.Tan(rake)) 3
                  FrontOffset = pyRound front 3
                  BaseHeight = pyRound height 3
                  VipBand = t > 0 && p > 0.55 }

            tiers.Add tier
            // Upper tiers overhang the one below: it shelters it and puts fans closer to the pitch.
            let overhang =
                if t = count - 1 then
                    0.0
                else
                    min (float tier.Rows * depth * 0.45) (3.0 + 6.0 * p)

            front <- tier.BackOffset - overhang
            height <- tier.TopHeight + (if p > 0.55 then 4.2 else 3.2)

        List.ofSeq tiers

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

    let tierProfile (t: Tier) (upper: bool) : (float * float)[] =
        let fo = t.FrontOffset
        let h = t.BaseHeight
        let d = t.RowDepth
        let r = t.Riser
        let rows = t.Rows
        let pts = ResizeArray<float * float>()

        if upper then
            pts.Add((fo + float rows * d, h - 1.4))
            pts.Add((fo, h - 1.4))
        else
            pts.Add((fo, 0.0))

        pts.Add((fo, h + 0.25))

        for i in 0 .. rows - 1 do
            let z = h + float i * r
            pts.Add((fo + float i * d, z))
            pts.Add((fo + float (i + 1) * d, z))
            pts.Add((fo + float (i + 1) * d, z + r))

        pts.Add((fo + float rows * d + 0.6, h + float rows * r + 1.1))
        pts.Add((fo + float rows * d + 0.6, (if upper then h - 1.4 else 0.0)))

        pts |> Seq.map (fun (o, z) -> (pyRound o 4, pyRound z 4)) |> Array.ofSeq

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
        if not st.Seated || not (hasVomitories t) then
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

    // Each row holds as many seats as its own arc fits: spacing taken from the front line would fan out.
    let private cornerSeats (st: Stand) (t: Tier) =
        let cx, cy = st.Centre
        let count, wedge = cornerBlocks st t

        [| for row in 0 .. t.Rows - 1 do
               let o = t.FrontOffset + float row * t.RowDepth + 0.45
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
                               (pyRound (cx + Math.Cos(a) * r) 4,
                                pyRound (cy + Math.Sin(a) * r) 4,
                                pyRound z 4,
                                pyRound yaw 3,
                                row) |]

    let seatPositions (st: Stand) (t: Tier) : (float * float * float * float * int)[] =
        if not st.Seated then
            [||]
        elif st.Kind = Corner then
            cornerSeats st t
        else
            let fr = frontFrames st seatPitch

            [| for row in 0 .. t.Rows - 1 do
                   let o = t.FrontOffset + float row * t.RowDepth + 0.45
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

                           yield (pyRound (cx + nx * o) 4, pyRound (cy + ny * o) 4, pyRound z 4, pyRound yaw 3, row) |]

    let roofEdge (st: Stand) : ((float * float * float) * (float * float))[] =
        let top = List.last st.Tiers
        let back = top.FrontOffset + float top.Rows * top.RowDepth + 0.6
        let z = top.BaseHeight + float top.Rows * top.Riser + roofClearance

        frontFrames st trussSpacing
        |> Array.map (fun ((x, y), (nx, ny)) -> ((x + nx * back, y + ny * back, z), (-nx, -ny)))

    let roofSheets (st: Stand) : (float * float * float)[][] =
        match st.Roof with
        | NoRoof -> [||]
        | roof ->
            let span = roofSpan roof

            let ring ((rx, ry, rz), (ix, iy)) =
                [| (rx, ry, rz + 0.25)
                   (rx + ix * span, ry + iy * span, rz + 0.02 * span + 0.25) |]

            roofEdge st
            |> Array.pairwise
            |> Array.map (fun (r0, r1) ->
                let a = ring r0
                let b = ring r1

                [| for (x, y, z) in [| a.[0]; b.[0]; b.[1]; a.[1] |] -> (pyRound x 4, pyRound y 4, pyRound z 4) |])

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
                       (pyRound (pc.X + ex * Math.Cos(a) - ey * Math.Sin(a)) 4,
                        pyRound (pc.Y + ex * Math.Sin(a) + ey * Math.Cos(a)) 4,
                        pyRound (pc.Z + ez) 4) |]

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
            targets.[k] <- (pyRound gx 3, pyRound gy 3, 0.0))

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
                pyRound (min 20.0 (max 6.0 (toDegrees (Math.Atan(12.0 / max d 1.0))))) 3)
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

    // Main TV position on the halfway line, in front of the main stand at 14-22 m; the camera rides this gantry so
    // framing follows each stadium's real geometry.
    let broadcastGantry (main: Stand) (p: float) : float * float * float =
        let target = 14.0 + 8.0 * p
        let my = snd main.Start

        match
            main.Tiers
            |> List.tryFind (fun t -> t.BaseHeight <= target && target <= t.TopHeight)
        with
        | Some t -> (0.0, my - (t.FrontOffset - 1.5), target)
        | None ->
            let top = List.last main.Tiers

            if main.Roof <> NoRoof then
                // A low roofed stand hangs the gantry under the roof edge so the trusses stay behind the lens.
                let span = roofSpan main.Roof

                let o =
                    max ((List.head main.Tiers).FrontOffset + 1.0) (top.BackOffset + 0.6 - span + 2.0)

                (0.0, my - o, top.TopHeight + roofClearance - 4.5)
            else
                (0.0, my - top.BackOffset, top.TopHeight + 2.5)

    let private corner (name: string) (centre: float * float) (radius: float) (a0: float) (tiers: Tier list) : Stand =
        { Side = name
          Kind = Corner
          Start = (0.0, 0.0)
          End = (0.0, 0.0)
          Centre = centre
          Radius = radius
          A0 = a0
          A1 = a0 + 90.0
          Tiers = tiers
          Roof = NoRoof
          Seated = true
          Main = false }

    let private pieces
        (p: float)
        (stands: Stand list)
        (hx: float)
        (hy: float)
        (lighting: Lighting)
        (facade: Facade)
        : Piece list =
        let out = ResizeArray<Piece>()
        let unitScale = (1.0, 1.0, 1.0)

        let add piece x y z yaw tint (sx, sy, sz) =
            out.Add(
                { Piece = piece
                  X = pyRound x 3
                  Y = pyRound y 3
                  Z = pyRound z 3
                  Yaw = pyRound yaw 2
                  Tint = tint
                  Scale = (pyRound sx 4, pyRound sy 4, pyRound sz 4) }
            )

        let put piece x y z yaw = add piece x y z yaw "none" unitScale

        // The goal's net hangs behind its local -Y; yaw +90 sends it to +X, so each net points away from the pitch.
        for sx in [ -1.0; 1.0 ] do
            put "goal" (sx * pitchLength / 2.0) 0.0 0.0 (90.0 * sx)
            put "goal_net" (sx * pitchLength / 2.0) 0.0 0.0 (90.0 * sx)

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
                // Glass balustrades only in premium upper tiers; the lower tiers keep tubular rails.
                let rail = if ti > 0 && p > 0.55 then "railing_glass" else "railing"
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

                if ti > 0 && p > 0.5 then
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

            // Cantilever trusses every TRUSS spacing from the back of the top tier; lit roofs carry a lamp gantry.
            if st.Roof <> NoRoof then
                let span = roofSpan st.Roof
                let edge = roofEdge st

                for ((rx, ry, rz), (ix, iy)) in edge do
                    add
                        ("roof_" + roofName st.Roof)
                        rx
                        ry
                        rz
                        (toDegrees (Math.Atan2(iy, ix)) - 90.0)
                        "clubPrimary"
                        unitScale

                if lighting = RoofLighting then
                    let tip = span - 0.5

                    for (((rx, ry, rz), (ix, iy)), ((qx, qy, _), (jx, jy))) in Array.pairwise edge do
                        let ax, ay = rx + ix * tip, ry + iy * tip
                        let dx, dy = qx + jx * tip - ax, qy + jy * tip - ay

                        // Measured on the bar's own line: a corner's roof edge is far shorter than its root, and a
                        // roof reaching past the arc's centre has no edge left to carry one.
                        if dx * iy - dy * ix > 0.0 then
                            add
                                "roof_light_bar"
                                ax
                                ay
                                (rz + 0.02 * span - 0.6)
                                (toDegrees (Math.Atan2(dy, dx)))
                                "none"
                                (Double.Hypot(dx, dy) / 10.0, 1.0, 1.0)

            // Exterior skin: 10 m facade modules stacked in 5 m levels behind the top tier, facing outwards.
            let top = List.last st.Tiers
            let back = top.FrontOffset + float top.Rows * top.RowDepth + 1.4
            let height = top.BaseHeight + float top.Rows * top.Riser + 1.0
            let fr10 = frontFrames st 10.0

            // Modules are measured on the facade line, not the front: around a bowl corner the facade runs a
            // longer chord than the front, and modules sized on the front would leave gaps.
            for (((px, py), (pnx, pny)), ((qx, qy), (qnx, qny))) in Array.pairwise fr10 do
                let ax, ay = px + pnx * back, py + pny * back
                let bx, by = qx + qnx * back, qy + qny * back
                let len = Double.Hypot(bx - ax, by - ay)
                let ox, oy = (by - ay) / len, -(bx - ax) / len

                for level in 0 .. max 1 (int (height / 5.0)) - 1 do
                    add
                        ("facade_" + facadeName facade)
                        bx
                        by
                        (float level * 5.0)
                        (toDegrees (Math.Atan2(oy, ox)) - 90.0)
                        "none"
                        (len / 10.0, 1.0, 1.0)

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

        let gx, gy, gz = broadcastGantry main p
        put "camera_gantry" gx gy gz 0.0

        if lighting = TowerLighting then
            // Masts must clear the highest roof with margin, or their beams land on the cladding instead of the pitch.
            let highest =
                stands
                |> List.map (fun st ->
                    (List.last st.Tiers).TopHeight
                    + (if st.Roof <> NoRoof then roofClearance + 6.0 else 2.0))
                |> List.max

            let zScale = max 1.0 ((highest + 10.0) / towerHeight)

            for sx in [ -1.0; 1.0 ] do
                for sy in [ -1.0; 1.0 ] do
                    let yaw = toDegrees (Math.Atan2(-sy, -sx)) - 90.0
                    add "floodlight_tower" (sx * (hx + 8.0)) (sy * (hy + 8.0)) 0.0 yaw "none" (1.0, 1.0, zScale)

        if p >= 0.4 then
            let ends = stands |> List.filter (fun s -> s.Side = "west" || s.Side = "east")
            let count = if p < 0.7 then 1 else 2

            for st in List.truncate count ends do
                let yaw = yawTowardsPitch st
                let top = List.last st.Tiers

                let offset, z =
                    if st.Roof = NoRoof then
                        // Stands on the back wall.
                        top.BackOffset + 0.2, top.TopHeight + 1.1 + scoreboardSill
                    else
                        // Hangs from the truss tips: behind the stand, the roof hides it from the whole ground.
                        let span = roofSpan st.Roof
                        // The chord falls towards the root, so it is taken where the spreader beam crosses it.
                        let along = span - 0.6 - 0.61
                        let root, tip = 1.0 + 0.1 * span, 0.6 + 0.02 * span
                        let chord = -(root + (tip - root) * along / span) - trussChordRadius

                        top.BackOffset + 0.6 - span + 0.6,
                        top.TopHeight + roofClearance + chord - scoreboardHanger - scoreboardTop

                let x = fst st.Start + (if st.Side = "west" then -1.0 else 1.0) * offset
                put "scoreboard" x 0.0 z yaw

        List.ofSeq out

    let generate (reputation: int) (leagueLevel: int) (seed: int) : Layout =
        // The seed mix is a fixed contract: changing it reshuffles every stadium the game has ever generated.
        let rng = Rng(uint64 seed * 0x9E37UL + 0x51A7UL)
        let p = prestigeOf reputation leagueLevel
        let sideRunoff = 6.5 + 2.5 * rng.Unit()
        let endRunoff = 8.0 + 3.0 * rng.Unit()
        let hx = pitchLength / 2.0 + endRunoff
        let hy = pitchWidth / 2.0 + sideRunoff

        let shape =
            if p >= 0.7 then Bowl
            elif p >= 0.4 then Closed
            else Open

        let mutable lighting = if p >= 0.6 then RoofLighting else TowerLighting
        let facade = if p >= 0.6 then Fins else Panels

        // The draw happens only above the low-league floor: the rng sequence after it is part of the golden contract.
        let seatColours =
            if p < 0.3 then
                Solid
            else
                match int (rng.Unit() * 3.0) with
                | 0 -> Solid
                | 1 -> Tiered
                | _ -> Blocks

        // South is the main stand (cameras, dugouts, tunnel); the TV camera looks at the north stand.
        let sides =
            [ ("south", (-hx + 4.0, -hy), (hx - 4.0, -hy), true, 1.0)
              ("north", (hx - 4.0, hy), (-hx + 4.0, hy), false, 1.0)
              ("west", (-hx, hy - 6.0), (-hx, -hy + 6.0), false, 0.8)
              ("east", (hx, -hy + 6.0), (hx, hy - 6.0), false, 0.8) ]

        // A bowl is one continuous structure: every side shares the tier section so the corners close cleanly.
        let bowlTiers = if shape = Bowl then tiersFor p rng false 1.0 else []
        let stands = ResizeArray<Stand>()

        for (name, a0, b0, main, scale) in sides do
            let a, b =
                if shape = Bowl then
                    if name = "south" || name = "north" then
                        let sx = hx - cornerRadius
                        let ax = if name = "south" then -sx else sx
                        let bx = if name = "south" then sx else -sx
                        (ax, snd a0), (bx, snd b0)
                    else
                        let sy = hy - cornerRadius
                        let ay = if name = "west" then sy else -sy
                        let by = if name = "west" then -sy else sy
                        (fst a0, ay), (fst b0, by)
                elif shape = Open && (name = "west" || name = "east") then
                    // Open grounds: shorter end stands with gaps at the corners.
                    (fst a0, snd a0 * 0.75), (fst b0, snd b0 * 0.75)
                else
                    a0, b0

            let tiers =
                if shape = Bowl then
                    bowlTiers
                else
                    tiersFor p rng main scale
            // Standing terraces are only a low-league feature, and never on the main side.
            let seated = not (p < 0.3 && not main && rng.Chance(0.45))

            stands.Add(
                { Side = name
                  Kind = Straight
                  Start = a
                  End = b
                  Centre = (0.0, 0.0)
                  Radius = 0.0
                  A0 = 0.0
                  A1 = 0.0
                  Tiers = tiers
                  Roof = NoRoof
                  Seated = seated
                  Main = main }
            )

        let bowlCorners =
            [ ("corner_se", 1.0, -1.0, -90.0)
              ("corner_ne", 1.0, 1.0, 0.0)
              ("corner_nw", -1.0, 1.0, 90.0)
              ("corner_sw", -1.0, -1.0, 180.0) ]

        if shape = Bowl then
            for (name, cx, cy, a0) in bowlCorners do
                stands.Add(corner name (cx * (hx - cornerRadius), cy * (hy - cornerRadius)) cornerRadius a0 bowlTiers)
        elif shape = Closed then
            // Closed grounds infill two diagonal corners with a single low tier; the seed picks the pair.
            let pair =
                if rng.Chance(0.5) then
                    [ ("corner_ne", 1.0, 1.0, 0.0); ("corner_sw", -1.0, -1.0, 180.0) ]
                else
                    [ ("corner_se", 1.0, -1.0, -90.0); ("corner_nw", -1.0, 1.0, 90.0) ]

            for (name, cx, cy, a0) in pair do
                let tiers = tiersFor (min p 0.29) rng false 0.7
                stands.Add(corner name (cx * (hx - 6.0), cy * (hy - 6.0)) 6.0 a0 tiers)

        for i in 0 .. stands.Count - 1 do
            let st = stands.[i]

            let roof =
                if p < 0.2 then
                    if st.Main then Truss20 else NoRoof
                elif p < 0.45 then
                    if st.Main || st.Side = "north" then Truss20
                    elif rng.Chance(0.5) then Truss20
                    else NoRoof
                else
                    let depth = (List.last st.Tiers).BackOffset - (List.head st.Tiers).FrontOffset

                    if depth > 32.0 then Truss40
                    elif depth > 22.0 then Truss30
                    else Truss20

            stands.[i] <- { st with Roof = roof }

        // Deep roofs reach almost to the touchline: no corner mast can light past them, so such grounds light from
        // the roof edge. Towers remain for open grounds with short roofs.
        if stands |> Seq.exists (fun st -> st.Roof = Truss30 || st.Roof = Truss40) then
            lighting <- RoofLighting

        let mutable capacity = 0

        for st in stands do
            if st.Seated then
                // Counted as built: an estimate from the front line misses the seats corner rows gain further back.
                for t in st.Tiers do
                    capacity <- capacity + (seatPositions st t).Length
            else
                let runLength = length st

                for t in st.Tiers do
                    // Two-metre aisles per AISLE_EVERY seats; a standing terrace holds ~1.8 people per seat footprint.
                    let perRow = int (runLength / seatPitch) * aisleEvery / (aisleEvery + 2)
                    capacity <- capacity + int (float (perRow * t.Rows) * 1.8)

        let stands = List.ofSeq stands

        { Schema = 1
          Prestige = pyRound p 4
          Capacity = capacity
          Shape = shape
          Lighting = lighting
          Facade = facade
          SeatColours = seatColours
          Stands = stands
          Pieces = pieces p stands hx hy lighting facade }
