namespace FootballEngine.Client.Match3D

open System
open System.Collections.Generic
open System.IO
open System.Numerics
open System.Text.Json
open Fenix.Engine.Core
open System.Text.RegularExpressions
open System.Threading.Tasks
open SharpGLTF.Schema2
open Fenix.Render

/// An index range inside the kit's single shared index buffer.
[<Struct>]
type KitRange = { First: uint32; Count: uint32 }

type KitLod =
    {
        FromDistance: float32
        /// Depth-writing geometry, drawn by the scene pipeline and the shadow caster.
        Opaque: KitRange
        /// Glass, polycarbonate and nets: composited after opaque geometry and never casting shadows.
        Blended: KitRange
    }

type KitPiece =
    {
        Id: string
        Lods: KitLod[]
        /// Blender piece space (z up, +y towards the pitch), the frame the layout places pieces in.
        BoundsCentre: Vector3
        BoundsRadius: float32
        /// Width, height and channel of the piece's LED screen.
        Screen: Vector3 option
    }

/// How the kit vertex shader moves a material in the wind (StadiumScene.wgsl): a flag's post and what rides on it bend
/// from the socket, and its cloth also waves. The value travels in the vertex's Joints.w.
type KitWind =
    | Still = 0
    | Post = 1
    | Cloth = 2

type KitMaterial =
    | Textured of layer: int * tint: Vector3 * tintRole: bool * alphaMask: bool
    | Flat of
        baseColor: Vector3 *
        roughness: float32 *
        metallic: float32 *
        opacity: float32 *
        tintRole: bool *
        wind: KitWind
    | Led of baseColor: Vector3 * roughness: float32
    | Lamp of baseColor: Vector3 * roughness: float32

type StadiumKitData =
    {
        Pieces: KitPiece[]
        Vertices: GpuVertex[]
        Indices: uint32[]
        /// Stand, roof and glazing geometry generated at runtime shares the kit's materials.
        Materials: IReadOnlyDictionary<string, KitMaterial>
    }

