namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open FootballEngine.Domain

/// A run of instances of one kit piece that share a level of detail; seats are grouped spatially so a whole
/// block switches together and the per-frame work is per block, not per seat.
/// Inside a seat cluster, instances are partitioned into one contiguous run per spectator of `crowd.bin` followed by
/// the empty seats, so the GPU never shades empty seats or mismatched variants.
type StadiumCluster =
    {
        Piece: int
        FirstInstance: int
        InstanceCount: int
        /// Seats taken by each spectator of `crowd.bin`, in its order; empty for a piece that seats nobody.
        Crowd: int[]
        Centre: Vector3
        Radius: float32
    }

[<Struct>]
type KitBatch =
    { Piece: int
      Lod: int
      FirstInstance: uint32
      InstanceCount: uint32 }

[<Struct>]
type CrowdBatch =
    { Variant: int
      Lod: int
      FirstInstance: uint32
      InstanceCount: uint32 }

/// How the seats and the people in them pick their levels in one picture.
type StandView =
    {
        SeatPiece: int
        Seats: StandLevels
        People: StandLevels
        /// Pixels a metre covers one metre away.
        PixelsPerMetre: float32
    }

type StadiumBuild =
    {
        Layout: StadiumLayout.Layout
        /// Stands, roofs, runoff and pitch in renderer space, transformed by the identity stadium root.
        Vertices: GpuVertex[]
        /// First the turf, from `Solid` on everything built, and from `Leaves` on the crowns of the town's trees. Each has
        /// a pipeline of its own.
        Indices: uint32[]
        Solid: int
        Leaves: int
        /// First vertex of the town around the ground, which the shadow maps do not have to cover.
        Scenery: int
        /// Three vec4 per instance in layout space: (x, y, z, yaw degrees), (sx, sy, sz, board run metres), (r, g, b, board panel metres).
        Instances: Vector4[]
        /// Ordered by piece, then by instance, so merged clusters stay contiguous in the instance buffer.
        Clusters: StadiumCluster[]
        /// First instance and count of every kit piece, indexed like `StadiumKitData.Pieces`.
        PieceInstances: struct (int * int)[]
        SeatCount: int
    }

