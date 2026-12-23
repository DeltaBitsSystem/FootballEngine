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
                let finance = Finance.markOverdue gs.CurrentDate operationId club.Finance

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
        (item: LedgerItem)
        (counterparty: LedgerParty)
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
                  Item = item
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
                    (LedgerCause.Accrued item)
                    obligation
                |> Result.bind (
                    Finance.settleObligation
                        gs.CurrentDate
                        ($"{idPrefix}-payment:{obligationId}")
                        (LedgerCause.Paid item)
                        obligationId
                )
                |> Result.defaultValue club.Finance

            { gs with
                Clubs = gs.Clubs |> Map.add clubId { club with Finance = finance } }

    // Income and wages share the Monday, so a club's week is read off one ledger day. The commitment is refreshed
    // after the week's bills, from the same contracts those bills were drawn from.
    let private mondayPostings
        (config: EconomyConfig)
        (infrastructure: InfrastructureConfig)
        (gs: GameState)
        : GameState =
        let players = Economy.weeklyPlayerBills gs
        let staff = Economy.weeklyStaffBills gs

        let paidPlayers =
            players
            |> Map.fold
                (fun state clubId amount ->
                    payWeeklyBill
                        "wages"
                        LedgerItem.PlayerWages
                        LedgerParty.Squad
                        "Active player contract"
                        amount
                        clubId
                        state)
                (gs |> Economy.creditWeeklyIncome config gs.CurrentDate)

        let paidStaff =
            staff
            |> Map.fold
                (fun state clubId amount ->
                    payWeeklyBill
                        "staff-wages"
                        LedgerItem.StaffWages
                        LedgerParty.Staff
                        "Active staff contract"
                        amount
                        clubId
                        state)
                paidPlayers

        Economy.weeklyFacilitiesBills config infrastructure gs
        |> Map.fold
            (fun state clubId amount ->
                payWeeklyBill
                    "facilities"
                    LedgerItem.Facilities
                    LedgerParty.Grounds
                    "Ground and training upkeep"
                    amount
                    clubId
                    state)
            paidStaff
        |> Economy.refreshWageCommitments

    /// The gates of today's matches that are over and that `counts` accepts. Receipts follow the fixture's day, not the
    /// Monday. Whoever plays a match after the day's money was settled has to call this for it: on the days the user
    /// plays, every other club played behind him and none was paid its gate, so his rivals ran out of money.
    let creditGates
        (config: EconomyConfig)
        (rivalry: RivalryConfig)
        (counts: MatchId -> bool)
        (gs: GameState)
        : GameState =
        gs.Competitions
        |> Map.values
        |> Seq.collect (fun comp -> comp.Fixtures |> Map.values)
        |> Seq.filter (fun fixture ->
            fixture.Played
            && fixture.ScheduledDate.Date = gs.CurrentDate.Date
            && counts fixture.Id)
        |> Seq.sortBy _.Id
        |> Seq.fold (fun state fixture -> Economy.creditMatchday config rivalry gs.CurrentDate fixture state) gs

    /// Hands over the works due today and tells the user when they are his own.
    let private openStadiums (gs: GameState) : GameState =
        let opened =
            gs.Clubs
            |> Map.toList
            |> List.choose (fun (id, club) ->
                match club.StadiumProject, StadiumWorks.openOn gs.CurrentDate club with
                | Some project, Some ready -> Some(id, project, ready)
                | _ -> None)

        (gs, opened)
        ||> List.fold (fun state (id, project, ready) ->
            let next =
                { state with
                    Clubs = state.Clubs |> Map.add id ready }

            if GameState.managedClub state = Some id then
                let message =
                    Inbox.create
                        state.CurrentDate
                        (InboxContent.StadiumOpened(id, project.Work, Stadium.capacity ready.Stadium))
                        InboxMessageCategory.BoardUpdate
                        false

                GameState.addInboxMessage message next
            else
                next)

    /// The day's money: overdue marks, the Monday postings, the day's gates, administration and the monthly compaction.
    let run (ctx: WorldContext) (gs: GameState) : GameState =
        let config = ctx.Engine
        let marked = markAllOverdue gs
        let today = ctx.DayEvents

        let paid =
            if WorldAgenda.contains WeekStarts today then
                mondayPostings config.Economy config.Infrastructure marked
            else
                marked

        // The day's gates are counted in the old ground: works open once its last match is over.
        let withReceipts =
            creditGates config.Economy config.Rivalry (fun _ -> true) paid |> openStadiums

        // Administration reads the month's closing cash, so it runs after the month's postings and before compaction.
        let settled = Administration.apply config ctx.Pulse withReceipts

        // Compaction is monthly: detail older than the retention window only needs to be folded once a month.
        if WorldAgenda.contains MonthStarts today then
            let cutoff = gs.CurrentDate.AddDays(float (-config.LedgerRetentionDays))

            // Control is reviewed on the month's closing cash, after administration has rescued whom it rescues; a
            // club then builds what its budget allows, unless an embargo bars it from spending at all.
            let reviewed (club: Club) =
                match club.Kind with
                | ClubKind.Professional ->
                    let controlled = FinanceControl.review config.FinanceControl gs.CurrentDate club

                    if FinanceControl.embargoed controlled.Finance then
                        controlled
                    else
                        let built = ClubInfrastructure.build config.Infrastructure gs.CurrentDate controlled

                        // The user's ground is the user's decision; every other club follows its crowd.
                        if GameState.managedClub gs = Some club.Id then
                            built
                        else
                            StadiumWorks.buildForCrowd
                                config.Stadium
                                (Economy.ordinaryCrowd config.Economy built.Reputation)
                                gs.CurrentDate
                                built
                | ClubKind.NationalTeam _ -> club

            { settled with
                Clubs =
                    settled.Clubs
                    |> Map.map (fun _ club -> reviewed club)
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
