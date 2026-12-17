namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.Views.Ui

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
        | Transfer -> IconKind.HandshakeOutline
        | BoardUpdate -> IconKind.Bullhorn
        | MatchReport -> IconKind.Soccer
        | InjuryMessage -> IconKind.HeartPulse
        | Contract -> IconKind.FileDocumentEditOutline
        | Situation -> IconKind.HelpCircleOutline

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

    let private situationOf (gs: GameState) (message: InboxMessage) : Situation option =
        gs.Situations
        |> List.tryFind (fun situation -> situation.MessageId = message.Id)

    /// The subject and body a situation is written with; names come from the world, the words are the client's.
    let private situationText (gs: GameState) (situation: Situation) : string * string =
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

    let private listRow (message: InboxMessage) (selected: bool) (currentDate: DateTime) (dispatch: Msg -> unit) =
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
                  [ gap 3f; width 292f; overflow Overflow.Hidden ]
                  [ hstack
                        [ widthFill; gap 6f; align Align.Center ]
                        [ label
                              (if unread then
                                   Palette.bodyBold 12.5f Palette.textMain
                               else
                                   Palette.body 12.5f Palette.textSub)
                              message.Subject
                              [ grow 1f; textMaxLines 1 ]
                          if hasOpenAction message then
                              Ui.badge (Localization.resolve TranslationKey.InboxDecisions []) Palette.warning
                          if unread then
                              hstack [ width 7f; height 7f; cornerRadius 4f; shrink 0f; background (fill color) ] []
                          label
                              (Palette.body 10.5f Palette.textDim)
                              (Formatters.relativeDate message.Date currentDate)
                              [ shrink 0f ] ]
                    Ui.body 11f Palette.textMuted message.Body [ textMaxLines 1; widthFill ] ] ]

    let private messageList
        (messages: InboxMessage list)
        (selectedId: MessageId option)
        (currentDate: DateTime)
        (dispatch: Msg -> unit)
        : Element =
        Ui.card
            [ width 400f; shrink 0f; padding 8f; gap 2f ]
            [ for message in messages -> listRow message (selectedId = Some message.Id) currentDate dispatch ]

    let private detail (game: GameState) (message: InboxMessage) (dispatch: Msg -> unit) : Element =
        let color = categoryColor message.Category
        let hasAction = hasOpenAction message
        let found = situationOf game message
        let situation = found |> Option.filter SituationRules.isOpen

        let subject, body =
            match found with
            | Some situationFound -> situationText game situationFound
            | None -> message.Subject, message.Body

        let areaKey, areaRoute = areaOf message.Category

        Ui.card
            [ flex 1f; padding 22f; gap 12f ]
            [ hstack
                  [ widthFill; gap 12f; align Align.Start ]
                  [ vstack
                        [ gap 10f; flex 1f ]
                        [ Ui.badge (categoryLabel message.Category) color
                          label (Palette.display 22f Palette.textMain) subject [ textWrap true ]
                          hstack
                              [ gap 8f; align Align.Center ]
                              [ UiIcons.draw (categoryIcon message.Category) 14f color
                                Ui.bold 11f Palette.textSub message.From []
                                Ui.body 11f Palette.textMuted "·" []
                                Ui.body 11f Palette.textMuted (Formatters.relativeDate message.Date game.CurrentDate) [] ] ]
                    if hasAction && situation.IsNone then
                        hstack
                            [ tooltip (Localization.resolve TranslationKey.MarkReviewedHint []) ]
                            [ Ui.primaryButton (Localization.resolve TranslationKey.MarkReviewed []) None (fun () ->
                                  dispatch (InboxMsg(InboxMsg.MarkActionTaken message.Id))) ] ]
              Ui.divider
              Ui.body 14f Palette.textSub body [ textWrap true; widthFill ]
              match situation with
              | Some open' ->
                  Ui.divider

                  hstack
                      [ gap 10f; wrap Wrap ]
                      [ for choice in open'.Options ->
                            Ui.secondaryButton (choiceLabel choice) None (fun () ->
                                dispatch (InboxMsg(InboxMsg.AnswerSituation(open'.Id, choice)))) ]
              | None -> ()
              Ui.divider
              hstack
                  [ gap 10f; wrap Wrap ]
                  [ Ui.secondaryButton
                        (Localization.resolve TranslationKey.ReviewArea [ "area", Localization.resolve areaKey [] ])
                        None
                        (fun () -> dispatch (Navigate areaRoute)) ] ]

    let private noSelection: Element =
        Ui.card
            [ flex 1f; padding 24f ]
            [ Ui.emptyState
                  IconKind.EmailOutline
                  (Localization.resolve TranslationKey.InboxSelectMessage [])
                  (Localization.resolve TranslationKey.InboxSelectMessageHint []) ]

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

            let filterButton (text: string) (active: bool) (action: unit -> unit) : Element =
                if active then
                    Ui.primaryButton text None action
                else
                    Ui.secondaryButton text None action

            let allActive = not state.Inbox.RequiresActionOnly && not state.Inbox.UnreadOnly

            let content =
                if messages.IsEmpty then
                    Ui.card
                        [ widthFill ]
                        [ Ui.emptyState
                              IconKind.InboxArrowDown
                              (Localization.resolve TranslationKey.NoMessagesInFilter [])
                              (Localization.resolve TranslationKey.ClearFilters []) ]
                else
                    hstack
                        [ gap 16f; align Align.Start; widthFill ]
                        [ messageList messages selectedId gs.CurrentDate dispatch
                          match selected with
                          | Some message -> detail gs message dispatch
                          | None -> noSelection ]

            Ui.scrollPage
                [ Ui.pageHeader (Localization.resolve TranslationKey.InboxTitle []) unreadContext None []
                  hstack
                      [ gap 8f; wrap Wrap; paddingBottom 4f ]
                      [ filterButton (Localization.resolve TranslationKey.InboxAll []) allActive (fun () ->
                            dispatch (InboxMsg(InboxMsg.SetRequiresActionOnly false))
                            dispatch (InboxMsg(InboxMsg.SetUnreadOnly false))
                            dispatch (InboxMsg(InboxMsg.SetCategoryFilter AllInboxCategories)))
                        filterButton
                            (Localization.resolve TranslationKey.InboxDecisions [])
                            state.Inbox.RequiresActionOnly
                            (fun () ->
                                dispatch (InboxMsg(InboxMsg.SetRequiresActionOnly(not state.Inbox.RequiresActionOnly))))
                        filterButton
                            (Localization.resolve TranslationKey.InboxUnread [])
                            state.Inbox.UnreadOnly
                            (fun () -> dispatch (InboxMsg(InboxMsg.SetUnreadOnly(not state.Inbox.UnreadOnly)))) ]
                  content ]
        | _ -> vstack [] []
