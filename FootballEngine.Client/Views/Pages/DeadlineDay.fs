namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Controls
open Fenix.Dsl
open Fenix.Dsl.Props
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.Views.Ui
open FootballEngine.World.Supervisors

/// The last day of a window, lived by rounds: what has been signed today and what the user still has open.
module DeadlineDay =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private market = WorldEngineConfig.defaults.Market
    let private dealsShown = 5

    let private dealLine (gs: GameState) dispatch (deal: CompletedTransfer) =
        hstack
            [ widthFill; gap 8f; align Align.Center ]
            [ Ui.playerLink
                  (GameState.playerName gs deal.Player |> Option.defaultValue "")
                  deal.Player
                  (Palette.bodyBold 13f Palette.textMain)
                  dispatch
                  [ flex 1f ]
              Ui.clubLink
                  (Formatters.clubName gs deal.To)
                  deal.To
                  (Palette.body 13f Palette.textSub)
                  dispatch
                  [ flex 1f ]
              Ui.bold 13f Palette.textMain (Formatters.fee deal.Fee) [ width 90f; textAlign TextAlign.Right ] ]

    /// The day's card, on the only two days a year that have one.
    let card (state: State) (gs: GameState) (dispatch: Msg -> unit) : Element option =
        let left = TransferSupervisor.roundsLeft market gs

        let isLastDay =
            left > 0
            || (gs.Market.DeadlineRounds > 0 && MarketConfig.windowOpen market gs.CurrentDate)

        if
            not isLastDay
            || (GameState.managedClub gs).IsNone
            || (NationalSquad.managed gs).IsSome
        then
            None
        else
            let deals =
                gs.Market.Completed
                |> List.takeWhile (fun deal -> deal.Date.Date = gs.CurrentDate.Date)

            let mine =
                gs.PendingNegotiations.Values
                |> Seq.filter (fun n ->
                    not (Negotiation.isClosed n)
                    && (n.BuyerClubId = gs.UserClubId || n.SellerClubId = gs.UserClubId))
                |> Seq.length

            let hour = MarketText.deadlineHour market gs.Market.DeadlineRounds

            let talks =
                match mine with
                | 0 -> es' "No tenés negociaciones abiertas." "You have no open talks."
                | 1 -> es' "Tenés una negociación abierta." "You have one open negotiation."
                | n -> es' $"Tenés {n} negociaciones abiertas." $"You have {n} open negotiations."

            let clock =
                if left > 0 then
                    es'
                        "El mercado cierra a medianoche. Cada vez que esperás, todos contestan una vez más."
                        "The market closes at midnight. Every time you wait, everybody answers once more."
                else
                    es'
                        "El mercado cerró. Lo que no se firmó, no se firma."
                        "The market is shut. What was not signed will not be."

            Panel.create
                (es' $"Último día de mercado · {hour}" $"Deadline day · {hour}")
                [ padding 18f; gap 10f ]
                [ Ui.body 14f Palette.textMain $"{talks} {clock}" [ textWrap true ]
                  hstack
                      [ gap 10f; wrap Wrap ]
                      [ if left > 0 then
                            Button.primary
                                (es' "Esperar novedades" "Wait for news")
                                [ if state.IsProcessing then
                                      disabledBecause (es' "El día está avanzando" "The day is moving on")
                                  else
                                      onClick (fun () -> dispatch (TransferMsg WaitForNews)) ]
                        // The talks page shows this card too, and needs no way to itself.
                        if
                            mine > 0
                            && state.Navigation.Current <> Route.Transfers TransferRoute.Negotiations
                        then
                            Button.secondary
                                (es' "Ver mis negociaciones" "See my talks")
                                [ onClick (fun () -> dispatch (Navigate(Route.Transfers TransferRoute.Negotiations))) ] ]
                  if not deals.IsEmpty then
                      Label.overline
                          (es' $"Fichajes de hoy: {deals.Length}" $"Signed today: {deals.Length}")
                          [ textColor _.Muted ]

                      yield!
                          deals
                          |> List.sortByDescending _.Fee
                          |> List.truncate dealsShown
                          |> List.map (dealLine gs dispatch) ]
            |> Some
