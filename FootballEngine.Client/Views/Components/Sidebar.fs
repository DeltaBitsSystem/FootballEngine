namespace FootballEngine.Components

open Avalonia.Controls
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Types
open Avalonia.Layout
open Avalonia.Media
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Icons
open FootballEngine.Routing
open Material.Icons

module Navigation =
    /// One case per sidebar entry. A route lights up the entry `destinationOf` names for it, and nothing else.
    type Destination =
        | Today
        | Inbox
        | News
        | Squad
        | Tactics
        | Training
        | Fixtures
        | LastMatch
        | Transfers
        | Scouting
        | Finances
        | Board
        | Settings

    type NavItem =
        { Destination: Destination
          Label: TranslationKey
          Icon: MaterialIconKind }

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
                entry News TranslationKey.News IconName.bullhorn ] }
          { Title = TranslationKey.Prepare
            Items =
              [ entry Squad TranslationKey.Squad IconName.squad
                entry Tactics TranslationKey.Tactics IconName.tactics
                entry Training TranslationKey.Training PlayerIcon.stamina ] }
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
                entry Board TranslationKey.Board IconName.league ] } ]

    /// Settings sits apart at the foot of the sidebar: it configures the game, it is not a place in the club.
    let settingsItem: NavItem = entry Settings TranslationKey.Settings IconName.settings

    /// Every route is listed, with no wildcard, so a new route does not compile until it names its entry.
    let destinationOf (route: Route) : Destination option =
        match route with
        | Route.Home -> Some Today
        | Route.Inbox _ -> Some Inbox
        | Route.News -> Some News
        | Route.Squad _ -> Some Squad
        | Route.Tactics _ -> Some Tactics
        | Route.Training _ -> Some Training
        | Route.Calendar -> Some Fixtures
        | Route.Match(_, MatchPhase.Postmatch) -> Some LastMatch
        | Route.Match _ -> Some Fixtures
        | Route.Transfers _ -> Some Transfers
        | Route.Scouting _ -> Some Scouting
        | Route.Finances _ -> Some Finances
        | Route.Board -> Some Board
        | Route.Settings _ -> Some Settings
        | Route.Loading
        | Route.Setup
        | Route.ModEditor -> None

    /// Where an entry leads. Only the last match depends on the career: it is hidden until one is played.
    let target (gs: GameState) (destination: Destination) : Route option =
        match destination with
        | Today -> Some Route.Home
        | Inbox -> Some(Route.Inbox(InboxRoute None))
        | News -> Some Route.News
        | Squad -> Some(Route.Squad SquadRoute.All)
        | Tactics -> Some(Route.Tactics TacticsRoute.Overview)
        | Training -> Some(Route.Training TrainingRoute.Overview)
        | Fixtures -> Some Route.Calendar
        | LastMatch ->
            CareerFlow.lastResult gs
            |> Option.map (fun (id, _) -> Route.Match(id, MatchPhase.Postmatch))
        | Transfers -> Some(Route.Transfers TransferRoute.Market)
        | Scouting -> Some(Route.Scouting ScoutingRoute.Overview)
        | Finances -> Some(Route.Finances FinanceRoute.Overview)
        | Board -> Some Route.Board
        | Settings -> Some(Route.Settings SettingsRoute.Overview)

    let menuItems = (menuSections |> List.collect _.Items) @ [ settingsItem ]

