#nowarn "9"

namespace FootballEngine.Client.Match3D

open System
open FsToolkit.ErrorHandling
open Microsoft.FSharp.NativeInterop
open Silk.NET.WebGPU

type ShadowCasterPass =
    /// The stadium inside the crisp pitch map, cached until the ground changes.
    | PitchStatic
    /// The same stadium over the whole site, so upper tiers and corners are neither unlit casters nor sunlit receivers.
    | SurroundStatic
    | PitchDynamic

/// Keeps caster attachments separate from receiver bindings so a depth texture is never read while being written.
[<Sealed>]
type DirectionalShadowPass
    private
    (
        context: GpuContext,
        settings: DirectionalShadowSettings,
        depth: GpuTexture,
        staticDepth: GpuTexture,
        surroundDepth: GpuTexture,
        sampler: GpuSampler,
        receiverLayout: nativeptr<BindGroupLayout>,
        receiverGroup: nativeptr<BindGroup>,
        casterLayout: nativeptr<PipelineLayout>,
        pipeline: nativeptr<RenderPipeline>,
        surroundPipeline: nativeptr<RenderPipeline>
    ) =
    let api = context.Api
    let mutable disposed = false

    static member Create
        (
            context: GpuContext,
            cache: RenderPipelineCache,
            shader: string * nativeptr<ShaderModule>,
            settings: DirectionalShadowSettings,
            cameraLayout: nativeptr<BindGroupLayout>
        ) : Result<DirectionalShadowPass, GpuError> =
        let api = context.Api

        let depthSpec: TextureSpec =
            { Label = "the directional shadow texture"
              Format = TextureFormat.Depth32float
              Width = settings.Resolution
              Height = settings.Resolution
              Layers = 1u
              MipLevels = 1u
              Samples = 1u
              Usage =
                TextureUsage.RenderAttachment
                ||| TextureUsage.TextureBinding
                ||| TextureUsage.CopyDst }

        // The stadium does not move. Copy its cached depth instead of rasterizing a million triangles every frame.
        let staticSpec: TextureSpec =
            { depthSpec with
                Label = "the static shadow depth cache"
                Usage = TextureUsage.RenderAttachment ||| TextureUsage.CopySrc }

        let surroundSpec: TextureSpec =
            { depthSpec with
                Label = "the surround shadow texture"
                Width = settings.SurroundResolution
                Height = settings.SurroundResolution
                Usage = TextureUsage.RenderAttachment ||| TextureUsage.TextureBinding }

        // A failed step must not strand the objects before it. Each owned object registers its release as soon as it
        // exists; the shared pipeline belongs to the cache and is never released here.
        let owned = Collections.Generic.Stack<unit -> unit>()
        let own (release: unit -> unit) = owned.Push release

        let releaseOwned () =
            while owned.Count > 0 do
                let release = owned.Pop()
                release ()

        let created =
            result {
                let! depth = GpuTexture.Create(context, depthSpec)
                own (fun () -> (depth :> IDisposable).Dispose())
                let! staticDepth = GpuTexture.Create(context, staticSpec)
                own (fun () -> (staticDepth :> IDisposable).Dispose())
                let! surroundDepth = GpuTexture.Create(context, surroundSpec)
                own (fun () -> (surroundDepth :> IDisposable).Dispose())

                let! sampler =
                    GpuSampler.Create(
                        context,
                        "the shadow comparison sampler",
                        { AddressU = AddressMode.ClampToEdge
                          AddressV = AddressMode.ClampToEdge
                          AddressW = AddressMode.ClampToEdge
                          Magnification = FilterMode.Linear
                          Minification = FilterMode.Linear
                          Mipmap = MipmapFilterMode.Nearest
                          MaxAnisotropy = 1us
                          LodMaxClamp = 32.0f
                          Compare = Some CompareFunction.LessEqual }
                    )

                own (fun () -> (sampler :> IDisposable).Dispose())

                let! receiverLayout =
                    BindGroupLayouts.create
                        context
                        "the shadow receiver layout"
                        [ BindGroupLayouts.texture
                              0u
                              ShaderStage.Fragment
                              TextureSampleType.Depth
                              TextureViewDimension.Dimension2D
                              false
                          BindGroupLayouts.comparisonSampler 1u ShaderStage.Fragment
                          BindGroupLayouts.texture
                              2u
                              ShaderStage.Fragment
                              TextureSampleType.Depth
                              TextureViewDimension.Dimension2D
                              false ]

                own (fun () -> api.BindGroupLayoutRelease(receiverLayout))

                let! receiverGroup =
                    let bindings = NativePtr.stackalloc<BindGroupEntry> 3
                    let mutable textureBinding = BindGroupEntry()
                    textureBinding.Binding <- 0u
                    textureBinding.TextureView <- depth.View
                    NativePtr.write bindings textureBinding
                    let mutable samplerBinding = BindGroupEntry()
                    samplerBinding.Binding <- 1u
                    samplerBinding.Sampler <- sampler.Handle
                    NativePtr.write (NativePtr.add bindings 1) samplerBinding
                    let mutable surroundBinding = BindGroupEntry()
                    surroundBinding.Binding <- 2u
                    surroundBinding.TextureView <- surroundDepth.View
                    NativePtr.write (NativePtr.add bindings 2) surroundBinding
                    let mutable descriptor = BindGroupDescriptor()
                    descriptor.Layout <- receiverLayout
                    descriptor.EntryCount <- unativeint 3
                    descriptor.Entries <- bindings
                    let group = api.DeviceCreateBindGroup(context.Device, &descriptor)

                    if GpuPointer.isMissing group then
                        Error(CreationFailed "the shadow receiver bindings")
                    else
                        Ok group

                own (fun () -> api.BindGroupRelease(receiverGroup))

                let! casterLayout =
                    BindGroupLayouts.pipelineLayout context "the shadow caster pipeline layout" [ cameraLayout ]

                own (fun () -> api.PipelineLayoutRelease(casterLayout))

                let shaderName, shaderModule = shader

                // The caster reuses the stadium module through its shadow entry point and has no fragment stage.
                let key: RenderPipelineKey =
                    { Shader = shaderName
                      Layout = "shadow caster"
                      VertexEntry = "shadowVs"
                      Vertex = GpuVertexFull
                      Fragment = None
                      Depth =
                        Some
                            { DepthFormat = TextureFormat.Depth32float
                              WriteDepth = true
                              Compare = CompareFunction.Less
                              // Raster bias handles slopes; the shader adds a smaller receiver-normal offset for contact stability.
                              Bias = 1
                              SlopeScale = 1.5f }
                      Cull = CullMode.None
                      Samples = 1u
                      AlphaToCoverage = false }

                let! pipeline =
                    cache.GetOrAdd(
                        key,
                        fun () ->
                            RenderPipelines.build
                                context
                                "the directional shadow pipeline"
                                key
                                shaderModule
                                casterLayout
                    )

                let surroundKey =
                    { key with
                        VertexEntry = "shadowSurroundVs" }

                let! surroundPipeline =
                    cache.GetOrAdd(
                        surroundKey,
                        fun () ->
                            RenderPipelines.build
                                context
                                "the surround shadow pipeline"
                                surroundKey
                                shaderModule
                                casterLayout
                    )

                return
                    new DirectionalShadowPass(
                        context,
                        settings,
                        depth,
                        staticDepth,
                        surroundDepth,
                        sampler,
                        receiverLayout,
                        receiverGroup,
                        casterLayout,
                        pipeline,
                        surroundPipeline
                    )
            }

        match created with
        | Ok pass -> Ok pass
        | Error error ->
            releaseOwned ()
            Error error

    member _.ReceiverLayout = receiverLayout
    member _.ReceiverGroup = receiverGroup

    member _.CopyStatic(encoder: nativeptr<CommandEncoder>) =
        if disposed then
            raise (ObjectDisposedException(nameof DirectionalShadowPass))

        let mutable source = ImageCopyTexture()
        source.Texture <- staticDepth.Handle
        source.Aspect <- TextureAspect.DepthOnly
        let mutable destination = ImageCopyTexture()
        destination.Texture <- depth.Handle
        destination.Aspect <- TextureAspect.DepthOnly
        let mutable extent = Extent3D(settings.Resolution, settings.Resolution, 1u)
        api.CommandEncoderCopyTextureToTexture(encoder, &source, &destination, &extent)

    member _.Begin(encoder: nativeptr<CommandEncoder>, cameraGroup: nativeptr<BindGroup>, casters: ShadowCasterPass) =
        if disposed then
            raise (ObjectDisposedException(nameof DirectionalShadowPass))

        let mutable attachment = RenderPassDepthStencilAttachment()

        let view, load, casterPipeline =
            match casters with
            | PitchStatic -> staticDepth.View, LoadOp.Clear, pipeline
            | SurroundStatic -> surroundDepth.View, LoadOp.Clear, surroundPipeline
            | PitchDynamic -> depth.View, LoadOp.Load, pipeline

        attachment.View <- view
        attachment.DepthLoadOp <- load
        attachment.DepthStoreOp <- StoreOp.Store
        attachment.DepthClearValue <- 1.0f
        let attachmentPointer = NativePtr.stackalloc<RenderPassDepthStencilAttachment> 1
        NativePtr.write attachmentPointer attachment
        let mutable descriptor = RenderPassDescriptor()
        descriptor.DepthStencilAttachment <- attachmentPointer
        let pass = api.CommandEncoderBeginRenderPass(encoder, &descriptor)
        api.RenderPassEncoderSetPipeline(pass, casterPipeline)
        api.RenderPassEncoderSetBindGroup(pass, 0u, cameraGroup, unativeint 0, NativePtr.nullPtr<uint32>)
        pass

    interface IDisposable with
        member _.Dispose() =
            if not disposed then
                disposed <- true

                api.PipelineLayoutRelease(casterLayout)

                api.BindGroupRelease(receiverGroup)
                api.BindGroupLayoutRelease(receiverLayout)
                (sampler :> IDisposable).Dispose()
                (surroundDepth :> IDisposable).Dispose()
                (staticDepth :> IDisposable).Dispose()
                (depth :> IDisposable).Dispose()