module StadiumGeometry =
    let instanceVectors = 3

    /// The largest generated ground (a 9999-reputation bowl) places about 114k seats and 2k pieces; the buffer is
    /// sized once so a stadium change never reallocates the scene bind group.
    let instanceCapacity = 131072

    let private point (x: float) (y: float) (z: float) =
        Vector3(float32 x, float32 y, float32 z)

    let private frameStep = StadiumLayout.sectionStep

    /// Sweeps a stand section along the stand front. Vertices are shared along the run so curved corners shade
    /// smoothly; each profile segment keeps its own vertices so treads and risers keep crisp edges.
    let private extrude
        (out: StadiumMesh)
        (material: KitMaterial)
        (stand: StadiumLayout.Stand)
        (profile: (float * float)[])
        =
        let frames = StadiumLayout.frontFrames stand frameStep

        for i in 0 .. profile.Length - 2 do
            let o0, z0 = profile[i]
            let o1, z1 = profile[i + 1]
            let dO, dZ = o1 - o0, z1 - z0
            let length = Math.Sqrt(dO * dO + dZ * dZ)

            if length > 1e-6 then
                // The profile runs clockwise in (outward, up), so (-dz, do) points out of the solid section.
                let nO, nZ = -dZ / length, dO / length
                // Mostly horizontal faces take plan UVs; walls run their U along the stand so corners have no seam.
                let horizontal = abs nZ > 0.7
                let metres = float (StadiumMesh.MetresOf material)
                let first = uint32 out.Vertices.Count
                let mutable along0 = 0.0
                let mutable along1 = 0.0
                let mutable previous: (float * float * float * float) option = None

                for (px, py), (nx, ny) in frames do
                    let x0, y0 = px + nx * o0, py + ny * o0
                    let x1, y1 = px + nx * o1, py + ny * o1

                    match previous with
                    | Some(qx0, qy0, qx1, qy1) ->
                        along0 <- along0 + Math.Sqrt((x0 - qx0) ** 2.0 + (y0 - qy0) ** 2.0)
                        along1 <- along1 + Math.Sqrt((x1 - qx1) ** 2.0 + (y1 - qy1) ** 2.0)
                    | None -> ()

                    previous <- Some(x0, y0, x1, y1)

                    let normal = (Vector3(float32 (nx * nO), float32 (ny * nO), float32 nZ))

                    let uv (x: float) (y: float) (z: float) (along: float) =
                        if horizontal then
                            Vector2(float32 (x / metres), float32 (y / metres))
                        else
                            Vector2(float32 (along / metres), float32 (z / metres))

                    out.Add(material, point x0 y0 z0, normal, uv x0 y0 z0 along0) |> ignore
                    out.Add(material, point x1 y1 z1, normal, uv x1 y1 z1 along1) |> ignore

                for k in 0 .. frames.Length - 2 do
                    let a = first + uint32 (2 * k)
                    out.Indices.AddRange [| a; a + 1u; a + 3u; a; a + 3u; a + 2u |]

    /// Straight stands end in open sections; filling under every outward-going segment closes the solid profile.
    let private caps
        (out: StadiumMesh)
        (material: KitMaterial)
        (stand: StadiumLayout.Stand)
        (profile: (float * float)[])
        (bottom: float -> float)
        =
        let frames = StadiumLayout.frontFrames stand frameStep
        let (ax, ay), _ = frames[0]
        let (bx, by), _ = frames[frames.Length - 1]
        let length = Math.Sqrt((bx - ax) ** 2.0 + (by - ay) ** 2.0)
        let dx, dy = (bx - ax) / length, (by - ay) / length

        for ((px, py), (nx, ny)), sign in [ frames[0], -1.0; frames[frames.Length - 1], 1.0 ] do
            let normal = (Vector3(float32 (dx * sign), float32 (dy * sign), 0.0f))

            let point (o: float) (z: float) = point (px + nx * o) (py + ny * o) z

            for i in 0 .. profile.Length - 2 do
                let o0, z0 = profile[i]
                let o1, z1 = profile[i + 1]

                if o1 - o0 > 1e-6 && min z0 z1 > max (bottom o0) (bottom o1) then
                    out.Quad(material, point o0 (bottom o0), point o1 (bottom o1), point o1 z1, point o0 z0, normal)

    let private bandRail = 0.3
    let private bandRelief = 0.06
    let private mullionHalf = 0.06

    /// Rhythm of a plain wall between tiers, in wall frames: a pier at the first of each four, then two frames open to
    /// the concourse and two closed, with another pier between.
    let private wallRhythm = 4
    let private pierHalf = 0.28
    let private pierRelief = 0.3
    // An opening is narrower than the gap between its piers, and lower than the ceiling.
    let private jamb = 0.3
    let private lintel = 0.45
    // Warm and far dimmer than a floodlight: by day a dark doorway, at night a lit corridor.
    let private corridorLight = Vector3(0.0021f, 0.0015f, 0.0009f)
    // Under this height there is no room for an opening above the heads of the last row.
    let private lowestConcourse = 1.6

    /// Points along a wall at an offset behind the front line, with the wall's direction there, on its own chords:
    /// posts placed on the arc would sink behind the flat panes.
    let private along (stand: StadiumLayout.Stand) (offset: float) (step: float) =
        [| for (ax, ay), (bx, by) in
               StadiumLayout.frontFrames stand frameStep
               |> Array.map (fun ((px, py), (nx, ny)) -> px + nx * offset, py + ny * offset)
               |> Array.pairwise do
               let chord = Math.Sqrt((bx - ax) ** 2.0 + (by - ay) ** 2.0)
               let tx, ty = (bx - ax) / chord, (by - ay) / chord
               let count = max 1 (int (Math.Round(chord / step)))

               for k in 0 .. count - 1 do
                   let at = chord * float k / float count
                   struct (ax + tx * at, ay + ty * at, tx, ty, chord / float count) |]

    /// The back of a stand without boxes: concrete piers with openings to the concourse between every second pair.
    let private concourseWall (out: StadiumMesh) (stand: StadiumLayout.Stand) (back: float) (z0: float) (z1: float) =
        extrude out (out.Material "painted_steel:charcoal") stand [| back, z0; back, z1 |]

        if z1 - z0 >= lowestConcourse then
            let concrete = out.Material "concrete"
            let corridor = out.Painted("lamp_lens", corridorLight)

            along stand back frameStep
            |> Array.iteri (fun index (struct (px, py, tx, ty, gap)) ->
                // Towards the pitch.
                let nx, ny = -ty, tx

                let point side into z =
                    point (px + tx * side + nx * into) (py + ty * side + ny * into) z

                let ahead = Vector3(float32 nx, float32 ny, 0.0f)
                let beside = Vector3(float32 tx, float32 ty, 0.0f)

                let face material outward a b c d = out.Face(material, a, b, c, d, outward)

                let place = index % wallRhythm

                if place % 2 = 0 then
                    let l, r, o = -pierHalf, pierHalf, pierRelief
                    face concrete ahead (point l o z0) (point r o z0) (point r o z1) (point l o z1)
                    face concrete -beside (point l 0.0 z0) (point l o z0) (point l o z1) (point l 0.0 z1)
                    face concrete beside (point r o z0) (point r 0.0 z0) (point r 0.0 z1) (point r o z1)

                if place < 2 then
                    let a = if place = 0 then pierHalf + jamb else 0.0
                    let b = if place = 1 then gap - pierHalf - jamb else gap
                    let proud, head = 0.03, z1 - lintel
                    face corridor ahead (point a proud z0) (point b proud z0) (point b proud head) (point a proud head))

    /// The wall closing the void between tiers. Glazing reads as dark curtain wall, not see-through glass, because
    /// there is no interior to reveal; sill, head and mullions keep it from being one mirror around the ground.
    let private betweenTiers
        (out: StadiumMesh)
        (stand: StadiumLayout.Stand)
        (glazed: bool)
        (back: float)
        (z0: float)
        (z1: float)
        =
        let steel = out.Material "painted_steel:charcoal"

        if not glazed then
            concourseWall out stand back z0 z1
        elif z1 - z0 <= 2.0 * bandRail then
            extrude out steel stand [| back, z0; back, z1 |]
        else
            let glass =
                match out.Material "curtain_glass" with
                // An overhang hides the sky from this wall, so it cannot carry the facade's mirror reflection.
                | Flat(colour, roughness, metallic, opacity, tinted, wind) ->
                    Flat(colour, max roughness 0.32f, metallic, opacity, tinted, wind)
                | other -> other

            let front = back - bandRelief
            let sill, head = z0 + bandRail, z1 - bandRail
            extrude out steel stand [| front, z0; front, sill; back, sill |]
            extrude out glass stand [| back, sill; back, head |]
            extrude out steel stand [| back, head; front, head; front, z1 |]
            // Proud of the rails as well, so no two faces are coplanar.
            let face = front - 0.02

            for struct (px, py, tx, ty, _) in along stand face frameStep do
                let point side z =
                    point (px + tx * side) (py + ty * side) z

                out.Quad(
                    steel,
                    point -mullionHalf z0,
                    point -mullionHalf z1,
                    point mullionHalf z1,
                    point mullionHalf z0,
                    (Vector3(float32 -ty, float32 tx, 0.0f))
                )

    let private stands (out: StadiumMesh) (layout: StadiumLayout.Layout) =
        let concrete = out.Material "concrete"
        // Boxes behind glass come with a glazed building; elsewhere the wall between tiers is plain.
        let glazedBoxes = layout.Design.Belly > 0.0

        for stand in layout.Stands do
            let tiers = List.toArray stand.Tiers

            for ti in 0 .. tiers.Length - 1 do
                let tier = tiers[ti]
                let upper = ti > 0
                let profile = StadiumLayout.tierProfile tier upper
                extrude out concrete stand profile

                if stand.Kind = StadiumLayout.Straight then
                    caps out concrete stand profile (fun offset -> if upper then tier.Soffit offset else 0.0)

                if ti + 1 < tiers.Length then
                    // Closes the void between tiers; without it the sky shows through the middle of the stand.
                    let next = tiers[ti + 1]
                    let back = tier.BackOffset + 0.6
                    let z0 = tier.TopHeight + 1.1
                    let z1 = next.Soffit back

                    if z1 > z0 then
                        betweenTiers out stand glazedBoxes back z0 z1

    /// Moulding batches and years of sun leave neighbours slightly different; one exact value over a whole stand
    /// reads as a pasted texture. The ceiling keeps white plastic below paper white, so sunlit shells keep their form.
    let seatToneRange = struct (0.76f, 0.90f)

    let private seatTone (ordinal: int) =
        // A multiplicative hash of consecutive integers alone draws diagonal stripes along the rows.
        let first = uint32 ordinal * 2654435761u
        let second = (first ^^^ (first >>> 15)) * 2246822519u
        let mixed = (second ^^^ (second >>> 13)) % 1024u
        let struct (low, high) = seatToneRange
        low + (high - low) * float32 mixed / 1023.0f

    let private seatColour
        (layout: StadiumLayout.Layout)
        (identity: StadiumIdentity)
        (tierIndex: int)
        (tier: StadiumLayout.Tier)
        (row: int)
        =
        let field, accent = StadiumIdentity.seatPalette identity

        match layout.Design.SeatColours with
        | Solid -> field
        | Tiered -> if tierIndex % 2 = 0 then field else accent
        | Blocks -> if row < 3 || row >= tier.Rows - 2 then accent else field

    /// Seat blocks of about 8 x 8 m and four rows: small enough that LOD follows the camera, large enough that
    /// the per-frame selection touches a thousand clusters rather than sixty thousand seats.
    // 12 m x 6-row spatial blocks stay under the 12 m locality radius while cutting cluster count and crowd draw calls.
    let private seatBlock = 12.0

    let private crowdHash (id: uint32) (salt: uint32) : float32 =
        let mutable h = (id ^^^ (salt * 2654435761u)) * 2246822519u
        h <- (h ^^^ (h >>> 15)) * 3266489917u
        h <- h ^^^ (h >>> 16)
        float32 (h &&& 0x00ffffffu) / 16777215.0f

    /// How often each spectator of `crowd.bin` takes a seat (percent), in its order: the eight seated ones first, then
    /// the four on their feet. The rest of the seats stay empty.
    let private crowdShares = [| 12; 10; 10; 9; 8; 9; 8; 6; 4; 3; 3; 2 |]

    let crowdPeople = crowdShares.Length

    /// The first spectator of `crowd.bin` who is standing.
    let firstStanding = 8

    /// Share of spectators who have gone grey: a crowd is older than the squad it takes after.
    let private greyShare = 0.16f

    /// The spectator in a seat, or `crowdPeople` for an empty one.
    let private crowdBucket (ordinal: int) : int =
        let roll = crowdHash (uint32 ordinal) 1u * 100.0f

        let rec find person below =
            if person = crowdPeople then
                person
            elif roll < float32 (below + crowdShares[person]) then
                person
            else
                find (person + 1) (below + crowdShares[person])

        find 0 0

    /// Skin tone and hair colour of whoever sits there, taken from one of the country's own people.
    let private spectator (locals: struct (int * HairColour)[]) (ordinal: int) =
        let id = uint32 ordinal

        let struct (skin, hair) =
            locals[int (crowdHash id 11u * float32 (locals.Length - 1))]

        struct (skin, (if crowdHash id 12u < greyShare then Grey else hair))

    /// Six bits a channel, square-root coded, above four bits of hair colour: whole numbers a float32 holds exactly.
    /// The club's own colour goes with the spectator because the seat under him may be in the accent.
    let private packedPerson (club: Vector3) (hair: HairColour) =
        let channel value =
            int (MathF.Round(MathF.Sqrt(Math.Clamp(value, 0.0f, 1.0f)) * 63.0f))

        AthleteDress.hairColourStep hair
        + 16 * (channel club.X + 64 * channel club.Y + 4096 * channel club.Z)

    let private worldCentre (piece: KitPiece) (x: float32) (y: float32) (z: float32) (yaw: float32) (scale: Vector3) =
        let c = piece.BoundsCentre * scale
        let radians = yaw * MathF.PI / 180.0f
        let cos, sin = MathF.Cos radians, MathF.Sin radians
        Vector3(x + cos * c.X - sin * c.Y, z + c.Z, -(y + sin * c.X + cos * c.Y))

    let build (kit: StadiumKitData) (identity: StadiumIdentity) : Result<StadiumBuild, string> =
        let layout = StadiumLayout.generate identity.Plan

        match StadiumKit.pieceIndex kit "seat" with
        | None -> Error "The stadium kit has no seat piece."
        | Some seatPiece ->
            let out = StadiumMesh(kit)
            stands out layout
            StadiumStructure.raise out layout identity
            let scenery = StadiumSite.lay out layout

            let perPiece =
                Array.init kit.Pieces.Length (fun _ -> ResizeArray<StadiumCluster * Vector4[]>())

            let seats =
                [| for si, stand in List.indexed layout.Stands do
                       for ti, tier in List.indexed stand.Tiers do
                           for x, y, z, yaw, row in StadiumLayout.seatPositions stand tier do
                               let key =
                                   si, ti, int (Math.Floor(x / seatBlock)), int (Math.Floor(y / seatBlock)), row / 6

                               yield key, (x, y, z, yaw, seatColour layout identity ti tier row) |]
                |> Array.mapi (fun ordinal (key, (x, y, z, yaw, colour)) ->
                    key, (ordinal, x, y, z, yaw, colour * seatTone ordinal))

            let seatKit = kit.Pieces[seatPiece]

            // Stable grouping keeps the generator's seat order inside a block, partitioned by crowd variant so
            // occupied seats form one contiguous sub-range per spectator, followed by the empty seats.
            for _, group in seats |> Seq.groupBy fst do
                let rawMembers = group |> Seq.map snd |> Seq.toArray

                let buckets =
                    Array.init (crowdPeople + 1) (fun _ -> ResizeArray<int * float * float * float * float * Vector3>())

                for item in rawMembers do
                    let ordinal, _, _, _, _, _ = item
                    buckets[crowdBucket ordinal].Add item

                let members = Array.zeroCreate rawMembers.Length
                let mutable writeAt = 0

                for b = 0 to crowdPeople do
                    let bucket = buckets[b]

                    for i = 0 to bucket.Count - 1 do
                        members[writeAt] <- bucket[i]
                        writeAt <- writeAt + 1

                let vectors = Array.zeroCreate<Vector4> (members.Length * instanceVectors)
                let mutable centreSum = Vector3.Zero
                let centres = Array.zeroCreate<Vector3> members.Length

                for i = 0 to members.Length - 1 do
                    let ordinal, x, y, z, yaw, colour = members[i]
                    let baseIdx = i * instanceVectors
                    vectors[baseIdx] <- Vector4(float32 x, float32 y, float32 z, float32 yaw)
                    // A seat has no board run, so its fourth components say who sits in it: skin tone and hair colour.
                    let struct (skin, hair) = spectator identity.Locals ordinal
                    vectors[baseIdx + 1] <- Vector4(1.0f, 1.0f, 1.0f, float32 skin)
                    vectors[baseIdx + 2] <- Vector4(colour, float32 (packedPerson identity.Primary hair))

                    let c =
                        worldCentre seatKit (float32 x) (float32 y) (float32 z) (float32 yaw) Vector3.One

                    centres[i] <- c
                    centreSum <- centreSum + c

                let centre = centreSum / float32 members.Length
                let mutable maxDist = 0.0f

                for i = 0 to centres.Length - 1 do
                    let d = Vector3.Distance(centres[i], centre)

                    if d > maxDist then
                        maxDist <- d

                let radius = maxDist + seatKit.BoundsRadius

                perPiece[seatPiece]
                    .Add(
                        { Piece = seatPiece
                          FirstInstance = 0
                          InstanceCount = members.Length
                          Crowd = Array.init crowdPeople (fun person -> buckets[person].Count)
                          Centre = centre
                          Radius = radius },
                        vectors
                    )

            // Board pieces carry the metres along their LED run and that run's panel length; the rest carry zeros.
            let boardRun =
                let placedPieces = List.toArray layout.Pieces

                let screens =
                    placedPieces
                    |> Array.indexed
                    |> Array.choose (fun (at, placed) ->
                        StadiumKit.pieceIndex kit placed.Piece
                        |> Option.bind (fun index -> kit.Pieces[index].Screen)
                        |> Option.filter (fun screen -> screen.Z < float32 BoardChannel.Scoreboard)
                        |> Option.map (fun screen ->
                            let sx, _, _ = placed.Scale
                            let length = float32 sx * screen.X
                            let angle = float32 placed.Yaw * MathF.PI / 180.0f
                            let origin = Vector3(float32 placed.X, float32 placed.Y, float32 placed.Z)
                            // Pieces face +Y, so their +X end is on the left of anyone looking at the screen.
                            let left = origin + Vector3(MathF.Cos angle, MathF.Sin angle, 0.0f) * length

                            at,
                            BoardConfig.creativeLength screen.Y,
                            { Left = left
                              Right = origin
                              Length = length }))

                let along = Array.zeroCreate<Vector2> placedPieces.Length

                Array.iter2
                    (fun (at, creative, _) (run: BoardPlacement) ->
                        along[at] <- Vector2(run.Start, BoardRuns.panelLength run.RunLength creative))
                    screens
                    (BoardRuns.place (screens |> Array.map (fun (_, _, segment) -> segment)))

                along

            for at, placed in List.indexed layout.Pieces do
                // Layout pieces the kit does not author (none today) are skipped, as the look-dev assembler does.
                match StadiumKit.pieceIndex kit placed.Piece with
                | None -> ()
                | Some index ->
                    let sx, sy, sz = placed.Scale
                    let scale = Vector3(float32 sx, float32 sy, float32 sz)
                    let piece = kit.Pieces[index]

                    let centre =
                        worldCentre
                            piece
                            (float32 placed.X)
                            (float32 placed.Y)
                            (float32 placed.Z)
                            (float32 placed.Yaw)
                            scale

                    let scaledRadius =
                        piece.BoundsRadius * MathF.Max(scale.X, MathF.Max(scale.Y, scale.Z))

                    // A corner flag flies the club's strong colour, as its seats do: a white club's flag in white would
                    // vanish against its white post and the stand behind it.
                    let tint =
                        if placed.Piece = "corner_flag" then
                            fst (StadiumIdentity.seatPalette identity)
                        else
                            identity.Primary

                    perPiece[index]
                        .Add(
                            { Piece = index
                              FirstInstance = 0
                              InstanceCount = 1
                              Crowd = Array.empty
                              Centre = centre
                              Radius = scaledRadius },
                            [| Vector4(float32 placed.X, float32 placed.Y, float32 placed.Z, float32 placed.Yaw)
                               Vector4(scale, boardRun[at].X)
                               Vector4(tint, boardRun[at].Y) |]
                        )

            let instances = ResizeArray<Vector4>()
            let clusters = ResizeArray<StadiumCluster>()
            let ranges = Array.zeroCreate<struct (int * int)> kit.Pieces.Length

            for index in 0 .. kit.Pieces.Length - 1 do
                let first = instances.Count / instanceVectors

                for cluster, vectors in perPiece[index] do
                    clusters.Add
                        { cluster with
                            FirstInstance = instances.Count / instanceVectors }

                    instances.AddRange vectors

                ranges[index] <- struct (first, instances.Count / instanceVectors - first)

            if instances.Count / instanceVectors > instanceCapacity then
                Error
                    $"The stadium places {instances.Count / instanceVectors} kit instances; the viewer holds {instanceCapacity}."
            else
                let vertices = out.Vertices.ToArray()

                // Three runs: the turf, the solid scene and the leaves.
                let runs =
                    out.Indices.ToArray()
                    |> Array.chunkBySize 3
                    |> Array.groupBy (fun triangle ->
                        match enum<StadiumSurface> (int vertices[int triangle[0]].Surface) with
                        | StadiumSurface.TurfLight
                        | StadiumSurface.TurfRunoff -> 0
                        | StadiumSurface.Foliage -> 2
                        | _ -> 1)
                    |> Array.map (fun (run, triangles) -> run, Array.concat triangles)
                    |> Map.ofArray

                let run index =
                    runs |> Map.tryFind index |> Option.defaultValue [||]

                Ok
                    { Layout = layout
                      Vertices = vertices
                      Indices = Array.concat [| run 0; run 1; run 2 |]
                      Solid = (run 0).Length
                      Leaves = (run 0).Length + (run 1).Length
                      Scenery = scenery
                      Instances = instances.ToArray()
                      Clusters = clusters.ToArray()
                      PieceInstances = ranges
                      SeatCount = seats.Length }

    /// The kit rule: the highest level whose `fromDistance` does not exceed the distance to the bounds.
    let lodFor (piece: KitPiece) (distance: float32) =
        let mutable lod = 0

        for index in 1 .. piece.Lods.Length - 1 do
            if piece.Lods[index].FromDistance <= distance then
                lod <- index

        lod

    let private normalizePlane (plane: Vector4) =
        let inv = 1.0f / Vector3(plane.X, plane.Y, plane.Z).Length()
        Vector4(plane.X * inv, plane.Y * inv, plane.Z * inv, plane.W * inv)

    let inline private planeOk (p: Vector4) (c: Vector3) (negR: float32) =
        p.X * c.X + p.Y * c.Y + p.Z * c.Z + p.W >= negR

    let private addKit (out: ResizeArray<KitBatch>) piece lod first count =
        if count > 0 then
            let mutable merged = false

            if out.Count > 0 then
                let last = out[out.Count - 1]

                if
                    last.Piece = piece
                    && last.Lod = lod
                    && int (last.FirstInstance + last.InstanceCount) = first
                then
                    out[out.Count - 1] <-
                        { last with
                            InstanceCount = last.InstanceCount + uint32 count }

                    merged <- true

            if not merged then
                out.Add
                    { Piece = piece
                      Lod = lod
                      FirstInstance = uint32 first
                      InstanceCount = uint32 count }

    /// The people of a block, and the seats: those under somebody more coarsely than the empty ones, which come last.
    let private addStand
        (stands: StandView)
        (cluster: StadiumCluster)
        distance
        (kitOut: ResizeArray<KitBatch>)
        (crowdOut: ResizeArray<CrowdBatch>)
        =
        let scale = stands.PixelsPerMetre / MathF.Max(distance, 0.1f)
        let lod = StandDetail.level stands.People scale

        let add variant first count =
            if count > 0 then
                crowdOut.Add
                    { Variant = variant
                      Lod = lod
                      FirstInstance = uint32 first
                      InstanceCount = uint32 count }

        let mutable seated = 0
        let mutable standing = 0

        for person = 0 to crowdPeople - 1 do
            if person < firstStanding then
                seated <- seated + cluster.Crowd[person]
            else
                standing <- standing + cluster.Crowd[person]

        if StandDetail.isSilhouette stands.People lod then
            add 0 cluster.FirstInstance seated
            add firstStanding (cluster.FirstInstance + seated) standing
        else
            let mutable first = cluster.FirstInstance

            for person = 0 to crowdPeople - 1 do
                add person first cluster.Crowd[person]
                first <- first + cluster.Crowd[person]

        let taken = seated + standing

        addKit kitOut cluster.Piece (StandDetail.levelUnderPerson stands.Seats scale) cluster.FirstInstance taken

        addKit
            kitOut
            cluster.Piece
            (StandDetail.level stands.Seats scale)
            (cluster.FirstInstance + taken)
            (cluster.InstanceCount - taken)

    /// Zero-allocation frustum cull and LOD batching into caller-owned scratch buffers.
    /// Seat clusters also emit pre-partitioned crowd draws with zero discarded instances.
    let collectBatches
        (kit: StadiumKitData)
        (build: StadiumBuild)
        (stands: StandView voption)
        (eye: Vector3)
        (viewProjection: Matrix4x4)
        (kitOut: ResizeArray<KitBatch>)
        (crowdOut: ResizeArray<CrowdBatch>)
        =
        kitOut.Clear()
        crowdOut.Clear()

        let m = viewProjection
        let c1 = Vector4(m.M11, m.M21, m.M31, m.M41)
        let c2 = Vector4(m.M12, m.M22, m.M32, m.M42)
        let c3 = Vector4(m.M13, m.M23, m.M33, m.M43)
        let c4 = Vector4(m.M14, m.M24, m.M34, m.M44)
        let p0 = normalizePlane (c4 + c1)
        let p1 = normalizePlane (c4 - c1)
        let p2 = normalizePlane (c4 + c2)
        let p3 = normalizePlane (c4 - c2)
        let p4 = normalizePlane c3
        let p5 = normalizePlane (c4 - c3)

        let clusters = build.Clusters
        let pieces = kit.Pieces

        for i = 0 to clusters.Length - 1 do
            let cluster = clusters[i]
            let c = cluster.Centre
            let negR = -cluster.Radius

            if
                planeOk p0 c negR
                && planeOk p1 c negR
                && planeOk p2 c negR
                && planeOk p3 c negR
                && planeOk p4 c negR
                && planeOk p5 c negR
            then
                let distance = MathF.Max(0.0f, Vector3.Distance(eye, c) - cluster.Radius)

                match stands with
                | ValueSome stands when stands.SeatPiece = cluster.Piece ->
                    addStand stands cluster distance kitOut crowdOut
                | _ ->
                    addKit
                        kitOut
                        cluster.Piece
                        (lodFor pieces[cluster.Piece] distance)
                        cluster.FirstInstance
                        cluster.InstanceCount

    /// Clusters outside the view are skipped: the broadcast gantry sits above the main stand, whose nearest seats
    /// would otherwise be drawn at full detail behind the lens. Consecutive visible clusters of one piece at one
    /// level merge into a single instanced draw.
    let batches (kit: StadiumKitData) (build: StadiumBuild) (eye: Vector3) (viewProjection: Matrix4x4) : KitBatch[] =
        let kitOut = ResizeArray<KitBatch>()
        let crowdOut = ResizeArray<CrowdBatch>()
        collectBatches kit build ValueNone eye viewProjection kitOut crowdOut
        kitOut.ToArray()

    /// The static shadow cache renders once, so every instance uses one coarse level: shadows of a 0.8 m seat need
    /// no back-rest detail, and a fixed level keeps the cached map independent of where the camera started.
    let shadowBatches (kit: StadiumKitData) (build: StadiumBuild) (seatPiece: int) : KitBatch[] =
        build.PieceInstances
        |> Array.mapi (fun piece (struct (first, count)) ->
            let levels = kit.Pieces[piece].Lods.Length
            let wanted = if piece = seatPiece then 2 else 1

            { Piece = piece
              Lod = min wanted (levels - 1)
              FirstInstance = uint32 first
              InstanceCount = uint32 count })
        |> Array.filter (fun batch -> batch.InstanceCount > 0u)

/// The ground a match is about to show, built off the render thread while the viewer loads its other assets.
/// Generation took over a second after the GPU was ready, so the first frame waited for it.
module StadiumPrefetch =
    let private gate = obj ()

    let mutable private pending: (StadiumIdentity * System.Threading.Tasks.Task<Result<StadiumBuild, string>>) option =
        None

    /// Starts building the ground; asking again for the same ground reuses the work. Only the latest ground is kept,
    /// so a career of different stadiums never accumulates geometry.
    let request (assetDirectory: string) (identity: StadiumIdentity) =
        lock gate (fun () ->
            match pending with
            | Some(wanted, _) when wanted = identity -> ()
            | _ ->
                let build =
                    System.Threading.Tasks.Task.Run(fun () ->
                        StadiumKit.load (System.IO.Path.Combine(assetDirectory, "StadiumKit"))
                        |> Result.bind (fun (kit, _) -> StadiumGeometry.build kit identity))

                pending <- Some(identity, build))

    let tryGet (identity: StadiumIdentity) =
        lock gate (fun () ->
            match pending with
            | Some(wanted, build) when wanted = identity -> Some build
            | _ -> None)
