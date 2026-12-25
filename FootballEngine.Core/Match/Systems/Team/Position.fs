namespace FootballEngine.Core.Match

open FootballEngine

/// Team position (ex TeamShape): where the team stands. Each pipeline stage
/// fixes a failure the previous one cannot see: the HELIOS formation gives a
/// coherent ball-tracking shape, the directive nudge carries the manager's
/// intent, lateral pairs balance symmetric coverage, and the Voronoi field
/// evaluator fixes the local spacing against real opponent positions. Writes
/// team.Shape; everything else reads it, so positioning is decided once per
/// scheduler pass — the Formation / FieldEvaluator / LateralPairs helpers are
/// pure modules.
module TeamPosition =

    /// Ball-zone anchors in the team's attacking frame (attack = +X): the ball
    /// lives in one of five corridors — center, own third, attacking third,
    /// and both wings — and each corridor needs its own sample for the
    /// interpolation to be well-conditioned everywhere.
    let private anchors: (float<meter> * float<meter>)[] =
        [| 0.0<meter>, 0.0<meter>
           -30.0<meter>, 0.0<meter>
           30.0<meter>, 0.0<meter>
           12.0<meter>, -22.0<meter>
           12.0<meter>, 22.0<meter> |]

    /// The directive carries the manager's intent, so the whole shape is nudged
    /// forward/back accordingly (replaces the old phaseShift/LineHeight/
    /// ballPull heuristic). Positive pushes toward the rival goal.
    let private directiveNudge (kind: DirectiveKind) : float =
        match kind with
        | DirectiveKind.Attack -> 8.0
        | DirectiveKind.Counter -> 6.0
        | DirectiveKind.Press -> 4.0
        | DirectiveKind.Defend -> -6.0
        | DirectiveKind.ParkTheBus -> -12.0
        | DirectiveKind.Balanced -> 0.0

    /// Symmetric lateral pairs (LB<->RB, LW<->RW) built from the lineup roles —
    /// only these roles are mirrored across the pitch axis, so only they can
    /// swap targets without breaking the shape.
    let private lateralPairs (ctx: MatchContext) (side: ClubSide) : (int * int)[] =
        let profiles = (MatchWorld.lineup ctx side).Profiles
        let mutable fb0, fb1, fbCount = -1, -1, 0
        let mutable w0, w1, wCount = -1, -1, 0

        for i = 0 to profiles.Length - 1 do
            match profiles[i].Role with
            | SlotRole.FullBack ->
                if fbCount = 0 then
                    fb0 <- i
                elif fbCount = 1 then
                    fb1 <- i

                fbCount <- fbCount + 1
            | SlotRole.Winger ->
                if wCount = 0 then
                    w0 <- i
                elif wCount = 1 then
                    w1 <- i

                wCount <- wCount + 1
            | _ -> ()

        match fbCount = 2, wCount = 2 with
        | true, true -> [| fb0, fb1; w0, w1 |]
        | true, false -> [| fb0, fb1 |]
        | false, true -> [| w0, w1 |]
        | false, false -> Array.empty

    /// The loose-ball response is a small team plan, not eleven independent
    /// presses. It is recomputed with the intercept table because possession,
    /// ball flight and player movement can all change the best chaser.
    let private assignRoles (ctx: MatchContext) (world: World) (side: ClubSide) : unit =
        let team = MatchWorld.team world side
        let frame = team.Frame
        let cfg = ctx.Config.Team
        let ball = world.State.Ball.Position

        DefensiveTransitionState.clearTasks frame team.Defense

        let active = MatchWorld.activeSlots frame

        if active.Length > 0 then
            let nearest = MatchWorld.looseBallChaser world side |> Option.defaultValue -1

            let mutable rest1 = -1
            let mutable rest2 = -1
            let mutable restDistance1 = 0.0
            let mutable restDistance2 = 0.0

            // Only the first two sorted keys are needed; preserve the distance/slot ordering without materializing a sort.
            let precedes (distance: float) (slot: int) (bestDistance: float) (bestSlot: int) =
                let order = compare distance bestDistance
                bestSlot < 0 || order < 0 || (order = 0 && slot < bestSlot)

            for slot in active do
                if frame.SlotRoles[slot] <> SlotRole.Goalkeeper && slot <> nearest then
                    let distance =
                        MatchMath.dist
                            (MatchMath.ownGoalX side)
                            0.0<meter>
                            (MatchWorld.posX frame slot)
                            (MatchWorld.posY frame slot)

                    if precedes distance slot restDistance1 rest1 then
                        rest2 <- rest1
                        restDistance2 <- restDistance1
                        rest1 <- slot
                        restDistance1 <- distance
                    elif precedes distance slot restDistance2 rest2 then
                        rest2 <- slot
                        restDistance2 <- distance

            let mutable cover = -1
            let mutable coverDistance = 0.0

            for slot in active do
                if
                    frame.SlotRoles[slot] <> SlotRole.Goalkeeper
                    && slot <> nearest
                    && slot <> rest1
                    && slot <> rest2
                then
                    let distance =
                        MatchMath.dist ball.X ball.Y (MatchWorld.posX frame slot) (MatchWorld.posY frame slot)

                    if precedes distance slot coverDistance cover then
                        cover <- slot
                        coverDistance <- distance

            for slot in active do
                frame.DefensiveRoles.[slot] <-
                    if slot = nearest then DefensiveRole.FirstDefender
                    elif slot = cover then DefensiveRole.Cover
                    elif slot = rest1 || slot = rest2 then DefensiveRole.Marker
                    else DefensiveRole.Unassigned

                let bias =
                    if slot = nearest then
                        1.0 + cfg.RoleBiasStrength
                    elif slot = cover then
                        1.0 + cfg.RoleBiasStrength * 0.3
                    elif slot = rest1 || slot = rest2 then
                        1.0 + cfg.RoleBiasStrength * 0.5
                    else
                        1.0

                frame.RoleBias.[slot] <- float32 bias

    let private refreshPositionCaches (world: World) (side: ClubSide) : unit =
        let team = MatchWorld.team world side
        let frame = team.Frame
        let dir = MatchMath.goalDirection side

        if team.OwnPositions.Length <> frame.SlotCount then
            team.OwnPositions <- Array.zeroCreate frame.SlotCount

        if team.MirroredPositions.Length <> frame.SlotCount then
            team.MirroredPositions <- Array.zeroCreate frame.SlotCount

        for i in 0 .. frame.SlotCount - 1 do
            let x = float frame.PosX.[i]
            let y = float frame.PosY.[i]
            team.OwnPositions.[i] <- FPoint.ofXY (x * dir) y
            team.MirroredPositions.[i] <- FPoint.ofXY (x * -dir) y

    /// Positional rotations in attacking frame (attack = +X): when a FullBack overlaps far ahead of a DefensiveMid or
    /// CenterMid within RotationSwapRadius, or a Striker drops below an AttackingMid/CenterMid, temporarily swap their
    /// vertical target depths blended by Teamwork and Positioning so vacated zones stay covered.
    let applyPositionalRotations
        (ctx: MatchContext)
        (side: ClubSide)
        (frame: TeamFrame)
        (active: int[])
        (ownPositions: PositionPoint[])
        (targets: PositionPoint[])
        : unit =
        let radius = float ctx.Config.Intelligence.RotationSwapRadius
        let radiusSq = radius * radius
        let mutable rotatedMask = 0UL

        for ai = 0 to active.Length - 1 do
            let a = active.[ai]

            if a < 64 && (rotatedMask &&& (1UL <<< a)) = 0UL then
                let roleA = frame.SlotRoles.[a]

                if roleA = SlotRole.FullBack && ownPositions.[a].X > 0.0 then
                    let mutable bestMid = -1
                    let mutable bestDistSq = radiusSq

                    for bi = 0 to active.Length - 1 do
                        let b = active.[bi]

                        if
                            b <> a
                            && b < 64
                            && (rotatedMask &&& (1UL <<< b)) = 0UL
                            && (frame.SlotRoles.[b] = SlotRole.DefensiveMid
                                || frame.SlotRoles.[b] = SlotRole.CenterMid)
                            && ownPositions.[a].X > ownPositions.[b].X + 5.0
                        then
                            let dx = ownPositions.[a].X - ownPositions.[b].X
                            let dy = ownPositions.[a].Y - ownPositions.[b].Y
                            let dSq = dx * dx + dy * dy

                            if dSq < bestDistSq then
                                bestDistSq <- dSq
                                bestMid <- b

                    if bestMid >= 0 then
                        let pA = MatchWorld.profileOf ctx side a
                        let pB = MatchWorld.profileOf ctx side bestMid

                        let readiness =
                            MatchMath.clamp01 (
                                (float pA.Teamwork
                                 + float pB.Teamwork
                                 + float pA.Positioning
                                 + float pB.Positioning)
                                / 340.0
                            )

                        if readiness >= 0.45 && targets.[a].X < targets.[bestMid].X then
                            let fbX = targets.[a].X
                            let midX = targets.[bestMid].X
                            let newFbX = fbX + (midX - fbX) * readiness
                            let newMidX = midX + (fbX - midX) * readiness
                            // Covering midfielder also slides partially toward the vacated flank.
                            let newMidY =
                                targets.[bestMid].Y + (targets.[a].Y - targets.[bestMid].Y) * 0.45 * readiness

                            targets.[a] <- FPoint.ofXY newFbX targets.[a].Y
                            targets.[bestMid] <- FPoint.ofXY newMidX newMidY
                            rotatedMask <- rotatedMask ||| (1UL <<< a) ||| (1UL <<< bestMid)
                elif roleA = SlotRole.Striker then
                    let mutable bestAm = -1
                    let mutable bestDistSq = radiusSq

                    for bi = 0 to active.Length - 1 do
                        let b = active.[bi]

                        if
                            b <> a
                            && b < 64
                            && (rotatedMask &&& (1UL <<< b)) = 0UL
                            && (frame.SlotRoles.[b] = SlotRole.AttackingMid
                                || frame.SlotRoles.[b] = SlotRole.CenterMid)
                            && ownPositions.[b].X > ownPositions.[a].X + 4.0
                        then
                            let dx = ownPositions.[a].X - ownPositions.[b].X
                            let dy = ownPositions.[a].Y - ownPositions.[b].Y
                            let dSq = dx * dx + dy * dy

                            if dSq < bestDistSq then
                                bestDistSq <- dSq
                                bestAm <- b

                    if bestAm >= 0 then
                        let pA = MatchWorld.profileOf ctx side a
                        let pB = MatchWorld.profileOf ctx side bestAm

                        let readiness =
                            MatchMath.clamp01 (
                                (float pA.Teamwork
                                 + float pB.Teamwork
                                 + float pA.Positioning
                                 + float pB.Positioning)
                                / 340.0
                            )

                        if readiness >= 0.45 && targets.[a].X > targets.[bestAm].X then
                            let stX = targets.[a].X
                            let amX = targets.[bestAm].X
                            targets.[a] <- FPoint.ofXY (stX + (amX - stX) * readiness) targets.[a].Y
                            targets.[bestAm] <- FPoint.ofXY (amX + (stX - amX) * readiness) targets.[bestAm].Y
                            rotatedMask <- rotatedMask ||| (1UL <<< a) ||| (1UL <<< bestAm)

    /// Rest defense in attacking frame (attack = +X): keeps the deepest N defenders goal-side of opponent stay-up
    /// forwards while attacking so counter-attacks are met with structural cover rather than an empty half.
    let applyRestDefense
        (ctx: MatchContext)
        (side: ClubSide)
        (team: TeamWorld)
        (frame: TeamFrame)
        (active: int[])
        (oppFrame: TeamFrame)
        (oppActive: int[])
        (oppPositions: PositionPoint[])
        (targets: PositionPoint[])
        : unit =
        let iCfg = ctx.Config.Intelligence

        let mentalityExtra =
            if team.Tactics.Mentality <= 0.25f then 1
            elif team.Tactics.Mentality >= 0.85f then -1
            else 0

        let required = max 1 (min 4 (iCfg.RestDefenseMinDefenders + mentalityExtra))
        let mutable assignedDefMask = 0UL
        let mutable coveredOppMask = 0UL
        let mutable covered = 0

        while covered < required do
            // Find the deepest opponent stay-up outfielder (closest to our goal = smallest X in attacking frame).
            let mutable deepestOpp = -1
            let mutable deepestX = 15.0

            for oi = 0 to oppActive.Length - 1 do
                let o = oppActive.[oi]

                if
                    o < 64
                    && (coveredOppMask &&& (1UL <<< o)) = 0UL
                    && oppFrame.SlotRoles.[o] <> SlotRole.Goalkeeper
                    && oppPositions.[o].X < deepestX
                then
                    deepestX <- oppPositions.[o].X
                    deepestOpp <- o

            if deepestOpp < 0 then
                covered <- required
            else
                coveredOppMask <- coveredOppMask ||| (1UL <<< deepestOpp)
                let oppX = oppPositions.[deepestOpp].X
                let oppY = oppPositions.[deepestOpp].Y
                let mutable bestDef = -1
                let mutable bestScore = System.Double.MaxValue

                for ai = 0 to active.Length - 1 do
                    let d = active.[ai]

                    if
                        d < 64
                        && (assignedDefMask &&& (1UL <<< d)) = 0UL
                        && (frame.SlotRoles.[d] = SlotRole.Defender
                            || frame.SlotRoles.[d] = SlotRole.DefensiveMid
                            || frame.SlotRoles.[d] = SlotRole.FullBack)
                    then
                        let rolePenalty =
                            match frame.SlotRoles.[d] with
                            | SlotRole.Defender -> 0.0
                            | SlotRole.DefensiveMid -> 4.0
                            | _ -> 9.0

                        let dy = abs (targets.[d].Y - oppY)
                        let score = rolePenalty + dy + max 0.0 (targets.[d].X - oppX) * 0.5

                        if score < bestScore then
                            bestScore <- score
                            bestDef <- d

                if bestDef >= 0 then
                    assignedDefMask <- assignedDefMask ||| (1UL <<< bestDef)
                    let p = MatchWorld.profileOf ctx side bestDef
                    let discipline = MatchMath.clamp01 (float p.Positioning / 85.0)
                    let goalSideX = max (-float Pitch.HalfLength + 8.0) (oppX - 2.5)

                    if targets.[bestDef].X > goalSideX then
                        let clampedX = targets.[bestDef].X + (goalSideX - targets.[bestDef].X) * discipline

                        let shiftedY =
                            targets.[bestDef].Y + (oppY - targets.[bestDef].Y) * 0.35 * discipline

                        targets.[bestDef] <- FPoint.ofXY clampedX shiftedY

                covered <- covered + 1

    /// Modern sweeper-keeper target in the team's attacking frame (attack = +X):
    /// 1) Sweeps loose or through balls behind a high line when winning the SpatialControl arrival race by
    ///    SweeperSweepMargin (degraded by keeper Anticipation and DecisionMaking).
    /// 2) Steps outside the 6-yard box as a +1 passing outlet when buildup is under pressing load.
    /// 3) Otherwise holds the shot-stopping angle bisector between goal centre and the ball.
    let sweeperTarget
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (gkSlot: int)
        (defending: bool)
        (ownCarrierSlot: int)
        (ballFx: float)
        (ballFy: float)
        : PositionPoint =
        let team = MatchWorld.team world side
        let frame = team.Frame
        let oppFrame = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
        let posCfg = ctx.Config.Positioning
        let iCfg = ctx.Config.Intelligence
        let dir = MatchMath.goalDirection side
        let goalFx = -float Pitch.HalfLength
        let towardX = ballFx - goalFx
        let towardY = ballFy
        let ballDistance = max 1.0 (sqrt (towardX * towardX + towardY * towardY))

        let isLoose =
            match world.State.Ball.Control with
            | BallControl.Free -> true
            | _ -> false

        let behindLine = ballFx < float team.Emergent.DefenseLine * dir

        if
            defending
            && abs ballFy <= float Pitch.PenaltyAreaHalfWidth * 0.75
            && ballDistance > 5.0
            && ballDistance < float iCfg.SweeperMaxRange
            && (isLoose || behindLine)
        then
            let mCfg = ctx.Config.Movement
            let reach = float ctx.Config.Ball.FootReach
            let ballWx = ballFx * dir
            let tGk = SpatialControl.arrivalSeconds mCfg reach frame gkSlot ballWx ballFy

            let tOpp =
                SpatialControl.fastestOutfieldArrival mCfg reach oppFrame -1 ballWx ballFy

            let gkProfile = MatchWorld.profileOf ctx side gkSlot

            let readFactor =
                MatchMath.clamp
                    0.35
                    1.0
                    ((float gkProfile.Anticipation * 0.6 + float gkProfile.DecisionMaking * 0.4)
                     / 100.0)

            let effectiveMargin = float iCfg.SweeperSweepMargin / readFactor

            if tOpp - tGk >= effectiveMargin then
                FPoint.ofXY ballFx ballFy
            else
                let depth =
                    if defending && ballDistance < float posCfg.GkRushDistance then
                        max 0.0 (ballDistance - 0.5)
                    else
                        min (float posCfg.GkMaxAdvance) (posCfg.GkDepthRatio * ballDistance)

                let lateralLimit =
                    if defending && ballDistance < float posCfg.GkRushDistance then
                        float Pitch.PenaltyAreaHalfWidth
                    else
                        float Pitch.GoalHalfWidth

                let targetY =
                    MatchMath.clamp (-lateralLimit) lateralLimit (depth * towardY / ballDistance)

                FPoint.ofXY (goalFx + depth * towardX / ballDistance) targetY
        elif
            not defending
            && ballFx < -5.0
            && (team.Emergent.Diagnosis = CausalDiagnosis.ChokedInBuildup
                || (ownCarrierSlot >= 0 && frame.PressCount.[ownCarrierSlot] > 0))
        then
            // +1 buildup outlet: step slightly off the line opposite the ball's lateral side to open a clean back-pass.
            let outletDepth = min (float posCfg.GkMaxAdvance) 11.5
            let outletY = MatchMath.clamp -6.0 6.0 (-ballFy * 0.25)
            FPoint.ofXY (goalFx + outletDepth) outletY
        else
            let depth =
                if defending && ballDistance < float posCfg.GkRushDistance then
                    max 0.0 (ballDistance - 0.5)
                else
                    min (float posCfg.GkMaxAdvance) (posCfg.GkDepthRatio * ballDistance)

            let lateralLimit =
                if defending && ballDistance < float posCfg.GkRushDistance then
                    float Pitch.PenaltyAreaHalfWidth
                else
                    float Pitch.GoalHalfWidth

            let targetY =
                MatchMath.clamp (-lateralLimit) lateralLimit (depth * towardY / ballDistance)

            FPoint.ofXY (goalFx + depth * towardX / ballDistance) targetY

    let private positionTeam (ctx: MatchContext) (world: World) (side: ClubSide) (refineGroup: int voption) : unit =
        let team = MatchWorld.team world side
        let frame = team.Frame
        let lineup = MatchWorld.lineup ctx side
        let posCfg = ctx.Config.Positioning
        let dir = MatchMath.goalDirection side
        let ball = world.State.Ball.Position
        let cfg = ctx.Config
        let interceptParams = InterceptTable.parameters cfg.Intercept cfg.Movement cfg.Ball
        let intercept = team.Intercept

        team.Emergent.DefenseLine <- float32 (DefenseLine.secondDeepest world side)

        let ballStep = max 1 intercept.BallStep
        let pred = InterceptTable.ballInertiaPoint interceptParams ball ballStep

        // Work in the team's attacking frame (attack = +X).
        let ballFx = pred.X * dir
        let ballFy = pred.Y

        let defending =
            team.Blackboard.OurPhase = PhaseKind.Defending
            || team.Blackboard.OurPhase = PhaseKind.TransitionDefend

        let ownCarrierSlot =
            match MatchWorld.ballCarrier ctx world with
            | ValueSome(struct (owner, cSlot, _)) when owner = side -> cSlot
            | _ -> -1

        let posCache = team.PositionCache
        let ballFx32 = float32 ballFx
        let ballFy32 = float32 ballFy

        let canSkip =
            refineGroup.IsSome
            && not defending
            && team.FormationCache.IsSome
            && (world.State.Tick - posCache.LastTick) < 16<subtick>
            && posCache.LastPhase = team.Blackboard.OurPhase
            && posCache.LastDirective = team.Directive.Kind
            && posCache.LastCarrier = ownCarrierSlot
            && posCache.LastRevision = frame.ActiveCache.Revision
            && (let dbx = ballFx32 - posCache.LastBallX
                let dby = ballFy32 - posCache.LastBallY
                dbx * dbx + dby * dby < 0.25f)

        if not canSkip then
            posCache.LastTick <- world.State.Tick
            posCache.LastBallX <- ballFx32
            posCache.LastBallY <- ballFy32
            posCache.LastPhase <- team.Blackboard.OurPhase
            posCache.LastDirective <- team.Directive.Kind
            posCache.LastCarrier <- ownCarrierSlot
            posCache.LastRevision <- frame.ActiveCache.Revision

            let formation =
                match team.FormationCache with
                | Some value -> value
                | None ->
                    let roles = lineup.Profiles |> Array.map (fun p -> p.Role)
                    // Lineup bases are already team-local; MatchFactory mirrors them into world space once.
                    let value = Formation.fromLineup roles lineup.BasePositions 1.0 anchors
                    team.FormationCache <- Some value
                    value

            let offLine = MatchWorld.offsideLine world side

            let evalParams: FieldEvaluator.EvaluatorParams =
                { TeammateWeight = posCfg.EvalTeammateWeight
                  OpponentWeight = posCfg.EvalOpponentWeight
                  ProgressWeight = posCfg.EvalGoalWeight
                  OppOurWeight = float posCfg.EvalOppOurWeight
                  SearchRadius = float posCfg.EvalSearchRadius
                  CandidateCount = posCfg.EvalCandidateCount
                  MinTeammateDist = float posCfg.EvalMinTeammateDist
                  OffsideX = Some(float offLine * dir) }

            let freeMovement = team.Tactics.Movement = FootballEngine.Domain.Movement.Free

            let freeParams =
                { evalParams with
                    SearchRadius = float posCfg.FreeSearchRadius }

            let pairParams: LateralPairs.PairParams =
                { SwapThreshold = float posCfg.LateralSwapThreshold }

            let nudge = directiveNudge team.Directive.Kind

            // Familiarity decides how crisply the plan lands: a drilled shape snaps
            // to the directive, a new one only half-follows it.
            let fam =
                float (if side = ClubSide.Home then ctx.HomeClub else ctx.AwayClub).Familiarity

            let crispNudge = nudge * (0.5 + 0.5 * fam)

            // The directive intent must reach the shape before local refinements apply,
            // so the nudge happens on the raw formation targets (team frame).
            if team.FormationTargets.Length <> frame.SlotCount then
                team.FormationTargets <- Array.zeroCreate frame.SlotCount

            Formation.queryInto formation ballFx ballFy team.FormationTargets

            for i in 0 .. frame.SlotCount - 1 do
                let target = team.FormationTargets.[i]
                team.FormationTargets.[i] <- FPoint.ofXY (target.X + crispNudge) target.Y

            // Pair swaps compare travel from where the slots are now, so the current
            // positions must be in the same frame as the targets.
            let ownPositions = team.OwnPositions

            // The evaluator must see the opponents where they really stand, so their
            // live positions (not the shape) feed the Voronoi term.
            let opponent = MatchWorld.team world (MatchWorld.oppOf side)
            let oppPositions = opponent.MirroredPositions

            let pairs =
                match team.LateralPairs with
                | Some value -> value
                | None ->
                    let value = lateralPairs ctx side
                    team.LateralPairs <- Some value
                    value

            LateralPairs.solveInPlace pairParams ownPositions team.FormationTargets pairs

            let active = MatchWorld.activeSlots frame
            let opponentActive = MatchWorld.activeSlots opponent.Frame

            if not defending then
                // Before the local refinements, so rotations and the men left at the back read the shape the side has.
                AttackingShape.blockInto
                    posCfg
                    frame
                    active
                    (float team.Directive.Params.LineHeight + crispNudge)
                    (max (float offLine * dir) (float ballFx)
                     - float cfg.CollectiveAttack.OffsideMargin)
                    (float ballFx)
                    team.FormationTargets

                applyPositionalRotations ctx side frame active ownPositions team.FormationTargets

                applyRestDefense
                    ctx
                    side
                    team
                    frame
                    active
                    opponent.Frame
                    opponentActive
                    oppPositions
                    team.FormationTargets

            // The formation cannot know the local spacing, so each slot's target is
            // refined against live positions before being written to world frame.
            let gkSlot =
                match team.GoalkeeperSlot with
                | Some value -> value
                | None -> lineup.Profiles |> Array.findIndex (fun p -> p.Role = SlotRole.Goalkeeper)

            // With the ball wide in the final third the men who score from crosses attack the box: the near post, the far
            // post, then the far edge of the cross zone, each taken by the nearest runner still free. They stop at the
            // offside line, where the cross itself starts their run.
            let boxRuns =
                let actions = cfg.Actions
                let length = float Pitch.HalfLength

                let crossing =
                    not defending
                    && posCfg.BoxRunners > 0
                    && abs (float ballFy) >= float actions.CrossMinWidth
                    && length - float ballFx <= float actions.CrossMaxDepth

                if not crossing then
                    Array.empty
                else
                    let sign = if float ballFy >= 0.0 then 1.0 else -1.0
                    let near = length - float actions.CrossZoneNear
                    let goalPost = float Pitch.GoalHalfWidth
                    let pointCount = min 3 posCfg.BoxRunners

                    let legal =
                        max (float offLine * dir) (float ballFx)
                        - float cfg.CollectiveAttack.OffsideMargin

                    let carrier =
                        match MatchWorld.ballCarrier ctx world with
                        | ValueSome(struct (owner, slot, _)) when owner = side -> slot
                        | _ -> -1

                    // Bitmask avoids allocating a HashSet<int>, runner array and choose closures on every crossing tick.
                    let mutable takenMask = 0UL
                    let result = Array.zeroCreate pointCount
                    let mutable count = 0

                    for pIdx = 0 to pointCount - 1 do
                        let px, py =
                            match pIdx with
                            | 0 -> near, sign * goalPost
                            | 1 -> near, -sign * goalPost
                            | _ -> length - float actions.CrossZoneFar, 0.0

                        let mutable best = -1
                        let mutable bestDistance = System.Double.MaxValue

                        for ai = 0 to active.Length - 1 do
                            let i = active[ai]

                            if
                                i <> gkSlot
                                && i <> carrier
                                && (takenMask &&& (1UL <<< i)) = 0UL
                                && (frame.SlotRoles[i] = SlotRole.Striker
                                    || frame.SlotRoles[i] = SlotRole.Winger
                                    || frame.SlotRoles[i] = SlotRole.AttackingMid)
                            then
                                let dx = float ownPositions[i].X - px
                                let dy = float ownPositions[i].Y - py
                                let d = dx * dx + dy * dy

                                if d < bestDistance then
                                    best <- i
                                    bestDistance <- d

                        if best >= 0 then
                            takenMask <- takenMask ||| (1UL <<< best)
                            result[count] <- (best, FPoint.ofXY (min px legal) py)
                            count <- count + 1

                    if count = pointCount then
                        result
                    else
                        Array.sub result 0 count

            team.Shape.BoxRuns <- 0UL

            for slot, _ in boxRuns do
                team.Shape.BoxRuns <- team.Shape.BoxRuns ||| (1UL <<< slot)

            let boxRun i =
                let mutable found = None
                let mutable idx = 0

                while found.IsNone && idx < boxRuns.Length do
                    let slot, point = boxRuns[idx]

                    if slot = i then
                        found <- Some point

                    idx <- idx + 1

                found

            if team.EvaluatorScratch.Length < posCfg.EvalCandidateCount + 1 then
                team.EvaluatorScratch <- Array.zeroCreate (max 1 (posCfg.EvalCandidateCount + 1))

            // The block stands where the manager's line puts it; the directive's shift moves the line with it.
            if defending then
                DefensiveShape.blockInto
                    posCfg
                    frame
                    active
                    (float team.Directive.Params.LineHeight + crispNudge)
                    (float ballFx)
                    (float ballFy)
                    team.FormationTargets

                DefensiveShape.applyBackLineChainShift
                    ctx.Config.Intelligence
                    frame
                    active
                    (MatchMath.goalDirection side)
                    team.FormationTargets

            // A side without the ball marks men as its manager chose; the open-space search below is the attacker's, and
            // run for a defender it walked him away from the man he should be marking.
            let marked =
                if defending then
                    let carrier =
                        match world.State.Ball.Control with
                        | BallControl.Controlled(owner, pid)
                        | BallControl.Receiving(owner, pid, _) when owner <> side ->
                            MatchWorld.slotOf ctx owner pid |> ValueOption.defaultValue -1
                        | _ -> -1

                    DefensiveShape.assign
                        posCfg
                        team.Tactics.Marking
                        frame
                        team.FormationTargets
                        ownPositions
                        team.Shape.Marks
                        active
                        opponent.Frame
                        oppPositions
                        opponentActive
                        carrier
                        (float ballFx)
                        (float ballFy)
                else
                    null

            if defending then
                System.Array.Copy(marked, team.Shape.Marks, team.Shape.Marks.Length)
            else
                System.Array.Fill(team.Shape.Marks, -1)

            let tmCount = active.Length
            let oppCount = opponentActive.Length
            let simdOwnX = posCache.OwnX
            let simdOwnY = posCache.OwnY
            let simdOppX = posCache.OppX
            let simdOppY = posCache.OppY

            for ai = 0 to tmCount - 1 do
                let s = active[ai]
                simdOwnX[ai] <- float32 ownPositions[s].X
                simdOwnY[ai] <- float32 ownPositions[s].Y

            for ai = tmCount to simdOwnX.Length - 1 do
                simdOwnX[ai] <- 1e9f
                simdOwnY[ai] <- 1e9f

            for oi = 0 to oppCount - 1 do
                let s = opponentActive[oi]
                simdOppX[oi] <- float32 oppPositions[s].X
                simdOppY[oi] <- float32 oppPositions[s].Y

            for oi = oppCount to simdOppX.Length - 1 do
                simdOppX[oi] <- 1e9f
                simdOppY[oi] <- 1e9f

            for activeIndex in 0 .. active.Length - 1 do
                let i = active.[activeIndex]
                // Off a full update only the group whose turn it is re-reads the spacing; the others keep the target
                // they last chose. The keeper's angle follows the ball every update. Marks follow moving men, so a
                // defending side re-reads every one of them.
                let due =
                    match refineGroup with
                    | ValueSome group ->
                        defending
                        || i = gkSlot
                        || (boxRun i).IsSome
                        || activeIndex % posCfg.RefineGroups = group
                    | ValueNone -> true

                if due then
                    let tx = team.FormationTargets.[i].X
                    let ty = team.FormationTargets.[i].Y

                    let refinedTarget =
                        if i = gkSlot then
                            sweeperTarget ctx world side gkSlot defending ownCarrierSlot (float ballFx) (float ballFy)
                        elif (boxRun i).IsSome then
                            (boxRun i).Value
                        elif defending then
                            if marked[i] >= 0 then
                                let opponent = oppPositions[marked[i]]
                                let tight = DefensiveShape.holdsMan posCfg team.Tactics.Marking opponent
                                DefensiveShape.markPoint posCfg tight opponent (float ballFx) (float ballFy)
                            else
                                FPoint.ofXY tx ty
                        elif freeMovement && FieldEvaluator.roamsFreely frame.SlotRoles[i] then
                            let anchor =
                                FieldEvaluator.freeAnchor
                                    posCfg.FreeBallPull
                                    (float posCfg.FreeBallStandoff)
                                    (float ballFx)
                                    (float ballFy)
                                    tx
                                    ty

                            FieldEvaluator.refineIntoSimd
                                freeParams
                                simdOwnX
                                simdOwnY
                                tmCount
                                activeIndex
                                simdOppX
                                simdOppY
                                oppCount
                                anchor.X
                                anchor.Y
                        else
                            FieldEvaluator.refineIntoSimd
                                evalParams
                                simdOwnX
                                simdOwnY
                                tmCount
                                activeIndex
                                simdOppX
                                simdOppY
                                oppCount
                                tx
                                ty

                    let fx' =
                        if defending && i <> gkSlot then
                            min refinedTarget.X (float offLine * dir - 1.0)
                        elif frame.SlotRoles[i] = SlotRole.Striker && (boxRun i).IsNone then
                            let shoulder =
                                max (float offLine * dir) (float ballFx)
                                - float cfg.CollectiveAttack.OffsideMargin

                            let share =
                                posCfg.StrikerLineShare
                                + posCfg.StrikerLineDirectness * float team.Tactics.Directness

                            if shoulder > refinedTarget.X then
                                refinedTarget.X + share * (shoulder - refinedTarget.X)
                            else
                                refinedTarget.X
                        else
                            refinedTarget.X

                    let wx = fx' * dir
                    let mutable wy = refinedTarget.Y

                    // Off-ball marginal value & decoy runs: attackers shift out of opponent cover shadows into
                    // high-control pockets or pull markers away from the carrier's lane, degraded by Positioning/Vision.
                    let wx =
                        if
                            not defending
                            && i <> gkSlot
                            && i <> ownCarrierSlot
                            && ownCarrierSlot >= 0
                            && (boxRun i).IsNone
                            && (frame.SlotRoles.[i] = SlotRole.Striker
                                || frame.SlotRoles.[i] = SlotRole.Winger
                                || frame.SlotRoles.[i] = SlotRole.AttackingMid
                                || frame.SlotRoles.[i] = SlotRole.CenterMid)
                        then
                            let struct (rx, ry) =
                                SpatialControl.refineAttackTarget
                                    ctx
                                    world
                                    side
                                    i
                                    (float frame.PosX.[ownCarrierSlot])
                                    (float frame.PosY.[ownCarrierSlot])
                                    wx
                                    wy
                                    (float offLine)

                            wy <- ry
                            rx
                        else
                            wx

                    let inset = float posCfg.TargetInset
                    let safeHalfLength = float Pitch.HalfLength - inset
                    let safeHalfWidth = float Pitch.HalfWidth - inset
                    team.Shape.TargetsX.[i] <- float32 (MatchMath.clamp (-safeHalfLength) safeHalfLength wx)

                    team.Shape.TargetsY.[i] <- float32 (MatchMath.clamp (-safeHalfWidth) safeHalfWidth wy)

    /// The pass-lane owners are picked in distance order, and a plain sort would allocate its key array, closure
    /// and result on every reassessment. Thread-static because the away half of a tick runs on the lane thread.
    [<AbstractClass; Sealed>]
    type private OutletScratch =
        [<System.ThreadStatic; DefaultValue>]
        static val mutable private order: int[]

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private distance: float[]

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private depth: float[]

        static member Ensure(count: int) =
            if isNull OutletScratch.order || OutletScratch.order.Length < count then
                OutletScratch.order <- Array.zeroCreate count
                OutletScratch.distance <- Array.zeroCreate count
                OutletScratch.depth <- Array.zeroCreate count

        static member Order = OutletScratch.order
        static member Distance = OutletScratch.distance
        static member Depth = OutletScratch.depth

    let private sameOpponent (previous: PlayerId voption) (next: PlayerId voption) =
        match previous, next with
        | ValueNone, ValueNone -> true
        | ValueSome a, ValueSome b -> a = b
        | _ -> false

    let private assignDefensiveTasks
        (ctx: MatchContext)
        (world: World)
        side
        mode
        (primary: int)
        (cover: int)
        rest1
        rest2
        =
        let team = MatchWorld.team world side
        let frame = team.Frame
        let opponent = MatchWorld.team world (MatchWorld.oppOf side)
        let cfg = ctx.Config.DefensiveTransition
        let dir = MatchMath.goalDirection side
        let ball = world.State.Ball.Position
        let previousTasks = team.Defense.Tasks
        Array.fill frame.DefensiveRoles 0 frame.SlotCount DefensiveRole.Unassigned
        Array.fill frame.RoleBias 0 frame.SlotCount 1.0f

        // A task identical to the standing one is left in place, so a steady plan allocates nothing.
        let assign slot role (target: Vec2) (opponentId: PlayerId voption) =
            let inset =
                if role = DefensiveRole.FirstDefender then
                    0.0
                else
                    float ctx.Config.Positioning.TargetInset

            let x =
                MatchMath.clamp (-float Pitch.HalfLength + inset) (float Pitch.HalfLength - inset) (float target.X)

            let y =
                MatchMath.clamp (-float Pitch.HalfWidth + inset) (float Pitch.HalfWidth - inset) (float target.Y)

            let targetX = x * 1.0<meter>
            let targetY = y * 1.0<meter>

            match team.Defense.Tasks[slot] with
            | ValueSome previous when
                previous.Role = role
                && previous.Target.X = targetX
                && previous.Target.Y = targetY
                && sameOpponent previous.Opponent opponentId
                ->
                ()
            | _ ->
                team.Defense.Tasks[slot] <-
                    ValueSome
                        { Role = role
                          Target = Vec2.create targetX targetY
                          Opponent = opponentId }

            team.Frame.DefensiveRoles[slot] <- role

        for slot in 0 .. frame.SlotCount - 1 do
            if not (TransitionGeometry.outfielder frame slot) then
                team.Defense.Tasks[slot] <- ValueNone

        let protect slot =
            if slot >= 0 then
                let mutable runner = -1
                let mutable deepest = float ball.X * dir

                for candidate in MatchWorld.activeSlots opponent.Frame do
                    let sameCorridor =
                        if slot = rest1 then
                            float opponent.Frame.PosY[candidate] <= float ball.Y
                        else
                            float opponent.Frame.PosY[candidate] >= float ball.Y

                    if TransitionGeometry.outfielder opponent.Frame candidate && sameCorridor then
                        let x = float opponent.Frame.PosX[candidate] * dir

                        if x < deepest then
                            runner <- candidate
                            deepest <- x

                let ownSide = if team.Frame.PosY[slot] < 0.0f then -1.0 else 1.0

                let y =
                    if runner >= 0 then
                        (float ball.Y + float opponent.Frame.PosY[runner]) / 2.0
                    else
                        float ball.Y + ownSide * float cfg.DepthSafety

                let opponentId =
                    if runner >= 0 then
                        ValueSome opponent.RosterIds[runner]
                    else
                        ValueNone

                let x =
                    min (float team.Shape.TargetsX[slot] * dir) (deepest - float cfg.DepthSafety - float cfg.CoverDepth)

                // Depth only matters while there is pitch behind the line; near his own goal the deep man guards
                // the goal mouth, so the band he may stand in narrows toward the posts as he nears the goal line.
                // Measured across the pitch alone, a ball on the byline left him on the goal line outside the post.
                let halfWidth =
                    min
                        (float cfg.CentralHalfWidth)
                        (float Pitch.GoalHalfWidth
                         + abs (x * dir - float (MatchMath.ownGoalX side)) * cfg.DepthConeSlope)

                assign
                    slot
                    DefensiveRole.ProtectDepth
                    (Vec2.create (x * dir * 1.0<meter>) (MatchMath.clamp -halfWidth halfWidth y * 1.0<meter>))
                    opponentId

        protect rest1
        protect rest2

        let available slot =
            TransitionGeometry.outfielder team.Frame slot
            && slot <> rest1
            && slot <> rest2
            && slot <> primary
            && slot <> cover

        if mode = Counterpress then
            let screensWanted =
                cfg.MaximumScreens
                + int (System.Math.Round(TransitionGeometry.pressShift team * float cfg.PressExtraScreens))

            let window = TransitionGeometry.pressWindow cfg team

            if primary >= 0 then
                assign primary DefensiveRole.FirstDefender (TransitionGeometry.pressPoint ctx world side) ValueNone
                frame.RoleBias[primary] <- float32 (1.0 + ctx.Config.Team.RoleBiasStrength)

            if cover >= 0 then
                assign cover DefensiveRole.Cover (TransitionGeometry.coverPoint ctx world side) ValueNone

            let mutable screens = 0
            // Greedy one-to-one lane ownership is bounded by slots, not by combinations of player assignments.
            let opponentSlots = MatchWorld.activeSlots opponent.Frame
            OutletScratch.Ensure opponent.Frame.SlotCount
            let order = OutletScratch.Order
            let distances = OutletScratch.Distance
            let depths = OutletScratch.Depth

            for index in 0 .. opponentSlots.Length - 1 do
                let slot = opponentSlots[index]

                distances[slot] <-
                    MatchMath.dist
                        ball.X
                        ball.Y
                        (MatchWorld.posX opponent.Frame slot)
                        (MatchWorld.posY opponent.Frame slot)

                depths[slot] <- float opponent.Frame.PosX[slot] * dir

                // Insertion by (distance, depth, slot): a total order, so it matches the stable sort it replaces.
                let mutable position = index

                while position > 0
                      && (let other = order[position - 1]

                          distances[slot] < distances[other]
                          || (distances[slot] = distances[other]
                              && (depths[slot] < depths[other] || (depths[slot] = depths[other] && slot < other)))) do
                    order[position] <- order[position - 1]
                    position <- position - 1

                order[position] <- slot

            for index in 0 .. opponentSlots.Length - 1 do
                let outlet = order[index]
                let ox, oy = float opponent.Frame.PosX[outlet], float opponent.Frame.PosY[outlet]

                let distance =
                    MatchMath.dist
                        ball.X
                        ball.Y
                        (MatchWorld.posX opponent.Frame outlet)
                        (MatchWorld.posY opponent.Frame outlet)

                let isCarrier =
                    match world.State.Ball.Control with
                    | BallControl.Controlled(_, pid)
                    | BallControl.Receiving(_, pid, _) -> opponent.RosterIds[outlet] = pid
                    | _ -> false

                if
                    screens < screensWanted
                    && TransitionGeometry.outfielder opponent.Frame outlet
                    && not isCarrier
                    && distance <= float ctx.Config.Actions.MaxPassExecutionDistance
                then
                    let target =
                        Vec2.create
                            ((float ball.X + (ox - float ball.X) * cfg.ScreenFraction
                              - dir * float cfg.ApproachOffset)
                             * 1.0<meter>)
                            ((float ball.Y + (oy - float ball.Y) * cfg.ScreenFraction) * 1.0<meter>)

                    let outletId = opponent.RosterIds[outlet]
                    let mutable previous = -1
                    let slots = MatchWorld.activeSlots frame
                    let mutable scan = 0

                    while previous < 0 && scan < slots.Length do
                        let slot = slots[scan]

                        if available slot then
                            match previousTasks[slot] with
                            | ValueSome task when
                                task.Role = DefensiveRole.Screen && ValueOption.contains outletId task.Opponent
                                ->
                                previous <- slot
                            | _ -> ()

                        scan <- scan + 1

                    let struct (chosen, time) =
                        TransitionGeometry.chooseSlotFor
                            cfg.MarkEffort
                            ctx
                            frame
                            target
                            (fun slot -> not (available slot) || team.Frame.DefensiveRoles[slot] = DefensiveRole.Screen)
                            previous
                            cfg.HandoffAdvantage

                    if chosen >= 0 && time <= window then
                        assign chosen DefensiveRole.Screen target (ValueSome outletId)
                        screens <- screens + 1

        let nearGoal =
            MatchMath.dist ball.X ball.Y (MatchMath.ownGoalX side) 0.0<meter> < float cfg.EngageGoalDistance

        // A side that does not press still confronts the ball: someone goal-side stands in the carrier's path and makes
        // him go round. Without that man a block only watches the carrier walk at it.
        if mode <> Counterpress then
            let mutable previous = -1

            for slot in MatchWorld.activeSlots frame do
                match previousTasks[slot] with
                | ValueSome task when
                    previous < 0
                    && (task.Role = DefensiveRole.Contain
                        || task.Role = DefensiveRole.Engage
                        || task.Role = DefensiveRole.FirstDefender)
                    ->
                    previous <- slot
                | _ -> ()

            let target = TransitionGeometry.containPoint ctx world side

            // Only a defender still goal-side can stand in the carrier's way; one he has passed would only chase
            // him from behind into a foul. Goal-side is measured along the line from the ball to the goal, the way a
            // carrier cutting in runs, not along the pitch's length.
            let towardGoalX = float (MatchMath.ownGoalX side) - float ball.X
            let towardGoalY = -float ball.Y

            let towardGoal =
                max 1e-6 (sqrt (towardGoalX * towardGoalX + towardGoalY * towardGoalY))

            let goalSide slot =
                ((float frame.PosX[slot] - float ball.X) * towardGoalX
                 + (float frame.PosY[slot] - float ball.Y) * towardGoalY)
                / towardGoal
                >= -float cfg.BeatenMargin

            let struct (contain, arrival) =
                TransitionGeometry.chooseSlotFor
                    1.0
                    ctx
                    frame
                    target
                    (fun slot -> not (available slot && goalSide slot))
                    previous
                    cfg.HandoffAdvantage

            // A retreating side gives up its opponent's half: the man on the ball meets the carrier only once he has
            // crossed halfway, or anywhere near goal.
            let inOwnHalf = float ball.X * dir <= 0.0

            if contain >= 0 && (nearGoal || (inOwnHalf && arrival <= cfg.LocalArrivalWindow)) then
                // Delay until help arrives, then close: with a team-mate goal-side close behind to take the carrier
                // if he gets past, the man on the ball stops giving ground and steps up to him, where any loose touch
                // is his. Alone, a step that is beaten is a free run at goal, so he jockeys at a distance.
                let supportRadius = float cfg.EngageSupportRadius
                let mutable support = 0

                for slot in MatchWorld.activeSlots frame do
                    if slot <> contain && TransitionGeometry.outfielder frame slot && goalSide slot then
                        let dx = float frame.PosX[slot] - float ball.X
                        let dy = float frame.PosY[slot] - float ball.Y

                        if
                            dx * towardGoalX + dy * towardGoalY >= 0.0
                            && dx * dx + dy * dy <= supportRadius * supportRadius
                        then
                            support <- support + 1

                // He stays the man on the ball, not a presser: a side out of its press keeps its shape behind him.
                if support >= cfg.EngageSupportCount then
                    assign contain DefensiveRole.Engage (TransitionGeometry.pressPoint ctx world side) ValueNone
                else
                    assign contain DefensiveRole.Contain target ValueNone

        // Everyone else takes his place in the zonal shape. A man with an opponent in his zone marks him; a man left
        // ahead of the ball runs back to his place, committed, before he reads the game again; the rest hold their
        // zone, which follows the ball, and need no task.
        for slot in MatchWorld.activeSlots frame do
            if
                TransitionGeometry.outfielder frame slot
                && frame.DefensiveRoles[slot] = DefensiveRole.Unassigned
            then
                let target =
                    Vec2.create
                        (float team.Shape.TargetsX[slot] * 1.0<meter>)
                        (float team.Shape.TargetsY[slot] * 1.0<meter>)

                let mark = team.Shape.Marks[slot]

                if mark >= 0 then
                    assign slot DefensiveRole.Marker target (ValueSome opponent.RosterIds[mark])
                elif float frame.PosX[slot] * dir > float ball.X * dir + float cfg.BeatenMargin then
                    // He runs back to his zone, but never to a spot ahead of the ball: a zone that rides up with the
                    // ball would leave the carrier an outlet behind the block.
                    let x =
                        min (float team.Shape.TargetsX[slot] * dir) (float ball.X * dir - float cfg.RetreatBallGap)

                    assign slot DefensiveRole.RecoverShape (Vec2.create (x * dir * 1.0<meter>) target.Y) ValueNone
                else
                    team.Defense.Tasks[slot] <- ValueNone

    let private assignOrganizedDefense (ctx: MatchContext) (world: World) side =
        let team = MatchWorld.team world side
        let frame = team.Frame
        let cfg = ctx.Config.DefensiveTransition
        let struct (rest1, rest2) = TransitionGeometry.restDefendersV world side
        let mutable hadTasks = false
        let mutable previousPrimary = -1
        let mutable previousCover = -1

        for slot in MatchWorld.activeSlots frame do
            match team.Defense.Tasks[slot] with
            | ValueSome task ->
                hadTasks <- true
                // The last slot holding the role wins, as the per-role scans it replaces resolved duplicates.
                if task.Role = DefensiveRole.FirstDefender then
                    previousPrimary <- slot

                if task.Role = DefensiveRole.Cover then
                    previousCover <- slot
            | ValueNone -> ()

        let ball = world.State.Ball.Position
        let dir = MatchMath.goalDirection side
        let pressGate = TeamDecide.pressGate team.Tactics

        let eligible slot =
            slot <> rest1
            && slot <> rest2
            && float frame.Condition[slot] >= cfg.MinimumPressCondition
            && float frame.PosX[slot] * dir <= float ball.X * dir + float cfg.BeatenMargin

        let mutable depthThreat = rest2 < 0

        if rest2 >= 0 then
            let depthLine = float frame.PosX[rest2] * dir
            let opponents = (MatchWorld.team world (MatchWorld.oppOf side)).Frame

            for slot in MatchWorld.activeSlots opponents do
                if
                    TransitionGeometry.outfielder opponents slot
                    && float opponents.PosX[slot] * dir < depthLine - float cfg.DepthSafety
                    && abs (float opponents.PosY[slot]) <= float cfg.CentralHalfWidth
                then
                    depthThreat <- true

        let mutable reason = OrganizedUnavailable
        let mutable nextPrimary = -1
        let mutable nextCover = -1

        // How eagerly and how high to press are orders for the rest of the pitch. A ball that has reached a side's own
        // ground is gone out to by any side, the man on it covered: told to sit back, it only watched there too.
        let onOwnGround =
            MatchMath.dist ball.X ball.Y (MatchMath.ownGoalX side) 0.0<meter> < float cfg.EngageGoalDistance

        if not onOwnGround && float team.Tactics.PressIntensity < cfg.MinimumPressIntensity then
            reason <- OrganizedTacticalRestraint
        elif not onOwnGround && float ball.X * dir <= pressGate then
            reason <- OrganizedOutsidePressZone
        elif depthThreat then
            reason <- OrganizedDepthThreat
        else
            let struct (primary, arrival) =
                TransitionGeometry.chooseSlotFor
                    1.0
                    ctx
                    frame
                    (TransitionGeometry.pressPoint ctx world side)
                    (fun slot -> not (eligible slot))
                    previousPrimary
                    cfg.HandoffAdvantage

            if primary < 0 || arrival > TransitionGeometry.pressWindow cfg team then
                reason <- OrganizedUnavailable
            else
                let struct (cover, coverArrival) =
                    TransitionGeometry.chooseSlotFor
                        cfg.CoverEffort
                        ctx
                        frame
                        (TransitionGeometry.coverPoint ctx world side)
                        (fun slot -> not (eligible slot) || slot = primary)
                        previousCover
                        cfg.HandoffAdvantage

                if cover < 0 || coverArrival > cfg.CoverArrivalWindow then
                    reason <- OrganizedUnavailable
                else
                    reason <- OrganizedPressure
                    nextPrimary <- primary
                    nextCover <- cover

        if
            world.Observation.Enabled
            && (not hadTasks || nextPrimary <> previousPrimary || nextCover <> previousCover)
        then
            let player slot =
                if slot >= 0 then Some team.RosterIds[slot] else None

            world.Observation.Record(
                world.State.Tick,
                ValueNone,
                OrganizedDefenseEvaluated
                    { Side = side
                      Reason = reason
                      Primary = player nextPrimary
                      Cover = player nextCover }
            )
            |> ignore

        assignDefensiveTasks
            ctx
            world
            side
            (if reason = OrganizedPressure then Counterpress else Retreat)
            nextPrimary
            nextCover
            rest1
            rest2

    let step: SystemStep =
        fun ctx rng world _ ->
            let tick = world.State.Tick

            refreshPositionCaches world ClubSide.Home
            refreshPositionCaches world ClubSide.Away

            let cfg = ctx.Ctx.Config
            let interceptParams = InterceptTable.parameters cfg.Intercept cfg.Movement cfg.Ball
            InterceptTable.computeBothInto interceptParams world

            let position side =
                let team = MatchWorld.team world side

                // A team that did not position on the previous update (kick-off, a dead ball) refines everyone.
                let cadence = int ctx.Ctx.Config.DefensiveTransition.ReevaluateTicks
                let groups = ctx.Ctx.Config.Positioning.RefineGroups

                let refineGroup =
                    if
                        groups <= 1
                        || team.LastRoleAssignmentTick < 0<subtick>
                        || int (tick - team.LastRoleAssignmentTick) > cadence
                    then
                        ValueNone
                    else
                        ValueSome((int tick / max 1 cadence) % groups)

                positionTeam ctx.Ctx world side refineGroup

                match team.Defense.Episode with
                | Some episode when episode.EndedAt.IsNone ->
                    let struct (rest1, rest2) = TransitionGeometry.restDefendersV world side

                    assignDefensiveTasks
                        ctx.Ctx
                        world
                        side
                        episode.Mode
                        (Option.defaultValue -1 episode.Primary)
                        (Option.defaultValue -1 episode.Cover)
                        rest1
                        rest2
                | _ ->
                    match world.State.Flow, MatchWorld.sideInPossession ctx.Ctx world with
                    | MatchFlow.Live, ValueSome owner when owner <> side -> assignOrganizedDefense ctx.Ctx world side
                    | _ -> assignRoles ctx.Ctx world side

                team.LastRoleAssignmentTick <- tick

            MatchWorld.bothTeams world position

            rng
