module FootballEngine.Client.Tests.Match3DFoundationTests

open System
open Expecto
open Fenix.Gpu
open FootballEngine.Client.Match3D
open Silk.NET.WebGPU

type private DisposableItem(value: int, released: ResizeArray<int>) =
    member _.Value = value

    interface IDisposable with
        member _.Dispose() = released.Add value

type private PipelineKey =
    { Fragment: ColorTargetSpec
      Depth: DepthStencilSpec option
      Samples: int }

let private opaqueTarget = ColorTargetSpec.opaque TextureFormat.Rgba16float

let private additiveTarget =
    ColorTargetSpec.blended TextureFormat.Rgba16float ColorBlend.Additive

let private depthState =
    DepthStencilSpec.depth TextureFormat.Depth24Plus true CompareFunction.Less

let private opaqueKey: PipelineKey =
    { Fragment = opaqueTarget
      Depth = None
      Samples = 4 }

let private sameOpaqueKey: PipelineKey =
    { Fragment = ColorTargetSpec.opaque TextureFormat.Rgba16float
      Depth = None
      Samples = 4 }

let tests =
    testList
        "Match3D foundation"
        [ testCase "shader segments are concatenated in the order they are given" (fun _ ->
              Expect.equal
                  (ShaderLibrary.compose [ "constants;"; "lighting;"; "surface;" ])
                  "constants;lighting;surface;"
                  "order"

              Expect.equal (ShaderLibrary.compose [ "b"; "a" ]) "ba" "reversed input stays reversed"
              Expect.equal (ShaderLibrary.compose []) "" "no segments compose to empty source")
          testCase "a missing shader file is reported with its name rather than a generic failure" (fun _ ->
              let name = "NoSuchShaderForTests.wgsl"

              match ShaderLibrary.readFile name with
              | Error(ShaderCompile(file, message)) ->
                  Expect.equal file name "file name is carried in the error"
                  Expect.stringContains message "missing" "message says the file is missing"
              | other -> failtestf "expected ShaderCompile for a missing file, got %A" other)
          testCase "an equal key returns the first pipeline and never builds a second one" (fun _ ->
              let released = ResizeArray<int>()
              use cache = new PipelineCache<PipelineKey, DisposableItem>()
              let builds = ref 0

              let build _ =
                  builds.Value <- builds.Value + 1
                  new DisposableItem(builds.Value, released)

              let first = cache.GetOrAdd(opaqueKey, build)
              let second = cache.GetOrAdd(sameOpaqueKey, build)

              Expect.equal first.Value 1 "first build"
              Expect.equal second.Value 1 "cache hit returns the stored pipeline"
              Expect.equal builds.Value 1 "one build for equal keys"
              Expect.equal cache.Count 1 "one entry")
          testCase "a key that differs in blend or depth state is a separate pipeline" (fun _ ->
              let released = ResizeArray<int>()
              use cache = new PipelineCache<PipelineKey, DisposableItem>()
              let builds = ref 0

              let build _ =
                  builds.Value <- builds.Value + 1
                  new DisposableItem(builds.Value, released)

              cache.GetOrAdd(opaqueKey, build) |> ignore

              cache.GetOrAdd(
                  { opaqueKey with
                      Fragment = additiveTarget },
                  build
              )
              |> ignore

              cache.GetOrAdd(
                  { opaqueKey with
                      Depth = Some depthState },
                  build
              )
              |> ignore

              cache.GetOrAdd({ opaqueKey with Samples = 1 }, build) |> ignore

              Expect.equal builds.Value 4 "each state change builds its own pipeline"
              Expect.equal cache.Count 4 "four entries")
          testCase "a failed build throws and leaves nothing cached" (fun _ ->
              let released = ResizeArray<int>()
              use cache = new PipelineCache<PipelineKey, DisposableItem>()

              Expect.throwsT<GpuException>
                  (fun () ->
                      cache.GetOrAdd(
                          opaqueKey,
                          fun _ -> raise (GpuException(CreationFailed("the test pipeline", "")))
                      )
                      |> ignore)
                  "error is thrown"

              Expect.equal cache.Count 0 "failed pipelines are not stored"
              let retry = cache.GetOrAdd(opaqueKey, fun _ -> new DisposableItem(7, released))
              Expect.equal retry.Value 7 "a later attempt can succeed")
          testCase "disposing the cache releases every pipeline exactly once" (fun _ ->
              let released = ResizeArray<int>()
              let cache = new PipelineCache<PipelineKey, DisposableItem>()

              cache.GetOrAdd(opaqueKey, fun _ -> new DisposableItem(1, released)) |> ignore

              cache.GetOrAdd({ opaqueKey with Samples = 1 }, fun _ -> new DisposableItem(2, released))
              |> ignore

              (cache :> IDisposable).Dispose()
              (cache :> IDisposable).Dispose()

              Expect.equal (released |> Seq.sort |> Seq.toList) [ 1; 2 ] "each value released once")
          testCase "every GPU error names its cause in the text the façade reports" (fun _ ->
              Expect.stringContains (GpuError.describe (AdapterUnavailable "none")) "adapter" "adapter"
              Expect.stringContains (GpuError.describe (DeviceLost "reset")) "reset" "device loss keeps its message"

              Expect.stringContains
                  (GpuError.describe (CreationFailed("a depth texture", "")))
                  "a depth texture"
                  "creation label"

              Expect.stringContains
                  (GpuError.describe (ShaderCompile("PitchSurface.wgsl", "bad token")))
                  "PitchSurface.wgsl"
                  "shader file name"

              Expect.isTrue (GpuError.describe SurfaceLost <> "") "surface loss has a message")
          testCase "a sampled texture entry declares the sample type and dimension the shader expects" (fun _ ->
              let entry = BindGroupLayouts.textureArray 5u ShaderStage.Fragment

              Expect.equal entry.Binding 5u "binding index"
              Expect.equal entry.Texture.SampleType TextureSampleType.Float "float samples"
              Expect.equal entry.Texture.ViewDimension TextureViewDimension.Dimension2DArray "array dimension"
              Expect.equal entry.Texture.Multisampled (Silk.NET.Core.Bool32 0u) "single-sampled"

              let depth = BindGroupLayouts.depthMultisampled 2u ShaderStage.Fragment
              Expect.equal depth.Texture.SampleType TextureSampleType.Depth "depth samples"
              Expect.equal depth.Texture.Multisampled (Silk.NET.Core.Bool32 1u) "multisampled depth")
          testCase "a uniform entry carries the byte size its WGSL struct requires" (fun _ ->
              let entry = BindGroupLayouts.uniform 1u ShaderStage.Fragment 48UL

              Expect.equal entry.Buffer.Type BufferBindingType.Uniform "uniform buffer"
              Expect.equal entry.Buffer.MinBindingSize 48UL "minimum binding size") ]
