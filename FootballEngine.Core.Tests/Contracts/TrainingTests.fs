namespace FootballEngine.Core.Tests.Contracts

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.World.Phases
open FootballEngine.World
open FootballEngine.World.Agents
open FootballEngine.World.Supervisors

/// Honest contract tests for the weekly training triangle (develop / freshness /
/// risk). Randomness comes from a shared global stream with no seed control, so
/// every roll-dependent test pins chances to 0.0 or 1.0 and asserts outcomes
/// that hold for any draw; pure helpers are asserted directly.
module TrainingTests =

    let private date = DateTime(2026, 8, 19)

    let private baseTraining =
        FootballEngine.Core.Match.BalanceConfig.defaultConfig.Training

    // All chances zeroed: the only deterministic motion left is batteries.
    let private quiet: FootballEngine.Core.Match.TrainingConfig =
        { baseTraining with
            DevelopRate = 0.0
            PerformRate = 0.0
            DeclineChance = 0.0
            DeclineChancePerYear = 0.0
            DevelopInjuryAdd = 0.0
            BaseInjuryRisk = 0.0
            TiredInjuryScale = 0.0 }

    // A multiplier this large turns any gap into a certain gain whatever the shared stream draws.
    let private forcedGrowth: FootballEngine.Core.Match.TrainingConfig =
        { quiet with
            DevelopRate = 1.0
            AgeMultU18 = 1000.0 }

    let private basePhys =
        { Acceleration = 10
          Pace = 10
          Agility = 10
          Balance = 10
          JumpingReach = 10
          Stamina = 10
          Strength = 10 }

    let private baseTech =
        { Finishing = 10
          LongShots = 10
          Dribbling = 10
          BallControl = 10
          Passing = 10
          Crossing = 10
          Tackling = 10
          Marking = 10
          Heading = 10
          FreeKick = 10
          Penalty = 10 }

    let private baseMental =
        { Aggression = 10
          Composure = 10
          Vision = 10
          Positioning = 10
          Bravery = 10
          WorkRate = 10
          Concentration = 10
          Leadership = 10 }

    let private baseGk =
        { Reflexes = 5
          Handling = 5
          Kicking = 5
          OneOnOne = 5
          AerialReach = 5 }

    let private makePlayer
        (id: PlayerId)
        (pos: Position)
        (age: int)
        (plan: IndividualPlan)
        (condition: int)
        (fitness: int)
        (skill: int)
        (potential: int)
        (status: PlayerStatus)
        (affiliation: PlayerAffiliation)
        : Player =
        { Id = id
          History = []
          Kin = None
          Name = sprintf "Player %d" (int id)
          Birthday = date.AddYears(-age)
          Nationality = "ES"
          Position = pos
          PreferredFoot = Right
          Height = 180
          Weight = 75
          Look = FootballEngine.Domain.PlayerLook.derive LookProfile.neutral (id)
          Physical = basePhys
          Technical = baseTech
          Mental = baseMental
          Goalkeeping = baseGk
          Fitness =
            { Condition = condition
              Fatigue = 0
              MatchFitness = fitness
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
          Status = status
          CurrentSkill = skill
          PotentialSkill = potential
          Reputation = 40
          Affiliation = affiliation
          TrainingPlan = plan
          ExperienceModifiers = ExperienceModifiers.defaultModifiers
          SeasonStartSkill = 0 }

    let private contracted (id: int) pos age plan condition fitness skill potential =
        makePlayer
            (PlayerId id)
            pos
            age
            plan
            condition
            fitness
            skill
            potential
            Available
            (Contracted(
                ClubId(id * 100),
                { Salary = 10000m<eur>
                  ExpiryYear = 2030
                  Clauses = ContractClauses.none }
            ))

    let private makeCoach (id: int) (clubId: ClubId) : Staff =
        { Id = StaffId id
          Name = sprintf "Coach %d" id
          Nationality = "ES"
          Birthday = DateTime(1980, 1, 1)
          Role = HeadCoach
          Attributes =
            { Coaching =
                { Attacking = 10
                  Defending = 10
                  Fitness = 10
                  Goalkeeping = 10
                  Mental = 10
                  SetPieces = 10
                  Tactical = 10
                  Technical = 10
                  WorkingWithYoungsters = 10
                  PreferredFormation = None }
              Scouting =
                { NetworkReach = 10
                  DataAnalysis = 10
                  MarketKnowledge = 10 }
              Medical =
                { Physiotherapy = 10
                  SportsScience = 10 }
              Analysis =
                { PerformanceAnalysis = 10
                  RecruitmentAnalysis = 10 } }
          Knowledge =
            { JudgingPlayerAbility = 10
              JudgingPlayerPotential = 10
              JudgingStaffAbility = 10
              Negotiating = 10
              TacticalKnowledge = 10 }
          Mental =
            { Adaptability = 10
              Determination = 10
              LevelOfDiscipline = 10
              PeopleManagement = 10
              Motivating = 10 }
          CurrentSkill = 60
          PotentialSkill = 60
          Badge = NoneBadge
          Reputation = 100
          Contract =
            Some
                { ClubId = clubId
                  Salary = 10000m<eur>
                  ExpiryYear = 2030 }
          Status = Active
          TrophiesWon = 0
          SeasonsManaged = 0
          Mind = ManagerMind.neutral }

    let private makeClub (id: int) (playerIds: int list) : Club =
        { Id = ClubId id
          Name = sprintf "Club %d" id
          Nationality = "ES"
          Reputation = 50
          Squad = List.map PlayerId playerIds
          StaffIds = []
          Finance = Finance.initial 1_000_000m<eur>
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

    let private makeLineup (playerIds: PlayerId list) : Lineup =
        { Formation = F442
          Philosophy = Philosophy.Possession
          Instructions = Philosophy.instructions Philosophy.Possession
          Slots =
            playerIds
            |> List.mapi (fun i pid ->
                { Index = i
                  Role = ST
                  X = 0.0
                  Y = 0.0
                  PlayerId = Some pid }) }

    let private playerStats (playerId: PlayerId) (minutes: int) : MatchOutcome.PlayerMatchStats =
        { PlayerId = playerId
          GoalsScored = 0
          AssistsGiven = 0
          MinutesPlayed = minutes
          YellowCards = 0
          RedCards = 0
          FoulsCommitted = 0 }

    let private makeGameState (clubs: Club list) (players: Player list) (staff: Staff list) : GameState =
        { CurrentDate = date
          Rivalries = Map.empty
          InternationalRecords = Map.empty
          Situations = []
          Manager = ManagerCharacter.newcomer
          Chronicle = Chronicle.empty
          ManagerMemories = Map.empty
          Season = 2026
          TrainingWeeksApplied = 0
          Clubs = clubs |> List.map (fun c -> c.Id, c) |> Map.ofList
          Players = players |> List.map (fun p -> p.Id, p) |> Map.ofList
          Staff = staff |> List.map (fun s -> s.Id, s) |> Map.ofList
          Competitions = Map.empty
          Countries = Map.empty
          DataLock = TestDataLock.valid
          UserClubId = (ClubId 1)
          UserStaffId = (StaffId 101)
          PrimaryCountry = "ES"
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

    let private makeOutcome (homeId: ClubId) (awayId: ClubId) : MatchOutcome.FixtureOutcome =
        let fixture: MatchFixture =
            { Id = MatchId 1
              CompetitionId = CompetitionId 1
              Round = None
              HomeClubId = homeId
              AwayClubId = awayId
              ScheduledDate = date
              Played = true
              HomeScore = Some 1
              AwayScore = Some 0
              Events = []
              Review = None
              Plans = None }

        { FixtureId = MatchId 1
          Fixture = fixture
          HomeScore = 1
          AwayScore = 0
          InjuredPlayers = Set.empty
          HomePlayerStats =
            [| { PlayerId = PlayerId(int homeId)
                 GoalsScored = 0
                 AssistsGiven = 0
                 MinutesPlayed = 90
                 YellowCards = 0
                 RedCards = 0
                 FoulsCommitted = 0 } |]
          AwayPlayerStats =
            [| { PlayerId = PlayerId(int awayId)
                 GoalsScored = 0
                 AssistsGiven = 0
                 MinutesPlayed = 90
                 YellowCards = 0
                 RedCards = 0
                 FoulsCommitted = 0 } |] }

    let trainingTests =
        testList
            "FootballEngine.Core.Contracts.Training"
            [ test "growthChance is zero when the potential gap is closed" {
                  let chance =
                      TrainingPhaseEngine.growthChance baseTraining 18 None (Some(Develop Finishing)) 0 100

                  Expect.equal chance 0.0 "a finished player has nothing to learn"
              }

              test "growthChance is positive for a youngster with a gap on Develop" {
                  let chance =
                      TrainingPhaseEngine.growthChance baseTraining 18 None (Some(Develop Finishing)) 10 100

                  Expect.isTrue (chance > 0.0) "an 18-year-old with headroom must be able to grow"
              }

              test "a prospect takes years to come near his potential and gets most of the way" {
                  // Expected growth, week by week, of an ordinary prospect who trains until 20 and plays from 21.
                  let gapAt (target: int) =
                      (30.0, [ 16 .. target - 1 ])
                      ||> List.fold (fun gap age ->
                          let plan = if age <= 20 then Develop Finishing else Perform

                          let share =
                              TrainingPhaseEngine.growthChance baseTraining age None (Some plan) 100 100
                              / 100.0

                          gap * (1.0 - share) ** 52.0)

                  Expect.isGreaterThan (gapAt 18) 15.0 "at 18 more than half the way is still ahead of him"
                  Expect.isLessThan (gapAt 22) 15.0 "at 22 he has covered more than half of it"
                  Expect.isLessThan (gapAt 27) 10.0 "at 27 he has covered two thirds or more"
                  Expect.isGreaterThan (gapAt 27) 1.0 "and his potential is still a ceiling, not a promise"
              }

              test "a regular learns more than a man on the bench, and the academy sits between them" {
                  let withRhythm rhythm affiliation =
                      let p = contracted 1 ST 19 (Develop Finishing) 100 90 70 100

                      { p with
                          Affiliation = affiliation
                          Fitness = { p.Fitness with Rhythm = rhythm } }

                  let senior = (contracted 1 ST 19 (Develop Finishing) 100 90 70 100).Affiliation

                  let factor = TrainingPhaseEngine.rhythmFactor baseTraining
                  let regular = factor (withRhythm 100 senior)
                  let benched = factor (withRhythm 0 senior)
                  let academy = factor (withRhythm 0 (YouthProspect(ClubId 1)))
                  Expect.isGreaterThan regular academy "a regular learns more than in the academy"
                  Expect.isGreaterThan academy benched "and a benched one less"
              }

              test "a rating and the attributes behind it rise and fall together" {
                  let total (p: Player) =
                      let b, t, m = p.Physical, p.Technical, p.Mental

                      b.Acceleration
                      + b.Pace
                      + b.Agility
                      + b.Balance
                      + b.JumpingReach
                      + b.Stamina
                      + b.Strength
                      + t.Finishing
                      + t.LongShots
                      + t.Dribbling
                      + t.BallControl
                      + t.Passing
                      + t.Crossing
                      + t.Tackling
                      + t.Marking
                      + t.Heading
                      + m.Composure
                      + m.Vision
                      + m.Positioning
                      + m.Concentration

                  let weeks n cfg start =
                      (start, [ 1..n ])
                      ||> List.fold (fun p _ -> TrainingPhaseEngine.trainPlayer cfg date None false p)

                  let young = contracted 1 ST 18 (Develop Finishing) 100 90 100 200
                  let grown = weeks 40 forcedGrowth young
                  Expect.equal grown.CurrentSkill 140 "a certain gain every week"
                  Expect.equal (total grown - total young) 80 "two of the twenty attributes per point: a tenth of each"

                  let old = contracted 1 ST 36 Perform 100 90 100 100
                  let worn = weeks 20 { quiet with DeclineChance = 1.0 } old
                  Expect.equal worn.CurrentSkill 80 "a certain loss every week"
                  Expect.equal (total old - total worn) 40 "the same two per point on the way down"
                  Expect.equal worn.Mental old.Mental "and the head stays"
              }

              test "tilt bonus applies only to the matching group" {
                  let cfg = baseTraining
                  let age = 20
                  let gap = 10
                  let cond = 100

                  let matching =
                      TrainingPhaseEngine.growthChance cfg age (Some Finishing) (Some(Develop Finishing)) gap cond

                  let otherGroup =
                      TrainingPhaseEngine.growthChance cfg age (Some Creation) (Some(Develop Finishing)) gap cond

                  let noTilt =
                      TrainingPhaseEngine.growthChance cfg age None (Some(Develop Finishing)) gap cond

                  Expect.floatClose
                      Accuracy.medium
                      (matching / noTilt)
                      (1.0 + cfg.TiltBonus)
                      "the emphasis tilt adds its share to its own group"

                  Expect.floatClose Accuracy.medium otherGroup noTilt "an unrelated emphasis changes nothing"
              }

              test "tired condition scales growth down" {
                  let cfg = baseTraining

                  let fresh =
                      TrainingPhaseEngine.growthChance
                          cfg
                          20
                          None
                          (Some(Develop Finishing))
                          10
                          cfg.TiredConditionThreshold

                  let tired =
                      TrainingPhaseEngine.growthChance
                          cfg
                          20
                          None
                          (Some(Develop Finishing))
                          10
                          (cfg.TiredConditionThreshold - 1)

                  Expect.isTrue (tired < fresh) "training exhausted legs teaches less"

                  Expect.floatClose
                      Accuracy.medium
                      (tired / fresh)
                      cfg.TiredGrowthPenalty
                      "the penalty below the threshold is exactly the configured factor"
              }

              test "rehab players grow nothing via trainPlayer" {
                  let injured =
                      { contracted 1 ST 18 (Develop Finishing) 100 90 70 80 with
                          Status = Injured(Minor, date.AddDays(7.0)) }

                  Expect.isTrue (TrainingPlans.isRehab injured) "precondition: the player counts as rehab"
                  Expect.equal (TrainingPlans.effectivePlan injured) None "precondition: rehab exposes no plan"

                  let trained = TrainingPhaseEngine.trainPlayer forcedGrowth date None false injured

                  Expect.equal trained.Technical.Finishing injured.Technical.Finishing "no finishing growth in rehab"
                  Expect.equal trained.Technical.LongShots injured.Technical.LongShots "no trickle growth in rehab"
                  Expect.equal trained.CurrentSkill injured.CurrentSkill "no CA movement in rehab"
                  Expect.equal trained.Status injured.Status "a quiet rehab week keeps the original injury"
              }

              test "trainPlayer grows the weakest attribute of the target group and adds one CA" {
                  let prospect =
                      { contracted 1 ST 18 (Develop Finishing) 100 90 70 80 with
                          Technical =
                              { baseTech with
                                  Finishing = 10
                                  LongShots = 14 } }

                  let trained = TrainingPhaseEngine.trainPlayer forcedGrowth date None false prospect

                  Expect.isGreaterThanOrEqual trained.Technical.Finishing 11 "the lagging attribute moves first"
                  Expect.equal trained.CurrentSkill 71 "visible growth is priced into CA"
              }

              test "CA growth caps at potential" {
                  let capped =
                      { contracted 1 ST 18 (Develop Finishing) 100 90 79 80 with
                          Technical =
                              { baseTech with
                                  Finishing = 10
                                  LongShots = 14 } }

                  let trained = TrainingPhaseEngine.trainPlayer forcedGrowth date None false capped

                  Expect.equal trained.CurrentSkill 80 "CA stops at PA instead of overshooting to 81"

                  Expect.isGreaterThanOrEqual
                      trained.Technical.Finishing
                      11
                      "the attribute itself still moves that week"
              }

              test "a player at full potential grows nothing further" {
                  // Consistent with growthChance returning 0 on a closed gap:
                  // the preview promises 0%, so the week must deliver 0.
                  let maxed =
                      { contracted 1 ST 18 (Develop Finishing) 100 90 80 80 with
                          Technical =
                              { baseTech with
                                  Finishing = 10
                                  LongShots = 14 } }

                  let trained = TrainingPhaseEngine.trainPlayer forcedGrowth date None false maxed

                  Expect.equal trained.Technical maxed.Technical "no attribute growth without headroom"
                  Expect.equal trained.CurrentSkill 80 "and CA stays parked at PA"
              }

              test "outfielders on Develop Goalkeeping grow no keeping attributes" {
                  let striker = contracted 1 ST 18 (Develop Goalkeeping) 100 90 70 80
                  let trained = TrainingPhaseEngine.trainPlayer forcedGrowth date None false striker

                  Expect.equal trained.Goalkeeping striker.Goalkeeping "keeping drills do not take on outfielders"
                  Expect.equal trained.CurrentSkill striker.CurrentSkill "no phantom CA without growth"
              }

              test "batteryDeltas signs follow the plan" {
                  let cfg = baseTraining

                  let devCond, devFit =
                      TrainingPhaseEngine.batteryDeltas cfg (Some(Develop Finishing))

                  Expect.equal
                      (devCond, devFit)
                      (-cfg.DevelopConditionCost, cfg.DevelopFitnessGain)
                      "develop spends legs, builds sharpness"

                  let restCond, restFit = TrainingPhaseEngine.batteryDeltas cfg (Some Rest)

                  Expect.equal
                      (restCond, restFit)
                      (cfg.RestConditionGain, -cfg.RestFitnessLoss)
                      "rest restores legs, dulls sharpness"

                  let rehabCond, rehabFit = TrainingPhaseEngine.batteryDeltas cfg None
                  Expect.equal (rehabCond, rehabFit) (cfg.RehabConditionGain, 0) "rehab is gentle recovery only"
              }

              test "batteries clamp to [0,100] via trainPlayer" {
                  let drained = contracted 1 ST 25 (Develop Finishing) 3 99 70 70

                  let trainedDrained =
                      TrainingPhaseEngine.trainPlayer
                          { quiet with
                              WeeklyConditionRecovery = 0 }
                          date
                          None
                          false
                          drained

                  Expect.equal trainedDrained.Fitness.Condition 0 "condition floors at zero instead of going negative"
                  Expect.equal trainedDrained.Fitness.MatchFitness 100 "fitness ceilings at a hundred"

                  let rested = contracted 2 ST 25 Rest 95 1 70 70
                  let trainedRested = TrainingPhaseEngine.trainPlayer quiet date None false rested

                  Expect.equal trainedRested.Fitness.Condition 100 "a nearly fresh player cannot over-recover"
                  Expect.equal trainedRested.Fitness.MatchFitness 0 "idleness cannot push fitness below zero"
              }

              test "injuryChance rises as condition falls" {
                  let cfg = baseTraining
                  let fresh = TrainingPhaseEngine.injuryChance cfg 0.0 100
                  let mid = TrainingPhaseEngine.injuryChance cfg 0.0 50
                  let shot = TrainingPhaseEngine.injuryChance cfg 0.0 0

                  Expect.isTrue (fresh < mid && mid < shot) "exhaustion must monotonically raise training risk"
              }

              test "trainPlayer with certain risk injures Minor for seven days" {
                  let cfg = { quiet with BaseInjuryRisk = 1.0 }
                  let player = contracted 1 ST 24 Perform 90 90 70 70
                  let trained = TrainingPhaseEngine.trainPlayer cfg date None false player

                  Expect.equal
                      trained.Status
                      (Injured(Minor, date.AddDays(7.0)))
                      "a certain training injury is Minor, one week"
              }

              test "trainPlayer with zero risk and full condition does not injure" {
                  let player = contracted 1 ST 24 (Develop Finishing) 100 90 70 70
                  let trained = TrainingPhaseEngine.trainPlayer quiet date None false player

                  Expect.equal trained.Status Available "a fresh player on a safe week stays available"
              }

              test "decline comes faster every year after it starts" {
                  let chance age =
                      let falls =
                          [ 1..4000 ]
                          |> List.filter (fun id ->
                              let p = contracted id ST age Perform 100 90 70 70

                              let trained =
                                  FootballEngine.RNG.withSeed (uint64 id) (fun () ->
                                      TrainingPhaseEngine.trainPlayer
                                          { quiet with
                                              DeclineChance = baseTraining.DeclineChance
                                              DeclineChancePerYear = baseTraining.DeclineChancePerYear }
                                          date
                                          None
                                          false
                                          p)

                              trained.CurrentSkill < p.CurrentSkill)

                      float falls.Length / 4000.0

                  let firstYear = chance baseTraining.DeclineStartAge
                  let fiveYearsOn = chance (baseTraining.DeclineStartAge + 5)

                  Expect.floatClose
                      { absolute = 0.015; relative = 0.0 }
                      firstYear
                      baseTraining.DeclineChance
                      "the first year"

                  Expect.floatClose
                      { absolute = 0.025; relative = 0.0 }
                      fiveYearsOn
                      (baseTraining.DeclineChance + 5.0 * baseTraining.DeclineChancePerYear)
                      "five years on"

                  Expect.isGreaterThan fiveYearsOn firstYear "decline accelerates with age"
              }

              test "goalkeepers decline more slowly than outfield veterans" {
                  let rate pos =
                      let falls =
                          [ 1..2000 ]
                          |> List.filter (fun id ->
                              let p = contracted id pos (baseTraining.DeclineStartAge + 4) Perform 100 90 70 70

                              let trained =
                                  FootballEngine.RNG.withSeed (uint64 id) (fun () ->
                                      TrainingPhaseEngine.trainPlayer
                                          { quiet with
                                              DeclineChance = baseTraining.DeclineChance
                                              DeclineChancePerYear = baseTraining.DeclineChancePerYear }
                                          date
                                          None
                                          false
                                          p)

                              trained.CurrentSkill < p.CurrentSkill)

                      float falls.Length / 2000.0

                  Expect.isLessThan (rate GK) (rate ST) "veteran keepers decline slower than outfielders"
              }

              test "decline never drops attributes below 1" {
                  let cfg = { quiet with DeclineChance = 1.0 }

                  let floored =
                      { contracted 2 ST 35 Perform 90 90 70 70 with
                          Physical =
                              { Acceleration = 1
                                Pace = 1
                                Agility = 1
                                Balance = 1
                                JumpingReach = 1
                                Stamina = 1
                                Strength = 1 } }

                  let trained = TrainingPhaseEngine.trainPlayer cfg date None false floored

                  Expect.equal trained.Physical.Pace 1 "attributes floor at one, never zero"
                  Expect.isTrue (trained.Physical.Stamina >= 1) "the spared attribute stays in range"
              }

              test "young players never decline" {
                  let cfg = { quiet with DeclineChance = 1.0 }

                  let young =
                      { contracted 2 ST 20 Perform 90 90 70 70 with
                          Physical =
                              { basePhys with
                                  Pace = 10
                                  Stamina = 10 } }

                  let trained = TrainingPhaseEngine.trainPlayer cfg date None false young

                  Expect.equal trained.Physical young.Physical "a 20-year-old keeps every physical point"
                  Expect.equal trained.CurrentSkill young.CurrentSkill "and keeps every CA point"
              }

              test "withMorale moves the head and leaves the legs" {
                  let profile =
                      FootballEngine.Core.Match.Projection.toProfile (contracted 1 ST 24 Perform 80 70 70 70)

                  let low = FootballEngine.Core.Match.Projection.withMorale 0.9f profile
                  Expect.isLessThan low.Composure profile.Composure "a miserable player loses his composure"
                  Expect.isLessThan low.DecisionMaking profile.DecisionMaking "and decides worse"
                  Expect.equal low.Pace profile.Pace "but runs as fast"

                  Expect.isLessThanOrEqual
                      (FootballEngine.Core.Match.Projection.withMorale 5f profile).Composure
                      100f
                      "confidence has a ceiling"
              }

              test "withReadiness scales only physicals" {
                  let profile = TestBuilders.makeProfile 1 FootballEngine.Core.Match.SlotRole.Striker
                  let halved = FootballEngine.Core.Match.Projection.withReadiness 0.5f profile

                  Expect.floatClose Accuracy.medium (float halved.Pace) (float profile.Pace * 0.5) "pace halves"

                  Expect.floatClose
                      Accuracy.medium
                      (float halved.Strength)
                      (float profile.Strength * 0.5)
                      "strength halves"

                  Expect.floatClose
                      Accuracy.medium
                      (float halved.Stamina)
                      (float profile.Stamina * 0.5)
                      "stamina halves"

                  Expect.floatClose
                      Accuracy.medium
                      (float halved.Agility)
                      (float profile.Agility * 0.5)
                      "agility halves"

                  Expect.equal halved.Vision profile.Vision "a tired genius still sees the pass"
                  Expect.equal halved.Finishing profile.Finishing "and still finishes"
                  Expect.equal halved.Personality profile.Personality "character is untouched by fatigue"
              }

              test "withReadiness clamps its input to [0,1]" {
                  let profile = TestBuilders.makeProfile 1 FootballEngine.Core.Match.SlotRole.Striker

                  Expect.equal
                      (FootballEngine.Core.Match.Projection.withReadiness 2.0f profile)
                      (FootballEngine.Core.Match.Projection.withReadiness 1.0f profile)
                      "readiness above one is full readiness"

                  Expect.equal
                      (FootballEngine.Core.Match.Projection.withReadiness 1.0f profile)
                      profile
                      "full readiness is the identity"

                  let emptied = FootballEngine.Core.Match.Projection.withReadiness -0.5f profile
                  Expect.equal emptied.Pace 0.0f "negative readiness pins pace at zero"
                  Expect.equal emptied.Stamina 0.0f "and stamina with it"
                  Expect.equal emptied.Vision profile.Vision "while vision still ignores it"
              }

              test "applyPostMatchLoad taxes lineups and spares the uninvolved" {
                  let cfg = baseTraining

                  let starter =
                      { contracted 1 ST 24 Perform 80 70 70 70 with
                          Affiliation =
                              Contracted(
                                  ClubId 1,
                                  { Salary = 10000m<eur>
                                    ExpiryYear = 2030
                                    Clauses = ContractClauses.none }
                              ) }

                  let bench =
                      { contracted 2 MC 24 Perform 80 70 70 70 with
                          Affiliation =
                              Contracted(
                                  ClubId 1,
                                  { Salary = 10000m<eur>
                                    ExpiryYear = 2030
                                    Clauses = ContractClauses.none }
                              ) }

                  let rival =
                      { contracted 3 ST 24 Perform 80 70 70 70 with
                          Affiliation =
                              Contracted(
                                  ClubId 2,
                                  { Salary = 10000m<eur>
                                    ExpiryYear = 2030
                                    Clauses = ContractClauses.none }
                              ) }

                  let bystander =
                      { contracted 4 ST 24 Perform 80 70 70 70 with
                          Affiliation =
                              Contracted(
                                  ClubId 3,
                                  { Salary = 10000m<eur>
                                    ExpiryYear = 2030
                                    Clauses = ContractClauses.none }
                              ) }

                  let gs =
                      makeGameState
                          [ { makeClub 1 [ 1; 2 ] with
                                TeamSheet = Some(makeLineup [ (PlayerId 1) ]) }
                            { makeClub 2 [ 3 ] with
                                TeamSheet = Some(makeLineup [ (PlayerId 3) ]) }
                            makeClub 3 [ 4 ] ]
                          [ starter; bench; rival; bystander ]
                          [ makeCoach 101 (ClubId 1); makeCoach 102 (ClubId 2) ]

                  let outcome =
                      { makeOutcome (ClubId 1) (ClubId 2) with
                          AwayPlayerStats = [| playerStats (PlayerId 3) 90 |] }

                  let after = MatchOutcome.applyPostMatchLoad cfg [| outcome |] gs
                  let played = after.Players[(PlayerId 1)]
                  let idle = after.Players[(PlayerId 2)]
                  let awayPlayed = after.Players[(PlayerId 3)]

                  Expect.equal
                      played.Fitness.Condition
                      (80 - MatchOutcome.matchCost cfg 10 90)
                      "ninety minutes cost legs"

                  Expect.equal played.Fitness.MatchFitness (70 + cfg.PostMatchFitnessGain) "and build sharpness"
                  Expect.equal idle.Fitness.Condition 80 "the bench keeps its legs"
                  Expect.equal idle.Fitness.MatchFitness (70 - cfg.IdleFitnessLoss) "but loses rhythm"

                  Expect.equal
                      awayPlayed.Fitness.Condition
                      (80 - MatchOutcome.matchCost cfg 10 90)
                      "away starters pay the same price"

                  Expect.equal after.Players[(PlayerId 4)] bystander "clubs outside the fixture are untouched"
              }

              test "a match costs by the minute and less for the fitter man" {
                  let cost = MatchOutcome.matchCost baseTraining
                  Expect.equal (cost 12 90) baseTraining.PostMatchConditionCost "the written cost is a full match"
                  Expect.isLessThan (cost 12 30) (cost 12 90 / 2) "half an hour is well under half the price"
                  Expect.isLessThan (cost 20 90) (cost 12 90) "stamina saves legs"
                  Expect.isGreaterThan (cost 4 90) (cost 12 90) "and lacking it costs them"

                  let weekly =
                      baseTraining.WeeklyConditionRecovery + baseTraining.PerformConditionGain

                  Expect.isLessThanOrEqual (cost 12 90) weekly "a week recovers one match"
                  Expect.isGreaterThan (2 * cost 12 90) weekly "but not two"
              }

              test "applyPostMatchLoad with no outcomes changes nothing" {
                  let player = contracted 1 ST 24 Perform 80 70 70 70

                  let gs =
                      makeGameState
                          [ { makeClub 1 [ 1 ] with
                                TeamSheet = Some(makeLineup [ (PlayerId 1) ]) } ]
                          [ player ]
                          [ makeCoach 101 (ClubId 1) ]

                  Expect.equal
                      (MatchOutcome.applyPostMatchLoad baseTraining [||] gs)
                      gs
                      "an empty weekend costs nobody anything"
              }

              test "applyPostMatchLoad charges actual participants once" {
                  let starter =
                      { contracted 1 ST 24 Perform 80 70 70 70 with
                          Affiliation =
                              Contracted(
                                  ClubId 1,
                                  { Salary = 10000m<eur>
                                    ExpiryYear = 2030
                                    Clauses = ContractClauses.none }
                              ) }

                  let substitute =
                      { contracted 2 ST 24 Perform 80 70 70 70 with
                          Affiliation =
                              Contracted(
                                  ClubId 1,
                                  { Salary = 10000m<eur>
                                    ExpiryYear = 2030
                                    Clauses = ContractClauses.none }
                              ) }

                  let gs =
                      makeGameState
                          [ { makeClub 1 [ 1; 2 ] with
                                TeamSheet = Some(makeLineup [ (PlayerId 1) ]) } ]
                          [ starter; substitute ]
                          [ makeCoach 101 (ClubId 1) ]

                  let baseOutcome = makeOutcome (ClubId 1) (ClubId 2)

                  let outcome =
                      { baseOutcome with
                          HomePlayerStats = [| playerStats (PlayerId 1) 0; playerStats (PlayerId 2) 35 |]
                          AwayPlayerStats = [||] }

                  let after = MatchOutcome.applyPostMatchLoad baseTraining [| outcome |] gs

                  Expect.equal after.Players[(PlayerId 1)].Fitness.Condition 80 "an unused saved starter is not charged"

                  Expect.equal
                      after.Players[(PlayerId 1)].Fitness.MatchFitness
                      (70 - baseTraining.IdleFitnessLoss)
                      "the unused player loses rhythm"

                  Expect.equal
                      after.Players[(PlayerId 2)].Fitness.Condition
                      (80 - MatchOutcome.matchCost baseTraining 10 35)
                      "the actual substitute is charged"

                  Expect.equal
                      after.Players[(PlayerId 2)].Fitness.MatchFitness
                      (70 + baseTraining.PostMatchFitnessGain)
                      "the actual substitute gains sharpness"

                  let twice = MatchOutcome.applyPostMatchLoad baseTraining [| outcome; outcome |] gs
                  Expect.equal twice after "duplicate outcome is applied once"
              }

              test "applyWeekly counts the week and touches only contracted players" {
                  let pro =
                      { contracted 1 ST 24 Rest 50 90 70 70 with
                          TrainingPlan = Rest }

                  let drifter = makePlayer (PlayerId 2) ST 24 Rest 50 90 70 70 Available FreeAgent

                  let gs =
                      makeGameState [ makeClub 1 [ 1 ] ] [ pro; drifter ] [ makeCoach 101 (ClubId 1) ]

                  let after = TrainingPhaseEngine.applyWeekly quiet WorldEngineConfig.defaults date gs

                  Expect.equal after.TrainingWeeksApplied 1 "exactly one week is booked"
                  Expect.equal after.Players[(PlayerId 2)] drifter "a free agent answers to no training ground"

                  Expect.equal
                      after.Players[(PlayerId 1)].Fitness.Condition
                      (50 + quiet.RestConditionGain + quiet.WeeklyConditionRecovery)
                      "the pro recovers on schedule"

                  Expect.equal
                      after.Players[(PlayerId 1)].Fitness.MatchFitness
                      (90 - quiet.RestFitnessLoss)
                      "while losing a little edge"
              }

              test "training rolls depend on the career, not on the thread or on earlier draws" {
                  // Coin-flip odds make every player's growth and injury rolls visible in the result.
                  let coinFlip =
                      { baseTraining with
                          DevelopRate = 1.0
                          DeclineChance = 0.5
                          BaseInjuryRisk = 0.3 }

                  let squad =
                      [ for id in 1..24 -> contracted id ST (18 + id) (Develop Physical) 70 80 60 90 ]

                  let gs =
                      { makeGameState [ makeClub 1 [ 1..24 ] ] squad [ makeCoach 101 (ClubId 1) ] with
                          ExecutionSeed = 0xC0FFEEUL }

                  let weekly () =
                      TrainingPhaseEngine.applyWeekly coinFlip WorldEngineConfig.defaults date gs

                  let bulk () =
                      TrainingPhaseEngine.applyBulk coinFlip date 6 gs

                  let first = weekly (), bulk ()

                  // Draws made elsewhere advance the unseeded fallback generator; they must not leak into training.
                  for _ in 1..17 do
                      FootballEngine.RNG.roll () |> ignore

                  let again = weekly (), bulk ()

                  let otherThread =
                      System.Threading.Tasks.Task.Run(fun () -> weekly (), bulk ()).Result

                  Expect.equal again first "the same career trains the same way after unrelated draws"
                  Expect.equal otherThread first "and on another thread"

                  let reseeded =
                      TrainingPhaseEngine.applyWeekly
                          coinFlip
                          WorldEngineConfig.defaults
                          date
                          { gs with ExecutionSeed = 0xBEEFUL }

                  Expect.notEqual reseeded.Players (fst first).Players "a different career seed rolls differently"
              }

              test "validateTraining accepts defaults and rejects bad chances and thresholds" {
                  Expect.isEmpty
                      (FootballEngine.Core.Match.ConfigValidation.validateTraining baseTraining)
                      "the shipped defaults must be valid"

                  let negative = { baseTraining with DevelopRate = -0.1 }

                  Expect.isNonEmpty
                      (FootballEngine.Core.Match.ConfigValidation.validateTraining negative)
                      "a negative chance must be rejected"

                  let overOne =
                      { baseTraining with
                          BaseInjuryRisk = 1.5 }

                  Expect.isNonEmpty
                      (FootballEngine.Core.Match.ConfigValidation.validateTraining overOne)
                      "a risk above one must be rejected"

                  let earlyDecline =
                      { baseTraining with
                          DeclineStartAge = 10 }

                  Expect.isNonEmpty
                      (FootballEngine.Core.Match.ConfigValidation.validateTraining earlyDecline)
                      "decline starting in childhood must be rejected"

                  let badThreshold =
                      { baseTraining with
                          TiredConditionThreshold = 101 }

                  Expect.isNonEmpty
                      (FootballEngine.Core.Match.ConfigValidation.validateTraining badThreshold)
                      "a tiredness threshold outside [0,100] must be rejected"
              }

              test "preview battery deltas match trainPlayer" {
                  let cfg = baseTraining
                  let player = contracted 1 ST 19 (Develop Finishing) 80 80 70 80

                  let preview = TrainingPhaseEngine.preview cfg date None false player
                  let trained = TrainingPhaseEngine.trainPlayer cfg date None false player

                  Expect.equal
                      preview.ConditionDelta
                      (trained.Fitness.Condition - player.Fitness.Condition)
                      "the UI preview and the week agree on legs"

                  Expect.equal
                      preview.FitnessDelta
                      (trained.Fitness.MatchFitness - player.Fitness.MatchFitness)
                      "and on sharpness"

                  Expect.equal
                      preview.Target
                      (TrainingPhaseEngine.TargetGroup Finishing)
                      "the preview names the targeted group"

                  let previewRec = TrainingPhaseEngine.preview cfg date None true player
                  let trainedRec = TrainingPhaseEngine.trainPlayer cfg date None true player

                  Expect.equal
                      previewRec.ConditionDelta
                      (trainedRec.Fitness.Condition - player.Fitness.Condition)
                      "the recovery-week bonus is previewed exactly"

                  Expect.equal
                      previewRec.FitnessDelta
                      (trainedRec.Fitness.MatchFitness - player.Fitness.MatchFitness)
                      "recovery never touches sharpness"
              }

              test "validateTraining rejects bad rehab and develop-risk values" {
                  let badRehab =
                      { baseTraining with
                          RehabConditionGain = -5 }

                  Expect.isNonEmpty
                      (FootballEngine.Core.Match.ConfigValidation.validateTraining badRehab)
                      "a negative rehab gain would drain recovering players with no diagnostic"

                  let badRisk =
                      { baseTraining with
                          DevelopInjuryAdd = -0.5 }

                  Expect.isNonEmpty
                      (FootballEngine.Core.Match.ConfigValidation.validateTraining badRisk)
                      "a negative develop-risk add would silently discount injuries"
              }

              test "coachingOf takes the best rating per area and neutral defaults" {
                  let low =
                      { makeCoach 101 (ClubId 1) with
                          Attributes =
                              { (makeCoach 101 (ClubId 1)).Attributes with
                                  Coaching =
                                      { (makeCoach 101 (ClubId 1)).Attributes.Coaching with
                                          Attacking = 8 } } }

                  let high =
                      { makeCoach 102 (ClubId 1) with
                          Attributes =
                              { (makeCoach 102 (ClubId 1)).Attributes with
                                  Coaching =
                                      { (makeCoach 102 (ClubId 1)).Attributes.Coaching with
                                          Attacking = 16 } } }

                  let player = contracted 1 ST 20 (Develop Finishing) 90 90 70 90
                  let gs = makeGameState [ makeClub 1 [ 1 ] ] [ player ] [ low; high ]
                  let ratings = TrainingPhaseEngine.coachingOf gs (ClubId 1)

                  Expect.equal ratings.Attacking 16 "the best coach sets the standard"

                  let empty = makeGameState [ makeClub 1 [ 1 ] ] [ player ] []
                  let neutral = TrainingPhaseEngine.coachingOf empty (ClubId 1)

                  Expect.equal neutral.Attacking 10 "no staff means league-average coaching"
                  Expect.equal neutral.Physio 0 "no medical staff means no injury reduction"
              }

              test "coachGrowthMult is neutral at rating 10" {
                  let mult =
                      TrainingPhaseEngine.coachGrowthMult
                          baseTraining
                          19
                          (Some Finishing)
                          TrainingPhaseEngine.neutralCoaching

                  Expect.equal mult 1.0 "average staff neither helps nor hinders"
              }

              test "elite attacking coach raises finishing growth only" {
                  let elite =
                      { TrainingPhaseEngine.neutralCoaching with
                          Attacking = 20 }

                  let plain =
                      TrainingPhaseEngine.growthChance baseTraining 19 None (Some(Develop Finishing)) 10 100

                  let coached =
                      TrainingPhaseEngine.growthChanceWith baseTraining 19 None (Some(Develop Finishing)) 10 100 elite

                  Expect.floatClose
                      Accuracy.high
                      coached
                      (plain * (1.0 + baseTraining.CoachGrowthInfluence))
                      "a 20-rated coach adds the full influence"

                  let offTarget =
                      TrainingPhaseEngine.growthChanceWith baseTraining 19 None (Some(Develop Defending)) 10 100 elite

                  let offPlain =
                      TrainingPhaseEngine.growthChance baseTraining 19 None (Some(Develop Defending)) 10 100

                  Expect.floatClose Accuracy.high offTarget offPlain "attacking expertise does not teach tackling"
              }

              test "youth coach lifts teenagers but not veterans" {
                  let youth =
                      { TrainingPhaseEngine.neutralCoaching with
                          Youngsters = 20 }

                  let kid = TrainingPhaseEngine.coachGrowthMult baseTraining 18 (Some Physical) youth

                  let vet = TrainingPhaseEngine.coachGrowthMult baseTraining 30 (Some Physical) youth

                  Expect.isTrue (kid > 1.0) "good youth coaches accelerate development"
                  Expect.equal vet 1.0 "veterans are past coaching influence"
              }

              test "physio staff reduces but never negates injury chance" {
                  let exposed = TrainingPhaseEngine.injuryChanceWith baseTraining 0.0 40 20
                  let alone = TrainingPhaseEngine.injuryChanceWith baseTraining 0.0 40 0

                  Expect.isTrue (exposed < alone) "medical staff earns its wage bill"
                  Expect.isTrue (exposed >= 0.0) "risk reduction can never go negative"
              }

              test "previewWith neutral coaching matches plain preview" {
                  let player = contracted 1 ST 20 (Develop Finishing) 80 80 70 90
                  let a = TrainingPhaseEngine.preview baseTraining date None false player

                  let b =
                      TrainingPhaseEngine.previewWith
                          baseTraining
                          date
                          None
                          false
                          TrainingPhaseEngine.neutralCoaching
                          player

                  Expect.equal a b "neutral staff must not move the numbers the manager sees"
              }

              test "health transition separates training load from recovery" {
                  let trained = Training.healthTransition (Some(Develop Physical))
                  let rested = Training.healthTransition (Some Rest)

                  Expect.isGreaterThan trained.FatigueDelta 0 "development adds fatigue"
                  Expect.isGreaterThan trained.LoadDelta 0 "development adds recent load"
                  Expect.isLessThan rested.FatigueDelta 0 "rest recovers fatigue"
                  Expect.isLessThan rested.LoadDelta 0 "rest clears recent load"
              } ]
