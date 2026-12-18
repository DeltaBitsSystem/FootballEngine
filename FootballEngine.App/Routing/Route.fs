namespace FootballEngine.Routing

open FootballEngine

open System
open FootballEngine.Domain

type SquadRoute =
    | All
    | ByPosition
    | Detail of PlayerId

type TacticsRoute =
    | Overview
    | Draft
    | Plan of int

type TrainingRoute =
    | Overview
    | Player of PlayerId
    | Group of int

type ScoutingRoute =
    | Overview
    | Assignment of ScoutingAssignmentId
    | Report of ScoutingAssignmentId

type TransferRoute =
    | Market
    | Player of PlayerId
    | Watchlist
    | IncomingOffers
    | Negotiations
    | Negotiation of NegotiationId
    | Offer of NegotiationId
    | History

type FinanceRoute =
    | Overview
    | Operation of string

type SettingsCategory =
    | Appearance
    | MatchView
    | Simulation
    | Career
    | Data
    | Scouting
    | Advanced
    | All

type SettingsRoute =
    | Overview
    | Category of SettingsCategory

type InboxRoute = InboxRoute of MessageId option

type MatchPhase =
    | Prematch
    | Live
    | Replay
    | Postmatch

[<RequireQualifiedAccess>]
type Route =
    | Loading
    | Setup
    | Home
    | Inbox of InboxRoute
    | Squad of SquadRoute
    | Tactics of TacticsRoute
    | Training of TrainingRoute
    | Scouting of ScoutingRoute
    | Transfers of TransferRoute
    | Finances of FinanceRoute
    | Calendar
    | Match of MatchId * MatchPhase
    | Board
    | News
    | Settings of SettingsRoute
    | ModEditor
    | World
    | Country of CountryCode
    | Competition of CompetitionId
    | Player of PlayerId
    | Club of ClubId
    | Staff of StaffId

