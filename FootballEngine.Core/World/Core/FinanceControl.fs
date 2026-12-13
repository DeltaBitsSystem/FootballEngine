namespace FootballEngine.World

open System
open FootballEngine
open FootballEngine.Domain

/// Financial control of clubs in debt, reviewed at each month's start. The debt, as a share of what the board allows,
/// sets the stage: an alert, then a frozen wage bill, then a registration embargo. A stage lifts only once the debt is
/// RecoveryShare under its line. Administration, for a club still insolvent at a month's end, follows its own rule.
module FinanceControl =

    let private rank (stage: FinancialControl) =
        match stage with
        | FinancialControl.Clear -> 0
        | FinancialControl.Alert -> 1
        | FinancialControl.WageCap -> 2
        | FinancialControl.Embargo -> 3

    /// The debt as a share of the most the board allows; 0 for a club in credit or with no allowance.
    let debtShare (finance: ClubFinance) : float =
        let allowed = Money.toFloat finance.BoardPolicy.MaximumDebt

        if allowed <= 0.0 || finance.Cash >= Money.zero then
            0.0
        else
            -(Money.toFloat finance.Cash) / allowed

    /// The stage a club under `current` moves to at a debt share of `share`: up to the highest line the debt has
    /// crossed, down only past the recovery margin of the line it is under.
    let stageFor (config: FinanceControlConfig) (current: FinancialControl) (share: float) : FinancialControl =
        let crossed =
            if share >= config.EmbargoDebtShare then
                FinancialControl.Embargo
            elif share >= config.WageCapDebtShare then
                FinancialControl.WageCap
            elif share >= config.AlertDebtShare then
                FinancialControl.Alert
            else
                FinancialControl.Clear

        let lineOf stage =
            match stage with
            | FinancialControl.Embargo -> config.EmbargoDebtShare
            | FinancialControl.WageCap -> config.WageCapDebtShare
            | FinancialControl.Alert -> config.AlertDebtShare
            | FinancialControl.Clear -> 0.0

        if rank crossed >= rank current then
            crossed
        elif share >= lineOf current * config.RecoveryShare then
            current
        else
            // Recovered past its own line's margin: it falls to the stage its debt now sits in.
            crossed

    /// Whether the club may register no new players.
    let embargoed (finance: ClubFinance) =
        finance.Control = FinancialControl.Embargo

    /// Whether the wage bill of the club is frozen.
    let wageCapped (finance: ClubFinance) =
        rank finance.Control >= rank FinancialControl.WageCap

    let private operationId (clubId: ClubId) (date: DateTime) = $"control:{int clubId}:{date:yyyyMMdd}"

    /// Reviews one club: a stage change is an event on its accounts, and under a wage cap the wage budget is cut to
    /// the bill it already pays, so no raise, renewal or signing can add to it.
    let review (config: FinanceControlConfig) (date: DateTime) (club: Club) : Club =
        let finance = club.Finance
        let stage = stageFor config finance.Control (debtShare finance)

        let events =
            if stage <> finance.Control then
                ControlChanged(stage, operationId club.Id date) :: finance.Events
            else
                finance.Events

        let wageBudget =
            if rank stage >= rank FinancialControl.WageCap then
                min finance.WageBudget finance.WageCommitment
            else
                finance.WageBudget

        { club with
            Finance =
                { finance with
                    Control = stage
                    Events = events
                    WageBudget = wageBudget } }

    /// The stage `club` moved to on `date`, if its review that day changed it.
    let changedOn (date: DateTime) (club: Club) : FinancialControl option =
        let opId = operationId club.Id date

        club.Finance.Events
        |> List.tryPick (function
            | ControlChanged(stage, id) when id = opId -> Some stage
            | _ -> None)

    /// Whether `stage` is stricter than `previous`: a club news is written about.
    let escalates (stage: FinancialControl) (previous: FinancialControl) = rank stage > rank previous
