namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open System.Runtime.InteropServices
open Fenix.Engine.Core

[<RequireQualifiedAccess>]
type StadiumSurface =
    | Plain = 0
    | TurfLight = 1
    | TurfDark = 2
    | TurfRunoff = 3
    | MatchBall = 7
    /// Untextured kit materials: roughness and metallic travel in Joints.xy because kit meshes are never skinned.
    | KitFlat = 32
    /// Broadcast LED panels; Joints.xy carries the panel size in metres so the pixel grid stays physical.
    | KitLed = 33
    /// GPU-instanced stadium spectators sharing the seat instance buffer.
    | Crowd = 34
    /// Walls of the surrounding streets: uv counts window bays and storeys, Joints is StadiumMesh.MarkFacade's.
    | Facade = 35
    /// Tree crowns, whose outline the shader breaks into leaves.
    | Foliage = 36
    /// The glass of a floodlight, which shines at night.
    | KitLamp = 37
    /// Kit materials sampled from the kit texture arrays: from here on, one number for each of `KitLayers.all`.
    | KitTextured = 64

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
/// loaded from `crowd.bin` (ChunkFile FECRWD02, written by Tools/MatchViewer3D/StadiumKit/author_crowd.py). Uv.x encodes
/// body part (0 shirt, 1 trousers, 2 skin, 3 hair), Uv.y height AO, and Joints.x encodes the variant index (0 male,
/// 1 female) for GPU instance filtering.
module CrowdMesh =
    let instancedRoot = 0xfffffffeu
    let private magic = "FECRWD02"
    let private contentVersion = 1u

    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type CrowdVariant =
        { Lod0First: uint32
          Lod0Count: uint32
          Lod1First: uint32
          Lod1Count: uint32
          Lod2First: uint32
          Lod2Count: uint32 }

    /// One authored vertex as stored in the VERT chunk: 36 bytes, no padding.
    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type CrowdRawVertex =
        { Px: float32
          Py: float32
          Pz: float32
          Nx: float32
          Ny: float32
          Nz: float32
          U: float32
          V: float32
          Surface: uint32 }

    type CrowdMeshData =
        { Vertices: GpuVertex array
          Indices: uint32 array
          Variants: CrowdVariant array }

    let private readChunks (path: string) (file: ChunkFile) =
        match
            ChunkFile.array<CrowdVariant> path "VARS" file,
            ChunkFile.array<CrowdRawVertex> path "VERT" file,
            ChunkFile.array<uint32> path "INDX" file
        with
        | Ok variants, Ok vertices, Ok indices -> Ok(variants, vertices, indices)
        | Error error, _, _
        | _, Error error, _
        | _, _, Error error -> Error(AssetError.describe error)

    let private validate
        (path: string)
        (variants: CrowdVariant array)
        (raw: CrowdRawVertex array)
        (indices: uint32 array)
        =
        let invalid message =
            Error(AssetError.describe (AssetInvalid(path, message)))

        let lodInside first count =
            count % 3u = 0u && uint64 first + uint64 count <= uint64 indices.Length

        if indices.Length % 3 <> 0 then
            invalid $"its {indices.Length} indices are not whole triangles"
        elif indices |> Array.exists (fun index -> uint64 index >= uint64 raw.Length) then
            invalid $"an index addresses a vertex beyond the {raw.Length} vertices"
        elif
            variants
            |> Array.exists (fun v ->
                not (
                    lodInside v.Lod0First v.Lod0Count
                    && lodInside v.Lod1First v.Lod1Count
                    && lodInside v.Lod2First v.Lod2Count
                ))
        then
            invalid "a variant's LOD range lies outside the index buffer or is not whole triangles"
        else
            let vertices =
                raw
                |> Array.map (fun v ->
                    { Position = Vector3(v.Px, v.Py, v.Pz)
                      Normal = Vector3(v.Nx, v.Ny, v.Nz)
                      Color = Vector4.One
                      Uv = Vector2(v.U, v.V)
                      RootIndex = instancedRoot
                      Joints = Vector4.Zero
                      Weights = Vector4.Zero
                      Surface = v.Surface })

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

    let load (path: string) : Result<CrowdMeshData, string> =
        try
            AssetFile.readChunks path magic contentVersion
            |> Result.mapError AssetError.describe
            |> Result.bind (readChunks path)
            |> Result.bind (fun (variants, raw, indices) -> validate path variants raw indices)
        with ex ->
            Error $"failed to read crowd mesh {path}: {ex.Message}"
