namespace FootballEngine

open System
open Fenix.Elmish
open FootballEngine.AppMsgs
open FootballEngine.Domain
open AppTypes
open FootballEngine.Settings
open FootballEngine.World
open FootballEngine.World.WorldRunner
open FootballEngine.Data
open FootballEngine.Routing
open Fenix.Icons


module AppState =

    type AppBootstrap =
        { GlobalSettings: GlobalSettings option
          ResolvedData: ResolvedDataSet option
          AllowSetupWhileInGame: bool }

    module AppBootstrap =
        let Default =
            { GlobalSettings = None
              ResolvedData = None
              AllowSetupWhileInGame = false }

    let mutable private allowSetupWhileInGame = false

    let private initialState (resolvedData: ResolvedDataSet option) : State =
        { AppTypes.initialState () with
            ResolvedData = resolvedData }

    /// One sentence per notice; the career loads either way.
    let private loadNoticeText (notice: Db.LoadNotice) : string =
        match notice with
        | Db.ConfigChanged(_, _, changedPaths) ->
            let shown = changedPaths |> List.truncate 3 |> String.concat ", "

            Localization.resolve
                TranslationKey.SaveBalanceChanged
                [ "count", string changedPaths.Length; "examples", shown ]

    let private headCoach (clubId: ClubId) (gs: GameState) : Staff option =
        GameState.getStaff clubId gs |> List.tryFind (fun s -> s.Role = HeadCoach)

    let private pushTacticsHistory (gs: GameState) (state: State) : State =
        let state =
            { state with
                SaveStatus = SaveIdle
                PersistenceRequestId = state.PersistenceRequestId + 1UL }

        match GameState.getLineup gs.UserClubId gs with
        | None -> state
        | Some lu ->
            { state with
                Tactics =
                    { state.Tactics with
                        History = TacticsSlice.recordDraft lu state.Tactics.History } }

    let private buildNewLineupSlots (formation: Formation) (existing: Lineup option) =
        let newFormationSlots = FormationData.getFormation formation

        match existing with
        | None ->
            newFormationSlots
            |> List.map (fun fs ->
                { Index = fs.Index
                  Role = fs.Role
                  X = fs.X
                  Y = fs.Y
                  PlayerId = None })
        | Some lineup ->
            let mutable remaining =
                lineup.Slots
                |> List.choose (fun s -> s.PlayerId |> Option.map (fun pid -> s.Role, pid))

            newFormationSlots
            |> List.map (fun fs ->
                match remaining |> List.tryFind (fun (role, _) -> role = fs.Role) with
                | Some(role, pid) ->
                    remaining <- remaining |> List.filter (fun x -> x <> (role, pid))

                    { Index = fs.Index
                      Role = fs.Role
                      X = fs.X
                      Y = fs.Y
                      PlayerId = Some pid }
                | None ->
                    { Index = fs.Index
                      Role = fs.Role
                      X = fs.X
                      Y = fs.Y
                      PlayerId = None })

    let private invalidateTransferCache (state: State) =
        { state with
            Transfer =
                { state.Transfer with
                    CachedPlayers = []
                    FilteredPlayers = [] } }

    /// Preferences that live outside the model: the palette, the language and the viewer's quality.
    let private applyPreferences (settings: GlobalSettings) =
        Theme.usePalette (Theme.paletteForSettings settings.Appearance)
        // A language this build no longer ships keeps the active one.
        Localization.setActiveCode settings.Appearance.Language |> ignore
        FootballEngine.Client.Match3D.ViewerQualitySelection.select settings.MatchView.ViewerQuality

    let private savePreferencesCmd (settings: GlobalSettings) : Cmd<Msg> =
        Cmd.OfTask.either
            (fun () -> System.Threading.Tasks.Task.Run<unit>(fun () -> SettingsStorage.save settings))
            ()
            (fun () -> NoOp)
            (fun error ->
                NotificationMsg(
                    PushNotification
                        { Id = 0
                          Icon = IconKind.AlertCircle
                          Title = Localization.resolve TranslationKey.SettingsSaveFailed []
                          Body = error.Message
                          IsRead = false }
                ))

    let initWithGlobal (preloaded: GlobalSettings) (resolvedData: ResolvedDataSet option) () : State * Cmd<Msg> =
        let baseState = initialState resolvedData
        let stateWithPreloaded = { baseState with Settings = preloaded }

        applyPreferences preloaded
        stateWithPreloaded, Cmd.ofMsg StartupReady

    let initWith (bootstrap: AppBootstrap) () : State * Cmd<Msg> =
        allowSetupWhileInGame <- bootstrap.AllowSetupWhileInGame

        match bootstrap.GlobalSettings with
        | Some preloaded -> initWithGlobal preloaded bootstrap.ResolvedData ()
        | None -> initialState bootstrap.ResolvedData, Cmd.ofMsg StartupReady

    let init () = initWith AppBootstrap.Default ()

    let private routeAllowed (state: State) (route: Route) =
        match state.Mode with
        | Initializing -> route = Route.Loading
        | NoSave -> route = Route.Setup || route = Route.ModEditor
        | InGame(_, _employment) when allowSetupWhileInGame && route = Route.Setup -> true
        | InGame(_, employment) ->
            let isEmployed =
                match employment with
                | Employed _ -> true
                | NotEmployed -> false

            route <> Route.Loading
            && route <> Route.Setup
            && Route.canNavigate isEmployed route
            && (match route, state.Match.RequestedMatchId with
                | Route.Match(id, _), Some active when state.Match.RuntimeId.IsSome || state.Match.PendingResult.IsSome ->
                    id = active
                | _ -> true)

    let private applyRouteContext (route: Route) (state: State) =
        match route with
        | Route.Inbox(InboxRoute messageId) ->
            { state with
                Inbox =
                    { state.Inbox with
                        SelectedMessageId = messageId } }
        | Route.Squad(SquadRoute.Detail playerId) ->
            { state with
                Squad =
                    { state.Squad with
                        SelectedPlayer = Some playerId } }
        | Route.Squad _ ->
            { state with
                Squad =
                    { state.Squad with
                        SelectedPlayer = None } }
        | Route.Training(TrainingRoute.Player playerId) ->
            { state with
                Training = { SelectedPlayer = Some playerId } }
        | Route.Training _ ->
            { state with
                Training = { SelectedPlayer = None } }
        | Route.Transfers TransferRoute.Market ->
            { state with
                Transfer =
                    { state.Transfer with
                        ActiveTab = MarketSearch
                        SelectedPlayerId = None
                        ActiveNegotiationId = None } }
        | Route.Transfers(TransferRoute.Player playerId) ->
            { state with
                Transfer =
                    { state.Transfer with
                        SelectedPlayerId = Some playerId } }
        | Route.Transfers TransferRoute.Watchlist ->
            { state with
                Transfer =
                    { state.Transfer with
                        ActiveTab = MyWatchlist } }
        | Route.Transfers TransferRoute.IncomingOffers ->
            { state with
                Transfer =
                    { state.Transfer with
                        ActiveTab = AppTypes.IncomingOffers } }
        | Route.Transfers TransferRoute.Negotiations ->
            { state with
                Transfer =
                    { state.Transfer with
                        ActiveTab = OutgoingOffers } }
        | Route.Transfers(TransferRoute.Negotiation negotiationId)
        | Route.Transfers(TransferRoute.Offer negotiationId) ->
            let selectedPlayerId =
                match state.Mode with
                | InGame(gs, _) -> gs.PendingNegotiations |> Map.tryFind negotiationId |> Option.map _.PlayerId
                | _ -> None

            { state with
                Transfer =
                    { state.Transfer with
                        ActiveTab = OutgoingOffers
                        ActiveNegotiationId = Some negotiationId
                        SelectedPlayerId = selectedPlayerId } }
        | Route.Transfers TransferRoute.History ->
            { state with
                Transfer =
                    { state.Transfer with
                        ActiveTab = TransferHistory } }
        | Route.Finances(FinanceRoute.Operation operationId) ->
            { state with
                Finance =
                    { state.Finance with
                        SelectedOperationId = Some operationId } }
        | Route.Finances FinanceRoute.Overview ->
            { state with
                Finance =
                    { state.Finance with
                        SelectedOperationId = None } }
        | Route.Calendar ->
            { state with
                Calendar =
                    { state.Calendar with
                        SelectedFixtureId = None } }
        | _ -> state

    let private navigateTo (route: Route) (state: State) : State =
        if not (routeAllowed state route) || state.Navigation.Current = route then
            state
        else
            { state with
                Navigation =
                    { Current = route
                      Back = state.Navigation.Current :: state.Navigation.Back
                      Forward = [] } }
            |> applyRouteContext route

    let private replaceRoute (route: Route) (state: State) : State =
        { state with
            Navigation =
                { Current = route
                  Back = []
                  Forward = [] } }

    let private goBack (state: State) : State =
        match state.Navigation.Back with
        | previous :: rest when routeAllowed state previous ->
            { state with
                Navigation =
                    { Current = previous
                      Back = rest
                      Forward = state.Navigation.Current :: state.Navigation.Forward } }
            |> applyRouteContext previous
        | _ -> state

    let private goForward (state: State) : State =
        match state.Navigation.Forward with
        | next :: rest when routeAllowed state next ->
            { state with
                Navigation =
                    { Current = next
                      Back = state.Navigation.Current :: state.Navigation.Back
                      Forward = rest } }
            |> applyRouteContext next
        | _ -> state

    /// Sends a payload to the live worker as the manager's command; pause and skip share this path.
    let private submitLiveCommand
        (live: FootballEngine.LiveMatch.LiveMatchState)
        (payload: FootballEngine.LiveMatch.LiveMatchCommandPayload)
        (state: State)
        : State * Cmd<Msg> =
        let command: FootballEngine.LiveMatch.LiveMatchCommand =
            { CommandId = FootballEngine.LiveMatch.MatchCommandId live.NextCommandId
              SessionId = live.SessionId
              ExpectedRevision = live.Revision
              IssuedAt = live.Clock.Elapsed
              Payload = payload }

        state.Match.RuntimeId
        |> Option.iter (fun runtimeId -> MatchRuntime.submit runtimeId command)

        { state with
            Match = MatchSlice.update (LiveMsg.CommandSubmitted command) state.Match },
        Cmd.none

    let private closeMatchRuntimeWhenLeaving (fromRoute: Route) (toRoute: Route) (state: State) =
        match fromRoute, toRoute with
        | Route.Match _, Route.Match _ -> state
        | Route.Match _, _ when
            state.Match.RequestedMatchId
            |> Option.exists (fun matchId ->
                // A match already in the record is only a recording: nobody has to finish watching it to go on.
                not (Map.containsKey matchId state.WorldClock.MatchExecutions))
            && (state.Match.RuntimeId.IsSome || state.Match.PendingResult.IsSome)
            ->
            state
        | Route.Match _, _ ->
            state.Match.RuntimeId |> Option.iter MatchRuntime.close

            { state with
                Match = MatchSlice.update LiveMsg.Close state.Match }
        | _ -> state

    let private pauseMatchWhenLeaving fromRoute toRoute (state: State) =
        match fromRoute, toRoute, state.Match.Live with
        | Route.Match _, Route.Match _, _ -> Cmd.none
        | Route.Match _, _, Some live when state.Match.RuntimeId.IsSome ->
            match live.Status with
            | FootballEngine.LiveMatch.Live _
            | FootballEngine.LiveMatch.Cruising -> Cmd.ofMsg (LiveMsg LiveMsg.TogglePause)
            | _ -> Cmd.none
        | _ -> Cmd.none

    let private listSlotsCmd (requestId: uint64) : Cmd<Msg> =
        Cmd.OfTask.either
            (fun () -> Db.listSaveSlotsAsync ())
            ()
            (fun result -> AppMsgs.PersistenceMsg(AppMsgs.SaveSlotsLoaded(requestId, result)))
            (fun ex -> AppMsgs.PersistenceMsg(AppMsgs.SaveSlotsLoaded(requestId, Error ex.Message)))

    let private loadSlotCmd (requestId: uint64) (slot: string) : Cmd<Msg> =
        Cmd.OfTask.either
            (fun () -> Db.loadEnvelope slot)
            ()
            (fun result -> AppMsgs.GameLoaded(requestId, slot, result))
            (fun ex -> AppMsgs.GameLoaded(requestId, slot, Error(Corrupt(slot, ex.Message))))

    let private manage (command: ManagerCommand) (gs: GameState) : Result<GameState, ManagerError> =
        ManagerCommands.handle WorldEngineConfig.defaults gs command

    /// A lineup edit the head coach cannot take (the club has none) leaves the game as it was.
    let private editLineup (change: Lineup option -> Lineup option) (gs: GameState) : GameState =
        match manage (SetLineup(change (GameState.getLineup gs.UserClubId gs))) gs with
        | Ok next -> next
        | Error _ -> gs

    /// Commands whose refusal changes nothing the user could act on: the game stays as it was.
    let private manageOrKeep (command: ManagerCommand) (gs: GameState) : GameState =
        manage command gs |> Result.defaultValue gs

    let update (msg: Msg) (state: State) : State * Cmd<Msg> =
        let withGame (f: GameState -> State * Cmd<Msg>) =
            match state.Mode with
            | InGame(gs, _) -> f gs
            | _ -> state, Cmd.none

        /// An order about the players to come or the country's squad: it is done and saved, or the player it was about is named with the reason.
        let peopleOrder (command: ManagerCommand) (player: PlayerId option) =
            withGame (fun gs ->
                let state = { state with ProspectToRelease = None }

                match manage command gs with
                | Ok newGs ->
                    { state with
                        Mode = InGame(newGs, managerEmployment newGs) },
                    SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings
                | Error refused ->
                    let name = player |> Option.bind (GameState.playerName gs) |> Option.defaultValue ""

                    state
                    |> pushNotification FootballEngine.Icons.NotificationIcons.error name (AcademyText.refusal refused),
                    Cmd.none)

        match msg with

        | StartupReady ->
            let automated =
                Environment.GetCommandLineArgs()
                |> Array.exists (fun arg ->
                    arg.StartsWith("--smoke", StringComparison.OrdinalIgnoreCase)
                    || arg.StartsWith("--shots", StringComparison.OrdinalIgnoreCase)
                    || arg.StartsWith("--viewer", StringComparison.OrdinalIgnoreCase))

            let startupCmd =
                if not automated && AppUpdater.isPackagedInstall AppContext.BaseDirectory then
                    Cmd.ofMsg (UpdateMsg(CheckForUpdates true))
                else
                    Cmd.none

            { state with
                Mode = NoSave
                Navigation =
                    { Current = Route.Setup
                      Back = []
                      Forward = [] }
                IsProcessing = false
                Setup = initSetupState
                ModLoadErrors =
                    if state.ResolvedData.IsSome then
                        []
                    else
                        [ "World data is unavailable. Check the installed data packages before starting a career." ] },
            startupCmd

        | SetupMsg OpenLoadGame ->
            let requestId = state.PersistenceRequestId + 1UL

            { state with
                Mode = NoSave
                Navigation = replaceRoute Route.Setup state |> fun next -> next.Navigation
                IsProcessing = false
                PersistenceRequestId = requestId
                Setup =
                    { state.Setup with
                        Step = LoadGame
                        SaveSlots = []
                        LoadState = LoadingSlots requestId } },
            listSlotsCmd requestId

        | SetupMsg CloseLoadGame -> UpdateSetup.handle CloseLoadGame state

        | SetupMsg CancelSetup -> UpdateSetup.handle CancelSetup state

        | SetupMsg m -> UpdateSetup.handle m state

        | PersistenceMsg ListSaveSlots ->
            let requestId = state.PersistenceRequestId + 1UL

            { state with
                PersistenceRequestId = requestId
                Setup =
                    { state.Setup with
                        Step = LoadGame
                        LoadState = LoadingSlots requestId } },
            listSlotsCmd requestId

        | PersistenceMsg(SaveSlotsLoaded(requestId, Ok slots)) ->
            match state.Setup.LoadState with
            | LoadingSlots current when current = requestId ->
                { state with
                    Setup =
                        { state.Setup with
                            SaveSlots = slots
                            LoadState = SlotsReady slots } },
                Cmd.none
            | _ -> state, Cmd.none

        | PersistenceMsg(SaveSlotsLoaded(requestId, Error error)) ->
            match state.Setup.LoadState with
            | LoadingSlots current when current = requestId ->
                { state with
                    Setup =
                        { state.Setup with
                            LoadState = SlotsLoadFailed error } },
                Cmd.none
            | _ -> state, Cmd.none

        | PersistenceMsg(LoadSlot slot) ->
            let knownSlot =
                state.Setup.SaveSlots |> List.exists (fun save -> save.SlotId = slot)

            if not knownSlot then
                { state with
                    Setup =
                        { state.Setup with
                            LoadState = SlotsLoadFailed $"Save slot '{slot}' is not in the current slot list." } },
                Cmd.none
            else
                let requestId = state.PersistenceRequestId + 1UL

                { state with
                    Mode = NoSave
                    Navigation = replaceRoute Route.Setup state |> fun next -> next.Navigation
                    IsProcessing = true
                    PersistenceRequestId = requestId
                    Setup =
                        { state.Setup with
                            Step = LoadGame
                            LoadState = LoadingSlot(slot, requestId) } },
                loadSlotCmd requestId slot

        | GameLoaded(requestId, slot, result) ->
            match state.Setup.LoadState with
            | LoadingSlot(currentSlot, currentRequest) when currentSlot = slot && currentRequest = requestId ->
                match result with
                | Ok loaded ->
                    let gs = loaded.State
                    let clock = loaded.WorldClock
                    let saveSettings = loaded.SaveSettings
                    let resolvedData = loaded.ResolvedData

                    match Localization.setActiveCode state.Settings.Appearance.Language with
                    | Ok() -> ()
                    | Error _ -> ()

                    let nextState =
                        { state with
                            Mode = InGame(gs, managerEmployment gs)
                            Navigation =
                                { Current = Route.Home
                                  Back = []
                                  Forward = [] }
                            IsProcessing = false
                            WorldClock = clock
                            ResolvedData = Some resolvedData
                            SaveSettings = saveSettings
                            ActiveSlot = Some slot
                            SaveStatus = Saved gs.CurrentDate
                            AdvanceTarget = None
                            Tactics =
                                { DraggedPlayer = None
                                  SelectedSlot = None
                                  History = [] }
                            Setup = initSetupState
                            ModLoadErrors = [] }

                    let recovered =
                        if loaded.RecoveredFromBackup then
                            nextState
                            |> pushNotification
                                IconKind.AlertCircle
                                (Localization.resolve TranslationKey.SaveRecoveredTitle [])
                                (Localization.resolve TranslationKey.SaveRecoveredBody [])
                        else
                            nextState

                    let announced =
                        match loaded.Notices with
                        | [] -> recovered
                        | notices ->
                            recovered
                            |> pushNotification
                                IconKind.InfoCircle
                                (Localization.resolve TranslationKey.SaveUpdatedTitle [])
                                (notices |> List.map loadNoticeText |> String.concat " ")

                    announced, Cmd.none
                | Error error ->
                    { state with
                        Mode = NoSave
                        Navigation =
                            { Current = Route.Setup
                              Back = []
                              Forward = [] }
                        IsProcessing = false
                        Setup =
                            { state.Setup with
                                LoadState = LoadFailed(slot, error) } },
                    Cmd.none
            | _ -> state, Cmd.none

        | PersistenceMsg SaveCurrent ->
            match state.Mode with
            | InGame _ when state.Match.RuntimeId.IsSome || state.Match.PendingResult.IsSome ->
                state
                |> pushNotification
                    IconKind.InfoCircle
                    (Localization.resolve TranslationKey.ManualSave [])
                    (Localization.resolve TranslationKey.SaveAfterMatch []),
                Cmd.none
            | InGame(gs, _) when not state.IsProcessing ->
                let requestId = state.PersistenceRequestId + 1UL

                let nextState =
                    { state with
                        PersistenceRequestId = requestId
                        SaveStatus = Saving requestId }

                nextState, SimHelpers.saveCmdWithRequest nextState requestId gs state.WorldClock state.SaveSettings
            | _ -> state, Cmd.none

        | PersistenceMsg(SaveCompleted(requestId, slot, revision, result)) ->
            match state.SaveStatus, state.ActiveSlot with
            | Saving currentRequest, Some activeSlot when
                currentRequest = requestId
                && activeSlot = slot
                && state.WorldClock.Revision = revision
                ->
                match result with
                | Ok() ->
                    { state with
                        SaveStatus = Saved DateTime.UtcNow },
                    Cmd.none
                | Error error ->
                    { state with
                        SaveStatus = SaveFailed error }
                    |> pushNotification
                        IconKind.AlertCircle
                        (Localization.resolve TranslationKey.SaveFailedTitle [])
                        error,
                    Cmd.none
            | _ -> state, Cmd.none

        | ModEditorMsg m ->
            let nextEditorState, cmd = UpdateModEditor.update m state.ModEditor

            // Publishing with "enable" ends in a playable world: the package joins the active profile
            // and the content is reloaded, so the next career already uses it.
            let enableCmd =
                match m, nextEditorState.PublishStatus with
                | ModEditorMsg.PublishMod true, ModEditorTypes.Published(_, true) ->
                    let modId = nextEditorState.Document.Manifest.Id
                    // An empty profile means "everything installed"; listing only the new mod would drop the built-in world.
                    let installed = nextEditorState.Library |> List.map _.ModId

                    Cmd.batch
                        [ Cmd.ofMsg (
                              SettingsMsg(
                                  UpdateGlobal(fun gs ->
                                      let data = gs.Data

                                      { gs with
                                          Data =
                                              { data with
                                                  ActiveMods =
                                                      (if data.ActiveMods.IsEmpty then
                                                           installed
                                                       else
                                                           data.ActiveMods)
                                                      @ [ modId ]
                                                      |> List.distinct
                                                  ModOrder =
                                                      if List.contains modId data.ModOrder then
                                                          data.ModOrder
                                                      else
                                                          data.ModOrder @ [ modId ] } })
                              )
                          )
                          Cmd.ofMsg ReloadMods ]
                | _ -> Cmd.none

            { state with
                ModEditor = nextEditorState },
            Cmd.batch [ Cmd.map ModEditorMsg cmd; enableCmd ]

        | SimMsg m ->
            let nextState, cmd = UpdateSim.handle m state

            let invalidated =
                match m with
                | AdvanceDone _
                | SeasonAdvanceDone _
                | UserMatchDone _ -> invalidateTransferCache nextState
                | _ -> nextState

            invalidated, cmd

        | TransferMsg m -> UpdateTransfer.handle m state

        | FinanceMsg m ->
            { state with
                Finance = FinanceSlice.update m state.Finance },
            Cmd.none

        | StadiumMsg(StadiumMsg.ConsiderWork work) -> { state with StadiumWork = work }, Cmd.none

        | StadiumMsg(StadiumMsg.OrderWork work) ->
            withGame (fun gs ->
                match manage (BuildStadium work) gs with
                | Ok newGs ->
                    { state with
                        StadiumWork = None
                        Mode = InGame(newGs, managerEmployment newGs) },
                    SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings
                | Error refused ->
                    let reason =
                        match refused with
                        | StadiumRefused refusal -> StadiumText.refusal refusal
                        | _ -> StadiumText.refusal StadiumRefusal.NotOnOffer

                    { state with StadiumWork = None }
                    |> pushNotification IconKind.AlertCircle (StadiumText.work work) reason,
                    Cmd.none)

        | AcademyMsg(AcademyMsg.ConsiderRelease player) ->
            { state with
                ProspectToRelease = player },
            Cmd.none

        | AcademyMsg(AcademyMsg.ChooseSchool school) -> peopleOrder (SetAcademySchool school) None

        | AcademyMsg(AcademyMsg.Promote player) -> peopleOrder (PromoteProspect player) (Some player)

        | AcademyMsg(AcademyMsg.Release player) -> peopleOrder (ReleaseProspect player) (Some player)

        | AcademyMsg(AcademyMsg.Lend player) -> peopleOrder (LendPlayer player) (Some player)

        | CalendarMsg m ->
            { state with
                Calendar = CalendarSlice.update m state.Calendar },
            Cmd.none

        | NewsMsg(SetNewsFilter filter) ->
            { state with
                News = { Filter = filter } },
            Cmd.none

        | CareerMsg(NameForCountry(player, word)) -> peopleOrder (SetCallUp(player, word)) (Some player)

        | CareerMsg msg ->
            match state.Mode, msg with
            | InGame(gs, _), DeclineJobOffer offerId ->
                let gs = FootballEngine.World.Pulse.JobMarket.decline offerId gs

                { state with
                    Mode = InGame(gs, managerEmployment gs) },
                Cmd.none
            | InGame(gs, _), AcceptJobOffer offerId ->
                match
                    FootballEngine.World.Pulse.JobMarket.accept WorldPulseConfig.defaults gs.CurrentDate offerId gs
                with
                | Ok hired ->
                    let clubName =
                        hired.Clubs
                        |> Map.tryFind hired.UserClubId
                        |> Option.map _.Name
                        |> Option.defaultValue ""

                    { state with
                        Mode = InGame(hired, managerEmployment hired)
                        SelectedLeagueId =
                            SimHelpers.leagueOf hired hired.UserClubId
                            |> Option.defaultValue state.SelectedLeagueId
                        Navigation =
                            { Current = Route.Home
                              Back = []
                              Forward = [] } }
                    |> pushNotification
                        FootballEngine.Icons.NotificationIcons.newCareer
                        (Localization.resolve TranslationKey.JobAcceptedTitle [ "club", clubName ])
                        (Localization.resolve TranslationKey.JobAcceptedBody [ "club", clubName ]),
                    Cmd.none
                | Error error ->
                    state |> pushNotification FootballEngine.Icons.NotificationIcons.error error "", Cmd.none
            | _ -> state, Cmd.none

        | NotificationMsg nm ->
            match nm with
            | DismissNotification id ->
                { state with
                    Notifications = state.Notifications |> List.filter (fun n -> n.Id <> id) },
                Cmd.none
            | DismissAll -> { state with Notifications = [] }, Cmd.none
            | PushNotification note ->
                { state with
                    Notifications = note :: state.Notifications |> List.truncate 20
                    NextNotificationId = state.NextNotificationId + 1 },
                Cmd.none

        | SquadMsg(SquadMsg.RenewContract playerId) ->
            withGame (fun gs ->
                match manage (RenewContract playerId) gs with
                | Ok newGs ->
                    { state with
                        Mode = InGame(newGs, managerEmployment newGs) },
                    SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings
                | Error(RenewalRefused reason) ->
                    state
                    |> pushNotification
                        FootballEngine.Icons.NotificationIcons.error
                        (GameState.playerName gs playerId |> Option.defaultValue "")
                        (SituationText.renewalRefusal reason),
                    Cmd.none
                | Error _ -> state, Cmd.none)

        | SquadMsg m ->
            { state with
                Squad = SquadSlice.update m state.Squad },
            Cmd.none

        | TacticsMsg(TacticsMsg.SelectSlot slot) ->
            { state with
                Tactics = TacticsSlice.update (TacticsMsg.SelectSlot slot) state.Tactics },
            Cmd.none

        | TacticsMsg(TacticsMsg.SetFormation formation) ->
            withGame (fun gs ->
                let state = pushTacticsHistory gs state

                let newGs =
                    editLineup
                        (fun currentLineupOpt ->
                            let lineup =
                                match currentLineupOpt with
                                | Some l -> l
                                | None ->
                                    { Formation = formation
                                      Philosophy = Philosophy.Possession
                                      Instructions = Philosophy.instructions Philosophy.Possession
                                      Slots = [] }

                            Some
                                { Formation = formation
                                  Philosophy = lineup.Philosophy
                                  Instructions = lineup.Instructions
                                  Slots = buildNewLineupSlots formation currentLineupOpt })
                        gs

                { state with
                    Mode = InGame(newGs, managerEmployment newGs)
                    SelectedTactics = formation },
                Cmd.none)

        | TacticsMsg(TacticsMsg.SetPhilosophy philosophy) ->
            withGame (fun gs ->
                let state = pushTacticsHistory gs state

                // A philosophy is a named set of instructions, so picking one replaces them; the formation and the
                // eleven stay the manager's own choice.
                let newGs =
                    editLineup
                        (Option.map (fun l ->
                            { l with
                                Philosophy = philosophy
                                Instructions = Philosophy.adopt philosophy l.Instructions }))
                        gs

                { state with
                    Mode = InGame(newGs, managerEmployment newGs) },
                Cmd.none)

        | TacticsMsg(TacticsMsg.SetInstruction f) ->
            withGame (fun gs ->
                let state = pushTacticsHistory gs state

                let newGs =
                    editLineup
                        (Option.map (fun lineup ->
                            { lineup with
                                Instructions = f lineup.Instructions }))
                        gs

                { state with
                    Mode = InGame(newGs, managerEmployment newGs) },
                Cmd.none)

        | TacticsMsg(TacticsMsg.DropPlayerInSlot(targetIdx, pId)) ->
            withGame (fun gs ->
                let state = pushTacticsHistory gs state

                let swapPlayer (idx: int) (pid: PlayerId) (lineup: Lineup) : Lineup =
                    let outgoing =
                        lineup.Slots
                        |> List.tryFind (fun slot -> slot.Index = idx)
                        |> Option.bind _.PlayerId

                    let updatedSlots =
                        lineup.Slots
                        |> List.map (fun slot ->
                            if slot.Index = idx then
                                { slot with PlayerId = Some pid }
                            elif slot.PlayerId = Some pid then
                                { slot with PlayerId = outgoing }
                            else
                                slot)

                    { lineup with Slots = updatedSlots }

                let newGs =
                    editLineup
                        (fun currentLineupOpt ->
                            let defaultLineup =
                                { Formation = state.SelectedTactics
                                  Philosophy = Philosophy.Possession
                                  Instructions = Philosophy.instructions Philosophy.Possession
                                  Slots =
                                    FormationData.getFormation state.SelectedTactics
                                    |> List.map (fun fs ->
                                        { Index = fs.Index
                                          Role = fs.Role
                                          X = fs.X
                                          Y = fs.Y
                                          PlayerId = None })
                                    |> List.sortBy _.Index }

                            let current = currentLineupOpt |> Option.defaultValue defaultLineup
                            Some(swapPlayer targetIdx pId current))
                        gs

                { state with
                    Mode = InGame(newGs, managerEmployment newGs)
                    Tactics =
                        { state.Tactics with
                            DraggedPlayer = None
                            SelectedSlot = None } },
                Cmd.none)

        | TacticsMsg(TacticsMsg.StartDrag id) ->
            { state with
                Tactics =
                    { state.Tactics with
                        DraggedPlayer = Some id } },
            Cmd.none

        | TacticsMsg(TacticsMsg.EndDrag) ->
            { state with
                Tactics =
                    { state.Tactics with
                        DraggedPlayer = None } },
            Cmd.none

        | TacticsMsg TacticsMsg.QuickPick ->
            withGame (fun gs ->
                let state = pushTacticsHistory gs state

                let squad =
                    GameState.getSquad gs.UserClubId gs
                    |> List.filter (fun player -> player.Status = Available)

                let formation =
                    GameState.getLineup gs.UserClubId gs
                    |> Option.map _.Formation
                    |> Option.defaultValue state.SelectedTactics

                let slots = FormationData.getFormation formation
                let picks = TacticalSuitability.quickPick slots squad

                let newGs =
                    editLineup
                        (fun currentOpt ->
                            let current =
                                currentOpt
                                |> Option.defaultValue
                                    { Formation = formation
                                      Philosophy = Philosophy.Possession
                                      Instructions = Philosophy.instructions Philosophy.Possession
                                      Slots = [] }

                            let filled =
                                slots
                                |> List.map (fun fs ->
                                    { Index = fs.Index
                                      Role = fs.Role
                                      X = fs.X
                                      Y = fs.Y
                                      PlayerId = picks.TryFind fs.Index })

                            Some
                                { current with
                                    Formation = formation
                                    Slots = filled })
                        gs

                { state with
                    Mode = InGame(newGs, managerEmployment newGs)
                    SelectedTactics = formation },
                Cmd.none)

        | TacticsMsg TacticsMsg.UndoTactics ->
            withGame (fun gs ->
                match TacticsSlice.undoDraft state.Tactics.History with
                | None -> state, Cmd.none
                | Some(head, tail) ->
                    let newGs = editLineup (fun _ -> Some head) gs

                    { state with
                        Mode = InGame(newGs, managerEmployment newGs)
                        SaveStatus = SaveIdle
                        PersistenceRequestId = state.PersistenceRequestId + 1UL
                        Tactics = { state.Tactics with History = tail } },
                    Cmd.none)

        | TrainingMsg(TrainingMsg.SelectPlayer id) ->
            { state with
                Training =
                    { state.Training with
                        SelectedPlayer = Some id } },
            Cmd.none

        | TrainingMsg(TrainingMsg.ClearSelection) ->
            { state with
                Training =
                    { state.Training with
                        SelectedPlayer = None } },
            Cmd.none

        | TrainingMsg(TrainingMsg.SetPlan(playerId, plan)) ->
            withGame (fun gs ->
                let newGs = manageOrKeep (SetTrainingPlan(playerId, plan)) gs

                { state with
                    Mode = InGame(newGs, managerEmployment newGs) },
                SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings)

        | TrainingMsg(TrainingMsg.SetTeamEmphasis emphasis) ->
            withGame (fun gs ->
                let newGs = manageOrKeep (SetTeamEmphasis emphasis) gs

                { state with
                    Mode = InGame(newGs, managerEmployment newGs) },
                SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings)

        | TrainingMsg(TrainingMsg.BulkApply rule) ->
            withGame (fun gs ->
                let newGs = manageOrKeep (ApplyTrainingRule rule) gs

                { state with
                    Mode = InGame(newGs, managerEmployment newGs) },
                SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings)

        | InboxMsg(InboxMsg.MarkAsRead messageId) ->
            withGame (fun gs ->
                let newGs = manageOrKeep (MarkMessageRead messageId) gs

                { state with
                    Mode = InGame(newGs, managerEmployment newGs) },
                SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings)

        | InboxMsg(InboxMsg.MarkActionTaken messageId) ->
            withGame (fun gs ->
                let newGs = manageOrKeep (MarkMessageActionTaken messageId) gs

                { state with
                    Mode = InGame(newGs, managerEmployment newGs) },
                SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings)

        | InboxMsg(InboxMsg.AnswerSituation(situationId, choice)) ->
            withGame (fun gs ->
                let balance =
                    FootballEngine.Core.Match.CareerBalance.forSave (Some state.SaveSettings)

                match
                    FootballEngine.World.Pulse.Situations.answer
                        balance.World.Engine
                        balance.World.Pulse
                        situationId
                        choice
                        gs
                with
                | Ok newGs ->
                    { state with
                        Mode = InGame(newGs, managerEmployment newGs) },
                    SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings
                | Error reason ->
                    let title =
                        gs.Situations
                        |> List.tryFind (fun s -> s.Id = situationId)
                        |> Option.map (fun s -> SituationText.choice gs s.Kind choice)
                        |> Option.defaultValue ""

                    state
                    |> pushNotification
                        FootballEngine.Icons.NotificationIcons.error
                        title
                        (SituationText.refusal reason),
                    Cmd.none)

        | InboxMsg(InboxMsg.SetRequiresActionOnly value) ->
            { state with
                Inbox = InboxSlice.update (InboxMsg.SetRequiresActionOnly value) state.Inbox },
            Cmd.none

        | InboxMsg(InboxMsg.SetUnreadOnly value) ->
            { state with
                Inbox = InboxSlice.update (InboxMsg.SetUnreadOnly value) state.Inbox },
            Cmd.none

        | InboxMsg(InboxMsg.SetCategoryFilter category) ->
            { state with
                Inbox = InboxSlice.update (InboxMsg.SetCategoryFilter category) state.Inbox },
            Cmd.none

        | InboxMsg InboxMsg.ClearSelection ->
            { state with
                Inbox = InboxSlice.update InboxMsg.ClearSelection state.Inbox },
            Cmd.none

        | InboxMsg(InboxMsg.SelectMessage messageId) ->
            withGame (fun gs ->
                let newGs = manageOrKeep (MarkMessageRead messageId) gs

                let selected =
                    { state with
                        Mode = InGame(newGs, managerEmployment newGs)
                        Inbox = InboxSlice.update (InboxMsg.SelectMessage messageId) state.Inbox }

                let navigated = navigateTo (Route.Inbox(InboxRoute(Some messageId))) selected
                navigated, SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings)

        | LiveMsg(LiveMsg.RuntimePublicationAvailable runtimeId) ->
            // One wake drains everything published since the last one, so the view is rebuilt once per batch
            // rather than once per publication.
            let rec drain budget state commands =
                match state.Match.RuntimeId with
                // A skip publishes as fast as the worker runs; the budget hands the thread back to rendering and
                // continues on the next message instead of draining forever.
                | Some activeRuntime when activeRuntime = runtimeId && budget = 0 ->
                    state, Cmd.batch (Cmd.ofMsg (LiveMsg(LiveMsg.RuntimePublicationAvailable runtimeId)) :: commands)
                | Some activeRuntime when activeRuntime = runtimeId ->
                    match MatchRuntime.tryTake runtimeId with
                    | None -> state, Cmd.batch commands
                    | Some publication ->
                        match publication with
                        | MatchRuntimePublication.Connected(sessionId, fixture, revision, source) ->
                            drain
                                (budget - 1)
                                { state with
                                    Match =
                                        MatchSlice.update
                                            (LiveMsg.SessionConnected(sessionId, fixture, revision, source))
                                            state.Match }
                                commands
                        | MatchRuntimePublication.CommandAccepted(commandId, point) ->
                            drain
                                (budget - 1)
                                { state with
                                    Match = MatchSlice.update (LiveMsg.CommandAccepted(commandId, point)) state.Match }
                                commands
                        | MatchRuntimePublication.CommandApplied(commandId, revision, appliedAt) ->
                            drain
                                (budget - 1)
                                { state with
                                    Match =
                                        MatchSlice.update
                                            (LiveMsg.CommandApplied(commandId, revision, appliedAt))
                                            state.Match }
                                commands
                        | MatchRuntimePublication.CommandRejected(commandId, rejection) ->
                            drain
                                (budget - 1)
                                { state with
                                    Match =
                                        MatchSlice.update (LiveMsg.CommandRejected(commandId, rejection)) state.Match }
                                commands
                        | MatchRuntimePublication.StatusChanged status ->
                            let nextState =
                                { state with
                                    Match = MatchSlice.update (LiveMsg.RuntimeStatusChanged status) state.Match }

                            let pause =
                                match nextState.Navigation.Current, status with
                                | Route.Match _, _ -> Cmd.none
                                | _, FootballEngine.LiveMatch.Live _
                                | _, FootballEngine.LiveMatch.Cruising -> Cmd.ofMsg (LiveMsg LiveMsg.TogglePause)
                                | _ -> Cmd.none

                            drain (budget - 1) nextState (pause :: commands)
                        | MatchRuntimePublication.Semantic semantic ->
                            drain
                                (budget - 1)
                                { state with
                                    Match = MatchSlice.applySemantic semantic state.Match }
                                commands
                        | MatchRuntimePublication.SemanticReset semantic ->
                            drain
                                (budget - 1)
                                { state with
                                    Match = MatchSlice.applySemanticReset semantic state.Match }
                                commands
                        | MatchRuntimePublication.Failed error ->
                            MatchRuntime.close runtimeId

                            { state with
                                IsProcessing = false
                                Match = MatchSlice.applyFailed error state.Match },
                            Cmd.batch commands
                        | MatchRuntimePublication.Finished result ->
                            // The runtime stays open until the result is confirmed: the pitch is drawn from its stream.
                            { state with
                                Match =
                                    { MatchSlice.applyFinished runtimeId result state.Match with
                                        PendingResult = Some result } },
                            Cmd.batch commands
                | _ -> state, Cmd.batch commands

            drain 64 state []

        | LiveMsg LiveMsg.ConfirmFinish when
            state.Match.Live
            |> Option.exists (fun live -> live.Source = FootballEngine.LiveMatch.RecordedReplay)
            ->
            // A recording has no result to commit, so leaving it goes straight back to the match's review.
            state.Match.RuntimeId |> Option.iter MatchRuntime.close

            match state.Match.Live with
            | Some live ->
                navigateTo
                    (Route.Match(live.Fixture.MatchId, MatchPhase.Postmatch))
                    { state with
                        Match = MatchSlice.clearState },
                Cmd.none
            | None -> state, Cmd.none

        | LiveMsg LiveMsg.ConfirmFinish ->
            match state.Match.PendingResult with
            | None -> state, Cmd.none
            | Some result ->
                let runtimeId = state.Match.RuntimeId |> Option.defaultValue (MatchRuntimeId 0UL)

                let commit () =
                    let isReplay =
                        state.Match.Live
                        |> Option.exists (fun live ->
                            match live.Source with
                            | FootballEngine.LiveMatch.RecordedReplay -> true
                            | FootballEngine.LiveMatch.LiveSession -> false)

                    if isReplay then
                        MatchRuntime.close runtimeId

                        { state with
                            Match =
                                state.Match
                                |> MatchSlice.applyFinished runtimeId result
                                |> fun matchState ->
                                    { matchState with
                                        RuntimeId = None
                                        PendingResult = None } },
                        Cmd.none
                    else
                        match state.Mode with
                        | InGame(gs, _) ->
                            let balance =
                                FootballEngine.Core.Match.CareerBalance.forSave (Some state.SaveSettings)

                            match commitUserMatchJobWithBalance balance state.WorldClock gs result with
                            | Error error ->
                                MatchRuntime.close runtimeId

                                { state with
                                    IsProcessing = false
                                    Match = MatchSlice.applyFailed error state.Match },
                                Cmd.none
                            | Ok matchDay ->
                                MatchRuntime.close runtimeId
                                let committed, cmd = UpdateSim.handle (UserMatchDone matchDay) state

                                { committed with
                                    Match =
                                        MatchSlice.applyFinished runtimeId result committed.Match
                                        |> fun matchState -> { matchState with PendingResult = None } }
                                |> invalidateTransferCache,
                                cmd
                        | _ ->
                            MatchRuntime.close runtimeId
                            state, Cmd.none

                commit ()

        | LiveMsg(LiveMsg.OpenReplay(matchId, startAt)) ->
            match state.Mode with
            | InGame(gs, _) ->
                state.Match.RuntimeId |> Option.iter MatchRuntime.close

                let runtimeId =
                    MatchRuntime.createReplay matchId gs state.WorldClock (Some state.SaveSettings) startAt

                let opened =
                    { state with
                        IsProcessing = false
                        Match =
                            { MatchSlice.clearState with
                                Camera = state.Match.Camera
                                ReadPlay = state.Match.ReadPlay
                                ShowFps = state.Match.ShowFps
                                ShowPitchControl = state.Match.ShowPitchControl
                                CleanView = state.Match.CleanView
                                RuntimeId = Some runtimeId
                                RequestedMatchId = Some matchId
                                Live = None } }
                    |> navigateTo (Route.Match(matchId, MatchPhase.Replay))

                opened, Cmd.ofEffect (fun dispatch -> MatchRuntime.start runtimeId dispatch)
            | _ -> state, Cmd.none

        | LiveMsg(LiveMsg.SeekReplay target) ->
            match state.Match.Live, state.Match.RequestedMatchId with
            | Some live, _ when state.Match.RuntimeId.IsSome && target > live.Clock.Elapsed ->
                submitLiveCommand live (FootballEngine.LiveMatch.SkipAhead target) state
            | _, Some matchId -> state, Cmd.ofMsg (LiveMsg(LiveMsg.OpenReplay(matchId, target)))
            | _ -> state, Cmd.none

        | LiveMsg LiveMsg.TogglePause ->
            match state.Match.Live with
            | None -> state, Cmd.none
            | Some _ when state.Match.PendingResult.IsSome -> state, Cmd.none
            | Some live ->
                let payload =
                    match live.Status with
                    | FootballEngine.LiveMatch.Paused
                    | FootballEngine.LiveMatch.KeyMomentStop _
                    | FootballEngine.LiveMatch.HalfTime -> FootballEngine.LiveMatch.ResumeMatch
                    | _ -> FootballEngine.LiveMatch.PauseMatch

                submitLiveCommand live payload state

        | LiveMsg(LiveMsg.CommandSubmitted command) ->
            state.Match.RuntimeId
            |> Option.iter (fun runtimeId -> MatchRuntime.submit runtimeId command)

            { state with
                Match = MatchSlice.update (LiveMsg.CommandSubmitted command) state.Match },
            Cmd.none

        | LiveMsg(LiveMsg.Close) ->
            state.Match.RuntimeId |> Option.iter MatchRuntime.close

            let nextState =
                { state with
                    Match = MatchSlice.update LiveMsg.Close state.Match }

            let backed = goBack nextState

            if backed.Navigation.Current = state.Navigation.Current then
                replaceRoute Route.Home backed, Cmd.none
            else
                backed, Cmd.none

        | LiveMsg m ->
            { state with
                Match = MatchSlice.update m state.Match },
            Cmd.none

        | SettingsMsg m ->
            match m with
            | UpdateGlobal change ->
                let next = change state.Settings
                applyPreferences next
                { state with Settings = next }, savePreferencesCmd next
            | ResetSettings ->
                // Mods are a choice about the world, not a preference of the screen, so they survive the reset.
                let next =
                    { GlobalSettings.defaults with
                        Data = state.Settings.Data }

                applyPreferences next
                { state with Settings = next }, savePreferencesCmd next
            | ChangeDifficulty difficulty ->
                let settings =
                    { state.SaveSettings with
                        Difficulty = difficulty }

                let saveCmd =
                    match state.Mode with
                    | InGame(gs, _) -> SimHelpers.saveCmdForState state gs state.WorldClock settings
                    | _ -> Cmd.none

                { state with SaveSettings = settings }, saveCmd

        | Navigate route ->
            let nextState =
                let navigated = navigateTo route state

                let navigated =
                    closeMatchRuntimeWhenLeaving state.Navigation.Current navigated.Navigation.Current navigated

                match route with
                | Route.ModEditor ->
                    { navigated with
                        ModEditor = UpdateModEditor.refreshLibrary navigated.ModEditor }
                | _ -> navigated

            let nextState, readCmd =
                match route, nextState.Mode with
                | Route.Inbox(InboxRoute(Some messageId)), InGame(gs, _) ->
                    match gs.Inbox |> List.tryFind (fun message -> message.Id = messageId) with
                    | Some message when not message.IsRead ->
                        let newGs = manageOrKeep (MarkMessageRead messageId) gs

                        { nextState with
                            Mode = InGame(newGs, managerEmployment newGs) },
                        SimHelpers.saveCmdForState nextState newGs nextState.WorldClock nextState.SaveSettings
                    | _ -> nextState, Cmd.none
                | _ -> nextState, Cmd.none

            let cmd =
                match nextState.Navigation.Current with
                | Route.Match(_, MatchPhase.Live) when nextState.Match.RuntimeId.IsNone ->
                    Cmd.ofMsg (SimMsg SimulateUserFixture)
                | Route.Transfers _ ->
                    match state.Navigation.Current with
                    // The market is read again on the way in: days pass and scouts report between visits.
                    | Route.Transfers _ when not state.Transfer.CachedPlayers.IsEmpty -> Cmd.none
                    | _ -> Cmd.ofMsg (TransferMsg Load)
                | _ -> Cmd.none

            nextState,
            Cmd.batch
                [ pauseMatchWhenLeaving state.Navigation.Current nextState.Navigation.Current state
                  readCmd
                  cmd ]

        | GoBack ->
            let backed = goBack state

            closeMatchRuntimeWhenLeaving state.Navigation.Current backed.Navigation.Current backed,
            pauseMatchWhenLeaving state.Navigation.Current backed.Navigation.Current state

        | GoForward ->
            let forwarded = goForward state

            closeMatchRuntimeWhenLeaving state.Navigation.Current forwarded.Navigation.Current forwarded,
            pauseMatchWhenLeaving state.Navigation.Current forwarded.Navigation.Current state

        | CommandPaletteMsg paletteMsg ->
            let recordRecent (id: string) (recent: string list) =
                id :: (recent |> List.filter ((<>) id)) |> List.truncate 6

            let executeAction (id: string) (action: CommandAction) =
                let closed =
                    { state with
                        CommandPalette =
                            { state.CommandPalette with
                                IsOpen = false
                                Query = ""
                                SelectedIndex = 0
                                RecentIds = recordRecent id state.CommandPalette.RecentIds } }

                let cmd =
                    match action with
                    | CommandNavigate route -> Cmd.ofMsg (Navigate route)
                    | CommandAdvance ->
                        match CareerFlow.continuation closed with
                        | CareerFlow.AdvanceDay _ -> Cmd.ofMsg (SimMsg AdvanceToNextEvent)
                        | _ -> Cmd.ofMsg (SimMsg ContinueCareer)
                    | CommandSave -> Cmd.ofMsg (PersistenceMsg SaveCurrent)
                    | CommandSetTheme preset ->
                        Cmd.ofMsg (
                            SettingsMsg(
                                UpdateGlobal(fun s ->
                                    { s with
                                        Appearance = { s.Appearance with Theme = preset } })
                            )
                        )
                    | CommandSetClubPolarity polarity ->
                        Cmd.ofMsg (
                            SettingsMsg(
                                UpdateGlobal(fun s ->
                                    { s with
                                        Appearance =
                                            { s.Appearance with
                                                Theme = ThemePreset.ClubAdaptive
                                                ClubAdaptiveVariant = polarity } })
                            )
                        )
                    | CommandSetDensity density ->
                        Cmd.ofMsg (
                            SettingsMsg(
                                UpdateGlobal(fun s ->
                                    { s with
                                        Appearance = { s.Appearance with Density = density } })
                            )
                        )
                    | CommandToggleHighContrast ->
                        Cmd.ofMsg (
                            SettingsMsg(
                                UpdateGlobal(fun s ->
                                    { s with
                                        Appearance =
                                            { s.Appearance with
                                                HighContrast = not s.Appearance.HighContrast } })
                            )
                        )
                    | CommandToggleSidebar -> Cmd.ofMsg ToggleSidebar
                    | CommandSetLanguage code ->
                        Cmd.ofMsg (
                            SettingsMsg(
                                UpdateGlobal(fun s ->
                                    { s with
                                        Appearance = { s.Appearance with Language = code } })
                            )
                        )
                    | CommandOpenShortcutsHelp -> Cmd.ofMsg ToggleShortcutsHelp

                closed, cmd

            match paletteMsg with
            | OpenPalette ->
                { state with
                    ShortcutsHelpOpen = false
                    CommandPalette =
                        { state.CommandPalette with
                            IsOpen = true
                            Query = ""
                            SelectedIndex = 0 } },
                Cmd.none
            | ClosePalette ->
                { state with
                    CommandPalette =
                        { state.CommandPalette with
                            IsOpen = false
                            Query = ""
                            SelectedIndex = 0 } },
                Cmd.none
            | SetQuery query ->
                { state with
                    CommandPalette =
                        { state.CommandPalette with
                            Query = query
                            SelectedIndex = 0 } },
                Cmd.none
            | MoveSelection delta ->
                let count = (CommandPalette.search state).Length

                let nextIndex =
                    if count = 0 then
                        0
                    else
                        (state.CommandPalette.SelectedIndex + delta + count) % count

                { state with
                    CommandPalette =
                        { state.CommandPalette with
                            SelectedIndex = nextIndex } },
                Cmd.none
            | ExecuteSelected ->
                let items = CommandPalette.search state

                match
                    items
                    |> List.tryItem state.CommandPalette.SelectedIndex
                    |> Option.orElse (List.tryHead items)
                with
                | Some item -> executeAction item.Id item.Action
                | None ->
                    { state with
                        CommandPalette =
                            { state.CommandPalette with
                                IsOpen = false } },
                    Cmd.none
            | Execute(id, action) -> executeAction id action

        | ToggleShortcutsHelp ->
            { state with
                CommandPalette =
                    { state.CommandPalette with
                        IsOpen = false }
                ShortcutsHelpOpen = not state.ShortcutsHelpOpen },
            Cmd.none

        | ToggleSidebar ->
            { state with
                SidebarCollapsed = not state.SidebarCollapsed },
            Cmd.none

        | CycleThemePreset ->
            let nextPreset = ThemePreset.next state.Settings.Appearance.Theme

            let next =
                { state.Settings with
                    Appearance =
                        { state.Settings.Appearance with
                            Theme = nextPreset } }

            applyPreferences next
            { state with Settings = next }, savePreferencesCmd next

        | ToggleUiDensity ->
            let nextDensity =
                if state.Settings.Appearance.Density = UiDensity.Compact then
                    UiDensity.Comfortable
                else
                    UiDensity.Compact

            let next =
                { state.Settings with
                    Appearance =
                        { state.Settings.Appearance with
                            Density = nextDensity } }

            applyPreferences next
            { state with Settings = next }, savePreferencesCmd next

        | HandleEscape ->
            if state.CommandPalette.IsOpen then
                { state with
                    CommandPalette =
                        { state.CommandPalette with
                            IsOpen = false
                            Query = ""
                            SelectedIndex = 0 } },
                Cmd.none
            elif state.ShortcutsHelpOpen then
                { state with ShortcutsHelpOpen = false }, Cmd.none
            else
                match state.Navigation.Current with
                | Route.Squad _ when state.Squad.SelectedPlayer.IsSome ->
                    { state with
                        Squad =
                            { state.Squad with
                                SelectedPlayer = None } },
                    Cmd.none
                | Route.Inbox _ when state.Inbox.SelectedMessageId.IsSome ->
                    { state with
                        Inbox =
                            { state.Inbox with
                                SelectedMessageId = None } },
                    Cmd.none
                | Route.Training _ when state.Training.SelectedPlayer.IsSome ->
                    { state with
                        Training =
                            { state.Training with
                                SelectedPlayer = None } },
                    Cmd.none
                | Route.Transfers _ when state.Transfer.SelectedPlayerId.IsSome ->
                    { state with
                        Transfer =
                            { state.Transfer with
                                SelectedPlayerId = None } },
                    Cmd.none
                | _ -> state, Cmd.none

        | ChangeLeague leagueId ->
            { state with
                SelectedLeagueId = leagueId },
            Cmd.none
        | NoOp -> state, Cmd.none
        | FacesDrawn ->
            { state with
                FacesDrawn = state.FacesDrawn + 1 },
            Cmd.none

        | ReloadMods ->
            match state.Mode with
            | InGame _ ->
                { state with
                    ModLoadErrors = [ Localization.resolve TranslationKey.SettingsModsFrozen [] ] },
                Cmd.none
            | _ ->
                match
                    ModPackageFile.loadInstalledPackages
                        ModPaths.builtinsDir
                        ModPaths.modsDir
                        state.Settings.Data.ActiveMods
                        state.Settings.Data.ModOrder
                with
                | Ok resolved ->
                    { state with
                        ResolvedData = Some resolved
                        ModLoadErrors = [] },
                    Cmd.none
                | Error error ->
                    { state with
                        ModLoadErrors = error.Diagnostics |> List.map (fun d -> $"{d.Code}: {d.Message}") },
                    Cmd.none

        | UpdateMsg updateMsg ->
            match updateMsg with
            | CheckForUpdates silent ->
                let nextState =
                    if silent then
                        state
                    else
                        { state with Update = CheckingUpdate }

                let current = AppUpdater.currentVersion ()
                let runtime = AppUpdater.currentRuntimeId ()

                let cmd =
                    Cmd.OfTask.either
                        (fun () ->
                            AppUpdater.checkForUpdateAsync current runtime System.Threading.CancellationToken.None)
                        ()
                        (fun result -> UpdateMsg(CheckCompleted(silent, result)))
                        (fun ex -> UpdateMsg(CheckCompleted(silent, Error ex.Message)))

                nextState, cmd

            | CheckCompleted(silent, Ok(AppUpdater.AlreadyUpToDate _)) ->
                { state with
                    Update = if silent then UpdateIdle else UpToDate },
                Cmd.none

            | CheckCompleted(_, Ok(AppUpdater.UpdateFound release)) ->
                { state with
                    Update = UpdateAvailable release },
                Cmd.none

            | CheckCompleted(silent, Error err) ->
                { state with
                    Update = if silent then UpdateIdle else UpdateFailed err },
                Cmd.none

            | StartDownload release ->
                let cmd =
                    Cmd.OfTask.either
                        (fun () -> AppUpdater.downloadAndStageAsync release System.Threading.CancellationToken.None)
                        ()
                        (fun result -> UpdateMsg(DownloadFinished(release, result)))
                        (fun ex -> UpdateMsg(DownloadFinished(release, Error ex.Message)))

                { state with
                    Update = DownloadingUpdate release },
                cmd

            | DownloadFinished(release, Ok stagedDir) ->
                { state with
                    Update = UpdateReadyToInstall(release, stagedDir) },
                Cmd.none

            | DownloadFinished(_, Error err) -> { state with Update = UpdateFailed err }, Cmd.none

            | ApplyAndRestart stagedDir ->
                match state.SaveStatus with
                | Saving _ ->
                    { state with
                        Update = UpdateFailed "Wait for the current save to finish before restarting." },
                    Cmd.none
                | _ ->
                    match AppUpdater.applyAndRestart stagedDir AppContext.BaseDirectory with
                    | Ok() ->
                        Environment.Exit 0
                        state, Cmd.none
                    | Error err -> { state with Update = UpdateFailed err }, Cmd.none

            | OpenReleaseUrl url ->
                match AppUpdater.openReleasePage url with
                | Ok() -> state, Cmd.none
                | Error err -> { state with Update = UpdateFailed err }, Cmd.none
