namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open Fenix.Gpu
open Fenix.Engine.Render.WebGPU
open FootballEngine.Client.Views.Components

module PitchControlPack =
    [<Literal>]
    let GridWidth = 128u

    [<Literal>]
    let GridHeight = 80u

    [<Literal>]
    let MaxActors = 22

    [<Literal>]
    let ComputeVectorCount = 46

    [<Literal>]
    let OverlayVectorCount = 7

    let packInto (dst: Vector4[]) (frame: RenderFrame) : int =
        let mutable count = 0
        let players = frame.Players
        let mutable i = 0

        while i < players.Length && count < MaxActors do
            let p = players[i]

            if not p.IsSidelined then
                let baseIdx = 2 + count * 2

                dst[baseIdx] <-
                    Vector4(float32 p.Position.X, float32 p.Position.Y, float32 p.Velocity.X, float32 p.Velocity.Y)

                dst[baseIdx + 1] <- Vector4((if p.IsHome then 1.0f else 0.0f), 8.2f, 1.0f, 0.0f)

                count <- count + 1

            i <- i + 1

        for j = count to MaxActors - 1 do
            let baseIdx = 2 + j * 2
            dst[baseIdx] <- Vector4.Zero
            dst[baseIdx + 1] <- Vector4.Zero

        dst[0] <-
            Vector4(
                BitConverter.Int32BitsToSingle(int GridWidth),
                BitConverter.Int32BitsToSingle(int GridHeight),
                52.5f,
                34.0f
            )

        dst[1] <- Vector4(BitConverter.Int32BitsToSingle count, 0.0f, 0.0f, 0.0f)
        count

    let private linearChannel (byteVal: byte) =
        let s = float32 byteVal / 255.0f

        if s <= 0.04045f then
            s / 12.92f
        else
            MathF.Pow((s + 0.055f) / 1.055f, 2.4f)

    let unpackColorLinear (packed: uint32) (fallback: Vector4) : Vector4 =
        if packed = 0u then
            fallback
        else
            let r = byte ((packed >>> 16) &&& 255u)
            let g = byte ((packed >>> 8) &&& 255u)
            let b = byte (packed &&& 255u)
            Vector4(linearChannel r, linearChannel g, linearChannel b, 1.0f)

    let packOverlay
        (dst: Vector4[])
        (viewProjection: Matrix4x4)
        (homeColor: uint32)
        (awayColor: uint32)
        (opacity: float32)
        =
        dst[0] <- Vector4(viewProjection.M11, viewProjection.M12, viewProjection.M13, viewProjection.M14)
        dst[1] <- Vector4(viewProjection.M21, viewProjection.M22, viewProjection.M23, viewProjection.M24)
        dst[2] <- Vector4(viewProjection.M31, viewProjection.M32, viewProjection.M33, viewProjection.M34)
        dst[3] <- Vector4(viewProjection.M41, viewProjection.M42, viewProjection.M43, viewProjection.M44)
        dst[4] <- unpackColorLinear homeColor (Vector4(0.62f, 0.07f, 0.09f, 1.0f))
        dst[5] <- unpackColorLinear awayColor (Vector4(0.04f, 0.18f, 0.48f, 1.0f))
        dst[6] <- Vector4(52.5f, 34.0f, opacity, 0.0f)

