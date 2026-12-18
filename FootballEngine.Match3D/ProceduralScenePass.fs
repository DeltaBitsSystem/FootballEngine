namespace FootballEngine.Client.Match3D

open System
open Fenix.Gpu
open Fenix.Engine.Render.WebGPU
open Silk.NET.WebGPU

type ProceduralScenePassSettings =
    { VertexEntry: string
      FragmentEntry: string
      VertexCount: uint32
      InstanceCount: uint32
      WriteDepth: bool
      DepthCompare: CompareFunction
      AlphaToCoverage: bool }

module ProceduralScenePassSettings =
    let grass =
        { VertexEntry = "grassVs"
          FragmentEntry = "grassFs"
          // Four triangular blades of three vertices per cell; the grid must match GRASS_GRID in GrassDetail.wgsl.
          VertexCount = 12u
          InstanceCount = 180u * 180u
          WriteDepth = true
          DepthCompare = Fenix.Engine.Render.WebGPU.ReversedDepth.nearer
          AlphaToCoverage = true }

    let sky =
        { VertexEntry = "skyVs"
          FragmentEntry = "skyFs"
          VertexCount = 3u
          InstanceCount = 1u
          WriteDepth = false
          DepthCompare = Fenix.Engine.Render.WebGPU.ReversedDepth.nearerOrEqual
          AlphaToCoverage = false }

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
            settings: ProceduralScenePassSettings
        ) : Result<ProceduralScenePass, GpuError> =
        Gpu.attempt (fun () ->
            let spec =
                { RenderPipelineSpec.create
                      $"the {settings.VertexEntry} pipeline"
                      layout
                      shader
                      settings.VertexEntry
                      settings.FragmentEntry
                      SceneTargets.hdrFormat with
                    AlphaToCoverage = settings.AlphaToCoverage }
                |> RenderPipelineSpec.withDepth (
                    DepthStencilSpec.depth depthFormat settings.WriteDepth settings.DepthCompare
                )
                |> RenderPipelineSpec.withSamples (int samples)

            let pipeline = cache.GetOrAdd(spec, gpu.CreateRenderPipeline)
            new ProceduralScenePass(pipeline, settings))

    member _.Encode(pass: RenderPass) =
        pass.SetPipeline(pipeline)
        pass.Draw(int settings.VertexCount, int settings.InstanceCount, 0, 0)