module Route =
    let defaultRoute = Route.Home

    let requiresEmployment (route: Route) =
        match route with
        // Pages that act on or show the club as "yours"; with no club they would edit someone else's team.
        | Route.Squad _
        | Route.Tactics _
        | Route.Training _
        | Route.Scouting _
        | Route.Transfers _
        | Route.Finances _
        | Route.Board
        | Route.Calendar -> true
        | _ -> false

    let canNavigate (isEmployed: bool) (route: Route) =
        isEmployed || not (requiresEmployment route)

    let private parseInt (value: string) =
        match Int32.TryParse value with
        | true, parsed -> Some parsed
        | _ -> None

    let toPath (route: Route) : string =
        match route with
        | Route.Loading -> "/loading"
        | Route.Setup -> "/setup"
        | Route.Home -> "/"
        | Route.Inbox(InboxRoute None) -> "/inbox"
        | Route.Inbox(InboxRoute(Some id)) -> $"/inbox/%d{MessageId.value id}"
        | Route.Squad SquadRoute.All -> "/squad"
        | Route.Squad SquadRoute.ByPosition -> "/squad/by-position"
        | Route.Squad(SquadRoute.Detail id) -> $"/squad/%d{int id}"
        | Route.Tactics TacticsRoute.Overview -> "/tactics"
        | Route.Tactics TacticsRoute.Draft -> "/tactics/draft"
        | Route.Tactics(TacticsRoute.Plan id) -> $"/tactics/plan/%d{id}"
        | Route.Training TrainingRoute.Overview -> "/training"
        | Route.Training(TrainingRoute.Player id) -> $"/training/player/%d{int id}"
        | Route.Training(TrainingRoute.Group id) -> $"/training/group/%d{id}"
        | Route.Scouting ScoutingRoute.Overview -> "/scouting"
        | Route.Scouting(ScoutingRoute.Assignment(ScoutingAssignmentId id)) -> $"/scouting/assignment/%d{id}"
        | Route.Scouting(ScoutingRoute.Report(ScoutingAssignmentId id)) -> $"/scouting/report/%d{id}"
        | Route.Transfers TransferRoute.Market -> "/transfers"
        | Route.Transfers(TransferRoute.Player id) -> $"/transfers/player/%d{int id}"
        | Route.Transfers TransferRoute.Watchlist -> "/transfers/watchlist"
        | Route.Transfers TransferRoute.IncomingOffers -> "/transfers/incoming"
        | Route.Transfers TransferRoute.Negotiations -> "/transfers/negotiations"
        | Route.Transfers(TransferRoute.Negotiation id) -> $"/transfers/negotiation/%d{NegotiationId.value id}"
        | Route.Transfers(TransferRoute.Offer id) -> $"/transfers/offer/%d{NegotiationId.value id}"
        | Route.Transfers TransferRoute.History -> "/transfers/history"
        | Route.Finances FinanceRoute.Overview -> "/finances"
        | Route.Finances(FinanceRoute.Operation id) -> "/finances/operation/" + Uri.EscapeDataString id
        | Route.Calendar -> "/calendar"
        | Route.Match(id, Prematch) -> $"/match/%d{int id}/prematch"
        | Route.Match(id, Live) -> $"/match/%d{int id}/live"
        | Route.Match(id, Replay) -> $"/match/%d{int id}/replay"
        | Route.Match(id, Postmatch) -> $"/match/%d{int id}/postmatch"
        | Route.Board -> "/board"
        | Route.News -> "/news"
        | Route.Settings SettingsRoute.Overview -> "/settings"
        | Route.Settings(SettingsRoute.Category category) -> $"/settings/%A{category}"
        | Route.ModEditor -> "/mods"
        | Route.World -> "/world"
        | Route.Country code -> "/world/country/" + Uri.EscapeDataString code
        | Route.Competition id -> $"/world/competition/%d{int id}"
        | Route.Player id -> $"/world/player/%d{int id}"
        | Route.Club id -> $"/world/club/%d{int id}"
        | Route.Staff id -> $"/world/staff/%d{int id}"

    let fromPath (path: string) : Route option =
        let segments =
            if String.IsNullOrWhiteSpace path then
                []
            else
                path.Trim().Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries)
                |> Array.toList

        match segments with
        | [] -> Some Route.Home
        | [ "loading" ] -> Some Route.Loading
        | [ "setup" ] -> Some Route.Setup
        | [ "inbox" ] -> Some(Route.Inbox(InboxRoute None))
        | [ "inbox"; id ] -> parseInt id |> Option.map (MessageId >> Some >> InboxRoute >> Route.Inbox)
        | [ "squad" ] -> Some(Route.Squad SquadRoute.All)
        | [ "squad"; "by-position" ] -> Some(Route.Squad SquadRoute.ByPosition)
        | [ "squad"; id ] -> parseInt id |> Option.map (PlayerId >> SquadRoute.Detail >> Route.Squad)
        | [ "tactics" ] -> Some(Route.Tactics TacticsRoute.Overview)
        | [ "tactics"; "draft" ] -> Some(Route.Tactics TacticsRoute.Draft)
        | [ "tactics"; "plan"; id ] -> parseInt id |> Option.map (TacticsRoute.Plan >> Route.Tactics)
        | [ "training" ] -> Some(Route.Training TrainingRoute.Overview)
        | [ "training"; "player"; id ] -> parseInt id |> Option.map (PlayerId >> TrainingRoute.Player >> Route.Training)
        | [ "training"; "group"; id ] -> parseInt id |> Option.map (TrainingRoute.Group >> Route.Training)
        | [ "scouting" ] -> Some(Route.Scouting ScoutingRoute.Overview)
        | [ "scouting"; "assignment"; id ] ->
            parseInt id
            |> Option.map (ScoutingAssignmentId >> ScoutingRoute.Assignment >> Route.Scouting)
        | [ "scouting"; "report"; id ] ->
            parseInt id
            |> Option.map (ScoutingAssignmentId >> ScoutingRoute.Report >> Route.Scouting)
        | [ "transfers" ] -> Some(Route.Transfers TransferRoute.Market)
        | [ "transfers"; "player"; id ] ->
            parseInt id |> Option.map (PlayerId >> TransferRoute.Player >> Route.Transfers)
        | [ "transfers"; "watchlist" ] -> Some(Route.Transfers TransferRoute.Watchlist)
        | [ "transfers"; "incoming" ] -> Some(Route.Transfers TransferRoute.IncomingOffers)
        | [ "transfers"; "negotiations" ] -> Some(Route.Transfers TransferRoute.Negotiations)
        | [ "transfers"; "negotiation"; id ] ->
            parseInt id
            |> Option.map (NegotiationId >> TransferRoute.Negotiation >> Route.Transfers)
        | [ "transfers"; "history" ] -> Some(Route.Transfers TransferRoute.History)
        | [ "transfers"; "offer"; id ] ->
            parseInt id
            |> Option.map (NegotiationId >> TransferRoute.Offer >> Route.Transfers)
        | [ "finances" ] -> Some(Route.Finances FinanceRoute.Overview)
        | [ "finances"; "operation"; id ] -> Some(Route.Finances(FinanceRoute.Operation(Uri.UnescapeDataString id)))
        | [ "calendar" ] -> Some Route.Calendar
        | [ "match"; id ] -> parseInt id |> Option.map (fun value -> Route.Match(MatchId value, Replay))
        | [ "match"; id; phase ] ->
            match parseInt id, phase with
            | Some value, "prematch" -> Some(Route.Match(MatchId value, Prematch))
            | Some value, "live" -> Some(Route.Match(MatchId value, Live))
            | Some value, "replay" -> Some(Route.Match(MatchId value, Replay))
            | Some value, "postmatch" -> Some(Route.Match(MatchId value, Postmatch))
            | _ -> None
        | [ "board" ] -> Some Route.Board
        | [ "news" ] -> Some Route.News
        | [ "settings" ] -> Some(Route.Settings SettingsRoute.Overview)
        | [ "settings"; category ] ->
            let parsed =
                match category with
                | "Appearance" -> Some SettingsCategory.Appearance
                | "MatchView" -> Some SettingsCategory.MatchView
                | "Simulation" -> Some SettingsCategory.Simulation
                | "Career" -> Some SettingsCategory.Career
                | "Data" -> Some SettingsCategory.Data
                | "Scouting" -> Some SettingsCategory.Scouting
                | "Advanced" -> Some SettingsCategory.Advanced
                | "All" -> Some SettingsCategory.All
                | _ -> None

            parsed |> Option.map (SettingsRoute.Category >> Route.Settings)
        | [ "mods" ] -> Some Route.ModEditor
        | [ "world" ] -> Some Route.World
        | [ "world"; "country"; code ] -> Some(Route.Country(Uri.UnescapeDataString code))
        | [ "world"; "competition"; id ] ->
            parseInt id
            |> Option.map (LanguagePrimitives.Int32WithMeasure >> Route.Competition)
        | [ "world"; "player"; id ] -> parseInt id |> Option.map (LanguagePrimitives.Int32WithMeasure >> Route.Player)
        | [ "world"; "club"; id ] -> parseInt id |> Option.map (LanguagePrimitives.Int32WithMeasure >> Route.Club)
        | [ "world"; "staff"; id ] -> parseInt id |> Option.map (LanguagePrimitives.Int32WithMeasure >> Route.Staff)
        | _ -> None
