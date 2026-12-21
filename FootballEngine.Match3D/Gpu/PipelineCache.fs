namespace FootballEngine.Client.Match3D

open System
open System.Runtime.InteropServices
open Fenix.Gpu
open Fenix.Engine.Render.WebGPU
open Silk.NET.WebGPU

/// The viewer's WGSL, embedded in this assembly so a missing file cannot fail at runtime. Generated modules (the
/// camera struct, constants decided in F#) are added per shader by name and pulled in with `#import`.
module ViewerShaders =
    let library = ShaderLibrary.ofAssembly (Reflection.Assembly.GetExecutingAssembly())

    let source (name: string) = ShaderLibrary.tryFind name library

    let build (gpu: GpuDevice) (entry: string) (generated: (string * string) list) : Result<GpuShader, GpuError> =
        generated
        |> List.fold (fun shaders (name, text) -> ShaderLibrary.add name text shaders) library
        |> ShaderLibrary.build gpu entry

module GpuVertexLayout =
    let full: VertexBufferSpec =
        VertexBufferSpec.perVertex
            [ VertexFormat.Float32x3
              VertexFormat.Float32x3
              VertexFormat.Float32x4
              VertexFormat.Float32x2
              VertexFormat.Uint32
              VertexFormat.Float32x4
              VertexFormat.Float32x4
              VertexFormat.Uint32 ]

    let positionUv: VertexBufferSpec =
        { Stride = uint64 (Marshal.SizeOf<GpuVertex>())
          StepMode = VertexStepMode.Vertex
          Attributes =
            [| { Format = VertexFormat.Float32x3
                 Offset = 0UL
                 Location = 0u }
               { Format = VertexFormat.Float32x2
                 Offset = 40UL
                 Location = 1u } |] }

type RenderPipelineCache = PipelineCache<RenderPipelineSpec, GpuRenderPipeline>
