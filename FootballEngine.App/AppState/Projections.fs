namespace FootballEngine

open FootballEngine

open System
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Routing

module CareerProjections =
    type FixtureStatus =
        | Played
        | Scheduled
        | Unresolved

    type FixtureProjection =
        { MatchId: MatchId
          CompetitionId: CompetitionId
          CompetitionName: string
          Round: Round option
          Date: DateTime
          HomeClubId: ClubId
          AwayClubId: ClubId
          HomeName: string option
          AwayName: string option
          Status: FixtureStatus
          HomeScore: int option
          AwayScore: int option
          Events: FootballEngine.Core.Match.MatchEvent list }

    type ResultOutcome =
        | Won
        | Drew
        | Lost
        | ScoreUnavailable

    type ResultChange =
        | InjuryEvents of count: int
        | MatchEvents of count: int
        | NoRecordedChange

    type RecentResultProjection =
        { Fixture: FixtureProjection
          Outcome: ResultOutcome
          Change: ResultChange }

    type StandingProjection =
        { Position: int
          Total: int
          Standing: LeagueStanding }

    type ClubPulse =
        { Morale: int
          AvailablePlayers: int
          UnavailablePlayers: int
          TotalPlayers: int
          TransferBudget: Money
          WageBudget: Money
          WageCommitment: Money }

    type DecisionSubject =
        | InboxDecision of InboxMessage
        | ObligationDecision of FinancialObligation
        | FixtureDecision of FixtureProjection

    type DecisionProjection =
        { Key: string
          Priority: int
          Subject: DecisionSubject
          Deadline: DateTime option
          Cost: Money option
          Route: Route }

    type LedgerDirection =
        | Income
        | Expense
        | Commitment

    type LedgerProjection =
        { Entry: LedgerEntry
          Direction: LedgerDirection }

    type CashFlowProjection =
        { Date: DateTime
          Income: Money
          Expenses: Money
          Commitments: Money }

    type FinanceHealth =
        | Healthy
        | Watch
        | ActionRequired

    type FinanceProjection =
        { Finance: ClubFinance
          AvailableForTransfers: Money
          ActiveObligations: FinancialObligation list
          Forecast: CashForecast
          Health: FinanceHealth
          Ledger: LedgerProjection list
          Flow: CashFlowProjection list }

    type FinanceOperationProjection =
        | LedgerOperation of LedgerProjection
        | ObligationOperation of FinancialObligation
        | ReservationOperation of Reservation
        | OperationNotFound of string

    let private clubName (gs: GameState) (clubId: ClubId) : string option =
        gs.Clubs |> Map.tryFind clubId |> Option.map _.Name

    let private fixtureStatus (currentDate: DateTime) (fixture: MatchFixture) =
        if fixture.Played then
            Played
        elif fixture.ScheduledDate.Date < currentDate.Date then
            Unresolved
        else
            Scheduled

    let allFixtures (gs: GameState) : FixtureProjection list =
        gs.Competitions
        |> Map.toList
        |> List.collect (fun (competitionId, competition) ->
            competition.Fixtures
            |> Map.toList
            |> List.map (fun (matchId, fixture) ->
                { MatchId = matchId
                  CompetitionId = competitionId
                  CompetitionName = competition.Name
                  Round = fixture.Round
                  Date = fixture.ScheduledDate
                  HomeClubId = fixture.HomeClubId
                  AwayClubId = fixture.AwayClubId
                  HomeName = clubName gs fixture.HomeClubId
                  AwayName = clubName gs fixture.AwayClubId
                  Status = fixtureStatus gs.CurrentDate fixture
                  HomeScore = fixture.HomeScore
                  AwayScore = fixture.AwayScore
                  Events = fixture.Events }))
        |> List.sortBy (fun fixture -> fixture.Date, fixture.MatchId)

    let userStanding (competitionId: CompetitionId) (gs: GameState) : StandingProjection option =
        gs.Competitions
        |> Map.tryFind competitionId
        |> Option.bind (fun competition ->
            competition
            |> Competition.rankedStandings
            |> List.indexed
            |> List.tryFind (fun (_, (clubId, standing)) -> clubId = gs.UserClubId && standing.Played > 0)
            |> Option.map (fun (index, (_, standing)) ->
                { Position = index + 1
                  Total = competition.ClubIds.Length
                  Standing = standing }))

    let ledgerDirection (entry: LedgerEntry) : LedgerDirection =
        if entry.Debits |> List.exists (fun posting -> posting.Account = CashAccount) then
            Income
        elif entry.Credits |> List.exists (fun posting -> posting.Account = CashAccount) then
            Expense
        else
            Commitment

    let allLedgerRows (finance: ClubFinance) : LedgerProjection list =
        finance.Ledger
        |> List.map (fun entry ->
            { Entry = entry
              Direction = ledgerDirection entry })

    let ledgerRows
        (finance: ClubFinance)
        (filter: FinanceLedgerFilter)
        (sort: FinanceLedgerSort)
        : LedgerProjection list =
        let matches row =
            match filter, row.Direction with
            | AllLedgerEntries, _ -> true
            | IncomeEntries, Income -> true
            | ExpenseEntries, Expense -> true
            | CommitmentEntries, Commitment -> true
            | _ -> false

        let rows = allLedgerRows finance |> List.filter matches

        match sort with
        | NewestLedgerFirst -> rows |> List.sortByDescending (fun row -> row.Entry.Date, row.Entry.Id)
        | OldestLedgerFirst -> rows |> List.sortBy (fun row -> row.Entry.Date, row.Entry.Id)
        | LargestLedgerFirst ->
            rows
            |> List.sortByDescending (fun row -> row.Entry.Amount, row.Entry.Date, row.Entry.Id)
        | SmallestLedgerFirst -> rows |> List.sortBy (fun row -> row.Entry.Amount, row.Entry.Date, row.Entry.Id)
