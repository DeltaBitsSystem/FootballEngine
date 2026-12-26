#nowarn "9"

namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open Fenix.Core
open Fenix.Gpu
open Fenix.Render
open Fenix.Render.WebGPU
open FootballEngine.Client.Views.Components
open Microsoft.FSharp.NativeInterop

/// The HUD is a 2D overlay composited after tonemapping, not scene content: Fenix renders it on the GPU into an
/// offscreen texture only when dirty widgets or the play-reading overlay require a redraw.
[<Sealed>]
type HudOverlay
    private
    (
        gpu: GpuDevice,
        owner: GpuOwner,
        layout: GpuBindGroupLayout,
        pipeline: GpuRenderPipeline,
        sampler: GpuSampler,
        quadVertices: GpuBuffer,
        quadIndices: GpuBuffer
    ) =
    let uiRenderer = new WebGpuUiRenderer(gpu, TextureFormat.RGBA8Unorm)
    do uiRenderer.ClearColor <- Vector4.Zero
    let mutable hud: RetainedMatchHud option = None
    let mutable targetOwner = new GpuOwner()
    let mutable texture: GpuTexture option = None
    let mutable group: GpuBindGroup option = None
    let mutable hudWidth = 0
    let mutable hudHeight = 0
    let mutable disposed = false

    let releaseTarget () =
        hud |> Option.iter (fun value -> (value :> IDisposable).Dispose())
        hud <- None
        (targetOwner :> IDisposable).Dispose()
        targetOwner <- new GpuOwner()
        group <- None
        texture <- None

    static let quad () =
        let topLeft =
            { Position = Vector3(-1.0f, 1.0f, 0.0f)
              Normal = Vector3.UnitY
              Color = Vector4.One
              Uv = Vector2(0.0f, 0.0f)
              RootIndex = 0u
              Joints = Vector4.Zero
              Weights = Vector4.Zero
              Surface = uint32 StadiumSurface.Plain }

        [| topLeft
           { topLeft with
               Position = Vector3(1.0f, 1.0f, 0.0f)
               Uv = Vector2(1.0f, 0.0f) }
           { topLeft with
               Position = Vector3(1.0f, -1.0f, 0.0f)
               Uv = Vector2(1.0f, 1.0f) }
           { topLeft with
               Position = Vector3(-1.0f, -1.0f, 0.0f)
               Uv = Vector2(0.0f, 1.0f) } |]

    static member Create
        (gpu: GpuDevice, cache: RenderPipelineCache, targetFormat: TextureFormat)
        : Result<HudOverlay, GpuError> =
        Gpu.attempt (fun () ->
            let owner = new GpuOwner()

            try
                let shader =
                    match ViewerShaders.build gpu "MatchHud" [] with
                    | Ok shader -> owner.Own shader
                    | Error e -> raise (GpuException e)

                let layout =
                    owner.Own(
                        gpu.CreateBindGroupLayout(
                            "the match HUD bind-group layout",
                            [| BindGroupLayouts.texture2d 0u ShaderStage.Fragment
                               BindGroupLayouts.sampler 1u ShaderStage.Fragment |]
                        )
                    )

                let pipelineLayout =
                    owner.Own(gpu.CreatePipelineLayout("the match HUD pipeline layout", [| layout |]))

                let sampler =
                    owner.Own(
                        gpu.CreateSampler(
                            "the match HUD sampler",
                            { SamplerSpec.linearClamp with
                                LodMaxClamp = 0.0f }
                        )
                    )

                let spec =
                    RenderPipelineSpec.create
                        "the match HUD render pipeline"
                        pipelineLayout
                        shader
                        "vs"
                        "fs"
                        targetFormat
                    |> RenderPipelineSpec.withVertexBuffers [| GpuVertexLayout.positionUv |]
                    |> RenderPipelineSpec.withBlend ColorBlend.Premultiplied

                let pipeline = cache.GetOrAdd(spec, gpu.CreateRenderPipeline)

                let vertices =
                    owner.Own(
                        gpu.CreateBufferWithData(
                            "match HUD quad vertices",
                            (BufferUsage.Vertex ||| BufferUsage.CopyDst),
                            ReadOnlySpan(quad ())
                        )
                    )

                let indices =
                    owner.Own(
                        gpu.CreateBufferWithData(
                            "match HUD quad indices",
                            (BufferUsage.Index ||| BufferUsage.CopyDst),
                            ReadOnlySpan [| 0u; 1u; 2u; 0u; 2u; 3u |]
                        )
                    )

                new HudOverlay(gpu, owner, layout, pipeline, sampler, vertices, indices)
            with _ ->
                (owner :> IDisposable).Dispose()
                reraise ())

    member _.UploadBytes = 0L

    /// The picture `Update` draws; replaced by `Resize`.
    member _.Image =
        match texture with
        | Some image -> image
        | None -> invalidOp "The match HUD has no size yet."

    member _.Resize(width: uint32, height: uint32) : Result<unit, GpuError> =
        Gpu.attempt (fun () ->
            releaseTarget ()
            hudWidth <- max 1 (int width)
            hudHeight <- max 1 (int height)
            hud <- Some(new RetainedMatchHud(hudWidth, hudHeight))

            let created =
                targetOwner.Own(
                    gpu.CreateTexture(
                        TextureSpec.create
                            "the match HUD texture"
                            hudWidth
                            hudHeight
                            TextureFormat.RGBA8Unorm
                            (TextureUsage.TextureBinding
                             ||| TextureUsage.RenderAttachment
                             ||| TextureUsage.CopyDst)
                    )
                )

            texture <- Some created

            let bindGroup =
                targetOwner.Own(
                    gpu.CreateBindGroup(
                        "the match HUD texture bind group",
                        layout,
                        [| BindGroups.texture 0u created; BindGroups.sampler 1u sampler |]
                    )
                )

            group <- Some bindGroup)

    member _.Update
        (
            encoder: GpuEncoder,
            frame: RenderFrame,
            stats: MatchHudStats,
            performance: (float * float) option,
            face: ImageHandle option,
            overlay: (ICanvas -> unit) option,
            insets: MatchHudInsets
        ) =
        match hud, texture with
        | Some image, Some target ->
            uiRenderer.BeginFrame(1.0f, hudWidth, hudHeight, ValueNone)

            let regions =
                image.Update(uiRenderer :> ICanvas, frame, stats, performance, face, overlay, insets)

            if regions.Length > 0 then
                uiRenderer.Finish(encoder, target.View)
        | _ -> ()

    member _.Draw(pass: RenderPass) =
        match group with
        | Some bg ->
            pass.SetPipeline(pipeline)
            pass.SetBindGroup(0, bg)
            pass.SetVertexBuffer(0, quadVertices)
            pass.SetIndexBuffer(quadIndices, IndexFormat.Uint32)
            pass.DrawIndexed(6, 1, 0, 0, 0)
        | None -> ()

    interface IDisposable with
        member _.Dispose() =
            if not disposed then
                disposed <- true
                releaseTarget ()
                (uiRenderer :> IDisposable).Dispose()
                (owner :> IDisposable).Dispose()
