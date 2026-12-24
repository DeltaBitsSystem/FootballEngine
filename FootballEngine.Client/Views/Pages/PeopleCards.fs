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
open FootballEngine.World.Pulse
open Fenix.Icons

/// The manager's dealings with people, wherever a page needs them: what a player remembers of him, what he would sign
/// for, and what the manager has promised.
module PeopleCards =

    let private tr (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private engine = WorldEngineConfig.defaults

    /// What a player remembers, dated and with the club it happened at. Everything here is something the manager did, so
    /// nothing is told that he does not know. Nobody without a memory of him has a card.
    let memories (gs: GameState) (player: Player) : Element option =
        match ManagerTrust.memoriesOf gs player.Id with
        | [] -> None
        | remembered ->
            let trust = ManagerTrust.trustOf engine.Memory gs player.Id

            let tone =
                if trust > 0 then Palette.success
                elif trust < 0 then Palette.danger
                else Palette.textMuted

            Some(
                Card.create
                    [ widthFill; padding 16f; gap 8f ]
                    [ Label.overline (tr "Lo que recuerda de vos" "What he remembers of you") [ foreground tone ]
                      Ui.bold 14f Palette.textMain (MemoryText.feeling engine.Memory trust) [ textWrap true ]
                      for memory in remembered |> List.sortByDescending _.Date do
                          let icon, color =
                              if memory.Weight > 0 then
                                  IconKind.CircleArrowUp, Palette.success
                              else
                                  IconKind.CircleArrowDown, Palette.danger

                          hstack
                              [ widthFill; gap 10f; align Align.Start; paddingVertical 3f ]
                              [ UiIcons.draw icon 18f color
                                vstack
                                    [ flex 1f; minWidth 0f; gap 1f ]
                                    [ Ui.body 13f Palette.textMain (MemoryText.said memory.Kind) [ textWrap true ]
                                      Ui.body
                                          11.5f
                                          Palette.textMuted
                                          $"{MemoryText.monthOf memory.Date} · {Formatters.clubName gs memory.Club}"
                                          [] ] ] ]
            )

    /// The terms a player of the user's club would sign, or why he will not. A contract that already runs long shows
    /// nothing: there is no decision to make.
    let renewal (gs: GameState) (player: Player) (dispatch: Msg -> unit) : Element option =
        let card (children: Element list) =
            Some(
                vstack
                    [ widthFill
                      gap 6f
                      padding 12f
                      cornerRadius 6f
                      background (fill Palette.bgElevated)
                      border (stroke Palette.border) ]
                    (Label.overline (tr "Renovación" "New contract") [ textColor _.Muted ]
                     :: children)
            )

        match Renewals.terms engine gs player.Id with
        | Ok terms ->
            card
                [ Ui.body
                      13f
                      Palette.textMain
                      (tr
                          $"Pide {Formatters.salary terms.Salary} hasta junio de {ContractEnd.year terms.ExpiryYear}."
                          $"He asks for {Formatters.salary terms.Salary} until June {ContractEnd.year terms.ExpiryYear}.")
                      [ textWrap true ]
                  Button.secondary
                      (tr "Renovarle" "Renew his contract")
                      [ onClick (fun () -> dispatch (SquadMsg(SquadMsg.RenewContract player.Id))) ] ]
        | Error RenewalRefusal.NotYourPlayer
        | Error RenewalRefusal.AlreadyLong -> None
        | Error refusal -> card [ Ui.body 13f Palette.textSub (SituationText.renewalRefusal refusal) [ textWrap true ] ]

    /// Everything the manager has given his word on: to whom, what it takes and how long is left. The soonest first.
    let promises (gs: GameState) (dispatch: Msg -> unit) : Element option =
        match Situations.activePromises gs with
        | [] -> None
        | active ->
            let row (promise: SituationFollowUps.OpenPromise) =
                let days = (promise.Due.Date - gs.CurrentDate.Date).Days

                let left =
                    if days <= 0 then
                        Localization.resolve TranslationKey.PromiseDueToday []
                    else
                        Localization.resolve
                            TranslationKey.PromiseDaysLeft
                            [ "date", Formatters.fullDate promise.Due; "days", string days ]

                let open' () =
                    match promise.Player with
                    | Some pid -> dispatch (Navigate(Route.Squad(SquadRoute.Detail pid)))
                    | None -> dispatch (Navigate(Route.Inbox(InboxRoute(Some promise.Situation.MessageId))))

                hstack
                    [ widthFill
                      gap 12f
                      paddingVertical 8f
                      align Align.Center
                      borderBottom (stroke Palette.border)
                      cursor Fenix.Platform.Cursor.Hand
                      onClick open' ]
                    [ vstack
                          [ flex 1f; minWidth 0f; gap 1f ]
                          [ Ui.bold 14f Palette.textMain (SituationText.promisedTo gs promise) [ textMaxLines 1 ]
                            Ui.body 13f Palette.textSub (SituationText.promise gs promise) [ textWrap true ] ]
                      Ui.body
                          12f
                          (if days <= engine.Situations.ExpiryDays then
                               Palette.warning
                           else
                               Palette.textMuted)
                          left
                          [ shrink 0f ] ]

            Some(
                Panel.withHeader
                    (Panel.header
                        (Some(UiIcons.glyph IconKind.HeartHandshake))
                        (Localization.resolve TranslationKey.PromisesTitle [])
                        [])
                    []
                    [ vstack [ widthFill; paddingHorizontal 18f; paddingBottom 10f ] (active |> List.map row) ]
            )
