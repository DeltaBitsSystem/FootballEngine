#nowarn "9"

namespace FootballEngine.Client.Match3D

open System
open System.Collections.Generic
open System.Collections.Concurrent
open System.Numerics
open System.Runtime.InteropServices
open System.Threading
open Fenix.Core
open Fenix.Gpu
open Microsoft.FSharp.NativeInterop
open FootballEngine
open FootballEngine.Domain

/// Who sits for a portrait. The same id, build and look give the face the match draws.
type Sitter =
    {
        Id: PlayerId
        Physique: PlayerPhysique
        Look: PlayerLook
        /// Linear, as the dress buffer holds them.
        Shirt: Vector3
        Trim: Vector3
    }

[<Struct; StructLayout(LayoutKind.Sequential)>]
type private HeadVertex =
    { Position: Vector3
      Normal: uint32
      Uv: Vector2
      Surface: uint32 }

/// Draws head and shoulders with the match's own bodies, atlas and palettes, several sitters to a sheet.
[<Sealed>]
type PortraitStudio(gpu: GpuDevice, character: CharacterAssetData, side: int) =
    static let columns = 4

    /// What lies below the collarbones is outside every portrait.
    static let lowest = 1.34f
    static let sitterVectors = 12
    static let fieldOfView = 0.142f
    /// Metres from the eyes to the lens: long enough not to swell the nose.
    static let distance = 2.55f
    static let turn = 0.34f

    let owner = new GpuOwner()
    let batch = character.Batches[0]

    // The atlas holds the whole body at 4096; a face is under a tenth of it, so the second level is already finer than
    // the portrait and a quarter of the memory.
    let firstLevel = min 1 (character.Albedo.Levels.Length - 1)

    let texture label format (data: CharacterTextureData) =
        let levels = data.Levels[firstLevel..]

        let created =
            owner.Own(
                gpu.CreateTexture(
                    TextureSpec.create
                        label
                        levels[0].Width
                        levels[0].Height
                        format
                        (TextureUsage.TextureBinding ||| TextureUsage.CopyDst)
                    |> TextureSpec.withMips levels.Length
                )
            )

        levels
        |> Array.iteri (fun level mip ->
            created.Write(
                { MipLevel = level
                  X = 0
                  Y = 0
                  Layer = 0
                  Width = mip.Width
                  Height = mip.Height
                  Layers = 1 },
                mip.Width * 4,
                ReadOnlySpan mip.Pixels
            ))

        created

    let albedo = texture "portrait albedo" TextureFormat.RGBA8UnormSrgb character.Albedo

    let detail =
        texture "portrait detail" TextureFormat.RGBA8Unorm character.NormalRoughness

    let sampler = owner.Own(gpu.CreateSampler("portrait", SamplerSpec.linearClamp))

    /// The vertices above the collarbones, and each part's triangles among them.
    let kept, partIndices =
        let kept = ResizeArray<int>()
        let place = Dictionary<uint32, uint32>()

        let indexOf vertex =
            match place.TryGetValue vertex with
            | true, index -> index
            | _ ->
                let index = uint32 kept.Count
                place.Add(vertex, index)
                kept.Add(int vertex)
                index

        let parts = Dictionary<int, uint32[]>()

        for range in character.PartRanges do
            let indices = ResizeArray<uint32>()
            let first = int range.FirstIndex

            for triangle in first..3 .. first + int range.IndexCount - 3 do
                let corners = batch.Indices[triangle .. triangle + 2]

                if
                    corners
                    |> Array.exists (fun index -> batch.Vertices[int index].Position.Y > lowest)
                then
                    for corner in corners do
                        indices.Add(indexOf corner)

            parts[range.Part] <- indices.ToArray()

        kept.ToArray(), parts

    let eyes =
        kept
        |> Array.indexed
        |> Array.filter (fun (_, vertex) -> batch.Vertices[vertex].Surface = uint32 AthleteMaterial.Eyes)
        |> Array.map snd

    let shader =
        owner.Own(
            match ViewerShaders.build gpu "Portrait" [ "AthleteConstants", AthleteMaterial.shaderConstants ] with
            | Ok shader -> shader
            | Error error -> raise (GpuException error)
        )

    let layout =
        owner.Own(
            gpu.CreateBindGroupLayout(
                "portrait",
                [| BindGroupLayouts.uniform
                       0u
                       (ShaderStage.Vertex ||| ShaderStage.Fragment)
                       (uint64 (sitterVectors * sizeof<Vector4>))
                   BindGroupLayouts.texture2d 1u ShaderStage.Fragment
                   BindGroupLayouts.texture2d 2u ShaderStage.Fragment
                   BindGroupLayouts.sampler 3u ShaderStage.Fragment |]
            )
        )

    let samples = 4

    let pipeline =
        owner.Own(
            gpu.CreateRenderPipeline(
                RenderPipelineSpec.create
                    "portrait"
                    (owner.Own(gpu.CreatePipelineLayout("portrait", [| layout |])))
                    shader
                    "portraitVs"
                    "portraitFs"
                    TextureFormat.RGBA8UnormSrgb
                |> RenderPipelineSpec.withVertexBuffers
                    [| VertexBufferSpec.perVertex
                           [ VertexFormat.Float32x3
                             VertexFormat.Uint32
                             VertexFormat.Float32x2
                             VertexFormat.Uint32 ] |]
                |> RenderPipelineSpec.withDepth (
                    DepthStencilSpec.depth TextureFormat.Depth32Float true CompareFunction.Less
                )
                |> RenderPipelineSpec.withSamples samples
            )
        )

    let sheetSide = side * columns

    let sheet format usage sampleCount label =
        owner.Own(
            gpu.CreateTexture(
                TextureSpec.create label sheetSide sheetSide format usage
                |> TextureSpec.withSamples sampleCount
            )
        )

    let colour =
        sheet TextureFormat.RGBA8UnormSrgb TextureUsage.RenderAttachment samples "portrait samples"

    let depth =
        sheet TextureFormat.Depth32Float TextureUsage.RenderAttachment samples "portrait depth"

    let resolved =
        sheet TextureFormat.RGBA8UnormSrgb (TextureUsage.RenderAttachment ||| TextureUsage.CopySrc) 1 "portrait sheet"

    let toLinear =
        Array.init 256 (fun value ->
            let c = float32 value / 255.0f

            if c <= 0.04045f then
                c / 12.92f
            else
                MathF.Pow((c + 0.055f) / 1.055f, 2.4f))

    let toSrgb (value: float32) =
        let value = Math.Clamp(value, 0.0f, 1.0f)

        let coded =
            if value <= 0.0031308f then
                value * 12.92f
            else
                1.055f * MathF.Pow(value, 1.0f / 2.4f) - 0.055f

        byte (coded * 255.0f + 0.5f)

    // The samples resolve over nothing, so an edge comes back mixed with black; the page expects its own colour.
    let cut (pixels: byte[]) slot : ImageData =
        let left, top = slot % columns * side, slot / columns * side
        let image = Array.zeroCreate<byte> (side * side * 4)

        for y = 0 to side - 1 do
            for x = 0 to side - 1 do
                let source = ((top + y) * sheetSide + left + x) * 4
                let target = (y * side + x) * 4
                let alpha = pixels[source + 3]
                image[target + 3] <- alpha

                if alpha = 255uy then
                    Array.blit pixels source image target 3
                elif alpha > 0uy then
                    for channel = 0 to 2 do
                        image[target + channel] <-
                            toSrgb (toLinear[int pixels[source + channel]] * 255.0f / float32 alpha)

        { Width = side
          Height = side
          Pixels = image }

    let uniform (sitter: Sitter) (body: AthleteBody) =
        let dress = character.Dress

        let centre =
            let sum =
                eyes
                |> Array.fold (fun sum vertex -> sum + body.Vertices[vertex].Position) Vector3.Zero

            sum / float32 (max 1 eyes.Length)

        // A little below the eyes, so the picture holds the hair above and the collar below.
        let target = Vector3(0.0f, centre.Y - 0.008f, centre.Z - 0.06f)

        let eye = target + Vector3(MathF.Sin turn, 0.02f, MathF.Cos turn) * distance

        let camera =
            Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY)
            * Matrix4x4.CreatePerspectiveFieldOfView(fieldOfView, 1.0f, 0.5f, 6.0f)

        let skin =
            dress.SkinTones[Math.Clamp(sitter.Look.SkinTone, PlayerLook.LightestSkin, PlayerLook.DarkestSkin)
                            - 1]

        let beard = dress.Beards[sitter.Look.BeardStyle]

        [| Vector4(camera.M11, camera.M12, camera.M13, camera.M14)
           Vector4(camera.M21, camera.M22, camera.M23, camera.M24)
           Vector4(camera.M31, camera.M32, camera.M33, camera.M34)
           Vector4(camera.M41, camera.M42, camera.M43, camera.M44)
           Vector4(eye, 1.0f)
           Vector4(skin, 1.0f)
           Vector4(dress.HairColours[sitter.Look.HairColour], beard.Threshold)
           Vector4(dress.FlushTint, beard.Shadow)
           Vector4(dress.BeardEdge, dress.BeardCover, dress.BrowStrength, 0.0f)
           Vector4(sitter.Shirt, 1.0f)
           Vector4(sitter.Trim, 1.0f)
           Vector4(0.0f, centre.Y - 0.115f, 0.0f, 0.0f) |]

    static member SheetSize = columns * columns

    /// At most `SheetSize` sitters; the images come back in their order, with straight alpha around the head.
    member _.Draw(sitters: Sitter[]) : ImageData[] =
        let sitters = Array.truncate PortraitStudio.SheetSize sitters

        let bodies =
            sitters
            |> Array.Parallel.map (fun sitter ->
                AthleteShape.build character.Shapes character.Surface character.Rig sitter.Id sitter.Physique)

        use frame = new GpuOwner()
        use encoder = GpuEncoder.Create(gpu, "portraits")

        let pass =
            encoder.BeginRenderPass(
                "portrait",
                ColorAttachment.resolve colour.View resolved.View (ClearColor(0.0, 0.0, 0.0, 0.0)),
                ValueSome(DepthAttachment.clear depth.View 1.0f StoreOp.Discard)
            )

        pass.SetPipeline pipeline

        for slot = 0 to sitters.Length - 1 do
            let sitter, body = sitters[slot], bodies[slot]

            let vertices =
                kept
                |> Array.map (fun vertex ->
                    { Position = body.Vertices[vertex].Position
                      Normal = body.Vertices[vertex].Normal
                      Uv = batch.Vertices[vertex].Uv
                      Surface = batch.Vertices[vertex].Surface })

            let indices =
                Array.append [| 0 |] (AthleteDress.parts character.Dress sitter.Look)
                |> Array.collect (fun part ->
                    match partIndices.TryGetValue part with
                    | true, indices -> indices
                    | _ -> Array.empty)

            let vertexBuffer =
                frame.Own(
                    gpu.CreateBufferWithData(
                        "portrait vertices",
                        BufferUsage.Vertex ||| BufferUsage.CopyDst,
                        ReadOnlySpan vertices
                    )
                )

            let indexBuffer =
                frame.Own(
                    gpu.CreateBufferWithData(
                        "portrait indices",
                        BufferUsage.Index ||| BufferUsage.CopyDst,
                        ReadOnlySpan indices
                    )
                )

            let settings =
                frame.Own(
                    gpu.CreateBufferWithData(
                        "portrait sitter",
                        BufferUsage.Uniform ||| BufferUsage.CopyDst,
                        ReadOnlySpan(uniform sitter body)
                    )
                )

            let group =
                frame.Own(
                    gpu.CreateBindGroup(
                        "portrait",
                        layout,
                        [| BindGroups.buffer 0u settings
                           BindGroups.texture 1u albedo
                           BindGroups.texture 2u detail
                           BindGroups.sampler 3u sampler |]
                    )
                )

            pass.SetViewport(
                float32 (slot % columns * side),
                float32 (slot / columns * side),
                float32 side,
                float32 side
            )

            pass.SetScissor(slot % columns * side, slot / columns * side, side, side)
            pass.SetBindGroup(0, group)
            pass.SetVertexBuffer(0, vertexBuffer)
            pass.SetIndexBuffer(indexBuffer, IndexFormat.Uint32)
            pass.DrawIndexed indices.Length

        pass.End()
        encoder.Submit()
        let pixels = gpu.ReadTexture resolved
        sitters |> Array.mapi (fun slot _ -> cut pixels slot)

    interface IDisposable with
        member _.Dispose() = (owner :> IDisposable).Dispose()

