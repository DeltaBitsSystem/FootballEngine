namespace FootballEngine.World.Phases

open FootballEngine

open System
open FootballEngine.Core.Match.DetMath
open FootballEngine.Domain
open FootballEngine.Stats
open FootballEngine.Core.Match
open FootballEngine.World

/// Weekly training: the develop / freshness / risk triangle.
///
/// Every contracted player trains every week under the plan on file (user club:
/// manager-set; others: role-based defaults from generation). One phase owns all of
/// it — growth, batteries, injuries, form decay — so there is exactly one place
/// where training behavior lives. All numbers come from BalanceConfig.Training;
/// rolls use the shared deterministic stream in Map key order.
module TrainingPhaseEngine =


    let private ageMult (cfg: TrainingConfig) (age: int) : float =
        if age <= 18 then cfg.AgeMultU18
        elif age <= 21 then cfg.AgeMultU21
        elif age <= 25 then cfg.AgeMultU25
        elif age <= 28 then cfg.AgeMultU28
        else 0.0

    // Attribute lenses per group. Growth always feeds the WEAKEST attribute of the
    // group first: training visibly rounds players instead of stacking one stat.
    let private groupAttrs (g: AttributeGroup) : ((Player -> int) * (int -> Player -> Player)) list =
        match g with
        | AttributeGroup.Finishing ->
            [ (fun p -> p.Technical.Finishing),
              (fun v p ->
                  { p with
                      Technical =
                          { p.Technical with
                              Finishing = min 20 v } })
              (fun p -> p.Technical.LongShots),
              (fun v p ->
                  { p with
                      Technical =
                          { p.Technical with
                              LongShots = min 20 v } }) ]
        | AttributeGroup.Creation ->
            [ (fun p -> p.Technical.Passing),
              (fun v p ->
                  { p with
                      Technical = { p.Technical with Passing = min 20 v } })
              (fun p -> p.Mental.Vision),
              (fun v p ->
                  { p with
                      Mental = { p.Mental with Vision = min 20 v } }) ]
        | AttributeGroup.Technique ->
            [ (fun p -> p.Technical.Dribbling),
              (fun v p ->
                  { p with
                      Technical =
                          { p.Technical with
                              Dribbling = min 20 v } })
              (fun p -> p.Technical.BallControl),
              (fun v p ->
                  { p with
                      Technical =
                          { p.Technical with
                              BallControl = min 20 v } })
              (fun p -> p.Technical.Crossing),
              (fun v p ->
                  { p with
                      Technical = { p.Technical with Crossing = min 20 v } }) ]
        | AttributeGroup.Defending ->
            [ (fun p -> p.Technical.Tackling),
              (fun v p ->
                  { p with
                      Technical = { p.Technical with Tackling = min 20 v } })
              (fun p -> p.Technical.Marking),
              (fun v p ->
                  { p with
                      Technical = { p.Technical with Marking = min 20 v } })
              (fun p -> p.Mental.Positioning),
              (fun v p ->
                  { p with
                      Mental = { p.Mental with Positioning = min 20 v } }) ]
        | AttributeGroup.Physical ->
            [ (fun p -> p.Physical.Pace),
              (fun v p ->
                  { p with
                      Physical = { p.Physical with Pace = min 20 v } })
              (fun p -> p.Physical.Stamina),
              (fun v p ->
                  { p with
                      Physical = { p.Physical with Stamina = min 20 v } })
              (fun p -> p.Physical.Strength),
              (fun v p ->
                  { p with
                      Physical = { p.Physical with Strength = min 20 v } }) ]
        | AttributeGroup.Mental ->
            [ (fun p -> p.Mental.Composure),
              (fun v p ->
                  { p with
                      Mental = { p.Mental with Composure = min 20 v } })
              (fun p -> p.Mental.Concentration),
              (fun v p ->
                  { p with
                      Mental =
                          { p.Mental with
                              Concentration = min 20 v } })
              (fun p -> p.Mental.Leadership),
              (fun v p ->
                  { p with
                      Mental = { p.Mental with Leadership = min 20 v } }) ]
        | AttributeGroup.Goalkeeping ->
            [ (fun p -> p.Goalkeeping.Reflexes),
              (fun v p ->
                  { p with
                      Goalkeeping =
                          { p.Goalkeeping with
                              Reflexes = min 20 v } })
              (fun p -> p.Goalkeeping.Handling),
              (fun v p ->
                  { p with
                      Goalkeeping =
                          { p.Goalkeeping with
                              Handling = min 20 v } })
              (fun p -> p.Goalkeeping.OneOnOne),
              (fun v p ->
                  { p with
                      Goalkeeping =
                          { p.Goalkeeping with
                              OneOnOne = min 20 v } }) ]

    let private growWeakest (lenses: ((Player -> int) * (int -> Player -> Player)) list) (p: Player) : Player =
        match lenses |> List.filter (fun (get, _) -> get p < 20) with
        | [] -> PlayerAttributes.moveAny 1 PlayerAttributes.outfield p
        | open' ->
            let get, set = open' |> List.minBy (fun (get, _) -> get p)
            set (get p + 1) p

    let private tiredFactor (cfg: TrainingConfig) (condition: int) : float =
        if condition < cfg.TiredConditionThreshold then
            cfg.TiredGrowthPenalty
        else
            1.0

    /// Best rating per area across the club's staff. Missing areas default to 10
    /// (league average = no effect); no medical staff means no injury reduction.
    type CoachRatings =
        { Attacking: int
          Defending: int
          Technical: int
          Fitness: int
          Mental: int
          Goalkeeping: int
          Youngsters: int
          Physio: int }

    let neutralCoaching: CoachRatings =
        { Attacking = 10
          Defending = 10
          Technical = 10
          Fitness = 10
          Mental = 10
          Goalkeeping = 10
          Youngsters = 10
          Physio = 0 }

    let coachingOf (gs: GameState) (clubId: ClubId) : CoachRatings =
        let staff = GameState.getStaff clubId gs

        let best (f: CoachingAttributes -> int) =
            staff
            |> List.filter Staff.isCoachingRole
            |> List.map (fun s -> f s.Attributes.Coaching)
            |> List.append [ 10 ]
            |> List.max

        let physio =
            staff
            |> List.filter (fun s ->
                match s.Role with
                | Physio
                | SportsScientist -> true
                | _ -> false)
            |> List.map (fun s -> max s.Attributes.Medical.Physiotherapy s.Attributes.Medical.SportsScience)
            |> List.append [ 0 ]
            |> List.max

        { Attacking = best _.Attacking
          Defending = best _.Defending
          Technical = best _.Technical
          Fitness = best _.Fitness
          Mental = best _.Mental
          Goalkeeping = best _.Goalkeeping
          Youngsters = best _.WorkingWithYoungsters
          Physio = physio }

    let private groupRating (g: AttributeGroup) (r: CoachRatings) : int =
        match g with
        | AttributeGroup.Finishing -> r.Attacking
        | AttributeGroup.Creation -> r.Technical
        | AttributeGroup.Technique -> r.Technical
        | AttributeGroup.Defending -> r.Defending
        | AttributeGroup.Physical -> r.Fitness
        | AttributeGroup.Mental -> r.Mental
        | AttributeGroup.Goalkeeping -> r.Goalkeeping

    let coachGrowthMult (cfg: TrainingConfig) (age: int) (group: AttributeGroup option) (r: CoachRatings) : float =
        let area =
            match group with
            | Some g -> 1.0 + cfg.CoachGrowthInfluence * float (groupRating g r - 10) / 10.0
            | None -> 1.0

        let youth =
            if age <= 21 then
                1.0 + cfg.YouthCoachBonus * float (r.Youngsters - 10) / 10.0
            else
                1.0

        max 0.0 (area * youth)

    /// How recent football moves what a man learns: 1 at half a match a week. An academy side plays its own matches,
    /// enough to learn from and less than a season of men's football.
    let rhythmFactor (cfg: TrainingConfig) (p: Player) : float =
        match p.Affiliation with
        | YouthProspect _ -> 1.0
        | _ -> 1.0 + cfg.RhythmGrowth * float (p.Fitness.Rhythm - 50) / 50.0

    /// The weekly chance that his skill rises a point. A share of the distance to his potential is covered every year,
    /// so the young and gifted grow fast and nobody reaches his ceiling overnight.
    let growthChanceWith
        (cfg: TrainingConfig)
        (age: int)
        (tilt: AttributeGroup option)
        (plan: IndividualPlan option)
        (gap: int)
        (condition: int)
        (ratings: CoachRatings)
        : float =
        let yearly =
            match plan with
            | Some(Develop g) ->
                let emphasis = if tilt = Some g then 1.0 + cfg.TiltBonus else 1.0
                cfg.DevelopRate * emphasis * coachGrowthMult cfg age (Some g) ratings
            | Some Perform -> cfg.PerformRate * coachGrowthMult cfg age None ratings
            | _ -> 0.0

        float (max 0 gap) * yearly * ageMult cfg age * tiredFactor cfg condition / 52.0

    let growthChance
        (cfg: TrainingConfig)
        (age: int)
        (tilt: AttributeGroup option)
        (plan: IndividualPlan option)
        (gap: int)
        (condition: int)
        : float =
        growthChanceWith cfg age tilt plan gap condition neutralCoaching

    let injuryChanceWith (cfg: TrainingConfig) (planAdd: float) (condition: int) (physio: int) : float =
        let tiredness = 1.0 - float condition / 100.0
        let risk = cfg.BaseInjuryRisk + tiredness * cfg.TiredInjuryScale + planAdd
        max 0.0 (risk - cfg.PhysioInjuryReduction * float physio / 20.0 * risk)

    let injuryChance (cfg: TrainingConfig) (planAdd: float) (condition: int) : float =
        injuryChanceWith cfg planAdd condition 0

    let batteryDeltas (cfg: TrainingConfig) (plan: IndividualPlan option) : int * int =
        match plan with
        | None -> cfg.RehabConditionGain, 0
        | Some(Develop _) -> -cfg.DevelopConditionCost, cfg.DevelopFitnessGain
        | Some Perform -> cfg.PerformConditionGain, cfg.PerformFitnessGain
        | Some Rest -> cfg.RestConditionGain, -cfg.RestFitnessLoss

    /// What a week of training works on for one player; the client names it in the player's language.
    type TrainingTarget =
        | TargetGroup of AttributeGroup
        | TargetSharpness
        | TargetRecovery

    type WeeklyPreview =
        { GrowthPct: float
          Target: TrainingTarget
          ConditionDelta: int
          FitnessDelta: int
          InjuryPct: float }

    /// What the UI shows before the week runs: same formulas, no rolls.
    /// previewWith threads real staff ratings; preview assumes neutral coaching.
    let previewWith
        (cfg: TrainingConfig)
        (date: DateTime)
        (tilt: AttributeGroup option)
        (recoveryWeek: bool)
        (ratings: CoachRatings)
        (p: Player)
        : WeeklyPreview =
        let r = ratings
        let plan = TrainingPlans.effectivePlan p
        let age = Player.age date p
        let gap = p.PotentialSkill - p.CurrentSkill

        let planAdd =
            match plan with
            | Some(Develop _) -> cfg.DevelopInjuryAdd
            | _ -> 0.0

        let condDelta, fitDelta = batteryDeltas cfg plan

        let target =
            match plan with
            | None -> TargetRecovery
            | Some(Develop g) -> TargetGroup g
            | Some Perform -> TargetSharpness
            | Some Rest -> TargetRecovery

        { GrowthPct =
            growthChanceWith cfg age tilt plan gap p.Fitness.Condition r
            * rhythmFactor cfg p
            * 100.0
          Target = target
          ConditionDelta =
            condDelta
            + cfg.WeeklyConditionRecovery
            + (if recoveryWeek then cfg.RecoveryConditionGain else 0)
          FitnessDelta = fitDelta
          InjuryPct = injuryChanceWith cfg planAdd p.Fitness.Condition r.Physio * 100.0 }

    let preview
        (cfg: TrainingConfig)
        (date: DateTime)
        (tilt: AttributeGroup option)
        (recoveryWeek: bool)
        (p: Player)
        : WeeklyPreview =
        previewWith cfg date tilt recoveryWeek neutralCoaching p

    /// A tenth of the attributes behind a rating move with each point of it, so what a man is rated is what he plays
    /// like: two for an outfielder, one in the group he works on and one anywhere. A keeper has a quarter more of them.
    let private raise (group: AttributeGroup option) (p: Player) : Player =
        let every =
            if p.Position = GK then
                PlayerAttributes.keeper
            else
                PlayerAttributes.outfield

        let first =
            match group with
            | Some g -> growWeakest (groupAttrs g) p
            | None when p.Position = GK -> PlayerAttributes.moveAny 1 PlayerAttributes.hands p
            | None -> PlayerAttributes.moveAny 1 every p

        let second = PlayerAttributes.moveAny 1 every first

        let grown =
            if p.Position = GK && rollProbability () < 0.5 then
                PlayerAttributes.moveAny 1 PlayerAttributes.hands second
            else
                second

        { grown with
            CurrentSkill = p.CurrentSkill + 1 }

    let private applyGrowth
        (cfg: TrainingConfig)
        (age: int)
        (tilt: AttributeGroup option)
        (plan: IndividualPlan option)
        (ratings: CoachRatings)
        (facility: float)
        (p: Player)
        : Player =
        let gap = p.PotentialSkill - p.CurrentSkill

        // The training centre scales the chance the coaches give: better pitches, gyms and analysts, more growth.
        let chance =
            growthChanceWith cfg age tilt plan gap p.Fitness.Condition ratings
            * facility
            * rhythmFactor cfg p

        match plan with
        | Some(Develop AttributeGroup.Goalkeeping) when p.Position <> GK -> p
        | Some plan when gap > 0 && rollProbability () < chance ->
            match plan with
            | Develop g -> raise (Some g) p
            | _ -> raise None p
        | _ -> p

    /// The legs go first and the head stays: one point of the body and one of the body or the feet with each point of
    /// skill, so an old player reads the game as he did and arrives later.
    let private applyDecline (cfg: TrainingConfig) (age: int) (p: Player) : Player =
        if age < cfg.DeclineStartAge then
            p
        else
            let rawChance =
                cfg.DeclineChance + cfg.DeclineChancePerYear * float (age - cfg.DeclineStartAge)

            // Goalkeepers age more gracefully than outfielders.
            let chance = if p.Position = GK then rawChance * 0.55 else rawChance

            if rollProbability () < chance then
                let worn =
                    p
                    |> PlayerAttributes.moveAny -1 PlayerAttributes.body
                    |> PlayerAttributes.moveAny
                        -1
                        (if p.Position = GK then
                             PlayerAttributes.body @ PlayerAttributes.hands
                         else
                             PlayerAttributes.body @ PlayerAttributes.feet)

                { worn with
                    CurrentSkill = max 1 (p.CurrentSkill - 1) }
            else
                p

    let private applyBatteries (cfg: TrainingConfig) (plan: IndividualPlan option) (p: Player) : Player =
        let condDelta, fitDelta = batteryDeltas cfg plan

        { p with
            Fitness =
                { p.Fitness with
                    Condition = Scale.clamp100 (p.Fitness.Condition + condDelta + cfg.WeeklyConditionRecovery)
                    MatchFitness = Scale.clamp100 (p.Fitness.MatchFitness + fitDelta)
                    Rhythm = int (round (float p.Fitness.Rhythm * (1.0 - cfg.RhythmDecay))) } }

    let private applyHealthTransition (plan: IndividualPlan option) (p: Player) : Player =
        let transition = Training.healthTransition plan

        { p with
            Fitness =
                { p.Fitness with
                    Fatigue = Scale.clamp100 (p.Fitness.Fatigue + transition.FatigueDelta)
                    RecentLoad = Scale.clamp100 (p.Fitness.RecentLoad + transition.LoadDelta) } }

    let private applyRecoveryEmphasis (cfg: TrainingConfig) (p: Player) : Player =
        { p with
            Fitness =
                { p.Fitness with
                    Condition = Scale.clamp100 (p.Fitness.Condition + cfg.RecoveryConditionGain) } }

    let private maybeInjure (cfg: TrainingConfig) (planAdd: float) (physio: int) (date: DateTime) (p: Player) : Player =
        if rollProbability () < injuryChanceWith cfg planAdd p.Fitness.Condition physio then
            { p with
                Status = Injured(InjurySeverity.Minor, date.AddDays(7.0)) }
        else
            p

    let private decayForm (mods: ExperienceModifiers) : ExperienceModifiers =
        let decay = 0.95

        { ShootingConfidence = 1.0 + (mods.ShootingConfidence - 1.0) * decay
          PassingRhythm = 1.0 + (mods.PassingRhythm - 1.0) * decay
          DuelMentality = 1.0 + (mods.DuelMentality - 1.0) * decay
          HighPressureBonus = 1.0 + (mods.HighPressureBonus - 1.0) * decay }

    let trainPlayerWithRatings
        (cfg: TrainingConfig)
        (date: DateTime)
        (tilt: AttributeGroup option)
        (recoveryWeek: bool)
        (ratings: CoachRatings)
        (facility: float)
        (p: Player)
        : Player =
        let age = Player.age date p
        let plan = TrainingPlans.effectivePlan p

        let planAdd =
            match plan with
            | Some(Develop _) -> cfg.DevelopInjuryAdd
            | _ -> 0.0

        p
        |> applyBatteries cfg plan
        |> applyHealthTransition plan
        |> (fun q -> if recoveryWeek then applyRecoveryEmphasis cfg q else q)
        |> applyGrowth cfg age tilt plan ratings facility
        |> applyDecline cfg age
        |> maybeInjure cfg planAdd ratings.Physio date
        |> fun q ->
            { q with
                ExperienceModifiers = decayForm q.ExperienceModifiers }

    let trainPlayer
        (cfg: TrainingConfig)
        (date: DateTime)
        (tilt: AttributeGroup option)
        (recoveryWeek: bool)
        (p: Player)
        : Player =
        // Neutral coaching at a neutral training centre.
        trainPlayerWithRatings cfg date tilt recoveryWeek neutralCoaching 1.0 p

    // Each player's rolls get their own scope: the unseeded fallback is a thread-local generator, so the same
    // career would grow, decline and injure differently per run and per thread, and map order must not matter.
    let private seeded (executionSeed: uint64) (date: DateTime) (stream: string) (playerId: int) work =
        FootballEngine.RNG.withSeed
            (FootballEngine.World.Pulse.PulseRandom.seedFor executionSeed date stream playerId)
            work

    // Each player trains under his own seed and the RNG scope is per thread, so players train in parallel and the
    // week is the same whatever thread trains whom. Coaching is read once per club before, since a shared cache filled
    // during the parallel pass would race; the players map is then built once instead of by one add per player.
    let applyWeekly (cfg: TrainingConfig) (engine: WorldEngineConfig) (date: DateTime) (gs: GameState) : GameState =
        // What the manager himself adds to his youngsters, over the coaches and the ground the club has.
        let manager = ManagerAbilities.youthGrowth engine.Character gs
        let tilt = Training.tiltOf gs.TeamEmphasis
        let recoveryWeek = gs.TeamEmphasis = EmRecovery
        let managedClub = GameState.managedClub gs

        let players = gs.Players |> Map.toArray

        let coaches =
            players
            |> Array.choose (fun (_, p) -> Player.clubOf p)
            |> Array.distinct
            |> Array.Parallel.map (fun clubId ->
                let facility =
                    gs.Clubs
                    |> Map.tryFind clubId
                    |> Option.map (FootballEngine.World.ClubInfrastructure.trainingFactor engine.Infrastructure)
                    |> Option.defaultValue 1.0

                clubId, (coachingOf gs clubId, facility))
            |> dict

        let trained =
            players
            |> Array.Parallel.map (fun (id, p) ->
                match p.Affiliation with
                // An academy trains its prospects under the club's own coaches, so they grow with the squad's plans.
                | Contracted(clubId, _)
                | YouthProspect clubId ->
                    let managed = managedClub = Some clubId
                    let playerTilt = if managed then tilt else None
                    let recovery = recoveryWeek && managed

                    id,
                    seeded gs.ExecutionSeed date "training-week" (int p.Id) (fun () ->
                        let ratings, facility = coaches[clubId]

                        let facility =
                            if managed && Player.age date p <= engine.Character.YoungAge then
                                facility * manager
                            else
                                facility

                        trainPlayerWithRatings cfg date playerTilt recovery ratings facility p)
                | _ -> id, p)

        { gs with
            Players = Map.ofArray trained
            TrainingWeeksApplied = gs.TrainingWeeksApplied + 1 }

    /// Season-sim fast path: condition costs and cumulative injury risk only, no growth
    /// rolls (matches the old bulk semantics for long simulations).
    let applyBulk (cfg: TrainingConfig) (date: DateTime) (weeks: int) (gs: GameState) : GameState =
        if weeks <= 0 then
            gs
        else
            let costOf (plan: IndividualPlan option) =
                match plan with
                | None -> -cfg.RehabConditionGain
                | Some(Develop _) -> cfg.DevelopConditionCost
                | Some Perform -> -cfg.PerformConditionGain
                | Some Rest -> -cfg.RestConditionGain

            { gs with
                Players =
                    gs.Players
                    |> Map.map (fun _ p ->
                        match p.Affiliation with
                        | Contracted _ ->
                            let plan = TrainingPlans.effectivePlan p

                            let planAdd =
                                match plan with
                                | Some(Develop _) -> cfg.DevelopInjuryAdd
                                | _ -> 0.0

                            let tiredness = 1.0 - float p.Fitness.Condition / 100.0
                            let weeklyRisk = cfg.BaseInjuryRisk + tiredness * cfg.TiredInjuryScale + planAdd
                            let cumulative = 1.0 - (1.0 - weeklyRisk) ** float weeks

                            { p with
                                Fitness =
                                    { p.Fitness with
                                        Condition = Scale.clamp100 (p.Fitness.Condition - costOf plan * weeks) }
                                Status =
                                    if
                                        seeded gs.ExecutionSeed date "training-bulk" (int p.Id) rollProbability < cumulative
                                    then
                                        Injured(InjurySeverity.Minor, date.AddDays(14.0))
                                    else
                                        p.Status }
                        | _ -> p) }

module TrainingPhase =

    let makeWithBalance (balance: BalanceConfig) : WorldPhase =
        { Tag = Development
          Run =
            fun _clock state ->
                TrainingPhaseEngine.applyWeekly balance.Training balance.World.Engine state.CurrentDate state }
