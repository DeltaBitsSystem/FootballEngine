namespace FootballEngine.Views

open FootballEngine
open FootballEngine.Domain
open FootballEngine.Icons
open FootballEngine.Routing
open Fenix.Dsl
open Fenix.Icons

/// One case per sidebar entry. A route lights up the entry `destinationOf` names for it, and nothing else.
module Navigation =

    type Destination =
        | Today
        | Inbox
        | News
        | Career
        | Squad
        | Tactics
        | Training
        | Academy
        | CallUps
        | Fixtures
        | LastMatch
        | Transfers
        | Scouting
        | Finances
        | Board
        | World
        | Settings

    type NavItem =
        { Destination: Destination
          Label: TranslationKey
          Icon: IconKind }

    type NavSection =
        { Title: TranslationKey
          Items: NavItem list }

    let private entry destination label icon =
        { Destination = destination
          Label = label
          Icon = icon }

    /// Sections follow the main loop: prepare, play and read the result, then the market and the club.
    let menuSections: NavSection list =
        [ { Title = TranslationKey.Today
            Items =
              [ entry Today TranslationKey.Today IconName.home
                entry Inbox TranslationKey.Inbox IconName.inbox
                entry News TranslationKey.News IconName.bullhorn
                entry Career TranslationKey.Career IconKind.Tie ] }
          { Title = TranslationKey.Prepare
            Items =
              [ entry Squad TranslationKey.Squad IconName.squad
                entry Tactics TranslationKey.Tactics IconName.tactics
                entry Training TranslationKey.Training PlayerIcon.stamina
                entry Academy TranslationKey.Academy IconKind.School
                entry CallUps TranslationKey.NationalSquad IconName.squad ] }
          { Title = TranslationKey.Play
            Items =
              [ entry Fixtures TranslationKey.Calendar IconName.calendar
                entry LastMatch TranslationKey.LastMatch MatchEvent.goal ] }
          { Title = TranslationKey.Market
            Items =
              [ entry Transfers TranslationKey.Transfers ClubIcon.transfer
                entry Scouting TranslationKey.Scouting ClubIcon.scouting ] }
          { Title = TranslationKey.Club
            Items =
              [ entry Finances TranslationKey.Finances ClubIcon.finances
                entry Board TranslationKey.Board IconKind.Briefcase
                entry World TranslationKey.NewsFilterWorld IconKind.World ] } ]

    /// Settings sits apart at the foot of the sidebar: it configures the game, it is not a place in the club.
    let settingsItem: NavItem = entry Settings TranslationKey.Settings IconName.settings

    /// The keys of the actions a manager repeats all day. Each uses Ctrl or Alt, so none is lost while writing.
    module Shortcuts =
        let next = KeyChord.ctrl Fenix.Platform.Enter
        let save = KeyChord.ctrl Fenix.Platform.KeyS
        let commandPalette = KeyChord.ctrl Fenix.Platform.KeyK
        let search = KeyChord.ctrl Fenix.Platform.KeyF
        let toggleSidebar = KeyChord.ctrl Fenix.Platform.KeyB

        let shortcutsHelp =
            { KeyChord.plain Fenix.Platform.Slash with
                Shift = true }

        let escape = KeyChord.plain Fenix.Platform.Escape
        let back = KeyChord.alt Fenix.Platform.ArrowLeft
        let forward = KeyChord.alt Fenix.Platform.ArrowRight

        /// List & tab navigation keys (plain keys automatically yield when a text field is focused).
        let listDown = KeyChord.plain Fenix.Platform.KeyJ
        let listUp = KeyChord.plain Fenix.Platform.KeyK
        let listArrowDown = KeyChord.plain Fenix.Platform.ArrowDown
        let listArrowUp = KeyChord.plain Fenix.Platform.ArrowUp
        let prevTab = KeyChord.plain Fenix.Platform.LeftBracket
        let nextTab = KeyChord.plain Fenix.Platform.RightBracket

        /// Only the match takes a plain key: nothing is written there, and pausing cannot wait for two.
        let pauseMatch = KeyChord.plain Fenix.Platform.Space

        let pages =
            [ Today, Fenix.Platform.Digit1
              Inbox, Fenix.Platform.Digit2
              Squad, Fenix.Platform.Digit3
              Tactics, Fenix.Platform.Digit4
              Training, Fenix.Platform.Digit5
              Fixtures, Fenix.Platform.Digit6
              Transfers, Fenix.Platform.Digit7
              Scouting, Fenix.Platform.Digit8
              Finances, Fenix.Platform.Digit9 ]
            |> List.map (fun (page, key) -> page, KeyChord.alt key)

        let ofPage page =
            pages |> List.tryFind (fst >> (=) page) |> Option.map snd

    /// Every route is listed, with no wildcard, so a new route does not compile until it names its entry.
    let destinationOf (route: Route) : Destination option =
        match route with
        | Route.Home -> Some Today
        | Route.Inbox _ -> Some Inbox
        | Route.News -> Some News
        | Route.Career -> Some Career
        | Route.Squad _ -> Some Squad
        | Route.Tactics _ -> Some Tactics
        | Route.Training _ -> Some Training
        | Route.Academy -> Some Academy
        | Route.NationalSquad -> Some CallUps
        | Route.Calendar -> Some Fixtures
        | Route.Match(_, MatchPhase.Postmatch) -> Some LastMatch
        | Route.Match _ -> Some Fixtures
        | Route.Transfers _ -> Some Transfers
        | Route.Scouting _ -> Some Scouting
        | Route.Finances _ -> Some Finances
        | Route.Board -> Some Board
        | Route.World
        | Route.Country _
        | Route.Competition _
        | Route.Player _
        | Route.Club _
        | Route.Staff _ -> Some World
        | Route.Settings -> Some Settings
        | Route.Loading
        | Route.Setup
        | Route.ModEditor -> None

    /// Where an entry leads, when it leads anywhere: the last match is hidden until one is played, and a national team has
    /// no players, academy, market or accounts of its own, but a list of players to call.
    let target (gs: GameState) (destination: Destination) : Route option =
        let national = (NationalSquad.managed gs).IsSome

        match destination with
        | Squad
        | Training
        | Academy
        | Transfers
        | Scouting
        | Finances when national -> None
        | CallUps -> if national then Some Route.NationalSquad else None
        | Today -> Some Route.Home
        | Inbox -> Some(Route.Inbox(InboxRoute None))
        | News -> Some Route.News
        | Career -> Some Route.Career
        | Squad -> Some(Route.Squad SquadRoute.All)
        | Tactics -> Some(Route.Tactics TacticsRoute.Overview)
        | Training -> Some(Route.Training TrainingRoute.Overview)
        | Academy -> Some Route.Academy
        | Fixtures -> Some Route.Calendar
        | LastMatch ->
            CareerFlow.lastResult gs
            |> Option.map (fun (id, _) -> Route.Match(id, MatchPhase.Postmatch))
        | Transfers -> Some(Route.Transfers TransferRoute.Market)
        | Scouting -> Some(Route.Scouting ScoutingRoute.Overview)
        | Finances -> Some(Route.Finances FinanceRoute.Overview)
        | Board -> Some Route.Board
        | World -> Some Route.World
        | Settings -> Some Route.Settings

    let menuItems = (menuSections |> List.collect _.Items) @ [ settingsItem ]