/// Every player's face, drawn once and kept. Pages ask while they build themselves and get what is ready; the rest is
/// drawn on a device and a thread of its own, so no page ever waits for a face.
module Portraits =
    /// Two clubs' worth of squads, a shortlist and a market page, at 150 KB each.
    let private capacity = 320

    /// Pixels to a side: the largest portrait on a page at twice the logical size.
    let private side = 192

    let private gate = obj ()
    let private ready = Dictionary<Sitter, ImageHandle>()
    let private order = Queue<Sitter>()
    let private asked = HashSet<Sitter>()
    let private waiting = new BlockingCollection<Sitter>()
    let mutable private started = false
    let mutable private drawing = 0
    let mutable private announce: unit -> unit = ignore

    let sitter (id: PlayerId) (physique: PlayerPhysique) (look: PlayerLook) (kit: ClubKit) : Sitter =
        let cloth text =
            AthleteDress.tryLinear text |> Option.defaultValue (Vector3 0.5f)

        { Id = id
          Physique = physique
          Look = look
          Shirt = cloth kit.Primary
          Trim = cloth kit.Trim }

    /// The same man as the match dressed him, in the shirt he wears there.
    let ofAthlete (athlete: DressedAthlete) : Sitter =
        { Id = athlete.Id
          Physique = athlete.Physique
          Look = athlete.Look
          Shirt = athlete.Outfit.Shirt
          Trim = athlete.Outfit.Trim }

    /// Called from the drawing thread each time new faces are ready.
    let onReady (notify: unit -> unit) = Volatile.Write(&announce, notify)

    let private work (assetDirectory: string) () =
        try
            match (ViewerAssets.character assetDirectory).GetAwaiter().GetResult() with
            | Error message -> Diagnostics.Trace.WriteLine($"Portraits: {message}")
            | Ok character ->
                use gpu = GpuDevice.Create()
                use studio = new PortraitStudio(gpu, character, side)

                for first in waiting.GetConsumingEnumerable() do
                    let sitters = ResizeArray [ first ]

                    let rec fill () =
                        if sitters.Count < PortraitStudio.SheetSize then
                            match waiting.TryTake() with
                            | true, next ->
                                sitters.Add next
                                fill ()
                            | _ -> ()

                    fill ()

                    let images = studio.Draw(sitters.ToArray())
                    gpu.ThrowIfValidationErrors()

                    lock gate (fun () ->
                        drawing <- drawing - images.Length

                        for sitter, image in Seq.zip sitters images do
                            ready[sitter] <- ImageHandle image
                            order.Enqueue sitter

                        while order.Count > capacity do
                            let oldest = order.Dequeue()
                            ready.Remove oldest |> ignore
                            asked.Remove oldest |> ignore)

                    (Volatile.Read(&announce)) ()
        with error ->
            lock gate (fun () ->
                started <- false
                drawing <- 0)

            // A computer that cannot draw them shows the plain badge everywhere; the game is whole without faces.
            Diagnostics.Trace.WriteLine($"Portraits: {error}")

    /// The face when it is ready; otherwise it is on its way and `onReady` will tell.
    let tryFind (sitter: Sitter) : ImageHandle option =
        lock gate (fun () ->
            match ready.TryGetValue sitter with
            | true, image -> Some image
            | _ ->
                if started && asked.Add sitter then
                    drawing <- drawing + 1
                    waiting.Add sitter

                None)

    /// Whether every face asked for so far is drawn, for the runs that take pictures.
    let settled () = lock gate (fun () -> drawing = 0)

    /// Starts the studio. Tests and tools that never call it get no faces and no thread.
    let start (assetDirectory: string) =
        lock gate (fun () ->
            if not started then
                started <- true

                let thread =
                    Thread(
                        work assetDirectory,
                        IsBackground = true,
                        Name = "portraits",
                        Priority = ThreadPriority.BelowNormal
                    )

                thread.Start())
