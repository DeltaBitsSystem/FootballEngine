#nowarn "9"

namespace FootballEngine.Client.Match3D

open System
open Fenix.Gpu
open Microsoft.FSharp.NativeInterop
open Silk.NET.WebGPU

/// Broadcast look applied in scene-linear light before the display curve. Neutral is (1, 1).
type BroadcastGrade =
    { Saturation: float32
      Contrast: float32 }

module BroadcastGrade =
    // A touch of saturation and contrast is what a TV camera pipeline adds; more would make kits look painted.
    let standard = { Saturation = 1.06f; Contrast = 1.04f }

/// Owns the scene-linear resolve, the post chain (ambient occlusion, bloom, grade) and the only exposure/display
/// transform in the renderer. Its pipelines live in the shared cache.
[<Sealed>]
type HdrOutputPass
    private
    (
        gpu: GpuDevice,
        cache: RenderPipelineCache,
        settings: HdrLightingSettings,
        quality: ViewerQuality,
        grade: BroadcastGrade,
        outputFormat: TextureFormat
    ) =
    let uniformFloats = 12
    let bloomUniformFloats = 8
    let bloomMips = max 1 quality.BloomMips
    let owner = new GpuOwner()
    let mutable targetOwner = new GpuOwner()
    let mutable disposed = false
    let mutable shader: GpuShader option = None
    let mutable bloomShader: GpuShader option = None
    let mutable layout: GpuBindGroupLayout option = None
    let mutable bloomLayout: GpuBindGroupLayout option = None
    let mutable pipelineLayout: GpuPipelineLayout option = None
    let mutable bloomPipelineLayout: GpuPipelineLayout option = None
    let mutable pipeline: GpuRenderPipeline option = None
    let mutable prefilterPipeline: GpuRenderPipeline option = None
    let mutable downPipeline: GpuRenderPipeline option = None
    let mutable upPipeline: GpuRenderPipeline option = None
    let mutable sampler: GpuSampler option = None
    let mutable uniform: GpuBuffer option = None
    let mutable sceneTarget: GpuTexture option = None
    let bloomTextures = ResizeArray<GpuTexture>()
    let downUniforms = ResizeArray<GpuBuffer>()
    let upUniforms = ResizeArray<GpuBuffer>()
    let downGroups: GpuBindGroup option array = Array.create bloomMips None
    let upGroups: GpuBindGroup option array = Array.create bloomMips None
    let mutable bindGroup: GpuBindGroup option = None
    let mutable bloomSizes: (uint32 * uint32)[] = [||]
    let mutable cameraProjection = [| 0.1f; 500.0f; 0.5f; 1.6f |]

    let releaseTargets () =
        (targetOwner :> IDisposable).Dispose()
        targetOwner <- new GpuOwner()
        bindGroup <- None
        Array.Fill(downGroups, None)
        Array.Fill(upGroups, None)
        bloomTextures.Clear()
        sceneTarget <- None

    let createTarget (width: uint32) (height: uint32) (label: string) =
        targetOwner.Own(
            gpu.CreateTexture(
                TextureSpec.create
                    label
                    (max 1 (int width))
                    (max 1 (int height))
                    TextureFormat.Rgba16float
                    (TextureUsage.RenderAttachment ||| TextureUsage.TextureBinding)
            )
        )

    let uniformBuffer (label: string) (floats: int) =
        owner.Own(
            TypedBuffer.create
                gpu
                label
                (BufferUsage.Uniform ||| BufferUsage.CopyDst)
                (Array.zeroCreate<float32> floats)
        )

    let postPipeline
        (label: string)
        (shaderModule: GpuShader)
        (pipelineLayoutHandle: GpuPipelineLayout)
        (entry: string)
        (format: TextureFormat)
        (blend: ColorBlend)
        =
        let spec =
            RenderPipelineSpec.create label pipelineLayoutHandle shaderModule "vs" entry format
            |> RenderPipelineSpec.withBlend blend

        cache.GetOrAdd(spec, gpu.CreateRenderPipeline)

    let writeSettings () =
        match uniform with
        | None -> ()
        | Some buffer ->
            TypedBuffer.write
                buffer
                [| settings.ExposureStops
                   quality.BloomIntensity
                   (if quality.AoEnabled then quality.AoIntensity else 0.0f)
                   quality.AoRadiusMetres
                   yield! cameraProjection
                   grade.Saturation
                   grade.Contrast
                   (if quality.AoEnabled then 1.0f else 0.0f)
                   (if quality.BloomEnabled then 1.0f else 0.0f) |]
                0

    let unwrapShader (res: Result<string, GpuError>) =
        match res with
        | Ok src -> src
        | Error err -> raise (GpuException err)

    let initialize () =
        let mainSource = ShaderLibrary.readFile "HdrOutput.wgsl" |> unwrapShader
        let mainModule = owner.Own(gpu.CreateShader("HdrOutput.wgsl", mainSource))
        shader <- Some mainModule
        let bloomSource = ShaderLibrary.readFile "Bloom.wgsl" |> unwrapShader
        let bloomModule = owner.Own(gpu.CreateShader("Bloom.wgsl", bloomSource))
        bloomShader <- Some bloomModule

        let postSampler =
            owner.Own(
                gpu.CreateSampler(
                    "the post-process sampler",
                    { SamplerSpec.linearClamp with
                        MipmapFilter = MipmapFilterMode.Nearest
                        LodMaxClamp = 0.0f }
                )
            )

        sampler <- Some postSampler

        let outputLayout =
            owner.Own(
                gpu.CreateBindGroupLayout(
                    "the HDR output layout",
                    [| BindGroupLayouts.unfilterableTexture2d 0u ShaderStage.Fragment
                       BindGroupLayouts.uniform 1u ShaderStage.Fragment (uint64 (uniformFloats * 4))
                       BindGroupLayouts.depthMultisampled 2u ShaderStage.Fragment
                       BindGroupLayouts.texture2d 3u ShaderStage.Fragment
                       BindGroupLayouts.sampler 4u ShaderStage.Fragment |]
                )
            )

        layout <- Some outputLayout

        let outputPipelineLayout =
            owner.Own(gpu.CreatePipelineLayout("the HDR output pipeline layout", [| outputLayout |]))

        pipelineLayout <- Some outputPipelineLayout

        let bloomGroupLayout =
            owner.Own(
                gpu.CreateBindGroupLayout(
                    "the bloom layout",
                    [| BindGroupLayouts.texture2d 0u ShaderStage.Fragment
                       BindGroupLayouts.sampler 1u ShaderStage.Fragment
                       BindGroupLayouts.uniform 2u ShaderStage.Fragment (uint64 (bloomUniformFloats * 4)) |]
                )
            )

        bloomLayout <- Some bloomGroupLayout

        let bloomPipelineLayoutHandle =
            owner.Own(gpu.CreatePipelineLayout("the bloom pipeline layout", [| bloomGroupLayout |]))

        bloomPipelineLayout <- Some bloomPipelineLayoutHandle
        uniform <- Some(uniformBuffer "the HDR output settings" uniformFloats)

        for _ in 0 .. bloomMips - 1 do
            downUniforms.Add(uniformBuffer "a bloom downsample uniform" bloomUniformFloats)
            upUniforms.Add(uniformBuffer "a bloom upsample uniform" bloomUniformFloats)

        pipeline <-
            Some(
                postPipeline
                    "the HDR output pipeline"
                    mainModule
                    outputPipelineLayout
                    "fs"
                    outputFormat
                    ColorBlend.Replace
            )

        prefilterPipeline <-
            Some(
                postPipeline
                    "the bloom prefilter"
                    bloomModule
                    bloomPipelineLayoutHandle
                    "fsPrefilter"
                    TextureFormat.Rgba16float
                    ColorBlend.Replace
            )

        downPipeline <-
            Some(
                postPipeline
                    "the bloom downsample"
                    bloomModule
                    bloomPipelineLayoutHandle
                    "fsDown"
                    TextureFormat.Rgba16float
                    ColorBlend.Replace
            )

        // Bloom steps add into the mip above them, so the upsample blends additively instead of replacing.
        upPipeline <-
            Some(
                postPipeline
                    "the bloom upsample"
                    bloomModule
                    bloomPipelineLayoutHandle
                    "fsUp"
                    TextureFormat.Rgba16float
                    ColorBlend.Additive
            )

        writeSettings ()

    member internal _.Initialize() = initialize ()

    /// Recreates the scene target and bloom chain for a new surface size.
    member _.Resize(width: uint32, height: uint32, depth: GpuTexture) : Result<unit, GpuError> =
        if disposed then
            raise (ObjectDisposedException(nameof HdrOutputPass))

        Gpu.attempt (fun () ->
            releaseTargets ()

            bloomSizes <-
                Array.init bloomMips (fun index -> max 1u (width >>> (index + 1)), max 1u (height >>> (index + 1)))

            let exposureScale = MathF.Pow(2.0f, settings.ExposureStops)
            let scene = createTarget width height "the linear HDR resolve"
            sceneTarget <- Some scene

            for index in 0 .. bloomMips - 1 do
                let bloomWidth, bloomHeight = bloomSizes[index]
                bloomTextures.Add(createTarget bloomWidth bloomHeight "a bloom mip")

            for index in 0 .. bloomMips - 1 do
                let sourceWidth, sourceHeight =
                    if index = 0 then width, height else bloomSizes[index - 1]

                let source = if index = 0 then scene else bloomTextures[index - 1]
                let downUniform = downUniforms[index]

                TypedBuffer.write
                    downUniform
                    [| quality.BloomThreshold
                       quality.BloomKnee
                       exposureScale
                       1.0f
                       1.0f / float32 sourceWidth
                       1.0f / float32 sourceHeight
                       0.0f
                       0.0f |]
                    0

                let upWidth, upHeight = bloomSizes[index]
                let upUniform = upUniforms[index]

                TypedBuffer.write
                    upUniform
                    [| 0.0f
                       0.0f
                       0.0f
                       quality.BloomSpread
                       1.0f / float32 upWidth
                       1.0f / float32 upHeight
                       0.0f
                       0.0f |]
                    0

                downGroups[index] <-
                    Some(
                        targetOwner.Own(
                            gpu.CreateBindGroup(
                                "a bloom downsample group",
                                bloomLayout.Value,
                                [| BindGroups.texture 0u source
                                   BindGroups.sampler 1u sampler.Value
                                   BindGroups.buffer 2u downUniform |]
                            )
                        )
                    )

                upGroups[index] <-
                    Some(
                        targetOwner.Own(
                            gpu.CreateBindGroup(
                                "a bloom upsample group",
                                bloomLayout.Value,
                                [| BindGroups.texture 0u bloomTextures[index]
                                   BindGroups.sampler 1u sampler.Value
                                   BindGroups.buffer 2u upUniform |]
                            )
                        )
                    )

            bindGroup <-
                Some(
                    targetOwner.Own(
                        gpu.CreateBindGroup(
                            "the HDR output bind group",
                            layout.Value,
                            [| BindGroups.texture 0u scene
                               BindGroups.buffer 1u uniform.Value
                               BindGroups.texture 2u depth
                               BindGroups.texture 3u bloomTextures[0]
                               BindGroups.sampler 4u sampler.Value |]
                        )
                    )
                ))

    member _.SceneView =
        match sceneTarget with
        | Some texture -> texture.View
        | None -> NativePtr.nullPtr<TextureView>

    /// Projection parameters for reconstructing view-space positions from depth (ambient occlusion).
    member _.SetCamera(near: float32, far: float32, fieldOfViewY: float32, aspect: float32) =
        let next = [| near; far; MathF.Tan(fieldOfViewY * 0.5f); aspect |]

        if next <> cameraProjection then
            cameraProjection <- next
            writeSettings ()

    member _.EncodeBloom(encoder: GpuEncoder) =
        if quality.BloomEnabled && bloomSizes.Length > 0 then
            let run (targetView: nativeptr<TextureView>) (p: GpuRenderPipeline) (g: GpuBindGroup) load =
                let colorAttachment =
                    if load then
                        ColorAttachment.load targetView
                    else
                        ColorAttachment.clear targetView 0.0 0.0 0.0 0.0

                let pass = encoder.BeginRenderPass(colorAttachment, ValueNone)

                try
                    pass.SetPipeline(p)
                    pass.SetBindGroup(0, g)
                    pass.Draw(3)
                finally
                    pass.End()

            for i in 0 .. bloomMips - 1 do
                let p =
                    if i = 0 then
                        prefilterPipeline.Value
                    else
                        downPipeline.Value

                run bloomTextures[i].View p downGroups[i].Value false

            // Each smaller mip is tent-filtered and added into the next larger one: a wide, soft, energy-bounded glow.
            for i in bloomMips - 1 .. -1 .. 1 do
                run bloomTextures[i - 1].View upPipeline.Value upGroups[i].Value true

    member _.Draw(pass: RenderPass) =
        pass.SetPipeline(pipeline.Value)
        pass.SetBindGroup(0, bindGroup.Value)
        pass.Draw(3)

    static member Create
        (
            gpu: GpuDevice,
            cache: RenderPipelineCache,
            settings: HdrLightingSettings,
            quality: ViewerQuality,
            grade: BroadcastGrade,
            outputFormat: TextureFormat
        ) : Result<HdrOutputPass, GpuError> =
        match HdrLighting.validate settings with
        | Error error -> invalidArg (nameof settings) error
        | Ok _ -> ()

        if
            outputFormat <> TextureFormat.Bgra8UnormSrgb
            && outputFormat <> TextureFormat.Rgba8UnormSrgb
        then
            invalidArg (nameof outputFormat) "HDR presentation requires an sRGB surface for linear-light HUD blending."

        let pass = new HdrOutputPass(gpu, cache, settings, quality, grade, outputFormat)

        match Gpu.attempt pass.Initialize with
        | Ok() -> Ok pass
        | Error error ->
            (pass :> IDisposable).Dispose()
            Error error

    interface IDisposable with
        member _.Dispose() =
            if not disposed then
                disposed <- true
                releaseTargets ()
                (owner :> IDisposable).Dispose()
