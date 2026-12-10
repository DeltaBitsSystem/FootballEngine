namespace FootballEngine.Pages

open System
open Avalonia.Controls
open Avalonia.Controls.Primitives
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Types
open Avalonia.Layout
open Avalonia.Media
open FootballEngine
open FootballEngine.AppTypes
open FootballEngine.AppMsgs
open FootballEngine.Domain
open FootballEngine.Components
open FootballEngine.Icons
open FootballEngine.Routing

module InboxPresenter =
    let categoryIcon (category: InboxMessageCategory) =
        match category with
        | Development -> IconName.school
        | Transfer -> ClubIcon.transfer
        | BoardUpdate -> IconName.bullhorn
        | MatchReport -> MatchEvent.goal
        | InjuryMessage -> PlayerIcon.injured
        | Contract -> IconName.fileDocumentEdit
        | Situation -> IconName.decision

    let categoryColor (category: InboxMessageCategory) =
        match category with
        | Development -> Theme.Accent
        | Transfer -> Theme.Success
        | BoardUpdate -> Theme.Warning
        | MatchReport -> Theme.AccentAlt
        | InjuryMessage -> Theme.Danger
        | Contract -> Theme.TextMuted
        | Situation -> Theme.Hot

    let categoryLabel (category: InboxMessageCategory) =
        match category with
        | Development -> "DEVELOPMENT"
        | Transfer -> "TRANSFER"
        | BoardUpdate -> "BOARD"
        | MatchReport -> "MATCH"
        | InjuryMessage -> "INJURY"
        | Contract -> "CONTRACT"
        | Situation -> "DECISION"

    let situationOf (gs: GameState) (message: InboxMessage) : Situation option =
        gs.Situations |> List.tryFind (fun s -> s.MessageId = message.Id)

    /// The subject and body a situation is written with; names come from the world, the words are the client's.
    let situationText (gs: GameState) (situation: Situation) : string * string =
        let subject, body =
            match situation.Kind with
            | SituationKind.WageDemand _ -> TranslationKey.SituationWageSubject, TranslationKey.SituationWageBody
            | SituationKind.FamilyLeave _ -> TranslationKey.SituationLeaveSubject, TranslationKey.SituationLeaveBody
            | SituationKind.JournalistTip _ -> TranslationKey.SituationTipSubject, TranslationKey.SituationTipBody
            | SituationKind.BoardOffer _ -> TranslationKey.SituationBoardSubject, TranslationKey.SituationBoardBody
            | SituationKind.YouthPlea _ -> TranslationKey.SituationYouthSubject, TranslationKey.SituationYouthBody
            | SituationKind.PlayingTimeDemand _ ->
                TranslationKey.SituationPlayingTimeSubject, TranslationKey.SituationPlayingTimeBody

        let parameters =
            match SituationRules.kindPlayer situation.Kind, situation.Kind with
            | Some pid, _ -> [ "player", GameState.playerName gs pid |> Option.defaultValue "" ]
            | None, SituationKind.JournalistTip(opponent, _) ->
                [ "club", gs.Clubs.TryFind opponent |> Option.map _.Name |> Option.defaultValue "" ]
            | None, _ -> []

        Localization.resolve subject parameters, Localization.resolve body parameters

    let choiceLabel (choice: SituationChoice) : string =
        let key =
            match choice with
            | SituationChoice.RaiseSalary -> TranslationKey.ChoiceRaiseSalary
            | SituationChoice.PromiseNextSummer -> TranslationKey.ChoicePromiseNextSummer
            | SituationChoice.RefuseDemand -> TranslationKey.ChoiceRefuseDemand
            | SituationChoice.GrantLeave -> TranslationKey.ChoiceGrantLeave
            | SituationChoice.RefuseLeave -> TranslationKey.ChoiceRefuseLeave
            | SituationChoice.AcceptTip -> TranslationKey.ChoiceAcceptTip
            | SituationChoice.DeclineTip -> TranslationKey.ChoiceDeclineTip
            | SituationChoice.AcceptBoardTerms -> TranslationKey.ChoiceAcceptBoardTerms
            | SituationChoice.KeepObjective -> TranslationKey.ChoiceKeepObjective
            | SituationChoice.PromoteNow -> TranslationKey.ChoicePromoteNow
            | SituationChoice.KeepInAcademy -> TranslationKey.ChoiceKeepInAcademy
            | SituationChoice.LetGo -> TranslationKey.ChoiceLetGo
            | SituationChoice.PromisePlayingTime -> TranslationKey.ChoicePromisePlayingTime
            | SituationChoice.ExplainSquadRole -> TranslationKey.ChoiceExplainSquadRole
            | SituationChoice.OfferLoanOrSale -> TranslationKey.ChoiceOfferLoanOrSale

        Localization.resolve key []

    let getMessageList (state: State) =
        match state.Mode with
        | InGame(gs, _) -> InboxSlice.Query.filteredMessages gs state.Inbox
        | _ -> []

    let getSelectedMessage (state: State) =
        match state.Mode with
        | InGame(gs, _) ->
            match state.Inbox.SelectedMessageId with
            | Some id -> gs.Inbox |> List.tryFind (fun m -> m.Id = id)
            | None -> None
        | _ -> None