module Sidebar =
    let private navButton
        (item: Navigation.NavItem)
        (route: Route)
        (isActive: bool)
        (badgeCount: int option)
        (dispatch: Msg -> unit)
        : IView =
        let badge: IView list =
            match badgeCount with
            | Some count when count > 0 ->
                [ UI.countBadge count
                  |> fun view ->
                      Border.create
                          [ Border.dock Dock.Right
                            Border.verticalAlignment VerticalAlignment.Center
                            Border.child view ] ]
            | _ -> []

        Button.create
            [ Button.background (if isActive then Theme.BgCardHover else "Transparent")
              Button.borderThickness 0.0
              Button.cornerRadius Theme.RadiusMd
              Button.padding (14.0, 11.0)
              Button.margin (12.0, 1.0)
              Button.horizontalAlignment HorizontalAlignment.Stretch
              Button.horizontalContentAlignment HorizontalAlignment.Stretch
              Button.onClick (fun _ -> dispatch (Navigate route))
              Button.content (
                  DockPanel.create
                      [ DockPanel.lastChildFill true
                        DockPanel.children
                            [ yield! badge
                              StackPanel.create
                                  [ StackPanel.orientation Orientation.Horizontal
                                    StackPanel.spacing 12.0
                                    StackPanel.verticalAlignment VerticalAlignment.Center
                                    StackPanel.children
                                        [ Icons.icon item.Icon 20.0 (if isActive then Theme.Accent else Theme.TextMuted)
                                          TextBlock.create
                                              [ TextBlock.text (Localization.resolve item.Label [])
                                                TextBlock.fontSize 15.0
                                                TextBlock.fontWeight (
                                                    if isActive then FontWeight.SemiBold else FontWeight.Medium
                                                )
                                                TextBlock.foreground (
                                                    if isActive then Theme.TextMain else Theme.TextSub
                                                )
                                                TextBlock.verticalAlignment VerticalAlignment.Center ] ] ] ] ]
              ) ]

    /// The club's own colours tint its card, so a manager always sees whose dugout they are in.
    let private clubCard (gs: GameState) (dispatch: Msg -> unit) : IView =
        let club = gs.Clubs |> Map.tryFind gs.UserClubId
        let name = club |> Option.map _.Name |> Option.defaultValue ""
        let kit = ClubIdentity.kitOf gs gs.UserClubId

        let tint =
            if UI.inkOn kit.Primary = Theme.night.OnAccent then
                kit.Secondary
            else
                kit.Primary

        let leagueLine =
            match ClubIdentity.leagueStanding gs gs.UserClubId with
            | Some(league, Some position) -> $"{position}.º · {league}"
            | Some(league, None) -> league
            | None -> ""

        let background =
            let gradient = LinearGradientBrush()
            gradient.StartPoint <- Avalonia.RelativePoint(0.0, 0.0, Avalonia.RelativeUnit.Relative)
            gradient.EndPoint <- Avalonia.RelativePoint(1.0, 1.0, Avalonia.RelativeUnit.Relative)
            gradient.GradientStops.Add(GradientStop(Color.Parse(Theme.withAlpha "40" tint), 0.0))
            gradient.GradientStops.Add(GradientStop(Color.Parse(Theme.withAlpha "0A" tint), 0.75))
            gradient

        Button.create
            [ Button.background background
              Button.borderBrush (Theme.withAlpha "66" tint)
              Button.borderThickness 1.0
              Button.cornerRadius Theme.RadiusLg
              Button.padding (12.0, 10.0)
              Button.horizontalAlignment HorizontalAlignment.Stretch
              Button.horizontalContentAlignment HorizontalAlignment.Left
              Button.onClick (fun _ -> dispatch (Navigate Route.Home))
              Button.content (
                  StackPanel.create
                      [ StackPanel.orientation Orientation.Horizontal
                        StackPanel.spacing 12.0
                        StackPanel.children
                            [ UI.crest kit 44.0
                              StackPanel.create
                                  [ StackPanel.spacing 3.0
                                    StackPanel.verticalAlignment VerticalAlignment.Center
                                    StackPanel.children
                                        [ UI.display name 22.0 Theme.TextMain
                                          TextBlock.create
                                              [ TextBlock.text leagueLine
                                                TextBlock.fontSize 12.0
                                                TextBlock.foreground Theme.TextSub
                                                TextBlock.textTrimming TextTrimming.CharacterEllipsis
                                                TextBlock.maxWidth 140.0 ] ] ] ] ]
              ) ]

    let private unemployedCard (gs: GameState) (dispatch: Msg -> unit) : IView =
        let former =
            gs.Clubs
            |> Map.tryFind gs.UserClubId
            |> Option.map _.Name
            |> Option.defaultValue ""

        Button.create
            [ Button.background Theme.BgCard
              Button.borderBrush Theme.BorderLight
              Button.borderThickness 1.0
              Button.cornerRadius Theme.RadiusLg
              Button.padding (12.0, 10.0)
              Button.horizontalAlignment HorizontalAlignment.Stretch
              Button.horizontalContentAlignment HorizontalAlignment.Left
              Button.onClick (fun _ -> dispatch (Navigate Route.Home))
              Button.content (
                  StackPanel.create
                      [ StackPanel.spacing 3.0
                        StackPanel.children
                            [ UI.display (GameState.userManagerName gs) 20.0 Theme.TextMain
                              TextBlock.create
                                  [ TextBlock.text (Localization.resolve TranslationKey.NoClub [])
                                    TextBlock.fontSize 12.0
                                    TextBlock.fontWeight FontWeight.SemiBold
                                    TextBlock.foreground Theme.Warning ]
                              TextBlock.create
                                  [ TextBlock.text (Localization.resolve TranslationKey.FormerClub [ "club", former ])
                                    TextBlock.fontSize 12.0
                                    TextBlock.foreground Theme.TextSub
                                    TextBlock.textTrimming TextTrimming.CharacterEllipsis
                                    TextBlock.maxWidth 180.0 ] ] ]
              ) ]

    let sidebar (state: State) (dispatch: Msg -> unit) =
        let unreadCount, visibleItems, gameState =
            match state.Mode with
            | InGame(gs, employment) ->
                let isEmployed =
                    match employment with
                    | Employed _ -> true
                    | NotEmployed -> false

                GameState.unreadInboxCount gs,
                Navigation.menuItems
                |> List.choose (fun navItem ->
                    Navigation.target gs navItem.Destination
                    |> Option.filter (Route.canNavigate isEmployed)
                    |> Option.map (fun route -> navItem.Destination, route))
                |> Map.ofList,
                Some gs
            | _ -> 0, Map.empty, None

        let current = Navigation.destinationOf state.Navigation.Current

        let item (navItem: Navigation.NavItem) =
            let badge =
                match navItem.Destination with
                | Navigation.Inbox -> Some unreadCount
                | _ -> None

            navButton navItem visibleItems[navItem.Destination] (current = Some navItem.Destination) badge dispatch

        Border.create
            [ Border.width 240.0
              Border.background (Theme.withAlpha "E6" Theme.BgSidebar)
              Border.borderBrush Theme.Border
              Border.borderThickness (0.0, 0.0, 1.0, 0.0)
              Border.child (
                  DockPanel.create
                      [ DockPanel.lastChildFill true
                        DockPanel.children
                            [ Border.create
                                  [ DockPanel.dock Dock.Top
                                    Border.padding (14.0, 20.0, 14.0, 12.0)
                                    Border.child (
                                        match state.Mode, gameState with
                                        | InGame(_, NotEmployed), Some gs -> unemployedCard gs dispatch
                                        | _, Some gs -> clubCard gs dispatch
                                        | _, None -> UI.display "Football Engine" 22.0 Theme.TextMain
                                    ) ]
                              if visibleItems.ContainsKey Navigation.Settings then
                                  Border.create
                                      [ DockPanel.dock Dock.Bottom
                                        Border.padding (0.0, 8.0, 0.0, 16.0)
                                        Border.borderBrush Theme.Border
                                        Border.borderThickness (0.0, 1.0, 0.0, 0.0)
                                        Border.child (item Navigation.settingsItem) ]
                              ScrollViewer.create
                                  [ ScrollViewer.horizontalScrollBarVisibility
                                        Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
                                    ScrollViewer.content (
                                        StackPanel.create
                                            [ StackPanel.margin (0.0, 0.0, 0.0, 12.0)
                                              StackPanel.children
                                                  [ for section in Navigation.menuSections do
                                                        let sectionItems =
                                                            section.Items
                                                            |> List.filter (fun navItem ->
                                                                visibleItems.ContainsKey navItem.Destination)

                                                        if not sectionItems.IsEmpty then
                                                            Border.create
                                                                [ Border.padding (26.0, 14.0, 18.0, 6.0)
                                                                  Border.child (
                                                                      UI.eyebrow
                                                                          (Localization.resolve section.Title [])
                                                                          Theme.TextDim
                                                                  ) ]
                                                            :> IView

                                                        for navItem in sectionItems do
                                                            item navItem ] ]
                                    ) ] ] ]
              ) ]
