namespace FootballEngine.Domain

open FootballEngine

open System

type Currency = EUR

/// A club facility the infrastructure budget can raise.
[<RequireQualifiedAccess>]
type Facility =
    | Academy
    | Training
    | Scouting

/// What money moves for. The ledger records the category; the client names it in the career's language.
[<RequireQualifiedAccess>]
type LedgerItem =
    | PlayerWages
    | StaffWages
    | Facilities
    | Scouting
    | TransferFee
    /// What a player without a club is paid to sign.
    | SigningFee
    | SellOn
    | Matchday
    | Broadcast
    | Sponsorship
    | CompetitionPrize
    | OwnerCapital
    | Dividend
    | Infrastructure

/// Why a ledger line was posted.
[<RequireQualifiedAccess>]
type LedgerCause =
    /// A bill is owed: the expense is booked against payables.
    | Accrued of LedgerItem
    /// Cash leaves the club.
    | Paid of LedgerItem
    /// Cash comes in.
    | Received of LedgerItem
    /// A facility is raised to this level.
    | Construction of Facility * level: int
    /// Works on the home ground, or a new one.
    | StadiumWorks of StadiumWork

/// Who is on the other side of a ledger line.
[<RequireQualifiedAccess>]
type LedgerParty =
    | Club of ClubId
    | Squad
    | Staff
    | Grounds
    | ScoutingDepartment
    | Contractors
    | Owners

type FinancialAccount =
    | CashAccount
    | TransferBudgetAccount
    | WageBudgetAccount
    | ExpenseAccount of LedgerItem
    | RevenueAccount of LedgerItem
    | PayablesAccount

type LedgerPosting =
    { Account: FinancialAccount
      Amount: Money }

type LedgerEntry =
    { Id: uint64
      Date: DateTime
      OperationId: string
      Cause: LedgerCause
      Debits: LedgerPosting list
      Credits: LedgerPosting list
      Amount: Money
      Currency: Currency
      Counterparty: LedgerParty option }

type ObligationState =
    | ObligationCommitted
    | ObligationAccrued
    | ObligationPaid
    | ObligationOverdue
    | ObligationCancelled

type FinancialObligation =
    { Id: string
      Counterparty: LedgerParty
      Item: LedgerItem
      DueDate: DateTime
      Amount: Money
      Currency: Currency
      Condition: string
      State: ObligationState
      AccruedAmount: Money
      PaidAmount: Money }

type Reservation =
    { Id: string
      Reason: string
      Amount: Money
      CreatedOn: DateTime }

/// The stage of financial control a club in debt is under. Each stage keeps the restrictions of the ones before it:
/// an alert is a warning, a wage cap freezes the wage bill, an embargo bars new registrations.
[<RequireQualifiedAccess>]
type FinancialControl =
    | Clear
    | Alert
    | WageCap
    | Embargo

/// A shirt deal: what it pays a year, and the last season it pays.
type SponsorDeal = { AnnualValue: Money; LastSeason: int }

type BoardPolicy =
    { MaximumDebt: Money
      MinimumCashReserve: Money
      TransferApprovalLimit: Money
      WageApprovalLimit: Money }

type CashForecast =
    { HorizonDays: int
      ExpectedCash: Money
      ExpectedIncome: Money
      ExpectedCosts: Money
      Risks: string list }

type FinancialEvent =
    | BudgetApproved of operationId: string
    | ObligationCreated of obligationId: string * operationId: string * cause: LedgerCause
    | PaymentSettled of obligationId: string * operationId: string * cause: LedgerCause
    | PaymentOverdue of obligationId: string * operationId: string
    | FacilityBuilt of facility: Facility * level: int * operationId: string
    | ControlChanged of stage: FinancialControl * operationId: string

type FinanceMonth =
    { Month: DateTime
      Income: Money
      Expenses: Money
      Entries: int }

/// What the board releases for one season: transfer fees, yearly wages, and upkeep and growth of the club's
/// infrastructure (academy, training ground, scouting network).
[<Struct>]
type SeasonBudget =
    { Transfers: Money
      Wages: Money
      Infrastructure: Money }

type ClubFinance =
    {
        Cash: Money
        TransferBudget: Money
        WageBudget: Money
        /// What the season's budget set aside for infrastructure and has not spent yet.
        InfrastructureBudget: Money
        WageCommitment: Money
        /// What the club pays over the going wage for a player's skill, set with the season's budget: a rich club is
        /// asked for more and a poor one pays less.
        WageScale: float
        Debt: Money
        Reservations: Reservation list
        Obligations: FinancialObligation list
        Ledger: LedgerEntry list
        Events: FinancialEvent list
        Archive: FinanceMonth list
        /// The stage of financial control the club is under, read at each month's start.
        Control: FinancialControl
        /// The club's running shirt deal; None until the first one is signed.
        Sponsor: SponsorDeal option
        Forecast: CashForecast
        BoardPolicy: BoardPolicy
        NextLedgerId: uint64
    }

