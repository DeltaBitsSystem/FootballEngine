module FootballEngine.Client.Tests.CrowdMeshTests

open System
open System.IO
open System.Text
open Expecto
open Fenix.Engine.Core
open FootballEngine.Client.Match3D

let private committed =
    Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer", "crowd.bin")

let private u32s (values: uint32 seq) =
    values |> Seq.collect BitConverter.GetBytes |> Array.ofSeq

let private crowdFile (variants: uint32 list list) (vertexCount: int) (indices: uint32 list) =
    ChunkFile.write
        "FECRWD02"
        1u
        [ { Id = "VARS"
            Data = ReadOnlyMemory(u32s (variants |> List.concat)) }
          { Id = "VERT"
            Data = ReadOnlyMemory(Array.zeroCreate<byte> (vertexCount * 36)) }
          { Id = "INDX"
            Data = ReadOnlyMemory(u32s indices) } ]

let private withCopy (bytes: byte[]) (action: string -> unit) =
    let path =
        Path.Combine(Path.GetTempPath(), $"football-crowd-test-{Guid.NewGuid():N}.bin")

    File.WriteAllBytes(path, bytes)

    try
        action path
    finally
        File.Delete path

let private loadOk path =
    match CrowdMesh.load path with
    | Ok data -> data
    | Error message -> failtest message

let tests =
    testList
        "CrowdMesh"
        [ test "the committed crowd.bin loads with the counts of the v3 file it was converted from" {
              let data = loadOk committed

              Expect.equal data.Variants.Length 4 "variants"
              Expect.equal data.Vertices.Length 17514 "vertices"
              Expect.equal data.Indices.Length 49812 "indices"
              Expect.equal data.Variants[0].Lod0Count 9984u "variant 0 LOD0 indices"
              Expect.equal data.Variants[3].Lod2First 49188u "variant 3 LOD2 starts"

              Expect.isTrue
                  (data.Indices |> Array.forall (fun index -> int index < data.Vertices.Length))
                  "every index addresses a vertex"

              Expect.isTrue
                  (data.Vertices
                   |> Array.forall (fun vertex -> vertex.Joints.X >= 0f && vertex.Joints.X <= 3f))
                  "every vertex is tagged with a variant"
          }

          test "a byte flipped in a copy of the committed file is an Error, not an exception" {
              let bytes = File.ReadAllBytes committed

              for index in [ 9; 40; 1000; bytes.Length / 2; bytes.Length - 1 ] do
                  let corrupt = Array.copy bytes
                  corrupt[index] <- corrupt[index] ^^^ 0xFFuy

                  withCopy corrupt (fun path ->
                      match CrowdMesh.load path with
                      | Error _ -> ()
                      | Ok _ -> failtest $"byte {index} flipped still loads")
          }

          test "a file with the old FECRWD01 magic is reported as unsupported" {
              let magic = Encoding.ASCII.GetBytes "FECRWD01"
              let header = u32s [ 3u; 4u; 17514u; 49812u ]
              let old = Array.concat [ magic; header; Array.zeroCreate<byte> 32 ]

              withCopy old (fun path ->
                  match CrowdMesh.load path with
                  | Error message -> Expect.stringContains message "FECRWD01" "names the format found"
                  | Ok _ -> failtest "the v3 layout loads")
          }

          test "a well-formed file loads, and an index past the vertices is an Error" {
              let valid = crowdFile [ [ 0u; 3u; 0u; 0u; 0u; 0u ] ] 3 [ 0u; 1u; 2u ]
              let outOfRange = crowdFile [ [ 0u; 3u; 0u; 0u; 0u; 0u ] ] 3 [ 0u; 1u; 3u ]
              let ragged = crowdFile [ [ 0u; 2u; 0u; 0u; 0u; 0u ] ] 3 [ 0u; 1u; 2u ]
              let beyondIndices = crowdFile [ [ 0u; 3u; 3u; 3u; 0u; 0u ] ] 3 [ 0u; 1u; 2u ]

              withCopy valid (fun path ->
                  let data = loadOk path
                  Expect.equal data.Indices [| 0u; 1u; 2u |] "indices round-trip"
                  Expect.equal data.Variants[0].Lod0Count 3u "variant round-trip")

              withCopy outOfRange (fun path ->
                  match CrowdMesh.load path with
                  | Error message -> Expect.stringContains message "beyond" "vertex range is checked"
                  | Ok _ -> failtest "an index past the vertices loads")

              withCopy ragged (fun path ->
                  Expect.isError (CrowdMesh.load path) "a LOD count that is not whole triangles")

              withCopy beyondIndices (fun path ->
                  Expect.isError (CrowdMesh.load path) "a LOD range past the index buffer")
          }

          test "a missing file is an Error naming the path" {
              let path = Path.Combine(AppContext.BaseDirectory, "no-such-crowd.bin")

              match CrowdMesh.load path with
              | Error message -> Expect.stringContains message "missing" "reports the asset as missing"
              | Ok _ -> failtest "a missing file loads"
          } ]
