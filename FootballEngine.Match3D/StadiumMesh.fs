namespace FootballEngine.Client.Match3D

open System
open System.Numerics

/// Geometry generated for one ground. Positions go in as layout metres (z up) and come out in renderer space.
type StadiumMesh(kit: StadiumKitData) =
    let vertices = ResizeArray<GpuVertex>()
    let indices = ResizeArray<uint32>()

    static member ToRenderer(point: Vector3) = Vector3(point.X, point.Z, -point.Y)

    member _.Vertices = vertices
    member _.Indices = indices
    member _.Material(id: string) = kit.Materials[id]

    /// A kit material in another colour, for surfaces whose colour belongs to the ground and not to an instance.
    member _.Painted(id: string, colour: Vector3) =
        match kit.Materials[id] with
        | Textured(layer, _, _, alphaMask) -> Textured(layer, colour, false, alphaMask)
        | Flat(_, roughness, metallic, opacity, _, wind) -> Flat(colour, roughness, metallic, opacity, false, wind)
        | Led(_, roughness) -> Led(colour, roughness)
        | Lamp(_, roughness) -> Lamp(colour, roughness)

    member _.Add(material: KitMaterial, position: Vector3, normal: Vector3, uv: Vector2) =
        vertices.Add(
            StadiumKit.vertex
                (uint32 SceneRoot.stadium)
                material
                Vector3.One
                (StadiumMesh.ToRenderer position)
                (StadiumMesh.ToRenderer normal)
                uv
        )

        uint32 (vertices.Count - 1)

    /// Tells the shader how many regular ribs the last quad's texture repeats per uv unit (StadiumScene.wgsl).
    member _.MarkRibs(perUnit: float32) =
        for at in vertices.Count - 4 .. vertices.Count - 1 do
            let vertex = vertices[at]

            vertices[at] <-
                { vertex with
                    Joints = Vector4(perUnit, vertex.Joints.Y, vertex.Joints.Z, vertex.Joints.W) }

    /// Hands the last quad to one of the scene shader's own surfaces, which ignore the kit material.
    member _.MarkSurface(surface: StadiumSurface) =
        for at in vertices.Count - 4 .. vertices.Count - 1 do
            vertices[at] <-
                { vertices[at] with
                    Surface = uint32 surface
                    Color = Vector4.One }

    /// Turns the last quad into a wall with windows: metres per bay and storey, storeys with windows, and a number that
    /// tells buildings apart, whose half marks a ground floor of shops.
    member _.MarkFacade(bay: float32, storey: float32, floors: float32, number: float32) =
        for at in vertices.Count - 4 .. vertices.Count - 1 do
            vertices[at] <-
                { vertices[at] with
                    Surface = uint32 StadiumSurface.Facade
                    Joints = Vector4(bay, storey, floors, number) }

    /// Turns the last vertices into leaves.
    member _.MarkFoliage(count: int) =
        for at in vertices.Count - count .. vertices.Count - 1 do
            vertices[at] <-
                { vertices[at] with
                    Surface = uint32 StadiumSurface.Foliage }

    member this.Quad(material, a: Vector3, b: Vector3, c: Vector3, d: Vector3, normal, uvs: Vector2[]) =
        let ia = this.Add(material, a, normal, uvs[0])
        let ib = this.Add(material, b, normal, uvs[1])
        let ic = this.Add(material, c, normal, uvs[2])
        let id = this.Add(material, d, normal, uvs[3])
        indices.AddRange [| ia; ib; ic; ia; ic; id |]

    /// A flat face with corners in order, facing the side `outward` points to, textured in metres.
    member this.Face(material, a: Vector3, b: Vector3, c: Vector3, d: Vector3, outward: Vector3, tile: float32) =
        // The diagonals span the face even when one edge has closed to a point.
        let raw = Vector3.Cross(c - a, d - b)

        if raw.LengthSquared() > 1e-8f then
            let normal = Vector3.Normalize raw

            let normal =
                if Vector3.Dot(normal, outward) < 0.0f then
                    -normal
                else
                    normal

            let along = max (Vector3.Distance(a, b)) (Vector3.Distance(d, c)) / tile
            let up = max (Vector3.Distance(a, d)) (Vector3.Distance(b, c)) / tile

            this.Quad(
                material,
                a,
                b,
                c,
                d,
                normal,
                [| Vector2.Zero; Vector2(along, 0.0f); Vector2(along, up); Vector2(0.0f, up) |]
            )

    /// A rectangular member between two points: `width` across, `depthA` and `depthB` along `up` at either end,
    /// centred on the line, or hung below it when `hung` is set.
    member this.Member
        (material, a: Vector3, b: Vector3, width: float32, depthA: float32, depthB: float32, up: Vector3, hung: bool)
        =
        let axis = Vector3.Normalize(b - a)
        let side = Vector3.Normalize(Vector3.Cross(axis, up))
        let lift = Vector3.Cross(side, axis)
        let across = side * (width / 2.0f)

        let top depth =
            lift * (if hung then 0.0f else depth / 2.0f)

        let bottom depth =
            lift * (if hung then -depth else -depth / 2.0f)

        let at (p: Vector3) depth =
            p - across + bottom depth, p + across + bottom depth, p + across + top depth, p - across + top depth

        let a0, a1, a2, a3 = at a depthA
        let b0, b1, b2, b3 = at b depthB
        this.Face(material, a0, b0, b1, a1, -lift, 1.0f)
        this.Face(material, a1, b1, b2, a2, side, 1.0f)
        this.Face(material, a2, b2, b3, a3, lift, 1.0f)
        this.Face(material, a3, b3, b0, a0, -side, 1.0f)
        this.Face(material, a0, a1, a2, a3, -axis, 1.0f)
        this.Face(material, b0, b1, b2, b3, axis, 1.0f)

    member this.Beam(material, a, b, width: float32, depth: float32) =
        let vertical = abs (Vector3.Normalize(b - a)).Z > 0.99f
        this.Member(material, a, b, width, depth, depth, (if vertical then Vector3.UnitX else Vector3.UnitZ), false)

    /// Round member; its ends are left open because they always meet another member.
    member this.Tube(material, a: Vector3, b: Vector3, radius: float32, sides: int) =
        let axis = Vector3.Normalize(b - a)
        let reference = if abs axis.Z > 0.9f then Vector3.UnitX else Vector3.UnitZ
        let u = Vector3.Normalize(Vector3.Cross(axis, reference))
        let v = Vector3.Cross(axis, u)
        let run = Vector3.Distance(a, b)
        let first = uint32 vertices.Count

        for i in 0..sides do
            let angle = 2.0f * MathF.PI * float32 i / float32 sides
            let normal = u * MathF.Cos angle + v * MathF.Sin angle
            let around = angle * radius
            this.Add(material, a + normal * radius, normal, Vector2(around, 0.0f)) |> ignore
            this.Add(material, b + normal * radius, normal, Vector2(around, run)) |> ignore

        for i in 0 .. sides - 1 do
            let at = first + uint32 (2 * i)
            indices.AddRange [| at; at + 1u; at + 3u; at; at + 3u; at + 2u |]
