namespace FootballEngine

open FootballEngine

open System
open System.Threading.Tasks
open Fenix.Elmish
open FootballEngine.Domain
open FootballEngine.Data
open AppTypes
open AppMsgs
open FootballEngine.Routing
open FootballEngine.Settings
open FootballEngine.Generation.WorldGen
open FootballEngine.World

module UpdateSetup =

    let private materializedCountries (state: State) : FootballEngine.Domain.CountryData list =
        match state.ResolvedData with
        | None -> []
        | Some resolved ->
            match ResolvedWorldData.materialize resolved with
            | Ok world -> world.Countries
            | Error _ -> []

    let private selectedCountryData (state: State) : FootballEngine.Domain.CountryData option =
        state.Setup.SelectedCountry
        |> Option.bind (fun code ->
            materializedCountries state
            |> List.tryFind (fun country -> country.Country.Code = code))

    let private setupError (message: string) (state: State) =
        { state with
            ModLoadErrors = [ message ]
            IsProcessing = false },
        Cmd.none

    let private generatedClubId
        (gameState: GameState)
        (countryCode: CountryCode)
        (leagueLevel: int)
        (clubName: string)
        : ClubId option =
        gameState.Competitions
        |> Map.toSeq
        |> Seq.tryPick (fun (_, competition) ->
            match competition.Type, competition.Country with
            | NationalLeague(LeagueLevel level, _), Some code when code = countryCode && level = leagueLevel ->
                competition.ClubIds
                |> List.tryFind (fun clubId ->
                    gameState.Clubs
                    |> Map.tryFind clubId
                    |> Option.exists (fun club -> club.Name = clubName))
            | _ -> None)

    /// Generates the world and seats the manager. It takes up to a second or two with many countries, so it runs off
    /// the interface thread and reports in words the player can act on.
    let private createCareer
        (setup: SetupState)
        (resolved: ResolvedDataSet)
        (countryCode: CountryCode)
        (leagueLevel: int)
        (clubName: string)
        (managerName: string)
        : Result<CareerStart, string> =
        match
            generateNewGame
                resolved
                (ExecutionRandomness.newSeed ())
                (DateTime(2026, 7, 1))
                countryCode
                managerName
                setup.SecondaryCountries
        with
        | Error error ->
            error.Diagnostics
            |> List.map (fun diagnostic -> $"{diagnostic.Code}: {diagnostic.Message}")
            |> String.concat "\n"
            |> Error
        | Ok generated ->
            match generatedClubId generated countryCode leagueLevel clubName with
            | None -> Error(Localization.resolve TranslationKey.SetupErrorClubMissing [])
            | Some clubId ->
                match ManagerCommands.startCareer clubId setup.ManagementStyle generated with
                | Error _ -> Error(Localization.resolve TranslationKey.SetupErrorManager [])
                | Ok game ->
                    Ok
                        { Game = game
                          Slot = Db.nextFreeSlot ()
                          Data = resolved
                          Difficulty = setup.Difficulty }

    let private startCareer (state: State) : State * Cmd<Msg> =
        let managerName = state.Setup.ManagerName.Trim()

        let refuse key =
            setupError (Localization.resolve key []) state

        match
            state.Setup.SelectedCountry,
            state.Setup.SelectedLeagueLevel,
            state.Setup.SelectedClubName,
            state.ResolvedData
        with
        | None, _, _, _ -> refuse TranslationKey.SetupErrorCountry
        | _, None, _, _ -> refuse TranslationKey.SetupErrorLeague
        | _, _, None, _ -> refuse TranslationKey.SetupErrorClub
        | _, _, _, None -> refuse TranslationKey.SetupErrorData
        | _ when managerName.Length < 2 -> refuse TranslationKey.SetupErrorName
        | Some countryCode, Some leagueLevel, Some clubName, Some resolved ->
            let setup = state.Setup

            { state with
                IsProcessing = true
                ModLoadErrors = [] },
            Cmd.OfTask.either
                (fun () -> Task.Run(fun () -> createCareer setup resolved countryCode leagueLevel clubName managerName))
                ()
                (SetupMsg << CareerCreated)
                (fun ex -> SetupMsg(CareerCreated(Error ex.Message)))

    let private openCareer (start: CareerStart) (state: State) : State * Cmd<Msg> =
        let saveSettings: SaveSettings = { Difficulty = start.Difficulty }
        let clock = WorldClockOps.init ()
        let requestId = state.PersistenceRequestId + 1UL

        let nextState =
            { state with
                Mode = InGame(start.Game, managerEmployment start.Game)
                Navigation =
                    { Current = Route.Home
                      Back = []
                      Forward = [] }
                IsProcessing = false
                WorldClock = clock
                ResolvedData = Some start.Data
                SaveSettings = saveSettings
                ActiveSlot = Some start.Slot
                PersistenceRequestId = requestId
                SaveStatus = Saving requestId
                Setup =
                    { state.Setup with
                        Step = MainMenu
                        LoadState = LoadClosed }
                ModLoadErrors = [] }

        nextState, SimHelpers.replaceSaveCmdWithRequest nextState requestId start.Game clock saveSettings

    let handle (msg: SetupMsg) (state: State) : State * Cmd<Msg> =
        match msg with
        | GoToStep step ->
            { state with
                Setup = { state.Setup with Step = step }
                ModLoadErrors = [] },
            Cmd.none

        | SearchCountries query ->
            { state with
                Setup =
                    { state.Setup with
                        CountrySearch = query } },
            Cmd.none

        | ToggleConfederation confederation ->
            let expanded =
                if List.contains confederation state.Setup.ExpandedConfederations then
                    state.Setup.ExpandedConfederations |> List.filter ((<>) confederation)
                else
                    confederation :: state.Setup.ExpandedConfederations

            { state with
                Setup =
                    { state.Setup with
                        ExpandedConfederations = expanded } },
            Cmd.none

        | SelectPrimaryCountry code ->
            let defaultLeague =
                materializedCountries state
                |> List.tryFind (fun country -> country.Country.Code = code)
                |> Option.bind (fun country ->
                    country.Clubs
                    |> List.filter (fun club -> club.LeagueLevel = 0)
                    |> List.tryHead
                    |> Option.map (fun _ -> 0))

            let confederation =
                materializedCountries state
                |> List.tryFind (fun country -> country.Country.Code = code)
                |> Option.map (fun country -> DomainEncoders.confederationToString country.Country.Confederation)

            let expanded =
                confederation
                |> Option.map (fun name ->
                    if List.contains name state.Setup.ExpandedConfederations then
                        state.Setup.ExpandedConfederations
                    else
                        name :: state.Setup.ExpandedConfederations)
                |> Option.defaultValue state.Setup.ExpandedConfederations

            { state with
                Setup =
                    { state.Setup with
                        SelectedCountry = Some code
                        SelectedLeagueLevel = defaultLeague
                        SelectedClubName = None
                        ExpandedConfederations = expanded
                        SecondaryCountries = state.Setup.SecondaryCountries |> List.filter ((<>) code) } },
            Cmd.none

        | SelectLeague level ->
            match selectedCountryData state with
            | Some country ->
                if country.Clubs |> List.exists (fun club -> club.LeagueLevel = level) then
                    { state with
                        Setup =
                            { state.Setup with
                                SelectedLeagueLevel = Some level
                                SelectedClubName = None } },
                    Cmd.none
                else
                    state, Cmd.none
            | None -> state, Cmd.none

        | ToggleSecondaryCountry code ->
            if state.Setup.SelectedCountry = Some code then
                state, Cmd.none
            else
                let updated =
                    if List.contains code state.Setup.SecondaryCountries then
                        state.Setup.SecondaryCountries |> List.filter ((<>) code)
                    else
                        code :: state.Setup.SecondaryCountries

                { state with
                    Setup =
                        { state.Setup with
                            SecondaryCountries = updated } },
                Cmd.none

        | UpdateManagerName name ->
            { state with
                Setup = { state.Setup with ManagerName = name } },
            Cmd.none

        | SelectManagementStyle style ->
            { state with
                Setup =
                    { state.Setup with
                        ManagementStyle = Some style } },
            Cmd.none

        | SelectClub clubName ->
            { state with
                Setup =
                    { state.Setup with
                        SelectedClubName = Some clubName } },
            Cmd.none

        | SelectDifficulty difficulty ->
            { state with
                Setup =
                    { state.Setup with
                        Difficulty = difficulty } },
            Cmd.none

        | OpenLoadGame -> state, Cmd.none

        | CloseLoadGame ->
            { state with
                Setup =
                    { state.Setup with
                        Step = MainMenu
                        LoadState = LoadClosed } },
            Cmd.none

        | CancelSetup ->
            { state with
                Mode = NoSave
                Navigation =
                    { Current = Route.Setup
                      Back = []
                      Forward = [] }
                IsProcessing = false
                Setup = initSetupState
                ActiveSlot = None
                SaveStatus = SaveIdle
                ModLoadErrors = [] },
            Cmd.none

        | StartNewGame when state.IsProcessing -> state, Cmd.none
        | StartNewGame -> startCareer state
        // A career that arrives after the player cancelled is dropped; nothing of it was saved.
        | CareerCreated _ when not state.IsProcessing -> state, Cmd.none
        | CareerCreated(Ok start) -> openCareer start state
        | CareerCreated(Error message) -> setupError message state
