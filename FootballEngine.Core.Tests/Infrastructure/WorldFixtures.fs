namespace FootballEngine.Core.Tests.Infrastructure

open FootballEngine

open System
open FootballEngine.Domain

/// Hand-built world pieces for tests of the career world: a plain player, a plain club and a state that holds them, with
/// nothing generated, so a test sees only what it sets.
module WorldFixtures =

    let mkPlayer (id: int) (clubId: ClubId) (position: Position) (skill: int) (salary: Money) : Player =
        { Id = PlayerId id
          History = []
          Kin = None
          Name = $"Player {id}"
          Birthday = DateTime(1996, 1, 1)
          Nationality = "ARG"
          Position = position
          PreferredFoot = Right
          Height = 180
          Weight = 75
          Look = FootballEngine.Domain.PlayerLook.derive LookProfile.neutral (PlayerId id)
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
          CurrentSkill = skill
          PotentialSkill = skill
          Reputation = 1000
          Affiliation =
            (if clubId = (ClubId 0) then
                 FreeAgent
             else
                 Contracted(
                     clubId,
                     { Salary = salary
                       ExpiryYear = 2028
                       Clauses = ContractClauses.none }
                 ))
          TrainingPlan = Perform
          ExperienceModifiers = ExperienceModifiers.defaultModifiers
          SeasonStartSkill = skill }

    let mkClub (id: ClubId) (reputation: int) (cash: Money) (players: PlayerId list) : Club =
        { Id = id
          Name = $"Club {id}"
          Nationality = "ARG"
          Reputation = reputation
          Squad = players
          StaffIds = []
          Finance =
            { Finance.initial cash with
                TransferBudget = 30_000_000m<eur>
                WageBudget = 1_000_000_000m<eur> }
          Morale = 70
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

    let mkState
        (date: DateTime)
        (clubs: Club list)
        (players: Player list)
        (staff: Staff list)
        (negotiations: Negotiation list)
        : GameState =
        { CurrentDate = date
          Rivalries = Map.empty
          InternationalRecords = Map.empty
          Situations = []
          Manager = ManagerCharacter.newcomer
          Chronicle = Chronicle.empty
          ManagerMemories = Map.empty
          Season = date.Year
          TrainingWeeksApplied = 0
          Clubs = clubs |> List.map (fun c -> c.Id, c) |> Map.ofList
          Players = players |> List.map (fun p -> p.Id, p) |> Map.ofList
          Staff = staff |> List.map (fun s -> s.Id, s) |> Map.ofList
          Competitions = Map.empty
          Countries = Map.empty
          DataLock = TestDataLock.valid
          UserClubId = (ClubId -1)
          UserStaffId = (StaffId 0)
          PrimaryCountry = "ARG"
          Inbox = []
          Ids =
            { IdCounters.initial with
                Negotiation = 100 }
          PendingNegotiations = negotiations |> List.map (fun n -> n.Id, n) |> Map.ofList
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

    let negotiation
        (id: int)
        (buyer: ClubId)
        (seller: ClubId)
        (pid: PlayerId)
        (stage: NegotiationStage)
        (deadline: DateTime)
        =
        { Id = NegotiationId id
          BuyerClubId = buyer
          SellerClubId = seller
          PlayerId = pid
          Stage = stage
          Deadline = deadline
          MaxFee = None
          BidsClose = None
          Refusals = 0 }

    /// A move weighed with no squads on either side: the minutes term is zero, so only wage and reputation decide.
    let move (buyer: Club) (current: Club) : TransferNegotiation.PlayerMove =
        { Buyer = buyer
          BuyerSquad = []
          Rapport = 0.0
          Current = Some current
          CurrentSquad = [] }
