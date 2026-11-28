namespace FootballEngine

open FootballEngine

open System.Threading.Tasks
open Elmish
open FootballEngine.Domain
open FootballEngine.Domain.TransferNegotiation
open FootballEngine.Icons
open FootballEngine.Routing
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

    let private scoutingStaff (gs: GameState) : FootballEngine.Domain.Staff list =
        GameState.getStaff gs.UserClubId gs
        |> List.filter (fun s ->
            match s.Role with
            | Scout
            | RecruitmentAnalyst -> true
            | _ -> false)
        |> List.sortByDescending (fun s -> s.Knowledge.JudgingPlayerAbility)

    let private nextScoutingId (market: MarketState) =
        market.Assignments
        |> Map.toList
        |> List.choose (fun (ScoutingAssignmentId id, _) -> Some id)
        |> List.fold (fun acc id -> max acc id) 0
        |> fun id -> ScoutingAssignmentId(id + 1)

    let private scoutingError (message: string) (state: State) =
        state
        |> pushNotification NotificationIcons.error (tr "Encargo no creado" "Assignment not created") message,
        Cmd.none

    let private createScoutingAssignment (state: State) (gs: GameState) =
        let t = state.Transfer

        match
            t.ScoutingPlayerId,
            t.ScoutingScoutId,
            System.Decimal.TryParse t.ScoutingCostText,
            System.Int32.TryParse t.ScoutingDaysText
        with
        | Some playerId, Some scoutId, (true, cost), (true, days) when cost >= 0m && days > 0 ->
            match gs.Players |> Map.tryFind playerId, gs.Staff |> Map.tryFind scoutId with
            | Some _, Some scout when
                List.exists (fun (s: FootballEngine.Domain.Staff) -> s.Id = scout.Id) (scoutingStaff gs)
                ->
                let assignment =
                    ScoutingAssignment.assign
                        (nextScoutingId gs.Market)
                        (PlayerTarget playerId)
                        scoutId
                        (Money.ofDecimal cost)
                        gs.CurrentDate
                        (gs.CurrentDate.AddDays(float days))

                match TransferMarket.assignScouting assignment gs.UserClubId gs.Market with
                | Error error -> scoutingError (string error) state
                | Ok market ->
                    let market =
                        { market with
                            Events =
                                ScoutAssigned(assignment.Id, $"player:{PlayerId.value playerId}")
                                :: market.Events }

                    let newGs = { gs with Market = market }

                    match TransferMarket.chargeScouting gs.UserClubId assignment newGs with
                    | Error error -> scoutingError (string error) state
                    | Ok newGs ->
                        let next =
                            { state with
                                Mode = InGame(newGs, managerEmployment newGs)
                                Transfer =
                                    { t with
                                        ScoutingPlayerId = None
                                        ScoutingScoutId = None
                                        ScoutingCostText = ""
                                        ScoutingDaysText = "" } }

                        next
                        |> pushNotification
                            ClubIcon.scouting
                            (tr "Encargo creado" "Assignment created")
                            (tr
                                "El encargo quedó confirmado en el mercado."
                                "The assignment is confirmed in the market."),
                        SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings
            | _ ->
                scoutingError
                    (tr "El jugador o el scout ya no están disponibles." "The player or scout is no longer available.")
                    state
        | _ ->
            scoutingError
                (tr
                    "Seleccioná jugador, scout, costo válido y plazo mayor a cero."
                    "Pick a player, a scout, a valid cost and a deadline above zero.")
                state

    let private buildClubNameCache (gs: GameState) : Map<PlayerId, string> =
        gs.Players
        |> Map.toSeq
        |> Seq.choose (fun (_, p) ->
            Player.clubOf p
            |> Option.bind (fun clubId -> gs.Clubs |> Map.tryFind clubId |> Option.map (fun c -> p.Id, c.Name)))
        |> Map.ofSeq

    let private isPositionInFilter (filter: TransferFilter) (pos: Position) =
        match filter, pos with
        | AllPositions, _ -> true
        | Goalkeepers, GK -> true
        | Defenders, (DC | DL | DR | WBR | WBL) -> true
        | Midfielders, (DM | MC | ML | MR | AMC | AMR | AML) -> true
        | Attackers, ST -> true
        | _ -> false

    let private matchesFilter (filter: TransferFilter) (p: Player) = isPositionInFilter filter p.Position

    let private applySort (sortBy: SortField) (asc: bool) (players: Player list) =
        match sortBy, asc with
        | ByName, true -> players |> List.sortBy _.Name
        | ByName, false -> players |> List.sortByDescending _.Name
        | ByCA, true -> players |> List.sortBy _.CurrentSkill
        | ByCA, false -> players |> List.sortByDescending _.CurrentSkill
        | ByValue, true -> players |> List.sortBy (fun p -> Player.playerValue p.CurrentSkill)
        | ByValue, false -> players |> List.sortByDescending (fun p -> Player.playerValue p.CurrentSkill)
        | ByAge, true -> players |> List.sortByDescending _.Birthday
        | ByAge, false -> players |> List.sortBy _.Birthday
        | ByPosition, true -> players |> List.sortBy _.Position
        | ByPosition, false -> players |> List.sortByDescending _.Position

    let private applyFilters (t: TransferState) =
        let query = t.SearchQuery.Trim().ToLowerInvariant()

        t.CachedPlayers
        |> List.filter (fun p ->
            matchesFilter t.PositionFilter p
            && (query = "" || p.Name.ToLowerInvariant().Contains(query)))
        |> applySort t.SortBy t.SortAsc

    let private withFilteredPlayers (t: TransferState) =
        { t with
            FilteredPlayers = applyFilters t
            Page = 0 }

    let private buildCacheAsync (gs: GameState) =
        Task.Run(fun () ->
            let clubNameCache = buildClubNameCache gs

            let players =
                gs.Players
                |> Map.toList
                |> List.map snd
                |> List.filter (fun p -> Player.clubOf p |> Option.forall (fun clubId -> clubId <> gs.UserClubId))

            players, clubNameCache)

    let private recordTransfer (p: Player) (buyer: Club) (seller: Club) (fee: Money) (season: int) (t: TransferState) =
        { t with
            TransferHistory =
                { PlayerId = p.Id
                  PlayerName = p.Name
                  FromClubName = seller.Name
                  ToClubName = buyer.Name
                  Fee = fee
                  Season = season }
                :: t.TransferHistory }

    let private completeTransferAndSave
        (p: Player)
        (buyer: Club)
        (seller: Club)
        (fee: Money)
        (_negId: int)
        (gs: GameState)
        (state: State)
        : State * Cmd<Msg> =
        let t = state.Transfer

        let updatedTransfer =
            { t with
                ActiveNegotiationId = None
                PendingOffer = None
                CachedPlayers = t.CachedPlayers |> List.filter (fun x -> x.Id <> p.Id)
                FilteredPlayers = t.FilteredPlayers |> List.filter (fun x -> x.Id <> p.Id) }
            |> recordTransfer p buyer seller fee gs.Season

        { state with
            Mode = InGame(gs, managerEmployment gs)
            Transfer = updatedTransfer }
        |> pushNotification
            NotificationIcons.win
            (tr "Fichaje cerrado" "Transfer complete")
            (tr
                $"{p.Name} firmó con {buyer.Name} por {Formatters.money fee}."
                $"{p.Name} signed for {buyer.Name} for {Formatters.money fee}."),
        SimHelpers.saveCmdForState state gs state.WorldClock state.SaveSettings

    let private market = WorldEngineConfig.defaultWorldEngine.Market
    let private people = WorldEngineConfig.defaultWorldEngine.People

    /// Applies a market command; the rules live in `Transfers`, so a screen only decides what to tell the user.
    let private run (command: TransferCommand) (gs: GameState) : Result<GameState, TransferError> =
        Transfers.handle market people gs command

    let private commit (newGs: GameState) (state: State) : State =
        { state with
            Mode = InGame(newGs, managerEmployment newGs) }

    let private save (newGs: GameState) (state: State) : Cmd<Msg> =
        SimHelpers.saveCmdForState state newGs state.WorldClock state.SaveSettings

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
        | Error _ -> state, Cmd.none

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
                Cmd.OfTask.perform (fun () -> buildCacheAsync gs) () (fun (players, cache) ->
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

        | WatchToggle pid ->
            let updated =
                if List.contains pid t.WatchlistIds then
                    t.WatchlistIds |> List.filter ((<>) pid)
                else
                    pid :: t.WatchlistIds

            { state with
                State.Transfer.WatchlistIds = updated },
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
                    | Error WindowClosed ->
                        state
                        |> pushNotification
                            NotificationIcons.error
                            (tr "Mercado cerrado" "Market closed")
                            (tr "La ventana de fichajes está cerrada." "The transfer window is closed."),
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
                | Error _ -> state, Cmd.none)

        | SelectScoutingPlayer playerId ->
            { state with
                Transfer = { t with ScoutingPlayerId = playerId } },
            Cmd.none

        | SelectScoutingScout scoutId ->
            { state with
                Transfer = { t with ScoutingScoutId = scoutId } },
            Cmd.none

        | SetScoutingCost value ->
            { state with
                Transfer = { t with ScoutingCostText = value } },
            Cmd.none

        | SetScoutingDays value ->
            { state with
                Transfer = { t with ScoutingDaysText = value } },
            Cmd.none

        | CreateScoutingAssignment -> withGame (createScoutingAssignment state)

        | AcceptIncomingOffer negId -> withGame (answerIncomingOffer true negId state)

        | RejectIncomingOffer negId -> withGame (answerIncomingOffer false negId state)

        | ToggleShortlist playerId ->
            withGame (fun gs ->
                let newGs =
                    { gs with
                        Market = ScoutingSlice.toggleShortlist gs.UserClubId playerId gs.Market }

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
                                          Fee = Player.playerValue p.CurrentSkill
                                          Salary = suggestedSalary p } } },
                    Cmd.none)
