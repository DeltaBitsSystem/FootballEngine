namespace FootballEngine.Generation

open FootballEngine

open System
open FootballEngine.Core.Match.DetMath
open FootballEngine.Domain
open FootballEngine.Data
open FootballEngine.Stats

module PlayerGen =

    let private currentSkillForLevel (leagueLevel: int) : int =
        match leagueLevel with
        | 0 -> betaInt 4.0 3.0 80 180
        | 1 -> betaInt 3.5 4.0 60 150
        | _ -> betaInt 2.5 5.0 40 120

    type private PotentialTier =
        | Limited
        | Decent
        | Good
        | VeryGood
        | Excellent
        | WorldClass

    let private potentialTierWeights (currentSkill: int) =
        let skillFactor = float currentSkill / 180.0

        [ 3.5 + skillFactor * 2.0, Limited
          3.0, Decent
          1.8, Good
          0.8, VeryGood
          0.25, Excellent
          0.05, WorldClass ]

    let private potentialSkillFor (currentSkill: int) (age: int) : int =
        let agePenalty = max 0 (age - 21) * 4
        let tier = pickWeighted (potentialTierWeights currentSkill)

        let rawPotential =
            match tier with
            | Limited -> currentSkill + normalInt 12.0 4.0 5 20
            | Decent -> currentSkill + normalInt 25.0 6.0 15 35
            | Good -> currentSkill + normalInt 40.0 8.0 25 55
            | VeryGood -> currentSkill + normalInt 60.0 8.0 45 75
            | Excellent -> currentSkill + normalInt 82.0 9.0 65 100
            | WorldClass -> currentSkill + normalInt 110.0 12.0 90 130

        min 200 (max currentSkill (rawPotential - agePenalty))

    // Spread like the squads a long career settles into, where a third are 24 to 28 and a third older. Born bunched
    // around 25, the whole world grew old together: ten seasons on a quarter of it was past 33, and when that quarter
    // retired at once boys took its place.
    let private ageForPosition (position: Position) =
        match position with
        | GK -> normalInt 28.0 5.0 19 38
        | DC
        | DM -> normalInt 27.0 5.0 18 36
        | ST
        | AML
        | AMR -> normalInt 25.5 5.0 18 35
        | DL
        | DR
        | WBL
        | WBR
        | ML
        | MR
        | MC
        | AMC -> normalInt 26.0 5.0 18 35

    // A generated world is a snapshot of contracts signed in past years, so the years left are spread evenly up to the
    // longest a player of that age signs for. ExpiryYear = year lapses at the first season roll. The old distribution
    // started at year + 2, which left the first two windows without a single expiring contract and froze the market.
    // The even share comes from a standard normal draw passed through its own distribution function, which is uniform:
    // the generator keeps the draw the old formula consumed, so every other attribute of the world stays as it was.
    let private standardNormalCdf (z: float) =
        // Abramowitz and Stegun 7.1.26: erf within 1.5e-7, far finer than the whole years it is cut into.
        let x = abs z / sqrt 2.0
        let t = 1.0 / (1.0 + 0.3275911 * x)

        let erf =
            1.0
            - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t
               + 0.254829592)
              * t
              * exp (-x * x)

        if z >= 0.0 then 0.5 * (1.0 + erf) else 0.5 * (1.0 - erf)

    let private contractExpiryFor (year: int) (age: int) =
        let maxYears = max 1 (min 5 (38 - age))
        let share = standardNormalCdf (normalSample 0.0 1.0)
        let yearsLeft = clamp 1 maxYears (1 + int (share * float maxYears))
        year + yearsLeft - 1

    /// A generated contract carries the release clause its club would write when signing him today.
    let private generatedClauses (currentSkill: int) : ContractClauses =
        { ReleaseClause =
            Some(
                Player.playerValue currentSkill
                * decimal MarketConfig.defaults.ReleaseClauseValueMultiple
            )
          SellOn = [] }

    let private preferredFootFor (position: Position) =
        match position with
        | AML
        | DL
        | WBL -> if bernoulli 0.75 then Left else Right
        | AMR
        | DR
        | WBR -> if bernoulli 0.75 then Right else Left
        | GK
        | DC
        | DM
        | MC
        | ML
        | MR
        | AMC
        | ST -> if bernoulli 0.80 then Right else Left

    // Stature by position and body-mass index of professional squads (Petri et al. 2024, Serie A: keepers near 193 cm,
    // defenders 186, midfielders 179, forwards 185, mean index 23.3), drawn a little shorter because generated leagues
    // reach far below the top division. Weight follows stature: drawn apart, tall players came out skeletal and short
    // ones round.
    let private bodyFor (position: Position) (age: int) (authoredHeight: int option) (authoredWeight: int option) =
        let stature, spread, massIndex =
            match position with
            | GK -> 190.0, 4.5, 23.3
            | DC -> 187.0, 4.5, 23.4
            | DL
            | DR -> 179.0, 4.5, 23.1
            | WBL
            | WBR -> 178.0, 4.5, 23.0
            | DM -> 182.0, 5.0, 23.3
            | MC
            | ML
            | MR -> 179.0, 5.0, 23.1
            | AMC -> 177.0, 5.0, 22.9
            | AML
            | AMR -> 176.0, 5.0, 22.8
            | ST -> 184.0, 5.5, 23.6

        // Both are always drawn, so what a mod states about a player moves nobody else's dice.
        let drawn =
            normalInt stature spread (int (stature - 2.6 * spread)) (int (stature + 2.6 * spread))

        let height = authoredHeight |> Option.defaultValue drawn

        let growing = Player.massIndexPerYear * float (max 0 (Player.grownAge - age))
        let metres = float height / 100.0
        let index = massIndex - growing
        let weigh index = index * metres * metres

        let weight =
            normalInt (weigh index) (weigh 1.1) (int (weigh (index - 2.6))) (int (weigh (index + 2.8)))

        height, authoredWeight |> Option.defaultValue weight

    /// The points a country's academies add to an attribute's mean, by the group of qualities it belongs to.
    let private cultureShift (culture: PlayingCulture) (attribute: string) =
        match attribute with
        | "BallControl"
        | "Passing"
        | "Dribbling" -> culture.Technique
        | "Strength"
        | "JumpingReach"
        | "Stamina"
        | "Heading" -> culture.Physique
        | "Pace"
        | "Acceleration"
        | "Agility" -> culture.Pace
        | "Tackling"
        | "Marking"
        | "Positioning" -> culture.Defending
        | _ -> 0

    let private attributeBiasFor (culture: PlayingCulture) (position: Position) (currentSkill: int) =
        let baseAbility = float currentSkill / 10.0
        let mutable shift = 0
        let atMean mean = normalInt (mean + float shift) 3.0 1 20
        let above delta = atMean (baseAbility + delta)
        let below delta = atMean (baseAbility - delta)
        let atBase () = atMean baseAbility

        fun (category: string) (attribute: string) ->
            shift <- cultureShift culture attribute

            match category, attribute, position with
            | "tech", "Finishing", ST -> above 4.0
            | "tech", "Finishing", _ -> below 2.0
            | "tech", "Crossing", (AML | AMR) -> above 3.0
            | "tech", "Tackling", (DC | DM) -> above 4.0
            | "tech", "Tackling", _ -> below 3.0
            | "tech", "Marking", DC -> above 4.0
            | "tech", "Marking", _ -> below 3.0
            | _ -> atBase ()

    let private buildPhysical (bias: string -> string -> int) : PhysicalStats =
        { Acceleration = bias "phys" "Acceleration"
          Pace = bias "phys" "Pace"
          Agility = bias "phys" "Agility"
          Balance = bias "phys" "Balance"
          JumpingReach = bias "phys" "JumpingReach"
          Stamina = bias "phys" "Stamina"
          Strength = bias "phys" "Strength" }

    let private buildTechnical (bias: string -> string -> int) : TechnicalStats =
        { Finishing = bias "tech" "Finishing"
          LongShots = bias "tech" "LongShots"
          Dribbling = bias "tech" "Dribbling"
          BallControl = bias "tech" "BallControl"
          Passing = bias "tech" "Passing"
          Crossing = bias "tech" "Crossing"
          Tackling = bias "tech" "Tackling"
          Marking = bias "tech" "Marking"
          Heading = bias "tech" "Heading"
          FreeKick = normalInt 8.0 4.0 1 20
          Penalty = normalInt 10.0 3.0 1 20 }

    let private buildMental (culture: PlayingCulture) (currentSkill: int) : MentalStats =
        let baseAbility = float currentSkill / 10.0

        { Aggression = normalInt 10.0 5.0 1 20
          Composure = normalInt baseAbility 3.0 1 20
          Vision = normalInt baseAbility 4.0 1 20
          Positioning = normalInt (baseAbility + float (cultureShift culture "Positioning")) 3.0 1 20
          Bravery = normalInt 10.0 4.0 1 20
          WorkRate = normalInt 12.0 3.0 1 20
          Concentration = normalInt baseAbility 2.0 1 20
          Leadership = normalInt 5.0 5.0 1 20 }

    let private buildGoalkeeping (position: Position) (currentSkill: int) : GoalkeeperStats =
        let baseAbility = float currentSkill / 10.0
        let mean = if position = GK then baseAbility + 5.0 else 3.0

        { Reflexes = normalInt mean 2.0 1 20
          Handling = normalInt mean 2.0 1 20
          Kicking = normalInt mean 4.0 1 20
          OneOnOne = normalInt mean 3.0 1 20
          AerialReach = normalInt mean 3.0 1 20 }

    let private randomName (namePool: NamePool) =
        let firstName =
            pickWeighted (namePool.FirstNames |> List.map (fun name -> 1.0, name))

        let lastName = pickWeighted (namePool.LastNames |> List.map (fun name -> 1.0, name))
        $"{firstName} {lastName}"

    let create
        (id: PlayerId)
        (position: Position)
        (clubId: ClubId)
        (countryData: CountryData)
        (leagueLevel: int)
        (stature: float)
        (year: int)
        : Player =
        let population = WorldEngineConfig.defaults.Population
        let age = ageForPosition position
        // The division sets the level a player reaches at his peak, the club's stature within it moves him up or
        // down; a younger one is still on his way to it.
        let peakSkill =
            currentSkillForLevel leagueLevel
            + int (round ((stature - 0.5) * 2.0 * population.GeneratedStatureSkillSpan))
            |> max 1

        let maturity =
            let span =
                float (population.GeneratedPeakAge - population.GeneratedMaturityStartAge)

            let progress =
                float (age - population.GeneratedMaturityStartAge) / span |> max 0.0 |> min 1.0

            population.GeneratedMaturityStartShare
            + (1.0 - population.GeneratedMaturityStartShare) * progress

        let currentSkill = int (round (float peakSkill * maturity))
        let height, weight = bodyFor position age None None

        { Id = id
          Name = randomName countryData.Names
          Birthday = DateTime(year - age, normalInt 6.0 3.0 1 12, normalInt 15.0 8.0 1 28)
          Nationality = countryData.Country.Code
          Position = position
          PreferredFoot = preferredFootFor position
          Height = height
          Weight = weight
          Look = PlayerLook.derive countryData.Appearance id
          Physical = buildPhysical (attributeBiasFor countryData.Culture position currentSkill)
          Technical = buildTechnical (attributeBiasFor countryData.Culture position currentSkill)
          Mental = buildMental countryData.Culture currentSkill
          Goalkeeping = buildGoalkeeping position currentSkill
          Fitness =
            { Condition = normalInt 95.0 5.0 75 100
              Fatigue = 0
              MatchFitness = normalInt 90.0 8.0 60 100
              RecentLoad = 0
              Rhythm = 50 }
          Mood = PlayerMood.create (normalInt 65.0 10.0 40 90)
          Status = Available
          CurrentSkill = currentSkill
          PotentialSkill = max peakSkill (potentialSkillFor currentSkill age)
          Reputation = currentSkill * 5
          Affiliation =
            Contracted(
                clubId,
                { Salary = Player.playerSalary currentSkill
                  ExpiryYear = contractExpiryFor year age
                  Clauses = generatedClauses currentSkill }
            )
          TrainingPlan = TrainingPlans.defaultPlanFor position age
          ExperienceModifiers = ExperienceModifiers.defaultModifiers
          SeasonStartSkill = currentSkill
          Kin = None
          History =
            [ { Club = clubId
                From = DateTime(year, 7, 1)
                Until = None
                Appearances = 0
                Goals = 0
                Youth = false
                SkillAtJoin = currentSkill } ] }

    /// Mod authors rate players 1..100 while the engine scale is 0..200, so ability is doubled.
    let createAuthored
        (id: PlayerId)
        (entry: PlayerEntry)
        (clubId: ClubId)
        (countryData: CountryData)
        (year: int)
        : Player =
        let currentSkill = entry.Rating * 2
        let height, weight = bodyFor entry.Position entry.Age entry.Height entry.Weight

        { Id = id
          Name = entry.Name
          Birthday = DateTime(year - entry.Age, normalInt 6.0 3.0 1 12, normalInt 15.0 8.0 1 28)
          Nationality = entry.Nationality |> Option.defaultValue countryData.Country.Code
          Position = entry.Position
          PreferredFoot =
            entry.PreferredFoot
            |> Option.defaultWith (fun () -> preferredFootFor entry.Position)
          Height = height
          Weight = weight
          Look = PlayerLookEntry.resolve countryData.Appearance id entry.Look
          Physical = buildPhysical (attributeBiasFor countryData.Culture entry.Position currentSkill)
          Technical = buildTechnical (attributeBiasFor countryData.Culture entry.Position currentSkill)
          Mental = buildMental countryData.Culture currentSkill
          Goalkeeping = buildGoalkeeping entry.Position currentSkill
          Fitness =
            { Condition = normalInt 95.0 5.0 75 100
              Fatigue = 0
              MatchFitness = normalInt 90.0 8.0 60 100
              RecentLoad = 0
              Rhythm = 50 }
          Mood = PlayerMood.create (normalInt 65.0 10.0 40 90)
          Status = Available
          CurrentSkill = currentSkill
          PotentialSkill = entry.Potential * 2
          Reputation = currentSkill * 5
          Affiliation =
            Contracted(
                clubId,
                { Salary = Player.playerSalary currentSkill
                  ExpiryYear = contractExpiryFor year entry.Age
                  Clauses = generatedClauses currentSkill }
            )
          TrainingPlan = TrainingPlans.defaultPlanFor entry.Position entry.Age
          ExperienceModifiers = ExperienceModifiers.defaultModifiers
          SeasonStartSkill = currentSkill
          Kin = None
          History =
            [ { Club = clubId
                From = DateTime(year, 7, 1)
                Until = None
                Appearances = 0
                Goals = 0
                Youth = false
                SkillAtJoin = currentSkill } ] }

    /// The age a boy enters an academy at.
    let prospectAge = 16

    /// A prospect enters at 16 with the skill the club's academy gives him. His potential is drawn by the academy, since
    /// the generic age table would put every prospect far below the clubs' own level.
    let createYouthProspect
        (id: PlayerId)
        (position: Position)
        (clubId: ClubId)
        (countryData: CountryData)
        (cohort: int)
        (skill: int)
        (potential: int)
        : Player =
        let player = create id position clubId countryData 2 0.5 cohort
        let bias = attributeBiasFor countryData.Culture position skill
        let _, weight = bodyFor position prospectAge (Some player.Height) None

        { player with
            Weight = weight
            // Drawn around the skill he arrives with: with a second-division senior's instead, a prospect grew into the
            // rating of a star and still played like one of them.
            Physical = buildPhysical bias
            Technical = buildTechnical bias
            Mental = buildMental countryData.Culture skill
            Goalkeeping = buildGoalkeeping position skill
            Birthday = DateTime(cohort - prospectAge, 7, 1)
            // The plan a senior player is given would hold a prospect on maintenance; he is on development at his age.
            TrainingPlan = TrainingPlans.defaultPlanFor position prospectAge
            Affiliation = YouthProspect clubId
            History =
                [ { Club = clubId
                    From = DateTime(cohort, 7, 1)
                    Until = None
                    Appearances = 0
                    Goals = 0
                    Youth = true
                    SkillAtJoin = skill } ]
            CurrentSkill = skill
            PotentialSkill = potential
            // What he has learnt since: measured from a senior's skill, every boy was news as a breakout in his first week.
            SeasonStartSkill = skill
            Fitness =
                { Condition = 100
                  Fatigue = 0
                  MatchFitness = 0
                  RecentLoad = 0
                  Rhythm = 50 } }
