namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open Fenix.Gpu
open Fenix.Engine.Core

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
        people: StandLevels,
        seats: StandLevels,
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
                let people, crowdIndices = StandDetail.people crowdData
                let seats, kitIndices = StandDetail.seats kit seatPiece

                ViewerSystems.uploadMesh gpu ("stadium kit", kit.Vertices, kitIndices)
                |> Result.bind (fun mesh ->
                    match mesh with
                    | Some mesh ->
                        ViewerSystems.uploadMesh gpu ("stadium crowd", crowdData.Vertices, crowdIndices)
                        |> Result.bind (fun crowd ->
                            match crowd with
                            | Some crowd ->
                                Ok(new StadiumSystem(gpu, kit, mesh, crowd, people, seats, instances, seatPiece))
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
                    let solid, leaves = uint32 next.Solid, uint32 next.Leaves

                    [ for first, count, layer in
                          [ 0u, solid, GroundLayer
                            solid, leaves - solid, SceneLayer
                            leaves, mesh.IndexCount - leaves, LeafLayer ] do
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
                    (ValueSome
                        { SeatPiece = seatPiece
                          Seats = seats
                          People = people
                          PixelsPerMetre =
                            DetailLevel.pixelsPerMetre scene.Camera.PictureHeight scene.Camera.FieldOfView 1.0f })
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
                    let range = people.Ranges[batch.Lod][batch.Variant]

                    opaqueScratch.Add
                        { Mesh = crowdMesh
                          FirstIndex = range.First
                          IndexCount = range.Count
                          FirstInstance = batch.FirstInstance
                          InstanceCount = batch.InstanceCount
                          Shadow = NoShadow
                          Layer = CrowdLayer }

                for i = 0 to kitScratch.Count - 1 do
                    let batch = kitScratch[i]

                    if batch.Piece = seatPiece then
                        let range = seats.Ranges[batch.Lod][0]
                        opaqueScratch.Add(kitDraw range batch NoShadow SceneLayer)
                    elif batch.Piece <> goalNetPiece then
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
