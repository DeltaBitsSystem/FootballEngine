module FootballEngine.Program

open System
open System.IO
open Fenix.Desktop
open Fenix.Elmish
open Fenix.Gpu
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Settings
open FootballEngine.Routing
open FootballEngine.Views

let private loadResolved (settings: GlobalSettings) =
    match
        ModPackageFile.loadInstalledPackages
            ModPaths.builtinsDir
            ModPaths.modsDir
            settings.Data.ActiveMods
            settings.Data.ModOrder
    with
    | Error error ->
        for diagnostic in error.Diagnostics do
            eprintfn "[Mods] %s %s" diagnostic.Code diagnostic.Message

        None
    | Ok resolved -> Some resolved

let private demoState (args: string[]) (settings: GlobalSettings) (resolved: ResolvedDataSet) =
    match
        Shots.tryParse (Array.append args [| "--shots"; Path.Combine(Path.GetTempPath(), "football-engine-demo") |])
    with
    | Some opts ->
        Shots.Enabled <- true
        let demo = Shots.buildDemoState opts settings resolved

        { demo with
            Navigation =
                { Current = Route.Home
                  Back = []
                  Forward = [] } }
    | None -> failwith "The demo career options could not be built."

let private sceneSync (state: State) (scene: FootballEngine.Client.Match3D.StadiumScene) =
    let binding =
        match state.Match.Live with
        | Some live ->
            let runtimeId =
                state.Match.RuntimeId
                |> Option.defaultValue (FootballEngine.AppTypes.MatchRuntimeId 0UL)

            Some(FootballEngine.Client.Match3D.StadiumScene.binding runtimeId live)
        | None -> None

    let insets: FootballEngine.Client.Match3D.MatchHudInsets =
        if state.Match.CleanView then
            FootballEngine.Client.Match3D.MatchHudInsets.zero
        else
            match state.Match.Live with
            | Some live ->
                let right =
                    match live.Ui.IntelligenceWorkspace, live.Ui.ManagerWorkspace with
                    | FootballEngine.LiveMatch.IntelligenceWorkspace.Events, _ -> 380f
                    | _, Some _ -> 360f
                    | _, None -> 0f

                let bottom =
                    58f
                    + (if live.Source = FootballEngine.LiveMatch.RecordedReplay then
                           44f
                       else
                           0f)

                { Right = right; Bottom = bottom }
            | None -> FootballEngine.Client.Match3D.MatchHudInsets.zero

    scene.Bind binding
    scene.SetCamera state.Match.Camera
    scene.SetReadPlay state.Match.ReadPlay
    scene.SetShowFps state.Match.ShowFps
    scene.SetShowPitchControl state.Match.ShowPitchControl
    scene.SetHudInsets insets
    scene.SetVolume(state.Settings.Sound.Volume, state.Settings.Sound.Crowd)

/// The pages follow the monitor; only a match on screen draws as fast as the player asked for.
let private presentation (state: State) : FramePresentation =
    match state.Match.Live, state.Navigation.Current, state.Settings.MatchView.FrameRate with
    | Some _, Route.Match(_, (MatchPhase.Live | MatchPhase.Replay)), FrameRate.Capped framesPerSecond ->
        { Preference = PresentPreference.LowLatency
          MaxFramesPerSecond = framesPerSecond }
    | Some _, Route.Match(_, (MatchPhase.Live | MatchPhase.Replay)), FrameRate.Unlimited ->
        { Preference = PresentPreference.LowLatency
          MaxFramesPerSecond = 0 }
    | _ -> FramePresentation.Default

/// A missing picture only costs the icon, so it never stops the game.
let private withWindowIcon app =
    match Fenix.Render.Png.decodeFile (Path.Combine(AppContext.BaseDirectory, "Assets", "icon.png")) with
    | Ok icon -> App.withIcon icon app
    | Error _ -> app