module Inbox =

    let private messageListItem (message: InboxMessage) (isSelected: bool) (currentDate: DateTime) dispatch =
        let categoryColor = InboxPresenter.categoryColor message.Category
        let categoryIcon = InboxPresenter.categoryIcon message.Category
        let dateStr = Formatters.relativeDate message.Date currentDate

        let hasAction =
            message.RequiresAction
            && (message.ActionTaken.IsNone || message.ActionTaken = Some false)

        Button.create
            [ Button.background (SelectionStyle.rowBgColor isSelected categoryColor)
              Button.borderBrush (SelectionStyle.rowBorderColor isSelected (Theme.withAlpha "60" categoryColor))
              Button.borderThickness (2.0, 0.0, 0.0, 1.0)
              Button.padding 0.0
              Button.horizontalAlignment HorizontalAlignment.Stretch
              Button.horizontalContentAlignment HorizontalAlignment.Stretch
              Button.onClick (fun _ -> dispatch (InboxMsg(InboxMsg.SelectMessage message.Id)))
              Button.content (
                  Grid.create
                      [ Grid.columnDefinitions (ColumnDefs.toGridString ColumnDefs.inboxListCols)
                        Grid.rowDefinitions "Auto, Auto"
                        Grid.margin (12.0, 10.0)
                        Grid.children
                            [ Border.create
                                  [ Grid.column 0
                                    Grid.rowSpan 2
                                    Border.background (Theme.withAlpha "20" categoryColor)
                                    Border.cornerRadius 8.0
                                    Border.padding 8.0
                                    Border.margin (0.0, 0.0, 10.0, 0.0)
                                    Border.verticalAlignment VerticalAlignment.Center
                                    Border.child (Icons.iconSm categoryIcon categoryColor) ]

                              StackPanel.create
                                  [ Grid.column 1
                                    Grid.row 0
                                    StackPanel.orientation Orientation.Vertical
                                    StackPanel.spacing 6.0
                                    StackPanel.verticalAlignment VerticalAlignment.Center
                                    StackPanel.children
                                        [ TextBlock.create
                                              [ TextBlock.text message.Subject
                                                TextBlock.fontSize 12.0
                                                TextBlock.fontWeight (
                                                    if not message.IsRead then
                                                        FontWeight.SemiBold
                                                    else
                                                        FontWeight.Normal
                                                )
                                                TextBlock.foreground (
                                                    if not message.IsRead then Theme.TextMain else Theme.TextSub
                                                )
                                                TextBlock.textTrimming TextTrimming.CharacterEllipsis ]
                                          if hasAction then
                                              Border.create
                                                  [ Border.background (Theme.withAlpha "25" Theme.Warning)
                                                    Border.borderBrush (Theme.withAlpha "60" Theme.Warning)
                                                    Border.borderThickness 1.0
                                                    Border.cornerRadius 3.0
                                                    Border.padding (5.0, 1.0)
                                                    Border.child (
                                                        TextBlock.create
                                                            [ TextBlock.text (
                                                                  Localization.resolve TranslationKey.InboxDecisions []
                                                              )
                                                              TextBlock.fontSize 8.0
                                                              TextBlock.fontWeight FontWeight.Bold
                                                              TextBlock.foreground Theme.Warning ]
                                                    ) ]
                                              :> IView
                                          else
                                              TextBlock.create [ TextBlock.text "" ] :> IView ] ]

                              StackPanel.create
                                  [ Grid.column 2
                                    Grid.row 0
                                    StackPanel.orientation Orientation.Horizontal
                                    StackPanel.spacing 6.0
                                    StackPanel.verticalAlignment VerticalAlignment.Center
                                    StackPanel.children
                                        [ if not message.IsRead then
                                              Border.create
                                                  [ Border.width 7.0
                                                    Border.height 7.0
                                                    Border.cornerRadius 3.5
                                                    Border.background categoryColor
                                                    Border.verticalAlignment VerticalAlignment.Center ]
                                              :> IView
                                          else
                                              TextBlock.create [ TextBlock.text "" ] :> IView
                                          TextBlock.create
                                              [ TextBlock.text dateStr
                                                TextBlock.fontSize 10.0
                                                TextBlock.foreground Theme.TextMuted
                                                TextBlock.verticalAlignment VerticalAlignment.Center ] ] ]

                              TextBlock.create
                                  [ Grid.column 1
                                    Grid.row 1
                                    Grid.columnSpan 2
                                    TextBlock.text message.Body
                                    TextBlock.fontSize 10.0
                                    TextBlock.foreground Theme.TextMuted
                                    TextBlock.textTrimming TextTrimming.CharacterEllipsis
                                    TextBlock.margin (0.0, 3.0, 0.0, 0.0) ] ] ]
              ) ]
        |> View.withKey $"inbox-{MessageId.value message.Id}"
        :> IView

    let private messageList
        (messages: InboxMessage list)
        (selectedId: MessageId option)
        (currentDate: DateTime)
        dispatch
        =
        let unreadCount = messages |> List.filter (fun m -> not m.IsRead) |> List.length

        let header =
            Border.create
                [ Border.padding (14.0, 11.0)
                  Border.borderBrush Theme.Border

                  Border.child (
                      Grid.create
                          [ Grid.columnDefinitions "*, Auto"
                            Grid.children
                                [ StackPanel.create
                                      [ StackPanel.orientation Orientation.Horizontal
                                        StackPanel.spacing 6.0
                                        StackPanel.verticalAlignment VerticalAlignment.Center
                                        StackPanel.children
                                            [ Icons.icon IconName.inbox 18.0 Theme.Accent
                                              UI.display
                                                  (Localization.resolve TranslationKey.InboxTitle [])
                                                  22.0
                                                  Theme.TextMain ] ]
                                  if unreadCount > 0 then
                                      Border.create
                                          [ Grid.column 1
                                            Border.background Theme.Accent


                                            Border.verticalAlignment VerticalAlignment.Center
                                            Border.child (
                                                TextBlock.create
                                                    [ TextBlock.text $"{unreadCount} unread"
                                                      TextBlock.fontSize 9.0
                                                      TextBlock.fontWeight FontWeight.Bold
                                                      TextBlock.foreground Theme.BgSidebar ]
                                            ) ]
                                      :> IView
                                  else
                                      TextBlock.create [ Grid.column 1; TextBlock.text "" ] :> IView ] ]
                  ) ]
            :> IView

        let body =
            if messages.IsEmpty then
                Border.create
                    [ Border.child (
                          StackPanel.create
                              [ StackPanel.horizontalAlignment HorizontalAlignment.Center
                                StackPanel.children
                                    [ Icons.icon IconName.inboxArrowDown 36.0 (Theme.withAlpha "80" Theme.TextMuted)
                                      TextBlock.create
                                          [ TextBlock.text "No messages yet"
                                            TextBlock.fontSize 13.0
                                            TextBlock.foreground Theme.TextMuted
                                            TextBlock.horizontalAlignment HorizontalAlignment.Center ]
                                      TextBlock.create
                                          [ TextBlock.text "Messages will appear here as\nyour season progresses"
                                            TextBlock.fontSize 10.0
                                            TextBlock.foreground (Theme.withAlpha "80" Theme.TextMuted)
                                            TextBlock.textAlignment TextAlignment.Center
                                            TextBlock.horizontalAlignment HorizontalAlignment.Center ] ] ]
                      ) ]
                :> IView
            else
                ScrollViewer.create
                    [ ScrollViewer.verticalScrollBarVisibility ScrollBarVisibility.Auto
                      ScrollViewer.content (
                          StackPanel.create
                              [ StackPanel.children
                                    [ for msg in messages do
                                          messageListItem msg (selectedId = Some msg.Id) currentDate dispatch ] ]
                      ) ]
                :> IView

        UI.panelCard header body

    let private messageDetail (game: GameState option) (message: InboxMessage option) (currentDate: DateTime) dispatch =
        match message with
        | None ->
            Border.create
                [ Border.background Theme.BgCard
                  Border.borderBrush Theme.Border
                  Border.borderThickness 1.0
                  Border.cornerRadius 10.0
                  Border.child (
                      StackPanel.create
                          [ StackPanel.spacing 12.0
                            StackPanel.horizontalAlignment HorizontalAlignment.Center
                            StackPanel.verticalAlignment VerticalAlignment.Center
                            StackPanel.children
                                [ Icons.icon IconName.mailOpen 44.0 (Theme.withAlpha "60" Theme.TextMuted)
                                  TextBlock.create
                                      [ TextBlock.text "Select a message"
                                        TextBlock.fontSize 14.0
                                        TextBlock.fontWeight FontWeight.SemiBold
                                        TextBlock.foreground Theme.TextMuted
                                        TextBlock.horizontalAlignment HorizontalAlignment.Center ]
                                  TextBlock.create
                                      [ TextBlock.text "Choose a message from the list to read it"
                                        TextBlock.fontSize 11.0
                                        TextBlock.foreground (Theme.withAlpha "80" Theme.TextMuted)
                                        TextBlock.horizontalAlignment HorizontalAlignment.Center ] ] ]
                  ) ]
            :> IView

        | Some msg ->
            let categoryColor = InboxPresenter.categoryColor msg.Category
            let categoryIcon = InboxPresenter.categoryIcon msg.Category
            let categoryLabel = InboxPresenter.categoryLabel msg.Category
            let dateStr = Formatters.relativeDate msg.Date currentDate

            let hasAction =
                msg.RequiresAction && (msg.ActionTaken.IsNone || msg.ActionTaken = Some false)

            let found = game |> Option.bind (fun gs -> InboxPresenter.situationOf gs msg)

            let situation = found |> Option.filter SituationRules.isOpen

            let subject, body =
                match game, found with
                | Some gs, Some situationFound -> InboxPresenter.situationText gs situationFound
                | _ -> msg.Subject, msg.Body

            let area, route =
                match msg.Category with
                | Transfer -> TranslationKey.TransferMarket, Route.Transfers TransferRoute.Market
                | InjuryMessage
                | Contract -> TranslationKey.Squad, Route.Squad SquadRoute.All
                | Development -> TranslationKey.Training, Route.Training TrainingRoute.Overview
                | MatchReport -> TranslationKey.Calendar, Route.Calendar
                | BoardUpdate -> TranslationKey.Today, Route.Home
                | Situation -> TranslationKey.Today, Route.Home

            let choiceBar: IView =
                match situation with
                | Some open' ->
                    Border.create
                        [ DockPanel.dock Dock.Bottom
                          Border.padding (20.0, 12.0)
                          Border.borderBrush Theme.Border
                          Border.borderThickness (0.0, 1.0, 0.0, 0.0)
                          Border.child (
                              StackPanel.create
                                  [ StackPanel.orientation Orientation.Horizontal
                                    StackPanel.spacing 8.0
                                    StackPanel.children
                                        [ for choice in open'.Options do
                                              UI.secondaryButton
                                                  (InboxPresenter.choiceLabel choice)
                                                  None
                                                  UI.ControlState.Default
                                                  (fun _ -> dispatch (InboxMsg(AnswerSituation(open'.Id, choice)))) ] ]
                          ) ]
                    :> IView
                | None -> TextBlock.create [ TextBlock.text "" ] :> IView

            Border.create
                [ Border.background Theme.BgCard
                  Border.borderBrush Theme.Border
                  Border.borderThickness 1.0
                  Border.cornerRadius 10.0
                  Border.clipToBounds true
                  Border.child (
                      DockPanel.create
                          [ DockPanel.lastChildFill true
                            DockPanel.children
                                [ Border.create
                                      [ DockPanel.dock Dock.Top
                                        Border.padding (20.0, 16.0)
                                        Border.borderBrush Theme.Border
                                        Border.borderThickness (0.0, 0.0, 0.0, 1.0)
                                        Border.child (
                                            StackPanel.create
                                                [ StackPanel.spacing 10.0
                                                  StackPanel.children
                                                      [ Border.create
                                                            [ Border.background (Theme.withAlpha "20" categoryColor)
                                                              Border.cornerRadius 3.0
                                                              Border.padding (6.0, 2.0)
                                                              Border.horizontalAlignment HorizontalAlignment.Left
                                                              Border.child (
                                                                  TextBlock.create
                                                                      [ TextBlock.text categoryLabel
                                                                        TextBlock.fontSize 9.0
                                                                        TextBlock.fontWeight FontWeight.Bold
                                                                        TextBlock.foreground categoryColor ]
                                                              ) ]
                                                        TextBlock.create
                                                            [ TextBlock.text subject
                                                              TextBlock.fontSize 16.0
                                                              TextBlock.fontWeight FontWeight.Bold
                                                              TextBlock.foreground Theme.TextMain
                                                              TextBlock.textWrapping TextWrapping.Wrap ]
                                                        Grid.create
                                                            [ Grid.columnDefinitions "*, Auto"
                                                              Grid.children
                                                                  [ StackPanel.create
                                                                        [ StackPanel.orientation Orientation.Horizontal
                                                                          StackPanel.spacing 10.0
                                                                          StackPanel.verticalAlignment
                                                                              VerticalAlignment.Center
                                                                          StackPanel.children
                                                                              [ Icons.iconSm categoryIcon categoryColor
                                                                                TextBlock.create
                                                                                    [ TextBlock.text msg.From
                                                                                      TextBlock.fontSize 11.0
                                                                                      TextBlock.fontWeight
                                                                                          FontWeight.SemiBold
                                                                                      TextBlock.foreground Theme.TextSub ]
                                                                                TextBlock.create
                                                                                    [ TextBlock.text "·"
                                                                                      TextBlock.fontSize 11.0
                                                                                      TextBlock.foreground
                                                                                          Theme.TextMuted ]
                                                                                TextBlock.create
                                                                                    [ TextBlock.text dateStr
                                                                                      TextBlock.fontSize 11.0
                                                                                      TextBlock.foreground
                                                                                          Theme.TextMuted ] ] ]
                                                                    if hasAction && situation.IsNone then
                                                                        Button.create
                                                                            [ Grid.column 1
                                                                              Button.background Theme.Success
                                                                              Button.foreground Theme.BgSidebar
                                                                              Button.borderThickness 0.0
                                                                              Button.padding (14.0, 7.0)
                                                                              Button.cornerRadius 6.0
                                                                              Button.fontSize 11.0
                                                                              Button.fontWeight FontWeight.SemiBold
                                                                              Button.content (
                                                                                  Localization.resolve
                                                                                      TranslationKey.MarkReviewed
                                                                                      []
                                                                              )
                                                                              ToolTip.tip (
                                                                                  Localization.resolve
                                                                                      TranslationKey.MarkReviewedHint
                                                                                      []
                                                                              )
                                                                              Button.onClick (fun _ ->
                                                                                  dispatch (
                                                                                      InboxMsg(MarkActionTaken msg.Id)
                                                                                  )) ]
                                                                        :> IView
                                                                    else
                                                                        TextBlock.create
                                                                            [ Grid.column 1; TextBlock.text "" ]
                                                                        :> IView ] ] ] ]
                                        ) ]

                                  Border.create
                                      [ DockPanel.dock Dock.Bottom
                                        Border.padding (20.0, 12.0)
                                        Border.child (
                                            UI.secondaryButton
                                                (Localization.resolve
                                                    TranslationKey.ReviewArea
                                                    [ "area", Localization.resolve area [] ])
                                                None
                                                UI.ControlState.Default
                                                (fun _ -> dispatch (Navigate route))
                                        ) ]

                                  choiceBar
                                  ScrollViewer.create
                                      [ ScrollViewer.verticalScrollBarVisibility ScrollBarVisibility.Auto
                                        ScrollViewer.content (
                                            Border.create
                                                [ Border.padding (20.0, 16.0)
                                                  Border.child (
                                                      TextBlock.create
                                                          [ TextBlock.text body
                                                            TextBlock.fontSize 12.0
                                                            TextBlock.lineHeight 20.0
                                                            TextBlock.foreground Theme.TextMain
                                                            TextBlock.textWrapping TextWrapping.Wrap ]
                                                  ) ]
                                        ) ] ] ]
                  ) ]
            :> IView

    let inboxView (state: State) dispatch : IView =
        let messages = InboxPresenter.getMessageList state

        let selectedMessage =
            InboxPresenter.getSelectedMessage state
            |> Option.orElseWith (fun () -> List.tryHead messages)

        let selectedId = selectedMessage |> Option.map _.Id

        let game =
            match state.Mode with
            | InGame(gs, _) -> Some gs
            | _ -> None

        let currentDate =
            match state.Mode with
            | InGame(gs, _) -> gs.CurrentDate
            | _ -> DateTime.Now

        // Empty inbox gets one centered state: the list/detail split only makes sense
        // once there is something to select.
        let content =
            if messages.IsEmpty then
                UI.emptyState
                    IconName.inboxArrowDown
                    (Localization.resolve TranslationKey.NoMessagesInFilter [])
                    (Localization.resolve TranslationKey.ClearFilters [])
            else
                Grid.create
                    [ Grid.columnDefinitions "320, *"
                      Grid.children
                          [ Border.create
                                [ Grid.column 0
                                  Border.borderBrush Theme.Border
                                  Border.borderThickness (0.0, 0.0, 1.0, 0.0)
                                  Border.child (messageList messages selectedId currentDate dispatch) ]

                            Border.create
                                [ Grid.column 1
                                  Border.padding (16.0, 16.0)
                                  Border.child (messageDetail game selectedMessage currentDate dispatch) ] ] ]
                :> IView

        let filter label selected action =
            Border.create
                [ Border.margin (0.0, 0.0, 6.0, 0.0)
                  Border.child (UI.tabButton label selected (fun _ -> action ())) ]
            :> IView

        DockPanel.create
            [ DockPanel.lastChildFill true
              DockPanel.children
                  [ Border.create
                        [ DockPanel.dock Dock.Top
                          Border.background Theme.BgSidebar
                          Border.borderBrush Theme.Border
                          Border.borderThickness (0.0, 0.0, 0.0, 1.0)
                          Border.padding (16.0, 10.0)
                          Border.child (
                              WrapPanel.create
                                  [ WrapPanel.children
                                        [ filter
                                              (Localization.resolve TranslationKey.InboxAll [])
                                              (not state.Inbox.RequiresActionOnly && not state.Inbox.UnreadOnly)
                                              (fun () ->
                                                  dispatch (InboxMsg(SetRequiresActionOnly false))
                                                  dispatch (InboxMsg(SetUnreadOnly false))
                                                  dispatch (InboxMsg(SetCategoryFilter AllInboxCategories)))
                                          filter
                                              (Localization.resolve TranslationKey.InboxDecisions [])
                                              state.Inbox.RequiresActionOnly
                                              (fun () ->
                                                  dispatch (
                                                      InboxMsg(
                                                          SetRequiresActionOnly(not state.Inbox.RequiresActionOnly)
                                                      )
                                                  ))
                                          filter
                                              (Localization.resolve TranslationKey.InboxUnread [])
                                              state.Inbox.UnreadOnly
                                              (fun () -> dispatch (InboxMsg(SetUnreadOnly(not state.Inbox.UnreadOnly)))) ] ]
                          ) ]
                    content ] ]
        :> IView
