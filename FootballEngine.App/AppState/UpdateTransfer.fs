namespace FootballEngine

open FootballEngine

open System.Threading.Tasks
open Fenix.Elmish
open FootballEngine.Domain
open FootballEngine.Domain.TransferNegotiation
open FootballEngine.Icons
open FootballEngine.Routing
open FootballEngine.World
open FootballEngine.World.Supervisors
open AppTypes
open AppMsgs

module UpdateTransfer =

    let private tr (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private pushNotification = AppTypes.pushNotification

    let private pushRoute (route: Route) (state: State) =
        if state.Navigation.Current = route then
            state
        else
            { state with
                Navigation =
                    { Current = route
                      Back = state.Navigation.Current :: state.Navigation.Back
                      Forward = [] } }

    let private routeForTab tab =
        match tab with
        | MarketSearch -> Route.Transfers TransferRoute.Market
        | MyWatchlist -> Route.Transfers TransferRoute.Watchlist
        | IncomingOffers -> Route.Transfers TransferRoute.IncomingOffers
        | OutgoingOffers -> Route.Transfers TransferRoute.Negotiations
        | TransferHistory -> Route.Transfers TransferRoute.History

    let private scoutingError (message: string) (state: State) =
        state
        |> pushNotification NotificationIcons.error (tr "Encargo no creado" "Assignment not created") message,
        Cmd.none

    let private manage (command: ManagerCommand) (gs: GameState) : Result<GameState, ManagerError> =
        ManagerCommands.handle WorldEngineConfig.defaults gs command

    let private unavailableScouting () =
        tr "El jugador o el scout ya no están disponibles." "The player or scout is no longer available."

    let private invalidScoutingTerms () =
        tr "Elegí un jugador y un ojeador." "Pick a player and a scout."

    let private createScoutingAssignment (state: State) (gs: GameState) =
        let t = state.Transfer

        match t.ScoutingPlayerId, t.ScoutingScoutId with
        | Some playerId, Some scoutId ->
            match manage (AssignScouting(playerId, scoutId, t.ScoutingDays)) gs with
            | Error(ScoutingRefused _) ->
                scoutingError
                    (tr "La caja del club no alcanza para el encargo." "The club cannot cover the assignment.")
                    state
            | Error ScoutBusy ->
                scoutingError
                    (tr "Ese ojeador ya está siguiendo a otro jugador." "That scout is already watching another player.")
                    state
            | Error InvalidScoutingTerms -> scoutingError (invalidScoutingTerms ()) state
            | Error _ -> scoutingError (unavailableScouting ()) state
            | Ok newGs ->
                let scoutName =
                    gs.Staff |> Map.tryFind scoutId |> Option.map _.Name |> Option.defaultValue ""

                let playerName =
                    gs.Players
                    |> Map.tryFind playerId
                    |> Option.map _.Name
                    |> Option.defaultValue ""

                { state with
                    Mode = InGame(newGs, managerEmployment newGs)
                    Transfer =
                        { t with
                            ScoutingPlayerId = None
                            ScoutingScoutId = None } }
                |> pushNotification
                    ClubIcon.scouting
                    (tr "Encargo creado" "Assignment created")
                    (tr
                        $"{scoutName} sigue a {playerName} durante {t.ScoutingDays} días."
                        $"{scoutName} watches {playerName} for {t.ScoutingDays} days."),
                SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings
        | _ -> scoutingError (invalidScoutingTerms ()) state

    let private buildClubNameCache (gs: GameState) : Map<PlayerId, string> =
        gs.Players
        |> Map.toSeq
        |> Seq.choose (fun (_, p) ->
            Player.clubOf p
            |> Option.bind (fun clubId -> gs.Clubs |> Map.tryFind clubId |> Option.map (fun c -> p.Id, c.Name)))
        |> Map.ofSeq

    let private isInFilter (filter: TransferFilter) (p: Player) =
        match filter, p.Position with
        | AllPositions, _ -> true
        | Goalkeepers, GK -> true
        | Defenders, (DC | DL | DR | WBR | WBL) -> true
        | Midfielders, (DM | MC | ML | MR | AMC | AMR | AML) -> true
        | Attackers, ST -> true
        | FreeAgents, _ -> p.Affiliation = FreeAgent
        | _ -> false

    // Sorted by what the manager believes, never by the hidden rating: the order of the list would give it away.
    let private applySort (sortBy: SortField) (asc: bool) (players: PlayerSight list) =
        let level (sight: PlayerSight) = PlayerSight.middle sight.Skill

        match sortBy, asc with
        | ByName, true -> players |> List.sortBy _.Player.Name
        | ByName, false -> players |> List.sortByDescending _.Player.Name
        | (ByCA | ByValue), true -> players |> List.sortBy level
        | (ByCA | ByValue), false -> players |> List.sortByDescending level
        | ByAge, true -> players |> List.sortByDescending _.Player.Birthday
        | ByAge, false -> players |> List.sortBy _.Player.Birthday
        | ByPosition, true -> players |> List.sortBy _.Player.Position
        | ByPosition, false -> players |> List.sortByDescending _.Player.Position

    let private applyFilters (t: TransferState) =
        let query = t.SearchQuery.Trim().ToLowerInvariant()

        t.CachedPlayers
        |> List.filter (fun sight ->
            isInFilter t.PositionFilter sight.Player
            && (query = "" || sight.Player.Name.ToLowerInvariant().Contains(query)))
        |> applySort t.SortBy t.SortAsc

    let private withFilteredPlayers (t: TransferState) =
        { t with
            FilteredPlayers = applyFilters t
            Page = 0 }

    /// Every player the user could sign, as he sees them, with the club each one plays for.
    let marketOf (gs: GameState) : PlayerSight list * Map<PlayerId, string> =
        let read = PlayerEye.reader gs

        let players =
            gs.Players.Values
            |> Seq.filter (fun p -> Player.clubOf p |> Option.forall (fun clubId -> clubId <> gs.UserClubId))
            |> Seq.map read
            |> List.ofSeq

        players, buildClubNameCache gs

    /// Applies a market command; the rules live in `Transfers`, so a screen only decides what to tell the user.
    let private run (command: TransferCommand) (gs: GameState) : Result<GameState, TransferError> =
        Transfers.handle WorldEngineConfig.defaults gs command

    let private commit (newGs: GameState) (state: State) : State =
        { state with
            Mode = InGame(newGs, managerEmployment newGs) }

    let private save (newGs: GameState) (state: State) : Cmd<Msg> =
        SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings

    let private refusedOrder (reason: TransferError) (state: State) : State * Cmd<Msg> =
        state
        |> pushNotification
            NotificationIcons.error
            (tr "No se pudo" "It did not go through")
            (MarketText.orderRefusal reason),
        Cmd.none

    /// The user answers a rival's bid for one of their players; the player's own answer follows on a later day.
    let private answerIncomingOffer
        (accept: bool)
        (negId: NegotiationId)
        (state: State)
        (gs: GameState)
        : State * Cmd<Msg> =
        match run (AnswerBid(negId, accept)) gs with
        | Ok newGs ->
            let title, body =
                if accept then
                    (tr "Oferta aceptada" "Offer accepted",
                     tr
                         "El jugador decide ahora si acepta el contrato."
                         "The player now decides whether to accept the terms.")
                else
                    (tr "Oferta rechazada" "Offer rejected",
                     tr "El club rival queda fuera de la negociación." "The rival club is out of the talks.")

            commit newGs state |> pushNotification NotificationIcons.win title body, save newGs state
        | Error reason -> refusedOrder reason state

    let handle (msg: TransferMsg) (state: State) : State * Cmd<Msg> =
        let t = state.Transfer

        let withGame (f: GameState -> State * Cmd<Msg>) =
            match state.Mode with
            | InGame(gs, _) -> f gs
            | _ -> state, Cmd.none

        match msg with
        | Load ->
            withGame (fun gs ->
                { state with
                    State.Transfer.IsLoading = true },
                Cmd.OfTask.perform (fun () -> Task.Run(fun () -> marketOf gs)) () (fun (players, cache) ->
                    TransferMsg(Loaded(players, cache))))

        | Loaded(players, cache) ->
            let updated =
                { t with
                    CachedPlayers = players
                    ClubNameCache = cache
                    IsLoading = false }
                |> withFilteredPlayers

            { state with Transfer = updated }, Cmd.none

        | TabChange tab ->
            let next =
                { state with
                    Transfer = { t with ActiveTab = tab; Page = 0 } }
                |> pushRoute (routeForTab tab)

            next, Cmd.none

        | Search query ->
            let delayed () =
                task {
                    do! Task.Delay 150
                    return query
                }

            { state with
                Transfer = { t with SearchQuery = query } },
            Cmd.OfTask.perform delayed () (fun q -> TransferMsg(ApplySearch q))

        | ApplySearch query ->
            if query <> t.SearchQuery then
                state, Cmd.none
            else
                { state with
                    Transfer =
                        { t with
                            FilteredPlayers = applyFilters t
                            Page = 0 } },
                Cmd.none

        | FilterChange f ->
            { state with
                Transfer = { t with PositionFilter = f } |> withFilteredPlayers },
            Cmd.none

        | SortChange s ->
            let asc = if t.SortBy = s then not t.SortAsc else false

            { state with
                Transfer = { t with SortBy = s; SortAsc = asc } |> withFilteredPlayers },
            Cmd.none

        | PlayerSelect pid ->
            { state with
                State.Transfer.SelectedPlayerId = Some pid }
            |> pushRoute (Route.Transfers(TransferRoute.Player pid)),
            Cmd.none

        | PageChange p -> { state with State.Transfer.Page = p }, Cmd.none

        | TransferMsg.MakeOffer(playerId, fee, salary) ->
            { state with
                Transfer =
                    { t with
                        PendingOffer =
                            Some
                                { PlayerId = playerId
                                  Fee = fee
                                  Salary = salary }
                        ActiveTab = MarketSearch
                        SelectedPlayerId = Some playerId } }
            |> pushRoute (Route.Transfers(TransferRoute.Player playerId)),
            Cmd.none

        | SubmitOffer ->
            withGame (fun gs ->
                match t.PendingOffer with
                | None -> state, Cmd.none
                | Some draft ->
                    match run (TransferCommand.MakeOffer(gs.UserClubId, draft.PlayerId, draft.Fee)) gs with
                    | Ok newGs ->
                        let negId = Transfers.nextNegotiationId gs

                        { commit newGs state with
                            Transfer =
                                { t with
                                    PendingOffer = None
                                    ActiveNegotiationId = Some negId }
                            Navigation =
                                { Current = Route.Transfers(TransferRoute.Negotiation negId)
                                  Back = state.Navigation.Current :: state.Navigation.Back
                                  Forward = [] } },
                        save newGs state
                    | Error reason -> refusedOrder reason state)

        | SignFreeAgent playerId ->
            withGame (fun gs ->
                let name = GameState.playerName gs playerId |> Option.defaultValue ""

                match run (TransferCommand.SignFreeAgent(gs.UserClubId, playerId)) gs with
                | Ok newGs ->
                    let signed = newGs.Players |> Map.tryFind playerId |> Option.bind Player.contractOf

                    // The market lists the players of the other clubs and those without one, and he is neither now.
                    let market =
                        { t with
                            CachedPlayers = t.CachedPlayers |> List.filter (fun s -> s.Player.Id <> playerId)
                            FilteredPlayers = t.FilteredPlayers |> List.filter (fun s -> s.Player.Id <> playerId)
                            SelectedPlayerId = None }

                    { commit newGs state with
                        Transfer = market }
                    |> pushRoute (routeForTab t.ActiveTab)
                    |> pushNotification
                        NotificationIcons.win
                        (Localization.resolve TranslationKey.FreeAgentSignedTitle [ "player", name ])
                        (match signed with
                         | Some contract ->
                             Localization.resolve
                                 TranslationKey.FreeAgentSignedBody
                                 [ "until", string (ContractEnd.year contract.ExpiryYear)
                                   "wage", Formatters.salary contract.Salary ]
                         | None -> ""),
                    save newGs state
                | Error(FreeAgentRefused reason) ->
                    state
                    |> pushNotification
                        NotificationIcons.error
                        name
                        (SituationText.freeAgentRefusal WorldEngineConfig.defaults reason),
                    Cmd.none
                | Error _ -> state, Cmd.none)

        | WithdrawOffer negId ->
            withGame (fun gs ->
                match run (Withdraw negId) gs with
                | Ok newGs ->
                    { commit newGs state with
                        Transfer = { t with ActiveNegotiationId = None } },
                    save newGs state
                | Error _ -> state, Cmd.none)

        | ClearNegotiation negotiationId ->
            withGame (fun gs ->
                match run (Clear negotiationId) gs with
                | Ok newGs ->
                    { commit newGs state with
                        Transfer = { t with ActiveNegotiationId = None } },
                    save newGs state
                | Error _ ->
                    { state with
                        Transfer = { t with ActiveNegotiationId = None } },
                    Cmd.none)

        | CounterOffer(negId, newFee, newSalary) ->
            withGame (fun gs ->
                match run (Revise(negId, newFee, newSalary)) gs with
                | Ok newGs -> commit newGs state, save newGs state
                | Error reason -> refusedOrder reason state)

        | KeepOurPlayer negId ->
            withGame (fun gs ->
                match manage (KeepPlayer negId) gs with
                | Ok newGs ->
                    let name =
                        gs.PendingNegotiations
                        |> Map.tryFind negId
                        |> Option.bind (fun n -> GameState.playerName gs n.PlayerId)
                        |> Option.defaultValue ""

                    commit newGs state
                    |> pushNotification
                        NotificationIcons.win
                        (tr $"{name} se queda" $"{name} stays")
                        (tr "Firmó el contrato nuevo." "He has signed the new terms."),
                    save newGs state
                | Error(KeepRefused reason) ->
                    state
                    |> pushNotification
                        NotificationIcons.error
                        (tr "No firmó" "He did not sign")
                        (SituationText.renewalRefusal reason),
                    Cmd.none
                | Error _ -> state, Cmd.none)

        | WaitForNews when state.IsProcessing -> state, Cmd.none

        | WaitForNews ->
            withGame (fun gs ->
                let balance =
                    FootballEngine.Core.Match.CareerBalance.forSave (Some state.SaveSettings)

                let ctx =
                    WorldContext.create balance (WorldAgenda.eventsOn balance.World.Engine gs gs.CurrentDate) gs

                let newGs = TransferSupervisor.playRound ctx gs

                commit newGs state, Cmd.batch [ save newGs state; Cmd.ofMsg (TransferMsg Load) ])

        | SelectScoutingPlayer playerId ->
            { state with
                Transfer = { t with ScoutingPlayerId = playerId } },
            Cmd.none

        | SelectScoutingScout scoutId ->
            { state with
                Transfer = { t with ScoutingScoutId = scoutId } },
            Cmd.none

        | SetScoutingSearch value ->
            { state with
                Transfer = { t with ScoutingSearch = value } },
            Cmd.none

        | SetScoutingDays days ->
            { state with
                Transfer = { t with ScoutingDays = days } },
            Cmd.none

        | ScoutPlayer playerId ->
            withGame (fun gs ->
                let scout =
                    ManagerCommands.scoutingStaff gs
                    |> List.tryFind (fun s -> ManagerCommands.isScoutFree gs s.Id)

                { state with
                    Transfer =
                        { t with
                            ScoutingPlayerId = Some playerId
                            ScoutingScoutId = scout |> Option.map _.Id } }
                |> pushRoute (Route.Scouting ScoutingRoute.Overview),
                Cmd.none)

        | CreateScoutingAssignment -> withGame (createScoutingAssignment state)

        | AcceptIncomingOffer negId -> withGame (answerIncomingOffer true negId state)

        | RejectIncomingOffer negId -> withGame (answerIncomingOffer false negId state)

        | TransferMsg.ToggleShortlist playerId ->
            withGame (fun gs ->
                let newGs =
                    manage (ManagerCommand.ToggleShortlist playerId) gs |> Result.defaultValue gs

                { state with
                    Mode = InGame(newGs, managerEmployment newGs) },
                SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings)

        | OpenScoutingOffer playerId ->
            withGame (fun gs ->
                match gs.Players |> Map.tryFind playerId with
                | None ->
                    scoutingError
                        (tr "El jugador de la shortlist ya no existe." "The shortlisted player no longer exists.")
                        state
                | Some p ->
                    { state with
                        Navigation =
                            { Current = Route.Transfers(TransferRoute.Player playerId)
                              Back = state.Navigation.Current :: state.Navigation.Back
                              Forward = [] }
                        Transfer =
                            { t with
                                ActiveTab = MarketSearch
                                SelectedPlayerId = Some playerId
                                PendingOffer =
                                    Some
                                        { PlayerId = playerId
                                          Fee = PlayerSight.worth (PlayerEye.reader gs p)
                                          Salary = PlayerEye.wage gs.Clubs[gs.UserClubId] (PlayerEye.reader gs p) } } },
                    Cmd.none)
