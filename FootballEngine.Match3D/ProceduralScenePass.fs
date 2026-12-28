namespace FootballEngine.Client.Match3D

open System
open Fenix.Gpu
open Fenix.Engine.Render.WebGPU

type ProceduralScenePassSettings =
    { VertexEntry: string
      FragmentEntry: string
      VertexCount: uint32
      InstanceCount: uint32
      WriteDepth: bool
      DepthCompare: CompareFunction
      AlphaToCoverage: bool
      Blended: bool }

module ProceduralScenePassSettings =
    let grass =
        { VertexEntry = "grassVs"
          FragmentEntry = "grassFs"
          // Six triangular blades of three vertices per cell; the grid must match GRASS_GRID in GrassDetail.wgsl.
          VertexCount = 18u
          InstanceCount = 224u * 224u
          WriteDepth = true
          DepthCompare = Fenix.Engine.Render.WebGPU.ReversedDepth.nearer
          AlphaToCoverage = true
          Blended = false }

    let sky =
        { VertexEntry = "skyVs"
          FragmentEntry = "skyFs"
          VertexCount = 3u
          InstanceCount = 1u
          WriteDepth = false
          DepthCompare = Fenix.Engine.Render.WebGPU.ReversedDepth.nearerOrEqual
          AlphaToCoverage = false
          Blended = false }

    let rain =
        { VertexEntry = "rainVs"
          FragmentEntry = "rainFs"
          VertexCount = 6u
          // Must match RAIN_DROPS in Rain.wgsl.
          InstanceCount = 40000u
          WriteDepth = false
          DepthCompare = Fenix.Engine.Render.WebGPU.ReversedDepth.nearer
          AlphaToCoverage = false
          Blended = true }

/// Vertex-ID passes reuse scene bindings without allocating or uploading generated geometry. The pipeline belongs to
/// the shared cache; this pass only encodes it.
[<Sealed>]
type ProceduralScenePass private (pipeline: GpuRenderPipeline, settings: ProceduralScenePassSettings) =
    /// The depth state is the scene's own, with only the write and compare behaviour of this pass changed.
    static member Create
        (
            gpu: GpuDevice,
            cache: RenderPipelineCache,
            shader: GpuShader,
            layout: GpuPipelineLayout,
            depthFormat: TextureFormat,
            samples: uint32,
            hasVelocity: bool,
            settings: ProceduralScenePassSettings
        ) : Result<ProceduralScenePass, GpuError> =
        Gpu.attempt (fun () ->
            let colorTarget =
                if settings.Blended then
                    ColorTargetSpec.blended SceneTargets.hdrFormat ColorBlend.Premultiplied
                else
                    ColorTargetSpec.opaque SceneTargets.hdrFormat

            let targets =
                if hasVelocity then
                    let velocitySkip =
                        { ColorTargetSpec.opaque SceneTargets.velocityFormat with
                            WriteMask = ColorWriteMask.None }

                    [| colorTarget; velocitySkip |]
                else
                    [| colorTarget |]

            let spec =
                { RenderPipelineSpec.create
                      $"the {settings.VertexEntry} pipeline"
                      layout
                      shader
                      settings.VertexEntry
                      settings.FragmentEntry
                      SceneTargets.hdrFormat with
                    // WebGPU forbids alpha-to-coverage on single-sampled targets.
                    AlphaToCoverage = settings.AlphaToCoverage && samples > 1u }
                |> RenderPipelineSpec.withTargets targets
                |> RenderPipelineSpec.withDepth (
                    DepthStencilSpec.depth depthFormat settings.WriteDepth settings.DepthCompare
                )
                |> RenderPipelineSpec.withSamples (int samples)

            let pipeline = cache.GetOrAdd(spec, gpu.CreateRenderPipeline)
            new ProceduralScenePass(pipeline, settings))

    member _.Encode(pass: RenderPass) =
        pass.SetPipeline(pipeline)
        pass.Draw(int settings.VertexCount, int settings.InstanceCount, 0, 0)
