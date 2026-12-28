namespace FootballEngine.Client.Match3D

open System
open Fenix.Engine.Core

/// What fills the stands, at each level it is drawn at.
type StandLevels =
    {
        /// About how far, in metres, each level lies from the mesh as authored; the first is that mesh.
        Errors: float32[]
        /// By level, and then by kind: each spectator of `crowd.bin`, or the only kind of seat.
        Ranges: KitRange[][]
    }

/// Tens of thousands of people and seats sit in one picture, most of them twenty or thirty pixels tall. Authored levels
/// switched by distance drew six million triangles a frame there, several to a pixel; these follow the picture.
module StandDetail =
    /// How far an edge of the crowd may be off; tighter than a full pixel so 1080p stands match 1440p clarity.
    let private allowedPixels = 0.75f

    /// From this error on every seated person is the same silhouette, and so is everyone standing.
    let private silhouette = 0.06f

    // A person covers his seat but for its rim, which may then be off by more.
    let private underPerson = 3.0f

    let level (levels: StandLevels) scale =
        DetailLevel.choose allowedPixels levels.Errors scale

    let levelUnderPerson (levels: StandLevels) scale =
        DetailLevel.choose (allowedPixels * underPerson) levels.Errors scale

    let isSilhouette (levels: StandLevels) level = levels.Errors[level] >= silhouette

    let private part (indices: uint32[]) (range: KitRange) =
        indices.AsSpan(int range.First, int range.Count).ToArray()

    /// Puts the simplified levels behind the indices a mesh already has.
    let private append (indices: uint32[]) (levels: uint32[][][]) =
        let mutable first = indices.Length

        let ranges =
            levels
            |> Array.map (
                Array.map (fun triangles ->
                    let range =
                        { First = uint32 first
                          Count = uint32 triangles.Length }

                    first <- first + triangles.Length
                    range)
            )

        ranges, Array.concat (Seq.append [ indices ] (Seq.collect id levels))

    /// The levels of every spectator, and the crowd's indices with those levels added.
    let people (crowd: CrowdMesh.CrowdMeshData) : StandLevels * uint32[] =
        let positions = crowd.Vertices |> Array.map _.Position

        // Each authored mesh is the source of the steps that come after it.
        let fromClose, fromMiddle, fromFar =
            [| 0.004f; 0.008f |], [| 0.015f; 0.025f; 0.04f |], [| 0.1f |]

        let close (v: CrowdMesh.CrowdVariant) =
            { First = v.Lod0First
              Count = v.Lod0Count }

        let middle (v: CrowdMesh.CrowdVariant) =
            { First = v.Lod1First
              Count = v.Lod1Count }

        let far (v: CrowdMesh.CrowdVariant) =
            { First = v.Lod2First
              Count = v.Lod2Count }

        let simplified =
            crowd.Variants
            |> Array.Parallel.map (fun person ->
                let from range errors =
                    MeshSimplifier.levels positions (part crowd.Indices range) errors

                Array.concat
                    [ from (close person) fromClose
                      from (middle person) fromMiddle
                      from (far person) fromFar ])
            |> Array.transpose

        let ranges, indices = append crowd.Indices simplified
        let last = ranges.Length - 1

        { Errors = Array.concat [ [| 0.0f |]; fromClose; fromMiddle; [| silhouette |]; fromFar ]
          Ranges =
            Array.concat
                [ [| Array.map close crowd.Variants |]
                  ranges[.. last - 1]
                  [| Array.map far crowd.Variants |]
                  ranges[last..] ] },
        indices

    /// The levels of the seat, and the kit's indices with those levels added.
    let seats (kit: StadiumKitData) (seatPiece: int) : StandLevels * uint32[] =
        let positions = kit.Vertices |> Array.map _.Position
        let authored = kit.Pieces[seatPiece].Lods |> Array.map _.Opaque
        let fromClose, fromMiddle = [| 0.002f; 0.005f |], [| 0.01f; 0.025f |]

        let from range errors =
            MeshSimplifier.levels positions (part kit.Indices range) errors
            |> Array.map Array.singleton

        let ranges, indices =
            append kit.Indices (Array.append (from authored[0] fromClose) (from authored[1] fromMiddle))

        { // The last is one slab for the back and one for the seat.
          Errors = Array.concat [ [| 0.0f |]; fromClose; fromMiddle; [| 0.12f |] ]
          Ranges = Array.concat [ [| [| authored[0] |] |]; ranges; [| [| authored[2] |] |] ] },
        indices
