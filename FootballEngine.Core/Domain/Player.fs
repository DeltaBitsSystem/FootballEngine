namespace FootballEngine.Domain

open FootballEngine

open System

type PreferredFoot =
    | Left
    | Right
    | Both

type InjurySeverity =
    | Minor
    | Moderate
    | Major
    | Severe

type PlayerStatus =
    | Available
    | Suspended of matchesBanned: int
    | Injured of InjurySeverity * until: DateTime

type ContractInfo = { Salary: Money; ExpiryYear: int }

type PlayerAffiliation =
    | Contracted of clubId: ClubId * contract: ContractInfo
    | FreeAgent
    | YouthProspect of clubId: ClubId
    | Retired

type PhysicalStats =
    { Acceleration: int
      Pace: int
      Agility: int
      Balance: int
      JumpingReach: int
      Stamina: int
      Strength: int }

type TechnicalStats =
    { Finishing: int
      LongShots: int
      Dribbling: int
      BallControl: int
      Passing: int
      Crossing: int
      Tackling: int
      Marking: int
      Heading: int
      FreeKick: int
      Penalty: int }

type MentalStats =
    { Aggression: int
      Composure: int
      Vision: int
      Positioning: int
      Bravery: int
      WorkRate: int
      Concentration: int
      Leadership: int }

type GoalkeeperStats =
    { Reflexes: int
      Handling: int
      Kicking: int
      OneOnOne: int
      AerialReach: int }

/// One stay at a club: when it began and, once he has left, when it ended. Stats are what he did while he was there.
type PlayerSpell =
    {
        Club: ClubId
        From: DateTime
        /// Empty while the spell is open, i.e. while he is still at the club.
        Until: DateTime option
        Appearances: int
        Goals: int
        /// Opened as a prospect in the academy; such a spell makes the club home to him whatever its length.
        Youth: bool
        /// His skill when the spell opened: the baseline a wage grievance measures growth from.
        SkillAtJoin: int
    }

type Player =
    {
        Id: PlayerId
        Name: string
        Birthday: DateTime
        Nationality: CountryCode
        Position: Position
        PreferredFoot: PreferredFoot
        Height: int
        Weight: int
        Physical: PhysicalStats
        Technical: TechnicalStats
        Mental: MentalStats
        Goalkeeping: GoalkeeperStats
        Condition: int
        Fatigue: int
        MatchFitness: int
        RecentLoad: int
        Morale: int
        Status: PlayerStatus
        CurrentSkill: int
        PotentialSkill: int
        Reputation: int
        Affiliation: PlayerAffiliation
        TrainingPlan: IndividualPlan
        ExperienceModifiers: ExperienceModifiers
        Unrest: UnrestReason option
        /// Consecutive weeks out of the starting XI while a regular; drives LackOfMinutes unrest.
        BenchWeeks: int
        /// Consecutive weeks with unrest; drives the transfer request.
        UnrestWeeks: int
        /// The player asked to leave: AI clubs treat him as available to anyone.
        TransferListed: bool
        /// Skill when the season started; the baseline for breakout detection.
        SeasonStartSkill: int
        /// Every club he has been affiliated with, newest first. Bounded by PeopleConfig.MaxSpellsKept.
        History: PlayerSpell list
    }

module PlayerHealth =

    let clamp value = max 0 (min 100 value)

    let weeklyLoad (plan: IndividualPlan option) =
        match plan with
        | None -> 0
        | Some Rest -> 5
        | Some Perform -> 25
        | Some(Develop _) -> 40

    let recover (recovery: int) (p: Player) =
        { p with
            Fatigue = clamp (p.Fatigue - recovery)
            RecentLoad = clamp (p.RecentLoad - recovery) }

    let applyTrainingLoad (load: int) (p: Player) =
        { p with
            Fatigue = clamp (p.Fatigue + load)
            RecentLoad = clamp (p.RecentLoad + load) }

