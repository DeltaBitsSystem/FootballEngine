namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open Fenix.Gpu
open Fenix.Engine.Core

type GpuMesh =
    { Name: string
      Vertices: GpuBuffer
      Indices: GpuBuffer
      IndexCount: uint32 }

/// A game-specific producer of scene content: it owns its GPU meshes, refreshes per-frame data from the pure
/// scene and states what it draws. Stadium, crowd and weather each become one of these.
type IViewerSystem =
    inherit IDisposable
    abstract Update: FootballEngine.Client.Match3D.SceneFrame -> unit
    /// Appends this frame's draws to the renderer's reused list, so composing a frame allocates no list.
    abstract Collect: ResizeArray<Draw<GpuMesh>> -> unit

/// Meshes whose motion comes entirely from the shared root/joint tables need no per-system update.
[<Sealed>]
type MeshSystem(meshes: GpuMesh list, instances: uint32, shadow: ShadowCasting, layer: DrawLayer) =
    let draws =
        meshes
        |> List.map (fun mesh ->
            { Mesh = mesh
              FirstIndex = 0u
              IndexCount = mesh.IndexCount
              FirstInstance = 0u
              InstanceCount = instances
              Shadow = shadow
              Layer = layer })

    let mutable disposed = false

    interface IViewerSystem with
        member _.Update _ = ()

        member _.Collect target =
            for draw in draws do
                target.Add draw

    interface IDisposable with
        member _.Dispose() =
            if not disposed then
                disposed <- true

                for mesh in meshes do
                    (mesh.Vertices :> IDisposable).Dispose()
                    (mesh.Indices :> IDisposable).Dispose()

/// A squad (or the officials) on one athlete mesh. Every part is drawn only for the roots whose look chose it, as finely
/// as each one's size in the picture asks for, in runs of consecutive roots that agree on both. The nine haircuts a
/// player does not wear are never fetched, skinned or rasterised in any pass.
[<Sealed>]
type AthleteSystem(mesh: GpuMesh, details: CharacterDetail[], firstRoot: int, roots: int) =
    let errors = details |> Array.map _.Error
    let parts = details[0].PartRanges.Length
    let isBase part = details[0].PartRanges[part].Part = 0
    let levels = Array.create roots 0
    let draws = ResizeArray<Draw<GpuMesh>>()
    let mutable chosen = Array.empty<int[]>
    let mutable stale = true
    let mutable disposed = false

    let wears root part =
        isBase part
        || (root < chosen.Length
            && Array.contains details[0].PartRanges[part].Part chosen[root])

    let addRun part start length =
        let level = levels[start]
        let unseen = level = AthleteDetail.unseen
        let range = details[if unseen then details.Length - 1 else level].PartRanges[part]

        if range.IndexCount > 0u then
            draws.Add
                { Mesh = mesh
                  FirstIndex = range.FirstIndex
                  IndexCount = range.IndexCount
                  FirstInstance = uint32 start
                  InstanceCount = uint32 length
                  Shadow = DynamicCaster
                  Layer =
                    if unseen then ShadowOnlyLayer
                    elif isBase part then SceneLayer
                    else CutoutLayer }

    let rebuild () =
        draws.Clear()

        for part in 0 .. parts - 1 do
            let mutable start = 0

            while start < roots do
                if levels[start] <> AthleteDetail.absent && wears start part then
                    let mutable stop = start + 1

                    while stop < roots && levels[stop] = levels[start] && wears stop part do
                        stop <- stop + 1

                    addRun part start (stop - start)
                    start <- stop
                else
                    start <- start + 1

        stale <- false

    /// The parts each root wears, by root order from this system's first root; roots past the array wear none.
    member _.SetParts(worn: int[][]) =
        chosen <- worn
        stale <- true

    interface IViewerSystem with
        member _.Update scene =
            let frustum = Frustum.fromViewProjection scene.Camera.ViewProjection

            for root in 0 .. roots - 1 do
                let level =
                    AthleteDetail.choose errors scene.Camera frustum scene.RootTransforms[firstRoot + root]

                if level <> levels[root] then
                    levels[root] <- level
                    stale <- true

        member _.Collect target =
            if stale then
                rebuild ()

            target.AddRange draws

    interface IDisposable with
        member _.Dispose() =
            if not disposed then
                disposed <- true
                (mesh.Vertices :> IDisposable).Dispose()
                (mesh.Indices :> IDisposable).Dispose()

