namespace FootballEngine.Client.Match3D

open System.Diagnostics
open System.IO
open System.Numerics
open System.Threading.Tasks

/// CPU-side packages the viewer needs before touching the GPU, already validated.
type ViewerAssets =
    {
        Kit: StadiumKitData
        /// Dropped by the renderer once uploaded; the GPU copy is the only one the viewer needs.
        KitTextures: KitTextureData
        Character: CharacterAssetData
        Motion: FootballEngine.Client.Animation.MotionDatabase
        Environment: HdrEnvironmentData
        Surfaces: SurfaceTexturePack
        Lighting: HdrLightingSettings
        Shadow: ShadowCoverage
        Sun: SunState
        LightViewProjection: Matrix4x4
        Boards: BoardConfig
        BoardTypefaces: BoardTypefaces
    }

module ViewerAssets =
    let private timed name load =
        let started = Stopwatch.GetTimestamp()
        let value = load ()
        Trace.WriteLine($"Viewer startup {name}: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms")
        value

    type private StaticAssets =
        { Character: CharacterAssetData
          Motion: FootballEngine.Client.Animation.MotionDatabase
          EnvironmentPackage: StadiumEnvironmentData
          Surfaces: SurfaceTexturePack
          Boards: BoardConfig
          BoardTypefaces: BoardTypefaces }

    let private cacheGate = obj ()

    let mutable private staticCache: (string * Task<Result<StaticAssets, string>>) option =
        None

    let mutable private characterCache: (string * Task<Result<CharacterAssetData, string>>) option =
        None

    /// The athletes' own pack, shared by the match and the portraits, which need nothing else of the viewer's.
    let character (assetDirectory: string) : Task<Result<CharacterAssetData, string>> =
        let key = Path.GetFullPath assetDirectory

        lock cacheGate (fun () ->
            match characterCache with
            | Some(cachedKey, task) when cachedKey = key -> task
            | _ ->
                let task =
                    Task.Run(fun () ->
                        timed "character" (fun () -> CharacterAsset.load (Path.Combine(key, "player.glb"))))

                characterCache <- Some(key, task)
                task)

    let private startStaticLoad (assetDirectory: string) : Task<Result<StaticAssets, string>> =
        let assetFile name = Path.Combine(assetDirectory, name)

        // Heavy CPU-only packages decode concurrently once per process and stay cached across matches.
        let character = character assetDirectory

        let motion =
            Task.Run(fun () ->
                timed "motion database" (fun () ->
                    FootballEngine.Client.Animation.MotionDatabase.load (assetFile "motion-db.bin")))

        let environment =
            Task.Run(fun () ->
                timed "environment" (fun () -> StadiumEnvironment.load (assetFile "stadium.environment.json"))
                |> Result.mapError (fun message -> $"Cannot load authored stadium environment: {message}"))

        let surfaces =
            Task.Run(fun () ->
                timed "surfaces" (fun () -> SurfaceTexturePack.load (assetFile "Surfaces"))
                |> Result.mapError (fun message -> $"Cannot load stadium surface materials: {message}"))

        let boards =
            Task.Run(fun () ->
                BoardConfig.load (assetFile (Path.Combine("Boards", "boards.json")))
                |> Result.bind (fun config ->
                    // The boards set their own type so their artwork looks the same whatever fonts the system has.
                    let font name =
                        let path = Path.Combine(assetDirectory, "..", "Fonts", name)

                        if File.Exists path then
                            Ok path
                        else
                            Error $"The board typeface was not found: {path}"

                    match font "BarlowCondensed-ExtraBold.ttf", font "BarlowCondensed-SemiBold.ttf" with
                    | Ok wordmark, Ok label -> Ok(config, { Wordmark = wordmark; Label = label })
                    | Error message, _
                    | _, Error message -> Error message)
                |> Result.mapError (fun message -> $"Cannot load the stadium boards: {message}"))

        Task.Run(fun () ->
            let characterData =
                character.GetAwaiter().GetResult()
                |> Result.mapError (fun message -> $"Cannot load the first-party animated character: {message}")

            let motionData =
                motion.GetAwaiter().GetResult()
                |> Result.mapError (fun error -> $"Cannot load the motion database: %A{error}")

            match
                environment.GetAwaiter().GetResult(),
                surfaces.GetAwaiter().GetResult(),
                characterData,
                motionData,
                boards.GetAwaiter().GetResult()
            with
            | Error message, _, _, _, _
            | _, Error message, _, _, _
            | _, _, Error message, _, _
            | _, _, _, Error message, _
            | _, _, _, _, Error message -> Error message
            | Ok package, Ok surfacePack, Ok characterAsset, Ok motionDatabase, Ok(boardConfig, typefaces) ->
                Ok
                    { Character = characterAsset
                      Motion = motionDatabase
                      EnvironmentPackage = package
                      Surfaces = surfacePack
                      Boards = boardConfig
                      BoardTypefaces = typefaces })

    let private getOrStartStatic (assetDirectory: string) : Task<Result<StaticAssets, string>> =
        let key = Path.GetFullPath assetDirectory

        lock cacheGate (fun () ->
            match staticCache with
            | Some(cachedKey, task) when cachedKey = key -> task
            | _ ->
                let task = startStaticLoad key
                staticCache <- Some(key, task)
                task)

    /// Warms CPU-only viewer assets (character rig, motion DB, environment, surfaces, boards) in the background.
    let prefetch (assetDirectory: string) =
        getOrStartStatic assetDirectory |> ignore

    let load (assetDirectory: string) (exposureStops: float32 option) : Result<ViewerAssets, string> =
        let assetFile name = Path.Combine(assetDirectory, name)
        let staticTask = getOrStartStatic assetDirectory

        // StadiumKit textures (~110 MB) are uploaded to the GPU and dropped from CPU memory, so only the kit loads per renderer.
        let kit =
            Task.Run(fun () -> timed "stadium kit" (fun () -> StadiumKit.load (assetFile "StadiumKit")))

        let kitData =
            kit.GetAwaiter().GetResult()
            |> Result.mapError (fun message -> $"Cannot load the stadium kit: {message}")

        let shadow = DirectionalShadow.stadium

        match staticTask.GetAwaiter().GetResult(), kitData with
        | Error message, _
        | _, Error message -> Error message
        | Ok shared, Ok(kitMesh, kitTextures) ->
            let package = shared.EnvironmentPackage

            let settings =
                { package.Settings with
                    ExposureStops = defaultArg exposureStops package.Settings.ExposureStops }

            match HdrLighting.validate settings with
            | Error message -> Error $"Invalid viewer exposure: {message}"
            | Ok lighting ->
                let lightViewProjection =
                    DirectionalShadow.viewProjection shadow lighting.SunDirection

                Ok
                    { Kit = kitMesh
                      KitTextures = kitTextures
                      Character = shared.Character
                      Motion = shared.Motion
                      Environment = package.Environment
                      Surfaces = shared.Surfaces
                      Lighting = lighting
                      Shadow = shadow
                      Sun =
                        { Direction = lighting.SunDirection
                          Radiance = lighting.SunRadiance
                          EnvironmentIntensity = lighting.EnvironmentIntensity
                          Night = 0.0f
                          Cloud = 0.0f
                          Wet = 0.0f
                          Rain = 0.0f }
                      LightViewProjection = lightViewProjection
                      Boards = shared.Boards
                      BoardTypefaces = shared.BoardTypefaces }
