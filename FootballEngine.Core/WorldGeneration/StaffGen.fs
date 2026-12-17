namespace FootballEngine.Generation

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.Data
open FootballEngine.Stats

module StaffGen =
    let private currentSkillForLevel (leagueLevel: int) : int =
        match leagueLevel with
        | 0 -> betaInt 4.0 3.0 100 190
        | 1 -> betaInt 3.5 4.0 80 160
        | _ -> betaInt 2.5 5.0 50 130

    let private potentialSkillFor (currentSkill: int) (age: int) : int =
        let agePenalty = max 0 (age - 50) * 2
        let rawPotential = currentSkill + normalInt 15.0 5.0 5 40
        min 200 (max currentSkill (rawPotential - agePenalty))

    let private coachingFor (role: StaffRole) =
        let high = normalInt 14.0 2.0 10 20
        let mid = normalInt 10.0 2.0 5 16
        let low = normalInt 6.0 2.0 1 10

        match role with
        | HeadCoach ->
            { Attacking = high
              Defending = high
              Fitness = mid
              Goalkeeping = mid
              Mental = high
              SetPieces = mid
              Tactical = high
              Technical = high
              WorkingWithYoungsters = mid
              PreferredFormation = None }
        | AssistantManager ->
            { Attacking = high
              Defending = high
              Fitness = mid
              Goalkeeping = mid
              Mental = high
              SetPieces = mid
              Tactical = high
              Technical = mid
              WorkingWithYoungsters = mid
              PreferredFormation = None }
        | FirstTeamCoach ->
            { Attacking = high
              Defending = high
              Fitness = mid
              Goalkeeping = low
              Mental = mid
              SetPieces = mid
              Tactical = mid
              Technical = high
              WorkingWithYoungsters = low
              PreferredFormation = None }
        | GoalkeeperCoach ->
            { Attacking = low
              Defending = mid
              Fitness = mid
              Goalkeeping = high
              Mental = mid
              SetPieces = low
              Tactical = low
              Technical = mid
              WorkingWithYoungsters = low
              PreferredFormation = None }
        | FitnessCoach ->
            { Attacking = low
              Defending = low
              Fitness = high
              Goalkeeping = low
              Mental = mid
              SetPieces = low
              Tactical = low
              Technical = low
              WorkingWithYoungsters = mid
              PreferredFormation = None }
        | HeadOfYouthDevelopment ->
            { Attacking = mid
              Defending = mid
              Fitness = mid
              Goalkeeping = low
              Mental = mid
              SetPieces = low
              Tactical = mid
              Technical = mid
              WorkingWithYoungsters = high
              PreferredFormation = None }
        | Scout ->
            { Attacking = low
              Defending = low
              Fitness = low
              Goalkeeping = low
              Mental = mid
              SetPieces = low
              Tactical = mid
              Technical = low
              WorkingWithYoungsters = mid
              PreferredFormation = None }
        | Physio ->
            { Attacking = low
              Defending = low
              Fitness = high
              Goalkeeping = low
              Mental = mid
              SetPieces = low
              Tactical = low
              Technical = low
              WorkingWithYoungsters = low
              PreferredFormation = None }
        | SportsScientist ->
            { Attacking = low
              Defending = low
              Fitness = high
              Goalkeeping = low
              Mental = mid
              SetPieces = low
              Tactical = low
              Technical = low
              WorkingWithYoungsters = low
              PreferredFormation = None }
        | PerformanceAnalyst ->
            { Attacking = mid
              Defending = mid
              Fitness = low
              Goalkeeping = low
              Mental = mid
              SetPieces = mid
              Tactical = high
              Technical = low
              WorkingWithYoungsters = low
              PreferredFormation = None }
        | RecruitmentAnalyst ->
            { Attacking = low
              Defending = low
              Fitness = low
              Goalkeeping = low
              Mental = mid
              SetPieces = low
              Tactical = mid
              Technical = low
              WorkingWithYoungsters = mid
              PreferredFormation = None }
        | LoanManager ->
            { Attacking = low
              Defending = low
              Fitness = low
              Goalkeeping = low
              Mental = mid
              SetPieces = low
              Tactical = mid
              Technical = low
              WorkingWithYoungsters = high
              PreferredFormation = None }
        | TechnicalDirector ->
            { Attacking = low
              Defending = low
              Fitness = low
              Goalkeeping = low
              Mental = mid
              SetPieces = low
              Tactical = mid
              Technical = low
              WorkingWithYoungsters = low
              PreferredFormation = None }

    let private knowledgeFor (role: StaffRole) =
        let high = normalInt 14.0 2.0 10 20
        let mid = normalInt 10.0 2.0 5 16
        let low = normalInt 6.0 2.0 1 10

        match role with
        | Scout
        | RecruitmentAnalyst ->
            { JudgingPlayerAbility = high
              JudgingPlayerPotential = high
              JudgingStaffAbility = mid
              Negotiating = mid
              TacticalKnowledge = mid }
        | HeadCoach
        | AssistantManager ->
            { JudgingPlayerAbility = high
              JudgingPlayerPotential = high
              JudgingStaffAbility = mid
              Negotiating = high
              TacticalKnowledge = high }
        | HeadOfYouthDevelopment
        | LoanManager ->
            { JudgingPlayerAbility = mid
              JudgingPlayerPotential = high
              JudgingStaffAbility = low
              Negotiating = mid
              TacticalKnowledge = mid }
        | PerformanceAnalyst ->
            { JudgingPlayerAbility = high
              JudgingPlayerPotential = mid
              JudgingStaffAbility = low
              Negotiating = low
              TacticalKnowledge = high }
        | TechnicalDirector ->
            { JudgingPlayerAbility = high
              JudgingPlayerPotential = high
              JudgingStaffAbility = high
              Negotiating = high
              TacticalKnowledge = mid }
        | FirstTeamCoach
        | GoalkeeperCoach
        | FitnessCoach
        | Physio
        | SportsScientist ->
            { JudgingPlayerAbility = low
              JudgingPlayerPotential = low
              JudgingStaffAbility = low
              Negotiating = low
              TacticalKnowledge = low }

    let private scoutingFor (role: StaffRole) =
        let high = normalInt 14.0 2.0 10 20
        let mid = normalInt 10.0 2.0 5 16
        let low = normalInt 6.0 2.0 1 10

        match role with
        | Scout
        | RecruitmentAnalyst ->
            { NetworkReach = high
              DataAnalysis = high
              MarketKnowledge = high }
        | HeadCoach
        | AssistantManager
        | TechnicalDirector ->
            { NetworkReach = mid
              DataAnalysis = mid
              MarketKnowledge = high }
        | HeadOfYouthDevelopment
        | LoanManager ->
            { NetworkReach = mid
              DataAnalysis = mid
              MarketKnowledge = mid }
        | PerformanceAnalyst ->
            { NetworkReach = low
              DataAnalysis = high
              MarketKnowledge = mid }
        | FirstTeamCoach
        | GoalkeeperCoach
        | FitnessCoach
        | Physio
        | SportsScientist ->
            { NetworkReach = low
              DataAnalysis = low
              MarketKnowledge = low }

    let private medicalFor (role: StaffRole) =
        let high = normalInt 14.0 2.0 10 20
        let mid = normalInt 10.0 2.0 5 16
        let low = normalInt 6.0 2.0 1 10

        match role with
        | Physio ->
            { Physiotherapy = high
              SportsScience = mid }
        | SportsScientist ->
            { Physiotherapy = mid
              SportsScience = high }
        | FitnessCoach ->
            { Physiotherapy = mid
              SportsScience = mid }
        | HeadCoach
        | AssistantManager
        | FirstTeamCoach
        | GoalkeeperCoach
        | HeadOfYouthDevelopment
        | Scout
        | PerformanceAnalyst
        | RecruitmentAnalyst
        | LoanManager
        | TechnicalDirector ->
            { Physiotherapy = low
              SportsScience = low }

    let private analysisFor (role: StaffRole) =
        let high = normalInt 14.0 2.0 10 20
        let mid = normalInt 10.0 2.0 5 16
        let low = normalInt 6.0 2.0 1 10

        match role with
        | PerformanceAnalyst ->
            { PerformanceAnalysis = high
              RecruitmentAnalysis = mid }
        | RecruitmentAnalyst ->
            { PerformanceAnalysis = mid
              RecruitmentAnalysis = high }
        | HeadCoach
        | AssistantManager
        | TechnicalDirector ->
            { PerformanceAnalysis = mid
              RecruitmentAnalysis = mid }
        | FirstTeamCoach
        | GoalkeeperCoach
        | FitnessCoach
        | HeadOfYouthDevelopment
        | Scout
        | Physio
        | SportsScientist
        | LoanManager ->
            { PerformanceAnalysis = low
              RecruitmentAnalysis = low }

    let private mentalFor (role: StaffRole) =
        let high = normalInt 14.0 2.0 10 20
        let mid = normalInt 10.0 2.0 5 16
        let low = normalInt 6.0 2.0 1 10

        match role with
        | HeadCoach ->
            { Adaptability = mid
              Determination = high
              LevelOfDiscipline = high
              PeopleManagement = high
              Motivating = high }
        | AssistantManager ->
            { Adaptability = mid
              Determination = high
              LevelOfDiscipline = mid
              PeopleManagement = high
              Motivating = high }
        | FirstTeamCoach ->
            { Adaptability = mid
              Determination = high
              LevelOfDiscipline = mid
              PeopleManagement = mid
              Motivating = mid }
        | GoalkeeperCoach ->
            { Adaptability = mid
              Determination = high
              LevelOfDiscipline = mid
              PeopleManagement = low
              Motivating = mid }
        | FitnessCoach ->
            { Adaptability = mid
              Determination = high
              LevelOfDiscipline = high
              PeopleManagement = low
              Motivating = mid }
        | HeadOfYouthDevelopment ->
            { Adaptability = mid
              Determination = high
              LevelOfDiscipline = mid
              PeopleManagement = mid
              Motivating = mid }
        | Scout ->
            { Adaptability = high
              Determination = high
              LevelOfDiscipline = low
              PeopleManagement = low
              Motivating = low }
        | Physio
        | SportsScientist ->
            { Adaptability = mid
              Determination = high
              LevelOfDiscipline = mid
              PeopleManagement = low
              Motivating = low }
        | PerformanceAnalyst ->
            { Adaptability = mid
              Determination = high
              LevelOfDiscipline = low
              PeopleManagement = low
              Motivating = low }
        | RecruitmentAnalyst ->
            { Adaptability = high
              Determination = high
              LevelOfDiscipline = low
              PeopleManagement = low
              Motivating = low }
        | LoanManager ->
            { Adaptability = high
              Determination = mid
              LevelOfDiscipline = low
              PeopleManagement = high
              Motivating = mid }
        | TechnicalDirector ->
            { Adaptability = mid
              Determination = high
              LevelOfDiscipline = mid
              PeopleManagement = high
              Motivating = mid }

    /// The personality draws come from a stream of their own, keyed by what the staff member already is, so adding
    /// a trait never moves a number the rest of world generation draws: players, clubs and fixtures stay as they were.
    let private personalityStream (staffId: StaffId) (year: int) (age: int) (reputation: int) (currentSkill: int) =
        FootballEngine.Core.Match.Rng.ofSeed (
            FootballEngine.Core.Match.MatchSeed.ofMatch
                (uint64 (int staffId))
                (uint64 (year * 1000 + age))
                (uint64 (reputation * 1000 + currentSkill))
        )

    let private drawInt (mean: float) (std: float) (lo: int) (hi: int) (rng: FootballEngine.Core.Match.Rng) =
        let struct (value, next) = FootballEngine.Core.Match.Rng.normal mean std rng
        max lo (min hi (int (round value))), next

    /// A club's identity pulls as hard as the whole national culture together, so a coach it produces plays its
    /// football about half the time or more, and the country's schools share the rest.
    let private philosophyWeights (culture: PlayingCulture) (identity: Philosophy option) =
        let national = culture.Philosophies |> List.sumBy snd

        match identity with
        | None -> culture.Philosophies
        | Some own ->
            (own, national) :: culture.Philosophies
            |> List.groupBy fst
            |> List.map (fun (p, entries) -> p, entries |> List.sumBy snd)

    let private pickPhilosophy (weights: (Philosophy * int) list) (roll: int) =
        let rec walk remaining weights =
            match weights with
            | [] -> Philosophy.Possession
            | [ (p, _) ] -> p
            | (p, w) :: rest -> if remaining < w then p else walk (remaining - w) rest

        walk roll (weights |> List.filter (fun (_, w) -> w > 0))

    /// Adaptability decides whether a coach answers the user's recipe, so a head coach spans the whole scale instead
    /// of clustering at the middle: dogmatists and chameleons both exist. Also returns the personality.
    let traitsFor
        (culture: PlayingCulture)
        (identity: Philosophy option)
        (seed: FootballEngine.Core.Match.Rng)
        : int * ManagerMind =
        let weights = philosophyWeights culture identity
        let adaptability, rng = drawInt 10.0 3.5 1 20 seed

        let struct (philosophyRoll, rng) =
            FootballEngine.Core.Match.Rng.intIn 0 (max 1 (weights |> List.sumBy snd) - 1) rng

        let boldness, rng = drawInt 10.0 4.0 1 20 rng
        let temperament, rng = drawInt 9.0 4.0 1 20 rng
        let pride, rng = drawInt 10.0 4.0 1 20 rng
        // Imitation is rare and heavily skewed: about one coach in seven copies what beat him, the rest barely ever.
        let struct (copies, rng) = FootballEngine.Core.Match.Rng.bernoulli 0.15 rng

        let imitation, _ =
            if copies then
                drawInt 17.0 2.0 15 20 rng
            else
                drawInt 7.0 3.0 1 14 rng

        adaptability,
        { Philosophy = pickPhilosophy weights philosophyRoll
          Boldness = boldness
          Temperament = temperament
          Pride = pride
          Imitation = imitation
          Rivals = Map.empty
          LastPlan = None }

    let private badgeForRole (role: StaffRole) (reputation: int) =
        match role with
        | HeadCoach
        | AssistantManager ->
            match reputation with
            | r when r >= 7000 -> ContinentalPro
            | r when r >= 5000 -> ProLicense
            | r when r >= 3000 -> NationalA
            | r when r >= 1500 -> NationalB
            | _ -> NationalC
        | FirstTeamCoach
        | GoalkeeperCoach
        | FitnessCoach
        | HeadOfYouthDevelopment -> if bernoulli 0.4 then NationalB else NationalC
        | Scout
        | Physio
        | SportsScientist
        | PerformanceAnalyst
        | RecruitmentAnalyst
        | LoanManager
        | TechnicalDirector -> NoneBadge

    let private reputationFor (leagueLevel: int) (role: StaffRole) =
        match role with
        | HeadCoach ->
            match leagueLevel with
            | 0 -> normalInt 6000.0 1000.0 2000 9999
            | 1 -> normalInt 3500.0 800.0 500 6000
            | _ -> normalInt 1500.0 600.0 100 4000
        | AssistantManager ->
            match leagueLevel with
            | 0 -> normalInt 4000.0 800.0 1000 7000
            | _ -> normalInt 2000.0 600.0 200 5000
        | TechnicalDirector ->
            match leagueLevel with
            | 0 -> normalInt 4000.0 800.0 1000 7000
            | _ -> normalInt 2000.0 600.0 200 5000
        | FirstTeamCoach
        | GoalkeeperCoach
        | FitnessCoach
        | HeadOfYouthDevelopment -> normalInt 1500.0 600.0 100 4000
        | Scout
        | RecruitmentAnalyst
        | LoanManager -> normalInt 1000.0 400.0 100 3000
        | Physio
        | SportsScientist
        | PerformanceAnalyst -> normalInt 800.0 300.0 100 2500

    let create
        (staffId: StaffId)
        (role: StaffRole)
        (clubId: ClubId)
        (countryData: CountryData)
        (identity: Philosophy option)
        (leagueLevel: int)
        (year: int)
        : Staff =
        let reputation = reputationFor leagueLevel role
        let age = normalInt 40.0 7.0 28 65
        let currentSkill = currentSkillForLevel leagueLevel
        // Every draw below keeps the order it always had: the personality has a stream of its own.
        let adaptability, mind =
            traitsFor countryData.Culture identity (personalityStream staffId year age reputation currentSkill)

        { Id = staffId
          Name =
            pickWeighted (countryData.Names.FirstNames |> List.map (fun name -> 1.0, name))
            + " "
            + pickWeighted (countryData.Names.LastNames |> List.map (fun name -> 1.0, name))
          Nationality = countryData.Country.Code
          Birthday = DateTime(year - age, normalInt 6.0 3.0 1 12, normalInt 15.0 8.0 1 28)
          Role = role
          Attributes =
            { Coaching = coachingFor role
              Scouting = scoutingFor role
              Medical = medicalFor role
              Analysis = analysisFor role }
          Knowledge = knowledgeFor role
          Mental =
            (let mental = mentalFor role

             match role with
             | HeadCoach
             | AssistantManager ->
                 { mental with
                     Adaptability = adaptability }
             | _ -> mental)
          CurrentSkill = currentSkill
          PotentialSkill = potentialSkillFor currentSkill age
          Badge = badgeForRole role reputation
          Reputation = reputation
          Contract =
            Some
                { ClubId = clubId
                  Salary =
                    let scales = WorldEngineConfig.defaults.Economy.StaffSalaryScaleByLevel
                    let scale = scales[min (max leagueLevel 0) (scales.Length - 1)]

                    normalFloat 20_000.0 8_000.0 5_000.0 150_000.0 * scale
                    |> decimal
                    |> Money.ofDecimal
                  ExpiryYear = year + normalInt 2.0 1.0 1 4 }
          Status = Active
          TrophiesWon = 0
          SeasonsManaged = normalInt 5.0 4.0 0 20
          Mind = mind }

    let rolesForClub =
        [ HeadCoach
          AssistantManager
          FirstTeamCoach
          GoalkeeperCoach
          FitnessCoach
          HeadOfYouthDevelopment
          Scout
          Scout
          Scout
          Physio
          SportsScientist
          PerformanceAnalyst
          RecruitmentAnalyst
          LoanManager ]
