namespace FootballEngine.World.Phases

open System
open FootballEngine.Domain
open FootballEngine.World

module FinancePhase =

    let private markAllOverdue (gs: GameState) : GameState =
        let marked =
            gs.Clubs
            |> Map.map (fun _ club ->
                { club with
                    Finance =
                        Finance.markOverdue
                            gs.CurrentDate
                            $"overdue:{gs.CurrentDate:yyyyMMdd}"
                            "Due date reached"
                            club.Finance })

        { gs with Clubs = marked }

    // Salaries are weekly, so one bill per club on Monday pays what seven daily accruals used to pay, with two
    // ledger entries and two events per club instead of per player per day.
    let private weeklyBills (gs: GameState) : Map<ClubId, decimal> =
        gs.Players
        |> Map.fold
            (fun bills _ player ->
                match player.Affiliation with
                | Contracted(clubId, contract) ->
                    bills
                    |> Map.change clubId (fun total -> Some(defaultArg total 0m + contract.Salary))
                | _ -> bills)
            Map.empty

    let private payWeeklyWage (amount: decimal) (clubId: ClubId) (gs: GameState) : GameState =
        match gs.Clubs |> Map.tryFind clubId with
        | None -> gs
        // The ledger rejects an empty entry, so a club with no contracted salary has nothing to post.
        | Some _ when amount <= 0m -> gs
        | Some club ->
            let obligationId = $"wages:{clubId}:{gs.CurrentDate.Date:yyyyMMdd}"

            let obligation =
                { Id = obligationId
                  Counterparty = "squad"
                  Description = "Player wage"
                  DueDate = gs.CurrentDate
                  Amount = amount
                  Currency = EUR
                  Condition = "Active player contract"
                  State = ObligationCommitted
                  AccruedAmount = 0m
                  PaidAmount = 0m }

            let finance =
                club.Finance
                |> Finance.commitObligation
                    gs.CurrentDate
                    ($"wage-accrual:{obligationId}")
                    "Weekly wage accrued"
                    obligation
                |> Result.bind (
                    Finance.settleObligation
                        gs.CurrentDate
                        ($"wage-payment:{obligationId}")
                        "Weekly wage paid"
                        obligationId
                )
                |> Result.defaultValue club.Finance

            { gs with
                Clubs = gs.Clubs |> Map.add clubId { club with Finance = finance } }

    let private settle (config: WorldEngineConfig) (gs: GameState) : GameState =
        let marked = markAllOverdue gs

        let paid =
            if gs.CurrentDate.DayOfWeek = DayOfWeek.Monday then
                weeklyBills gs
                |> Map.fold (fun state clubId amount -> payWeeklyWage amount clubId state) marked
            else
                marked

        // Compaction is monthly: detail older than the retention window only needs to be folded once a month.
        if gs.CurrentDate.Day = 1 then
            let cutoff = gs.CurrentDate.AddDays(float (-config.LedgerRetentionDays))

            { paid with
                Clubs =
                    paid.Clubs
                    |> Map.map (fun _ club ->
                        { club with
                            Finance =
                                Finance.compact
                                    cutoff
                                    config.FinanceEventsKept
                                    config.FinanceArchiveMonths
                                    club.Finance }) }
        else
            paid

    let makeWith (config: WorldEngineConfig) : WorldPhase =
        { Tag = Finance
          Frequency = Daily
          Run = fun _clock state -> settle config state }

    let make: WorldPhase = makeWith WorldEngineConfig.defaultWorldEngine
