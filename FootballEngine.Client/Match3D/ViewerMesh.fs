namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open System.Runtime.InteropServices

[<RequireQualifiedAccess>]
type StadiumSurface =
    | Plain = 0
    | TurfLight = 1
    | TurfDark = 2
    | TurfRunoff = 3
    | MatchBall = 7
    /// Kit materials sampled from the kit texture arrays: the layer is `surface - KitTextured`.
    | KitTextured = 16
    /// Untextured kit materials: roughness and metallic travel in Joints.xy because kit meshes are never skinned.
    | KitFlat = 32
    /// Broadcast LED panels; Joints.xy carries the panel size in metres so the pixel grid stays physical.
    | KitLed = 33
    /// GPU-instanced stadium spectators sharing the seat instance buffer.
    | Crowd = 34

[<Struct; StructLayout(LayoutKind.Sequential)>]
type GpuVertex =
    { Position: Vector3
      Normal: Vector3
      Color: Vector4
      Uv: Vector2
      RootIndex: uint32
      Joints: Vector4
      Weights: Vector4
      Surface: uint32 }

type DynamicMeshBatchData =
    { MaterialName: string
      Vertices: GpuVertex array
      Indices: uint32 array }

module MatchBallMesh =
    /// A size-5 ball: the simulation reports the centre height, so the mesh radius lifts it onto the turf.
    let radius = 0.11f

    let create (radius: float32) : DynamicMeshBatchData =
        // Fine enough that the outline stays round in the closest replay lens.
        let latitudeCount, longitudeCount = 32, 64

        let vertices =
            [| for latitude in 0..latitudeCount do
                   let v = float32 latitude / float32 latitudeCount
                   let theta = v * MathF.PI

                   for longitude in 0..longitudeCount do
                       let u = float32 longitude / float32 longitudeCount
                       let phi = u * MathF.PI * 2.0f

                       let normal =
                           Vector3(
                               MathF.Sin(theta) * MathF.Cos(phi),
                               MathF.Cos(theta),
                               MathF.Sin(theta) * MathF.Sin(phi)
                           )

                       yield
                           { Position = normal * radius
                             Normal = normal
                             Color = Vector4.One
                             Uv = Vector2(u, v)
                             RootIndex = 22u
                             Joints = Vector4.Zero
                             Weights = Vector4.Zero
                             Surface = uint32 StadiumSurface.MatchBall } |]

        let indices =
            [| for latitude in 0 .. latitudeCount - 1 do
                   for longitude in 0 .. longitudeCount - 1 do
                       let a = uint32 (latitude * (longitudeCount + 1) + longitude)
                       let b = a + uint32 (longitudeCount + 1)

                       if latitude > 0 then
                           yield! [| a; b; a + 1u |]

                       if latitude < latitudeCount - 1 then
                           yield! [| a + 1u; b; b + 1u |] |]

        { MaterialName = "FE match ball | procedural panel leather"
          Vertices = vertices
          Indices = indices }

/// Seated human stadium crowd meshes (male and female anatomical variants authored from player.glb in Blender)
/// loaded from `crowd.bin` (FECRWD01). Uv.x encodes body part (0 shirt, 1 trousers, 2 skin, 3 hair), Uv.y height AO,
/// and Joints.x encodes the variant index (0 male, 1 female) for GPU instance filtering.
module CrowdMesh =
    let instancedRoot = 0xfffffffeu

    [<Struct>]
    type CrowdVariant =
        { Lod0First: uint32
          Lod0Count: uint32
          Lod1First: uint32
          Lod1Count: uint32
          Lod2First: uint32
          Lod2Count: uint32 }

    type CrowdMeshData =
        { Vertices: GpuVertex array
          Indices: uint32 array
          Variants: CrowdVariant array }

    let load (path: string) : Result<CrowdMeshData, string> =
        if not (System.IO.File.Exists path) then
            Error $"crowd mesh asset not found: {path}"
        else
            try
                let bytes = System.IO.File.ReadAllBytes path
                use stream = new System.IO.MemoryStream(bytes, false)
                use reader = new System.IO.BinaryReader(stream)
                let magic = System.Text.Encoding.ASCII.GetString(reader.ReadBytes 8)

                if magic <> "FECRWD01" then
                    Error $"invalid crowd mesh header: {magic}"
                else
                    let version = reader.ReadUInt32()

                    if version <> 3u then
                        Error $"unsupported crowd mesh version: {version}"
                    else
                        let variantCount = int (reader.ReadUInt32())
                        let vertexCount = int (reader.ReadUInt32())
                        let indexCount = int (reader.ReadUInt32())

                        let variants =
                            Array.init variantCount (fun _ ->
                                { Lod0First = reader.ReadUInt32()
                                  Lod0Count = reader.ReadUInt32()
                                  Lod1First = reader.ReadUInt32()
                                  Lod1Count = reader.ReadUInt32()
                                  Lod2First = reader.ReadUInt32()
                                  Lod2Count = reader.ReadUInt32() })

                        let vertices =
                            Array.init vertexCount (fun _ ->
                                let px = reader.ReadSingle()
                                let py = reader.ReadSingle()
                                let pz = reader.ReadSingle()
                                let nx = reader.ReadSingle()
                                let ny = reader.ReadSingle()
                                let nz = reader.ReadSingle()
                                let u = reader.ReadSingle()
                                let v = reader.ReadSingle()
                                let matId = reader.ReadUInt32()

                                { Position = Vector3(px, py, pz)
                                  Normal = Vector3(nx, ny, nz)
                                  Color = Vector4.One
                                  Uv = Vector2(u, v)
                                  RootIndex = instancedRoot
                                  Joints = Vector4.Zero
                                  Weights = Vector4.Zero
                                  Surface = matId })

                        let indices = Array.init indexCount (fun _ -> reader.ReadUInt32())

                        // Tag each vertex with its owning variant index in Joints.X so the vertex shader filters by gender.
                        for vi = 0 to variants.Length - 1 do
                            let v = variants[vi]
                            let tag = Vector4(float32 vi, 0.0f, 0.0f, 0.0f)

                            let mark first count =
                                for k = int first to int first + int count - 1 do
                                    let idx = int indices[k]
                                    vertices[idx] <- { vertices[idx] with Joints = tag }

                            mark v.Lod0First v.Lod0Count
                            mark v.Lod1First v.Lod1Count
                            mark v.Lod2First v.Lod2Count

                        Ok
                            { Vertices = vertices
                              Indices = indices
                              Variants = variants }
            with ex ->
                Error $"failed to read crowd mesh {path}: {ex.Message}"
