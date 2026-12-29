namespace FootballEngine.Client.Match3D

open System
open System.IO
open System.Numerics
open System.Text.Json
open Fenix.Engine.Core
open SharpGLTF.Schema2
open Fenix.Render
open FootballEngine.Client.Animation

type CharacterTextureMip =
    { Width: int
      Height: int
      Pixels: byte[] }

type CharacterTextureData = { Levels: CharacterTextureMip[] }

[<Struct>]
type CharacterLocalPose =
    { Translation: Vector3
      Rotation: Quaternion
      Scale: Vector3 }

type CharacterClip =
    { Id: string
      Duration: float
      NominalSpeed: float
      Loop: bool
      ContactTime: float option
      Frames: CharacterLocalPose[][] }

type CharacterAssetData =
    {
        Batches: DynamicMeshBatchData[]
        /// The mesh's indices sorted by part, base body first: each athlete draws the base and only his own parts.
        PartRanges: CharacterPartRange[]
        /// From the authored mesh to the coarsest, for athletes ever further from the lens.
        Details: CharacterDetail[]
        DetailIndices: uint32[]
        Albedo: CharacterTextureData
        NormalRoughness: CharacterTextureData
        Parents: int[]
        LeftLeg: struct (int * int * int * int)
        RightLeg: struct (int * int * int * int)
        JointNodes: int[]
        InverseBind: Matrix4x4[]
        Clips: Map<string, CharacterClip>
        Rig: RigDefinition
        JointCount: int
        /// The appearance catalogue: the part each style draws and the palettes the shader dresses players with.
        Dress: DressCatalogue
        Shapes: ShapeCatalogue
        /// The base body every athlete's own is derived from, vertex for vertex the mesh in Batches.
        Surface: BodySurface
    }

