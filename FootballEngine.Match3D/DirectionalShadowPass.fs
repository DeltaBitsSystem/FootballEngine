namespace FootballEngine.Client.Match3D

open System
open Fenix.Gpu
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
        owner: GpuOwner,
        depth: GpuTexture,
        staticDepth: GpuTexture,
        surroundDepth: GpuTexture,
        receiverLayout: GpuBindGroupLayout,
        receiverGroup: GpuBindGroup,
        pipeline: GpuRenderPipeline,
        surroundPipeline: GpuRenderPipeline
    ) =
    let mutable disposed = false

    static member Create
        (
            gpu: GpuDevice,
            cache: RenderPipelineCache,
            shader: GpuShader,
            settings: DirectionalShadowSettings,
            cameraLayout: GpuBindGroupLayout
        ) : Result<DirectionalShadowPass, GpuError> =
        Gpu.attempt (fun () ->
            let owner = new GpuOwner()

            try
                let res = int settings.Resolution
                let surroundRes = int settings.SurroundResolution

                let depth =
                    owner.Own(
                        gpu.CreateTexture(
                            TextureSpec.create
                                "the directional shadow texture"
                                res
                                res
                                TextureFormat.Depth32float
                                (TextureUsage.RenderAttachment
                                 ||| TextureUsage.TextureBinding
                                 ||| TextureUsage.CopyDst)
                        )
                    )

                let staticDepth =
                    owner.Own(
                        gpu.CreateTexture(
                            TextureSpec.create
                                "the static shadow depth cache"
                                res
                                res
                                TextureFormat.Depth32float
                                (TextureUsage.RenderAttachment ||| TextureUsage.CopySrc)
                        )
                    )

                let surroundDepth =
                    owner.Own(
                        gpu.CreateTexture(
                            TextureSpec.create
                                "the surround shadow texture"
                                surroundRes
                                surroundRes
                                TextureFormat.Depth32float
                                (TextureUsage.RenderAttachment ||| TextureUsage.TextureBinding)
                        )
                    )

                let sampler =
                    owner.Own(gpu.CreateSampler("the shadow comparison sampler", SamplerSpec.comparison))

                let receiverLayout =
                    owner.Own(
                        gpu.CreateBindGroupLayout(
                            "the shadow receiver layout",
                            [| BindGroupLayouts.depthTexture 0u ShaderStage.Fragment
                               BindGroupLayouts.comparisonSampler 1u ShaderStage.Fragment
                               BindGroupLayouts.depthTexture 2u ShaderStage.Fragment |]
                        )
                    )

                let receiverGroup =
                    owner.Own(
                        gpu.CreateBindGroup(
                            "the shadow receiver bindings",
                            receiverLayout,
                            [| BindGroups.texture 0u depth
                               BindGroups.sampler 1u sampler
                               BindGroups.texture 2u surroundDepth |]
                        )
                    )

                let casterLayout =
                    owner.Own(gpu.CreatePipelineLayout("the shadow caster pipeline layout", [| cameraLayout |]))

                let shadowDepth =
                    DepthStencilSpec.depth TextureFormat.Depth32float true CompareFunction.Less
                    |> DepthStencilSpec.withBias 1 1.5f

                let spec =
                    RenderPipelineSpec.depthOnly
                        "the directional shadow pipeline"
                        casterLayout
                        shader
                        "shadowVs"
                        shadowDepth
                    |> RenderPipelineSpec.withVertexBuffers [| GpuVertexLayout.full |]

                let pipeline = cache.GetOrAdd(spec, gpu.CreateRenderPipeline)

                let surroundSpec =
                    { spec with
                        Label = "the surround shadow pipeline"
                        VertexEntry = "shadowSurroundVs" }

                let surroundPipeline = cache.GetOrAdd(surroundSpec, gpu.CreateRenderPipeline)

                new DirectionalShadowPass(
                    owner,
                    depth,
                    staticDepth,
                    surroundDepth,
                    receiverLayout,
                    receiverGroup,
                    pipeline,
                    surroundPipeline
                )
            with _ ->
                (owner :> IDisposable).Dispose()
                reraise ())

    member _.ReceiverLayout = receiverLayout
    member _.ReceiverGroup = receiverGroup

    member _.CopyStatic(encoder: GpuEncoder) =
        if disposed then
            raise (ObjectDisposedException(nameof DirectionalShadowPass))

        encoder.CopyTexture(staticDepth, depth)

    member _.Begin(encoder: GpuEncoder, cameraGroup: GpuBindGroup, casters: ShadowCasterPass) : RenderPass =
        if disposed then
            raise (ObjectDisposedException(nameof DirectionalShadowPass))

        let view, load, casterPipeline =
            match casters with
            | PitchStatic -> staticDepth.View, ClearDepth 1.0f, pipeline
            | SurroundStatic -> surroundDepth.View, ClearDepth 1.0f, surroundPipeline
            | PitchDynamic -> depth.View, LoadDepth, pipeline

        let pass =
            encoder.BeginDepthPass(
                { View = view
                  Load = load
                  Store = StoreOp.Store
                  ReadOnly = false
                  Stencil = ValueNone }
            )

        pass.SetPipeline(casterPipeline)
        pass.SetBindGroup(0, cameraGroup)
        pass

    interface IDisposable with
        member _.Dispose() =
            if not disposed then
                disposed <- true
                (owner :> IDisposable).Dispose()
