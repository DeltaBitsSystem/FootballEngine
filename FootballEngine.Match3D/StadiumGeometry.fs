namespace FootballEngine.Client.Match3D

open System
open System.Numerics

/// What decides the home ground's look: the layout generator's inputs plus the club colours (linear RGB).
type StadiumIdentity =
    { Reputation: int
      LeagueLevel: int
      Seed: int
      Primary: Vector3
      Secondary: Vector3 }

module StadiumIdentity =
    let private srgbChannel (value: int) =
        let c = float32 value / 255.0f

        if c <= 0.04045f then
            c / 12.92f
        else
            MathF.Pow((c + 0.055f) / 1.055f, 2.4f)

    /// Colours arrive as 0xAARRGGBB; a zero alpha byte means the club has no authored kit colour.
    let linearOfPacked (packed: uint32) (fallback: Vector3) =
        if packed >>> 24 = 0u then
            fallback
        else
            Vector3(
                srgbChannel (int ((packed >>> 16) &&& 0xFFu)),
                srgbChannel (int ((packed >>> 8) &&& 0xFFu)),
                srgbChannel (int (packed &&& 0xFFu))
            )

    /// The look-dev renders use this red and white, so an unbranded ground matches the reference images.
    let defaultPrimary = linearOfPacked 0xFFE2353Bu Vector3.One
    let defaultSecondary = Vector3.One

    let create reputation leagueLevel seed primary secondary =
        { Reputation = reputation
          LeagueLevel = leagueLevel
          Seed = seed
          Primary = linearOfPacked primary defaultPrimary
          Secondary = linearOfPacked secondary defaultSecondary }

    let neutral = create 5000 1 0 0u 0u

/// A run of instances of one kit piece that share a level of detail; seats are grouped spatially so a whole
/// block switches together and the per-frame work is per block, not per seat.
/// Inside a seat cluster, instances are partitioned into four contiguous occupied crowd-variant runs followed by
/// empty seats, so the GPU never shades empty seats or mismatched variants.
type StadiumCluster =
    { Piece: int
      FirstInstance: int
      InstanceCount: int
      CrowdV0: int
      CrowdV1: int
      CrowdV2: int
      CrowdV3: int
      Centre: Vector3
      Radius: float32 }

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