module CharacterAsset =
    let private invalidData message = raise (InvalidDataException message)

    let private finiteVector (v: Vector4) =
        Single.IsFinite v.X
        && Single.IsFinite v.Y
        && Single.IsFinite v.Z
        && Single.IsFinite v.W

    /// Maps in parallel but fails like a loop would: the first failing item in order is the one reported, with its
    /// own exception, so a broken pack gives the same message however the threads were scheduled.
    let private parallelInOrder (map: 'a -> 'b) (items: 'a array) : 'b array =
        let results =
            items
            |> Array.Parallel.map (fun item ->
                try
                    Ok(map item)
                with error ->
                    Error error)

        results
        |> Array.map (function
            | Ok value -> value
            | Error error -> raise error)

    let private read (path: string) =
        use metadata =
            JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(path, null) + "-motion.json"))

        let manifest = metadata.RootElement

        if
            manifest.GetProperty("schemaVersion").GetInt32() <> 4
            || manifest.GetProperty("rigSchemaVersion").GetInt32() <> 2
        then
            invalidData "Unsupported character or rig schema. Rebuild the first-party pack."

        let expectedHash = manifest.GetProperty("file").GetProperty("sha256").GetString()

        match AssetFile.readVerified path expectedHash with
        | Ok _ -> ()
        | Error error -> invalidData (AssetError.describe error)

        let geometry = manifest.GetProperty("rigGeometry")

        if
            geometry.GetProperty("version").GetInt32() <> 1
            || not (
                String.Equals(
                    geometry.GetProperty("glbSha256").GetString(),
                    expectedHash,
                    StringComparison.OrdinalIgnoreCase
                )
            )
        then
            invalidData "Character rig geometry does not match the GLB."

        let atlas = manifest.GetProperty("atlas")

        let materialNames =
            atlas.GetProperty("materials").EnumerateArray()
            |> Seq.map (fun value -> value.GetString())
            |> Seq.toArray

        let tileNames =
            atlas.GetProperty("tiles").EnumerateArray()
            |> Seq.map (fun value -> value.GetString())
            |> Seq.toArray

        if
            atlas.GetProperty("columns").GetInt32() <> 4
            || atlas.GetProperty("rows").GetInt32() <> 4
            || materialNames <> AthleteMaterial.atlasMaterials
            || tileNames <> AthleteMaterial.tileMaterials
        then
            invalidData "Unsupported athlete material atlas layout. Rebuild the first-party pack."

        let dress =
            AthleteDress.parse (manifest.GetProperty("appearance")) (atlas.GetProperty("numerals")) 4 4

        // Optional parts (hair styles, beard shells, long sleeves) are mesh nodes of their own; the shader shows a part
        // only on the players whose look names it. Base meshes are part 0, always drawn.
        let parts =
            manifest.GetProperty("parts").EnumerateArray()
            |> Seq.map (fun part -> part.GetProperty("node").GetString(), part.GetProperty("part").GetInt32())
            |> Map.ofSeq

        if parts |> Map.exists (fun _ part -> part < 1 || part > 255) then
            invalidData "Character part ids must be 1 to 255."

        let readMip (name: string, sha: string, expectedSize) =
            let texturePath = Path.Combine(Path.GetDirectoryName path, name)

            let bytes =
                match AssetFile.readVerified texturePath sha with
                | Ok bytes -> bytes
                | Error error -> invalidData (AssetError.describe error)

            match Png.decode bytes with
            | Error err -> invalidData $"Cannot decode character texture '{name}': {err}"
            | Ok img ->
                if img.Width <> expectedSize || img.Height <> expectedSize then
                    invalidData $"Character texture '{name}' has invalid mip dimensions."

                { Width = img.Width
                  Height = img.Height
                  Pixels = img.Pixels }

        let mipSource (entry: JsonElement) size =
            entry.GetProperty("path").GetString(), entry.GetProperty("sha256").GetString(), size

        /// The full level and its eight offline mips, read from the manifest before any pixel is decoded.
        let textureSources name (kind: string) =
            let entry =
                manifest.GetProperty("textures").EnumerateArray()
                |> Seq.tryFind (fun entry -> entry.GetProperty("path").GetString() = name)
                |> Option.defaultWith (fun () ->
                    invalidData $"Character texture '{name}' is missing from the manifest.")

            let mips =
                manifest.GetProperty("mips").GetProperty(kind).EnumerateArray() |> Seq.toArray

            if mips.Length <> 8 then
                invalidData $"Character texture '{name}' needs eight offline mips."

            Array.append
                [| mipSource entry 4096 |]
                (mips
                 |> Array.mapi (fun index mip ->
                     let size = 4096 >>> (index + 1)

                     if
                         mip.GetProperty("width").GetInt32() <> size
                         || mip.GetProperty("height").GetInt32() <> size
                     then
                         invalidData $"Character texture '{name}' has an incompatible mip manifest."

                     mipSource mip size))

        let albedoSources = textureSources "player-albedo.png" "albedo"
        let normalSources = textureSources "player-normal-roughness.png" "normalRoughness"

        // PNG decoding was most of the viewer's start-up; the eighteen images are independent, so they decode at once.
        let decoded = Array.append albedoSources normalSources |> parallelInOrder readMip

        let albedo = { Levels = decoded[.. albedoSources.Length - 1] }

        let normalRoughness = { Levels = decoded[albedoSources.Length ..] }

        let coordinates = manifest.GetProperty("coordinates")

        if
            coordinates.GetProperty("up").GetString() <> "+Y"
            || coordinates.GetProperty("forward").GetString() <> "+Z"
            || coordinates.GetProperty("units").GetString() <> "metres"
        then
            invalidData "Character coordinates must be metres, Y-up and Z-forward."

        let model = ModelRoot.Load path

        if model.LogicalSkins.Count <> 1 then
            invalidData "Character pack must contain exactly one skin."

        let skin = model.LogicalSkins[0]

        if
            skin.JointsCount <> manifest.GetProperty("joints").GetInt32()
            || skin.JointsCount <= 0
        then
            invalidData "Character skin does not match the manifest joint count."

        let ordered = ResizeArray<Node>()

        let rec visit (node: Node) =
            ordered.Add node

            for child in node.VisualChildren do
                visit child

        for node in model.LogicalNodes do
            if isNull node.VisualParent then
                visit node

        let nodes = ordered.ToArray()
        let nodeIndices = nodes |> Array.mapi (fun i n -> n.LogicalIndex, i) |> Map.ofArray

        let parents =
            nodes
            |> Array.map (fun n ->
                if isNull n.VisualParent then
                    -1
                else
                    nodeIndices[n.VisualParent.LogicalIndex])

        let jointNodes =
            skin.Joints |> Seq.map (fun n -> nodeIndices[n.LogicalIndex]) |> Seq.toArray

        let inverseBind = skin.InverseBindMatrices |> Seq.toArray

        let leg suffix =
            let node name =
                nodes
                |> Array.tryFindIndex (fun node -> node.Name = name + "." + suffix)
                |> Option.defaultWith (fun () -> invalidData $"Required contact joint '{name}.{suffix}' is missing.")

            struct (node "thigh", node "shin", node "foot", node "toe")

        let semantic name =
            nodes |> Array.findIndex (fun node -> node.Name = name)

        let bind: RigLocalPose[] =
            nodes
            |> Array.map (fun node ->
                let pose = node.LocalTransform

                { Translation = pose.Translation
                  Rotation = pose.Rotation
                  Scale = pose.Scale })

        let bindWorld = Array.create nodes.Length Matrix4x4.Identity

        for node = 0 to nodes.Length - 1 do
            let pose = bind[node]

            let matrix =
                Matrix4x4.CreateFromQuaternion(pose.Rotation)
                * Matrix4x4.CreateTranslation(pose.Translation)

            bindWorld[node] <-
                if parents[node] < 0 then
                    matrix
                else
                    matrix * bindWorld[parents[node]]

        let readVector (item: JsonElement) =
            let values = item.EnumerateArray() |> Seq.map _.GetSingle() |> Seq.toArray

            if values.Length <> 3 || values |> Array.exists (Single.IsFinite >> not) then
                invalidData "Invalid rig geometry point."

            Vector3(values[0], values[1], values[2])

        let limb upper lower ending (points: (Vector3 * Vector3) option) =
            let endpoint = semantic ending
            let mutable inverse = Matrix4x4.Identity

            if not (Matrix4x4.Invert(bindWorld[endpoint], &inverse)) then
                invalidData "Singular contact socket transform."

            let ground, ball =
                match points with
                | Some(ground, ball) -> Vector3.Transform(ground, inverse), Vector3.Transform(ball, inverse)
                | None -> Vector3.Zero, Vector3.Zero

            { Upper = semantic upper
              Lower = semantic lower
              End = endpoint
              Socket = ground
              BallSocket = ball
              SocketNormal = Vector3.TransformNormal(Vector3.UnitY, inverse)
              SocketForward = Vector3.TransformNormal(Vector3.UnitZ, inverse)
              Pole = Vector3.UnitZ
              HingeAxis = Vector3.Zero
              MinimumFlex = 0.025f
              MaximumFlex = 2.60f }

        let arm side =
            let chain = limb ("upper_arm." + side) ("forearm." + side) ("hand." + side) None
            let hand = bindWorld[chain.End].Translation
            let middle = bindWorld[semantic ("middle_01." + side)].Translation
            let index = bindWorld[semantic ("index_01." + side)].Translation
            let little = bindWorld[semantic ("little_01." + side)].Translation
            let direction = Vector3.Normalize(middle - hand)
            let lateral = index - little

            let normal =
                Vector3.Normalize(Vector3.Cross(direction, lateral))
                * (if side = "L" then 1.0f else -1.0f)

            let upperDirection =
                bindWorld[chain.Lower].Translation - bindWorld[chain.Upper].Translation

            let hinge = Vector3.Normalize(Vector3.Cross(-Vector3.UnitZ, upperDirection))
            let mutable handInverse = Matrix4x4.Identity
            let mutable upperInverse = Matrix4x4.Identity

            if
                not (
                    Matrix4x4.Invert(bindWorld[chain.End], &handInverse)
                    && Matrix4x4.Invert(bindWorld[chain.Upper], &upperInverse)
                )
            then
                invalidData "Singular anatomical arm frame."

            { chain with
                Pole = -Vector3.UnitZ
                HingeAxis = Vector3.TransformNormal(hinge, upperInverse)
                SocketNormal = Vector3.TransformNormal(normal, handInverse)
                SocketForward = Vector3.TransformNormal(direction, handInverse) }

        let sockets (side: string) =
            let value = geometry.GetProperty("sockets").GetProperty(side)
            Some(readVector (value.GetProperty("groundWorldBind")), readVector (value.GetProperty("ballWorldBind")))

        // The knee is a hinge. Without its axis the solve read the bend plane from the captured leg, which has none
        // when the leg is nearly straight; it then fell back to the smallest rotation, and a ball touch reaching
        // across a straight stance leg swung the knee 20 to 45 cm sideways in one frame.
        let legChain side =
            let chain = limb ("thigh." + side) ("shin." + side) ("foot." + side) (sockets side)

            let thighDirection =
                bindWorld[chain.Lower].Translation - bindWorld[chain.Upper].Translation

            let hinge = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, thighDirection))
            let mutable thighInverse = Matrix4x4.Identity

            if not (Matrix4x4.Invert(bindWorld[chain.Upper], &thighInverse)) then
                invalidData "Singular anatomical leg frame."

            { chain with
                HingeAxis = Vector3.TransformNormal(hinge, thighInverse) }

        let correctives =
            geometry.GetProperty("supports").EnumerateArray()
            |> Seq.map (fun rule ->
                let support = semantic (rule.GetProperty("support").GetString())
                let source = semantic (rule.GetProperty("source").GetString())

                { Support = support
                  Source = source
                  Weight = rule.GetProperty("weight").GetSingle()
                  SourceBindInverse = Matrix4x4.Transpose(Matrix4x4.CreateFromQuaternion(bind[source].Rotation))
                  SupportBindRotation = Matrix4x4.CreateFromQuaternion(bind[support].Rotation) })
            |> Seq.toArray

        let expectedCorrectives =
            [| for side in [| "L"; "R" |] do
                   for helper, source in
                       [| "hip_support", "thigh"
                          "knee_support", "shin"
                          "elbow_support", "forearm"
                          "axilla_support", "upper_arm" |] do
                       yield semantic (helper + "." + side), semantic (source + "." + side) |]

        if
            correctives.Length <> 8
            || (correctives
                |> Array.exists (fun rule ->
                    rule.Weight <> 0.5f
                    || not (Array.contains (rule.Support, rule.Source) expectedCorrectives)))
            || (correctives |> Array.map _.Support |> Array.distinct |> Array.length) <> 8
        then
            invalidData "Character requires the eight authored half-rotation corrective pairs."

        let rig =
            { Hash = MotionIdentity.rigHash path
              Names = nodes |> Array.map _.Name
              Parents = parents
              DescendantEnds = RigDefinition.descendantEnds parents
              Bind = bind
              JointNodes = jointNodes
              InverseBind = inverseBind
              Correctives = correctives
              LeftLeg = legChain "L"
              RightLeg = legChain "R"
              LeftArm = arm "L"
              RightArm = arm "R"
              Pelvis = semantic "pelvis"
              Torso = semantic "chest"
              Neck = semantic "neck"
              Head = semantic "head" }

        match RigDefinition.validate rig with
        | Ok() -> ()
        | Error message -> invalidData message

        // Sampling every clip at 60 Hz was over a second of the viewer's start-up; each clip reads only its own
        // animation, so they sample in parallel and the result is the same as in order.
        let clips =
            manifest.GetProperty("clips").EnumerateArray()
            |> Seq.toArray
            |> parallelInOrder (fun item ->
                let id = item.GetProperty("id").GetString()
                let duration = item.GetProperty("durationSeconds").GetDouble()

                let animation =
                    model.LogicalAnimations
                    |> Seq.tryFind (fun animation -> animation.Name = id)
                    |> Option.defaultWith (fun () -> invalidData $"Character motion '{id}' is missing from the GLB.")

                if not (Double.IsFinite duration) || duration <= 0.0 then
                    invalidData $"Character motion '{id}' has invalid duration."

                let samples = max 1 (int (ceil (duration * 60.0)))

                let frames =
                    Array.init (samples + 1) (fun index ->
                        let time = float32 (float index / float samples * duration)

                        nodes
                        |> Array.map (fun node ->
                            let transform = node.GetLocalTransform(animation, time)

                            { Translation = transform.Translation
                              Rotation = transform.Rotation
                              Scale = transform.Scale }))

                id,
                { Id = id
                  Duration = duration
                  NominalSpeed = item.GetProperty("nominalSpeedMetersPerSecond").GetDouble()
                  Loop = item.GetProperty("loop").GetBoolean()
                  ContactTime =
                    let contact = item.GetProperty("contact")

                    if contact.ValueKind = JsonValueKind.Null then
                        None
                    else
                        Some(contact.GetProperty("normalizedTime").GetDouble() * duration)
                  Frames = frames })
            |> Map.ofArray

        for id in [ "idle"; "walk"; "run"; "sprint" ] do
            if not (clips.ContainsKey id) then
                invalidData $"Required locomotion motion '{id}' is missing."

        let vertices = ResizeArray<GpuVertex>()
        let blocks = ResizeArray<struct (string * int * int)>()
        let partIndices = Collections.Generic.SortedDictionary<int, ResizeArray<uint32>>()

        for node in nodes do
            if not (isNull node.Mesh) then
                if node.Skin <> skin then
                    invalidData "Every character mesh must be bound to the canonical skin."

                for primitive in node.Mesh.Primitives do
                    if primitive.DrawPrimitiveType <> PrimitiveType.TRIANGLES then
                        invalidData "Character pack contains a non-triangle primitive."

                    let positions = primitive.GetVertexAccessor("POSITION").AsVector3Array()
                    let normals = primitive.GetVertexAccessor("NORMAL").AsVector3Array()
                    let joints = primitive.GetVertexAccessor("JOINTS_0").AsVector4Array()
                    let weights = primitive.GetVertexAccessor("WEIGHTS_0").AsVector4Array()
                    let uvs = primitive.GetVertexAccessor("TEXCOORD_0").AsVector2Array()

                    // How far under a garment each point lies; only the layers a garment covers carry it.
                    let cover (attribute: string) =
                        match primitive.GetVertexAccessor attribute with
                        | null -> Array.zeroCreate<float32> positions.Count
                        | accessor -> accessor.AsScalarArray() |> Seq.toArray

                    let tuck, underSleeve = cover "_TUCK", cover "_SLEEVE"
                    let swing = cover "_SWING"

                    if
                        Seq.concat [ tuck; underSleeve; swing ]
                        |> Seq.exists (fun value -> not (value >= 0.0f && value <= 1.0f))
                    then
                        invalidData "Character contains a cover or a swing outside 0 to 1."

                    let offset = uint32 vertices.Count
                    blocks.Add(struct (node.Name, primitive.LogicalIndex, positions.Count))
                    let part = parts |> Map.tryFind node.Name |> Option.defaultValue 0

                    for i = 0 to positions.Count - 1 do
                        let j, w = joints[i], weights[i]
                        let uv = uvs[i]

                        if
                            not (
                                finiteVector (Vector4(positions[i], 1.0f))
                                && finiteVector (Vector4(normals[i], 0.0f))
                            )
                        then
                            invalidData "Character contains non-finite geometry."

                        if
                            not (Single.IsFinite uv.X && Single.IsFinite uv.Y)
                            || uv.X < 0.0f
                            || uv.X > 1.0f
                            || uv.Y < 0.0f
                            || uv.Y > 1.0f
                        then
                            invalidData "Character contains UVs outside the atlas."

                        let sum = w.X + w.Y + w.Z + w.W

                        if
                            not (finiteVector j && finiteVector w)
                            || abs (sum - 1.0f) > 0.0001f
                            || min (min w.X w.Y) (min w.Z w.W) < 0.0f
                        then
                            invalidData "Character contains invalid skin weights."

                        for joint in [ j.X; j.Y; j.Z; j.W ] do
                            if
                                joint < 0.0f
                                || joint >= float32 skin.JointsCount
                                || MathF.Truncate joint <> joint
                            then
                                invalidData "Character contains an out-of-range joint index."

                        vertices.Add
                            { Position = positions[i]
                              Normal = normals[i]
                              // Athletes take their colours from the atlas and the dress, so this carries the cover: of every kit,
                              // then of long sleeves alone, then how far loose hair swings.
                              Color = Vector4(tuck[i], underSleeve[i], swing[i], 1.0f)
                              Uv = uv
                              RootIndex = 0u
                              Joints = j
                              Weights = w
                              Surface = uint32 StadiumSurface.Plain }

                    for struct (a, b, c) in primitive.GetTriangleIndices() do
                        let surface =
                            match AthleteMaterial.ofTriangle uvs[a] uvs[b] uvs[c] with
                            | ValueSome material -> uint32 material
                            | ValueNone ->
                                invalidData $"Character mesh '{node.Name}' has a triangle on an empty atlas tile."

                        for index in [ a; b; c ] do
                            let vertexIndex = int offset + index

                            vertices[vertexIndex] <-
                                { vertices[vertexIndex] with
                                    Surface = surface }

                        let target =
                            match partIndices.TryGetValue part with
                            | true, list -> list
                            | false, _ ->
                                let list = ResizeArray<uint32>()
                                partIndices[part] <- list
                                list

                        target.Add(offset + uint32 a)
                        target.Add(offset + uint32 b)
                        target.Add(offset + uint32 c)

        if vertices.Count = 0 || not (partIndices.ContainsKey 0) then
            invalidData "Character pack contains no renderable base body."

        let indices = ResizeArray<uint32>()

        let partRanges =
            [| for pair in partIndices ->
                   let first = uint32 indices.Count
                   indices.AddRange pair.Value

                   { Part = pair.Key
                     FirstIndex = first
                     IndexCount = uint32 pair.Value.Count } |]

        let details, detailIndices =
            let bones = CharacterDetail.bones parents jointNodes inverseBind

            // The order of a vertex's four weights means nothing.
            let boneOf vertex =
                let joints, weights = vertices[vertex].Joints, vertices[vertex].Weights
                let mutable strongest = 0

                for i in 1..3 do
                    if weights[i] > weights[strongest] then
                        strongest <- i

                bones[int joints[strongest]]

            CharacterDetail.levels
                (Array.init vertices.Count (fun i -> vertices[i].Position))
                boneOf
                (indices.ToArray())
                partRanges

        let shapes =
            let entry = manifest.GetProperty("shapes")

            let file =
                Path.Combine(Path.GetDirectoryName path, entry.GetProperty("file").GetString())

            match AssetFile.readVerified file (entry.GetProperty("sha256").GetString()) with
            | Error error -> invalidData (AssetError.describe error)
            | Ok payload ->
                AthleteShape.parse
                    entry
                    payload
                    (blocks.ToArray())
                    (jointNodes |> Array.map (fun node -> rig.Names[node]))

        if shapes.VertexCount <> vertices.Count then
            invalidData "The athlete shapes do not cover the character's vertices."

        let surface =
            let pos = Array.init vertices.Count (fun i -> vertices[i].Position)
            let nrm = Array.init vertices.Count (fun i -> vertices[i].Normal)
            let jts = Array.init vertices.Count (fun i -> vertices[i].Joints)
            let wts = Array.init vertices.Count (fun i -> vertices[i].Weights)
            let anatomy = AthleteAnatomy.buildMap pos nrm jts wts (blocks.ToArray()) rig
            AthleteShape.surface pos nrm (indices.ToArray()) anatomy

        // Instance identity selects transforms, palettes and kit UVs on the GPU, not duplicated geometry.
        { Batches =
            [| { MaterialName = "FE first-party skinned players"
                 Vertices = vertices.ToArray()
                 Indices = indices.ToArray() } |]
          PartRanges = partRanges
          Details = details
          DetailIndices = detailIndices
          Albedo = albedo
          NormalRoughness = normalRoughness
          Parents = parents
          LeftLeg = leg "L"
          RightLeg = leg "R"
          JointNodes = jointNodes
          InverseBind = inverseBind
          Clips = clips
          Rig = rig
          JointCount = skin.JointsCount
          Dress = dress
          Shapes = shapes
          Surface = surface }

    let load path =
        try
            Ok(read path)
        with
        | :? InvalidDataException as error -> Error error.Message
        | :? IOException as error -> Error error.Message
        | :? JsonException as error -> Error error.Message
        | :? ArgumentException as error -> Error error.Message
        | :? InvalidOperationException as error -> Error error.Message
        | :? Collections.Generic.KeyNotFoundException as error -> Error error.Message

