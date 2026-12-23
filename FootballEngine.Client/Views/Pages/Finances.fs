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

    let private fact (titleKey: TranslationKey) (value: string) : Element =
        hstack
            [ widthFill; gap 12f; align Align.Center ]
            [ label (Palette.body 13f Palette.textSub) (tr titleKey) [ flex 1f; textMaxLines 1 ]
              label (Palette.bodyBold 13f Palette.textMain) value [ shrink 0f ] ]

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

    let private obligationRow (gs: GameState) (obligation: FinancialObligation) : Element =
        let stateKey, color = obligationStyle obligation.State

        hstack
            [ widthFill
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
              Badge.color color ((tr stateKey).ToUpperInvariant()) []
              label
                  (Palette.display 20f Palette.textMain)
                  (Formatters.money obligation.Amount)
                  [ width 140f; textAlign TextAlign.Right ] ]

    // About a month of operations: enough to read a trend without becoming an endless list.
    let private ledgerRows = 30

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
              hstack [ width 160f ] [ Badge.color color ((tr direction).ToUpperInvariant()) [] ]
              label (Palette.body 12.5f Palette.textMain) (LedgerText.cause entry.Cause) [ flex 1f; textMaxLines 1 ]
              label
                  (Palette.display 20f Palette.textMain)
                  (Formatters.money entry.Amount)
                  [ width 140f; textAlign TextAlign.Right ] ]

    let private postingRow (heading: string) (postings: LedgerPosting list) : Element =
        vstack
            [ widthFill; gap 4f ]
            [ Label.overline heading [ textColor _.Dim ]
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
            Card.create
                [ widthFill; padding 20f; gap 12f ]
                [ Label.overline (tr TranslationKey.FinanceOperationDetail) [ textColor _.Dim ]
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
                      [ vstack [ flex 1f ] [ postingRow (tr TranslationKey.FinancePostingDebit) entry.Debits ]
                        vstack [ flex 1f ] [ postingRow (tr TranslationKey.FinancePostingCredit) entry.Credits ] ] ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            let club = gs.Clubs[gs.UserClubId]
            let finance = club.Finance
            let forecast = Finance.forecast finance

            let engine =
                (FootballEngine.Core.Match.CareerBalance.forSave (Some state.SaveSettings)).World.Engine

            let dividendReserve =
                let economy = engine.Economy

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
                |> List.truncate ledgerRows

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
                [ PageHeader.create (tr TranslationKey.FinanceTitle) (Some(tr TranslationKey.FinanceSubtitle)) [] []
                  Ui.cards
                      200f
                      [ Stat.tile
                            { Stat.spec (tr TranslationKey.FinanceCash) (Formatters.money finance.Cash) with
                                Icon = Some(UiIcons.glyph IconKind.CurrencyDollar)
                                Detail = Some(tr TranslationKey.FinanceCashSub)
                                ValueSize = Some 26f }
                            []
                        Stat.tile
                            { Stat.spec
                                  (tr TranslationKey.FinanceTransfers)
                                  (Formatters.money (Finance.availableForTransfers finance)) with
                                Icon = Some(UiIcons.glyph IconKind.CurrencyDollar)
                                Detail = Some(tr TranslationKey.FinanceTransfersSub)
                                ValueSize = Some 26f }
                            []
                        Stat.tile
                            { Stat.spec (tr TranslationKey.FinanceWages) (Formatters.money finance.WageCommitment) with
                                Icon = Some(UiIcons.glyph IconKind.CurrencyDollar)
                                Detail = Some(tr TranslationKey.FinanceWagesSub)
                                ValueSize = Some 26f }
                            []
                        Stat.tile
                            { Stat.spec (tr TranslationKey.FinanceForecast) (Formatters.money forecast.ExpectedCash) with
                                Icon = Some(UiIcons.glyph IconKind.CurrencyDollar)
                                Detail = Some(tr TranslationKey.FinanceForecastSub)
                                ValueSize = Some 26f }
                            [] ]
                  Ui.body
                      12.5f
                      Palette.textSub
                      (LedgerText.transferBudgetReason engine club)
                      [ textWrap true; widthFill ]
                  hstack
                      [ widthFill; gap Ui.gutter; align Align.Start ]
                      [ vstack
                            [ flex 1.9f; minWidth 0f ]
                            [ Card.create
                                  [ widthFill ]
                                  [ vstack
                                        [ widthFill
                                          paddingHorizontal 20f
                                          paddingVertical 10f
                                          gap 10f
                                          background (fill Palette.bgElevated) ]
                                        [ Label.overline (tr TranslationKey.FinanceLedger) [ textColor _.Muted ]
                                          hstack
                                              [ gap 8f; wrap Wrap ]
                                              [ Button.toggle
                                                    (state.Finance.LedgerFilter = AllLedgerEntries)
                                                    (tr TranslationKey.FinanceFilterAll)
                                                    [ onClick (fun () -> setFilter AllLedgerEntries) ]
                                                Button.toggle
                                                    (state.Finance.LedgerFilter = IncomeEntries)
                                                    (tr TranslationKey.LedgerIncome)
                                                    [ onClick (fun () -> setFilter IncomeEntries) ]
                                                Button.toggle
                                                    (state.Finance.LedgerFilter = ExpenseEntries)
                                                    (tr TranslationKey.LedgerExpense)
                                                    [ onClick (fun () -> setFilter ExpenseEntries) ]
                                                Button.toggle
                                                    (state.Finance.LedgerFilter = CommitmentEntries)
                                                    (tr TranslationKey.LedgerCommitment)
                                                    [ onClick (fun () -> setFilter CommitmentEntries) ] ]
                                          hstack
                                              [ gap 8f; wrap Wrap ]
                                              [ Button.toggle
                                                    (state.Finance.LedgerSort = NewestLedgerFirst)
                                                    (tr TranslationKey.FinanceSortNewest)
                                                    [ onClick (fun () -> setSort NewestLedgerFirst) ]
                                                Button.toggle
                                                    (state.Finance.LedgerSort = OldestLedgerFirst)
                                                    (tr TranslationKey.FinanceSortOldest)
                                                    [ onClick (fun () -> setSort OldestLedgerFirst) ]
                                                Button.toggle
                                                    (state.Finance.LedgerSort = LargestLedgerFirst)
                                                    (tr TranslationKey.FinanceSortLargest)
                                                    [ onClick (fun () -> setSort LargestLedgerFirst) ]
                                                Button.toggle
                                                    (state.Finance.LedgerSort = SmallestLedgerFirst)
                                                    (tr TranslationKey.FinanceSortSmallest)
                                                    [ onClick (fun () -> setSort SmallestLedgerFirst) ] ] ]
                                    if rows.IsEmpty then
                                        EmptyState.create
                                            (UiIcons.glyph IconKind.CurrencyDollar)
                                            (tr TranslationKey.FinanceLedger)
                                            (tr TranslationKey.FinanceLedgerEmpty)
                                            []
                                    else
                                        vstack [ widthFill ] [ for entry in rows -> ledgerRow state entry dispatch ] ] ]
                        vstack
                            [ flex 1f; minWidth 0f; gap Ui.gutter ]
                            [ if not selectedEntries.IsEmpty then
                                  operationDetail selectedEntries counterpartyOf
                              Card.create
                                  [ widthFill; padding 20f; gap 10f ]
                                  [ Label.overline (tr TranslationKey.FinanceStanding) [ textColor _.Muted ]
                                    fact TranslationKey.FinanceReservations (string finance.Reservations.Length)
                                    fact TranslationKey.FinanceDebt (Formatters.money finance.Debt)
                                    fact TranslationKey.FinanceDividendReserve (Formatters.money dividendReserve)
                                    Ui.body
                                        12f
                                        Palette.textMuted
                                        (Localization.resolve
                                            TranslationKey.FinanceDividendHint
                                            [ "reserve", Formatters.money dividendReserve
                                              "months",
                                              string (
                                                  int (
                                                      System.Math.Round(
                                                          12.0 * engine.Economy.DividendReserveRevenueShare
                                                      )
                                                  )
                                              ) ])
                                        [ textWrap true; widthFill ] ]
                              Card.create
                                  [ widthFill; padding 20f; gap 4f ]
                                  [ Label.overline (tr TranslationKey.FinanceObligationsTitle) [ textColor _.Muted ]
                                    if obligations.IsEmpty then
                                        Ui.body 13f Palette.textMuted (tr TranslationKey.FinanceNoObligations) []
                                    else
                                        yield! obligations |> List.map (obligationRow gs) ] ] ] ]
        | _ -> label (Palette.body 13f Palette.textSub) (tr TranslationKey.NoCareerLoaded) []