type StadiumBuild =
    {
        Layout: StadiumLayout.Layout
        /// Stands, roofs, runoff and pitch in renderer space, transformed by the identity stadium root.
        Vertices: GpuVertex[]
        Indices: uint32[]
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

    let toRenderer (x: float) (y: float) (z: float) =
        Vector3(float32 x, float32 z, float32 -y)

    let private normalToRenderer (n: Vector3) = Vector3(n.X, n.Z, -n.Y)

    type private MeshOut(kit: StadiumKitData) =
        let vertices = ResizeArray<GpuVertex>()
        let indices = ResizeArray<uint32>()

        member _.Vertices = vertices
        member _.Indices = indices
        member _.Material(id: string) = kit.Materials[id]

        member _.Add(material: KitMaterial, position: Vector3, normal: Vector3, uv: Vector2) =
            vertices.Add(StadiumKit.vertex (uint32 SceneRoot.stadium) material Vector3.One position normal uv)
            uint32 (vertices.Count - 1)

        /// Tells the shader how many regular ribs the last quad's texture repeats per uv unit (StadiumScene.wgsl).
        member _.MarkRibs(perUnit: float32) =
            for at in vertices.Count - 4 .. vertices.Count - 1 do
                let vertex = vertices[at]

                vertices[at] <-
                    { vertex with
                        Joints = Vector4(perUnit, vertex.Joints.Y, vertex.Joints.Z, vertex.Joints.W) }

        member this.Quad(material, a: Vector3, b: Vector3, c: Vector3, d: Vector3, normal, uvs: Vector2[]) =
            let ia = this.Add(material, a, normal, uvs[0])
            let ib = this.Add(material, b, normal, uvs[1])
            let ic = this.Add(material, c, normal, uvs[2])
            let id = this.Add(material, d, normal, uvs[3])
            indices.AddRange [| ia; ib; ic; ia; ic; id |]

    let private frameStep = StadiumLayout.sectionStep

    /// Sweeps a stand section along the stand front. Vertices are shared along the run so curved corners shade
    /// smoothly; each profile segment keeps its own vertices so treads and risers keep crisp edges.
    let private extrude
        (out: MeshOut)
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

                    let normal =
                        normalToRenderer (Vector3(float32 (nx * nO), float32 (ny * nO), float32 nZ))

                    let uv (x: float) (y: float) (z: float) (along: float) =
                        if horizontal then
                            Vector2(float32 (x / 2.0), float32 (y / 2.0))
                        else
                            Vector2(float32 (along / 2.0), float32 (z / 2.0))

                    out.Add(material, toRenderer x0 y0 z0, normal, uv x0 y0 z0 along0) |> ignore
                    out.Add(material, toRenderer x1 y1 z1, normal, uv x1 y1 z1 along1) |> ignore

                for k in 0 .. frames.Length - 2 do
                    let a = first + uint32 (2 * k)
                    out.Indices.AddRange [| a; a + 1u; a + 3u; a; a + 3u; a + 2u |]

    /// Straight stands end in open sections; filling under every outward-going segment closes the solid profile.
    let private caps
        (out: MeshOut)
        (material: KitMaterial)
        (stand: StadiumLayout.Stand)
        (profile: (float * float)[])
        (bottom: float)
        =
        let frames = StadiumLayout.frontFrames stand frameStep
        let (ax, ay), _ = frames[0]
        let (bx, by), _ = frames[frames.Length - 1]
        let length = Math.Sqrt((bx - ax) ** 2.0 + (by - ay) ** 2.0)
        let dx, dy = (bx - ax) / length, (by - ay) / length

        for ((px, py), (nx, ny)), sign in [ frames[0], -1.0; frames[frames.Length - 1], 1.0 ] do
            let normal =
                normalToRenderer (Vector3(float32 (dx * sign), float32 (dy * sign), 0.0f))

            let point (o: float) (z: float) =
                toRenderer (px + nx * o) (py + ny * o) z

            let uv (o: float) (z: float) =
                Vector2(float32 (o / 2.0), float32 (z / 2.0))

            for i in 0 .. profile.Length - 2 do
                let o0, z0 = profile[i]
                let o1, z1 = profile[i + 1]

                if o1 - o0 > 1e-6 && min z0 z1 > bottom then
                    out.Quad(
                        material,
                        point o0 bottom,
                        point o1 bottom,
                        point o1 z1,
                        point o0 z0,
                        normal,
                        [| uv o0 bottom; uv o1 bottom; uv o1 z1; uv o0 z0 |]
                    )

    let private bandRail = 0.3
    let private bandRelief = 0.06
    let private mullionHalf = 0.06

    /// The wall closing the void between tiers. Glazing reads as dark curtain wall, not see-through glass, because
    /// there is no interior to reveal; sill, head and mullions keep it from being one mirror around the ground.
    let private betweenTiers
        (out: MeshOut)
        (stand: StadiumLayout.Stand)
        (glazed: bool)
        (back: float)
        (z0: float)
        (z1: float)
        =
        let steel = out.Material "painted_steel:charcoal"

        if not glazed || z1 - z0 <= 2.0 * bandRail then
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

            let uvs =
                [| Vector2(0.0f, 0.0f)
                   Vector2(0.0f, 1.0f)
                   Vector2(0.1f, 1.0f)
                   Vector2(0.1f, 0.0f) |]

            let wall =
                StadiumLayout.frontFrames stand frameStep
                |> Array.map (fun ((px, py), (nx, ny)) -> px + nx * face, py + ny * face)

            // Along the glazing's own chords: posts placed on the arc would sink behind the flat panes.
            let posts =
                [| for (ax, ay), (bx, by) in Array.pairwise wall do
                       let chord = Math.Sqrt((bx - ax) ** 2.0 + (by - ay) ** 2.0)
                       let tx, ty = (bx - ax) / chord, (by - ay) / chord
                       let bays = max 1 (int (Math.Round(chord / frameStep)))

                       for bay in 0 .. bays - 1 do
                           let along = chord * float bay / float bays
                           ax + tx * along, ay + ty * along, tx, ty |]

            for px, py, tx, ty in posts do
                let point side z =
                    toRenderer (px + tx * side) (py + ty * side) z

                out.Quad(
                    steel,
                    point -mullionHalf z0,
                    point -mullionHalf z1,
                    point mullionHalf z1,
                    point mullionHalf z0,
                    normalToRenderer (Vector3(float32 -ty, float32 tx, 0.0f)),
                    uvs
                )

    let private stands (out: MeshOut) (layout: StadiumLayout.Layout) =
        let concrete = out.Material "concrete"

        for stand in layout.Stands do
            let tiers = List.toArray stand.Tiers

            for ti in 0 .. tiers.Length - 1 do
                let tier = tiers[ti]
                let upper = ti > 0
                let profile = StadiumLayout.tierProfile tier upper
                extrude out concrete stand profile

                if stand.Kind = StadiumLayout.Straight then
                    caps out concrete stand profile (if upper then tier.BaseHeight - 1.4 else 0.0)

                if ti + 1 < tiers.Length then
                    // Closes the void between tiers; without it the sky shows through the middle of the stand.
                    let next = tiers[ti + 1]
                    let back = tier.BackOffset + 0.6
                    let z0 = tier.TopHeight + 1.1
                    let z1 = next.BaseHeight - 1.4

                    if z1 > z0 then
                        betweenTiers out stand next.VipBand back z0 z1

    /// The baked sheet tile holds sixteen ribs; stretched over this length they sit at the authored 0.2 m pitch.
    /// At one metre they are 6 cm apart; the shader fades them once a pixel can no longer separate two.
    let private roofRibTile = 3.2f
    let private ribsPerTile = 16.0f

    /// Purlins every five metres give a forty-metre sheet a scale; without them it reads as a paper plane.
    let private purlinSpacing = 5.0f
    let private purlinDepth = 0.28f
    let private purlinFlange = 0.16f

    /// The sheet has no thickness, so both free edges carry a beam: deep at the gutter, slim over the pitch.
    let private gutterDepth = 1.5f
    let private edgeBeamDepth = 0.7f

    let private roofs (out: MeshOut) (layout: StadiumLayout.Layout) =
        let sheet = out.Material "roof_sheet:white"
        let steel = out.Material "painted_steel:white"

        for stand in layout.Stands do
            let mutable along = 0.0f

            for quad in StadiumLayout.roofSheets stand do
                if quad.Length = 4 then
                    let corner index =
                        let x, y, z = quad[index]
                        Vector3(float32 x, float32 y, float32 z)

                    let a, b, c, d = corner 0, corner 1, corner 2, corner 3
                    let raw = Vector3.Cross(b - a, c - a)
                    // Sheets are lit from above; the shader flips the normal for the underside the broadcast sees.
                    let up = Vector3.Normalize(if raw.Z < 0.0f then -raw else raw)
                    let width, span = Vector3.Distance(a, b), Vector3.Distance(a, d)
                    let u0, u1 = along, along + width
                    along <- u1

                    let place (point: Vector3) =
                        toRenderer (float point.X) (float point.Y) (float point.Z)

                    // Ribs run down the fall of each bay, so a curved roof fans instead of keeping one world axis.
                    let uvs =
                        [| Vector2(u0, 0.0f); Vector2(u1, 0.0f); Vector2(u1, span); Vector2(u0, span) |]
                        |> Array.map (fun uv -> uv / roofRibTile)

                    out.Quad(sheet, place a, place b, place c, place d, normalToRenderer up, uvs)
                    out.MarkRibs ribsPerTile

                    let outward = Vector3.Normalize(a - d)

                    let strip (p0: Vector3) (p1: Vector3) (across: Vector3) (normal: Vector3) =
                        let size = across.Length()

                        out.Quad(
                            steel,
                            place p0,
                            place p1,
                            place (p1 + across),
                            place (p0 + across),
                            normalToRenderer normal,
                            [| Vector2(u0, 0.0f); Vector2(u1, 0.0f); Vector2(u1, size); Vector2(u0, size) |]
                        )

                    strip a b (Vector3(0.0f, 0.0f, -gutterDepth)) outward
                    strip d c (Vector3(0.0f, 0.0f, -edgeBeamDepth)) -outward

                    let bays = max 1 (int (MathF.Round(span / purlinSpacing)))

                    for bay in 1 .. bays - 1 do
                        let t = float32 bay / float32 bays
                        let p0, p1 = Vector3.Lerp(a, d, t), Vector3.Lerp(b, c, t)
                        let drop = Vector3(0.0f, 0.0f, -purlinDepth)
                        strip p0 p1 drop -outward
                        strip (p0 + drop) (p1 + drop) (outward * purlinFlange) -up

    /// Grass to just inside the stand fronts and a concrete apron beyond, so gaps between stands show ground.
    let private ground (out: MeshOut) (layout: StadiumLayout.Layout) =
        let points (offset: StadiumLayout.Stand -> float) =
            layout.Stands
            |> List.collect (fun stand ->
                let o = offset stand

                StadiumLayout.frontFrames stand frameStep
                |> Array.map (fun ((px, py), (nx, ny)) -> px + nx * o, py + ny * o)
                |> List.ofArray)

        let bounds (pts: (float * float) list) margin =
            (pts |> List.map (fst >> abs) |> List.max) + margin, (pts |> List.map (snd >> abs) |> List.max) + margin

        let fronts = points (fun stand -> (List.head stand.Tiers).FrontOffset)
        let backs = points (fun stand -> (List.last stand.Tiers).BackOffset + 0.6)
        let innerX, innerY = bounds fronts 1.0
        let outerX, outerY = bounds backs 8.0

        let halfLength, halfWidth =
            StadiumLayout.pitchLength / 2.0, StadiumLayout.pitchWidth / 2.0

        let up = Vector3.UnitY

        let rect
            material
            (x0: float)
            (y0: float)
            (x1: float)
            (y1: float)
            (uvScale: float)
            (surface: StadiumSurface option)
            =
            let corners = [| x0, y0; x1, y0; x1, y1; x0, y1 |]

            let first = uint32 out.Vertices.Count

            for x, y in corners do
                let index =
                    out.Add(material, toRenderer x y 0.0, up, Vector2(float32 (x / uvScale), float32 (y / uvScale)))

                match surface with
                | Some value ->
                    out.Vertices[int index] <-
                        { out.Vertices[int index] with
                            Surface = uint32 value
                            Color = Vector4.One }
                | None -> ()

            out.Indices.AddRange [| first; first + 1u; first + 2u; first; first + 2u; first + 3u |]

        let concrete = out.Material "concrete"
        // Turf materials ignore the kit material; the pitch shader paints stripes and markings from world position.
        rect concrete -halfLength -halfWidth halfLength halfWidth 1.0 (Some StadiumSurface.TurfLight)
        let runoff = Some StadiumSurface.TurfRunoff
        rect concrete -innerX -innerY innerX -halfWidth 1.0 runoff
        rect concrete -innerX halfWidth innerX innerY 1.0 runoff
        rect concrete -innerX -halfWidth -halfLength halfWidth 1.0 runoff
        rect concrete halfLength -halfWidth innerX halfWidth 1.0 runoff
        rect concrete -outerX -outerY outerX -innerY 2.0 None
        rect concrete -outerX innerY outerX outerY 2.0 None
        rect concrete -outerX -innerY -innerX innerY 2.0 None
        rect concrete innerX -innerY outerX innerY 2.0 None
        // Open grounds and high cameras see past the apron; turf to the far plane hides the sky's lower hemisphere.
        let horizon = 480.0
        rect concrete -horizon -horizon horizon -outerY 1.0 runoff
        rect concrete -horizon outerY horizon horizon 1.0 runoff
        rect concrete -horizon -outerY -outerX outerY 1.0 runoff
        rect concrete outerX -outerY horizon outerY 1.0 runoff

    let private luminance (colour: Vector3) =
        Vector3.Dot(colour, Vector3(0.2126f, 0.7152f, 0.0722f))

    let private paleLuminance = 0.7f
    /// Above this a light colour is a colour in its own right: a yellow club keeps yellow seats, cream still swaps.
    let private paleSaturation = 0.55f
    let private darkLuminance = 0.35f

    let private saturation (colour: Vector3) =
        let high = max colour.X (max colour.Y colour.Z)
        let low = min colour.X (min colour.Y colour.Z)
        if high > 0.0f then (high - low) / high else 0.0f

    /// A club in white does not sit its crowd on fifty thousand white seats: the mass takes the dark colour and the
    /// pale one becomes the accent. Anything less than a pale shirt over a dark second colour keeps the kit's order.
    let seatPalette (identity: StadiumIdentity) =
        if
            luminance identity.Primary > paleLuminance
            && saturation identity.Primary < paleSaturation
            && luminance identity.Secondary < darkLuminance
        then
            identity.Secondary, identity.Primary
        else
            identity.Primary, identity.Secondary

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
        let field, accent = seatPalette identity

        match layout.SeatColours with
        | StadiumLayout.Solid -> field
        | StadiumLayout.Tiered -> if tierIndex % 2 = 0 then field else accent
        | StadiumLayout.Blocks -> if row < 3 || row >= tier.Rows - 2 then accent else field

    /// Seat blocks of about 8 x 8 m and four rows: small enough that LOD follows the camera, large enough that
    /// the per-frame selection touches a thousand clusters rather than sixty thousand seats.
    // 12 m x 6-row spatial blocks stay under the 12 m locality radius while cutting cluster count and crowd draw calls.
    let private seatBlock = 12.0

    let private crowdHash (id: uint32) (salt: uint32) : float32 =
        let mutable h = (id ^^^ (salt * 2654435761u)) * 2246822519u
        h <- (h ^^^ (h >>> 15)) * 3266489917u
        h <- h ^^^ (h >>> 16)
        float32 (h &&& 0x00ffffffu) / 16777215.0f

    /// 0..3 for the four occupied spectator variants (84 % attendance), 4 for an empty seat.
    let private crowdBucket (ordinal: int) : int =
        let id = uint32 ordinal
        let occ = crowdHash id 1u

        if occ > 0.84f then
            4
        else
            let roll = crowdHash id 7u

            if roll <= 0.28f then 0
            elif roll <= 0.54f then 1
            elif roll <= 0.78f then 2
            else 3

    let private worldCentre (piece: KitPiece) (x: float32) (y: float32) (z: float32) (yaw: float32) (scale: Vector3) =
        let c = piece.BoundsCentre * scale
        let radians = yaw * MathF.PI / 180.0f
        let cos, sin = MathF.Cos radians, MathF.Sin radians
        Vector3(x + cos * c.X - sin * c.Y, z + c.Z, -(y + sin * c.X + cos * c.Y))

    let build (kit: StadiumKitData) (identity: StadiumIdentity) : Result<StadiumBuild, string> =
        let layout =
            StadiumLayout.generate identity.Reputation identity.LeagueLevel identity.Seed

        match StadiumKit.pieceIndex kit "seat" with
        | None -> Error "The stadium kit has no seat piece."
        | Some seatPiece ->
            let out = MeshOut(kit)
            stands out layout
            roofs out layout
            ground out layout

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
            // occupied spectators form four contiguous sub-ranges followed by empty seats.
            for _, group in seats |> Seq.groupBy fst do
                let rawMembers = group |> Seq.map snd |> Seq.toArray

                let buckets =
                    Array.init 5 (fun _ -> ResizeArray<int * float * float * float * float * Vector3>())

                for item in rawMembers do
                    let ordinal, _, _, _, _, _ = item
                    buckets[crowdBucket ordinal].Add item

                let members = Array.zeroCreate rawMembers.Length
                let mutable writeAt = 0

                for b = 0 to 4 do
                    let bucket = buckets[b]

                    for i = 0 to bucket.Count - 1 do
                        members[writeAt] <- bucket[i]
                        writeAt <- writeAt + 1

                let vectors = Array.zeroCreate<Vector4> (members.Length * instanceVectors)
                let mutable centreSum = Vector3.Zero
                let centres = Array.zeroCreate<Vector3> members.Length

                for i = 0 to members.Length - 1 do
                    let _, x, y, z, yaw, colour = members[i]
                    let baseIdx = i * instanceVectors
                    vectors[baseIdx] <- Vector4(float32 x, float32 y, float32 z, float32 yaw)
                    vectors[baseIdx + 1] <- Vector4(1.0f, 1.0f, 1.0f, 0.0f)
                    vectors[baseIdx + 2] <- Vector4(colour, 1.0f)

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
                          CrowdV0 = buckets[0].Count
                          CrowdV1 = buckets[1].Count
                          CrowdV2 = buckets[2].Count
                          CrowdV3 = buckets[3].Count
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
                            fst (seatPalette identity)
                        else
                            identity.Primary

                    perPiece[index]
                        .Add(
                            { Piece = index
                              FirstInstance = 0
                              InstanceCount = 1
                              CrowdV0 = 0
                              CrowdV1 = 0
                              CrowdV2 = 0
                              CrowdV3 = 0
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
                Ok
                    { Layout = layout
                      Vertices = out.Vertices.ToArray()
                      Indices = out.Indices.ToArray()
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

    /// Frustum planes (normal, offset) of a row-vector view-projection with WebGPU's [0, 1] clip depth.
    let frustumPlanes (viewProjection: Matrix4x4) : Vector4[] =
        let m = viewProjection
        let c1 = Vector4(m.M11, m.M21, m.M31, m.M41)
        let c2 = Vector4(m.M12, m.M22, m.M32, m.M42)
        let c3 = Vector4(m.M13, m.M23, m.M33, m.M43)
        let c4 = Vector4(m.M14, m.M24, m.M34, m.M44)

        [| normalizePlane (c4 + c1)
           normalizePlane (c4 - c1)
           normalizePlane (c4 + c2)
           normalizePlane (c4 - c2)
           normalizePlane c3
           normalizePlane (c4 - c3) |]

    let inline private planeOk (p: Vector4) (c: Vector3) (negR: float32) =
        p.X * c.X + p.Y * c.Y + p.Z * c.Z + p.W >= negR

    /// Zero-allocation frustum cull and LOD batching into caller-owned scratch buffers.
    /// Seat clusters also emit pre-partitioned crowd draws with zero discarded instances.
    let collectBatches
        (kit: StadiumKitData)
        (build: StadiumBuild)
        (seatPiece: int)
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
                let lod = lodFor pieces[cluster.Piece] distance

                if kitOut.Count > 0 then
                    let last = kitOut[kitOut.Count - 1]

                    if
                        last.Piece = cluster.Piece
                        && last.Lod = lod
                        && int (last.FirstInstance + last.InstanceCount) = cluster.FirstInstance
                    then
                        kitOut[kitOut.Count - 1] <-
                            { last with
                                InstanceCount = last.InstanceCount + uint32 cluster.InstanceCount }
                    else
                        kitOut.Add
                            { Piece = cluster.Piece
                              Lod = lod
                              FirstInstance = uint32 cluster.FirstInstance
                              InstanceCount = uint32 cluster.InstanceCount }
                else
                    kitOut.Add
                        { Piece = cluster.Piece
                          Lod = lod
                          FirstInstance = uint32 cluster.FirstInstance
                          InstanceCount = uint32 cluster.InstanceCount }

                if cluster.Piece = seatPiece then
                    let f0 = uint32 cluster.FirstInstance
                    let occupied = cluster.CrowdV0 + cluster.CrowdV1 + cluster.CrowdV2 + cluster.CrowdV3

                    if occupied > 0 then
                        if lod >= 2 then
                            // At LOD2 distance, all four silhouettes read alike; one draw over all occupied seats cuts draw calls 4x.
                            crowdOut.Add
                                { Variant = 0
                                  Lod = lod
                                  FirstInstance = f0
                                  InstanceCount = uint32 occupied }
                        else
                            if cluster.CrowdV0 > 0 then
                                crowdOut.Add
                                    { Variant = 0
                                      Lod = lod
                                      FirstInstance = f0
                                      InstanceCount = uint32 cluster.CrowdV0 }

                            let f1 = f0 + uint32 cluster.CrowdV0

                            if cluster.CrowdV1 > 0 then
                                crowdOut.Add
                                    { Variant = 1
                                      Lod = lod
                                      FirstInstance = f1
                                      InstanceCount = uint32 cluster.CrowdV1 }

                            let f2 = f1 + uint32 cluster.CrowdV1

                            if cluster.CrowdV2 > 0 then
                                crowdOut.Add
                                    { Variant = 2
                                      Lod = lod
                                      FirstInstance = f2
                                      InstanceCount = uint32 cluster.CrowdV2 }

                            let f3 = f2 + uint32 cluster.CrowdV2

                            if cluster.CrowdV3 > 0 then
                                crowdOut.Add
                                    { Variant = 3
                                      Lod = lod
                                      FirstInstance = f3
                                      InstanceCount = uint32 cluster.CrowdV3 }

    /// Clusters outside the view are skipped: the broadcast gantry sits above the main stand, whose nearest seats
    /// would otherwise be drawn at full detail behind the lens. Consecutive visible clusters of one piece at one
    /// level merge into a single instanced draw.
    let batches (kit: StadiumKitData) (build: StadiumBuild) (eye: Vector3) (viewProjection: Matrix4x4) : KitBatch[] =
        let kitOut = ResizeArray<KitBatch>()
        let crowdOut = ResizeArray<CrowdBatch>()
        collectBatches kit build -1 eye viewProjection kitOut crowdOut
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
