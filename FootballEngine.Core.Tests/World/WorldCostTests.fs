namespace FootballEngine.Core.Tests.World

open FootballEngine
open System
open Expecto
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.World
open FootballEngine.World.Phases

module WorldCostTests =

    let private player id clubId salary =
        { Id = id
          History = []
          Kin = None
          Name = $"Player {id}"
          Birthday = DateTime(2000, 1, 1)
          Nationality = "ARG"
          Position = ST
          PreferredFoot = Right
          Height = 180
          Weight = 75
          Look = FootballEngine.Domain.PlayerLook.derive LookProfile.neutral (id)
          Physical =
            { Acceleration = 70
              Pace = 70
              Agility = 70
              Balance = 70
              JumpingReach = 70
              Stamina = 70
              Strength = 70 }
          Technical =
            { Finishing = 70
              LongShots = 60
              Dribbling = 60
              BallControl = 60
              Passing = 60
              Crossing = 50
              Tackling = 30
              Marking = 30
              Heading = 60
              FreeKick = 40
              Penalty = 50 }
          Mental =
            { Aggression = 40
              Composure = 70
              Vision = 60
              Positioning = 60
              Bravery = 50
              WorkRate = 60
              Concentration = 60
              Leadership = 30 }
          Goalkeeping =
            { Reflexes = 1
              Handling = 1
              Kicking = 1
              OneOnOne = 1
              AerialReach = 1 }
          Fitness =
            { Condition = 100
              Fatigue = 0
              MatchFitness = 100
              RecentLoad = 0
              Rhythm = 50 }
          Mood =
            { Morale = 70
              Unrest = None
              BenchWeeks = 0
              UnrestWeeks = 0
              TransferListed = false
              ClubListed = false
              RecentEvents = [] }
          Status = Available
          CurrentSkill = 70
          PotentialSkill = 75
          Reputation = 1000
          Affiliation =
            Contracted(
                clubId,
                { Salary = salary
                  ExpiryYear = 2030
                  Clauses = ContractClauses.none }
            )
          TrainingPlan = Perform
          ExperienceModifiers = ExperienceModifiers.defaultModifiers
          SeasonStartSkill = 0 }

    let private world (start: DateTime) (players: Player list) : GameState =
        let club =
            { Id = (ClubId 1)
              Name = "Wage Club"
              Nationality = "ARG"
              Reputation = 100
              Squad = players |> List.map _.Id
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
              // A reputation of 100 starts a club with no facilities, so the week's only bill is its wages.
              Infrastructure = FootballEngine.World.ClubInfrastructure.none }

        { CurrentDate = start
          Rivalries = Map.empty
          InternationalRecords = Map.empty
          Situations = []
          Manager = ManagerCharacter.newcomer
          Chronicle = Chronicle.empty
          ManagerMemories = Map.empty
          Season = start.Year
          TrainingWeeksApplied = 0
          Clubs = Map [ (ClubId 1), club ]
          Players = players |> List.map (fun p -> p.Id, p) |> Map.ofList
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

    /// Runs the finance phase once per day for `days` days, starting on the current date of `gs`.
    let private runDays (days: int) (gs: GameState) : GameState =
        // These cases count the wage bill and the records it leaves; the facilities upkeep is another weekly bill with
        // its own tests in EconomyTests, so it is switched off here to keep the arithmetic about wages alone.
        let engine = WorldEngineConfig.defaults

        let engine =
            { engine with
                Economy =
                    { engine.Economy with
                        FacilitiesRevenueShare = 0.0 } }

        let rules = WorldTestContext.balanceWithEngine engine

        [ 1..days ]
        |> List.fold
            (fun (state: GameState) _ ->
                let today = WorldAgenda.eventsOn engine state state.CurrentDate
                let settled = FinancePhase.run (WorldContext.create rules today state) state

                { settled with
                    CurrentDate = settled.CurrentDate.AddDays 1.0 })
            gs

    let private clubOf (gs: GameState) = gs.Clubs[(ClubId 1)].Finance

    // The club is in no league, so it takes the deepest broadcast rate; reputation 100 sets its sponsorship.
    let private weeklyIncome =
        let economy = EconomyConfig.defaults
        List.last economy.BroadcastPerWeek + economy.SponsorPerReputationPerWeek * 100m

    let tests =
        testList
            "FootballEngine.Core.World.Cost"
            [ test "a Monday bills each club one weekly wage for its whole squad" {
                  let start = DateTime(2026, 11, 23)
                  Expect.equal start.DayOfWeek DayOfWeek.Monday "the window starts on a Monday"

                  let after =
                      world
                          start
                          [ player (PlayerId 1) (ClubId 1) 700m<eur>
                            player (PlayerId 2) (ClubId 1) 1400m<eur> ]
                      |> runDays 14

                  let finance = clubOf after

                  // Two Mondays in the window, each paying 700 + 1400 once and crediting one week of income.
                  Expect.equal
                      finance.Cash
                      (100_000m<eur> + 2m * weeklyIncome - 2m * 2_100m<eur>)
                      "two weekly bills are paid and two weeks of income are credited"

                  Expect.equal finance.Obligations.Length 2 "one obligation per Monday, not one per player per day"
              }
              test "a week without a Monday pays no wages" {
                  let start = DateTime(2026, 11, 24)
                  Expect.equal start.DayOfWeek DayOfWeek.Tuesday "the window starts on a Tuesday"

                  let after =
                      world
                          start
                          [ player (PlayerId 1) (ClubId 1) 700m<eur>
                            player (PlayerId 2) (ClubId 1) 1400m<eur> ]
                      |> runDays 6

                  let finance = clubOf after

                  Expect.equal finance.Cash 100_000m<eur> "no Monday means no wage"
                  Expect.isEmpty finance.Obligations "nothing is owed"
              }
              test "the finance record stays bounded over a long career" {
                  let start = DateTime(2026, 11, 23)

                  let after =
                      world
                          start
                          [ player (PlayerId 1) (ClubId 1) 700m<eur>
                            player (PlayerId 2) (ClubId 1) 1400m<eur> ]
                      |> runDays 400

                  let finance = clubOf after

                  // Compaction runs on the 1st of each month and keeps LedgerRetentionDays before that date. A retained
                  // record is therefore at most retention + 31 days old. A window of L days holds at most
                  // (L - 1) / 7 + 1 Mondays, and each Monday leaves one obligation plus four ledger entries: the wage's
                  // accrual and payment, and the week's broadcast and sponsorship credits.
                  let retention = WorldEngineConfig.defaults.LedgerRetentionDays
                  let windowDays = retention + 31
                  let mondays = (windowDays - 1) / 7 + 1
                  let bound = 5 * mondays

                  Expect.isLessThanOrEqual
                      (finance.Ledger.Length + finance.Obligations.Length)
                      bound
                      "records retained after 400 days fit the retention window, not the career length"

                  // Mondays from offset 0 through offset 399 of the run: 58 weekly bills of 2,100 and 58 weeks of income.
                  let paid = 58m * 2_100m<eur>
                  let earned = 58m * weeklyIncome

                  Expect.equal
                      finance.Cash
                      (100_000m<eur> + earned - paid)
                      "cash still reflects every weekly bill and every week of income"

                  let archivedExpenses = finance.Archive |> List.sumBy _.Expenses

                  let recentExpenses =
                      finance.Ledger
                      |> List.filter (fun e ->
                          e.Debits
                          |> List.exists (fun p ->
                              match p.Account with
                              | ExpenseAccount _ -> true
                              | _ -> false))
                      |> List.sumBy _.Amount

                  Expect.isNonEmpty finance.Archive "old months are folded into totals, not dropped"

                  Expect.equal
                      (archivedExpenses + recentExpenses)
                      paid
                      "compaction keeps every wage in the archive or the recent ledger"
              } ]
