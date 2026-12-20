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
open FootballEngine.Settings
open FootballEngine.World
open FootballEngine.Views.Ui
open Fenix.Icons

module FinancesView =

    let private tr key = Localization.resolve key []

    let private statCard (titleKey: TranslationKey) (value: Money) (detail: TranslationKey) : Element =
        Ui.card
            [ flex 1f; padding 18f; gap 6f ]
            [ hstack
                  [ gap 8f; align Align.Center ]
                  [ UiIcons.draw IconKind.CurrencyDollar 16f Palette.accent
                    Ui.eyebrowColor (tr titleKey) Palette.textMuted [] ]
              label (Palette.display 26f Palette.textMain) (Formatters.money value) []
              Ui.body 11.5f Palette.textDim (tr detail) [] ]

    let private fact (titleKey: TranslationKey) (value: string) : Element =
        hstack
            [ paddingHorizontal 12f
              paddingVertical 7f
              cornerRadius 4f
              background (fill Palette.bgElevated)
              border (stroke Palette.border) ]
            [ label (Palette.body 12.5f Palette.textSub) $"{tr titleKey}: {value}" [] ]

    /// The three directions a ledger entry can read as, judged by whether it moves cash.
    type private Direction =
        | Income
        | Expense
        | Commitment

    let private directionOf (entry: LedgerEntry) : Direction =
        if entry.Debits |> List.exists (fun posting -> posting.Account = CashAccount) then
            Income
        elif entry.Credits |> List.exists (fun posting -> posting.Account = CashAccount) then
            Expense
        else
            Commitment

    let private directionStyle (direction: Direction) : TranslationKey * Color =
        match direction with
        | Income -> TranslationKey.LedgerIncome, Palette.success
        | Expense -> TranslationKey.LedgerExpense, Palette.hot
        | Commitment -> TranslationKey.LedgerCommitment, Palette.accentAlt

    let private filterMatches (filter: FinanceLedgerFilter) (entry: LedgerEntry) : bool =
        match filter with
        | AllLedgerEntries -> true
        | IncomeEntries -> directionOf entry = Income
        | ExpenseEntries -> directionOf entry = Expense
        | CommitmentEntries -> directionOf entry = Commitment

    let private sortEntries (sort: FinanceLedgerSort) (entries: LedgerEntry list) : LedgerEntry list =
        match sort with
        | NewestLedgerFirst -> entries |> List.sortByDescending _.Id
        | OldestLedgerFirst -> entries |> List.sortBy _.Id
        | LargestLedgerFirst -> entries |> List.sortByDescending (fun entry -> Money.toDecimal entry.Amount)
        | SmallestLedgerFirst -> entries |> List.sortBy (fun entry -> Money.toDecimal entry.Amount)

    let private accountLabel (account: FinancialAccount) : string =
        match account with
        | CashAccount -> tr TranslationKey.FinanceAccountCash
        | TransferBudgetAccount -> tr TranslationKey.FinanceAccountTransfers
        | WageBudgetAccount -> tr TranslationKey.FinanceAccountWages
        | ExpenseAccount item
        | RevenueAccount item -> LedgerText.item item
        | PayablesAccount -> tr TranslationKey.FinanceAccountPayables

    let private obligationStyle (state: ObligationState) : TranslationKey * Color =
        match state with
        | ObligationOverdue -> TranslationKey.ObligationOverdue, Palette.danger
        | ObligationAccrued -> TranslationKey.ObligationAccrued, Palette.warning
        | _ -> TranslationKey.ObligationCommitted, Palette.accentAlt

    let private textButton (labelText: string) (active: bool) (action: unit -> unit) : Element =
        if active then
            Ui.primaryButton labelText None action
        else
            Ui.secondaryButton labelText None action

    let private obligationRow (gs: GameState) (obligation: FinancialObligation) : Element =
        let stateKey, color = obligationStyle obligation.State

        hstack
            [ widthFill
              paddingHorizontal 20f
              paddingVertical 10f
              gap 14f
              align Align.Center
              borderBottom (stroke Palette.border) ]
            [ vstack
                  [ gap 3f; flex 1f ]
                  [ label
                        (Palette.bodyBold 13f Palette.textMain)
                        (LedgerText.party gs obligation.Counterparty)
                        [ textMaxLines 1 ]
                    label (Palette.body 12f Palette.textSub) (LedgerText.item obligation.Item) [ textMaxLines 1 ]
                    label
                        (Palette.body 11f Palette.textDim)
                        (Localization.resolve
                            TranslationKey.FinanceDue
                            [ "date", Formatters.fullDate obligation.DueDate ])
                        [] ]
              Ui.chip (tr stateKey) color (color.WithOpacity 0.16f) color
              label
                  (Palette.display 20f Palette.textMain)
                  (Formatters.money obligation.Amount)
                  [ width 140f; textAlign TextAlign.Right ] ]

    let private ledgerRow (state: State) (entry: LedgerEntry) (dispatch: Msg -> unit) : Element =
        let direction, color = directionStyle (directionOf entry)
        let selected = state.Finance.SelectedOperationId = Some entry.OperationId

        hstack
            [ widthFill
              height 42f
              paddingHorizontal 20f
              gap 0f
              align Align.Center
              borderBottom (stroke Palette.border)
              background (fill (if selected then Palette.bgCardHover else Color.Transparent))
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () ->
                  dispatch (FinanceMsg(FinanceMsg.SelectOperation(if selected then None else Some entry.OperationId)))) ]
            [ label
                  (Palette.body 11.5f Palette.textMuted)
                  (entry.Date.ToString("dd/MM/yyyy", Localization.culture ()))
                  [ width 110f ]
              hstack [ width 160f ] [ Ui.chip (tr direction) color (color.WithOpacity 0.16f) color ]
              label (Palette.body 12.5f Palette.textMain) (LedgerText.cause entry.Cause) [ flex 1f; textMaxLines 1 ]
              label
                  (Palette.display 20f Palette.textMain)
                  (Formatters.money entry.Amount)
                  [ width 140f; textAlign TextAlign.Right ] ]

    let private postingRow (heading: string) (postings: LedgerPosting list) : Element =
        vstack
            [ widthFill; gap 4f ]
            [ Ui.eyebrowColor heading Palette.textDim []
              for posting in postings do
                  hstack
                      [ widthFill; gap 12f ]
                      [ label
                            (Palette.body 12.5f Palette.textSub)
                            (accountLabel posting.Account)
                            [ flex 1f; textMaxLines 1 ]
                        label
                            (Palette.bodyBold 12.5f Palette.textMain)
                            (Formatters.money posting.Amount)
                            [ textAlign TextAlign.Right ] ] ]

    /// The postings of the selected operation, so a ledger line shows which accounts it moved.
    let private operationDetail (entries: LedgerEntry list) (counterpartyOf: LedgerEntry -> string option) : Element =
        match entries with
        | [] -> Element.Default
        | entry :: _ ->
            Ui.card
                [ widthFill; padding 20f; gap 12f ]
                [ Ui.eyebrowColor (tr TranslationKey.FinanceOperationDetail) Palette.textDim []
                  label (Palette.bodyBold 14f Palette.textMain) (LedgerText.cause entry.Cause) [ textWrap true ]
                  match counterpartyOf entry with
                  | Some name ->
                      Ui.body
                          12f
                          Palette.textSub
                          (Localization.resolve TranslationKey.FinanceCounterparty [ "name", name ])
                          []
                  | None -> ()
                  hstack
                      [ widthFill; gap 24f; align Align.Start ]
                      [ vstack [ flex 1f; gap 6f ] [ postingRow (tr TranslationKey.FinancePostingDebit) entry.Debits ]
                        vstack [ flex 1f; gap 6f ] [ postingRow (tr TranslationKey.FinancePostingCredit) entry.Credits ] ] ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            let club = gs.Clubs[gs.UserClubId]
            let finance = club.Finance
            let forecast = Finance.forecast finance

            let dividendReserve =
                let economy =
                    (BalanceResolver.effectiveBalance (Some state.Settings.Save)).World.Engine.Economy

                max
                    finance.BoardPolicy.MinimumCashReserve
                    (Economy.expectedAnnualRevenue economy gs gs.UserClubId
                     * decimal economy.DividendReserveRevenueShare)

            let obligations =
                finance.Obligations
                |> List.filter (fun obligation ->
                    obligation.State <> ObligationPaid && obligation.State <> ObligationCancelled)

            let rows =
                finance.Ledger
                |> List.filter (filterMatches state.Finance.LedgerFilter)
                |> sortEntries state.Finance.LedgerSort
                |> List.truncate 12

            let selectedEntries =
                match state.Finance.SelectedOperationId with
                | None -> []
                | Some operationId -> finance.Ledger |> List.filter (fun entry -> entry.OperationId = operationId)

            let counterpartyOf (entry: LedgerEntry) =
                entry.Counterparty |> Option.map (LedgerText.party gs)

            let setFilter filter =
                dispatch (FinanceMsg(FinanceMsg.SetLedgerFilter filter))

            let setSort sort =
                dispatch (FinanceMsg(FinanceMsg.SetLedgerSort sort))

            Ui.scrollPage
                [ Ui.pageHeader (tr TranslationKey.FinanceTitle) (Some(tr TranslationKey.FinanceSubtitle)) None []
                  hstack
                      [ widthFill; gap 12f ]
                      [ statCard TranslationKey.FinanceCash finance.Cash TranslationKey.FinanceCashSub
                        statCard
                            TranslationKey.FinanceTransfers
                            (Finance.availableForTransfers finance)
                            TranslationKey.FinanceTransfersSub
                        statCard TranslationKey.FinanceWages finance.WageCommitment TranslationKey.FinanceWagesSub
                        statCard TranslationKey.FinanceForecast forecast.ExpectedCash TranslationKey.FinanceForecastSub ]
                  hstack
                      [ widthFill; gap 10f; wrap Wrap ]
                      [ fact TranslationKey.FinanceReservations (string finance.Reservations.Length)
                        fact TranslationKey.FinanceObligations (string obligations.Length)
                        fact TranslationKey.FinanceDebt (Formatters.money finance.Debt)
                        fact TranslationKey.FinanceDividendReserve (Formatters.money dividendReserve) ]
                  Ui.body
                      11.5f
                      Palette.textDim
                      (Localization.resolve
                          TranslationKey.FinanceDividendHint
                          [ "reserve", Formatters.money dividendReserve ])
                      []
                  Toggle.create state.Finance.ShowObligations (tr TranslationKey.FinanceShowObligations) [] (fun _ ->
                      dispatch (FinanceMsg FinanceMsg.ToggleObligations))
                  if state.Finance.ShowObligations then
                      Ui.card
                          [ widthFill ]
                          [ hstack
                                [ widthFill
                                  paddingHorizontal 20f
                                  height 42f
                                  align Align.Center
                                  background (fill Palette.bgElevated) ]
                                [ Ui.eyebrowColor (tr TranslationKey.FinanceObligationsTitle) Palette.textMuted [] ]
                            if obligations.IsEmpty then
                                Ui.emptyState
                                    IconKind.CurrencyDollar
                                    (tr TranslationKey.FinanceObligationsTitle)
                                    (tr TranslationKey.FinanceNoObligations)
                            else
                                vstack [ widthFill ] [ for obligation in obligations -> obligationRow gs obligation ] ]
                  Ui.card
                      [ widthFill ]
                      [ vstack
                            [ widthFill
                              paddingHorizontal 20f
                              paddingVertical 10f
                              gap 10f
                              background (fill Palette.bgElevated) ]
                            [ Ui.eyebrowColor (tr TranslationKey.FinanceLedger) Palette.textMuted []
                              hstack
                                  [ gap 8f; wrap Wrap ]
                                  [ textButton
                                        (tr TranslationKey.FinanceFilterAll)
                                        (state.Finance.LedgerFilter = AllLedgerEntries)
                                        (fun () -> setFilter AllLedgerEntries)
                                    textButton
                                        (tr TranslationKey.LedgerIncome)
                                        (state.Finance.LedgerFilter = IncomeEntries)
                                        (fun () -> setFilter IncomeEntries)
                                    textButton
                                        (tr TranslationKey.LedgerExpense)
                                        (state.Finance.LedgerFilter = ExpenseEntries)
                                        (fun () -> setFilter ExpenseEntries)
                                    textButton
                                        (tr TranslationKey.LedgerCommitment)
                                        (state.Finance.LedgerFilter = CommitmentEntries)
                                        (fun () -> setFilter CommitmentEntries) ]
                              hstack
                                  [ gap 8f; wrap Wrap ]
                                  [ textButton
                                        (tr TranslationKey.FinanceSortNewest)
                                        (state.Finance.LedgerSort = NewestLedgerFirst)
                                        (fun () -> setSort NewestLedgerFirst)
                                    textButton
                                        (tr TranslationKey.FinanceSortOldest)
                                        (state.Finance.LedgerSort = OldestLedgerFirst)
                                        (fun () -> setSort OldestLedgerFirst)
                                    textButton
                                        (tr TranslationKey.FinanceSortLargest)
                                        (state.Finance.LedgerSort = LargestLedgerFirst)
                                        (fun () -> setSort LargestLedgerFirst)
                                    textButton
                                        (tr TranslationKey.FinanceSortSmallest)
                                        (state.Finance.LedgerSort = SmallestLedgerFirst)
                                        (fun () -> setSort SmallestLedgerFirst) ] ]
                        if rows.IsEmpty then
                            Ui.emptyState
                                IconKind.CurrencyDollar
                                (tr TranslationKey.FinanceLedger)
                                (tr TranslationKey.FinanceLedgerEmpty)
                        else
                            vstack [ widthFill ] [ for entry in rows -> ledgerRow state entry dispatch ] ]
                  operationDetail selectedEntries counterpartyOf ]
        | _ -> label (Palette.body 13f Palette.textSub) (tr TranslationKey.NoCareerLoaded) []
