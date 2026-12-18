namespace FootballEngine.Client.Match3D

open System
open System.IO
open System.Runtime.InteropServices
open Fenix.Gpu
open Fenix.Engine.Render.WebGPU
open Silk.NET.WebGPU

module ShaderLibrary =
    let compose (segments: string list) : string = String.Concat segments

    let shaderDirectory () =
        Path.Combine(AppContext.BaseDirectory, "Match3D", "Shaders")

    let readFile (name: string) : Result<string, GpuError> =
        let path = Path.Combine(shaderDirectory (), name)

        if File.Exists path then
            Ok(File.ReadAllText path)
        else
            Error(ShaderCompile(name, $"the shader file is missing at {path}"))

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
