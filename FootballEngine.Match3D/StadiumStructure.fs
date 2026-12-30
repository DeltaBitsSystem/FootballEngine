namespace FootballEngine.Client.Match3D

open FootballEngine.Domain
open System
open System.Numerics

/// Everything that holds the seating up, covers it and closes it: frames, galleries, roof and facade. All of it hangs
/// on the stand's structural axes, so a column, its raker, its roof frame and the facade's bay line up.
module StadiumStructure =

    type private Finishes =
        { Concrete: KitMaterial
          Steel: KitMaterial
          Club: KitMaterial
          Masonry: KitMaterial
          Trim: KitMaterial
          Plinth: KitMaterial
          Dark: KitMaterial
          Galvanized: KitMaterial
          Glass: KitMaterial
          Cladding: KitMaterial
          Sheet: KitMaterial
          Rooflight: KitMaterial
          Fabric: KitMaterial }

    type private Axis = (float * float) * (float * float)

    type private Raised =
        {
            Mesh: StadiumMesh
            Design: StadiumDesign
            Finishes: Finishes
            Stand: StadiumLayout.Stand
            Roof: RoofSystem
            Axes: Axis[]
            Back: float
            Face: float
            /// Height of the last row's parapet, which is the top of an unroofed stand.
            Top: float
            /// Where the facade meets the roof's edge, or the parapet of an open stand.
            Eave: float
        }

    /// Rows of a storey: the ground floor takes turnstiles and lorries, the galleries only people.
    let private groundStorey = 5.0
    let private storey = 4.2
    let private slabDepth = 0.35
    /// Head room under a raking slab before a gallery floor is worth having.
    let private headRoom = 2.5
    let private eaveOverhang = 1.0

    let private at (((px, py), (nx, ny)): Axis) (offset: float) (z: float) =
        Vector3(float32 (px + nx * offset), float32 (py + ny * offset), float32 z)

    let private outward ((_, (nx, ny)): Axis) = Vector3(float32 nx, float32 ny, 0.0f)
    let private tangent ((_, (nx, ny)): Axis) = Vector3(float32 -ny, float32 nx, 0.0f)
    let private up = Vector3.UnitZ
    let private vertical (metres: float) = Vector3(0.0f, 0.0f, float32 metres)

    let private finishes (out: StadiumMesh) (design: StadiumDesign) (identity: StadiumIdentity) =
        let strong = fst (StadiumIdentity.seatPalette identity)

        // The concrete texture under the tint averages about half, which these values allow for.
        let masonry =
            match design.Masonry with
            | RedBrick -> Vector3(0.50f, 0.17f, 0.10f)
            | BuffBrick -> Vector3(0.80f, 0.57f, 0.34f)
            | UmberBrick -> Vector3(0.27f, 0.15f, 0.10f)
            | Render -> Vector3(1.25f, 1.20f, 1.08f)

        let steel =
            match design.Steel with
            | WhiteSteel -> out.Material "painted_steel:white"
            | DarkSteel -> out.Material "painted_steel:charcoal"
            | ClubSteel -> out.Painted("painted_steel:white", strong)

        { Concrete = out.Material "concrete"
          Steel = steel
          Club = out.Painted("painted_steel:white", strong)
          Masonry = out.Painted("concrete", masonry)
          Trim = out.Painted("concrete", Vector3(1.3f, 1.27f, 1.18f))
          Plinth = out.Painted("concrete", Vector3(0.42f, 0.42f, 0.44f))
          Dark = out.Material "painted_steel:charcoal"
          Galvanized = out.Material "galvanized"
          Glass = out.Material "curtain_glass"
          Cladding = out.Painted("roof_sheet:white", strong)
          // Weathered sheet: a clean white one burns out in the sun and hides its own joints.
          Sheet = out.Painted("roof_sheet:white", Vector3(0.56f, 0.57f, 0.58f))
          Rooflight = out.Painted("flag_post", Vector3(0.42f, 0.50f, 0.54f))
          Fabric = out.Painted("flag_post", Vector3(0.62f, 0.62f, 0.60f)) }

    let private bays (r: Raised) = Array.pairwise r.Axes |> Array.indexed

    /// Corner stands share their first and last axis with the straights, which already carry the frame there.
    let private ownAxes (r: Raised) =
        r.Axes
        |> Array.indexed
        |> Array.filter (fun (i, _) -> r.Stand.Kind = StadiumLayout.Straight || (i > 0 && i < r.Axes.Length - 1))

    let private storeys (r: Raised) =
        groundStorey
        |> Seq.unfold (fun z -> if z < r.Eave - headRoom then Some(z, z + storey) else None)
        |> Seq.toArray

    /// Ends of a straight stand that no equally tall neighbour continues: index, axis and the way they face.
    let private freeEnds (r: Raised) =
        [ if not (fst r.Stand.Joined) then
              0, r.Axes[0], -1.0f
          if not (snd r.Stand.Joined) then
              r.Axes.Length - 1, Array.last r.Axes, 1.0f ]

    // ---- frame ------------------------------------------------------------------------------------------

    /// Offset where a gallery floor may start: behind the lower tier, and where a raking slab leaves head room.
    let private galleryStart (stand: StadiumLayout.Stand) (z: float) =
        stand.Tiers
        |> List.mapi (fun i tier ->
            if i = 0 then
                tier.BackOffset + 0.6
            else
                let clear =
                    tier.FrontOffset
                    + (z + headRoom + 1.0 - tier.BaseHeight) * tier.RowDepth / tier.Riser

                if clear <= tier.FrontOffset then
                    0.0
                else
                    min clear (tier.BackOffset + 0.6))
        |> List.max

    let private frame (r: Raised) =
        let mesh, concrete = r.Mesh, r.Finishes.Concrete
        let exposed = r.Design.Envelope = OpenFrame || r.Design.Envelope = Arcade

        for _, axis in ownAxes r do
            // Facade columns run to the roof, where they hold the cantilever down.
            mesh.Beam(concrete, at axis (r.Face - 0.35) 0.0, at axis (r.Face - 0.35) r.Eave, 0.6f, 0.6f)

            if r.Stand.Roofed then
                let from = if exposed then 0.0 else r.Top - 1.2
                let head = StadiumLayout.roofHeight r.Stand r.Back - 0.3
                mesh.Beam(r.Finishes.Steel, at axis (r.Back + 0.35) from, at axis (r.Back + 0.35) head, 0.5f, 0.5f)

            for below, tier in List.pairwise r.Stand.Tiers do
                // The raker carries the cantilevered front rows back over the column behind the tier below.
                let front = tier.FrontOffset + StadiumLayout.edgeBeam
                let support = below.BackOffset + 1.2

                mesh.Member(
                    concrete,
                    at axis front (tier.Soffit front),
                    at axis support (tier.Soffit support),
                    0.45f,
                    0.35f,
                    1.2f,
                    up,
                    true
                )

                if exposed then
                    mesh.Beam(concrete, at axis support 0.0, at axis support (tier.Soffit support), 0.6f, 0.6f)

                    mesh.Member(
                        concrete,
                        at axis support (tier.Soffit support),
                        at axis (tier.BackOffset + 0.6) (tier.Soffit(tier.BackOffset + 0.6)),
                        0.45f,
                        1.2f,
                        0.8f,
                        up,
                        true
                    )

        if exposed then
            for z in storeys r do
                let start = galleryStart r.Stand z

                if start < r.Face - 1.5 then
                    for _, (a, b) in bays r do
                        let lip = r.Face - 0.05
                        let floor = z - slabDepth
                        let n = outward a + outward b
                        mesh.Face(concrete, at a start z, at b start z, at b lip z, at a lip z, up, 2.0f)

                        mesh.Face(
                            concrete,
                            at a start floor,
                            at b start floor,
                            at b lip floor,
                            at a lip floor,
                            -up,
                            2.0f
                        )

                        mesh.Face(concrete, at a lip floor, at b lip floor, at b lip z, at a lip z, n, 2.0f)

    // ---- facades ----------------------------------------------------------------------------------------

    /// One facade bay in its own plane: `across` runs 0 to 1 between the axes and `out` is metres beyond the face.
    type private Bay =
        { A: Vector3
          B: Vector3
          Normal: Vector3
          Width: float32 }

        member b.At(across: float32, z: float, out: float) =
            Vector3.Lerp(b.A, b.B, across) + b.Normal * float32 out + vertical z

    let private bayAt (offset: float) (a: Axis, b: Axis) =
        let pa, pb = at a offset 0.0, at b offset 0.0

        { A = pa
          B = pb
          Normal = Vector3.Normalize(outward a + outward b)
          Width = Vector3.Distance(pa, pb) }

    let private wall (mesh: StadiumMesh) material (bay: Bay) u0 u1 z0 z1 out =
        if z1 > z0 && u1 > u0 then
            mesh.Face(
                material,
                bay.At(u0, z0, out),
                bay.At(u1, z0, out),
                bay.At(u1, z1, out),
                bay.At(u0, z1, out),
                bay.Normal,
                2.0f
            )

    /// A block standing proud of the bay's plane: front, two cheeks, top and underside.
    let private block (mesh: StadiumMesh) material (bay: Bay) (u0: float32) (u1: float32) z0 z1 inner outer =
        if z1 > z0 then
            let p u z o = bay.At(u, z, o)
            let side = Vector3.Normalize(bay.B - bay.A)
            wall mesh material bay u0 u1 z0 z1 outer
            mesh.Face(material, p u0 z0 inner, p u0 z0 outer, p u0 z1 outer, p u0 z1 inner, -side, 2.0f)
            mesh.Face(material, p u1 z0 inner, p u1 z0 outer, p u1 z1 outer, p u1 z1 inner, side, 2.0f)
            mesh.Face(material, p u0 z1 inner, p u1 z1 inner, p u1 z1 outer, p u0 z1 outer, up, 2.0f)
            mesh.Face(material, p u0 z0 inner, p u1 z0 inner, p u1 z0 outer, p u0 z0 outer, -up, 2.0f)

    /// A wall with a rectangular opening set back into it, so windows and gates have a reveal.
    let private pierced
        mesh
        material
        infill
        (bay: Bay)
        u0
        u1
        z0
        z1
        (holeU0: float32)
        (holeU1: float32)
        holeZ0
        holeZ1
        depth
        =
        wall mesh material bay u0 holeU0 z0 z1 0.0
        wall mesh material bay holeU1 u1 z0 z1 0.0
        wall mesh material bay holeU0 holeU1 z0 holeZ0 0.0
        wall mesh material bay holeU0 holeU1 holeZ1 z1 0.0
        wall mesh infill bay holeU0 holeU1 holeZ0 holeZ1 -depth
        let p u z o = bay.At(u, z, o)
        let side = Vector3.Normalize(bay.B - bay.A)

        mesh.Face(
            material,
            p holeU0 holeZ0 -depth,
            p holeU0 holeZ0 0.0,
            p holeU0 holeZ1 0.0,
            p holeU0 holeZ1 -depth,
            side,
            2.0f
        )

        mesh.Face(
            material,
            p holeU1 holeZ0 -depth,
            p holeU1 holeZ0 0.0,
            p holeU1 holeZ1 0.0,
            p holeU1 holeZ1 -depth,
            -side,
            2.0f
        )

        mesh.Face(
            material,
            p holeU0 holeZ1 -depth,
            p holeU1 holeZ1 -depth,
            p holeU1 holeZ1 0.0,
            p holeU0 holeZ1 0.0,
            -up,
            2.0f
        )

        mesh.Face(
            material,
            p holeU0 holeZ0 -depth,
            p holeU1 holeZ0 -depth,
            p holeU1 holeZ0 0.0,
            p holeU0 holeZ0 0.0,
            up,
            2.0f
        )

    /// Every third bay lets people in, so no seat is far from a gate; the rest carry shops, stores and offices.
    let private isGate index = index % 3 = 1

    /// Gate leaves in club colour between dark posts, under a canopy that marks the way in from across the plaza.
    let private gate (r: Raised) (bay: Bay) height out =
        let mesh = r.Mesh
        let leaves = 4

        for leaf in 0 .. leaves - 1 do
            let u0 = 0.1f + 0.8f * float32 leaf / float32 leaves
            let u1 = 0.1f + 0.8f * float32 (leaf + 1) / float32 leaves
            block mesh r.Finishes.Club bay (u0 + 0.01f) (u1 - 0.01f) 0.05 (height - 0.9) (out - 0.12) (out - 0.02)
            block mesh r.Finishes.Dark bay (u1 - 0.01f) (u1 + 0.01f) 0.0 height (out - 0.12) (out + 0.06)

        wall mesh r.Finishes.Glass bay 0.1f 0.9f (height - 0.9) height (out - 0.08)
        block mesh r.Finishes.Steel bay 0.04f 0.96f height (height + 0.28) out (out + 2.4)

    let private masonryGround (r: Raised) index (bay: Bay) top =
        let mesh, masonry = r.Mesh, r.Finishes.Masonry
        let height = min 3.9 (top - 0.6)

        if isGate index then
            pierced mesh masonry r.Finishes.Dark bay 0.0f 1.0f 0.0 top 0.1f 0.9f 0.0 height 0.6
            gate r bay height -0.3
        else
            pierced mesh masonry r.Finishes.Glass bay 0.0f 1.0f 0.0 top 0.22f 0.78f 1.5 (min 3.7 (top - 0.6)) 0.3
            block mesh r.Finishes.Trim bay 0.2f 0.8f 1.35 1.5 0.0 0.12
            block mesh r.Finishes.Plinth bay 0.0f 1.0f 0.0 0.8 0.0 0.08

    let private openFrame (r: Raised) =
        let mesh, f = r.Mesh, r.Finishes
        let levels = storeys r

        for index, axes in bays r do
            let bay = bayAt r.Face axes

            if isGate index then
                gate r bay 3.6 -0.3
                wall mesh f.Dark bay 0.0f 1.0f 3.88 (groundStorey - slabDepth) -0.35
            else
                wall mesh f.Masonry bay 0.0f 1.0f 0.0 (groundStorey - slabDepth) -0.35
                wall mesh f.Glass bay 0.15f 0.85f 2.6 3.7 -0.33
                block mesh f.Plinth bay 0.0f 1.0f 0.0 0.6 -0.35 -0.2

            for level, z in Array.indexed levels do
                // Bands alternate so the storeys can be counted from the street.
                let band = if level % 2 = 0 then f.Club else f.Trim
                block mesh band bay 0.0f 1.0f (z - slabDepth) (z + 1.1) -0.2 0.06

            if not r.Stand.Roofed then
                block mesh f.Trim bay 0.0f 1.0f (r.Eave - 0.5) r.Eave -0.5 0.06

            // Outside stairs zigzag up a whole bay; the galleries empty through them.
            if index % 6 = 3 && levels.Length > 1 then
                let floors = Array.append [| 0.0 |] levels

                for level, (z0, z1) in Array.indexed (Array.pairwise floors) do
                    let near, far = if level % 2 = 0 then 0.12f, 0.88f else 0.88f, 0.12f
                    let mid = (z0 + z1) / 2.0

                    for o0, o1, zA, zB, uA, uB in [ 1.9, 3.2, z0, mid, near, far; 0.3, 1.6, mid, z1, far, near ] do
                        let a0, a1 = bay.At(uA, zA, o0), bay.At(uA, zA, o1)
                        let b0, b1 = bay.At(uB, zB, o0), bay.At(uB, zB, o1)
                        mesh.Face(f.Concrete, a0, b0, b1, a1, up, 2.0f)
                        let rail = vertical 1.05

                        for p, q in [ a0, b0; a1, b1 ] do
                            mesh.Member(f.Steel, p, q, 0.08f, 0.35f, 0.35f, up, true)
                            mesh.Tube(f.Steel, p + rail, q + rail, 0.035f, 4)

                            mesh.Face(
                                f.Steel,
                                p + vertical 0.1,
                                q + vertical 0.1,
                                q + rail * 0.8f,
                                p + rail * 0.8f,
                                bay.Normal,
                                1.0f
                            )

                    let edge = if far > 0.5f then 1.0f else 0.0f
                    let u0, u1 = min far edge, max far edge
                    block mesh f.Concrete bay u0 u1 (mid - 0.2) mid 0.2 3.3

                for u in [ 0.02f; 0.98f ] do
                    mesh.Beam(f.Concrete, bay.At(u, 0.0, 3.1), bay.At(u, Array.last levels, 3.1), 0.4f, 0.4f)

    let private brickAndSheet (r: Raised) =
        let mesh, f = r.Mesh, r.Finishes
        // Brick climbs as high as people touch and look out of; sheet closes the back of the seats above.
        let brick =
            if r.Eave < 9.0 then
                r.Eave * 0.55
            else
                groundStorey + storey

        for index, axes in bays r do
            let bay = bayAt r.Face axes
            let ground = min brick groundStorey
            masonryGround r index bay ground

            if brick > ground then
                let middle u0 u1 =
                    pierced
                        mesh
                        f.Masonry
                        f.Glass
                        bay
                        u0
                        u1
                        ground
                        brick
                        (u0 + 0.12f)
                        (u1 - 0.12f)
                        (ground + 1.0)
                        (brick - 0.9)
                        0.25

                    block mesh f.Trim bay (u0 + 0.1f) (u1 - 0.1f) (ground + 0.86) (ground + 1.0) 0.0 0.1

                middle 0.0f 0.5f
                middle 0.5f 1.0f

            block mesh f.Trim bay 0.0f 1.0f (brick - 0.3) brick 0.0 0.18

            let place u z = bay.At(u, z, 0.05)
            let height = r.Eave - brick

            if height > 0.5 then
                mesh.Quad(
                    f.Cladding,
                    place 0.0f brick,
                    place 1.0f brick,
                    place 1.0f r.Eave,
                    place 0.0f r.Eave,
                    bay.Normal,
                    // Ribs run up the wall, so the sheet's own width runs along the bay.
                    [| Vector2.Zero
                       Vector2(bay.Width / 3.2f, 0.0f)
                       Vector2(bay.Width / 3.2f, float32 height / 3.2f)
                       Vector2(0.0f, float32 height / 3.2f) |]
                )

                mesh.MarkRibs 16.0f

                // A translucent-looking strip light under the eave brightens the concourse and ends the colour.
                if height > 5.0 then
                    block mesh f.Glass bay 0.0f 1.0f (r.Eave - 2.2) (r.Eave - 0.9) 0.05 0.1

                block mesh f.Sheet bay 0.0f 1.0f (r.Eave - 0.45) (r.Eave + 0.1) 0.0 0.2

            block mesh f.Masonry bay -0.05f 0.05f 0.0 (brick + 0.1) 0.0 0.3

    /// Arches stay in proportion: a tall wall gets another order of them, never a stretched one.
    let private archOrder = 10.5
    let private archSteps = 10

    let private arcade (r: Raised) =
        let mesh, f = r.Mesh, r.Finishes
        let cornice = 1.4
        let wallTop = r.Eave - cornice
        let orders = max 1 (int (Math.Round(wallTop / archOrder)))
        let order = wallTop / float orders

        for index, axes in bays r do
            let bay = bayAt r.Face axes
            let pier = 0.12f

            for level in 0 .. orders - 1 do
                let z0 = order * float level
                let z1 = z0 + order
                let half = float (bay.Width * (0.5f - pier))
                let crown = z1 - 0.9
                // A low wall takes a flatter arch rather than one that starts below the ground.
                let rise = min half ((crown - z0) * 0.5)
                let spring = crown - rise

                wall mesh f.Masonry bay 0.0f pier z0 z1 0.0
                wall mesh f.Masonry bay (1.0f - pier) 1.0f z0 z1 0.0

                let curve step =
                    let angle = Math.PI * float step / float archSteps
                    pier + (1.0f - 2.0f * pier) * float32 ((1.0 - Math.Cos angle) / 2.0), spring + rise * Math.Sin angle

                for step in 0 .. archSteps - 1 do
                    let ua, za = curve step
                    let ub, zb = curve (step + 1)

                    mesh.Face(
                        f.Masonry,
                        bay.At(ua, za, 0.0),
                        bay.At(ub, zb, 0.0),
                        bay.At(ub, z1, 0.0),
                        bay.At(ua, z1, 0.0),
                        bay.Normal,
                        2.0f
                    )

                    mesh.Face(
                        f.Trim,
                        bay.At(ua, za, -0.9),
                        bay.At(ub, zb, -0.9),
                        bay.At(ub, zb, 0.0),
                        bay.At(ua, za, 0.0),
                        -up,
                        2.0f
                    )
                    // A ring of dressed stone outlines the arch.
                    let lift = vertical 0.4

                    mesh.Face(
                        f.Trim,
                        bay.At(ua, za, 0.05),
                        bay.At(ub, zb, 0.05),
                        bay.At(ub, zb, 0.05) + lift,
                        bay.At(ua, za, 0.05) + lift,
                        bay.Normal,
                        2.0f
                    )

                let side = Vector3.Normalize(bay.B - bay.A)

                for u, facing in [ pier, side; 1.0f - pier, -side ] do
                    mesh.Face(
                        f.Masonry,
                        bay.At(u, z0, -0.9),
                        bay.At(u, z0, 0.0),
                        bay.At(u, spring, 0.0),
                        bay.At(u, spring, -0.9),
                        facing,
                        2.0f
                    )

                // Behind the arch: a glazed gallery with a parapet, or the gates at street level.
                wall mesh f.Glass bay pier (1.0f - pier) z0 crown -0.9

                if level = 0 && isGate index then
                    gate r bay (min 3.6 (spring - 0.3)) -0.6
                else
                    block mesh (if level = 0 then f.Plinth else f.Trim) bay pier (1.0f - pier) z0 (z0 + 1.1) -0.9 -0.4

                for bar in 1..3 do
                    let u = pier + (1.0f - 2.0f * pier) * float32 bar / 4.0f
                    block mesh f.Dark bay (u - 0.008f) (u + 0.008f) z0 (spring + rise * 0.8) -0.9 -0.8

                block mesh f.Trim bay 0.0f 1.0f (z1 - 0.3) z1 0.0 0.25

            block mesh f.Masonry bay -0.045f 0.045f 0.0 wallTop 0.0 0.35
            block mesh f.Trim bay 0.0f 1.0f wallTop (wallTop + 0.45) 0.0 0.55
            wall mesh f.Masonry bay 0.0f 1.0f (wallTop + 0.45) r.Eave 0.0
            block mesh f.Trim bay 0.0f 1.0f (r.Eave - 0.3) (r.Eave + 0.1) -0.3 0.3

    /// The skin of a glazed ground: how far it stands off the glass at each height, and how high its crown is.
    let private skinSteps = 6
    let private skinFoot = groundStorey + 0.2

    let private glazed (r: Raised) =
        let mesh, f, design = r.Mesh, r.Finishes, r.Design

        // One wave runs round the whole ground, so the crown is continuous from stand to stand.
        let crown (point: Vector3) =
            let angle = float (MathF.Atan2(point.Y / 34.0f, point.X / 52.5f))
            r.Eave + 0.8 + design.Wave * (0.5 + 0.5 * Math.Cos(2.0 * angle))

        let stand (t: float) =
            0.7 + design.Belly * Math.Sin(Math.PI * Math.Pow(t, 0.8))

        for index, axes in bays r do
            let bay = bayAt r.Face axes
            let foot = min skinFoot (r.Eave * 0.5)

            // The street level is glass set back under the skin, so the building seems to float on its columns.
            wall mesh f.Glass bay 0.0f 1.0f 0.0 (foot + 0.2) -1.0

            if isGate index then
                gate r bay (min 3.4 (foot - 0.6)) -0.9
            else
                block mesh f.Plinth bay 0.0f 1.0f 0.0 0.5 -1.0 -0.85

                for bar in 1..3 do
                    let u = float32 bar / 4.0f
                    block mesh f.Dark bay (u - 0.007f) (u + 0.007f) 0.0 foot -1.0 -0.9

            block mesh f.Dark bay 0.0f 1.0f foot (foot + 0.35) -1.0 (stand 0.0)
            wall mesh f.Glass bay 0.0f 1.0f (foot + 0.35) r.Eave 0.0

            // Floor edges behind the glass give the wall its storeys.
            for z in storeys r do
                if z > foot + 1.0 then
                    block mesh f.Dark bay 0.0f 1.0f (z - 0.25) z 0.0 0.06

            let top u = crown (bay.At(u, 0.0, 0.0))

            let skin (u: float32) (t: float) =
                let z = foot + 0.35 + (top u - foot - 0.35) * t
                bay.At(u, z, stand t)

            let heightAt u t = foot + 0.35 + (top u - foot - 0.35) * t

            // Brackets tie the skin's rails back to the frame at every axis.
            for t in [ 0.0; 0.5; 1.0 ] do
                let z = min (heightAt 0.0f t) (r.Eave - 0.2)
                mesh.Beam(f.Dark, bay.At(0.0f, z, -0.1), bay.At(0.0f, heightAt 0.0f t, stand t), 0.15f, 0.15f)

            match design.Envelope with
            | Fins ->
                let count = max 4 (int (bay.Width / 1.1f))
                let side = Vector3.Normalize(bay.B - bay.A) * 0.05f

                for fin in 0 .. count - 1 do
                    let u = (float32 fin + 0.5f) / float32 count
                    // One blade in eight takes the club's colour, a slow rhythm round the building.
                    let material = if (index * count + fin) % 8 = 0 then f.Club else f.Steel

                    for step in 0 .. skinSteps - 1 do
                        let t0, t1 = float step / float skinSteps, float (step + 1) / float skinSteps
                        let p0, p1 = skin u t0, skin u t1
                        let depth = bay.Normal * 0.55f
                        mesh.Face(material, p0 - side, p0 + side, p1 + side, p1 - side, bay.Normal, 1.0f)

                        for s in [ side; -side ] do
                            mesh.Face(material, p0 + s, p0 + s - depth, p1 + s - depth, p1 + s, s, 1.0f)
            | Louvres ->
                let count = max 4 (int ((r.Eave - foot) / 1.15))

                for blade in 0..count do
                    let t = float blade / float count
                    let material = if t < 0.34 then f.Club else f.Steel
                    let halves = [ 0.0f, 0.5f; 0.5f, 1.0f ]

                    for u0, u1 in halves do
                        let p, q = skin u0 t, skin u1 t
                        // Tilted so the sun is cut and the street still sees out.
                        let slope = bay.Normal * 0.5f + vertical -0.22
                        let thick = vertical 0.07
                        mesh.Face(material, p - slope, q - slope, q, p, up, 1.0f)
                        mesh.Face(material, p - slope - thick, q - slope - thick, q - thick, p - thick, -up, 1.0f)
                        mesh.Face(material, p - thick, q - thick, q, p, bay.Normal, 1.0f)
            | _ ->
                let modules = max 1 (int (Math.Round((r.Eave - foot) / design.Bay)))

                for level in 0 .. modules - 1 do
                    for half in 0..1 do
                        let t0 = (float level + 0.5 * float half) / float modules
                        let t1 = t0 + 0.5 / float modules
                        // Members cross at mid-bay and meet on the axes, so every load path ends on a column.
                        let left0, left1 = if half = 0 then 0.0f, 0.5f else 0.5f, 1.0f
                        let right0, right1 = if half = 0 then 1.0f, 0.5f else 0.5f, 0.0f
                        mesh.Beam(f.Steel, skin left0 t0, skin left1 t1, 0.32f, 0.32f)
                        mesh.Beam(f.Steel, skin right0 t0, skin right1 t1, 0.32f, 0.32f)

                    let t = float level / float modules
                    mesh.Beam((if level = 1 then f.Club else f.Steel), skin 0.0f t, skin 1.0f t, 0.2f, 0.2f)

            mesh.Tube(f.Steel, skin 0.0f 1.0, skin 1.0f 1.0, 0.2f, 6)
            mesh.Tube(f.Steel, skin 0.0f 0.0, skin 1.0f 0.0, 0.14f, 6)

    let private envelope (r: Raised) =
        match r.Design.Envelope with
        | OpenFrame -> openFrame r
        | BrickAndSheet -> brickAndSheet r
        | Arcade -> arcade r
        | Fins
        | Louvres
        | Lattice -> glazed r

    // ---- free ends --------------------------------------------------------------------------------------

    /// Outline over the seats at an offset: the parapet that follows the rows.
    let private seatLine (stand: StadiumLayout.Stand) (offset: float) =
        stand.Tiers
        |> List.filter (fun tier -> offset >= tier.FrontOffset)
        |> List.tryLast
        |> Option.map (fun tier ->
            tier.BaseHeight
            + (min offset tier.BackOffset - tier.FrontOffset) * tier.Riser / tier.RowDepth
            + 1.1)
        |> Option.defaultValue 1.1

    /// An end that meets no neighbour is closed by a wall that follows the seating, with a coping along its rake.
    let private gables (r: Raised) =
        let mesh, f = r.Mesh, r.Finishes

        let wallOf =
            match r.Design.Envelope with
            | OpenFrame -> f.Concrete
            | BrickAndSheet
            | Arcade -> f.Masonry
            | Fins
            | Louvres
            | Lattice -> f.Dark

        for _, axis, sign in freeEnds r do
            // Where the corner's rows run on level there is nothing to wall off: the gable starts with the first tier
            // the corner does not have.
            let level = if sign < 0.0f then fst r.Stand.Level else snd r.Stand.Level
            let own = r.Stand.Tiers |> List.skip level

            let shared =
                if level = 0 then
                    None
                else
                    Some r.Stand.Tiers[level - 1].BackOffset

            let foot offset =
                match shared, own with
                | Some back, tier :: _ when offset < back -> tier.Soffit offset
                | _ -> 0.0

            let breaks =
                [ for tier in own do
                      tier.FrontOffset
                      tier.BackOffset
                  yield! Option.toList shared
                  r.Back ]
                |> List.distinct
                |> List.sort

            let side = tangent axis * sign
            // Clear of the end frame, whose columns reach 0.3 m past their axis.
            let skin = side * 0.42f

            let strip o0 z0 o1 z1 =
                let p o z = at axis o z + skin
                mesh.Face(wallOf, p o0 (foot (o0 + 0.01)), p o1 (foot (o1 - 0.01)), p o1 z1, p o0 z0, side, 2.0f)
                // The wall has a thickness where it shows above the rows.
                mesh.Face(f.Trim, p o0 z0, p o1 z1, p o1 z1 - skin * 1.6f, p o0 z0 - skin * 1.6f, up, 2.0f)
                mesh.Member(f.Trim, p o0 z0, p o1 z1, 0.34f, 0.3f, 0.3f, up, true)

            for o0, o1 in List.pairwise breaks do
                strip o0 (seatLine r.Stand (o0 + 0.01)) o1 (seatLine r.Stand (o1 - 0.01))

            // String courses carry the storeys round from the facade, as far as the wall is tall enough.
            for z in storeys r do
                let start =
                    Seq.init 200 (fun step -> 0.5 * float step)
                    |> Seq.tryFind (fun o ->
                        o >= r.Back
                        || (o >= Option.defaultValue 0.0 shared && seatLine r.Stand o > z + 0.8))

                match start with
                | Some o when o < r.Face - 1.0 ->
                    mesh.Beam(f.Trim, at axis o z + skin, at axis r.Face z + skin, 0.16f, 0.3f)
                | _ -> ()

            // Behind the last row the wall rises to the eave and turns the corner into the facade.
            let p o z = at axis o z + skin

            mesh.Face(
                wallOf,
                p r.Back 0.0,
                p (r.Face + 0.05) 0.0,
                p (r.Face + 0.05) r.Eave,
                p r.Back r.Eave,
                side,
                2.0f
            )

            mesh.Face(
                wallOf,
                p r.Back r.Top,
                p r.Back r.Eave,
                p r.Back r.Eave - skin,
                p r.Back r.Top - skin,
                -(outward axis),
                2.0f
            )

            // The way in at the end of the stand.
            let bay =
                { A = at axis (r.Back - 4.6) 0.0 + skin
                  B = at axis (r.Back - 1.2) 0.0 + skin
                  Normal = side
                  Width = 3.4f }

            block mesh f.Dark bay 0.0f 1.0f 0.0 2.7 0.0 0.05
            block mesh f.Club bay 0.06f 0.48f 0.05 2.55 0.0 0.09
            block mesh f.Club bay 0.52f 0.94f 0.05 2.55 0.0 0.09
            block mesh f.Trim bay -0.1f 1.1f 2.7 2.95 0.0 0.9

    /// Masonry and concrete grounds put their stairs in towers that stop the long wall and name the building.
    let private stairTowers (r: Raised) =
        let mesh, f = r.Mesh, r.Finishes

        if
            r.Design.StairTowers
            && r.Stand.Kind = StadiumLayout.Straight
            && r.Axes.Length > 7
            && r.Top > 11.0
        then
            let count = r.Axes.Length - 1

            let body =
                if r.Design.Envelope = OpenFrame then
                    f.Concrete
                else
                    f.Masonry

            let height = r.Eave + 2.2

            for index in [ count / 4; count - 1 - count / 4 ] do
                let bay = bayAt r.Face (r.Axes[index], r.Axes[index + 1])
                let u0, u1 = 0.12f, 0.88f
                let depth = 4.2
                block mesh body bay u0 u1 0.0 height -0.5 depth
                block mesh f.Trim bay (u0 - 0.02f) (u1 + 0.02f) height (height + 0.35) -0.7 (depth + 0.2)
                block mesh f.Plinth bay (u0 - 0.008f) (u1 + 0.008f) 0.0 0.8 0.0 (depth + 0.06)
                // The stair window runs the height of the tower and is crossed by its landings.
                block mesh f.Glass bay 0.41f 0.59f 3.6 (height - 1.6) depth (depth + 0.04)

                for z in storeys r do
                    block mesh f.Trim bay 0.39f 0.61f (z - 0.15) (z + 0.15) depth (depth + 0.12)

                block mesh f.Club bay 0.36f 0.64f 0.0 2.6 depth (depth + 0.08)
                block mesh f.Steel bay 0.3f 0.7f 2.9 3.15 depth (depth + 1.8)

                // Club colour at the head of the tower, where a crest would hang.
                for a, b in [ u0, 0.36f; 0.64f, u1 ] do
                    block mesh f.Club bay a b (height - 1.5) (height - 0.5) depth (depth + 0.06)

    // ---- roofs ------------------------------------------------------------------------------------------

    let private purlinSpacing = 5.0
    let private ribTile = 3.2f

    /// Sheet between two axes from the eave to the front, with purlins below, a gutter behind and a fascia in front.
    let private sheeting (r: Raised) front =
        let mesh, f = r.Mesh, r.Finishes
        let height = StadiumLayout.roofHeight r.Stand
        let eave = r.Face + eaveOverhang
        let span = eave - front
        let rows = max 1 (int (Math.Round(span / purlinSpacing)))
        let mutable along = 0.0f

        // The first metres over the pitch are clear sheet, which keeps the grass alive under a deep roof.
        let clear = min (span * 0.28) 7.0
        let seam = front + clear

        for _, (a, b) in bays r do
            let width = Vector3.Distance(at a eave 0.0, at b eave 0.0)
            let u0, u1 = along / ribTile, (along + width) / ribTile
            along <- along + width

            let lay material o0 o1 =
                let a1, b1, b0, a0 =
                    at a o1 (height o1), at b o1 (height o1), at b o0 (height o0), at a o0 (height o0)

                let normal = Vector3.Normalize(Vector3.Cross(b1 - a1, a0 - a1))
                let v0, v1 = float32 (o0 - front) / ribTile, float32 (o1 - front) / ribTile

                mesh.Quad(
                    material,
                    a1,
                    b1,
                    b0,
                    a0,
                    (if normal.Z < 0.0f then -normal else normal),
                    [| Vector2(u0, v1); Vector2(u1, v1); Vector2(u1, v0); Vector2(u0, v0) |]
                )

            lay f.Rooflight front seam
            lay f.Sheet seam eave
            mesh.MarkRibs 16.0f
            // Standing seams over the frames and a kerb where the clear sheet starts.
            mesh.Beam(f.Dark, at a seam (height seam), at b seam (height seam), 0.25f, 0.18f)
            mesh.Beam(f.Sheet, at a front (height front), at a eave (height eave), 0.3f, 0.24f)

            for row in 1 .. rows - 1 do
                let o = front + span * float row / float rows
                let drop = vertical -0.12
                let pa = at a o (height o) + drop
                let pb = at b o (height o) + drop
                mesh.Member(f.Steel, pa, pb, 0.14f, 0.26f, 0.26f, up, true)
                let dir = Vector3.Normalize(pb - pa)
                let cleat = 0.28f
                mesh.Member(f.Galvanized, pa, pa + dir * cleat, 0.22f, 0.34f, 0.34f, up, true)
                mesh.Member(f.Galvanized, pb - dir * cleat, pb, 0.22f, 0.34f, 0.34f, up, true)

            // Proud of the sheet, so the roof's edge reads as a thickness from the pitch and from the street.
            mesh.Member(
                f.Steel,
                at a front (height front + 0.2),
                at b front (height front + 0.2),
                0.3f,
                1.0f,
                1.0f,
                up,
                true
            )

            mesh.Member(
                f.Steel,
                at a eave (height eave + 0.15),
                at b eave (height eave + 0.15),
                0.35f,
                0.7f,
                0.7f,
                up,
                true
            )

        if r.Stand.Kind = StadiumLayout.Straight then
            for _, axis, _ in freeEnds r do
                mesh.Member(
                    f.Steel,
                    at axis front (height front + 0.2),
                    at axis eave (height eave + 0.15),
                    0.3f,
                    0.9f,
                    0.7f,
                    up,
                    true
                )

    /// A roof frame on one axis, deepest over the front column where the cantilever bends it most.
    let private rafter (r: Raised) axis front (root: float) (tip: float) =
        let height = StadiumLayout.roofHeight r.Stand
        let under = vertical -0.1
        let column = r.Back + 0.35

        r.Mesh.Member(
            r.Finishes.Steel,
            at axis r.Face (height r.Face) + under,
            at axis column (height column) + under,
            0.42f,
            float32 (root * 0.6),
            float32 root,
            up,
            true
        )

        r.Mesh.Member(
            r.Finishes.Steel,
            at axis column (height column) + under,
            at axis front (height front) + under,
            0.42f,
            float32 root,
            float32 tip,
            up,
            true
        )

    let private goalpost (r: Raised) front =
        let mesh, f = r.Mesh, r.Finishes
        let height = StadiumLayout.roofHeight r.Stand
        let span = r.Back - front
        // A third of the way back it takes most of the roof and leaves the sightlines below the front edge clear.
        let line = front + 0.32 * span
        let seat = height line + 0.35
        let first, last = r.Axes[0], Array.last r.Axes
        let reach = 2.4f

        let from, until =
            at first line seat - tangent first * reach, at last line seat + tangent last * reach

        let run = Vector3.Distance(from, until)
        let depth = min (run / 13.0f) (float32 (2.0 + 0.32 * span))
        let across = outward first * (depth * 0.28f)
        let panels = 2 * (r.Axes.Length / 2) + 2
        let chord = r.Finishes.Steel

        let low (t: float32) = Vector3.Lerp(from, until, t)
        // The top chord rises to midspan, where the bending is greatest.
        let high t =
            low t + up * depth * (0.62f + 0.38f * 4.0f * t * (1.0f - t))

        for panel in 0 .. panels - 1 do
            let t0, t1 = float32 panel / float32 panels, float32 (panel + 1) / float32 panels
            mesh.Tube(chord, high t0, high t1, 0.3f, 8)

            for s in [ across; -across ] do
                mesh.Tube(chord, low t0 + s, low t1 + s, 0.24f, 8)

                let a, b =
                    if panel % 2 = 0 then
                        low t0 + s, high t1
                    else
                        high t0, low t1 + s

                mesh.Tube(chord, a, b, 0.12f, 6)
                mesh.Tube(chord, low t0 + s, high t0, 0.1f, 6)

            mesh.Tube(chord, low t0 + across, low t0 - across, 0.09f, 6)

        for axis in r.Axes do
            rafter r axis front 0.9 0.5
            mesh.Beam(chord, at axis line (height line - 0.4), at axis line (seat + 0.1), 0.25f, 0.25f)

        for foot, crown in [ from, high 0.0f; until, high 1.0f ] do
            let ground = Vector3(foot.X, foot.Y, 0.0f)
            let spread = outward first * 1.9f
            mesh.Beam(f.Plinth, ground - spread * 1.5f + up * 0.35f, ground + spread * 1.5f + up * 0.35f, 2.0f, 0.7f)

            for s in [ spread; -spread ] do
                mesh.Beam(f.Steel, ground + s, crown + s * 0.35f + up * 0.6f, 0.7f, 0.7f)

            let rungs = max 2 (int (crown.Z / 4.0f))

            for rung in 1..rungs do
                let t = float32 rung / float32 rungs
                let width = 1.0f - 0.65f * t
                let level = ground + up * (crown.Z * t)
                mesh.Beam(f.Steel, level - spread * width, level + spread * width, 0.3f, 0.3f)

    let private masts (r: Raised) front =
        let mesh, f = r.Mesh, r.Finishes
        let height = StadiumLayout.roofHeight r.Stand
        let span = r.Back - front
        let column = r.Back + 0.35
        let rise = max 5.0 (0.42 * span)

        for i, axis in ownAxes r do
            rafter r axis front (0.7 + 0.02 * span) 0.5

            if i % 2 = 1 then
                let deck = height column
                // Leaning out balances part of the roof's pull before the back stay takes the rest.
                let lean = 0.16 * rise
                let foot, head = at axis column (deck - 1.0), at axis (column + lean) (deck + rise)
                mesh.Tube(f.Steel, foot, head, 0.36f, 10)
                mesh.Tube(f.Steel, head, head + up * 0.7f, 0.12f, 6)
                let cable = r.Finishes.Dark

                for reach, radius in [ 0.06, 0.07f; 0.42, 0.06f ] do
                    let o = front + reach * span
                    mesh.Tube(cable, head, at axis o (height o + 0.1), radius, 5)

                // The stay turns over an outrigger and comes down outside the wall into its own foundation.
                let outrigger = r.Face + r.Design.Belly + 2.2
                let elbow = at axis outrigger (height r.Face + 0.3)
                mesh.Beam(f.Steel, at axis r.Face (height r.Face + 0.3), elbow, 0.35f, 0.45f)
                mesh.Tube(cable, head, elbow, 0.09f, 5)
                mesh.Tube(cable, elbow, at axis outrigger 0.6, 0.09f, 5)
                mesh.Beam(f.Plinth, at axis outrigger 0.0, at axis outrigger 0.9, 1.3f, 1.3f)

    let private foldSteps = 5

    let private membrane (r: Raised) front =
        let mesh, f = r.Mesh, r.Finishes
        let height = StadiumLayout.roofHeight r.Stand
        let ringDepth = 4.2
        let low = height r.Face + 0.2
        let high = low + ringDepth
        let inner = height front + 0.6

        for index, (a, b) in bays r do
            // Two compression rings with crossed struts between them; the spokes pull both inwards evenly.
            mesh.Tube(f.Steel, at a r.Face low, at b r.Face low, 0.42f, 10)
            mesh.Tube(f.Steel, at a r.Face high, at b r.Face high, 0.42f, 10)

            let struts =
                if index % 2 = 0 then
                    at a r.Face low, at b r.Face high
                else
                    at a r.Face high, at b r.Face low

            mesh.Tube(f.Steel, fst struts, snd struts, 0.2f, 6)
            mesh.Tube(f.Steel, at a front inner, at b front inner, 0.2f, 8)

            // Each bay is a fold: ridges on the axes, a valley between them that drains to the outer ring.
            let edge axis t =
                let o = r.Face + (front - r.Face) * t
                at axis o (low + 0.2 + (inner - low - 0.2) * t)

            let valley t =
                let sag = 1.5 * Math.Sin(Math.PI * min 1.0 (t * 1.05 + 0.05))
                Vector3.Lerp(edge a t, edge b t, 0.5f) + vertical -sag

            for step in 0 .. foldSteps - 1 do
                let t0, t1 = float step / float foldSteps, float (step + 1) / float foldSteps
                mesh.Face(f.Fabric, edge a t0, valley t0, valley t1, edge a t1, up, 2.0f)
                mesh.Face(f.Fabric, valley t0, edge b t0, edge b t1, valley t1, up, 2.0f)

        for _, axis in ownAxes r do
            mesh.Tube(f.Steel, at axis r.Face low, at axis r.Face high, 0.24f, 8)
            let hub = at axis front inner
            mesh.Tube(f.Dark, at axis r.Face high, hub, 0.07f, 5)
            mesh.Tube(f.Dark, at axis r.Face low, hub, 0.08f, 5)

            // Hangers keep the two layers of cable apart along the spoke.
            let low, high = at axis r.Face low, at axis r.Face high

            for t in [ 0.3f; 0.6f ] do
                mesh.Tube(f.Dark, Vector3.Lerp(low, hub, t), Vector3.Lerp(high, hub, t), 0.05f, 4)

    let private roof (r: Raised) =
        if r.Stand.Roofed then
            let front = StadiumLayout.roofFront r.Stand
            let span = r.Back - front

            match r.Roof with
            | Girders ->
                sheeting r front

                for _, axis in ownAxes r do
                    // Depth over the support near a sixteenth of the cantilever, as far as the head room allows.
                    rafter r axis front (Math.Clamp(span / 14.0, 0.8, 2.6)) 0.5
            | Goalpost ->
                sheeting r front
                goalpost r front
            | Masts ->
                sheeting r front
                masts r front
            | Membrane -> membrane r front

    let raise (mesh: StadiumMesh) (layout: StadiumLayout.Layout) (identity: StadiumIdentity) =
        let design = layout.Design
        let finishes = finishes mesh design identity

        for stand in layout.Stands do
            let face = StadiumLayout.facadeLine design stand
            let top = StadiumLayout.facadeHeight stand

            let raised =
                { Mesh = mesh
                  Design = design
                  Finishes = finishes
                  Stand = stand
                  Roof = StadiumDesign.roofOn design layout.Plan
                  Axes = StadiumLayout.axes design stand
                  Back = StadiumLayout.backLine stand
                  Face = face
                  Top = top
                  Eave =
                    (if stand.Roofed then
                         StadiumLayout.roofHeight stand face
                     else
                         top) }

            frame raised
            envelope raised
            stairTowers raised
            roof raised

            if stand.Kind = StadiumLayout.Straight then
                gables raised
