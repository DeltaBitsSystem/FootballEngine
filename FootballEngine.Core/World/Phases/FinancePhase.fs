namespace FootballEngine.World.Phases

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World

module FinancePhase =

    // Only a club with something newly overdue is rewritten. markOverdue hands back the same finance when nothing is
    // due, and rebuilding every club daily allocated the whole club map and invalidated what is cached per club map.
    let private markAllOverdue (gs: GameState) : GameState =
        let operationId = $"overdue:{gs.CurrentDate:yyyyMMdd}"

        let changed =
            gs.Clubs
            |> Map.toList
            |> List.choose (fun (id, club) ->
                let finance =
                    Finance.markOverdue gs.CurrentDate operationId "Due date reached" club.Finance

                if obj.ReferenceEquals(finance, club.Finance) then
                    None
                else
                    Some(id, { club with Finance = finance }))

        match changed with
        | [] -> gs
        | _ ->
            { gs with
                Clubs = changed |> List.fold (fun clubs (id, club) -> Map.add id club clubs) gs.Clubs }

    // Salaries are weekly, so one bill per club on Monday pays what seven daily accruals used to pay, with two
    // ledger entries and two events per club instead of per player per day.
    let private payWeeklyBill
        (idPrefix: string)
        (description: string)
        (counterparty: string)
        (condition: string)
        (amount: Money)
        (clubId: ClubId)
        (gs: GameState)
        : GameState =
        match gs.Clubs |> Map.tryFind clubId with
        | None -> gs
        // The ledger rejects an empty entry, so a club with no contracted salary has nothing to post.
        | Some _ when amount <= Money.zero -> gs
        | Some club ->
            let obligationId = $"{idPrefix}:{int clubId}:{gs.CurrentDate.Date:yyyyMMdd}"

            let obligation =
                { Id = obligationId
                  Counterparty = counterparty
                  Description = description
                  DueDate = gs.CurrentDate
                  Amount = amount
                  Currency = EUR
                  Condition = condition
                  State = ObligationCommitted
                  AccruedAmount = Money.zero
                  PaidAmount = Money.zero }

            let finance =
                club.Finance
                |> Finance.commitObligation
                    gs.CurrentDate
                    ($"{idPrefix}-accrual:{obligationId}")
                    $"{description} accrued"
                    obligation
                |> Result.bind (
                    Finance.settleObligation
                        gs.CurrentDate
                        ($"{idPrefix}-payment:{obligationId}")
                        $"{description} paid"
                        obligationId
                )
                |> Result.defaultValue club.Finance

            { gs with
                Clubs = gs.Clubs |> Map.add clubId { club with Finance = finance } }

    // Income and wages share the Monday, so a club's week is read off one ledger day. The commitment is refreshed
    // after the week's bills, from the same contracts those bills were drawn from.
    let private mondayPostings (config: EconomyConfig) (gs: GameState) : GameState =
        let players = Economy.weeklyPlayerBills gs
        let staff = Economy.weeklyStaffBills gs

        let paidPlayers =
            players
            |> Map.fold
                (fun state clubId amount ->
                    payWeeklyBill "wages" "Player wage" "squad" "Active player contract" amount clubId state)
                (gs |> Economy.creditWeeklyIncome config gs.CurrentDate)

        let paidStaff =
            staff
            |> Map.fold
                (fun state clubId amount ->
                    payWeeklyBill "staff-wages" "Staff wage" "staff" "Active staff contract" amount clubId state)
                paidPlayers

        Economy.weeklyFacilitiesBills config gs
        |> Map.fold
            (fun state clubId amount ->
                payWeeklyBill "facilities" "Facilities" "facilities" "Ground and training upkeep" amount clubId state)
            paidStaff
        |> Economy.refreshWageCommitments

    // Gate receipts follow the fixture's day, not the Monday: a home match credits the home club on the day it is played.
    let private creditMatchdays (config: EconomyConfig) (gs: GameState) : GameState =
        gs.Competitions
        |> Map.values
        |> Seq.collect (fun comp -> comp.Fixtures |> Map.values)
        |> Seq.filter (fun fixture -> fixture.Played && fixture.ScheduledDate.Date = gs.CurrentDate.Date)
        |> Seq.sortBy _.Id
        |> Seq.fold (fun state fixture -> Economy.creditMatchday config gs.CurrentDate fixture state) gs

    let private settle (config: WorldEngineConfig) (gs: GameState) : GameState =
        let marked = markAllOverdue gs
        let today = WorldAgenda.eventsOn config gs gs.CurrentDate

        let paid =
            if WorldAgenda.contains WeekStarts today then
                mondayPostings config.Economy marked
            else
                marked

        let withReceipts = creditMatchdays config.Economy paid

        // Administration reads the month's closing cash, so it runs after the month's postings and before compaction.
        let settled =
            Administration.apply config WorldPulseConfig.defaultWorldPulse withReceipts

        // Compaction is monthly: detail older than the retention window only needs to be folded once a month.
        if WorldAgenda.contains MonthStarts today then
            let cutoff = gs.CurrentDate.AddDays(float (-config.LedgerRetentionDays))

            { settled with
                Clubs =
                    settled.Clubs
                    |> Map.map (fun _ club ->
                        { club with
                            Finance =
                                Finance.compact
                                    cutoff
                                    config.FinanceEventsKept
                                    config.FinanceArchiveMonths
                                    club.Finance }) }
        else
            settled

    let makeWith (config: WorldEngineConfig) : WorldPhase =
        { Tag = Finance
          Run = fun _clock state -> settle config state }

    let make: WorldPhase = makeWith WorldEngineConfig.defaultWorldEngine