module StadiumKit =
    let private invalidData message = raise (InvalidDataException message)

    let private vector3 (element: JsonElement) =
        Vector3(element[0].GetSingle(), element[1].GetSingle(), element[2].GetSingle())

    let private optional (element: JsonElement) (name: string) =
        match element.TryGetProperty name with
        | true, value -> Some value
        | false, _ -> None

    // Blender appends ".001" when a material name collides during export; the kit id is the name before it.
    let private materialSuffix = Regex(@"\.\d{3}$", RegexOptions.Compiled)

    let materialId (gltfName: string) =
        let trimmed =
            if gltfName.StartsWith("kit.", StringComparison.Ordinal) then
                gltfName.Substring 4
            else
                gltfName

        materialSuffix.Replace(trimmed, "")

    let private parseMaterial (element: JsonElement) =
        let tintRole = (optional element "tintRole").IsSome

        match optional element "texture" with
        | Some texture ->
            let layer =
                KitLayers.tryIndex (texture.GetString())
                |> Option.defaultWith (fun () -> invalidData $"The kit has no texture '{texture.GetString()}'.")

            let alphaMask =
                optional element "alphaFromAlbedoRed"
                |> Option.exists (fun value -> value.ValueKind = JsonValueKind.True)

            Textured(layer, vector3 (element.GetProperty "tint"), tintRole, alphaMask)
        | None ->
            let baseColor = vector3 (element.GetProperty "baseColor")
            let roughness = element.GetProperty("roughness").GetSingle()

            if (optional element "emissiveContent").IsSome then
                Led(baseColor, roughness)
            elif
                (optional element "emissive").IsSome
                && element.GetProperty("emissive").GetSingle() > 0.0f
            then
                Lamp(baseColor, roughness)
            else
                // Transmission is approximated as coverage: a broadcast lens sees clear glazing as mostly see-through.
                let opacity = 1.0f - element.GetProperty("transmission").GetSingle()

                let wind =
                    match optional element "wind" |> Option.map _.GetString() with
                    | None -> KitWind.Still
                    | Some "post" -> KitWind.Post
                    | Some "cloth" -> KitWind.Cloth
                    | Some other -> invalidData $"Unknown kit wind role '{other}'."

                Flat(baseColor, roughness, element.GetProperty("metallic").GetSingle(), opacity, tintRole, wind)

    let private isBlended material =
        match material with
        | Textured(_, _, _, alphaMask) -> alphaMask
        | Flat(_, _, _, opacity, _, _) -> opacity < 1.0f
        | Lamp _
        | Led _ -> false

    let vertex
        (root: uint32)
        (material: KitMaterial)
        (screen: Vector3)
        (position: Vector3)
        (normal: Vector3)
        (uv: Vector2)
        =
        let surface, color, joints =
            match material with
            | Textured(layer, tint, tintRole, alphaMask) ->
                uint32 StadiumSurface.KitTextured + uint32 layer,
                Vector4(tint, 1.0f),
                Vector4(0.0f, 0.0f, (if tintRole then 1.0f else 0.0f), (if alphaMask then 1.0f else 0.0f))
            | Flat(baseColor, roughness, metallic, opacity, tintRole, wind) ->
                uint32 StadiumSurface.KitFlat,
                Vector4(baseColor, opacity),
                Vector4(roughness, metallic, (if tintRole then 1.0f else 0.0f), float32 wind)
            | Led(baseColor, roughness) ->
                uint32 StadiumSurface.KitLed, Vector4(baseColor, 1.0f), Vector4(screen.X, screen.Y, roughness, screen.Z)
            | Lamp(baseColor, roughness) ->
                uint32 StadiumSurface.KitLamp, Vector4(baseColor, 1.0f), Vector4(roughness, 0.0f, 0.0f, 0.0f)

        { Position = position
          Normal = normal
          Color = color
          Uv = uv
          RootIndex = root
          Joints = joints
          Weights = Vector4.Zero
          Surface = surface }

    let private loadUnchecked (directory: string) : StadiumKitData * SurfaceTextures[] =
        let manifestPath = Path.Combine(directory, "kit.json")
        use document = JsonDocument.Parse(File.ReadAllText manifestPath)
        let root = document.RootElement

        if root.GetProperty("schema").GetInt32() <> 2 then
            invalidData "Unsupported stadium kit schema; rebuild the kit."

        let files =
            root.GetProperty("files").EnumerateObject()
            |> Seq.map (fun property -> property.Name, property.Value.GetString())
            |> dict

        let sha name =
            match files.TryGetValue name with
            | true, value -> Some value
            | false, _ -> None

        let materials = root.GetProperty("materials").EnumerateArray() |> Seq.toArray

        let authored =
            materials
            |> Array.map (fun element -> element.GetProperty("id").GetString(), parseMaterial element)

        // The ground's own geometry takes every layer by its name, whether or not a piece wears it.
        let materialTable =
            Array.append
                (KitLayers.all
                 |> Array.mapi (fun index layer -> layer.Id, Textured(index, Vector3.One, false, false)))
                authored
            |> Map.ofArray
            |> Map.toSeq
            |> readOnlyDict

        /// The metres that one unit of a piece's own uv covers.
        let authoredMetres =
            materials
            |> Array.choose (fun element ->
                optional element "tileMetres"
                |> Option.map (fun metres -> element.GetProperty("id").GetString(), metres.GetSingle()))
            |> readOnlyDict

        let textures =
            KitLayers.all
            |> Array.map (fun layer ->
                Task.Run(fun () -> SurfaceTextures.load (Path.Combine(directory, "Materials", $"{layer.Id}.texture"))))

        let glbPath = Path.Combine(directory, "stadium-kit.glb")

        let glb =
            match sha "stadium-kit.glb" with
            | Some expected -> AssetFile.readVerified glbPath expected
            | None -> invalidData "The kit does not give the hash of its pieces."
            |> Result.defaultWith (fun error -> invalidData (AssetError.describe error))

        let model = ModelRoot.ParseGLB(ArraySegment glb)

        let nodes =
            model.LogicalNodes
            |> Seq.filter (fun node -> not (isNull node.Mesh))
            |> Seq.map (fun node -> node.Name, node)
            |> dict

        let vertices = ResizeArray<GpuVertex>()
        let indices = ResizeArray<uint32>()

        let appendLod (node: Node) (screen: Vector3) =
            let opaque = ResizeArray<uint32>()
            let blended = ResizeArray<uint32>()

            for primitive in node.Mesh.Primitives do
                if primitive.DrawPrimitiveType = PrimitiveType.TRIANGLES then
                    let id =
                        if isNull primitive.Material then
                            invalidData $"Kit node '{node.Name}' has a primitive without a kit material."
                        else
                            materialId primitive.Material.Name

                    let material =
                        match materialTable.TryGetValue id with
                        | true, material -> material
                        | false, _ -> invalidData $"Kit node '{node.Name}' uses unknown material '{id}'."

                    let positions = primitive.GetVertexAccessor("POSITION").AsVector3Array()
                    let normals = primitive.GetVertexAccessor("NORMAL").AsVector3Array()

                    let uvs =
                        match primitive.VertexAccessors.TryGetValue "TEXCOORD_0" with
                        | true, accessor -> Some(accessor.AsVector2Array())
                        | false, _ -> None

                    // glTF counts a texture's rows downwards; here they count upwards, as on every wall of the ground.
                    let place (uv: Vector2) =
                        match material with
                        | Textured(layer, _, _, _) ->
                            Vector2(uv.X, -uv.Y) * (authoredMetres[id] / KitLayers.all[layer].Metres)
                        | Flat _
                        | Led _
                        | Lamp _ -> uv

                    let offset = uint32 vertices.Count

                    for index in 0 .. positions.Count - 1 do
                        let uv =
                            match uvs with
                            | Some values -> place values[index]
                            | None -> Vector2.Zero

                        vertices.Add(vertex SceneRoot.instanced material screen positions[index] normals[index] uv)

                    let target = if isBlended material then blended else opaque

                    for struct (a, b, c) in primitive.GetTriangleIndices() do
                        target.Add(offset + uint32 a)
                        target.Add(offset + uint32 b)
                        target.Add(offset + uint32 c)

            let opaqueRange =
                { First = uint32 indices.Count
                  Count = uint32 opaque.Count }

            indices.AddRange opaque

            let blendedRange =
                { First = uint32 indices.Count
                  Count = uint32 blended.Count }

            indices.AddRange blended
            opaqueRange, blendedRange

        let pieces =
            root.GetProperty("pieces").EnumerateArray()
            |> Seq.map (fun piece ->
                let id = piece.GetProperty("id").GetString()

                let authoredScreen =
                    piece.GetProperty("screens").EnumerateArray()
                    |> Seq.tryHead
                    |> Option.map (fun screen ->
                        // The channel picks the content stream the screen shows (BoardChannel).
                        Vector3(
                            screen.GetProperty("widthMetres").GetSingle(),
                            screen.GetProperty("heightMetres").GetSingle(),
                            screen.GetProperty("channel").GetSingle()
                        ))

                let screen = defaultArg authoredScreen Vector3.One

                let lods =
                    piece.GetProperty("lods").EnumerateArray()
                    |> Seq.map (fun lod ->
                        let name = lod.GetProperty("node").GetString()

                        let node =
                            match nodes.TryGetValue name with
                            | true, node -> node
                            | false, _ -> invalidData $"stadium-kit.glb has no node '{name}'."

                        let opaque, blended = appendLod node screen

                        { FromDistance = lod.GetProperty("fromDistance").GetSingle()
                          Opaque = opaque
                          Blended = blended })
                    |> Seq.toArray

                if lods.Length = 0 || lods[0].FromDistance <> 0.0f then
                    invalidData $"Kit piece '{id}' needs a level of detail starting at distance zero."

                let low = vector3 (piece.GetProperty "boundsMin")
                let high = vector3 (piece.GetProperty "boundsMax")

                { Id = id
                  Lods = lods
                  BoundsCentre = (low + high) * 0.5f
                  BoundsRadius = (high - low).Length() * 0.5f
                  Screen = authoredScreen })
            |> Seq.toArray

        { Pieces = pieces
          Vertices = vertices.ToArray()
          Indices = indices.ToArray()
          Materials = materialTable },
        textures
        |> Array.map (fun texture ->
            match texture.GetAwaiter().GetResult() with
            | Ok loaded -> loaded
            | Error message -> invalidData message)

    let load (directory: string) : Result<StadiumKitData * SurfaceTextures[], string> =
        try
            Ok(loadUnchecked directory)
        with
        | :? InvalidDataException as error -> Error error.Message
        | :? IOException as error -> Error error.Message
        | :? UnauthorizedAccessException as error -> Error error.Message
        | :? JsonException as error -> Error error.Message
        | :? KeyNotFoundException as error -> Error error.Message
        | :? InvalidOperationException as error -> Error error.Message
        | :? AggregateException as error -> Error(error.GetBaseException().Message)
        | :? ArgumentException as error -> Error error.Message

    let pieceIndex (kit: StadiumKitData) (id: string) =
        kit.Pieces |> Array.tryFindIndex (fun piece -> piece.Id = id)
