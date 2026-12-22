namespace FootballEngine

open FootballEngine
open FootballEngine.Data
open FootballEngine.Domain
open AppTypes
open FootballEngine.Settings
open FootballEngine.World
open FootballEngine.World.WorldRunner
open FootballEngine.Routing
open FootballEngine.LiveMatch
open Fenix.Icons

module SimHelpers =
    let leagueOf (gs: GameState) (clubId: ClubId) : CompetitionId option =
        gs.Competitions
        |> Map.tryFindKey (fun _ comp ->
            match comp.Type with
            | NationalLeague _ -> List.contains clubId comp.ClubIds
            | _ -> false)

    let primaryLeagueId (gs: GameState) =
        gs.Competitions
        |> Map.tryFindKey (fun _ comp ->
            match comp.Type, comp.Country with
            | NationalLeague(LeagueLevel 0, _), Some c when c = gs.PrimaryCountry -> true
            | _ -> false)
        |> Option.defaultWith (fun () ->
            gs.Competitions
            |> Map.tryFindKey (fun _ comp ->
                match comp.Type with
                | NationalLeague _ -> true
                | _ -> false)
            |> Option.defaultValue (CompetitionId 1))

    let private saveCmdInSlot
        (slot: string)
        (gs: GameState)
        (clock: WorldClock)
        (saveSettings: SaveSettings)
        : Fenix.Elmish.Cmd<AppMsgs.Msg> =
        let save = Db.prepareSaveInSlot slot gs clock saveSettings false

        Fenix.Elmish.Cmd.OfTask.either save () (fun () -> AppMsgs.NoOp) (fun ex ->
            AppMsgs.NotificationMsg(
                AppMsgs.PushNotification
                    { Id = 0
                      Icon = IconKind.AlertCircle
                      Title = Localization.resolve TranslationKey.SaveFailedTitle []
                      Body = ex.Message
                      IsRead = false }
            ))

    let saveCmdForState
        (state: AppTypes.State)
        (gs: GameState)
        (clock: WorldClock)
        (saveSettings: SaveSettings)
        : Fenix.Elmish.Cmd<AppMsgs.Msg> =
        let slot = state.ActiveSlot |> Option.defaultValue Db.DefaultSlot
        saveCmdInSlot slot gs clock saveSettings

    let saveCmdWithRequest
        (state: AppTypes.State)
        (requestId: uint64)
        (gs: GameState)
        (clock: WorldClock)
        (saveSettings: SaveSettings)
        : Fenix.Elmish.Cmd<AppMsgs.Msg> =
        let slot = state.ActiveSlot |> Option.defaultValue Db.DefaultSlot
        let save = Db.prepareSaveInSlot slot gs clock saveSettings false

        Fenix.Elmish.Cmd.OfTask.either
            save
            ()
            (fun () -> AppMsgs.PersistenceMsg(AppMsgs.SaveCompleted(requestId, slot, clock.Revision, Ok())))
            (fun ex -> AppMsgs.PersistenceMsg(AppMsgs.SaveCompleted(requestId, slot, clock.Revision, Error ex.Message)))

    let replaceSaveCmdWithRequest
        (state: AppTypes.State)
        (requestId: uint64)
        (gs: GameState)
        (clock: WorldClock)
        (saveSettings: SaveSettings)
        : Fenix.Elmish.Cmd<AppMsgs.Msg> =
        let slot = state.ActiveSlot |> Option.defaultValue Db.DefaultSlot
        let save = Db.prepareSaveInSlot slot gs clock saveSettings true

        Fenix.Elmish.Cmd.OfTask.either
            save
            ()
            (fun () -> AppMsgs.PersistenceMsg(AppMsgs.SaveCompleted(requestId, slot, clock.Revision, Ok())))
            (fun ex -> AppMsgs.PersistenceMsg(AppMsgs.SaveCompleted(requestId, slot, clock.Revision, Error ex.Message)))