/// Real-time WebGPU compute pass producing a 128x80 spatial Pitch Control / pressure field
/// and compositing it directly onto the 3D pitch without any CPU readback.
[<Sealed>]
type PitchControlPass
    private
    (
        owner: GpuOwner,
        field: GpuTexture,
        computePipeline: GpuComputePipeline,
        computeBindGroup: GpuBindGroup,
        overlayPipeline: GpuRenderPipeline,
        overlayBindGroup: GpuBindGroup,
        computeUniform: GpuBuffer,
        overlayUniform: GpuBuffer
    ) =
    let computeScratch = Array.zeroCreate<Vector4> PitchControlPack.ComputeVectorCount
    let overlayScratch = Array.zeroCreate<Vector4> PitchControlPack.OverlayVectorCount
    let mutable disposed = false

    static member Create
        (gpu: GpuDevice, cache: RenderPipelineCache, depthFormat: TextureFormat, samples: uint32, hasVelocity: bool)
        : Result<PitchControlPass, GpuError> =
        Gpu.attempt (fun () ->
            let owner = new GpuOwner()

            try
                let shader entry =
                    match ViewerShaders.build gpu entry [] with
                    | Ok shader -> owner.Own shader
                    | Error err -> raise (GpuException err)

                let computeShader = shader "PitchControlCompute"
                let overlayShader = shader "PitchControlOverlay"

                let fieldTexture =
                    owner.Own(
                        gpu.CreateTexture(
                            TextureSpec.create
                                "pitch control field"
                                (int PitchControlPack.GridWidth)
                                (int PitchControlPack.GridHeight)
                                TextureFormat.RGBA8Unorm
                                (TextureUsage.StorageBinding ||| TextureUsage.TextureBinding)
                        )
                    )

                let computeUniform =
                    owner.Own(
                        gpu.CreateBuffer(
                            "pitch control compute uniform",
                            (BufferUsage.Uniform ||| BufferUsage.CopyDst),
                            uint64 (PitchControlPack.ComputeVectorCount) * uint64 sizeof<Vector4>
                        )
                    )

                let overlayUniform =
                    owner.Own(
                        gpu.CreateBuffer(
                            "pitch control overlay uniform",
                            (BufferUsage.Uniform ||| BufferUsage.CopyDst),
                            uint64 (PitchControlPack.OverlayVectorCount) * uint64 sizeof<Vector4>
                        )
                    )

                let sampler =
                    owner.Own(gpu.CreateSampler("pitch control field sampler", SamplerSpec.linearClamp))

                let computeLayout =
                    owner.Own(
                        gpu.CreateBindGroupLayout(
                            "pitch control compute layout",
                            [| BindGroupLayouts.uniform
                                   0u
                                   ShaderStage.Compute
                                   (uint64 (PitchControlPack.ComputeVectorCount * sizeof<Vector4>))
                               BindGroupLayouts.storageTexture2dWrite 1u ShaderStage.Compute TextureFormat.RGBA8Unorm |]
                        )
                    )

                let computePipelineLayout =
                    owner.Own(gpu.CreatePipelineLayout("pitch control compute pipeline layout", [| computeLayout |]))

                let computePipeline =
                    owner.Own(
                        gpu.CreateComputePipeline
                            { Label = "pitch control compute pipeline"
                              Layout = computePipelineLayout
                              Shader = computeShader
                              Entry = "cs_main" }
                    )

                let computeBindGroup =
                    owner.Own(
                        gpu.CreateBindGroup(
                            "pitch control compute bind group",
                            computeLayout,
                            [| BindGroups.buffer 0u computeUniform; BindGroups.texture 1u fieldTexture |]
                        )
                    )

                let overlayLayout =
                    owner.Own(
                        gpu.CreateBindGroupLayout(
                            "pitch control overlay layout",
                            [| BindGroupLayouts.uniform
                                   0u
                                   (ShaderStage.Vertex ||| ShaderStage.Fragment)
                                   (uint64 (PitchControlPack.OverlayVectorCount * sizeof<Vector4>))
                               BindGroupLayouts.texture2d 1u ShaderStage.Fragment
                               BindGroupLayouts.sampler 2u ShaderStage.Fragment |]
                        )
                    )

                let overlayPipelineLayout =
                    owner.Own(gpu.CreatePipelineLayout("pitch control overlay pipeline layout", [| overlayLayout |]))

                let overlayTargets =
                    let blended =
                        ColorTargetSpec.blended SceneTargets.hdrFormat ColorBlend.Premultiplied

                    if hasVelocity then
                        [| blended
                           { ColorTargetSpec.opaque SceneTargets.velocityFormat with
                               WriteMask = ColorWriteMask.None } |]
                    else
                        [| blended |]

                let overlaySpec =
                    RenderPipelineSpec.create
                        "pitch control overlay pipeline"
                        overlayPipelineLayout
                        overlayShader
                        "vs_main"
                        "fs_main"
                        SceneTargets.hdrFormat
                    |> RenderPipelineSpec.withTargets overlayTargets
                    |> RenderPipelineSpec.withDepth (
                        DepthStencilSpec.depth depthFormat false Fenix.Engine.Render.WebGPU.ReversedDepth.nearer
                    )
                    |> RenderPipelineSpec.withSamples (int samples)

                let overlayPipeline = cache.GetOrAdd(overlaySpec, gpu.CreateRenderPipeline)

                let overlayBindGroup =
                    owner.Own(
                        gpu.CreateBindGroup(
                            "pitch control overlay bind group",
                            overlayLayout,
                            [| BindGroups.buffer 0u overlayUniform
                               BindGroups.texture 1u fieldTexture
                               BindGroups.sampler 2u sampler |]
                        )
                    )

                new PitchControlPass(
                    owner,
                    fieldTexture,
                    computePipeline,
                    computeBindGroup,
                    overlayPipeline,
                    overlayBindGroup,
                    computeUniform,
                    overlayUniform
                )
            with _ ->
                (owner :> IDisposable).Dispose()
                reraise ())

    member _.Update(frame: RenderFrame, viewProjection: Matrix4x4, homeColor: uint32, awayColor: uint32) =
        if disposed then
            raise (ObjectDisposedException(nameof PitchControlPass))

        PitchControlPack.packInto computeScratch frame |> ignore
        computeUniform.Write(ReadOnlySpan computeScratch)
        PitchControlPack.packOverlay overlayScratch viewProjection homeColor awayColor 1.0f
        overlayUniform.Write(ReadOnlySpan overlayScratch)

    /// The pressure field `Dispatch` computes and `Draw` lays over the pitch.
    member _.Field = field

    member _.Dispatch(pass: ComputePass) =
        if disposed then
            raise (ObjectDisposedException(nameof PitchControlPass))

        pass.SetPipeline(computePipeline)
        pass.SetBindGroup(0, computeBindGroup)
        pass.Dispatch(int PitchControlPack.GridWidth / 8, int PitchControlPack.GridHeight / 8, 1)

    member _.Draw(renderPass: RenderPass) =
        if disposed then
            raise (ObjectDisposedException(nameof PitchControlPass))

        renderPass.SetPipeline(overlayPipeline)
        renderPass.SetBindGroup(0, overlayBindGroup)
        renderPass.Draw(6)

    interface IDisposable with
        member _.Dispose() =
            if not disposed then
                disposed <- true
                (owner :> IDisposable).Dispose()
