namespace FootballEngine.Core.Tests.Contracts

open FootballEngine
open System
open Expecto
open FootballEngine.Domain
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.World
open FootballEngine.Core.Match

module FinanceTests =
    let private obligation id amount due =
        { Id = id
          Counterparty = LedgerParty.Contractors
          Item = LedgerItem.Infrastructure
          DueDate = due
          Amount = amount
          Currency = EUR
          Condition = "Approved work"
          State = ObligationCommitted
          AccruedAmount = 0m<eur>
          PaidAmount = 0m<eur> }

    // Old and recent operations on both sides of a February 1 cutoff, with one open and one settled bill.
    let private journal () =
        Finance.initial 100_000m<eur>
        |> Finance.recordRevenue
            (DateTime(2026, 1, 10))
            "gate-jan-1"
            (LedgerCause.Received LedgerItem.Matchday)
            LedgerItem.Matchday
            10_000m<eur>
            None
        |> Result.bind (
            Finance.commitObligation
                (DateTime(2026, 1, 12))
                "op-paid"
                (LedgerCause.Accrued LedgerItem.Infrastructure)
                (obligation "paid-jan" 2_000m<eur> (DateTime(2026, 1, 12)))
        )
        |> Result.bind (
            Finance.settleObligation
                (DateTime(2026, 1, 13))
                "op-pay"
                (LedgerCause.Paid LedgerItem.Infrastructure)
                "paid-jan"
        )
        |> Result.bind (
            Finance.commitObligation
                (DateTime(2026, 1, 15))
                "op-open"
                (LedgerCause.Accrued LedgerItem.Infrastructure)
                (obligation "open-jan" 3_000m<eur> (DateTime(2026, 1, 31)))
        )
        |> Result.bind (
            Finance.recordRevenue
                (DateTime(2026, 1, 20))
                "gate-jan-2"
                (LedgerCause.Received LedgerItem.Matchday)
                LedgerItem.Matchday
                5_000m<eur>
                None
        )
        |> Result.bind (
            Finance.recordRevenue
                (DateTime(2026, 3, 5))
                "gate-mar"
                (LedgerCause.Received LedgerItem.Matchday)
                LedgerItem.Matchday
                7_000m<eur>
                None
        )

    let tests =
        testList
            "FootballEngine.Core.Contracts.Finance"
            [ test "ledger entries remain balanced and preserve causal fields" {
                  let finance = Finance.initial 1_000_000m<eur>

                  let result =
                      Finance.recordRevenue
                          (DateTime(2026, 9, 1))
                          "gate-1"
                          (LedgerCause.Received LedgerItem.Matchday)
                          LedgerItem.Matchday
                          25_000m<eur>
                          None
                          finance

                  match result with
                  | Error error -> failtest error
                  | Ok next ->
                      Expect.equal next.Cash 1_025_000m<eur> "cash follows the receipt"
                      Expect.equal next.Ledger.Length 1 "one operation creates one entry"
                      let entry = next.Ledger.Head
                      Expect.equal entry.OperationId "gate-1" "operation remains traceable"

                      Expect.equal
                          (entry.Debits |> List.sumBy _.Amount)
                          (entry.Credits |> List.sumBy _.Amount)
                          "debits equal credits"
              }
              test "reservations reject overcommit and release capacity" {
                  let finance = Finance.initial 100_000m<eur>

                  let first =
                      Finance.reserveTransfer (DateTime(2026, 9, 1)) "offer-1" "player offer" 60_000m<eur> finance

                  let second =
                      first
                      |> Result.bind (
                          Finance.reserveTransfer (DateTime(2026, 9, 1)) "offer-2" "another offer" 10_000m<eur>
                      )

                  Expect.isError second "capacity is not overcommitted"

                  let released =
                      first
                      |> Result.map (Finance.releaseReservation "offer-1")
                      |> Result.defaultValue finance

                  Expect.equal
                      (Finance.availableForTransfers released)
                      finance.TransferBudget
                      "cancelled offers free capacity"
              }
              test "settlement is idempotent and distinguishes obligation states" {
                  let date = DateTime(2026, 9, 1)

                  let result =
                      Finance.initial 100_000m<eur>
                      |> Finance.commitObligation
                          date
                          "op-1"
                          (LedgerCause.Accrued LedgerItem.Infrastructure)
                          (obligation "due-1" 10_000m<eur> date)
                      |> Result.bind (
                          Finance.settleObligation date "op-2" (LedgerCause.Paid LedgerItem.Infrastructure) "due-1"
                      )
                      |> Result.bind (
                          Finance.settleObligation date "op-2" (LedgerCause.Paid LedgerItem.Infrastructure) "due-1"
                      )

                  match result with
                  | Error error -> failtest error
                  | Ok finance ->
                      Expect.equal finance.Cash 90_000m<eur> "payment affects cash once"
                      Expect.equal (finance.Ledger.Length) 2 "accrual and payment are separate entries"
                      Expect.equal finance.Obligations.Head.State ObligationPaid "obligation reaches paid"
                      Expect.isOk (Finance.validate finance) "ledger invariant holds"
              }
              test "forecast exposes outstanding obligations as risk" {
                  let date = DateTime(2026, 9, 1)

                  let finance =
                      Finance.initial 100_000m<eur>
                      |> Finance.commitObligation
                          date
                          "op-1"
                          (LedgerCause.Accrued LedgerItem.Infrastructure)
                          (obligation "due-1" 20_000m<eur> (date.AddDays 10.0))
                      |> Result.defaultValue (Finance.initial 100_000m<eur>)

                  let forecast = Finance.forecast finance
                  Expect.equal forecast.ExpectedCash 80_000m<eur> "forecast reserves future cost"
                  Expect.equal forecast.ExpectedCosts 20_000m<eur> "forecast reports the risk amount"
              }
              test "world day settlement reaches the single finance phase" {
                  let club =
                      { Id = (ClubId 1)
                        Name = "Test Club"
                        Nationality = "ARG"
                        Reputation = 100
                        Squad = []
                        StaffIds = []
                        Finance = Finance.initial 100_000m<eur>
                        Morale = 60
                        BoardObjective = LeagueObjective MidTable
                        CoordinationMemory = CoordinationMemory.defaultMemory
                        ScoutingMemory = Map.empty
                        Kit = None
                        BoardConfidence = 60
                        FansMood = 60
                        RecentResults = []
                        ManagerSince = None
                        Board = { Patience = 50; Ambition = 50 }
                        ObjectiveExpectedRank = 0
                        Kind = Professional
                        PendingPointsDeduction = 0
                        LastAdministration = None
                        AcademyQuality = 1.0
                        AcademyRevealed = false
                        AcademyPlan = AcademyPlan.general
                        Stadium = Stadium.forCapacity 1 12000
                        StadiumProject = None
                        TeamSheet = None
                        Identity = FootballEngine.World.ClubPolicy.neutral IdentityConfig.defaults None
                        Infrastructure = FootballEngine.World.ClubInfrastructure.neutral InfrastructureConfig.defaults }

                  let state =
                      { CurrentDate = DateTime(2026, 9, 1)
                        Rivalries = Map.empty
                        InternationalRecords = Map.empty
                        Situations = []
                        Manager = ManagerCharacter.newcomer
                        Chronicle = Chronicle.empty
                        ManagerMemories = Map.empty
                        Season = 2026
                        TrainingWeeksApplied = 0
                        Clubs = Map [ (ClubId 1), club ]
                        Players = Map.empty
                        Staff = Map.empty
                        Competitions = Map.empty
                        Countries = Map.empty
                        DataLock = TestDataLock.valid
                        UserClubId = (ClubId 1)
                        UserStaffId = (StaffId 0)
                        PrimaryCountry = "ARG"
                        Inbox = []
                        Ids = IdCounters.initial
                        PendingNegotiations = Map.empty
                        Market = MarketState.empty
                        PlayerExperiences = Map.empty
                        TeamEmphasis = EmPossession
                        SeasonHistory = []
                        CareerHistory = []
                        ExecutionSeed = 1UL
                        MatchSeeds = Map.empty
                        News = []
                        PulseProcessed = Set.empty
                        PulseQueues = PulseQueues.empty
                        JobOffers = []
                        UserStudy = []
                        CallUpWord = Map.empty
                        FormerPlayers = Map.empty }

                  let result =
                      WorldScheduler.executeDayWithBalance (
                          BalanceConfig.defaultConfig,
                          RunThroughMatches,
                          WorldClockOps.init (),
                          state
                      )

                  match result with
                  | Error failure -> failtest failure.Message
                  | Ok day ->
                      Expect.equal day.State.CurrentDate (DateTime(2026, 9, 2)) "finance runs inside the day kernel"
                      Expect.equal day.Phases.Length 8 "finance remains part of the ordered phases"
              }
              test "compaction folds old detail into monthly totals and keeps recent detail" {
                  match journal () with
                  | Error error -> failtest error
                  | Ok finance ->
                      let compacted = Finance.compact (DateTime(2026, 2, 1)) 200 240 finance

                      Expect.equal compacted.Cash finance.Cash "compaction never moves cash"
                      Expect.equal compacted.Ledger.Length 1 "only the March receipt is recent"
                      Expect.equal compacted.Ledger.Head.Amount 7_000m<eur> "the recent receipt is untouched"

                      Expect.equal compacted.Archive.Length 1 "January is the only compacted month"
                      let january = compacted.Archive.Head
                      Expect.equal january.Month (DateTime(2026, 1, 1)) "the archive is keyed by month"
                      Expect.equal january.Income 15_000m<eur> "income is the two January receipts"
                      Expect.equal january.Expenses 5_000m<eur> "expenses are the two January commitments"
                      Expect.equal january.Entries 5 "every removed entry is counted, settlements included"

                      Expect.equal
                          (compacted.Obligations |> List.map _.Id)
                          [ "open-jan" ]
                          "a settled bill is dropped but an open bill is kept"

                      Expect.isOk (Finance.validate compacted) "the remaining ledger stays balanced"
              }
              test "compaction with a cutoff before every entry changes nothing" {
                  match journal () with
                  | Error error -> failtest error
                  | Ok finance ->
                      let unchanged = Finance.compact (DateTime(2025, 12, 31)) 200 240 finance
                      Expect.equal unchanged finance "nothing is older than the cutoff"
              }
              test "compaction keeps only the newest events and archived months" {
                  match journal () with
                  | Error error -> failtest error
                  | Ok finance ->
                      Expect.equal finance.Events.Length 3 "the journal records three financial events"
                      let compacted = Finance.compact (DateTime(2026, 4, 1)) 2 1 finance

                      Expect.equal compacted.Events.Length 2 "only the two newest events are kept"
                      Expect.equal compacted.Events.Head finance.Events.Head "the newest event is the one kept"
                      Expect.equal compacted.Archive.Length 1 "only one archived month is kept"
                      Expect.equal compacted.Archive.Head.Month (DateTime(2026, 3, 1)) "the newest month survives"
              } ]