module CharacterPose =
    let contactSampleTime (clip: CharacterClip) started contact ended time =
        let marker = clip.ContactTime |> Option.defaultValue (clip.Duration * 0.5)

        if time <= contact then
            marker * Math.Clamp((time - started) / max 1e-9 (contact - started), 0.0, 1.0)
        else
            marker
            + (clip.Duration - marker)
              * Math.Clamp((time - contact) / max 1e-9 (ended - contact), 0.0, 1.0)

    let createScratch (asset: CharacterAssetData) =
        Array.create asset.Parents.Length Matrix4x4.Identity

    let sampleInto
        (asset: CharacterAssetData)
        (clip: CharacterClip)
        time
        (world: Matrix4x4[])
        (palette: Matrix4x4[])
        offset
        =
        let time =
            if clip.Loop then
                ((time % clip.Duration) + clip.Duration) % clip.Duration
            else
                Math.Clamp(time, 0.0, clip.Duration)

        let position = time / clip.Duration * float (clip.Frames.Length - 1)
        let first = min (clip.Frames.Length - 1) (int (floor position))
        let second = min (clip.Frames.Length - 1) (first + 1)
        let blend = float32 (position - float first)

        for node = 0 to world.Length - 1 do
            let a, b = clip.Frames[first][node], clip.Frames[second][node]

            let local =
                Matrix4x4.CreateScale(Vector3.Lerp(a.Scale, b.Scale, blend))
                * Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(a.Rotation, b.Rotation, blend))
                * Matrix4x4.CreateTranslation(Vector3.Lerp(a.Translation, b.Translation, blend))

            world[node] <-
                if asset.Parents[node] < 0 then
                    local
                else
                    local * world[asset.Parents[node]]

        for joint = 0 to asset.JointCount - 1 do
            palette[offset + joint] <- asset.InverseBind[joint] * world[asset.JointNodes[joint]]

    let private rotationBetween (a: Vector3) (b: Vector3) =
        let a, b = Vector3.Normalize a, Vector3.Normalize b
        let dot = Math.Clamp(Vector3.Dot(a, b), -1.0f, 1.0f)

        if dot > 0.99999f then
            Quaternion.Identity
        elif dot < -0.99999f then
            let basis = if abs a.X < 0.9f then Vector3.UnitX else Vector3.UnitY
            Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(a, basis)), MathF.PI)
        else
            Quaternion.Normalize(Quaternion(Vector3.Cross(a, b), 1.0f + dot))

    let private rotateDescendants (asset: CharacterAssetData) (world: Matrix4x4[]) root rotation =
        let pivot = world[root].Translation

        let delta =
            Matrix4x4.CreateTranslation(-pivot)
            * Matrix4x4.CreateFromQuaternion(rotation)
            * Matrix4x4.CreateTranslation(pivot)

        for node = root to world.Length - 1 do
            let mutable ancestor = node

            while ancestor > root do
                ancestor <- asset.Parents[ancestor]

            if ancestor = root then
                world[node] <- world[node] * delta

    /// Two rigid rotations preserve bone lengths; unreachable targets clamp rather than stretching the boot.
    let alignFootInto
        (asset: CharacterAssetData)
        leftFoot
        (target: Vector3)
        weight
        (world: Matrix4x4[])
        (palette: Matrix4x4[])
        offset
        =
        let struct (hipNode, kneeNode, ankleNode, toeNode) =
            if leftFoot then asset.LeftLeg else asset.RightLeg

        let hip = world[hipNode].Translation
        let knee = world[kneeNode].Translation
        let ankle = world[ankleNode].Translation
        let upper, lower = Vector3.Distance(hip, knee), Vector3.Distance(knee, ankle)

        let desiredToe =
            Vector3.Lerp(world[toeNode].Translation, target, Math.Clamp(weight, 0.0f, 1.0f))

        let desiredAnkle = desiredToe - (world[toeNode].Translation - ankle)
        let delta = desiredAnkle - hip

        if delta.LengthSquared() > 1e-8f && upper > 1e-5f && lower > 1e-5f then
            let distance =
                Math.Clamp(delta.Length(), abs (upper - lower) + 1e-5f, upper + lower - 1e-5f)

            let forward = Vector3.Normalize delta
            let projected = knee - hip - forward * Vector3.Dot(knee - hip, forward)

            let pole =
                if projected.LengthSquared() > 1e-8f then
                    Vector3.Normalize projected
                else
                    let basis =
                        if abs forward.Y < 0.9f then
                            Vector3.UnitY
                        else
                            Vector3.UnitZ

                    Vector3.Normalize(Vector3.Cross(forward, basis))

            let along =
                (upper * upper + distance * distance - lower * lower) / (2.0f * distance)

            let height = MathF.Sqrt(max 0.0f (upper * upper - along * along))
            let desiredKnee = hip + forward * along + pole * height
            rotateDescendants asset world hipNode (rotationBetween (knee - hip) (desiredKnee - hip))
            let newKnee, newAnkle = world[kneeNode].Translation, world[ankleNode].Translation

            rotateDescendants
                asset
                world
                kneeNode
                (rotationBetween (newAnkle - newKnee) (hip + forward * distance - newKnee))

            let solvedAnkle, solvedToe =
                world[ankleNode].Translation, world[toeNode].Translation

            if Vector3.DistanceSquared(desiredToe, solvedAnkle) > 1e-8f then
                rotateDescendants
                    asset
                    world
                    ankleNode
                    (rotationBetween (solvedToe - solvedAnkle) (desiredToe - solvedAnkle))

            for joint = 0 to asset.JointCount - 1 do
                palette[offset + joint] <- asset.InverseBind[joint] * world[asset.JointNodes[joint]]
