namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.World
open FootballEngine.World.Phases
open FootballEngine.World.Pulse

// The reference values restate the formulas from the economy design in their own code, so a faulty helper in Economy
// cannot agree with itself. Where a value is a default the test reads it from EconomyConfig.defaults.
module EconomyTests =

    let private config = EconomyConfig.defaults

    let private settleDay (gs: GameState) =
        FinancePhase.run (WorldTestContext.onAgendaDay gs) gs

    let private monday =
        Seq.initInfinite (fun i -> WorldGenerationTests.startDate.Date.AddDays(float i))
        |> Seq.find (fun d -> d.DayOfWeek = DayOfWeek.Monday)

    let private generated () =
        WorldGenerationTests.generate 0xEC0UL []

    let private firstClub (gs: GameState) =
        gs.Clubs |> Map.toSeq |> Seq.head |> snd

    let private levelEntry (values: Money list) (level: int) = values[min level (values.Length - 1)]

    // The staff and facilities bills come out of the wage share before the players' budget, so every budget below is
    // read net of them.
    let private annualStaff (gs: GameState) (clubId: ClubId) : Money =
        let staff =
            gs.Staff.Values
            |> Seq.sumBy (fun staff ->
                match staff.Contract with
                | Some contract when contract.ClubId = clubId -> contract.Salary
                | _ -> 0m<eur>)

        let facilities =
            Economy.weeklyFacilitiesBills config InfrastructureConfig.defaults gs
            |> Map.tryFind clubId
            |> Option.defaultValue 0m<eur>

        52m * (staff + facilities)

    let private referenceCapacity (reputation: int) = 8000.0 + 6.0 * float reputation

    let private referenceTicket (reputation: int) : Money =
        20m<eur> + 0.006m<eur> * decimal reputation

    let private referenceFill (home: int) (away: int) (mood: int) (cup: bool) =
        let raw =
            0.70
            + 0.25 * float (mood - 50) / 50.0
            + 0.10 * float (away - home) / 10000.0
            + (if cup then 0.05 else 0.0)

        Math.Clamp(raw, 0.25, 1.0)

    let private referenceGate (home: int) (away: int) (mood: int) (cup: bool) : Money =
        let seats =
            Math.Round(referenceCapacity home * referenceFill home away mood cup, MidpointRounding.AwayFromZero)

        decimal seats * referenceTicket home

    let private levelOf (gs: GameState) (clubId: ClubId) =
        Economy.leagueIndex gs
        |> Map.tryFind clubId
        |> Option.map fst
        |> Option.defaultValue Int32.MaxValue

    let private entriesFor (account: LedgerItem) (clubId: ClubId) (gs: GameState) =
        gs.Clubs[clubId].Finance.Ledger
        |> List.filter (fun entry -> entry.Credits |> List.exists (fun p -> p.Account = RevenueAccount account))

    let private payFromCash (date: DateTime) (id: string) (amount: Money) (finance: ClubFinance) : ClubFinance =
        let obligation =
            { Id = id
              Counterparty = LedgerParty.Contractors
              Item = LedgerItem.Infrastructure
              DueDate = date
              Amount = amount
              Currency = EUR
              Condition = "test"
              State = ObligationCommitted
              AccruedAmount = 0m<eur>
              PaidAmount = 0m<eur> }

        Finance.commitObligation date $"{id}-commit" (LedgerCause.Accrued LedgerItem.Infrastructure) obligation finance
        |> Result.bind (Finance.settleObligation date $"{id}-settle" (LedgerCause.Paid LedgerItem.Infrastructure) id)
        |> Result.defaultValue finance

    let private crisisClubs (candidates: NewsCandidate list) =
        candidates
        |> List.choose (fun (kind, _, _, _, _) ->
            match kind with
            | NewsKind.FinancialCrisis clubId -> Some clubId
            | _ -> None)

    let gateTests =
        testList
            "gate receipts"
            [ testCase "grow with the home club's reputation"
              <| fun _ ->
                  let small =
                      Economy.gateReceipts config RivalryConfig.defaults 100_000 3000 3000 50 false false

                  let large =
                      Economy.gateReceipts config RivalryConfig.defaults 100_000 6000 6000 50 false false

                  Expect.isGreaterThan large small "a bigger club sells more seats at a higher price"

              testCase "grow with the fans' mood, all else equal"
              <| fun _ ->
                  let sullen =
                      Economy.gateReceipts config RivalryConfig.defaults 100_000 6000 6000 20 false false

                  let euphoric =
                      Economy.gateReceipts config RivalryConfig.defaults 100_000 6000 6000 90 false false

                  Expect.isGreaterThan euphoric sullen "a euphoric crowd fills more of the stadium"

              testCase "match the stated formula at the base fill"
              <| fun _ ->
                  Expect.equal
                      (Economy.gateReceipts config RivalryConfig.defaults 100_000 6000 6000 50 false false)
                      (referenceGate 6000 6000 50 false)
                      "neutral mood and equal sides leave the base fill"

              testCase "never sell more than the stadium holds"
              <| fun _ ->
                  let packed =
                      { config with
                          FillBase = 0.95
                          FillFansWeight = 0.5
                          FillRivalWeight = 0.5 }

                  Expect.equal
                      (Economy.attendance packed RivalryConfig.defaults 100_000 500 9999 100 true false)
                      (int (Math.Round(referenceCapacity 500, MidpointRounding.AwayFromZero)))
                      "a full house is the capacity, however strong the fans"

              testCase "never sell a seat that is not there"
              <| fun _ ->
                  let sold =
                      Economy.attendance config RivalryConfig.defaults 12_000 6000 6000 50 false false

                  Expect.equal sold 12_000 "a small ground turns the rest of the crowd away"

              testCase "never sell fewer than the fill floor"
              <| fun _ ->
                  let empty = { config with FillBase = 0.10 }

                  Expect.equal
                      (Economy.attendance empty RivalryConfig.defaults 100_000 6000 6000 50 false false)
                      (int (Math.Round(referenceCapacity 6000 * config.FillMin, MidpointRounding.AwayFromZero)))
                      "a club never plays to less than the floor share of its seats" ]

    let private weeklyTests =
        testList
            "weekly income"
            [ testCase "a Monday credits broadcast and sponsorship exactly once, a Tuesday nothing"
              <| fun _ ->
                  let start = generated ()
                  let club = firstClub start
                  let level = levelOf start club.Id

                  let onMonday = settleDay { start with CurrentDate = monday }

                  let broadcast = entriesFor LedgerItem.Broadcast club.Id onMonday
                  let sponsorship = entriesFor LedgerItem.Sponsorship club.Id onMonday

                  Expect.hasLength broadcast 1 "one broadcast entry is posted on the Monday"
                  Expect.hasLength sponsorship 1 "one sponsorship entry is posted on the Monday"

                  Expect.equal
                      broadcast.Head.Amount
                      (levelEntry config.BroadcastPerWeek level)
                      "broadcast is the weekly rate of the club's league level"

                  Expect.equal
                      sponsorship.Head.Amount
                      (config.SponsorPerReputationPerWeek * decimal club.Reputation)
                      "sponsorship scales with reputation"

                  let onTuesday =
                      settleDay
                          { onMonday with
                              CurrentDate = monday.AddDays 1.0 }

                  Expect.hasLength (entriesFor LedgerItem.Broadcast club.Id onTuesday) 1 "a Tuesday adds no broadcast"

                  Expect.hasLength
                      (entriesFor LedgerItem.Sponsorship club.Id onTuesday)
                      1
                      "a Tuesday adds no sponsorship"

              testCase "a played home fixture credits the gate to the home club only"
              <| fun _ ->
                  let start = generated ()

                  let compId, fixture =
                      start.Competitions
                      |> Map.toSeq
                      |> Seq.collect (fun (cid, comp) -> comp.Fixtures |> Map.toSeq |> Seq.map (fun (_, f) -> cid, f))
                      |> Seq.find (fun (_, f) -> not f.Played)

                  let played =
                      { fixture with
                          Played = true
                          HomeScore = Some 2
                          AwayScore = Some 1
                          ScheduledDate = monday }

                  let comp = start.Competitions[compId]

                  let withResult =
                      { start with
                          CurrentDate = monday
                          Competitions =
                              start.Competitions
                              |> Map.add
                                  compId
                                  { comp with
                                      Fixtures = comp.Fixtures |> Map.add fixture.Id played } }

                  let after = settleDay withResult
                  let home = withResult.Clubs[fixture.HomeClubId]
                  let away = withResult.Clubs[fixture.AwayClubId]

                  let gate = entriesFor LedgerItem.Matchday home.Id after

                  Expect.hasLength gate 1 "the home club receives one gate entry"

                  Expect.equal
                      gate.Head.Amount
                      (referenceGate home.Reputation away.Reputation home.FansMood false)
                      "the gate follows the stated fill and ticket formula"

                  Expect.isEmpty
                      (entriesFor LedgerItem.Matchday away.Id after)
                      "the visiting club takes nothing at the gate"

              testCase
                  "a Monday bills each professional club a fifty-second of its facilities share and its levels' upkeep, a Tuesday nothing"
              <| fun _ ->
                  let start = generated ()
                  let club = firstClub start

                  let facilitiesDebits (gs: GameState) =
                      gs.Clubs[club.Id].Finance.Ledger
                      |> List.collect _.Debits
                      |> List.filter (fun p -> p.Account = ExpenseAccount LedgerItem.Facilities)
                      |> List.sumBy _.Amount

                  let reference =
                      Money.ofDecimal (
                          Decimal.Round(
                              Money.toDecimal (
                                  Economy.expectedAnnualRevenue config start club.Id
                                  * decimal config.FacilitiesRevenueShare
                              )
                              / 52m,
                              2
                          )
                      )
                      // Every facility level is kept up through the same weekly bill.
                      + FootballEngine.World.ClubInfrastructure.weeklyUpkeep InfrastructureConfig.defaults club

                  let onMonday = settleDay { start with CurrentDate = monday }

                  let onTuesday =
                      settleDay
                          { onMonday with
                              CurrentDate = monday.AddDays 1.0 }

                  Expect.isGreaterThan reference 0m<eur> "the club has facilities to pay for"
                  Expect.equal (facilitiesDebits onMonday) reference "the Monday posts one week of upkeep"
                  Expect.equal (facilitiesDebits onTuesday) reference "a Tuesday posts no upkeep"

              testCase "only professional clubs have a facilities bill"
              <| fun _ ->
                  let start = generated ()
                  let bills = Economy.weeklyFacilitiesBills config InfrastructureConfig.defaults start

                  Expect.isNonEmpty bills "the generated world bills its clubs"

                  for clubId in bills.Keys do
                      Expect.equal start.Clubs[clubId].Kind ClubKind.Professional "a billed club is professional" ]

    let private budgetTests =
        testList
            "season budgets"
            [ testCase "follow the formula on a club with a known league, reputation and cash"
              <| fun _ ->
                  let start = generated ()
                  let clubId = (firstClub start).Id

                  let club =
                      { start.Clubs[clubId] with
                          Reputation = 6000
                          // A neutral board: ambition 50 budgets exactly the plan, so the formula is read without the risk policy.
                          Board =
                              { start.Clubs[clubId].Board with
                                  Ambition = 50 }
                          Finance =
                              { start.Clubs[clubId].Finance with
                                  Cash = 40_000_000m<eur>
                                  // With no shirt deal the sponsorship is read at the reputation's rate, as the formula
                                  // below writes it; a running deal's fixed value is tested with the deals.
                                  Sponsor = None
                                  BoardPolicy =
                                      { start.Clubs[clubId].Finance.BoardPolicy with
                                          MinimumCashReserve = 2_000_000m<eur> } } }

                  let gs =
                      { start with
                          Clubs = start.Clubs |> Map.add clubId club }

                  let budgeted =
                      (Economy.resetBudgets config InfrastructureConfig.defaults IdentityConfig.defaults gs)
                          .Clubs[clubId]
                          .Finance

                  let level, size =
                      gs.Competitions.Values
                      |> Seq.tryPick (fun comp ->
                          match comp.Type with
                          | NationalLeague(LeagueLevel l, _) when
                              comp.Season = gs.Season && List.contains clubId comp.ClubIds
                              ->
                              Some(l, comp.ClubIds.Length)
                          | _ -> None)
                      |> Option.defaultValue (Int32.MaxValue, 0)

                  let broadcast = levelEntry config.BroadcastPerWeek level
                  let sponsor = config.SponsorPerReputationPerWeek * 6000m
                  let gate = referenceGate 6000 6000 50 false

                  let merit =
                      levelEntry config.MeritBase level
                      + decimal (size / 2) * levelEntry config.MeritPerPositionAbove level

                  // A league of `size` clubs gives size - 1 home matches, and the cups add their estimate on top.
                  let homeMatches = decimal (size - 1 + config.CupHomeMatchesEstimate)
                  let expected = 52m * (broadcast + sponsor) + homeMatches * gate + merit

                  // The ratio is read from the config, so the test checks the formula and not a number that was retuned.
                  let ratio = decimal config.WageRevenueRatio

                  // Cash above the reserve (40M against 2M) also funds the wage budget, by the surplus share.
                  let surplusWage =
                      decimal config.SurplusWageShare * (40_000_000m<eur> - 2_000_000m<eur>)

                  Expect.isTrue
                      (abs (budgeted.WageBudget - (expected * ratio - annualStaff gs clubId + surplusWage)) < 0.01m<eur>)
                      $"wage budget is {ratio} of expected income plus the surplus share {expected}, was {budgeted.WageBudget}"

                  Expect.isTrue
                      (abs (budgeted.TransferBudget - (40_000_000m<eur> - 2_000_000m<eur>) * 0.6m) < 0.01m<eur>)
                      "transfer budget is 60% of the cash above the reserve"

                  Expect.isTrue
                      (abs (
                          budgeted.BoardPolicy.MaximumDebt
                          - expected * decimal config.DebtLimitRevenueShare
                      ) < 1m<eur>)
                      "the debt limit is the configured share of expected income"

                  let weeklyPlayers =
                      gs.Players.Values
                      |> Seq.sumBy (fun p ->
                          match p.Affiliation with
                          | Contracted(cid, contract) when cid = clubId -> contract.Salary
                          | _ -> 0m<eur>)

                  Expect.equal budgeted.WageCommitment (52m * weeklyPlayers) "commitment is the annual contract bill"

              testCase "a club with surplus cash gets a higher wage budget than an identical club without it"
              <| fun _ ->
                  let start = generated ()
                  let clubId = (firstClub start).Id

                  let withCash (cash: Money) =
                      { start with
                          Clubs =
                              start.Clubs
                              |> Map.add
                                  clubId
                                  { start.Clubs[clubId] with
                                      Reputation = 6000
                                      // A neutral board: ambition 50 budgets exactly the plan, so the formula is read without the risk policy.
                                      Board =
                                          { start.Clubs[clubId].Board with
                                              Ambition = 50 }
                                      Finance =
                                          { start.Clubs[clubId].Finance with
                                              Cash = cash
                                              BoardPolicy =
                                                  { start.Clubs[clubId].Finance.BoardPolicy with
                                                      MinimumCashReserve = 2_000_000m<eur> } } } }

                  let rich =
                      (Economy.resetBudgets
                          config
                          InfrastructureConfig.defaults
                          IdentityConfig.defaults
                          (withCash 40_000_000m<eur>))
                          .Clubs[clubId]
                          .Finance.WageBudget

                  let poor =
                      (Economy.resetBudgets
                          config
                          InfrastructureConfig.defaults
                          IdentityConfig.defaults
                          (withCash 2_000_000m<eur>))
                          .Clubs[clubId]
                          .Finance.WageBudget

                  Expect.isGreaterThan rich poor "the surplus adds to the wage budget"

                  Expect.isTrue
                      (abs (rich - poor - decimal config.SurplusWageShare * 38_000_000m<eur>) < 0.01m<eur>)
                      "the difference is exactly the surplus share of the cash above the reserve"

              testCase "a club at or below its reserve gets exactly the revenue-based wage budget"
              <| fun _ ->
                  let start = generated ()
                  let clubId = (firstClub start).Id

                  let below =
                      { start with
                          Clubs =
                              start.Clubs
                              |> Map.add
                                  clubId
                                  { start.Clubs[clubId] with
                                      Reputation = 6000
                                      // A neutral board: ambition 50 budgets exactly the plan, so the formula is read without the risk policy.
                                      Board =
                                          { start.Clubs[clubId].Board with
                                              Ambition = 50 }
                                      Finance =
                                          { start.Clubs[clubId].Finance with
                                              Cash = 1_000_000m<eur>
                                              BoardPolicy =
                                                  { start.Clubs[clubId].Finance.BoardPolicy with
                                                      MinimumCashReserve = 2_000_000m<eur> } } } }

                  let budget =
                      (Economy.resetBudgets config InfrastructureConfig.defaults IdentityConfig.defaults below)
                          .Clubs[clubId]
                          .Finance.WageBudget

                  let expected = Economy.expectedAnnualRevenue config below clubId

                  Expect.isTrue
                      (abs (budget - (expected * decimal config.WageRevenueRatio - annualStaff below clubId)) < 0.01m<eur>)
                      "no surplus is drawn when the cash is under the reserve"

              testCase
                  "a club in crisis plans its wage bill 15% lower and has no surplus to add; a healthy twin has both"
              <| fun _ ->
                  let start = generated ()
                  let clubId = (firstClub start).Id

                  let withCash (cash: Money) =
                      { start with
                          Clubs =
                              start.Clubs
                              |> Map.add
                                  clubId
                                  { start.Clubs[clubId] with
                                      Reputation = 6000
                                      // A neutral board: ambition 50 budgets exactly the plan, so the formula is read without the risk policy.
                                      Board =
                                          { start.Clubs[clubId].Board with
                                              Ambition = 50 }
                                      Finance =
                                          { start.Clubs[clubId].Finance with
                                              Cash = cash
                                              BoardPolicy =
                                                  { start.Clubs[clubId].Finance.BoardPolicy with
                                                      MinimumCashReserve = 2_000_000m<eur> } } } }

                  let healthy = withCash 40_000_000m<eur>
                  let crisis = withCash -1_000_000_000m<eur>
                  let expected = Economy.expectedAnnualRevenue config healthy clubId

                  let revenueBudget =
                      expected * decimal config.WageRevenueRatio - annualStaff healthy clubId

                  let healthyBudget =
                      (Economy.resetBudgets config InfrastructureConfig.defaults IdentityConfig.defaults healthy)
                          .Clubs[clubId]
                          .Finance.WageBudget

                  let crisisBudget =
                      (Economy.resetBudgets config InfrastructureConfig.defaults IdentityConfig.defaults crisis)
                          .Clubs[clubId]
                          .Finance.WageBudget

                  Expect.isTrue
                      (abs (
                          healthyBudget
                          - (revenueBudget + decimal config.SurplusWageShare * 38_000_000m<eur>)
                      ) < 0.01m<eur>)
                      "the healthy twin gets its revenue budget and its surplus"

                  Expect.isTrue
                      (abs (crisisBudget - revenueBudget * decimal config.CrisisWageCut) < 0.01m<eur>)
                      "the club in crisis gets the revenue budget, cut, and no surplus"

                  Expect.isLessThan crisisBudget healthyBudget "the crisis budget is below the healthy one"

              testCase
                  "an ambitious board budgets above its plan and a cautious one below; a board in crisis never above"
              <| fun _ ->
                  let start = generated ()
                  let clubId = (firstClub start).Id

                  let budgetWith (ambition: int) (cash: Money) =
                      let gs =
                          { start with
                              Clubs =
                                  start.Clubs
                                  |> Map.add
                                      clubId
                                      { start.Clubs[clubId] with
                                          Board =
                                              { start.Clubs[clubId].Board with
                                                  Ambition = ambition }
                                          Finance =
                                              { start.Clubs[clubId].Finance with
                                                  Cash = cash
                                                  BoardPolicy =
                                                      { start.Clubs[clubId].Finance.BoardPolicy with
                                                          MinimumCashReserve = cash } } } }

                      (Economy.resetBudgets config InfrastructureConfig.defaults IdentityConfig.defaults gs)
                          .Clubs[clubId]
                          .Finance.WageBudget

                  let plan =
                      Economy.expectedAnnualRevenue config start clubId
                      * decimal config.WageRevenueRatio
                      - annualStaff start clubId

                  let near (expected: Money) (actual: Money) = abs (actual - expected) < 0.01m<eur>

                  Expect.isTrue
                      (near (plan * decimal (1.0 + config.AmbitionWageSpan)) (budgetWith 100 0m<eur>))
                      "ambition 100 budgets the span above the plan"

                  Expect.isTrue
                      (near (plan * decimal (1.0 - config.AmbitionWageSpan)) (budgetWith 0 0m<eur>))
                      "ambition 0 budgets the span below the plan"

                  Expect.isTrue (near plan (budgetWith 50 0m<eur>)) "ambition 50 budgets the plan"

                  let crisisCash = -1_000_000_000m<eur>

                  Expect.isTrue
                      (near (plan * decimal config.CrisisWageCut) (budgetWith 100 crisisCash))
                      "an ambitious board in crisis gets no more than the cut plan"

                  Expect.isTrue
                      (near
                          (plan * decimal config.CrisisWageCut * decimal (1.0 - config.AmbitionWageSpan))
                          (budgetWith 0 crisisCash))
                      "a cautious board in crisis cuts below the cut plan" ]

    let private crisisTests =
        testList
            "financial crisis"
            [ testCase "is entered only when cash passes the board's debt limit"
              <| fun _ ->
                  let finance limit cash =
                      { Finance.initial 0m<eur> with
                          Cash = cash
                          BoardPolicy =
                              { (Finance.initial 0m<eur>).BoardPolicy with
                                  MaximumDebt = limit } }

                  Expect.isFalse
                      (Finance.inCrisis (finance 50_000_000m<eur> -40_000_000m<eur>))
                      "debt inside the limit is not a crisis"

                  Expect.isTrue
                      (Finance.inCrisis (finance 50_000_000m<eur> -60_000_000m<eur>))
                      "debt past the limit is a crisis"

              testCase "is announced once, on the Monday it begins"
              <| fun _ ->
                  let start = generated ()
                  let clubId = (firstClub start).Id
                  let limit = 50_000_000m<eur>

                  let baseFinance =
                      { Finance.initial 0m<eur> with
                          BoardPolicy =
                              { (Finance.initial 0m<eur>).BoardPolicy with
                                  MaximumDebt = limit } }

                  let sunday = monday.AddDays -1.0

                  let finance =
                      baseFinance
                      |> payFromCash sunday "sunday-bill" 40_000_000m<eur>
                      |> payFromCash monday "monday-bill" 60_000_000m<eur>

                  let club =
                      { start.Clubs[clubId] with
                          Finance = finance
                          BoardConfidence = 60 }

                  let gs =
                      { start with
                          CurrentDate = monday
                          Clubs = start.Clubs |> Map.add clubId club }

                  let afterMonday, candidates = Pressure.financialCrisis config monday gs
                  Expect.equal (crisisClubs candidates) [ clubId ] "the Monday the debt passes the limit is announced"

                  Expect.equal
                      afterMonday.Clubs[clubId].BoardConfidence
                      (60 - config.CrisisConfidencePenalty)
                      "the board loses confidence when the crisis begins"

                  let nextMonday, repeated =
                      Pressure.financialCrisis config (monday.AddDays 7.0) afterMonday

                  Expect.isEmpty (crisisClubs repeated) "a club still in crisis a week later is not announced again"

                  Expect.equal
                      nextMonday.Clubs[clubId].BoardConfidence
                      (60 - config.CrisisConfidencePenalty)
                      "confidence is not docked again"

                  let _, tuesday = Pressure.financialCrisis config (monday.AddDays 1.0) gs
                  Expect.isEmpty (crisisClubs tuesday) "only a Monday starts a crisis announcement" ]

    let private wageRoomTests =
        testList
            "wage room"
            [ testCase "is measured against a year of wages, so twelve weeks of room is not enough"
              <| fun _ ->
                  let start = generated ()
                  let clubId = (firstClub start).Id

                  let club =
                      { start.Clubs[clubId] with
                          Finance =
                              { start.Clubs[clubId].Finance with
                                  TransferBudget = 100_000_000m<eur>
                                  WageBudget = 3_000_000m<eur>
                                  WageCommitment = 0m<eur> } }

                  // 52 weeks of 50k is 2.6M, inside the 3M budget; 100k a week needs 5.2M, which twelve weeks of room hides.
                  Expect.isTrue
                      (TransferNegotiation.canAfford club 0m<eur> 50_000m<eur>)
                      "a salary that fits a year is accepted"

                  Expect.isFalse
                      (TransferNegotiation.canAfford club 0m<eur> 100_000m<eur>)
                      "a salary that fits twelve weeks but not a year is refused" ]

    let private configTests =
        testList
            "economy configuration"
            [ testCase "the shipped economy passes its own validation"
              <| fun _ -> Expect.isEmpty (EconomyConfig.validate config) "defaults are valid"

              testCase "a fill base below its floor is rejected"
              <| fun _ ->
                  let errors = EconomyConfig.validate { config with FillBase = 0.10 }

                  Expect.exists errors (fun e -> e.Contains "FillBase") "the rule names the field"

              testCase "insolvency is half a year of wages in the red"
              <| fun _ ->
                  Expect.equal
                      WorldEngineConfig.defaults.InsolvencyWageYears
                      0.5
                      "a year is too late once income exists"

              testCase "a crisis line at or past insolvency is rejected"
              <| fun _ ->
                  let engine = WorldEngineConfig.defaults
                  let insolvencyShare = engine.InsolvencyWageYears * engine.Economy.WageRevenueRatio

                  let errors =
                      WorldEngineConfig.validate
                          { engine with
                              Economy =
                                  { engine.Economy with
                                      DebtLimitRevenueShare = insolvencyShare } }

                  Expect.isEmpty (WorldEngineConfig.validate engine) "the shipped crisis line comes before insolvency"
                  Expect.exists errors (fun e -> e.Contains "DebtLimitRevenueShare") "the rule names the field" ]

    let dividendTests =
        let dividendReserve (gs: GameState) (clubId: ClubId) =
            Money.ofDecimal (
                Math.Round(
                    Money.toDecimal (Economy.expectedAnnualRevenue config gs clubId)
                    * decimal config.DividendReserveRevenueShare,
                    2
                )
            )

        let withCash (cash: Money) (clubId: ClubId) (gs: GameState) =
            { gs with
                Clubs =
                    gs.Clubs
                    |> Map.add
                        clubId
                        { gs.Clubs[clubId] with
                            Finance =
                                { gs.Clubs[clubId].Finance with
                                    Cash = cash
                                    BoardPolicy =
                                        { gs.Clubs[clubId].Finance.BoardPolicy with
                                            MinimumCashReserve = 0m<eur> } } } }

        testList
            "dividends"
            [ testCase "the owners take half of the cash above the reserve they leave the club"
              <| fun _ ->
                  let start = generated ()
                  let clubId = (firstClub start).Id
                  let reserve = dividendReserve start clubId
                  let gs = start |> withCash (reserve + 40_000_000m<eur>) clubId
                  let paid = Economy.payDividends config gs

                  Expect.equal
                      paid.Clubs[clubId].Finance.Cash
                      (reserve + 20_000_000m<eur>)
                      "half of the 40M above the reserve leaves the club"

                  Expect.isTrue
                      (paid.Clubs[clubId].Finance.Ledger
                       |> List.exists (fun entry ->
                           entry.Debits
                           |> List.exists (fun p -> p.Account = ExpenseAccount LedgerItem.Dividend)))
                      "the dividend is a line on the club's accounts"

              testCase "a club with no more than the reserve keeps all of it"
              <| fun _ ->
                  let start = generated ()
                  let clubId = (firstClub start).Id
                  let reserve = dividendReserve start clubId
                  let gs = start |> withCash reserve clubId
                  let paid = Economy.payDividends config gs

                  Expect.equal paid.Clubs[clubId].Finance.Cash reserve "no dividend at the reserve" ]

    let relegationTests =
        testList
            "relegation clause"
            [ testCase "a relegated club's contracts fall by the clause; a club that stays keeps them"
              <| fun _ ->
                  let before = generated ()
                  let leagues = Economy.leagueIndex before

                  let top, stays =
                      let atTop =
                          leagues
                          |> Map.toList
                          |> List.filter (fun (_, (level, _)) -> level = 0)
                          |> List.map fst

                      atTop[0], atTop[1]

                  // The test world has one level, so the next season's index gets a second-level league holding only
                  // the relegated club, copied from the top flight.
                  let topId, topComp =
                      before.Competitions
                      |> Map.toList
                      |> List.find (fun (_, comp) ->
                          match comp.Type with
                          | NationalLeague(LeagueLevel 0, _) -> comp.Season = before.Season
                          | _ -> false)

                  let lower =
                      match topComp.Type with
                      | NationalLeague(_, country) ->
                          { topComp with
                              Type = NationalLeague(LeagueLevel 1, country)
                              ClubIds = [ top ] }
                      | _ -> topComp

                  let newId = (before.Competitions |> Map.keys |> Seq.max) + 1<competitionId>

                  let after =
                      { before with
                          Competitions =
                              before.Competitions
                              |> Map.add
                                  topId
                                  { topComp with
                                      ClubIds = topComp.ClubIds |> List.filter ((<>) top) }
                              |> Map.add newId lower }

                  let cut = Economy.applyRelegationClauses config before after

                  let salaries clubId (gs: GameState) =
                      gs.Players.Values
                      |> Seq.choose (fun p ->
                          match p.Affiliation with
                          | Contracted(c, contract) when c = clubId -> Some(p.Id, contract.Salary)
                          | _ -> None)
                      |> Map.ofSeq

                  let keep = 1m - decimal config.RelegationWageCut

                  Expect.isNonEmpty (salaries top before |> Map.toList) "the relegated club has contracts"

                  let cutSalaries = salaries top cut

                  for KeyValue(pid, salary) in salaries top before do
                      Expect.equal
                          cutSalaries[pid]
                          (Money.ofDecimal (Decimal.Round(Money.toDecimal salary * keep, 2)))
                          "the wage falls by the clause"

                  Expect.equal (salaries stays cut) (salaries stays before) "a club that stays keeps its wages" ]

    let renewalTests =
        // It pays the going wage, so the figures are read without a club's own level.
        let employer =
            { firstClub (generated ()) with
                Finance = Finance.initial 10_000_000m<eur> }

        let player skill salary =
            let p = (generated ()).Players |> Map.toSeq |> Seq.map snd |> Seq.head
            { p with CurrentSkill = skill }, salary

        testList
            "renewal wages"
            [ testCase "an underpaid player renews at the wage his skill commands"
              <| fun _ ->
                  let p, current = player 120 1_000m<eur>

                  Expect.equal
                      (ContractRules.renewalSalary 1.1 employer current p)
                      (Player.playerSalary 120)
                      "the market wage, since a raise on the old wage falls short of it"

              testCase "a fairly paid player renews with a raise"
              <| fun _ ->
                  let market = Player.playerSalary 120
                  let p, current = player 120 market

                  Expect.equal
                      (ContractRules.renewalSalary 1.1 employer current p)
                      (1.1m * market)
                      "a tenth over his wage"

              testCase "a declining veteran renews at most a raise over the wage his skill commands now"
              <| fun _ ->
                  let market = Player.playerSalary 90
                  let p, current = player 90 (3m * market)

                  Expect.equal
                      (ContractRules.renewalSalary 1.1 employer current p)
                      (1.1m * market)
                      "the pay of his prime does not carry into the new deal" ]

    let tests =
        testList
            "FootballEngine.Core.World.Economy"
            [ gateTests
              weeklyTests
              budgetTests
              crisisTests
              wageRoomTests
              configTests
              dividendTests
              relegationTests
              renewalTests ]
