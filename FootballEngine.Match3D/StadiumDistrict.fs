namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open FootballEngine.Domain

/// The part of town a ground stands in: streets, buildings and trees seen past a low stand or from a high camera. It
/// depends on the design seed alone, so a club that builds stays in the same place and one that moves changes streets.
module StadiumDistrict =

    type Character =
        /// Rows of narrow houses with pitched roofs.
        | Terraces
        /// Slabs of flats with a few towers.
        | Estate
        /// Sheds and yards by the railway.
        | Works
        /// Houses standing alone among trees.
        | Suburb

    type private Plot =
        | Houses
        | Villas
        | Flats
        | Towers
        | Sheds
        | Park

    type private Finishes =
        { Walls: KitMaterial[]
          Slate: KitMaterial
          Tile: KitMaterial
          Sheet: KitMaterial
          Gravel: KitMaterial
          Paving: KitMaterial
          Asphalt: KitMaterial
          Paint: KitMaterial
          Bark: KitMaterial
          Leaves: KitMaterial[] }

    let private street = 11.0
    let private blockDepth = 46.0
    let private blockFront = 72.0
    /// Rows of blocks on every side. From the highest seat the third already sits under the haze.
    let private blockRows = 3
    let private pavement = 2.4
    let private storey = 3.0
    let private windowBay = 3.2
    /// Woods close the view past the last street and end before the turf skirt's own edge.
    let private woodsReach = 455.0

    let characterOf (seed: int) : Character =
        let options = [| Terraces; Estate; Works; Suburb |]
        // Questions 21 to 30 of the same seed belong to the ground's own design.
        options[min (options.Length - 1) (int (Stadium.draw seed 41 * float options.Length))]

    let private finishes (mesh: StadiumMesh) (design: StadiumDesign) =
        let wall r g b =
            mesh.Painted("concrete", Vector3(r, g, b))

        // The concrete texture under the tint averages about half, which the shader's facades allow for as well.
        let brick = wall 0.58f 0.28f 0.20f
        let buff = wall 0.85f 0.70f 0.51f
        let umber = wall 0.38f 0.26f 0.20f
        let render = wall 1.05f 1.02f 0.94f
        let grey = wall 0.71f 0.73f 0.75f

        let leaf r g b =
            Flat(Vector3(r, g, b), 0.9f, 0.0f, 1.0f, false, KitWind.Still)

        { Walls =
            // The region builds its houses of what it builds its grounds of, with one or two neighbours that differ.
            (match design.Masonry with
             | RedBrick -> [| brick; brick; brick; render; umber |]
             | BuffBrick -> [| buff; buff; buff; render; brick |]
             | UmberBrick -> [| umber; umber; brick; grey; render |]
             | Render -> [| render; render; buff; grey; render |])
          Slate = wall 0.17f 0.18f 0.20f
          Tile = wall 0.32f 0.17f 0.12f
          Sheet = mesh.Painted("roof_sheet:white", Vector3(0.42f, 0.45f, 0.48f))
          Gravel = wall 0.36f 0.35f 0.33f
          Paving = wall 0.50f 0.49f 0.47f
          Asphalt = wall 0.16f 0.165f 0.175f
          Paint = wall 1.3f 1.3f 1.25f
          Bark = wall 0.20f 0.15f 0.11f
          Leaves =
            [| leaf 0.060f 0.105f 0.028f
               leaf 0.078f 0.125f 0.030f
               leaf 0.048f 0.088f 0.030f
               leaf 0.095f 0.128f 0.034f |] }

    type private Site =
        { Mesh: StadiumMesh
          Finishes: Finishes
          Random: Random }

    let private at (x: float) (y: float) (z: float) =
        Vector3(float32 x, float32 y, float32 z)

    let private chance (site: Site) share = site.Random.NextDouble() < share

    let private between (site: Site) low high =
        low + (high - low) * site.Random.NextDouble()

    let private pick (site: Site) (options: 'T[]) =
        options[site.Random.Next options.Length]

    // ---- ground -----------------------------------------------------------------------------------------

    let private level (site: Site) material x0 y0 x1 y1 (z: float) (tile: float) =
        let uv x y =
            Vector2(float32 (x / tile), float32 (y / tile))

        site.Mesh.Quad(
            material,
            at x0 y0 z,
            at x1 y0 z,
            at x1 y1 z,
            at x0 y1 z,
            Vector3.UnitZ,
            [| uv x0 y0; uv x1 y0; uv x1 y1; uv x0 y1 |]
        )

    let private ground site material x0 y0 x1 y1 tile =
        level site material x0 y0 x1 y1 0.0 tile

    let private lawn (site: Site) x0 y0 x1 y1 =
        ground site site.Finishes.Paving x0 y0 x1 y1 1.0
        site.Mesh.MarkSurface StadiumSurface.TurfRunoff

    /// A carriageway along x or y with its centre line, laid side by side so no two faces share a plane.
    let private carriageway (site: Site) alongX x0 y0 x1 y1 =
        let f = site.Finishes
        let line = 0.08

        if alongX then
            let middle = (y0 + y1) / 2.0
            ground site f.Asphalt x0 y0 x1 (middle - line) 4.0
            ground site f.Paint x0 (middle - line) x1 (middle + line) 4.0
            ground site f.Asphalt x0 (middle + line) x1 y1 4.0
        else
            let middle = (x0 + x1) / 2.0
            ground site f.Asphalt x0 y0 (middle - line) y1 4.0
            ground site f.Paint (middle - line) y0 (middle + line) y1 4.0
            ground site f.Asphalt (middle + line) y0 x1 y1 4.0

    // ---- buildings --------------------------------------------------------------------------------------

    /// A wall with windows, seen from the right-hand side of the walk from a to b. The shader draws the openings
    /// (StadiumScene.wgsl, FACADE), so a street costs four vertices a wall and its windows never shimmer.
    let private wall (site: Site) material (ax, ay) (bx, by) (height: float) (floors: int) (shop: bool) =
        let dx, dy = bx - ax, by - ay
        let run = Math.Sqrt(dx * dx + dy * dy)
        let normal = Vector3(float32 (dy / run), float32 (-dx / run), 0.0f)
        // Whole bays only: a wall never ends in half a window.
        let bays = max 1.0 (Math.Round(run / windowBay))
        let top = height / storey

        site.Mesh.Quad(
            material,
            at ax ay 0.0,
            at bx by 0.0,
            at bx by height,
            at ax ay height,
            normal,
            [| Vector2(0.0f, 0.0f)
               Vector2(float32 bays, 0.0f)
               Vector2(float32 bays, float32 top)
               Vector2(0.0f, float32 top) |]
        )

        site.Mesh.MarkFacade(
            float32 (run / bays),
            float32 storey,
            float32 floors,
            float32 (site.Random.Next 512) + (if shop then 0.5f else 0.0f)
        )

    let private walls site material x0 y0 x1 y1 height floors shop =
        wall site material (x0, y0) (x1, y0) height floors shop
        wall site material (x1, y0) (x1, y1) height floors shop
        wall site material (x1, y1) (x0, y1) height floors shop
        wall site material (x0, y1) (x0, y0) height floors shop

    let private box (site: Site) material x0 y0 z0 x1 y1 z1 =
        let mesh = site.Mesh

        let face a b c d outward =
            mesh.Face(material, a, b, c, d, outward, 2.0f)

        face (at x0 y0 z0) (at x1 y0 z0) (at x1 y0 z1) (at x0 y0 z1) -Vector3.UnitY
        face (at x1 y0 z0) (at x1 y1 z0) (at x1 y1 z1) (at x1 y0 z1) Vector3.UnitX
        face (at x1 y1 z0) (at x0 y1 z0) (at x0 y1 z1) (at x1 y1 z1) Vector3.UnitY
        face (at x0 y1 z0) (at x0 y0 z0) (at x0 y0 z1) (at x0 y1 z1) -Vector3.UnitX
        face (at x0 y0 z1) (at x1 y0 z1) (at x1 y1 z1) (at x0 y1 z1) Vector3.UnitZ

    /// Two slopes over a rectangle with the ridge along x or y, its gables closed in the wall's own material.
    let private gabled (site: Site) roof gable alongX x0 y0 x1 y1 (eaves: float) (rise: float) (overhang: float) =
        let mesh = site.Mesh

        // Turned plots swap their axes, so both directions share one set of corners.
        let place u v z = if alongX then at u v z else at v u z

        let u0, v0, u1, v1 = if alongX then x0, y0, x1, y1 else y0, x0, y1, x1
        let middle = (v0 + v1) / 2.0
        let drop = overhang * rise / (middle - v0)

        for edge in [ v0 - overhang; v1 + overhang ] do
            mesh.Face(
                roof,
                place u0 edge (eaves - drop),
                place u1 edge (eaves - drop),
                place u1 middle (eaves + rise),
                place u0 middle (eaves + rise),
                Vector3.UnitZ,
                2.0f
            )

        for u, side in [ u0, -1.0f; u1, 1.0f ] do
            let outward =
                if alongX then
                    Vector3(side, 0.0f, 0.0f)
                else
                    Vector3(0.0f, side, 0.0f)

            let ridge = place u middle (eaves + rise)
            mesh.Face(gable, place u v0 eaves, place u v1 eaves, ridge, ridge, outward, 2.0f)

    let private terrace (site: Site) alongX x0 y0 x1 y1 =
        let f = site.Finishes
        let run = if alongX then x1 - x0 else y1 - y0
        let houses = max 1 (int (Math.Round(run / 6.4)))
        let floors = if chance site 0.25 then 3 else 2
        let eaves = float floors * storey
        let roof = if chance site 0.7 then f.Slate else f.Tile
        let common = pick site f.Walls

        for i in 0 .. houses - 1 do
            let a = run * float i / float houses
            let b = run * float (i + 1) / float houses
            let own = if chance site 0.22 then pick site f.Walls else common

            let hx0, hy0, hx1, hy1 =
                if alongX then
                    x0 + a, y0, x0 + b, y1
                else
                    x0, y0 + a, x1, y0 + b

            // Party walls are never seen, except where the row ends.
            if alongX then
                wall site own (hx0, hy0) (hx1, hy0) eaves floors false
                wall site own (hx1, hy1) (hx0, hy1) eaves floors false
            else
                wall site own (hx1, hy0) (hx1, hy1) eaves floors false
                wall site own (hx0, hy1) (hx0, hy0) eaves floors false

            let cx, cy =
                (if alongX then hx0 + 0.6 else (x0 + x1) / 2.0), (if alongX then (y0 + y1) / 2.0 else hy0 + 0.6)

            box site common (cx - 0.35) (cy - 0.35) eaves (cx + 0.35) (cy + 0.35) (eaves + 4.0)

        let end' a b =
            site.Mesh.Face(
                common,
                at (fst a) (snd a) 0.0,
                at (fst b) (snd b) 0.0,
                at (fst b) (snd b) eaves,
                at (fst a) (snd a) eaves,
                (if alongX then
                     Vector3(float32 (sign (fst a - (x0 + x1) / 2.0)), 0.0f, 0.0f)
                 else
                     Vector3(0.0f, float32 (sign (snd a - (y0 + y1) / 2.0)), 0.0f)),
                2.0f
            )

        if alongX then
            end' (x0, y0) (x0, y1)
            end' (x1, y0) (x1, y1)
        else
            end' (x0, y0) (x1, y0)
            end' (x0, y1) (x1, y1)

        gabled site roof common alongX x0 y0 x1 y1 eaves 3.0 0.35

    let private villa (site: Site) x y =
        let f = site.Finishes
        let alongX = chance site 0.5
        let halfX, halfY = (if alongX then 5.6, 4.4 else 4.4, 5.6)
        let own = pick site f.Walls
        let x0, y0, x1, y1 = x - halfX, y - halfY, x + halfX, y + halfY
        walls site own x0 y0 x1 y1 (2.0 * storey) 2 false
        gabled site (if chance site 0.5 then f.Tile else f.Slate) own alongX x0 y0 x1 y1 (2.0 * storey) 2.8 0.5
        box site own (x - 0.4) (y + 0.9) (2.0 * storey) (x + 0.4) (y + 1.7) (2.0 * storey + 3.6)

    /// Flat-roofed building with a parapet above the last windows and its lift house on top.
    let private slab (site: Site) x0 y0 x1 y1 (floors: int) (shop: bool) =
        let f = site.Finishes
        let own = pick site f.Walls
        let roof = float floors * storey + 0.4
        walls site own x0 y0 x1 y1 (roof + 0.9) floors shop
        level site f.Gravel x0 y0 x1 y1 roof 4.0
        let cx, cy = between site (x0 + 4.0) (x1 - 4.0), (y0 + y1) / 2.0
        box site own (cx - 2.2) (cy - 2.0) roof (cx + 2.2) (cy + 2.0) (roof + 3.2)

    let private shed (site: Site) x0 y0 x1 y1 =
        let f = site.Finishes
        let own = if chance site 0.6 then f.Sheet else pick site f.Walls
        let eaves = between site 6.0 9.0
        let alongX = x1 - x0 > y1 - y0

        let side a b outward =
            site.Mesh.Face(
                own,
                at (fst a) (snd a) 0.0,
                at (fst b) (snd b) 0.0,
                at (fst b) (snd b) eaves,
                at (fst a) (snd a) eaves,
                outward,
                2.0f
            )

        side (x0, y0) (x1, y0) -Vector3.UnitY
        side (x1, y0) (x1, y1) Vector3.UnitX
        side (x1, y1) (x0, y1) Vector3.UnitY
        side (x0, y1) (x0, y0) -Vector3.UnitX
        gabled site f.Sheet own alongX x0 y0 x1 y1 eaves (0.12 * min (x1 - x0) (y1 - y0)) 0.3

    // ---- trees ------------------------------------------------------------------------------------------

    /// Directions of an octahedron split once: enough for a crown whose outline the shader breaks into leaves.
    let private crownRing, crownFaces =
        let points = ResizeArray<Vector3>()

        let index (p: Vector3) =
            let p = Vector3.Normalize p

            match points.FindIndex(fun q -> Vector3.DistanceSquared(p, q) < 1e-6f) with
            | -1 ->
                points.Add p
                points.Count - 1
            | found -> found

        let faces =
            [| for sx in [ 1.0f; -1.0f ] do
                   for sy in [ 1.0f; -1.0f ] do
                       for sz in [ 1.0f; -1.0f ] do
                           let a, b, c =
                               Vector3(sx, 0.0f, 0.0f), Vector3(0.0f, sy, 0.0f), Vector3(0.0f, 0.0f, sz)

                           let ab, bc, ca = a + b, b + c, c + a

                           for p, q, r in [ a, ab, ca; ab, b, bc; ca, bc, c; ab, bc, ca ] do
                               index p, index q, index r |]

        points.ToArray(), faces

    let private crown (site: Site) material (centre: Vector3) (radius: float) (height: float) =
        let mesh = site.Mesh

        let at =
            crownRing
            |> Array.map (fun direction ->
                let reach = float32 (between site 0.82 1.14)

                let offset =
                    Vector3(direction.X, direction.Y, 0.0f) * float32 radius
                    + Vector3.UnitZ * direction.Z * float32 height

                mesh.Add(material, centre + offset * reach, direction, Vector2.Zero))

        mesh.MarkFoliage crownRing.Length

        for a, b, c in crownFaces do
            mesh.Indices.AddRange [| at[a]; at[b]; at[c] |]

    let private tree (site: Site) x y (height: float) =
        let f = site.Finishes
        let leaves = pick site f.Leaves
        let bole = 0.28 * height
        let spread = height * between site 0.26 0.36
        site.Mesh.Tube(f.Bark, at x y 0.0, at x y (0.6 * height), float32 (0.022 * height), 6)

        let lobes = 4

        for i in 0 .. lobes - 1 do
            let angle = 2.0 * Math.PI * (float i + site.Random.NextDouble() * 0.7) / float lobes
            let out = spread * 0.45
            let size = spread * between site 0.58 0.78
            let middle = bole + height * between site 0.22 0.38
            crown site leaves (at (x + out * Math.Cos angle) (y + out * Math.Sin angle) middle) size (0.24 * height)

        crown site leaves (at x y (height * 0.76)) (spread * 0.72) (0.24 * height)

    /// Past the last street a tree is a few pixels wide and one lobe stands for it.
    let private distantTree (site: Site) x y (height: float) =
        crown site (pick site site.Finishes.Leaves) (at x y (0.58 * height)) (height * 0.5) (0.5 * height)

    // ---- blocks -----------------------------------------------------------------------------------------

    let private plotOf (site: Site) character =
        let roll = site.Random.NextDouble()

        let choose (options: (float * Plot) list) =
            let rec go remaining =
                function
                | [ _, plot ] -> plot
                | (share, plot) :: rest ->
                    if remaining < share then
                        plot
                    else
                        go (remaining - share) rest
                | [] -> Park

            go roll options

        match character with
        | Terraces -> choose [ 0.72, Houses; 0.12, Flats; 0.08, Sheds; 0.08, Park ]
        | Estate -> choose [ 0.55, Flats; 0.20, Towers; 0.15, Houses; 0.10, Park ]
        | Works -> choose [ 0.50, Sheds; 0.25, Houses; 0.15, Flats; 0.10, Park ]
        | Suburb -> choose [ 0.62, Villas; 0.14, Houses; 0.08, Flats; 0.16, Park ]

    let private block (site: Site) character x0 y0 x1 y1 =
        let f = site.Finishes
        let ix0, iy0, ix1, iy1 = x0 + pavement, y0 + pavement, x1 - pavement, y1 - pavement
        ground site f.Paving x0 y0 x1 iy0 2.0
        ground site f.Paving x0 iy1 x1 y1 2.0
        ground site f.Paving x0 iy0 ix0 iy1 2.0
        ground site f.Paving ix1 iy0 x1 iy1 2.0

        let plot = plotOf site character

        if plot = Sheds then
            ground site f.Gravel ix0 iy0 ix1 iy1 4.0
        else
            lawn site ix0 iy0 ix1 iy1

        let wide = ix1 - ix0 >= iy1 - iy0
        let cx, cy = (ix0 + ix1) / 2.0, (iy0 + iy1) / 2.0

        let trees count reach =
            for _ in 1..count do
                tree
                    site
                    (between site (cx - reach * (ix1 - ix0) / 2.0) (cx + reach * (ix1 - ix0) / 2.0))
                    (between site (cy - reach * (iy1 - iy0) / 2.0) (cy + reach * (iy1 - iy0) / 2.0))
                    (between site 7.0 12.0)

        match plot with
        | Houses ->
            let depth = 8.6
            let garden = 3.0

            if wide then
                terrace site true (ix0 + 1.0) (iy0 + garden) (ix1 - 1.0) (iy0 + garden + depth)
                terrace site true (ix0 + 1.0) (iy1 - garden - depth) (ix1 - 1.0) (iy1 - garden)

                for i in 1..3 do
                    tree site (ix0 + (ix1 - ix0) * float i / 4.0) cy (between site 6.0 9.0)
            else
                terrace site false (ix0 + garden) (iy0 + 1.0) (ix0 + garden + depth) (iy1 - 1.0)
                terrace site false (ix1 - garden - depth) (iy0 + 1.0) (ix1 - garden) (iy1 - 1.0)

                for i in 1..3 do
                    tree site cx (iy0 + (iy1 - iy0) * float i / 4.0) (between site 6.0 9.0)
        | Villas ->
            let columns = max 1 (int ((ix1 - ix0) / 18.0))
            let rows = max 1 (int ((iy1 - iy0) / 18.0))

            for i in 0 .. columns - 1 do
                for j in 0 .. rows - 1 do
                    let x = ix0 + (ix1 - ix0) * (float i + 0.5) / float columns
                    let y = iy0 + (iy1 - iy0) * (float j + 0.5) / float rows
                    villa site x y

                    if chance site 0.7 then
                        tree site (x + 8.4) (y + between site -5.0 5.0) (between site 6.0 11.0)
        | Flats ->
            let floors = 4 + site.Random.Next 4
            let depth = 12.0
            let shop = chance site 0.4

            if wide then
                slab site (ix0 + 3.0) (iy0 + 3.0) (ix1 - 3.0) (iy0 + 3.0 + depth) floors shop
                slab site (ix0 + 3.0) (iy1 - 3.0 - depth) (ix1 - 3.0) (iy1 - 3.0) (max 3 (floors - 1)) false
            else
                slab site (ix0 + 3.0) (iy0 + 3.0) (ix0 + 3.0 + depth) (iy1 - 3.0) floors shop
                slab site (ix1 - 3.0 - depth) (iy0 + 3.0) (ix1 - 3.0) (iy1 - 3.0) (max 3 (floors - 1)) false

            trees 2 0.15
        | Towers ->
            slab site (cx - 9.0) (cy - 9.0) (cx + 9.0) (cy + 9.0) (10 + site.Random.Next 7) true

            for sx, sy in [ -1.0, -1.0; 1.0, -1.0; 1.0, 1.0; -1.0, 1.0 ] do
                tree site (cx + sx * 0.42 * (ix1 - ix0)) (cy + sy * 0.38 * (iy1 - iy0)) (between site 8.0 12.0)
        | Sheds ->
            shed site (ix0 + 5.0) (iy0 + 4.0) (ix0 + 0.62 * (ix1 - ix0)) (iy1 - 8.0)

            if ix1 - ix0 > 40.0 then
                shed site (ix0 + 0.68 * (ix1 - ix0)) (iy0 + 6.0) (ix1 - 4.0) (iy0 + 0.7 * (iy1 - iy0))
        | Park -> trees 9 0.86

    /// Streets, blocks and trees around the rectangle of half sides `innerX` and `innerY`; returns the half sides of
    /// the rectangle they fill.
    let raise (mesh: StadiumMesh) (layout: StadiumLayout.Layout) (innerX: float) (innerY: float) : float * float =
        let seed = layout.Plan.DesignSeed

        let site =
            { Mesh = mesh
              Finishes = finishes mesh layout.Design
              Random = Random(int (Stadium.draw seed 42 * float Int32.MaxValue)) }

        let character = characterOf seed

        // Blocks and the streets between them along one axis: the ground's own width in the middle, then the rows out.
        let strips inner =
            let count = max 1 (int (Math.Round((2.0 * inner + street) / (blockFront + street))))
            let front = (2.0 * inner - street * float (count - 1)) / float count

            let middle =
                [ for i in 0 .. count - 1 do
                      let start = -inner + float i * (front + street)
                      true, true, start, start + front

                      if i < count - 1 then
                          true, false, start + front, start + front + street ]

            let outward =
                [ for row in 0 .. blockRows - 1 do
                      let start = inner + float row * (blockDepth + street)
                      start, start + blockDepth, start + blockDepth + street ]

            [ for a, b, c in List.rev outward do
                  false, false, -c, -b
                  false, true, -b, -a
              yield! middle
              for a, b, c in outward do
                  false, true, a, b
                  false, false, b, c ]

        for centralX, blockX, x0, x1 in strips innerX do
            for centralY, blockY, y0, y1 in strips innerY do
                if not (centralX && centralY) then
                    match blockX, blockY with
                    | true, true -> block site character x0 y0 x1 y1
                    | true, false -> carriageway site true x0 y0 x1 y1
                    | false, true -> carriageway site false x0 y0 x1 y1
                    | false, false -> ground site site.Finishes.Asphalt x0 y0 x1 y1 4.0

        let reach = float blockRows * (blockDepth + street)
        let outerX, outerY = innerX + reach, innerY + reach

        // Trees outside town stand in copses with fields between them.
        for _ in 1..64 do
            let cx, cy =
                between site -woodsReach woodsReach, between site -woodsReach woodsReach

            let long, wide = between site 18.0 46.0, between site 7.0 16.0
            let turn = between site 0.0 Math.PI

            for _ in 1..14 do
                let u, v = between site -long long, between site -wide wide
                let x = cx + u * Math.Cos turn - v * Math.Sin turn
                let y = cy + u * Math.Sin turn + v * Math.Cos turn

                if
                    (abs x > outerX + 7.0 || abs y > outerY + 7.0)
                    && max (abs x) (abs y) < woodsReach
                then
                    distantTree site x y (between site 9.0 15.0)

        outerX, outerY

    /// Street trees along a closed line, `spacing` metres apart.
    let plant (mesh: StadiumMesh) (layout: StadiumLayout.Layout) (line: (float * float)[]) (spacing: float) =
        let site =
            { Mesh = mesh
              Finishes = finishes mesh layout.Design
              Random = Random(int (Stadium.draw layout.Plan.DesignSeed 43 * float Int32.MaxValue)) }

        let mutable toNext = spacing / 2.0

        for (ax, ay), (bx, by) in Array.pairwise (Array.append line [| line[0] |]) do
            let run = Math.Sqrt((bx - ax) ** 2.0 + (by - ay) ** 2.0)
            let mutable walked = 0.0

            while run - walked >= toNext do
                walked <- walked + toNext
                toNext <- spacing

                // A gap here and there, where one died or a gate stands.
                if chance site 0.88 then
                    let share = walked / run
                    tree site (ax + (bx - ax) * share) (ay + (by - ay) * share) (between site 7.0 9.5)

            toNext <- toNext - (run - walked)
