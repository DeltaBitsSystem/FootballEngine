namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open Fenix.Engine.Core
open Fenix.Engine.Render.WebGPU
open Fenix.Gpu

type SceneResourceInputs =
    { Environment: HdrEnvironmentData
      Turf: SurfaceTextures
      Character: CharacterAssetData
      KitTextures: SurfaceTextures[]
      BoardLayerCount: int
      Shadow: ShadowCoverage
      Samples: uint32
      HasVelocity: bool
      DepthFormat: TextureFormat }

/// Everything the opaque scene shader binds: one camera/joint uniform set, the material textures, the shared
/// stadium pipeline and the passes compiled from the same module. Built once; per frame only `Upload` runs.
[<Sealed>]
type SceneResources
    private
    (
        owner: GpuOwner,
        cameraBuffer: GpuBuffer,
        jointBuffer: GpuBuffer,
        cameraGroup: GpuBindGroup,
        pipeline: GpuRenderPipeline,
        solidPipelines: struct (DrawLayer * GpuRenderPipeline)[],
        blendedPipeline: GpuRenderPipeline,
        kitInstances: GpuBuffer,
        dress: GpuBuffer,
        bodies: GpuBuffer,
        boardStrips: GpuTexture,
        scoreboard: GpuTexture,
        shadows: Fenix.Engine.Render.WebGPU.DirectionalShadowPass,
        turf: TurfMap,
        grass: ProceduralScenePass,
        sky: ProceduralScenePass,
        rain: ProceduralScenePass
    ) =
    static let samplerSpec addressU addressVW anisotropy lodMax : SamplerSpec =
        { SamplerSpec.linearClamp with
            AddressU = addressU
            AddressV = addressVW
            AddressW = addressVW
            MaxAnisotropy = anisotropy
            LodMaxClamp = lodMax }

    static let sampled label format width height layers mips : TextureSpec =
        TextureSpec.create label width height format (TextureUsage.TextureBinding ||| TextureUsage.CopyDst)
        |> TextureSpec.withLayers layers
        |> TextureSpec.withMips mips

    static let writeLevel
        (texture: GpuTexture)
        (level: int)
        (width: int)
        (height: int)
        (layers: int)
        (bytesPerRow: int)
        (data: byte[])
        (offset: int)
        (byteCount: int)
        =
        let region: TextureRegion =
            { MipLevel = level
              X = 0
              Y = 0
              Layer = 0
              Width = width
              Height = height
              Layers = layers }

        texture.Write(region, bytesPerRow, ReadOnlySpan<byte>(data, offset, byteCount))

    static let boardTexture (gpu: GpuDevice) (owner: GpuOwner) label width height layers =
        let levels = 1 + int (Math.Floor(Math.Log2(float (max width height))))

        owner.Own(gpu.CreateTexture(sampled label TextureFormat.RGBA8UnormSrgb width height layers levels))

    static let uploadBoard (texture: GpuTexture) (pixels: BoardPixels) =
        let mutable offset = 0

        for level in 0 .. pixels.Levels - 1 do
            let width, height = max 1 (pixels.Width >>> level), max 1 (pixels.Height >>> level)
            let bytes = width * height * pixels.Layers * 4
            writeLevel texture level width height pixels.Layers (width * 4) pixels.Data offset bytes
            offset <- offset + bytes

    static let uploadEnvironment
        (gpu: GpuDevice)
        (owner: GpuOwner)
        (pixels: byte[], width: int, height: int, layers: int, format: TextureFormat, bytesPerPixel: int)
        =
        let texture =
            owner.Own(gpu.CreateTexture(sampled "a floating-point IBL texture" format width height layers 1))

        writeLevel texture 0 width height layers (width * bytesPerPixel) pixels 0 pixels.Length
        texture

    /// The colour, the relief and the surface of some materials, one layer for each of them.
    static let uploadMaterials (gpu: GpuDevice) (owner: GpuOwner) label (materials: SurfaceTextures[]) =
        let layers name (texture: SurfaceTextures -> TextureData) =
            owner.Own(GpuTextures.createArray gpu $"{label} {name}" (Array.map texture materials))

        [| layers "colour" _.Color
           layers "relief" _.Relief
           layers "surface" _.Surface |]

    static let unwrapResult (res: Result<'T, GpuError>) =
        match res with
        | Ok v -> v
        | Error e -> raise (GpuException e)

    static let build (gpu: GpuDevice) (cache: RenderPipelineCache) (inputs: SceneResourceInputs) (owner: GpuOwner) =
        let environment = inputs.Environment
        let character = inputs.Character

        let environmentTextures =
            [| uploadEnvironment
                   gpu
                   owner
                   (environment.Environment,
                    environment.Width,
                    environment.Height,
                    environment.Layers,
                    TextureFormat.RGBA16Float,
                    8)
               uploadEnvironment
                   gpu
                   owner
                   (environment.Brdf, environment.LutSize, environment.LutSize, 1, TextureFormat.RG16Float, 4)
               uploadEnvironment
                   gpu
                   owner
                   (environment.Sky, environment.SkyWidth, environment.SkyHeight, 1, TextureFormat.RGBA16Float, 8) |]

        let environmentSampler =
            owner.Own(
                gpu.CreateSampler(
                    "the HDR environment sampler",
                    samplerSpec AddressMode.Repeat AddressMode.ClampToEdge 1us 1.0f
                )
            )

        let turfTextures =
            [| "turf colour", inputs.Turf.Color
               "turf relief", inputs.Turf.Relief
               "turf surface", inputs.Turf.Surface |]
            |> Array.map (fun (label, texture) -> owner.Own(GpuTextures.create gpu label texture))

        let surfaceSampler =
            owner.Own(
                gpu.CreateSampler(
                    "the surface material sampler",
                    samplerSpec
                        AddressMode.Repeat
                        AddressMode.Repeat
                        8us
                        (float32 (TextureData.mipCount inputs.Turf.Color.Width inputs.Turf.Color.Height - 1))
                )
            )

        let kitTextures = uploadMaterials gpu owner "stadium kit" inputs.KitTextures

        let kitInstances =
            owner.Own(
                gpu.CreateBuffer(
                    "stadium kit instances",
                    (BufferUsage.Storage ||| BufferUsage.CopyDst),
                    uint64 ((StadiumGeometry.instanceCapacity * StadiumGeometry.instanceVectors))
                    * uint64 sizeof<Vector4>
                )
            )

        // What each player wears and looks like; rewritten when the players on the pitch change, never per frame.
        let dress =
            owner.Own(
                gpu.CreateBuffer(
                    "athlete dress",
                    (BufferUsage.Storage ||| BufferUsage.CopyDst),
                    uint64 ((AthleteDress.HeaderVectors + SceneRoot.count * AthleteDress.SlotVectors))
                    * uint64 sizeof<Vector4>
                )
            )

        // Whose body stands in each palette slot, rewritten with the dress. Slots start as the base body, so an athlete
        // is never drawn as nothing.
        let bodies =
            let standard = AthleteShape.standard character.Surface

            owner.Own(
                gpu.CreateBufferWithData(
                    "athlete bodies",
                    (BufferUsage.Storage ||| BufferUsage.CopyDst),
                    ReadOnlySpan(Array.concat (Array.create SceneRoot.paletteSlots standard))
                )
            )

        let albedo =
            owner.Own(GpuTextures.create gpu "the athlete albedo atlas" character.Albedo)

        let detail =
            owner.Own(GpuTextures.create gpu "the athlete normal/roughness atlas" character.NormalRoughness)

        // Stop before atlas tiles collapse into one another; 4x anisotropy keeps kits and faces sharp at TV angles.
        let characterSampler =
            owner.Own(
                gpu.CreateSampler(
                    "the athlete texture sampler",
                    samplerSpec AddressMode.ClampToEdge AddressMode.ClampToEdge 4us 8.0f
                )
            )

        // WGSL module-scope declarations are order independent; the imports only say which modules make the shader.
        let stadiumModules =
            [ "Stadium",
              [ "CameraUniform"
                "SceneConstants"
                "KitLayers"
                "SpecularAa"
                "StadiumScene"
                "EnvironmentLighting"
                "ShadowLighting"
                "AthleteConstants"
                "DressConstants"
                "AthleteColour"
                "AthleteSurface"
                "MatchBallSurface"
                "PitchConstants"
                "PitchSurface"
                "TurfConstants"
                "TurfMap"
                "GrassDetail"
                "SkyBackground"
                "Rain" ]
              |> List.map (fun name -> $"#import {name}")
              |> String.concat "\n"
              "CameraUniform", CameraUniform.wgsl
              "KitLayers", KitLayers.shaderConstants
              "SpecularAa", Fenix.Engine.Render.WebGPU.SpecularAa.wgsl
              "SceneConstants",
              (let jointIndex name =
                  character.Rig.JointNodes
                  |> Array.findIndex (fun node -> character.Rig.Names[node] = name)
                  |> uint32

               ShaderLibrary.constants
                   [ "CHARACTER_JOINT_COUNT", UInt(uint32 character.JointCount)
                     "ATHLETE_VERTICES", UInt(uint32 character.Surface.Positions.Length)
                     "OFFICIAL_FIRST_ROOT", UInt(uint32 SceneRoot.officialFirst)
                     "OFFICIAL_ROOT_COUNT", UInt(uint32 SceneRoot.officialCount)
                     "OFFICIAL_PALETTE_SLOT", UInt(uint32 SceneRoot.officialPalette)
                     "SCENE_ROOT_COUNT", UInt(uint32 SceneRoot.count)
                     "JOINT_UPPER_ARM_L", UInt(jointIndex "upper_arm.L")
                     "JOINT_FOREARM_L", UInt(jointIndex "forearm.L")
                     "JOINT_UPPER_ARM_R", UInt(jointIndex "upper_arm.R")
                     "JOINT_FOREARM_R", UInt(jointIndex "forearm.R")
                     "JOINT_THIGH_L", UInt(jointIndex "thigh.L")
                     "JOINT_SHIN_L", UInt(jointIndex "shin.L")
                     "JOINT_FOOT_L", UInt(jointIndex "foot.L")
                     "JOINT_THIGH_R", UInt(jointIndex "thigh.R")
                     "JOINT_SHIN_R", UInt(jointIndex "shin.R")
                     "JOINT_FOOT_R", UInt(jointIndex "foot.R") ])
              "AthleteConstants", AthleteMaterial.shaderConstants
              "DressConstants", AthleteDress.shaderConstants
              "PitchConstants", PitchMarkings.shaderConstants
              "TurfConstants", TurfMap.ShaderConstants ]

        let shader =
            owner.Own(ViewerShaders.build gpu "Stadium" stadiumModules |> unwrapResult)

        let sceneLayout =
            owner.Own(
                gpu.CreateBindGroupLayout(
                    "the camera bind-group layout",
                    [| BindGroupLayouts.uniform 0u (ShaderStage.Vertex ||| ShaderStage.Fragment) 0UL
                       BindGroupLayouts.storage 1u ShaderStage.Vertex true
                       BindGroupLayouts.texture2d 2u ShaderStage.Fragment
                       BindGroupLayouts.texture2d 3u ShaderStage.Fragment
                       BindGroupLayouts.sampler 4u ShaderStage.Fragment
                       BindGroupLayouts.texture2d 5u ShaderStage.Fragment
                       BindGroupLayouts.texture2d 6u ShaderStage.Fragment
                       BindGroupLayouts.texture2d 7u ShaderStage.Fragment
                       BindGroupLayouts.sampler 8u ShaderStage.Fragment
                       BindGroupLayouts.textureArray 9u ShaderStage.Fragment
                       BindGroupLayouts.texture2d 10u ShaderStage.Fragment
                       BindGroupLayouts.sampler 11u ShaderStage.Fragment
                       BindGroupLayouts.texture2d 12u ShaderStage.Fragment
                       BindGroupLayouts.textureArray 13u ShaderStage.Fragment
                       BindGroupLayouts.textureArray 14u ShaderStage.Fragment
                       BindGroupLayouts.textureArray 15u ShaderStage.Fragment
                       BindGroupLayouts.storage 16u ShaderStage.Vertex true
                       BindGroupLayouts.textureArray 17u ShaderStage.Fragment
                       BindGroupLayouts.texture2d 18u ShaderStage.Fragment
                       BindGroupLayouts.storage 19u (ShaderStage.Vertex ||| ShaderStage.Fragment) true
                       BindGroupLayouts.storage 20u ShaderStage.Vertex true
                       BindGroupLayouts.texture2d 21u ShaderStage.Fragment
                       BindGroupLayouts.texture2d 22u ShaderStage.Fragment |]
                )
            )

        let shadows =
            owner.Own(
                Gpu.attempt (fun () ->
                    new Fenix.Engine.Render.WebGPU.DirectionalShadowPass(
                        gpu,
                        DirectionalShadow.passSettings inputs.Shadow,
                        shader,
                        "shadowVs",
                        [| GpuVertexLayout.full |],
                        [| sceneLayout |]
                    ))
                |> unwrapResult
            )

        let pipelineLayout =
            owner.Own(
                gpu.CreatePipelineLayout("the stadium pipeline layout", [| sceneLayout; shadows.ReceiverLayout |])
            )

        let cameraBuffer =
            owner.Own(
                gpu.CreateBuffer(
                    "broadcast camera and player transforms",
                    (BufferUsage.Uniform ||| BufferUsage.CopyDst),
                    uint64 (CameraUniform.elementCount) * uint64 sizeof<float32>
                )
            )

        let turf = owner.Own(new TurfMap(gpu, shader, cameraBuffer, shadows))

        let joints =
            Array.create (SceneRoot.paletteSlots * character.JointCount) Matrix4x4.Identity

        let jointBuffer =
            owner.Own(
                gpu.CreateBufferWithData(
                    "character joint palettes",
                    (BufferUsage.Storage ||| BufferUsage.CopyDst),
                    ReadOnlySpan joints
                )
            )

        let boardStrips =
            boardTexture
                gpu
                owner
                "the LED board content strips"
                BoardConfig.stripWidth
                BoardConfig.stripHeight
                inputs.BoardLayerCount

        let scoreboard =
            boardTexture gpu owner "the scoreboard content" BoardConfig.scoreboardWidth BoardConfig.scoreboardHeight 1

        let cameraGroup =
            owner.Own(
                gpu.CreateBindGroup(
                    "the camera uniform bind group",
                    sceneLayout,
                    [| BindGroups.buffer 0u cameraBuffer
                       BindGroups.buffer 1u jointBuffer
                       BindGroups.texture 2u albedo
                       BindGroups.texture 3u detail
                       BindGroups.sampler 4u characterSampler
                       BindGroups.texture 5u turfTextures[0]
                       BindGroups.texture 6u turfTextures[1]
                       BindGroups.texture 7u turfTextures[2]
                       BindGroups.sampler 8u surfaceSampler
                       BindGroups.texture 9u environmentTextures[0]
                       BindGroups.texture 10u environmentTextures[1]
                       BindGroups.sampler 11u environmentSampler
                       BindGroups.texture 12u environmentTextures[2]
                       BindGroups.texture 13u kitTextures[0]
                       BindGroups.texture 14u kitTextures[1]
                       BindGroups.texture 15u kitTextures[2]
                       BindGroups.buffer 16u kitInstances
                       BindGroups.texture 17u boardStrips
                       BindGroups.texture 18u scoreboard
                       BindGroups.buffer 19u dress
                       BindGroups.buffer 20u bodies
                       BindGroups.texture 21u turf.Look
                       BindGroups.texture 22u turf.Wear |]
                )
            )

        let opaqueTargets =
            let color = ColorTargetSpec.opaque Fenix.Engine.Render.WebGPU.SceneTargets.hdrFormat

            if inputs.HasVelocity then
                [| color
                   ColorTargetSpec.opaque Fenix.Engine.Render.WebGPU.SceneTargets.velocityFormat |]
            else
                [| color |]

        let blendedTargets =
            let color =
                ColorTargetSpec.blended Fenix.Engine.Render.WebGPU.SceneTargets.hdrFormat ColorBlend.Premultiplied

            if inputs.HasVelocity then
                [| color
                   { ColorTargetSpec.opaque Fenix.Engine.Render.WebGPU.SceneTargets.velocityFormat with
                       WriteMask = ColorWriteMask.None } |]
            else
                [| color |]

        let opaqueSpec name fragment =
            RenderPipelineSpec.create
                name
                pipelineLayout
                shader
                "vs"
                fragment
                Fenix.Engine.Render.WebGPU.SceneTargets.hdrFormat
            |> RenderPipelineSpec.withTargets opaqueTargets
            |> RenderPipelineSpec.withVertexBuffers [| GpuVertexLayout.full |]
            |> RenderPipelineSpec.withDepth (
                DepthStencilSpec.depth inputs.DepthFormat true Fenix.Engine.Render.WebGPU.ReversedDepth.nearer
            )
            |> RenderPipelineSpec.withSamples (int inputs.Samples)

        // In the order they are drawn: what hides the most of the rest comes first.
        let solidPipelines =
            [| CrowdLayer, "the stadium crowd pipeline", "fsCrowd"
               AthleteLayer, "the stadium athlete pipeline", "fsAthlete"
               BallLayer, "the stadium ball pipeline", "fsBall"
               SceneLayer, "the stadium render pipeline", "fs"
               GroundLayer, "the stadium ground pipeline", "fsGround"
               WornLayer, "the stadium worn pipeline", "fsWorn"
               LeafLayer, "the stadium leaf pipeline", "fsLeaves" |]
            |> Array.map (fun (layer, name, fragment) ->
                struct (layer, cache.GetOrAdd(opaqueSpec name fragment, gpu.CreateRenderPipeline)))

        let pipeline =
            solidPipelines
            |> Array.pick (fun struct (layer, pipeline) -> if layer = SceneLayer then Some pipeline else None)

        // Glazing and nets blend over the finished opaque scene; writing depth would hide players behind glass.
        let blendedSpec =
            RenderPipelineSpec.create
                "the stadium glazing pipeline"
                pipelineLayout
                shader
                "vs"
                "fsBlended"
                Fenix.Engine.Render.WebGPU.SceneTargets.hdrFormat
            |> RenderPipelineSpec.withTargets blendedTargets
            |> RenderPipelineSpec.withVertexBuffers [| GpuVertexLayout.full |]
            |> RenderPipelineSpec.withDepth (
                DepthStencilSpec.depth inputs.DepthFormat false Fenix.Engine.Render.WebGPU.ReversedDepth.nearer
            )
            |> RenderPipelineSpec.withSamples (int inputs.Samples)

        let blendedPipeline = cache.GetOrAdd(blendedSpec, gpu.CreateRenderPipeline)

        let procedural settings =
            ProceduralScenePass.Create(
                gpu,
                cache,
                shader,
                pipelineLayout,
                inputs.DepthFormat,
                inputs.Samples,
                inputs.HasVelocity,
                settings
            )
            |> unwrapResult

        let grass = procedural ProceduralScenePassSettings.grass
        let sky = procedural ProceduralScenePassSettings.sky
        let rain = procedural ProceduralScenePassSettings.rain

        new SceneResources(
            owner,
            cameraBuffer,
            jointBuffer,
            cameraGroup,
            pipeline,
            solidPipelines,
            blendedPipeline,
            kitInstances,
            dress,
            bodies,
            boardStrips,
            scoreboard,
            shadows,
            turf,
            grass,
            sky,
            rain
        )

    let mutable disposed = false
    let cameraScratch = Array.zeroCreate<float32> CameraUniform.elementCount

    static member Create
        (gpu: GpuDevice, cache: RenderPipelineCache, inputs: SceneResourceInputs)
        : Result<SceneResources, GpuError> =
        Gpu.attempt (fun () ->
            let owner = new GpuOwner()

            try
                build gpu cache inputs owner
            with _ ->
                (owner :> IDisposable).Dispose()
                reraise ())

    member _.CameraGroup = cameraGroup
    member _.Pipeline = pipeline
    /// The pipeline of each solid layer, in the order they are drawn.
    member _.SolidPipelines = solidPipelines
    member _.BlendedPipeline = blendedPipeline
    member _.KitInstances = kitInstances
    member _.Shadows = shadows
    member _.Turf = turf

    /// The stands or the light moved, so everything drawn once from them is drawn again.
    member _.InvalidateLight() =
        shadows.InvalidateStatic()
        turf.Invalidate()

    member _.Grass = grass
    member _.Sky = sky
    member _.Rain = rain

    /// Called when the fixture or club colours change, not per frame.
    member _.UploadBoardStrips(pixels: BoardPixels) = uploadBoard boardStrips pixels
    /// Called when the fixture or the players on the pitch change.
    member _.UploadDress(vectors: Vector4[]) = dress.Write(ReadOnlySpan vectors)

    /// Replaces the body of one palette slot; called when somebody else takes it.
    member _.UploadBody(slot: int, vertices: AthleteVertex[]) =
        bodies.Write(ReadOnlySpan vertices, uint64 slot * uint64 vertices.Length * uint64 sizeof<AthleteVertex>)

    /// Called when the score, the minute or the goal takeover changes.
    member _.UploadScoreboard(pixels: BoardPixels) = uploadBoard scoreboard pixels

    member _.Upload
        (
            scene: FootballEngine.Client.Match3D.SceneFrame,
            previousViewProjection: Matrix4x4,
            previousRootTransforms: Matrix4x4[]
        ) =
        jointBuffer.Write(ReadOnlySpan scene.JointPalettes)
        CameraUniform.packCamera cameraScratch scene previousViewProjection previousRootTransforms
        cameraBuffer.Write(ReadOnlySpan cameraScratch)

    interface IDisposable with
        member _.Dispose() =
            if not disposed then
                disposed <- true
                (owner :> IDisposable).Dispose()