module ViewerSystems =
    let uploadMesh (gpu: GpuDevice) (name: string, vertices: GpuVertex[], indices: uint32[]) =
        if indices.Length = 0 then
            Ok None
        else
            Gpu.attempt (fun () ->
                let vertexBuffer =
                    gpu.CreateBufferWithData(
                        $"{name} vertices",
                        (BufferUsage.Vertex ||| BufferUsage.CopyDst),
                        ReadOnlySpan vertices
                    )

                try
                    let indexBuffer =
                        gpu.CreateBufferWithData(
                            $"{name} indices",
                            (BufferUsage.Index ||| BufferUsage.CopyDst),
                            ReadOnlySpan indices
                        )

                    Some
                        { Name = name
                          Vertices = vertexBuffer
                          Indices = indexBuffer
                          IndexCount = uint32 indices.Length }
                with _ ->
                    (vertexBuffer :> IDisposable).Dispose()
                    reraise ())

    let private meshSystem gpu batches instances shadow layer : Result<IViewerSystem, GpuError> =
        let created = ResizeArray<GpuMesh>()

        let release () =
            for mesh in created do
                (mesh.Vertices :> IDisposable).Dispose()
                (mesh.Indices :> IDisposable).Dispose()

        let rec upload remaining =
            match remaining with
            | [] -> Ok(new MeshSystem(List.ofSeq created, instances, shadow, layer) :> IViewerSystem)
            | batch :: rest ->
                match uploadMesh gpu batch with
                | Ok(Some mesh) ->
                    created.Add mesh
                    upload rest
                | Ok None -> upload rest
                | Error error ->
                    release ()
                    Error error

        upload batches

    let ball gpu =
        let mesh = MatchBallMesh.create MatchBallMesh.radius
        meshSystem gpu [ mesh.MaterialName, mesh.Vertices, mesh.Indices ] 1u DynamicCaster SceneLayer

    let private athletes gpu (character: CharacterAssetData) name (firstRoot: int) (roots: int) =
        let batch = character.Batches[0]

        let vertices =
            batch.Vertices
            |> Array.map (fun vertex ->
                { vertex with
                    RootIndex = uint32 firstRoot })

        match uploadMesh gpu (name, vertices, character.DetailIndices) with
        | Error error -> Error error
        | Ok None -> Error(CreationFailed(name, ""))
        | Ok(Some mesh) -> Ok(new AthleteSystem(mesh, character.Details, firstRoot, roots))

    /// Both squads share one mesh; the shader picks each player's root and dress slot by instance.
    let players context character =
        athletes context character "FE players" 0 SceneRoot.playerCount

    /// The officials are the same athlete; their copy of the mesh starts at their roots.
    let officials context character =
        athletes context character "FE officials" SceneRoot.officialFirst SceneRoot.officialCount

    let private carrierMarkerMesh () =
        let vertices = ResizeArray<GpuVertex>()
        let indices = ResizeArray<uint32>()
        // Below the white of the lines: a brighter, wider ring outshone the player it points at from a low camera.
        let ringColor = Vector4(0.62f, 0.70f, 0.66f, 1.0f)
        let markerColor = Vector4(0.12f, 1.0f, 0.42f, 1.0f)
        let ringNormal = Vector3.UnitY
        let markerNormal = Vector3.Normalize(Vector3(-0.38f, 0.88f, 0.28f))

        let addVertex (position: Vector3) (normal: Vector3) (color: Vector4) =
            let index = uint32 vertices.Count

            vertices.Add
                { Position = position
                  Normal = normal
                  Color = color
                  Uv = Vector2.Zero
                  RootIndex = uint32 SceneRoot.carrierMarker
                  Joints = Vector4.Zero
                  Weights = Vector4.Zero
                  Surface = uint32 StadiumSurface.Plain }

            index

        let ringSegments = 40

        for segment in 0..ringSegments do
            let angle = 2.0f * MathF.PI * float32 segment / float32 ringSegments
            let x = MathF.Cos(angle)
            let z = MathF.Sin(angle)
            addVertex (Vector3(0.88f * x, 0.035f, 0.88f * z)) ringNormal ringColor |> ignore
            addVertex (Vector3(0.80f * x, 0.035f, 0.80f * z)) ringNormal ringColor |> ignore

        for segment in 0 .. ringSegments - 1 do
            let outer = uint32 (segment * 2)
            let inner = outer + 1u
            let nextOuter = outer + 2u
            let nextInner = outer + 3u
            indices.Add outer
            indices.Add inner
            indices.Add nextOuter
            indices.Add nextOuter
            indices.Add inner
            indices.Add nextInner

        let arrowLeft = addVertex (Vector3(-0.38f, 2.65f, 0.04f)) markerNormal markerColor
        let arrowRight = addVertex (Vector3(0.38f, 2.65f, 0.04f)) markerNormal markerColor
        let arrowTip = addVertex (Vector3(0.0f, 2.08f, 0.04f)) markerNormal markerColor
        indices.Add arrowLeft
        indices.Add arrowRight
        indices.Add arrowTip
        "ball-carrier focus marker", vertices.ToArray(), indices.ToArray()

    // Selection rings are presentation annotations, not physical occluders, so they cast no shadow.
    let carrierMarker context =
        meshSystem context [ carrierMarkerMesh () ] 1u NoShadow OverlayLayer

    let encode (pass: RenderPass) (draw: Draw<GpuMesh>) =
        pass.SetVertexBuffer(0, draw.Mesh.Vertices)
        pass.SetIndexBuffer(draw.Mesh.Indices, IndexFormat.Uint32)

        pass.DrawIndexed(int draw.IndexCount, int draw.InstanceCount, int draw.FirstIndex, 0, int draw.FirstInstance)
