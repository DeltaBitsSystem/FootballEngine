namespace FootballEngine.Client.Match3D

open System
open System.Collections.Generic
open System.Numerics
open Fenix.Engine.Core

/// The triangles of one optional part (or of the base body, part 0) as one contiguous index range of the mesh.
type CharacterPartRange =
    { Part: int
      FirstIndex: uint32
      IndexCount: uint32 }

/// The whole mesh again with fewer triangles, over the same vertices. Its ranges lie in `CharacterAssetData.DetailIndices`.
type CharacterDetail =
    {
        /// About how far, in metres, its surface lies from the mesh as authored.
        Error: float32
        PartRanges: CharacterPartRange[]
    }

module CharacterDetail =
    // Each step about doubles the last, so one level is close to a pixel wherever an athlete stands.
    let private errors = [| 0.0015f; 0.004f; 0.010f; 0.025f |]

    // Hems are rounded in a few steps, so a sheet ends where the surface turns by 45 degrees between two triangles. At
    // 75 the shirt and its lining were one sheet.
    let private rim = 0.7f

    // A lining covers a limb. Smaller patches facing inward are only hollows, as in a palm or an ear.
    let private smallestLining = 100

    /// Where each joint's bone runs in the bind pose: from the joint to the middle of its children, or on from its
    /// parent when it has none.
    let bones (parents: int[]) (jointNodes: int[]) (inverseBind: Matrix4x4[]) =
        let origins =
            inverseBind
            |> Array.map (fun matrix ->
                let mutable inverse = Matrix4x4.Identity
                Matrix4x4.Invert(matrix, &inverse) |> ignore
                inverse.Translation)

        let jointOf = Dictionary<int, int>()
        jointNodes |> Array.iteri (fun joint node -> jointOf[node] <- joint)

        jointNodes
        |> Array.mapi (fun joint node ->
            let children =
                [| for other in 0 .. jointNodes.Length - 1 do
                       if parents[jointNodes[other]] = node then
                           origins[other] |]

            let finish =
                if children.Length > 0 then
                    Array.fold (+) Vector3.Zero children / float32 children.Length
                else
                    match jointOf.TryGetValue parents[node] with
                    | true, parent -> origins[joint] * 2.0f - origins[parent]
                    | _ -> origins[joint]

            struct (origins[joint], finish))

    let private fromBone (struct (start: Vector3, finish: Vector3)) point =
        let along = finish - start
        let length = along.LengthSquared()

        if length < 1e-10f then
            point - start
        else
            point
            - (start
               + along * Math.Clamp(Vector3.Dot(point - start, along) / length, 0.0f, 1.0f))

    /// Without the linings: whole sheets that face the bone they cover. Cloth is authored with both faces a millimetre
    /// apart, so moving either by more than that would push the lining through the cloth.
    let withoutLinings (positions: Vector3[]) (boneOf: int -> struct (Vector3 * Vector3)) (indices: uint32[]) =
        let count = indices.Length / 3

        let corner triangle offset =
            positions[int indices[triangle * 3 + offset]]

        let crosses =
            Array.init count (fun t -> Vector3.Cross(corner t 1 - corner t 0, corner t 2 - corner t 0))

        let normals = crosses |> Array.map Vector3.Normalize
        let sheet = Array.init count id

        let rec root triangle =
            if sheet[triangle] = triangle then
                triangle
            else
                sheet[triangle] <- sheet[sheet[triangle]]
                root sheet[triangle]

        let edges = Dictionary<struct (Vector3 * Vector3), int>()

        for triangle in 0 .. count - 1 do
            for offset in 0..2 do
                edges[struct (corner triangle offset, corner triangle ((offset + 1) % 3))] <- triangle

        for triangle in 0 .. count - 1 do
            for offset in 0..2 do
                match edges.TryGetValue(struct (corner triangle ((offset + 1) % 3), corner triangle offset)) with
                | true, other when Vector3.Dot(normals[triangle], normals[other]) > rim ->
                    sheet[root triangle] <- root other
                | _ -> ()

        let outward = Array.zeroCreate<float32> count
        let size = Array.zeroCreate<int> count

        for triangle in 0 .. count - 1 do
            let centre = (corner triangle 0 + corner triangle 1 + corner triangle 2) / 3.0f
            let away = fromBone (boneOf (int indices[triangle * 3])) centre
            let into = root triangle
            size[into] <- size[into] + 1
            outward[into] <- outward[into] + Vector3.Dot(crosses[triangle], away)

        [| for triangle in 0 .. count - 1 do
               let whole = root triangle

               if outward[whole] >= 0.0f || size[whole] < smallestLining then
                   yield! indices[triangle * 3 .. triangle * 3 + 2] |]

    /// The authored ranges, then every part again at each step, with all their indices in one buffer.
    let levels positions boneOf (indices: uint32[]) (ranges: CharacterPartRange[]) =
        let all = ResizeArray<uint32> indices

        let coarser =
            ranges
            |> Array.Parallel.map (fun range ->
                let first = int range.FirstIndex
                let part = indices[first .. first + int range.IndexCount - 1]

                // Hair is loose sheets with no inside to tell from an outside.
                let visible =
                    if range.Part = 0 then
                        withoutLinings positions boneOf part
                    else
                        part

                MeshSimplifier.levels positions visible errors)

        let level index error =
            { Error = error
              PartRanges =
                Array.map2
                    (fun range (levels: uint32[][]) ->
                        let first = uint32 all.Count
                        all.AddRange levels[index]

                        { range with
                            FirstIndex = first
                            IndexCount = uint32 levels[index].Length })
                    ranges
                    coarser }

        let details =
            Array.append [| { Error = 0.0f; PartRanges = ranges } |] (Array.mapi level errors)

        details, all.ToArray()
