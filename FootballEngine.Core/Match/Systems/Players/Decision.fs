namespace FootballEngine.Core.Match

/// The carrier's mind: turns football judgement into one bounded choice so
/// behaviour is a utility-weighted selection from a small option set
/// (shot/pass/cross/dribble/clear), never a scripted trigger. The choice is
/// stored as a typed proposal that Actions executes later — deciding and
/// doing stay decoupled. Deterministic: all randomness comes from the threaded
/// Rng, so the same situation always picks the same option.
module PlayerDecision =

    /// One formula for xG, shared with the shot system: the carrier's belief
    /// and the strike's value must agree, or decisions would chase a different
    /// number than physics delivers.
    /// What a shot from `slot` is judged on: its distance to goal, the shooter's Finishing, the opponents pressing him
    /// and those in the lane. The carrier's options and BeliefAudit both read it.
    let shotInputs
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        : struct (float * float * float * int * int) =
        let frame = (MatchWorld.team world side).Frame
        let x, y = MatchWorld.posX frame slot, MatchWorld.posY frame slot
        let e = ctx.Config.ExpectedValue

        struct (MatchMath.distanceToGoal side x y,
                MatchMath.goalAngle side x y,
                float (MatchWorld.profileOf ctx side slot).Finishing,
                MatchWorld.opponentsNear world side x y (float e.ShotPressureRadius),
                DecisionValue.shotBlockers e world side x y)

    let xGValue (ctx: MatchContext) (world: World) (side: ClubSide) (slot: int) : float =
        let e = ctx.Config.ExpectedValue
        let struct (_, angle, finishing, near, blocked) = shotInputs ctx world side slot
        MatchMath.xGFrom e angle finishing (DecisionValue.shotOpenness e near blocked)

    let private offsideRiskFromLine (line: float<meter>) (side: ClubSide) (rx: float<meter>) : bool =
        let dir = MatchMath.goalDirection side

        if dir > 0.0 then
            float rx > float line
        else
            float rx < float line

    // R6 — pure memory terms, shared by `choose` and the test suite so the
    // behaviour is verifiable without simulating a whole match.
    /// R6 — failing passes cool the next one: the penalty grows with the
    /// memory of failures, so a player in a bad streak chooses safer options.
    let passMemoryPenalty (cfg: MatchContext) (mem: PlayerMemory) : float =
        if mem.PassFailMod > 0.25 then
            cfg.Config.Actions.MemoryPassFailWeight * mem.PassFailMod
        else
            0.0

    /// R6 — duel form feeds confidence: past success makes dribbling more
    /// attractive and past failure less, so risk-taking follows the streak.
    let duelMemoryBias (cfg: MatchContext) (mem: PlayerMemory) : float =
        cfg.Config.Actions.MemoryDuelWeight * (mem.DuelSuccessMod - mem.DuelFailMod)

    /// R6 — a goal-less run cools shooting: only negative shot memory ever
    /// damps the shot, so form can hold a player back but never inflate him.
    let shotMemoryBias (cfg: MatchContext) (mem: PlayerMemory) : float =
        cfg.Config.Actions.MemoryPassFailWeight
        * (if mem.ShotSuccessMod < 0.0 then mem.ShotSuccessMod else 0.0)

    /// The player's own mean skill. Option preferences read each skill against it: a player better at everything
    /// is better at executing every option, not keener on the options with more skill terms, which made stronger
    /// sides pass instead of shooting and weaker sides shoot more.
    let ownLevel (p: PlayerProfile) : float =
        float (
            p.Pace
            + p.Strength
            + p.Stamina
            + p.Agility
            + p.Vision
            + p.Passing
            + p.Finishing
            + p.Crossing
            + p.Dribbling
            + p.Tackling
            + p.Marking
            + p.Positioning
            + p.Anticipation
            + p.Composure
            + p.Teamwork
            + p.DecisionMaking
        )
        / 16.0

    /// Cognitive decision archetype derived purely from a player's profile relative to his own mean level,
    /// giving players with similar overall ratings distinct on-pitch identities without breaking expected-value parity.
    [<Struct>]
    type CognitiveArchetype =
        | Metronome
        | DirectDribbler
        | LineBreaker
        | Poacher
        | Balanced

    let archetypeOf (p: PlayerProfile) : CognitiveArchetype =
        let level = ownLevel p

        let metronome =
            (float p.Passing + float p.Composure + float p.Teamwork) / 3.0 - level

        let dribbler = (float p.Dribbling + float p.Agility + float p.Flair) / 3.0 - level

        let breaker =
            (float p.Vision + float p.Anticipation + float p.Passing) / 3.0 - level

        let poacher =
            (float p.Finishing + float p.Positioning + float p.Anticipation) / 3.0 - level

        let threshold = 4.0

        if
            dribbler >= threshold
            && dribbler >= metronome
            && dribbler >= breaker
            && dribbler >= poacher
        then
            DirectDribbler
        elif breaker >= threshold && breaker >= metronome && breaker >= poacher then
            LineBreaker
        elif poacher >= threshold && poacher >= metronome then
            Poacher
        elif metronome >= threshold then
            Metronome
        else
            Balanced

    /// Ideal-observer judgment degradation: returns the bounded evaluation noise amplitude (on the goal-probability
    /// scale) for a player given DecisionMaking, Composure under pressure, and cognitive vitality. An ideal 99-stat
    /// fresh player evaluates exact expected value (~0 noise); lower stats or high pressure induce human misreads.
    let judgmentDegradation (cfg: IntelligenceConfig) (p: PlayerProfile) (cognitive: float) (pressure: int) : float =
        let dmLoss = MatchMath.clamp01 (1.0 - float p.DecisionMaking / 100.0)
        let compLoss = MatchMath.clamp01 (1.0 - float p.Composure / 100.0)
        let pressLoad = MatchMath.clamp01 (float pressure * 0.5)
        let fatigueLoss = MatchMath.clamp01 (1.0 - cognitive)

        dmLoss * cfg.JudgmentNoiseScale
        + pressLoad * compLoss * cfg.LowComposureNoiseBoost
        + fatigueLoss * cfg.JudgmentNoiseScale * 0.5

    /// Deterministic signed evaluation perturbation in [-1, +1] derived from tick, slot, and option identity so the
    /// same match state always yields identical choices without touching the sporting RNG stream.
    let private deterministicUnitNoise (tick: int<subtick>) (slot: int) (code: int) (target: int) : float =
        let mutable h =
            uint32 (int tick) * 2654435761u
            ^^^ (uint32 slot * 2246822519u)
            ^^^ (uint32 code * 3266489917u)
            ^^^ (uint32 (target + 7) * 668265263u)

        h <- (h ^^^ (h >>> 16)) * 2246822507u
        h <- (h ^^^ (h >>> 13)) * 3266489909u
        h <- h ^^^ (h >>> 16)
        (float (h &&& 0xFFFFu) / 32767.5) - 1.0

    /// A cognitively tired carrier settles for the obvious choice: a colder softmax.
    let effectiveTemperature (cfg: BalanceConfig) (cognitive: float) : float =
        cfg.ExpectedValue.Temperature * (0.4 + 0.6 * cognitive)

    /// Tackling of the nearest opponent: he is the one who contests a carry.
    let private nearestTackler (ctx: MatchContext) (world: World) (side: ClubSide) (x: float<meter>) (y: float<meter>) =
        let opp = MatchWorld.team world (MatchWorld.oppOf side)
        let mutable best = System.Double.PositiveInfinity
        let mutable tackling = 50.0

        for s in MatchWorld.activeSlots opp.Frame do
            let d =
                MatchMath.dist x y (MatchWorld.posX opp.Frame s) (MatchWorld.posY opp.Frame s)

            if d < best then
                best <- d
                tackling <- float (MatchWorld.profileOf ctx (MatchWorld.oppOf side) s).Tackling

        tackling

    /// What a carry from `slot` is judged on: the carrier's Dribbling, the nearest opponent's Tackling, the opponents
    /// within PressureRadius and those standing in the path to goal. The carrier's options and BeliefAudit both read
    /// it, so the carry belief that is checked is the one chosen with.
    let carryInputs
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        : struct (float * float * int * int) =
        let e = ctx.Config.ExpectedValue
        let frame = (MatchWorld.team world side).Frame
        let x = MatchWorld.posX frame slot
        let y = MatchWorld.posY frame slot

        struct (float (MatchWorld.profileOf ctx side slot).Dribbling,
                nearestTackler ctx world side x y,
                MatchWorld.opponentsNear world side x y (float e.PressureRadius),
                DecisionValue.blockers e world side x y)

    /// The intercept race margin of a pass from `slot` to `s2`, in steps: what the carrier's belief that it arrives
    /// (DecisionValue.passCompletion) is read from. ValueNone when `s2` is no target at all: unseen, behind a lane a
    /// body cuts on the ground, offside, a pass that would run into the passer's own goal area, or a race lost by
    /// more than PassMinimumMargin. `pparams` and `offsideLine` do not depend on the receiver and are passed in so
    /// the option loop computes them once. The carrier's options and BeliefAudit both read it, so the belief that is
    /// checked is the one chosen with.
    let private passPlanAndMargin
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        (pparams: InterceptTable.InterceptParams)
        (offsideLine: float<meter>)
        (s2: int)
        : struct (int * PassIntercept.PassPlan) voption =
        let frame = (MatchWorld.team world side).Frame
        let e = ctx.Config.ExpectedValue
        // A receiver who cannot see the carrier, behind a lane a body already cuts or offside is not a target: the
        // race below prices interceptors but not a deflection off a body in the line or a ball played behind a man
        // facing away.
        let rx = MatchWorld.posX frame s2
        let perceived = s2 >= 64 || ((frame.PerceivedTeammates.[slot] >>> s2) &&& 1UL) = 1UL

        if
            s2 = slot
            || s2 = 0
            || not perceived
            || not frame.FaceCone.[s2]
            || offsideRiskFromLine (offsideLine + e.OffsideReadMargin * MatchMath.goalDirection side) side rx
        then
            ValueNone
        else
            // The pass as it would be struck: led to the receiver's run, through the air when long or over a body.
            let plan = PassIntercept.plan ctx.Config world side s2 offsideLine frame.LaneClear

            if
                not (frame.LaneClear.[s2] || plan.Lofted)
                || MatchMath.passEntersOwnGoalArea
                    side
                    world.State.Ball.Position.X
                    world.State.Ball.Position.Y
                    plan.TargetX
                    plan.TargetY
                    ctx.Config.Actions.PassOwnGoalAreaOverrun
            then
                ValueNone
            else
                let launchSpeed =
                    (BallAero.pass
                        ctx.Config.Ball
                        ctx.Config.Actions.PassArrivalSpeed
                        ctx.Config.Actions.PassArrivalSpeedGain
                        plan.Length)
                        .LaunchSpeed

                let ballX = world.State.Ball.Position.X
                let ballY = world.State.Ball.Position.Y

                let launched =
                    { X = ballX
                      Y = ballY
                      Z = 0.0<meter>
                      Vx = float (plan.TargetX - ballX) / plan.Length * launchSpeed * 1.0<meterPerSecond>
                      Vy = float (plan.TargetY - ballY) / plan.Length * launchSpeed * 1.0<meterPerSecond>
                      Vz = 0.0<meterPerSecond> }

                let margin =
                    if plan.Lofted then
                        PassIntercept.loftedMargin
                            ctx.Config.PassIntercept
                            pparams
                            world
                            side
                            s2
                            launched
                            plan.TargetX
                            plan.TargetY
                            offsideLine
                            ctx.Config.Actions.LoftedPassContestSteps
                    else
                        PassIntercept.margin ctx.Config.PassIntercept pparams world side s2 launched offsideLine

                if margin >= e.PassMinimumMargin then
                    ValueSome(struct (margin, plan))
                else
                    ValueNone

    let passMarginTo
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        (pparams: InterceptTable.InterceptParams)
        (offsideLine: float<meter>)
        (s2: int)
        : int voption =
        match passPlanAndMargin ctx world side slot pparams offsideLine s2 with
        | ValueSome(struct (margin, _)) -> ValueSome margin
        | ValueNone -> ValueNone

    /// The pass option set: every receiver passCompletionTo allows, worth the expected value of the pass
    /// (DecisionValue.pass) at that completion, plus a small style term. Shared by `prepare` and the test suite so
    /// pass selection is verifiable in isolation.
    let private passOptionsInto (ctx: MatchContext) (world: World) (side: ClubSide) (slot: int) (options: PlanOptions) =
        let team = MatchWorld.team world side
        let frame = team.Frame
        let e = ctx.Config.ExpectedValue
        let tactics = team.Tactics
        let tradeoffs = ctx.Config.TacticalTradeoffs
        let p = MatchWorld.profileOf ctx side slot
        let x = MatchWorld.posX frame slot
        let y = MatchWorld.posY frame slot

        let blindPenalty =
            if frame.BlindSidePress.[slot] then
                ctx.Config.Intelligence.BlindSidePenalty
            else
                0.0

        let cognitive = max 0.1 (float frame.Cognitive.[slot] - blindPenalty)
        let mem = team.Memory.[slot]
        let passMemoryMod = passMemoryPenalty ctx mem
        let level = ownLevel p

        let attacking =
            team.Blackboard.OurPhase = PhaseKind.Attacking
            || team.Blackboard.OurPhase = PhaseKind.TransitionAttack

        // Hoisted out of the per-candidate loop: the pass model and the offside line do not depend on the receiver.
        let pparams =
            PassIntercept.passParams ctx.Config.Intercept ctx.Config.Movement ctx.Config.Ball

        let offsideLine = MatchWorld.offsideLine world side

        let passing = float p.Passing
        let focus = team.Directive.FocusFlank
        let channelEdge = ctx.Config.Team.EmergentChannelEdge

        /// 1 for a ball to the flank the coach sends play to, -1 for one to the other, 0 for the middle.
        let flankFocus (y: float<meter>) =
            if focus = 0 || abs y < channelEdge then
                0.0
            else
                float (sign (float y) * focus)

        for s2 in MatchWorld.activeSlots frame do
            match passPlanAndMargin ctx world side slot pparams offsideLine s2 with
            | ValueSome(struct (margin, plan)) ->
                let completion = DecisionValue.passCompletion e passing margin

                let rx, ry =
                    if plan.Through then
                        plan.TargetX, plan.TargetY
                    else
                        MatchWorld.posX frame s2, MatchWorld.posY frame s2

                let longBall = MatchMath.dist x y rx ry > float ctx.Config.Actions.PassLongThreshold

                let style =
                    (if longBall then
                         float tactics.Directness * tradeoffs.DirectnessLongBallUtility
                     else
                         0.0)
                    + (if attacking then 0.0 else e.StylePhasePenalty)
                    + e.StyleTeamwork * ((float p.Teamwork - level) / 100.0)
                    + e.StyleConcentration * (cognitive - 0.5)
                    - passMemoryMod
                    + e.StyleConsistency * (float frame.Cognitive.[s2] - 0.5)
                    + e.StyleFlankFocus * flankFocus ry

                // Shared physical pitch control: reward receivers occupying space our team wins the arrival race for.
                let pitchCtrl =
                    SpatialControl.laneControl ctx world side slot s2 plan.TargetX plan.TargetY

                let spaceBonus =
                    ctx.Config.Intelligence.SpatialControlPassBonus
                    * (pitchCtrl - 0.5)
                    * DecisionValue.threat
                        e
                        side
                        plan.TargetX
                        plan.TargetY
                        (DecisionValue.coverAhead world side plan.TargetX)

                // Armed micro-combination bonus: reward initiating a 1-2/third-man pass and completing the return/layoff.
                let comboBonus =
                    match team.Attack.Combination with
                    | Some combo when
                        slot = combo.LinkSlot
                        && (combo.PassSent || combo.Kind = PinOverlap)
                        && s2 = combo.RunnerSlot
                        ->
                        ctx.Config.Intelligence.CombinationPassBonus
                    | Some combo when slot = combo.InitiatorSlot && not combo.PassSent && s2 = combo.LinkSlot ->
                        ctx.Config.Intelligence.CombinationPassBonus * 0.6
                    | _ -> 0.0

                // Pre-reception one-touch layoff bonus: receivers who anticipated pressure in flight distribute first-time.
                let layoffBonus =
                    if frame.ReceptionPlan.[slot] = ReceptionIntent.OneTouchLayoff && not longBall then
                        ctx.Config.Intelligence.OneTouchLayoffBonus * pitchCtrl
                    else
                        0.0

                let counterUrgency =
                    if
                        team.Blackboard.OurPhase = PhaseKind.TransitionAttack
                        && float (rx - x) * MatchMath.goalDirection side > 6.0
                    then
                        0.035
                    else
                        0.0

                let value =
                    DecisionValue.pass e world side completion x y rx ry
                    + spaceBonus
                    + comboBonus
                    + layoffBonus
                    + counterUrgency
                    + e.StyleValue * style

                options.Add(value, 1, s2)
            | ValueNone -> ()

    /// The same options as a list, last candidate first: the order the plan lists passes in before it reverses them.
    let passOptionsFor (ctx: MatchContext) (world: World) (side: ClubSide) (slot: int) : (float * int * float) list =
        let found = PlanOptions()
        let believed = PlayerMentalMap.believedWorld ctx world side slot world.State.Tick
        passOptionsInto ctx believed side slot found
        let mutable options: (float * int * float) list = []

        for index in 0 .. found.Count - 1 do
            options <- (found.Utility[index], found.Code[index], float found.Target[index]) :: options

        options

    /// What the planner is handed, in the reference form the tests compare against the slot's own arrays.
    type internal DecisionInputs =
        { Plan: PlanSlot
          Chain: ChainState
          PlannerOptions: (int * int * float)[]
          Intercept: InterceptTable.InterceptParams }

    /// Writes a decision's inputs into the slot: the options, the snapshot the planner searches and the values the
    /// choice still needs from this moment. Separate from `choose` so the planner can be exercised on exactly the
    /// inputs a real carrier produces.
    let internal fillPlan
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        (tick: int<subtick>)
        (plan: PlanSlot)
        : unit =
        // Everything below is judged in the world the carrier believes in, never in the one that is there.
        let world = PlayerMentalMap.believedWorld ctx world side slot tick
        let team = MatchWorld.team world side
        let frame = team.Frame
        // Attacking mentality lowers the bar for shots and take-ons; defensive
        // mentality only takes the sure thing.
        let riskShift =
            float (MatchWorld.team world side).Tactics.Mentality
            * ctx.Config.TacticalTradeoffs.MentalityRiskThresholdShift

        let p = MatchWorld.profileOf ctx side slot
        let phase = team.Blackboard.OurPhase
        let x = MatchWorld.posX frame slot
        let y = MatchWorld.posY frame slot
        let dir = MatchMath.goalDirection side

        let blindPenalty =
            if frame.BlindSidePress.[slot] then
                ctx.Config.Intelligence.BlindSidePenalty
            else
                0.0

        let cognitive = max 0.1 (float frame.Cognitive.[slot] - blindPenalty)
        // Tired legs shrink what a man dares, not only how well he does it.
        let riskShift =
            riskShift - ctx.Config.Intelligence.FatigueCaution * (1.0 - cognitive)

        let mem = team.Memory.[slot]

        let pressure = MatchWorld.opponentsNear world side x y 4.0
        let distToGoal = MatchMath.distanceToGoal side x y
        let attacking = phase = PhaseKind.Attacking || phase = PhaseKind.TransitionAttack
        let inOwnThird = float x * dir < -20.0

        let crossing = float p.Crossing
        let bravery = (float p.Aggression * 0.5 + float p.Composure * 0.5) / 100.0

        let options = plan.Options
        options.Clear()
        let mutable hasShot = false
        let mutable shotUtility = 0.0

        let e = ctx.Config.ExpectedValue
        let iCfg = ctx.Config.Intelligence
        let archetype = archetypeOf p
        let archBias = iCfg.ArchetypeBiasStrength

        let shotArchBias =
            match archetype with
            | Poacher -> archBias
            | Metronome -> -archBias * 0.35
            | _ -> 0.0

        let carryArchBias =
            match archetype with
            | DirectDribbler -> archBias
            | Metronome -> -archBias * 0.4
            | _ -> 0.0

        let xg = xGValue ctx world side slot

        let facingGoal =
            let toGoal = atan2 (-(float y)) (float (MatchMath.goalX side) - float x)
            let facing = float frame.BodyFacing.[slot]
            abs (atan2 (sin (toGoal - facing)) (cos (toGoal - facing))) <= e.ShotTurnLimit

        // Style moves a choice only between options of near-equal value; the value itself decides who shoots.
        if
            distToGoal < float e.ShotMaximumDistance
            && xg >= e.ShotMinimumChance
            && facingGoal
        then
            let style =
                e.StyleShotBravery * (bravery - 0.5)
                + e.StyleFlair * ((float p.Flair - 60.0) / 100.0)
                + shotMemoryBias ctx mem
                + riskShift

            hasShot <- true
            shotUtility <- xg + e.StyleValue * style + shotArchBias

        passOptionsInto ctx world side slot options
        options.ReverseFrom 0

        if hasShot then
            options.Add(shotUtility, 2, -1)

        if
            attacking
            && DecisionValue.crossPosition ctx.Config.Actions side x y
            && (let struct (target, _, _) = DecisionValue.crossTarget ctx world side slot in target >= 0)
        then
            // R9 — adaptive channels: wing play favours crosses, center play favours through passes.
            let channelBias =
                ctx.Config.Team.PatternWingBias
                * (float team.Emergent.ChannelLeft + float team.Emergent.ChannelRight)
                - ctx.Config.Team.PatternCenterBias * float team.Emergent.ChannelCenter

            let style = channelBias + e.StyleCrossWidth * float team.Directive.Params.Width

            options.InsertFirst(
                DecisionValue.cross e ctx.Config.Actions world side crossing x y
                + e.StyleValue * style,
                5,
                -1
            )

        let keep =
            let struct (dribbling, tackling, opponents, blockers) =
                carryInputs ctx world side slot

            let baseKeep = DecisionValue.carryKeep e dribbling tackling opponents blockers
            // 1v1 matchup duel memory: if the nearest defender has adapted after consecutive losses to this carrier,
            // taking him on again becomes slightly harder; if the defender keeps winning, the carrier also hesitates.
            let oppTeam = MatchWorld.team world (MatchWorld.oppOf side)
            let mutable nearestOpp = -1
            let mutable bestDistSq = 5.5 * 5.5

            for oppSlot in MatchWorld.activeSlots oppTeam.Frame do
                let dx = float oppTeam.Frame.PosX.[oppSlot] - float x
                let dy = float oppTeam.Frame.PosY.[oppSlot] - float y
                let dSq = dx * dx + dy * dy

                if dSq < bestDistSq then
                    bestDistSq <- dSq
                    nearestOpp <- oppSlot

            let matchupAdj =
                if nearestOpp >= 0 then
                    let defMem = oppTeam.Memory.[nearestOpp]

                    if
                        defMem.LastDuelOpponent = slot
                        && defMem.ConsecutiveDuelLosses >= iCfg.DuelAdaptThreshold
                    then
                        -iCfg.DuelAdaptBonus * 0.5
                    elif
                        mem.LastDuelOpponent = nearestOpp
                        && mem.ConsecutiveDuelLosses >= iCfg.DuelAdaptThreshold
                    then
                        -iCfg.DuelAdaptBonus
                    else
                        0.0
                else
                    0.0

            MatchMath.clamp01 (baseKeep + matchupAdj)

        let carryStyle =
            e.StyleCarryBravery * (bravery - 0.5)
            - duelMemoryBias ctx mem * 0.5
            - e.StyleCarryTempo
              * float (0.5 - float team.Directive.Params.LineHeight / 100.0 |> max 0.0)
            + riskShift

        if inOwnThird && pressure > 0 then
            options.InsertFirst(DecisionValue.clear e world side x y, 4, -1)

        let receptionCarryAdj =
            if pressure > 0 then
                0.0
            else
                match frame.ReceptionPlan.[slot] with
                | ReceptionIntent.TurnIntoSpace -> iCfg.OrientedTurnCarryBonus
                | ReceptionIntent.ShieldHold -> iCfg.OrientedTurnCarryBonus * 0.35
                | ReceptionIntent.OneTouchLayoff -> -iCfg.OrientedTurnCarryBonus * 0.5
                | ReceptionIntent.PlainTrap -> 0.0

        options.InsertFirst(
            DecisionValue.carry e world side keep x y
            + e.StyleValue * carryStyle
            + carryArchBias
            + receptionCarryAdj,
            3,
            -1
        )

        match team.Attack.Episode with
        | Some episode when episode.Stage <> Exploiting ->
            let target =
                match episode.Stage, episode.Pattern with
                | Preparing, ExploitDepth -> episode.Runner
                | Preparing, _ -> episode.Link
                | _ -> episode.Runner

            if episode.Owner = p.Id then
                let key = CollectiveAttackState.key episode.Context episode.Pattern
                let estimate = team.Attack.Estimates |> Map.tryFind key

                let mean =
                    estimate
                    |> Option.map FootballEngine.Domain.AttackEstimate.mean
                    |> Option.defaultValue 0.0

                let confidence = MatchMath.clamp01 ((1.0 + mean) / 2.0)

                let bias =
                    ctx.Config.CollectiveAttack.CooperationWeight
                    * confidence
                    * cognitive
                    * float frame.Condition[slot]
                    * float p.Teamwork
                    / 100.0

                // Bias only the existing, interceptor-filtered option; collective intent never creates an action.
                for index in 0 .. options.Count - 1 do
                    if options.Code[index] = 1 && options.Target[index] = target.Slot then
                        if world.Observation.WantsDetail(tick, p.Id) then
                            world.Observation.Record(
                                tick,
                                ValueSome(
                                    EventCause(
                                        MatchEvent.id
                                            { Tick = episode.StartedAt
                                              Data =
                                                EventData.CollectiveAttack(side, episode.Id, Started episode.Pattern) }
                                    )
                                ),
                                AttackCooperation(p.Id, episode.Id, target.Slot, bias)
                            )
                            |> ignore

                        options.Utility[index] <- options.Utility[index] + ctx.Config.ExpectedValue.StyleValue * bias
        | _ -> ()

        // Ideal-observer -> stat degradation: apply bounded deterministic judgment noise scaled by DecisionMaking,
        // Composure under pressure, and fatigue so low-stat or stressed players make realistic human misreads.
        let noiseAmp = judgmentDegradation iCfg p cognitive pressure

        if noiseAmp > 1e-6 then
            for index in 0 .. options.Count - 1 do
                let code = options.Code.[index]
                let u = deterministicUnitNoise tick slot code options.Target.[index]
                // Shot xG lives on a tighter absolute scale than open-play passes/carries, so damp shot noise by half
                // to prevent low-xG long shots from being hallucinated as high-probability tap-ins.
                let scale = if code = 2 then 0.5 else 1.0
                options.Utility.[index] <- options.Utility.[index] + u * noiseAmp * scale

        plan.Cognitive <- cognitive
        plan.Pressure <- pressure
        Planner.projectInto plan.Root ctx world side slot

    let internal decisionInputs
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        (tick: int<subtick>)
        : DecisionInputs =
        let plan = PlanSlot()
        fillPlan ctx world side slot tick plan
        let options = plan.Options

        { Plan = plan
          Chain = Planner.project ctx (PlayerMentalMap.believedWorld ctx world side slot tick) side slot
          PlannerOptions = Array.init options.Count (fun i -> options.Code[i], options.Target[i], options.Utility[i])
          Intercept = PassIntercept.passParams ctx.Config.Intercept ctx.Config.Movement ctx.Config.Ball }

    /// Chooses from the search when it is due: the world and tick are those of that moment; the options, result,
    /// cognition and pressure were settled when the decision began, and only the observation reads the frame live.
    let private finish (ctx: MatchContext) (plan: PlanSlot) (world: World) (tick: int<subtick>) (rng: Rng) : Rng =
        let side = plan.Side
        let slot = plan.Slot
        let frame = (MatchWorld.team world side).Frame
        let cognitive = plan.Cognitive
        let options = plan.Options
        let result = plan.Result
        let evaluations = result.Count
        let struct (d, rng') = Rng.double rng

        let mutable chosen = 3
        let mutable targetSlot = -1
        let mutable chosenEvaluationIndex = -1

        if options.Count > 0 then
            // R5 — a cognitively tired carrier decides with a hotter (more
            // random, less discerning) softmax.
            let effTemp = effectiveTemperature ctx.Config cognitive
            let mutable maximum = result.Value[0]

            for index in 1 .. evaluations - 1 do
                if result.Value[index] > maximum then
                    maximum <- result.Value[index]

            let mutable sum = 0.0

            for index = 0 to evaluations - 1 do
                sum <- sum + exp ((result.Value[index] - maximum) / effTemp)

            let mutable acc = 0.0
            let mutable found = false
            let mutable idx = 0

            while not found && idx < evaluations do
                acc <- acc + exp ((result.Value[idx] - maximum) / effTemp) / sum

                if d <= acc then
                    chosen <- result.ActionCode[idx]
                    targetSlot <- result.TargetSlot[idx]
                    chosenEvaluationIndex <- idx
                    found <- true

                idx <- idx + 1

            // Rounding can leave the cumulative sum a hair under 1: the last option takes the remainder.
            if not found then
                chosen <- result.ActionCode[evaluations - 1]
                targetSlot <- result.TargetSlot[evaluations - 1]
                chosenEvaluationIndex <- evaluations - 1

        let choice =
            match chosen with
            | 1 -> DeliverPass targetSlot
            | 2 -> TakeShot
            | 3 -> ContestDuel
            | 4 -> ClearBall
            | _ -> DeliverCross

        (MatchWorld.team world side).Proposals[ slot ] <-
            { Choice = choice
              DecidedAt = tick
              ExpiresAt = tick + ctx.Config.Movement.CommittedRunDuration }

        if world.Observation.Enabled then
            let chosenValue =
                if chosenEvaluationIndex >= 0 then
                    result.Value[chosenEvaluationIndex]
                else
                    0.0

            world.Observation.Decision(
                tick,
                { Actor = plan.Actor
                  ActionCode = chosen
                  TargetSlot = targetSlot
                  Condition = frame.Condition[slot]
                  Cognitive = frame.Cognitive[slot]
                  Pressure = plan.Pressure
                  OptionCount = options.Count
                  ChosenValue = chosenValue
                  Temperature = effectiveTemperature ctx.Config cognitive
                  Sample = d }
            )

            if world.Observation.WantsDetail(tick, plan.Actor) then
                let alternatives =
                    Array.init evaluations (fun index ->
                        { ActionCode = result.ActionCode[index]
                          TargetSlot = result.TargetSlot[index]
                          Value = result.Value[index] })

                world.Observation.Alternatives(tick, plan.Actor, alternatives)

        rng'

    /// Records a pass chosen through a man who was not where the passer believed: the cause of the interception that
    /// may follow, and of nothing else. Only the largest gap is reported.
    let private reportMisread
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        (tick: int<subtick>)
        (buffer: EventBuffer)
        : unit =
        let team = MatchWorld.team world side

        match team.Proposals.TryGetValue slot with
        | true,
          { Choice = DeliverPass target
            DecidedAt = decidedAt } when decidedAt = tick ->
            let believed = PlayerMentalMap.believedWorld ctx world side slot tick
            let line = MatchWorld.offsideLine believed side

            let plan =
                PassIntercept.plan ctx.Config believed side target line team.Frame.LaneClear

            if not plan.Lofted then
                let opponentSide = MatchWorld.oppOf side
                let real = (MatchWorld.team world opponentSide).Frame
                let seen = (MatchWorld.team believed opponentSide).Frame
                let ball = world.State.Ball.Position
                let radius = float ctx.Config.Actions.LaneClearBlockRadius
                let mutable worst = -1
                let mutable worstGap = float ctx.Config.Perception.MisreadGap

                let cuts x y =
                    let ax, ay = float ball.X, float ball.Y
                    let lx, ly = float plan.TargetX - ax, float plan.TargetY - ay
                    let t = ((x - ax) * lx + (y - ay) * ly) / max 1e-6 (lx * lx + ly * ly)
                    let ox, oy = ax + t * lx - x, ay + t * ly - y
                    t > 0.0 && t < 1.0 && ox * ox + oy * oy < radius * radius

                for opponent in MatchWorld.activeSlots real do
                    let gap =
                        MatchMath.distF32
                            real.PosX.[opponent]
                            real.PosY.[opponent]
                            seen.PosX.[opponent]
                            seen.PosY.[opponent]

                    if
                        gap >= worstGap
                        && cuts (float real.PosX.[opponent]) (float real.PosY.[opponent])
                        && not (cuts (float seen.PosX.[opponent]) (float seen.PosY.[opponent]))
                    then
                        worst <- opponent
                        worstGap <- gap

                if worst >= 0 then
                    buffer.Events.Add
                        { Tick = tick
                          Data =
                            EventData.Misread(
                                side,
                                (MatchWorld.profileOf ctx side slot).Id,
                                (MatchWorld.profileOf ctx opponentSide worst).Id,
                                worstGap * 1.0<meter>
                            ) }
        | _ -> ()

    /// The search over a slot, built once per match and handed to the planner's thread each decision.
    let private searchFor (ctx: MatchContext) (plan: PlanSlot) : unit -> unit =
        let pparams =
            PassIntercept.passParams ctx.Config.Intercept ctx.Config.Movement ctx.Config.Ball

        fun () -> Planner.searchInto ctx.Config pparams plan

    let choose (ctx: MatchContext) (world: World) (side: ClubSide) (slot: int) (tick: int<subtick>) (rng: Rng) : Rng =
        let plan = world.Cognition.Plan
        fillPlan ctx world side slot tick plan
        plan.Side <- side
        plan.Slot <- slot
        plan.Actor <- (MatchWorld.profileOf ctx side slot).Id

        Planner.searchInto
            ctx.Config
            (PassIntercept.passParams ctx.Config.Intercept ctx.Config.Movement ctx.Config.Ball)
            plan

        finish ctx plan world tick rng

    let step: SystemStep =
        fun ctx rng world buffer ->
            let tick = world.State.Tick
            let plan = world.Cognition.Plan

            match plan.Active, world.State.Ball.PendingStrike, MatchWorld.ballCarrier ctx.Ctx world with
            | false, None, ValueSome(struct (side, slot, _)) when
                (MatchWorld.profileOf ctx.Ctx side slot).Role <> SlotRole.Goalkeeper
                ->
                if ctx.Ctx.Config.Planner.DeliberationTime = 0<subtick> then
                    let next = choose ctx.Ctx world side slot tick rng
                    reportMisread ctx.Ctx world side slot tick buffer
                    next
                else
                    fillPlan ctx.Ctx world side slot tick plan
                    plan.Due <- tick + ctx.Ctx.Config.Planner.DeliberationTime
                    plan.Side <- side
                    plan.Slot <- slot
                    plan.Actor <- (MatchWorld.profileOf ctx.Ctx side slot).Id
                    plan.Active <- true

                    let search =
                        match plan.Search with
                        | ValueSome search -> search
                        | ValueNone ->
                            let search = searchFor ctx.Ctx plan
                            plan.Search <- ValueSome search
                            search

                    match world.Cognition.Planner with
                    | ValueSome planner -> planner.Start search
                    | ValueNone -> search ()

                    rng
            | _ -> rng

    /// Ends a carrier's deliberation when it is due. The choice stands only if the same player still carries the
    /// ball in open play; otherwise the moment it was for has passed.
    let deliberate: SystemStep =
        fun ctx rng world buffer ->
            let tick = world.State.Tick
            let plan = world.Cognition.Plan

            if plan.Active && tick >= plan.Due then
                plan.Active <- false
                world.Cognition.Planner |> ValueOption.iter _.Join()

                match world.State.Flow, world.State.Ball.PendingStrike, MatchWorld.ballCarrier ctx.Ctx world with
                | MatchFlow.Live, None, ValueSome(struct (side, slot, carrier)) when
                    side = plan.Side && slot = plan.Slot && carrier = plan.Actor
                    ->
                    let next = finish ctx.Ctx plan world tick rng
                    reportMisread ctx.Ctx world side slot tick buffer
                    next
                | _ -> rng
            else
                rng

    /// A carrier the body has no action for, closed down within reach, decides at once instead of waiting for
    /// the decision cadence. It reads the body's pending actions as the latch left them, never live.
    let reflex: SystemStep =
        fun ctx rng world buffer ->
            let tick = world.State.Tick

            match world.State.Ball.PendingStrike, MatchWorld.ballCarrier ctx.Ctx world with
            | None, ValueSome(struct (side, slot, _)) when slot <> 0 && not world.Cognition.Plan.Active ->
                let team = MatchWorld.team world side
                let frame = team.Frame

                let idle =
                    team.Latched.PendingSlots &&& (1UL <<< slot) = 0UL
                    && not (team.Proposals.ContainsKey slot)

                let pressed =
                    MatchWorld.nearestOpponent
                        world
                        side
                        (MatchWorld.posX frame slot)
                        (MatchWorld.posY frame slot)
                        (float ctx.Ctx.Config.Actions.ReflexDecisionRadius)
                    |> Option.isSome

                if idle && pressed then
                    let next = choose ctx.Ctx world side slot tick rng
                    reportMisread ctx.Ctx world side slot tick buffer
                    next
                else
                    rng
            | _ -> rng