/// The player's memory of clubs. Every affiliation change goes through `moveTo`, so the open spell always names the club
/// he is at, and a closed spell always says when he left it.
module PlayerSpells =

    /// Days in a season, used to measure how long a spell lasted in seasons.
    let private daysPerSeason = 365.25

    /// Spells kept per player, newest first. A journeyman changes club about a dozen times in a career; 30 keeps loops
    /// and loans without letting a long career grow the save without bound.
    let private maxKept = 30

    let current (p: Player) : PlayerSpell option =
        p.History |> List.tryFind (fun s -> s.Until.IsNone)

    /// Fits the history to a new affiliation (`club` None when he leaves football, becomes free or retires). Staying at the
    /// club he is at changes nothing, so a promoted prospect keeps the youth spell he is remembered by.
    let moveTo (date: DateTime) (club: ClubId option) (youth: bool) (p: Player) : Player =
        match current p, club with
        | Some spell, Some c when spell.Club = c -> p
        | None, None -> p
        | _ ->
            let closed =
                p.History
                |> List.map (fun s -> if s.Until.IsNone then { s with Until = Some date } else s)

            let history =
                match club with
                | Some c ->
                    { Club = c
                      From = date
                      Until = None
                      Appearances = 0
                      Goals = 0
                      Youth = youth
                      SkillAtJoin = p.CurrentSkill }
                    :: closed
                | None -> closed

            { p with
                History = history |> List.truncate maxKept }

    /// A match the player played for `club`, counted on the spell he has there. A player without an open spell at the
    /// club (a history that was never recorded) keeps his history unchanged.
    let recordMatch (club: ClubId) (goals: int) (p: Player) : Player =
        let count (s: PlayerSpell) =
            if s.Until.IsNone && s.Club = club then
                { s with
                    Appearances = s.Appearances + 1
                    Goals = s.Goals + goals }
            else
                s

        { p with
            History = p.History |> List.map count }

    /// A closed spell that makes the club home to the player: any youth spell, or a senior one of HomeSpellSeasons.
    let isHomeSpell (config: PeopleConfig) (spell: PlayerSpell) : bool =
        match spell.Until with
        | None -> false
        | Some until ->
            spell.Youth
            || (until - spell.From).TotalDays / daysPerSeason >= float config.HomeSpellSeasons

    /// Whether the player once belonged to `club` in a way that makes it home to him (the homecoming and revenge test).
    let isFormerHome (config: PeopleConfig) (club: ClubId) (p: Player) : bool =
        p.History |> List.exists (fun s -> s.Club = club && isHomeSpell config s)

