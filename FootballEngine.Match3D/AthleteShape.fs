namespace FootballEngine.Client.Match3D

open System
open System.IO
open System.Numerics
open System.Runtime.InteropServices
open System.Text.Json
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Client.Animation

/// How far one vertex moves when a side of an axis is at full strength, in steps of that side's scale.
[<Struct; StructLayout(LayoutKind.Sequential, Pack = 2)>]
type ShapeOffset =
    {
        /// Vertices since the one before it in the list, so 16 bits reach every vertex of a pack of any size.
        Skip: uint16
        X: int16
        Y: int16
        Z: int16
    }

/// One direction a body can go along an axis: longer arms, or shorter ones.
type ShapeSide =
    {
        /// Metres per step of the offsets.
        Scale: float32
        Offsets: ShapeOffset[]
        /// How far each skin joint moves at full strength, metres in the bind pose.
        Joints: Vector3[]
        Litres: float32
    }

type ShapeAxis =
    { Id: string
      Variation: float32
      Minus: ShapeSide
      Plus: ShapeSide }

/// The pack's space of bodies: what each axis moves, and the axis weights that give a body of a stated mass and
/// muscularity the girths of real professional players (Tools/MatchViewer3D/ProAthlete/build_shapes.py).
type ShapeCatalogue =
    {
        Axes: ShapeAxis[]
        /// Chart nodes: kilograms of the body scaled to 1.80 m, and muscularity from -1 to 1.
        Masses: float32[]
        Muscularity: float32[]
        /// By mass, by muscularity, by axis.
        Chart: float32[][][]
        HeadExponent: float32
        HeadPerUnit: float32
        WeightAxis: int
        HeadAxis: int
        AgeAxis: int
        VertexCount: int
    }

/// The base body's surface as every athlete's own is derived from it.
type BodySurface =
    {
        Positions: Vector3[]
        Normals: Vector3[]
        Triangles: uint32[]
        /// Vertices that share a place and a normal were split only by their texture; they turn together.
        Welds: int[]
        /// The base's smooth normal per weld.
        WeldNormals: Vector3[]
        /// Precomputed anatomical rig frames and garment bindings for volumetric sculpting and clearance.
        Anatomy: AnatomyMap
    }

/// A vertex of one athlete's own body as the scene shader reads it.
[<Struct; StructLayout(LayoutKind.Sequential)>]
type AthleteVertex = { Position: Vector3; Normal: uint32 }

type AthleteBody =
    { Vertices: AthleteVertex[]
      Skeleton: RigBody }