module Finance =

    let private roundMoney (amount: Money) : Money =
        Money.ofDecimal (Decimal.Round(Money.toDecimal amount, 2, MidpointRounding.ToEven))

    let initial (cash: Money) =
        let transfer = roundMoney (cash * 0.65m)
        let wage = roundMoney (cash - transfer)

        { Cash = roundMoney cash
          TransferBudget = transfer
          WageBudget = wage
          InfrastructureBudget = Money.zero
          WageCommitment = Money.zero
          WageScale = 1.0
          Debt = Money.zero
          Reservations = []
          Obligations = []
          Ledger = []
          Events = []
          Archive = []
          Control = FinancialControl.Clear
          Sponsor = None
          Forecast =
            { HorizonDays = 30
              ExpectedCash = roundMoney cash
              ExpectedIncome = Money.zero
              ExpectedCosts = Money.zero
              Risks = [] }
          BoardPolicy =
            { MaximumDebt = cash * 0.25m
              MinimumCashReserve = cash * 0.05m
              TransferApprovalLimit = transfer
              WageApprovalLimit = wage }
          NextLedgerId = 1UL }

    let availableForTransfers finance =
        finance.TransferBudget - (finance.Reservations |> List.sumBy _.Amount)

    let availableCash finance =
        finance.Cash - finance.BoardPolicy.MinimumCashReserve

    // Contract salaries and wage budgets are compared in one unit: a year of weekly pay.
    let weeksPerYear = 52m

    let annualWage (weekly: Money) = weekly * weeksPerYear

    // Debt beyond the board's limit is a crisis; the limit itself is set from expected income at season start.
    let inCrisis (finance: ClubFinance) =
        finance.Cash < -finance.BoardPolicy.MaximumDebt

    let private total (postings: LedgerPosting list) : Money =
        postings |> List.sumBy _.Amount |> roundMoney

    let private post
        date
        operationId
        cause
        counterparty
        (debits: LedgerPosting list)
        (credits: LedgerPosting list)
        (finance: ClubFinance)
        =
        let debitTotal, creditTotal = total debits, total credits

        if debitTotal <= Money.zero || debitTotal <> creditTotal then
            Error "Ledger entry is not balanced"
        else
            let cashDebit =
                debits |> List.filter (fun p -> p.Account = CashAccount) |> List.sumBy _.Amount

            let cashCredit =
                credits |> List.filter (fun p -> p.Account = CashAccount) |> List.sumBy _.Amount

            let entry =
                { Id = finance.NextLedgerId
                  Date = date
                  OperationId = operationId
                  Cause = cause
                  Debits = debits
                  Credits = credits
                  Amount = debitTotal
                  Currency = EUR
                  Counterparty = counterparty }

            Ok
                { finance with
                    Cash = roundMoney (finance.Cash + cashDebit - cashCredit)
                    Ledger = entry :: finance.Ledger
                    NextLedgerId = finance.NextLedgerId + 1UL }

    let approveBudget operationId (budget: SeasonBudget) finance =
        if
            budget.Transfers < Money.zero
            || budget.Wages < Money.zero
            || budget.Infrastructure < Money.zero
        then
            Error "Budget authorization cannot be negative"
        else
            Ok
                { finance with
                    TransferBudget = roundMoney budget.Transfers
                    WageBudget = roundMoney budget.Wages
                    InfrastructureBudget = roundMoney budget.Infrastructure
                    BoardPolicy =
                        { finance.BoardPolicy with
                            TransferApprovalLimit = budget.Transfers
                            WageApprovalLimit = budget.Wages }
                    Events = BudgetApproved operationId :: finance.Events }

    let reserveTransfer date reservationId reason amount finance =
        if amount <= Money.zero then
            Error "Reservation amount must be positive"
        elif availableForTransfers finance < amount then
            Error "Transfer capacity is already committed"
        else
            Ok
                { finance with
                    Reservations =
                        { Id = reservationId
                          Reason = reason
                          Amount = roundMoney amount
                          CreatedOn = date }
                        :: finance.Reservations }

    let releaseReservation reservationId finance =
        { finance with
            Reservations = finance.Reservations |> List.filter (fun r -> r.Id <> reservationId) }

    let commitObligation date operationId reason (obligation: FinancialObligation) (finance: ClubFinance) =
        if
            finance.Obligations
            |> List.exists (fun o -> o.Id = obligation.Id && o.State <> ObligationCancelled)
        then
            Error "Obligation already exists"
        else
            post
                date
                operationId
                reason
                (Some obligation.Counterparty)
                [ { Account = ExpenseAccount obligation.Item
                    Amount = obligation.Amount } ]
                [ { Account = PayablesAccount
                    Amount = obligation.Amount } ]
                finance
            |> Result.map (fun next ->
                { next with
                    Obligations =
                        { obligation with
                            State = ObligationCommitted
                            AccruedAmount = obligation.Amount }
                        :: next.Obligations
                    Events = ObligationCreated(obligation.Id, operationId, reason) :: next.Events })

    let settleObligation date operationId reason obligationId (finance: ClubFinance) =
        match finance.Obligations |> List.tryFind (fun o -> o.Id = obligationId) with
        | None -> Error "Obligation not found"
        | Some obligation when obligation.State = ObligationPaid -> Ok finance
        | Some obligation when obligation.State = ObligationCancelled -> Error "Obligation is cancelled"
        | Some obligation ->
            post
                date
                operationId
                reason
                (Some obligation.Counterparty)
                [ { Account = PayablesAccount
                    Amount = obligation.Amount } ]
                [ { Account = CashAccount
                    Amount = obligation.Amount } ]
                finance
            |> Result.map (fun next ->
                { next with
                    Obligations =
                        next.Obligations
                        |> List.map (fun o ->
                            if o.Id = obligationId then
                                { o with
                                    State = ObligationPaid
                                    PaidAmount = o.Amount }
                            else
                                o)
                    Events = PaymentSettled(obligationId, operationId, reason) :: next.Events })

    let markOverdue (date: DateTime) operationId (finance: ClubFinance) =
        let overdue =
            finance.Obligations
            |> List.filter (fun o ->
                o.DueDate.Date < date.Date
                && o.State <> ObligationPaid
                && o.State <> ObligationCancelled
                && o.State <> ObligationOverdue)

        let next =
            overdue
            |> List.fold
                (fun f o ->
                    { f with
                        Obligations =
                            f.Obligations
                            |> List.map (fun x ->
                                if x.Id = o.Id then
                                    { x with State = ObligationOverdue }
                                else
                                    x)
                        Events = PaymentOverdue(o.Id, operationId) :: f.Events })
                finance

        next

    /// Money paid out at once, with no obligation before it: a debit on the expense account against cash.
    let recordExpense date operationId reason account amount counterparty finance =
        post
            date
            operationId
            reason
            counterparty
            [ { Account = ExpenseAccount account
                Amount = amount } ]
            [ { Account = CashAccount
                Amount = amount } ]
            finance

    let recordRevenue date operationId reason account amount counterparty finance =
        post
            date
            operationId
            reason
            counterparty
            [ { Account = CashAccount
                Amount = amount } ]
            [ { Account = RevenueAccount account
                Amount = amount } ]
            finance

    let forecast finance =
        let outstanding =
            finance.Obligations
            |> List.filter (fun (o: FinancialObligation) -> o.State <> ObligationPaid && o.State <> ObligationCancelled)
            |> List.sumBy _.Amount

        { finance.Forecast with
            ExpectedCash = roundMoney (finance.Cash - outstanding)
            ExpectedCosts = outstanding }

    let private hasAccount (predicate: FinancialAccount -> bool) (postings: LedgerPosting list) =
        postings |> List.exists (fun p -> predicate p.Account)

    let private isRevenue account =
        match account with
        | RevenueAccount _ -> true
        | _ -> false

    let private isExpense account =
        match account with
        | ExpenseAccount _ -> true
        | _ -> false

    // Open bills keep their obligation because they can still be settled; only settled ones are compacted.
    let compact (cutoff: DateTime) (eventsKept: int) (archiveMonths: int) (finance: ClubFinance) : ClubFinance =
        let cutoffDay = cutoff.Date

        let old, recent =
            finance.Ledger |> List.partition (fun e -> e.Date.Date < cutoffDay)

        // Settlements move cash between payables and cash, so they count as entries without income or expense.
        let folded =
            old
            |> List.groupBy (fun e -> DateTime(e.Date.Year, e.Date.Month, 1))
            |> List.map (fun (month, entries) ->
                { Month = month
                  Income =
                    entries
                    |> List.filter (fun e -> hasAccount isRevenue e.Credits)
                    |> List.sumBy _.Amount
                  Expenses =
                    entries
                    |> List.filter (fun e -> hasAccount isExpense e.Debits)
                    |> List.sumBy _.Amount
                  Entries = entries.Length })

        // Compaction runs monthly, so a month can be folded in several passes; merging by month keeps it one record.
        let archive =
            (folded @ finance.Archive)
            |> List.groupBy _.Month
            |> List.map (fun (month, rows) ->
                { Month = month
                  Income = rows |> List.sumBy _.Income
                  Expenses = rows |> List.sumBy _.Expenses
                  Entries = rows |> List.sumBy _.Entries })
            |> List.sortByDescending _.Month
            |> List.truncate archiveMonths

        { finance with
            Ledger = recent
            Obligations =
                finance.Obligations
                |> List.filter (fun o ->
                    not (
                        (o.State = ObligationPaid || o.State = ObligationCancelled)
                        && o.DueDate.Date < cutoffDay
                    ))
            Events = List.truncate eventsKept finance.Events
            Archive = archive }

    let validate finance =
        let invalid =
            finance.Ledger
            |> List.tryFind (fun (e: LedgerEntry) -> total e.Debits <> total e.Credits || e.Amount <> total e.Debits)

        match invalid with
        | Some _ -> Error "Ledger contains an unbalanced entry"
        | None -> Ok finance