module Player =
    let age (currentDate: DateTime) (p: Player) =
        let years = currentDate.Year - p.Birthday.Year

        if currentDate < p.Birthday.AddYears(years) then
            years - 1
        else
            years

    let playerValue (skill: int) : Money =
        Money.ofDecimal (decimal (max 0 (skill - 30) |> fun x -> x * x * 800))

    let playerSalary (skill: int) : Money =
        Money.ofDecimal (decimal (max 0 (skill - 20) |> fun x -> x * x * 5 + 500))

    let clubOf (p: Player) : ClubId option =
        match p.Affiliation with
        | Contracted(clubId, _)
        | YouthProspect clubId -> Some clubId
        | FreeAgent
        | Retired -> None

    let contractOf (p: Player) : ContractInfo option =
        match p.Affiliation with
        | Contracted(_, contract) -> Some contract
        | _ -> None

    let profile (p: Player) (pw: ProfileWeights) : BehavioralProfile =
        let norm x = float x / 20.0
        let clamp01 v = Math.Clamp(v, 0.0, 1.0)

        let tech = p.Technical
        let mental = p.Mental
        let phys = p.Physical

        let positionalFreedom =
            clamp01 (
                norm mental.Positioning * pw.PositionalFreedom_PositioningWeight
                + norm mental.Vision * pw.PositionalFreedom_VisionWeight
                + norm phys.Stamina * pw.PositionalFreedom_StaminaWeight
                + norm mental.Concentration * pw.PositionalFreedom_ConcentrationWeight
                + norm phys.Balance * pw.PositionalFreedom_BalanceWeight
                + norm phys.Agility * pw.PositionalFreedom_AgilityWeight
            )

        let attackingDepth =
            let posBase =
                match p.Position with
                | GK -> 0.0
                | DC
                | DM -> 0.05
                | DL
                | DR
                | WBL
                | WBR -> 0.25
                | MC -> 0.35
                | ML
                | MR
                | AML
                | AMR -> 0.55
                | AMC -> 0.65
                | ST -> 0.85

            clamp01 (
                posBase * pw.AttackingDepth_PositionBaseMultiplier
                + norm phys.Pace * pw.AttackingDepth_PaceWeight
                + norm phys.Acceleration * pw.AttackingDepth_AccelerationWeight
                + norm tech.Finishing * pw.AttackingDepth_FinishingWeight
                + norm mental.Composure * pw.AttackingDepth_ComposureWeight
                + norm phys.Stamina * pw.AttackingDepth_StaminaWeight
            )

        let lateralTendency =
            let baseFromPosition =
                match p.Position with
                | GK
                | DC
                | DM
                | MC
                | AMC
                | ST -> 0.0
                | DL
                | ML
                | AML -> -0.7
                | DR
                | MR
                | AMR -> 0.7
                | WBL -> -0.85
                | WBR -> 0.85

            Math.Clamp(
                baseFromPosition
                + norm tech.Crossing * pw.LateralTendency_CrossingWeight
                + norm phys.Pace * pw.LateralTendency_PaceWeight,
                -1.0,
                1.0
            )

        let defensiveHeight =
            let posBase =
                match p.Position with
                | GK -> 1.0
                | DC -> 0.90
                | DL
                | DR
                | WBL
                | WBR -> 0.75
                | DM -> 0.70
                | MC
                | ML
                | MR -> 0.45
                | AML
                | AMR
                | AMC -> 0.25
                | ST -> 0.10

            clamp01 (
                posBase * pw.DefensiveHeight_PositionBaseMultiplier
                + norm mental.WorkRate * pw.DefensiveHeight_WorkRateWeight
                + norm tech.Tackling * pw.DefensiveHeight_TacklingWeight
                + norm mental.Positioning * pw.DefensiveHeight_PositioningWeight
                + norm phys.Stamina * pw.DefensiveHeight_StaminaWeight
            )

        let pressingIntensity =
            clamp01 (
                norm phys.Stamina * pw.PressingIntensity_StaminaWeight
                + norm mental.WorkRate * pw.PressingIntensity_WorkRateWeight
                + norm mental.Aggression * pw.PressingIntensity_AggressionWeight
                + norm phys.Pace * pw.PressingIntensity_PaceWeight
                + norm mental.Concentration * pw.PressingIntensity_ConcentrationWeight
            )

        let riskAppetite =
            clamp01 (
                norm tech.Passing * pw.RiskAppetite_PassingWeight
                + norm tech.LongShots * pw.RiskAppetite_LongShotsWeight
                + norm mental.Vision * pw.RiskAppetite_VisionWeight
                + norm mental.Composure * pw.RiskAppetite_ComposureWeight
                + norm tech.Dribbling * pw.RiskAppetite_DribblingWeight
                + norm mental.Bravery * pw.RiskAppetite_BraveryWeight
            )

        let directness =
            clamp01 (
                norm tech.Finishing * pw.Directness_FinishingWeight
                + norm phys.Pace * pw.Directness_PaceWeight
                + norm phys.Acceleration * pw.Directness_AccelerationWeight
                + norm mental.Aggression * pw.Directness_AggressionWeight
                + norm tech.Dribbling * pw.Directness_DribblingWeight
                + norm phys.Strength * pw.Directness_StrengthWeight
                + (1.0 - norm tech.Passing) * pw.Directness_InversePassingWeight
            )

        let creativityWeight =
            clamp01 (
                norm tech.Passing * pw.CreativityWeight_PassingWeight
                + norm mental.Vision * pw.CreativityWeight_VisionWeight
                + norm tech.BallControl * pw.CreativityWeight_BallControlWeight
                + norm tech.Dribbling * pw.CreativityWeight_DribblingWeight
                + norm mental.Composure * pw.CreativityWeight_ComposureWeight
                + norm tech.Crossing * pw.CreativityWeight_CrossingWeight
            )

        let aerialThreat =
            clamp01 (
                clamp01 (float phys.JumpingReach / 20.0) * pw.AerialThreat_JumpingReachWeight
                + norm tech.Heading * pw.AerialThreat_HeadingWeight
                + norm phys.Strength * pw.AerialThreat_StrengthWeight
                + norm mental.Bravery * pw.AerialThreat_BraveryWeight
            )

        let holdUpPlay =
            clamp01 (
                norm phys.Strength * pw.HoldUpPlay_StrengthWeight
                + norm tech.BallControl * pw.HoldUpPlay_BallControlWeight
                + norm mental.Composure * pw.HoldUpPlay_ComposureWeight
                + norm tech.Passing * pw.HoldUpPlay_PassingWeight
                + norm tech.Heading * pw.HoldUpPlay_HeadingWeight
                + norm phys.Balance * pw.HoldUpPlay_BalanceWeight
            )

        { PositionalFreedom = positionalFreedom
          AttackingDepth = attackingDepth
          LateralTendency = lateralTendency
          DefensiveHeight = defensiveHeight
          PressingIntensity = pressingIntensity
          RiskAppetite = riskAppetite
          Directness = directness
          CreativityWeight = creativityWeight
          AerialThreat = aerialThreat
          HoldUpPlay = holdUpPlay }