[<EntryPoint>]
let main args =
    match args |> Array.tryFindIndex ((=) "--brand") with
    | Some index when index + 1 < args.Length ->
        FootballEngine.Client.Brand.write args[index + 1] (List.ofArray args[index + 2 ..])
        exit 0
    | _ -> ()

    let settings = SettingsStorage.load ()
    let resolved = loadResolved settings
    let mutable shotsContext: Shots.Context option = None

    let shots = Shots.tryParse args

    match shots, resolved with
    | Some opts, Some resolvedData ->
        ExecutionRandomness.seedOverride <- opts.MatchSeed
        Shots.Enabled <- true

        let language =
            match args |> Array.tryFindIndex ((=) "--shots-lang") with
            | Some index when index + 1 < args.Length -> args[index + 1]
            | _ -> settings.Appearance.Language

        match Localization.setActiveCode language with
        | Ok() -> ()
        | Error _ -> ()

        let demo = Shots.buildDemoState opts settings resolvedData

        // Headless searches play matches without a window, so they end here, before the program starts.
        let seedsAfter flag fallback =
            args
            |> Array.tryFindIndex ((=) flag)
            |> Option.map (fun index ->
                args
                |> Array.tryItem (index + 1)
                |> Option.bind (fun value ->
                    match Int32.TryParse value with
                    | true, parsed when parsed > 0 -> Some parsed
                    | _ -> None)
                |> Option.defaultValue fallback)

        seedsAfter "--find-scenes" 40
        |> Option.iter (fun seeds ->
            Shots.findScenes seeds demo
            exit 0)

        seedsAfter "--video-catalog" 40
        |> Option.iter (fun seeds ->
            Shots.goalCatalog seeds (Path.Combine(opts.Dir, "catalog.tsv")) demo
            exit 0)

        seedsAfter "--flow-bench" 30
        |> Option.iter (fun days -> exit (FlowBench.run days demo))

        seedsAfter "--match-corpus" 5
        |> Option.iter (fun count ->
            Shots.runCorpus count demo
            exit 0)

        shotsContext <- Some { Opts = opts; Demo = demo }
        printfn "[shots] demo career ready; capturing %d pages" opts.Pages.Length
    | Some _, None -> eprintfn "[shots] cannot build the demo career: resolved data is unavailable"
    | None, _ -> ()

    let wantsDemo =
        Array.contains "--demo" args
        || shotsContext.IsSome
        || Array.contains "--smoke-live" args
        || Array.contains "--fenix-snapshots" args

    let initialModel =
        match wantsDemo, resolved with
        | true, Some resolvedData ->
            match shotsContext with
            // The shots run has built its career already; building it twice would double the start.
            | Some ctx ->
                Some
                    { ctx.Demo with
                        Navigation =
                            { Current = Route.Home
                              Back = []
                              Forward = [] } }
            | None -> Some(demoState args settings resolvedData)
        | _ -> None

    let bootstrap: AppState.AppBootstrap =
        { GlobalSettings = Some settings
          ResolvedData = resolved
          AllowSetupWhileInGame = shots.IsSome }

    let program =
        let baseProgram =
            Program.mkProgram (AppState.initWith bootstrap) AppState.update AppViews.mainView

        match initialModel with
        | Some model ->
            { baseProgram with
                Init = fun () -> model, Cmd.none }
        | None -> baseProgram

    let viewerAssets = Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer")
    FootballEngine.Client.Match3D.Portraits.start viewerAssets

    let program =
        program
        |> Program.withSubscription (fun _ ->
            Sub.create "faces" (fun dispatch ->
                FootballEngine.Client.Match3D.Portraits.onReady (fun () -> dispatch AppMsgs.Msg.FacesDrawn)

                { new IDisposable with
                    member _.Dispose() =
                        FootballEngine.Client.Match3D.Portraits.onReady ignore }))

    let prematchScenes =
        match initialModel with
        | Some model ->
            match model.Mode with
            | InGame(gs, _) ->
                GameState.getUserNextFixture gs
                |> Option.map (fun (id, _) ->
                    Scene.ofModel
                        "prematch"
                        { model with
                            Navigation =
                                { Current = Route.Match(id, MatchPhase.Prematch)
                                  Back = []
                                  Forward = [] } })
                |> Option.toList
            | _ -> []
        | None -> []

    let setupMessage (message: SetupMsg) = AppMsgs.Msg.SetupMsg message

    let scenes =
        [ Scene.afterMessages "loading" [ Navigate Route.Loading ]
          Scene.afterMessages "setup" [ Navigate Route.Setup ]
          Scene.afterMessages
              "setup-countries"
              [ Navigate Route.Setup
                setupMessage (SetupMsg.GoToStep SetupStep.CountrySelection)
                setupMessage (SetupMsg.SelectPrimaryCountry "ARG") ]
          Scene.withSize
              1280f
              800f
              (Scene.afterMessages
                  "setup-countries-1280"
                  [ Navigate Route.Setup
                    setupMessage (SetupMsg.GoToStep SetupStep.CountrySelection)
                    setupMessage (SetupMsg.SelectPrimaryCountry "ARG") ])
          Scene.afterMessages
              "setup-manager"
              [ Navigate Route.Setup
                setupMessage (SetupMsg.GoToStep SetupStep.CountrySelection)
                setupMessage (SetupMsg.SelectPrimaryCountry "ARG")
                setupMessage (SetupMsg.GoToStep SetupStep.ManagerNaming)
                setupMessage (SetupMsg.UpdateManagerName "Pablo Maidana")
                setupMessage (SetupMsg.SelectManagementStyle EmPossession) ]
          Scene.afterMessages
              "setup-club"
              [ Navigate Route.Setup
                setupMessage (SetupMsg.GoToStep SetupStep.CountrySelection)
                setupMessage (SetupMsg.SelectPrimaryCountry "ARG")
                setupMessage (SetupMsg.GoToStep SetupStep.ManagerNaming)
                setupMessage (SetupMsg.UpdateManagerName "Pablo Maidana")
                setupMessage (SetupMsg.GoToStep SetupStep.ClubSelection)
                setupMessage (SetupMsg.SelectClub "Atlético Núñez") ]
          Scene.afterMessages
              "setup-summary"
              [ Navigate Route.Setup
                setupMessage (SetupMsg.GoToStep SetupStep.CountrySelection)
                setupMessage (SetupMsg.SelectPrimaryCountry "ARG")
                setupMessage (SetupMsg.GoToStep SetupStep.ManagerNaming)
                setupMessage (SetupMsg.UpdateManagerName "Pablo Maidana")
                setupMessage (SetupMsg.SelectManagementStyle EmPossession)
                setupMessage (SetupMsg.GoToStep SetupStep.ClubSelection)
                setupMessage (SetupMsg.SelectClub "Atlético Núñez")
                setupMessage (SetupMsg.GoToStep SetupStep.Summary) ]
          Scene.afterMessages "home" [ Navigate Route.Home ]
          Scene.withSize 1280f 800f (Scene.afterMessages "home-1280" [ Navigate Route.Home ])
          Scene.afterMessages "squad" [ Navigate(Route.Squad SquadRoute.All) ]
          Scene.afterMessages "tactics" [ Navigate(Route.Tactics TacticsRoute.Overview) ]
          Scene.afterMessages "inbox" [ Navigate(Route.Inbox(InboxRoute None)) ]
          Scene.withSize 1280f 800f (Scene.afterMessages "inbox-1280" [ Navigate(Route.Inbox(InboxRoute None)) ])
          Scene.afterMessages "calendar" [ Navigate Route.Calendar ]
          Scene.afterMessages "news" [ Navigate Route.News ]
          Scene.afterMessages "board" [ Navigate Route.Board ]
          Scene.afterMessages "career" [ Navigate Route.Career ]
          Scene.afterMessages "finances" [ Navigate(Route.Finances FinanceRoute.Overview) ]
          Scene.afterMessages "training" [ Navigate(Route.Training TrainingRoute.Overview) ]
          Scene.afterMessages "scouting" [ Navigate(Route.Scouting ScoutingRoute.Overview) ] ]
        @ prematchScenes

    // The shots runner counts the frames this scene draws, so it needs the instance the window creates.
    let stadium: FootballEngine.Client.Match3D.StadiumScene option ref = ref None

    let soundTrack = new SoundTrack()

    /// A computer without speakers plays the match in silence, and so do the runs that only take pictures. A run that
    /// films it plays it into the film.
    let matchSound () =
        if
            shotsContext
            |> Option.exists (fun (context: Shots.Context) -> context.Opts.VideoStepped)
        then
            Some(new FootballEngine.Client.Audio.MatchSound(soundTrack, (fun () -> soundTrack.Seconds)))
        elif
            shotsContext.IsSome
            || args |> Array.exists (fun flag -> flag.StartsWith "--smoke")
        then
            None
        else
            match Fenix.Platform.Sdl.SdlAudioOutput.Open() with
            | Ok output -> Some(new FootballEngine.Client.Audio.MatchSound(output))
            | Error reason ->
                eprintfn $"[sound] no audio device: {reason}"
                None

    let app =
        program
        |> App.create "Football Engine"
        |> App.withSize 1600f 1000f
        |> withWindowIcon
        |> App.withTheme (fun state ->
            Palette.syncFor state
            Palette.theme ())
        |> App.withScale (fun state -> float32 state.Settings.Appearance.UiScale)
        |> App.withPresentation presentation
        |> App.withScene
            (fun gpu ->
                let scene =
                    new FootballEngine.Client.Match3D.StadiumScene(gpu, viewerAssets, matchSound ())

                stadium.Value <- Some scene
                scene)
            sceneSync
        |> App.withScenes scenes

    let automationDirectory flag fallback =
        args
        |> Array.tryFindIndex ((=) flag)
        |> Option.bind (fun index -> args |> Array.tryItem (index + 1))
        |> Option.defaultValue (Path.Combine(Path.GetTempPath(), fallback))

    let app =
        match shotsContext, Array.contains "--smoke-live" args, Array.contains "--smoke-start" args with
        | Some ctx, _, _ ->
            app
            |> App.withAutomation (
                ShotsRunner.run ctx soundTrack (fun () ->
                    stadium.Value |> Option.map _.PresentedFrames |> Option.defaultValue 0L)
            )
        | None, true, _ ->
            app
            |> App.withAutomation (LiveSmoke.script (automationDirectory "--smoke-live" "fe-live"))
        | None, false, true ->
            app
            |> App.withAutomation (StartSmoke.script (automationDirectory "--smoke-start" "fe-start"))
        | None, false, false when Array.contains "--smoke-load" args ->
            app
            |> App.withAutomation (LoadSmoke.script (automationDirectory "--smoke-load" "fe-load"))
        | None, false, false when Array.contains "--smoke-advance" args ->
            app
            |> App.withAutomation (AdvanceSmoke.script (automationDirectory "--smoke-advance" "fe-advance"))
        | None, false, false -> app

    let exitCode = app |> App.run

    // The window is gone but the last save may still be on its way to disk, and the process must not end under it. The
    // bound keeps a stuck disk from leaving an invisible process behind.
    MatchRuntime.disposeAll ()

    try
        if not (Db.waitForInFlightWrites().Wait(TimeSpan.FromSeconds 20.0)) then
            eprintfn "[save] the last save did not finish in time"
    with :? AggregateException as error ->
        eprintfn $"[save] the last save failed: {error.GetBaseException().Message}"

    exitCode