module AthleteShape =
    let private invalid message = raise (InvalidDataException message)

    /// The strength attribute of the average professional, and the points either side that read as wiry and as powerful.
    let private averageStrength, private strengthSpan = 12.0f, 6.0f

    /// A teenager's frame carries less muscle than his attributes will show at twenty-two.
    let private grownAge, private youthPerYear = 22, 0.12f

    /// Kilograms at 1.80 m past which a professional's extra weight is no longer all muscle, and how much each way of
    /// being built changes the relief. With 3D volumetric musculature and real-time pose-space flexion, normal-map
    /// relief stays natural rather than over-carved.
    let private softFrom, private softSpan = 84.0f, 16.0f
    let private definedByStrength, private coveredByWeight = 0.22f, 0.28f

    /// No axis is drawn further than this many times the side it was modelled at: past it flesh folds into itself.
    let private furthest = 1.55f

    /// The age the base face shows, and the years that move the face by a whole axis.
    let private faceAge, private yearsPerFace = 26.0f, 16.0f

    let parse (manifest: JsonElement) (payload: byte[]) (blocks: struct (string * int * int)[]) (jointNames: string[]) =
        let floats (element: JsonElement) =
            element.EnumerateArray() |> Seq.map _.GetSingle() |> Seq.toArray

        let packed =
            manifest.GetProperty("blocks").EnumerateArray()
            |> Seq.map (fun block ->
                struct (block.GetProperty("node").GetString(),
                        block.GetProperty("primitive").GetInt32(),
                        block.GetProperty("count").GetInt32()))
            |> Seq.toArray

        let joints =
            manifest.GetProperty("joints").EnumerateArray()
            |> Seq.map _.GetString()
            |> Seq.toArray

        if packed <> blocks || joints <> jointNames then
            invalid "The athlete shapes were built for another character. Rebuild them (build_shapes.py)."

        let vertices = manifest.GetProperty("vertices").GetInt32()

        let side (element: JsonElement) =
            let offsets =
                MemoryMarshal
                    .Cast<byte, ShapeOffset>(
                        ReadOnlySpan(
                            payload,
                            element.GetProperty("offset").GetInt32(),
                            element.GetProperty("count").GetInt32() * sizeof<ShapeOffset>
                        )
                    )
                    .ToArray()

            if offsets |> Array.sumBy (fun offset -> int offset.Skip) >= vertices then
                invalid "An athlete shape moves a vertex the character does not have."

            { Scale = element.GetProperty("scale").GetSingle()
              Offsets = offsets
              Joints =
                element.GetProperty("joints").EnumerateArray()
                |> Seq.map (fun joint ->
                    match floats joint with
                    | [| x; y; z |] -> Vector3(x, y, z)
                    | _ -> invalid "A shape joint needs three numbers.")
                |> Seq.toArray
              Litres = element.GetProperty("litres").GetSingle() }

        let axes =
            manifest.GetProperty("axes").EnumerateArray()
            |> Seq.map (fun axis ->
                { Id = axis.GetProperty("id").GetString()
                  Variation = axis.GetProperty("variation").GetSingle()
                  Minus = side (axis.GetProperty("minus"))
                  Plus = side (axis.GetProperty("plus")) })
            |> Seq.toArray

        let axis id =
            match axes |> Array.tryFindIndex (fun axis -> axis.Id = id) with
            | Some index -> index
            | None -> invalid $"The athlete shapes have no '{id}' axis."

        let chart = manifest.GetProperty("chart")

        let charted =
            chart.GetProperty("axes").EnumerateArray()
            |> Seq.map (fun id -> axis (id.GetString()))
            |> Seq.toArray

        { Axes = axes
          Masses = floats (chart.GetProperty("masses"))
          Muscularity = floats (chart.GetProperty("muscularity"))
          Chart =
            chart.GetProperty("weights").EnumerateArray()
            |> Seq.map (fun row ->
                row.EnumerateArray()
                |> Seq.map (fun node ->
                    let weights = Array.zeroCreate axes.Length

                    floats node
                    |> Array.iteri (fun index weight -> weights[charted[index]] <- weight)

                    weights)
                |> Seq.toArray)
            |> Seq.toArray
          HeadExponent = manifest.GetProperty("headExponent").GetSingle()
          HeadPerUnit = manifest.GetProperty("headPerUnit").GetSingle()
          WeightAxis = axis "weight"
          HeadAxis = axis "headSize"
          AgeAxis = axis "faceAge"
          VertexCount = vertices }

    /// The node below `value` and how far it is to the next one; outside the chart its edge holds.
    let private locate (nodes: float32[]) (value: float32) =
        let clamped = Math.Clamp(value, nodes[0], nodes[nodes.Length - 1])
        let mutable low = 0

        while low < nodes.Length - 2 && nodes[low + 1] <= clamped do
            low <- low + 1

        struct (low, (clamped - nodes[low]) / (nodes[low + 1] - nodes[low]))

    /// A normal draw fixed by the player and the axis, cut at two deviations: beyond them a face stops being anybody's.
    let private personal (id: PlayerId) (axis: int) =
        let salt = 1000u + 2u * uint32 axis
        let radius = MathF.Sqrt(-2.0f * MathF.Log(1.0f - PlayerLook.chance id salt))

        let draw = radius * MathF.Cos(MathF.PI * 2.0f * PlayerLook.chance id (salt + 1u))

        Math.Clamp(draw, -2.0f, 2.0f)

    let private litres (axis: ShapeAxis) (weight: float32) =
        abs weight
        * (if weight > 0.0f then
               axis.Plus.Litres
           else
               axis.Minus.Litres)

    /// Kilograms of the same proportions at 1.80 m, the stature every body is built at before it is scaled.
    let referenceMass (physique: PlayerPhysique) =
        let stature = float32 physique.HeightCm / 180.0f
        float32 physique.WeightKg / (stature * stature * stature)

    let muscularity (physique: PlayerPhysique) =
        let youth = float32 (max 0 (grownAge - physique.Age)) * youthPerYear
        Math.Clamp((float32 physique.Strength - averageStrength) / strengthSpan - youth, -1.0f, 1.0f)

    /// How sharply muscles, tendons and veins show through the skin, 1 for an average professional: strength brings them
    /// out and the soft weight of a heavy build covers them.
    let definition (physique: PlayerPhysique) =
        let soft = Math.Clamp((referenceMass physique - softFrom) / softSpan, 0.0f, 1.0f)
        1.0f + definedByStrength * muscularity physique - coveredByWeight * soft

    /// How far this player goes along every axis: the build his weight, height, strength and age call for, and then
    /// his own proportions and face, fixed by his id so he is the same man in every match and every save.
    let weights (shapes: ShapeCatalogue) (id: PlayerId) (physique: PlayerPhysique) : float32[] =
        let struct (row, down) = locate shapes.Masses (referenceMass physique)
        let struct (column, across) = locate shapes.Muscularity (muscularity physique)

        let node (r: int) (c: int) (axis: int) : float32 =
            let weights = shapes.Chart[r][c]
            weights[axis]

        let charted axis =
            let upper = Single.Lerp(node row column axis, node row (column + 1) axis, across)

            let lower =
                Single.Lerp(node (row + 1) column axis, node (row + 1) (column + 1) axis, across)

            Single.Lerp(upper, lower, down)

        let build = Array.init shapes.Axes.Length charted

        let own =
            build
            |> Array.mapi (fun axis weight ->
                Math.Clamp(weight + shapes.Axes[axis].Variation * personal id axis, -furthest, furthest))

        let stature = float32 physique.HeightCm / 180.0f

        own[shapes.HeadAxis] <-
            own[shapes.HeadAxis]
            + (MathF.Pow(stature, shapes.HeadExponent) - 1.0f) / shapes.HeadPerUnit

        own[shapes.AgeAxis] <-
            own[shapes.AgeAxis]
            + Math.Clamp((float32 physique.Age - faceAge) / yearsPerFace, -0.6f, 1.0f)

        // Broader shoulders or longer arms weigh something: the flesh gives it back, so the scales still read his weight.
        let mutable gained = 0.0f

        for axis = 0 to own.Length - 1 do
            gained <-
                gained + (litres (shapes.Axes[axis]) (own[axis]))
                - (litres (shapes.Axes[axis]) (build[axis]))

        let flesh = shapes.Axes[shapes.WeightAxis]
        let left = litres flesh (own[shapes.WeightAxis]) - gained

        own[shapes.WeightAxis] <-
            if left > 0.0f then
                left / flesh.Plus.Litres
            else
                -left / flesh.Minus.Litres

        own

    let private weldNormals (triangles: uint32[]) (welds: int[]) (count: int) (positions: Vector3[]) =
        let sums = Array.zeroCreate<Vector3> count

        for first in 0..3 .. triangles.Length - 3 do
            let a, b, c =
                int triangles[first], int triangles[first + 1], int triangles[first + 2]

            // The cross product's length is twice the area, so large faces weigh more without a square root here.
            let facing = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a])

            sums[welds[a]] <- sums[welds[a]] + facing
            sums[welds[b]] <- sums[welds[b]] + facing
            sums[welds[c]] <- sums[welds[c]] + facing

        for weld = 0 to count - 1 do
            let length = sums[weld].Length()

            sums[weld] <-
                if length > 1e-12f then
                    sums[weld] / length
                else
                    Vector3.Zero

        sums

    let surface (positions: Vector3[]) (normals: Vector3[]) (triangles: uint32[]) (anatomy: AnatomyMap) : BodySurface =
        let known = Collections.Generic.Dictionary<struct (Vector3 * Vector3), int>()

        let welds =
            Array.map2
                (fun (position: Vector3) (normal: Vector3) ->
                    let key = struct (position, normal)

                    match known.TryGetValue key with
                    | true, weld -> weld
                    | false, _ ->
                        let weld = known.Count
                        known[key] <- weld
                        weld)
                positions
                normals

        { Positions = positions
          Normals = normals
          Triangles = triangles
          Welds = welds
          WeldNormals = weldNormals triangles welds known.Count positions
          Anatomy = anatomy }

    /// Octahedral: two 16-bit numbers hold a direction to a hundredth of a degree.
    let packNormal (normal: Vector3) : uint32 =
        let sum = abs normal.X + abs normal.Y + abs normal.Z
        let x, y = normal.X / sum, normal.Y / sum
        let signed (value: float32) = if value >= 0.0f then 1.0f else -1.0f

        let struct (u, v) =
            if normal.Z >= 0.0f then
                struct (x, y)
            else
                struct ((1.0f - abs y) * signed x, (1.0f - abs x) * signed y)

        let step (value: float32) =
            uint32 (uint16 (int16 (MathF.Round(Math.Clamp(value, -1.0f, 1.0f) * 32767.0f))))

        step u ||| (step v <<< 16)

    /// The authored normal, turned as the surface under it turned: hard edges and baked smoothing stay as they were made.
    let private turned (normal: Vector3) (before: Vector3) (after: Vector3) =
        let cosine = Vector3.Dot(before, after)

        if
            cosine > 0.9999999f
            || cosine < -0.5f
            || before = Vector3.Zero
            || after = Vector3.Zero
        then
            normal
        else
            let axis = Vector3.Cross(before, after)

            normal * cosine
            + Vector3.Cross(axis, normal)
            + axis * (Vector3.Dot(axis, normal) / (1.0f + cosine))

    let positions (shapes: ShapeCatalogue) (surface: BodySurface) (weights: float32[]) : Vector3[] =
        let moved = Array.copy surface.Positions

        for axis = 0 to weights.Length - 1 do
            let weight = weights[axis]

            if weight <> 0.0f then
                let side =
                    if weight > 0.0f then
                        shapes.Axes[axis].Plus
                    else
                        shapes.Axes[axis].Minus

                let step = abs weight * side.Scale
                let mutable vertex = 0

                for offset in side.Offsets do
                    vertex <- vertex + int offset.Skip

                    moved[vertex] <-
                        moved[vertex]
                        + Vector3(float32 offset.X, float32 offset.Y, float32 offset.Z) * step

        moved

    let joints (shapes: ShapeCatalogue) (weights: float32[]) : Vector3[] =
        Array.init shapes.Axes[0].Plus.Joints.Length (fun joint ->
            let mutable moved = Vector3.Zero

            for axis = 0 to weights.Length - 1 do
                let side =
                    if weights[axis] > 0.0f then
                        shapes.Axes[axis].Plus
                    else
                        shapes.Axes[axis].Minus

                moved <- moved + side.Joints[joint] * abs weights[axis]

            moved)

    let build
        (shapes: ShapeCatalogue)
        (surface: BodySurface)
        (rig: RigDefinition)
        (id: PlayerId)
        (physique: PlayerPhysique)
        : AthleteBody =
        let weights = weights shapes id physique
        let jointOffsets = joints shapes weights
        let moved = positions shapes surface weights
        let soma = AthleteAnatomy.somatotype physique id
        AthleteAnatomy.sculpt surface.Anatomy soma jointOffsets moved

        let normals =
            weldNormals surface.Triangles surface.Welds surface.WeldNormals.Length moved

        { Vertices =
            Array.init moved.Length (fun vertex ->
                let weld = surface.Welds[vertex]

                { Position = moved[vertex]
                  Normal = packNormal (turned (surface.Normals[vertex]) (surface.WeldNormals[weld]) (normals[weld])) })
          Skeleton = RigBody.create rig jointOffsets }

    /// The base body, for a slot nobody has filled yet.
    let standard (surface: BodySurface) : AthleteVertex[] =
        let moved = Array.copy surface.Positions

        let baseline: PlayerPhysique =
            { HeightCm = 180
              WeightKg = 75
              Strength = 12
              Age = 26 }

        AthleteAnatomy.sculpt surface.Anatomy (AthleteAnatomy.somatotype baseline (PlayerId 0)) Array.empty moved

        let normals =
            weldNormals surface.Triangles surface.Welds surface.WeldNormals.Length moved

        Array.init moved.Length (fun vertex ->
            let weld = surface.Welds[vertex]

            { Position = moved[vertex]
              Normal = packNormal (turned (surface.Normals[vertex]) (surface.WeldNormals[weld]) (normals[weld])) })
