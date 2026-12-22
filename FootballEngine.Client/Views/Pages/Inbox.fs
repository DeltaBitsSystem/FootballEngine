namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.Views.Ui
open Fenix.Icons

module InboxView =

    let private categoryColor (category: InboxMessageCategory) =
        match category with
        | Development -> Palette.accent
        | Transfer -> Palette.success
        | BoardUpdate -> Palette.warning
        | MatchReport -> Palette.accentAlt
        | InjuryMessage -> Palette.danger
        | Contract -> Palette.textMuted
        | Situation -> Palette.hot

    let private categoryIcon (category: InboxMessageCategory) =
        match category with
        | Development -> IconKind.School
        | Transfer -> IconKind.HeartHandshake
        | BoardUpdate -> IconKind.Speakerphone
        | MatchReport -> IconKind.BallFootball
        | InjuryMessage -> IconKind.Heartbeat
        | Contract -> IconKind.FilePencil
        | Situation -> IconKind.HelpCircle

    let private categoryLabel (category: InboxMessageCategory) =
        let key =
            match category with
            | Development -> TranslationKey.CategoryDevelopment
            | Transfer -> TranslationKey.CategoryTransfer
            | BoardUpdate -> TranslationKey.CategoryBoard
            | MatchReport -> TranslationKey.CategoryMatch
            | InjuryMessage -> TranslationKey.CategoryInjury
            | Contract -> TranslationKey.CategoryContract
            | Situation -> TranslationKey.InboxCategorySituation

        Localization.resolve key []

    let private choiceLabel (choice: SituationChoice) : string =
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

    let private areaOf (category: InboxMessageCategory) : TranslationKey * Route =
        match category with
        | Transfer -> TranslationKey.TransferMarket, Route.Transfers TransferRoute.Market
        | InjuryMessage
        | Contract -> TranslationKey.Squad, Route.Squad SquadRoute.All
        | Development -> TranslationKey.Training, Route.Training TrainingRoute.Overview
        | MatchReport -> TranslationKey.Calendar, Route.Calendar
        | BoardUpdate
        | Situation -> TranslationKey.Today, Route.Home

    let private hasOpenAction (message: InboxMessage) =
        message.RequiresAction && message.ActionTaken <> Some true

    let private listRow
        (game: GameState)
        (message: InboxMessage)
        (selected: bool)
        (currentDate: DateTime)
        (dispatch: Msg -> unit)
        =
        let struct (_, subject, body) = InboxText.text game message
        let color = categoryColor message.Category
        let unread = not message.IsRead

        hstack
            [ widthFill
              padding 12f
              gap 10f
              cornerRadius 8f
              align Align.Start
              background (
                  fill (
                      if selected then
                          color.WithOpacity 0.12f
                      else
                          Color.Transparent
                  )
              )
              borderBottom (stroke Palette.border)
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> dispatch (InboxMsg(InboxMsg.SelectMessage message.Id))) ]
            [ hstack
                  [ width 3f
                    height 34f
                    cornerRadius 2f
                    background (fill (if selected then color else Color.Transparent)) ]
                  []
              hstack
                  [ width 30f
                    height 30f
                    cornerRadius 8f
                    shrink 0f
                    align Align.Center
                    justify Justify.Center
                    background (fill (color.WithOpacity 0.14f)) ]
                  [ UiIcons.draw (categoryIcon message.Category) 16f color ]
              vstack
                  [ gap 4f; flex 1f; overflow Overflow.Hidden ]
                  [ hstack
                        [ widthFill; gap 6f; align Align.Center ]
                        [ label
                              (if unread then
                                   Palette.bodyBold 12.5f Palette.textMain
                               else
                                   Palette.body 12.5f Palette.textSub)
                              subject
                              [ flex 1f; textMaxLines 1 ]
                          if unread then
                              hstack [ width 7f; height 7f; cornerRadius 4f; shrink 0f; background (fill color) ] []
                          label
                              (Palette.body 10.5f Palette.textDim)
                              (Formatters.relativeDate message.Date currentDate)
                              [ shrink 0f ] ]
                    hstack
                        [ widthFill; gap 6f; align Align.Center ]
                        [ if hasOpenAction message then
                              Badge.create
                                  Tone.Warning
                                  ((Localization.resolve TranslationKey.InboxDecisions []).ToUpperInvariant())
                                  []
                          Ui.body 11f Palette.textMuted body [ textMaxLines 1; flex 1f ] ] ] ]

    let private messageList
        (game: GameState)
        (messages: InboxMessage list)
        (selectedId: MessageId option)
        (currentDate: DateTime)
        (dispatch: Msg -> unit)
        : Element =
        Card.create
            [ flex 1f; heightFill; padding 8f; overflow Overflow.Hidden ]
            [ ScrollContainer.create
                  [ widthFill; flex 1f ]
                  [ vstack
                        [ widthFill; gap 2f ]
                        [ for message in messages ->
                              listRow game message (selectedId = Some message.Id) currentDate dispatch ] ] ]

    let private detail (game: GameState) (message: InboxMessage) (dispatch: Msg -> unit) : Element =
        let color = categoryColor message.Category
        let hasAction = hasOpenAction message
        let found = InboxText.situationOf game message
        let situation = found |> Option.filter SituationRules.isOpen

        let struct (sender, subject, body) = InboxText.text game message

        let areaKey, areaRoute = areaOf message.Category

        Card.create
            [ flex 1.7f; heightFill; padding 26f; gap 14f ]
            [ hstack
                  [ widthFill; gap 12f; align Align.Start ]
                  [ vstack
                        [ gap 10f; flex 1f ]
                        [ Badge.color color ((categoryLabel message.Category).ToUpperInvariant()) []
                          label (Palette.display 22f Palette.textMain) subject [ textWrap true ]
                          hstack
                              [ gap 8f; align Align.Center ]
                              [ UiIcons.draw (categoryIcon message.Category) 14f color
                                Ui.bold 11f Palette.textSub sender []
                                Ui.body 11f Palette.textMuted "·" []
                                Ui.body 11f Palette.textMuted (Formatters.relativeDate message.Date game.CurrentDate) [] ] ]
                    if hasAction && situation.IsNone then
                        hstack
                            [ tooltip (Localization.resolve TranslationKey.MarkReviewedHint []) ]
                            [ Button.primary
                                  (Localization.resolve TranslationKey.MarkReviewed [])
                                  [ onClick (fun () -> dispatch (InboxMsg(InboxMsg.MarkActionTaken message.Id))) ] ] ]
              Divider.horizontal []
              Ui.body 14f Palette.textSub body [ textWrap true; widthFill ]
              match situation with
              | Some open' ->
                  Divider.horizontal []

                  hstack
                      [ gap 10f; wrap Wrap ]
                      [ for choice in open'.Options ->
                            Button.secondary
                                (choiceLabel choice)
                                [ onClick (fun () -> dispatch (InboxMsg(InboxMsg.AnswerSituation(open'.Id, choice)))) ] ]
              | None -> ()
              Divider.horizontal []
              hstack
                  [ gap 10f; wrap Wrap ]
                  [ Button.secondary
                        (Localization.resolve TranslationKey.ReviewArea [ "area", Localization.resolve areaKey [] ])
                        [ onClick (fun () -> dispatch (Navigate areaRoute)) ] ] ]

    let private noSelection: Element =
        Card.create
            [ flex 1.7f; heightFill; padding 24f ]
            [ EmptyState.create
                  (UiIcons.glyph IconKind.Mail)
                  (Localization.resolve TranslationKey.InboxSelectMessage [])
                  (Localization.resolve TranslationKey.InboxSelectMessageHint [])
                  [] ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            let messages = InboxSlice.Query.filteredMessages gs state.Inbox

            let selected =
                InboxSlice.Query.selectedMessage gs state.Inbox
                |> Option.orElse (List.tryHead messages)

            let selectedId = selected |> Option.map _.Id

            let unreadCount =
                messages |> List.filter (fun message -> not message.IsRead) |> List.length

            let unreadContext =
                if unreadCount > 0 then
                    Some(Localization.resolve TranslationKey.InboxUnreadCount [ "count", string unreadCount ])
                else
                    None

            let allActive = not state.Inbox.RequiresActionOnly && not state.Inbox.UnreadOnly

            let content =
                if messages.IsEmpty then
                    Card.create
                        [ widthFill ]
                        [ EmptyState.create
                              (UiIcons.glyph IconKind.Inbox)
                              (Localization.resolve TranslationKey.NoMessagesInFilter [])
                              (Localization.resolve TranslationKey.ClearFilters [])
                              [] ]
                else
                    hstack
                        [ gap Ui.gutter; widthFill; flex 1f ]
                        [ messageList gs messages selectedId gs.CurrentDate dispatch
                          match selected with
                          | Some message -> detail gs message dispatch
                          | None -> noSelection ]

            Ui.fixedPage
                [ PageHeader.create (Localization.resolve TranslationKey.InboxTitle []) unreadContext [] []
                  hstack
                      [ gap 8f; wrap Wrap; paddingBottom 4f ]
                      [ Button.toggle
                            allActive
                            (Localization.resolve TranslationKey.InboxAll [])
                            [ onClick (fun () ->
                                  dispatch (InboxMsg(InboxMsg.SetRequiresActionOnly false))
                                  dispatch (InboxMsg(InboxMsg.SetUnreadOnly false))
                                  dispatch (InboxMsg(InboxMsg.SetCategoryFilter AllInboxCategories))) ]
                        Button.toggle
                            state.Inbox.RequiresActionOnly
                            (Localization.resolve TranslationKey.InboxDecisions [])
                            [ onClick (fun () ->
                                  dispatch (
                                      InboxMsg(InboxMsg.SetRequiresActionOnly(not state.Inbox.RequiresActionOnly))
                                  )) ]
                        Button.toggle
                            state.Inbox.UnreadOnly
                            (Localization.resolve TranslationKey.InboxUnread [])
                            [ onClick (fun () ->
                                  dispatch (InboxMsg(InboxMsg.SetUnreadOnly(not state.Inbox.UnreadOnly)))) ] ]
                  content ]
        | _ -> vstack [] []
