namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open Fenix.Gpu

/// The procedural home ground: the kit mesh is uploaded once, the generated stands and instance table are replaced
/// whenever the identity changes, and every frame each cluster picks its level of detail from the camera.
[<Sealed>]
type StadiumSystem
    private
    (
        gpu: GpuDevice,
        kit: StadiumKitData,
        kitMesh: GpuMesh,
        crowdMesh: GpuMesh,
        crowdData: CrowdMesh.CrowdMeshData,
        instances: GpuBuffer,
        seatPiece: int
    ) =
    let mutable generated: GpuMesh option = None
    let mutable build: StadiumBuild option = None
    let mutable staticDraws: Draw<GpuMesh> list = []
    let kitScratch = ResizeArray<KitBatch>(512)
    let crowdScratch = ResizeArray<CrowdBatch>(1024)
    let opaqueScratch = ResizeArray<Draw<GpuMesh>>(1536)
    let blendedScratch = ResizeArray<Draw<GpuMesh>>(128)
    let mutable disposed = false
    // Goal nets are simulated and drawn dynamically by GoalNetSystem (wind + ball/player impact).
    let goalNetPiece = StadiumKit.pieceIndex kit "goal_net" |> Option.defaultValue -1

    let release (mesh: GpuMesh) =
        (mesh.Vertices :> IDisposable).Dispose()
        (mesh.Indices :> IDisposable).Dispose()

    let kitDraw (range: KitRange) (batch: KitBatch) shadow layer =
        { Mesh = kitMesh
          FirstIndex = range.First
          IndexCount = range.Count
          FirstInstance = batch.FirstInstance
          InstanceCount = batch.InstanceCount
          Shadow = shadow
          Layer = layer }

    static member Create(gpu: GpuDevice, kit: StadiumKitData, instances: GpuBuffer) =
        match StadiumKit.pieceIndex kit "seat" with
        | None -> Error(CreationFailed("the stadium kit has no seat piece", ""))
        | Some seatPiece ->
            let crowdPath =
                System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer", "crowd.bin")

            match CrowdMesh.load crowdPath with
            | Error message -> Error(CreationFailed(message, ""))
            | Ok crowdData ->
                ViewerSystems.uploadMesh gpu ("stadium kit", kit.Vertices, kit.Indices)
                |> Result.bind (fun mesh ->
                    match mesh with
                    | Some mesh ->
                        ViewerSystems.uploadMesh gpu ("stadium crowd", crowdData.Vertices, crowdData.Indices)
                        |> Result.bind (fun crowd ->
                            match crowd with
                            | Some crowd ->
                                Ok(new StadiumSystem(gpu, kit, mesh, crowd, crowdData, instances, seatPiece))
                            | None ->
                                (mesh.Vertices :> IDisposable).Dispose()
                                (mesh.Indices :> IDisposable).Dispose()
                                Error(CreationFailed("the stadium crowd has no triangles", "")))
                    | None -> Error(CreationFailed("the stadium kit has no triangles", "")))

    member _.Build = build

    /// Replaces the ground. The caller must re-render the static shadow cache, which still holds the old stands.
    member _.Rebuild(next: StadiumBuild) : Result<unit, GpuError> =
        ViewerSystems.uploadMesh gpu ("generated stadium", next.Vertices, next.Indices)
        |> Result.map (fun mesh ->
            generated |> Option.iter release
            generated <- mesh
            build <- Some next
            instances.Write(ReadOnlySpan next.Instances)

            let ground =
                mesh
                |> Option.toList
                |> List.collect (fun mesh ->
                    let leaves = uint32 next.Leaves

                    [ for first, count, layer in
                          [ 0u, leaves, SceneLayer; leaves, mesh.IndexCount - leaves, CutoutLayer ] do
                          if count > 0u then
                              { Mesh = mesh
                                FirstIndex = first
                                IndexCount = count
                                FirstInstance = 0u
                                InstanceCount = 1u
                                Shadow = StaticCaster
                                Layer = layer } ])

            let shadows =
                StadiumGeometry.shadowBatches kit next seatPiece
                |> Array.choose (fun batch ->
                    let range = kit.Pieces[batch.Piece].Lods[batch.Lod].Opaque

                    if range.Count = 0u then
                        None
                    else
                        Some(kitDraw range batch StaticCaster ShadowOnlyLayer))
                |> List.ofArray

            staticDraws <- ground @ shadows
            opaqueScratch.Clear()
            blendedScratch.Clear())

    interface IViewerSystem with
        member _.Update(scene: FootballEngine.Client.Match3D.SceneFrame) =
            match build with
            | None -> ()
            | Some current ->
                StadiumGeometry.collectBatches
                    kit
                    current
                    seatPiece
                    scene.Camera.Position
                    scene.Camera.ViewProjection
                    kitScratch
                    crowdScratch

                opaqueScratch.Clear()
                blendedScratch.Clear()

                // The people hide their seats and the seats their steps, so each pixel is lit once: people, seats, steps.
                // Pre-partitioned occupied crowd draws: zero empty seats and zero mismatched variants reach the GPU.
                for i = 0 to crowdScratch.Count - 1 do
                    let batch = crowdScratch[i]
                    let variant = crowdData.Variants[batch.Variant]

                    let first, count =
                        if batch.Lod = 0 then variant.Lod0First, variant.Lod0Count
                        elif batch.Lod = 1 then variant.Lod1First, variant.Lod1Count
                        else variant.Lod2First, variant.Lod2Count

                    if count > 0u then
                        opaqueScratch.Add
                            { Mesh = crowdMesh
                              FirstIndex = first
                              IndexCount = count
                              FirstInstance = batch.FirstInstance
                              InstanceCount = batch.InstanceCount
                              Shadow = NoShadow
                              Layer = SceneLayer }

                for i = 0 to kitScratch.Count - 1 do
                    let batch = kitScratch[i]

                    if batch.Piece <> goalNetPiece then
                        let lod = kit.Pieces[batch.Piece].Lods[batch.Lod]

                        if lod.Opaque.Count > 0u then
                            opaqueScratch.Add(kitDraw lod.Opaque batch NoShadow SceneLayer)

                        // Blended batches are not depth-sorted: kit glazing rarely overlaps other glazing on screen,
                        // and the premultiplied blend keeps any residual ordering error to a faint tint difference.
                        if lod.Blended.Count > 0u then
                            blendedScratch.Add(kitDraw lod.Blended batch NoShadow BlendedLayer)

        member _.Collect target =
            target.AddRange opaqueScratch

            for draw in staticDraws do
                target.Add draw

            target.AddRange blendedScratch

    interface IDisposable with
        member _.Dispose() =
            if not disposed then
                disposed <- true
                generated |> Option.iter release
                release crowdMesh
                release kitMesh
