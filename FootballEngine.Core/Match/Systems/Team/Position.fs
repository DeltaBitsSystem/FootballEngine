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
    let private assignRolesCore
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (team: TeamWorld)
        (active: int[])
        : unit =
        let frame = team.Frame
        let cfg = ctx.Config.Team
        let ballX = float world.State.Ball.Position.X
        let ballY = float world.State.Ball.Position.Y
        let ownGoalX = float (MatchMath.ownGoalX side)
        let posX = frame.PosX
        let posY = frame.PosY
        let roles = frame.SlotRoles
        let nearest = MatchWorld.looseBallChaserSlot world side

        let mutable rest1 = -1
        let mutable rest2 = -1
        let mutable restDistSq1 = System.Double.PositiveInfinity
        let mutable restDistSq2 = System.Double.PositiveInfinity

        for i = 0 to active.Length - 1 do
            let slot = active[i]

            if roles[slot] <> SlotRole.Goalkeeper && slot <> nearest then
                let dx = float posX[slot] - ownGoalX
                let dy = float posY[slot]
                let dSq = dx * dx + dy * dy

                if dSq < restDistSq1 || (dSq = restDistSq1 && (rest1 < 0 || slot < rest1)) then
                    rest2 <- rest1
                    restDistSq2 <- restDistSq1
                    rest1 <- slot
                    restDistSq1 <- dSq
                elif dSq < restDistSq2 || (dSq = restDistSq2 && (rest2 < 0 || slot < rest2)) then
                    rest2 <- slot
                    restDistSq2 <- dSq

        let mutable cover = -1
        let mutable coverDistSq = System.Double.PositiveInfinity

        for i = 0 to active.Length - 1 do
            let slot = active[i]

            if
                roles[slot] <> SlotRole.Goalkeeper
                && slot <> nearest
                && slot <> rest1
                && slot <> rest2
            then
                let dx = float posX[slot] - ballX
                let dy = float posY[slot] - ballY
                let dSq = dx * dx + dy * dy

                if dSq < coverDistSq || (dSq = coverDistSq && (cover < 0 || slot < cover)) then
                    cover <- slot
                    coverDistSq <- dSq

        let defRoles = frame.DefensiveRoles
        let roleBias = frame.RoleBias
        let biasFirst = float32 (1.0 + cfg.RoleBiasStrength)
        let biasCover = float32 (1.0 + cfg.RoleBiasStrength * 0.3)
        let biasRest = float32 (1.0 + cfg.RoleBiasStrength * 0.5)

        for i = 0 to active.Length - 1 do
            let slot = active[i]

            if slot = nearest then
                defRoles[slot] <- DefensiveRole.FirstDefender
                roleBias[slot] <- biasFirst
            elif slot = cover then
                defRoles[slot] <- DefensiveRole.Cover
                roleBias[slot] <- biasCover
            elif slot = rest1 || slot = rest2 then
                defRoles[slot] <- DefensiveRole.Marker
                roleBias[slot] <- biasRest
            else
                defRoles[slot] <- DefensiveRole.Unassigned
                roleBias[slot] <- 1.0f

    let private assignRoles (ctx: MatchContext) (world: World) (side: ClubSide) : unit =
        let team = MatchWorld.team world side
        let frame = team.Frame
        DefensiveTransitionState.clearTasks frame team.Defense
        let active = MatchWorld.activeSlots frame

        if active.Length > 0 then
            assignRolesCore ctx world side team active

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
        let roles = frame.SlotRoles
        let profiles = (MatchWorld.lineup ctx side).Profiles
        let mutable rotatedMask = 0UL

        for ai = 0 to active.Length - 1 do
            let a = active.[ai]

            if a < 64 && (rotatedMask &&& (1UL <<< a)) = 0UL then
                let roleA = roles.[a]

                if roleA = SlotRole.FullBack && ownPositions.[a].X > 0.0 then
                    let ax = ownPositions.[a].X
                    let ay = ownPositions.[a].Y
                    let axLimit = ax - 5.0
                    let mutable bestMid = -1
                    let mutable bestDistSq = radiusSq

                    for bi = 0 to active.Length - 1 do
                        let b = active.[bi]

                        if b <> a && b < 64 && (rotatedMask &&& (1UL <<< b)) = 0UL then
                            let roleB = roles.[b]

                            if
                                (roleB = SlotRole.DefensiveMid || roleB = SlotRole.CenterMid)
                                && ownPositions.[b].X < axLimit
                            then
                                let dx = ax - ownPositions.[b].X
                                let dy = ay - ownPositions.[b].Y
                                let dSq = dx * dx + dy * dy

                                if dSq < bestDistSq then
                                    bestDistSq <- dSq
                                    bestMid <- b

                    if bestMid >= 0 then
                        let pA = profiles.[a]
                        let pB = profiles.[bestMid]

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
                    let ax = ownPositions.[a].X
                    let ay = ownPositions.[a].Y
                    let axPlus4 = ax + 4.0
                    let mutable bestAm = -1
                    let mutable bestDistSq = radiusSq

                    for bi = 0 to active.Length - 1 do
                        let b = active.[bi]

                        if b <> a && b < 64 && (rotatedMask &&& (1UL <<< b)) = 0UL then
                            let roleB = roles.[b]

                            if
                                (roleB = SlotRole.AttackingMid || roleB = SlotRole.CenterMid)
                                && ownPositions.[b].X > axPlus4
                            then
                                let dx = ax - ownPositions.[b].X
                                let dy = ay - ownPositions.[b].Y
                                let dSq = dx * dx + dy * dy

                                if dSq < bestDistSq then
                                    bestDistSq <- dSq
                                    bestAm <- b

                    if bestAm >= 0 then
                        let pA = profiles.[a]
                        let pB = profiles.[bestAm]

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
        let oppRoles = oppFrame.SlotRoles

        // Find up to `required` (<= 4) deepest opponent stay-up outfielders in a single pass.
        let mutable o0, o1, o2, o3 = -1, -1, -1, -1
        let mutable x0, x1, x2, x3 = 15.0, 15.0, 15.0, 15.0

        for oi = 0 to oppActive.Length - 1 do
            let o = oppActive.[oi]

            if o < 64 && oppRoles.[o] <> SlotRole.Goalkeeper then
                let ox = oppPositions.[o].X

                if ox < x0 then
                    o3 <- o2
                    x3 <- x2
                    o2 <- o1
                    x2 <- x1
                    o1 <- o0
                    x1 <- x0
                    o0 <- o
                    x0 <- ox
                elif required > 1 && ox < x1 then
                    o3 <- o2
                    x3 <- x2
                    o2 <- o1
                    x2 <- x1
                    o1 <- o
                    x1 <- ox
                elif required > 2 && ox < x2 then
                    o3 <- o2
                    x3 <- x2
                    o2 <- o
                    x2 <- ox
                elif required > 3 && ox < x3 then
                    o3 <- o
                    x3 <- ox

        if o0 >= 0 then
            let roles = frame.SlotRoles
            let profiles = (MatchWorld.lineup ctx side).Profiles
            let minGoalSideX = -float Pitch.HalfLength + 8.0
            let mutable assignedDefMask = 0UL

            for k = 0 to required - 1 do
                let deepestOpp =
                    match k with
                    | 0 -> o0
                    | 1 -> o1
                    | 2 -> o2
                    | _ -> o3

                if deepestOpp >= 0 then
                    let oppX = oppPositions.[deepestOpp].X
                    let oppY = oppPositions.[deepestOpp].Y
                    let mutable bestDef = -1
                    let mutable bestScore = System.Double.MaxValue

                    for ai = 0 to active.Length - 1 do
                        let d = active.[ai]

                        if d < 64 && (assignedDefMask &&& (1UL <<< d)) = 0UL then
                            let role = roles.[d]

                            if
                                role = SlotRole.Defender
                                || role = SlotRole.DefensiveMid
                                || role = SlotRole.FullBack
                            then
                                let rolePenalty =
                                    match role with
                                    | SlotRole.Defender -> 0.0
                                    | SlotRole.DefensiveMid -> 4.0
                                    | _ -> 9.0

                                let td = targets.[d]
                                let dy = abs (td.Y - oppY)
                                let score = rolePenalty + dy + max 0.0 (td.X - oppX) * 0.5

                                if score < bestScore then
                                    bestScore <- score
                                    bestDef <- d

                    if bestDef >= 0 then
                        assignedDefMask <- assignedDefMask ||| (1UL <<< bestDef)
                        let p = profiles.[bestDef]
                        let discipline = MatchMath.clamp01 (float p.Positioning / 85.0)
                        let goalSideX = max minGoalSideX (oppX - 2.5)
                        let td = targets.[bestDef]

                        if td.X > goalSideX then
                            let clampedX = td.X + (goalSideX - td.X) * discipline
                            let shiftedY = td.Y + (oppY - td.Y) * 0.35 * discipline
                            targets.[bestDef] <- FPoint.ofXY clampedX shiftedY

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
            let oppTeam = MatchWorld.team world (MatchWorld.oppOf side)

            let tOpp =
                if oppTeam.PositionCache.OutfieldCount > 0 then
                    SpatialControl.fastestOutfieldArrivalCached
                        mCfg
                        reach
                        oppFrame
                        oppTeam.PositionCache
                        team.PositionCache.DistSqScratch
                        -1
                        System.Double.NegativeInfinity
                        ballWx
                        ballFy
                else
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

    let private positionTeamCore
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (team: TeamWorld)
        (dir: float)
        (ballFx: float<meter>)
        (ballFy: float<meter>)
        (defending: bool)
        (ownCarrierSlot: int)
        (refineGroup: int voption)
        : unit =
        let frame = team.Frame
        let lineup = MatchWorld.lineup ctx side
        let cfg = ctx.Config
        let posCfg = cfg.Positioning
        let posCache = team.PositionCache
        let ballFx32 = float32 ballFx
        let ballFy32 = float32 ballFy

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

        Formation.queryIntoNudged formation ballFx ballFy crispNudge team.FormationTargets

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

        let pairParams: LateralPairs.PairParams =
            { SwapThreshold = float posCfg.LateralSwapThreshold }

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

            applyRestDefense ctx side team frame active opponent.Frame opponentActive oppPositions team.FormationTargets

        // The formation cannot know the local spacing, so each slot's target is
        // refined against live positions before being written to world frame.
        let gkSlot =
            match team.GoalkeeperSlot with
            | Some value -> value
            | None -> lineup.Profiles |> Array.findIndex (fun p -> p.Role = SlotRole.Goalkeeper)

        // With the ball wide in the final third the men who score from crosses attack the box: the near post, the far
        // post, then the far edge of the cross zone, each taken by the nearest runner still free. They stop at the
        // offside line, where the cross itself starts their run. Up to three slots fit on the stack without allocating.
        let mutable boxSlot0, boxSlot1, boxSlot2 = -1, -1, -1
        let mutable boxPoint0 = FPoint.ofXY 0.0 0.0
        let mutable boxPoint1 = FPoint.ofXY 0.0 0.0
        let mutable boxPoint2 = FPoint.ofXY 0.0 0.0

        let actions = cfg.Actions
        let length = float Pitch.HalfLength

        if
            not defending
            && posCfg.BoxRunners > 0
            && abs (float ballFy) >= float actions.CrossMinWidth
            && length - float ballFx <= float actions.CrossMaxDepth
        then
            let sign = if float ballFy >= 0.0 then 1.0 else -1.0
            let near = length - float actions.CrossZoneNear
            let goalPost = float Pitch.GoalHalfWidth
            let pointCount = min 3 posCfg.BoxRunners

            let legal =
                max (float offLine * dir) (float ballFx)
                - float cfg.CollectiveAttack.OffsideMargin

            let carrier = ownCarrierSlot
            let mutable takenMask = 0UL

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
                    let pt = FPoint.ofXY (min px legal) py

                    if boxSlot0 < 0 then
                        boxSlot0 <- best
                        boxPoint0 <- pt
                    elif boxSlot1 < 0 then
                        boxSlot1 <- best
                        boxPoint1 <- pt
                    else
                        boxSlot2 <- best
                        boxPoint2 <- pt

        team.Shape.BoxRuns <-
            (if boxSlot0 >= 0 then 1UL <<< boxSlot0 else 0UL)
            ||| (if boxSlot1 >= 0 then 1UL <<< boxSlot1 else 0UL)
            ||| (if boxSlot2 >= 0 then 1UL <<< boxSlot2 else 0UL)

        let inline boxRun i =
            if i = boxSlot0 then ValueSome boxPoint0
            elif i = boxSlot1 then ValueSome boxPoint1
            elif i = boxSlot2 then ValueSome boxPoint2
            else ValueNone

        let inset = float posCfg.TargetInset
        let safeHalfLength = float Pitch.HalfLength - inset
        let safeHalfWidth = float Pitch.HalfWidth - inset
        let shapeTargetsX = team.Shape.TargetsX
        let shapeTargetsY = team.Shape.TargetsY
        let formTargets = team.FormationTargets

        // The block stands where the manager's line puts it; the directive's shift moves the line with it.
        if defending then
            DefensiveShape.blockInto
                posCfg
                frame
                active
                (float team.Directive.Params.LineHeight + crispNudge)
                (float ballFx)
                (float ballFy)
                formTargets

            DefensiveShape.applyBackLineChainShift ctx.Config.Intelligence frame active dir formTargets

            let carrier =
                match world.State.Ball.Control with
                | BallControl.Controlled(owner, pid)
                | BallControl.Receiving(owner, pid, _) when owner <> side ->
                    MatchWorld.slotOf ctx owner pid |> ValueOption.defaultValue -1
                | _ -> -1

            // Write directly into team.Shape.Marks without an intermediate scratch copy.
            let marks = team.Shape.Marks

            let tightMask =
                OppositionOrders.slotsUnder FootballEngine.Domain.OppositionOrder.TightMark team.Tactics opponent

            DefensiveShape.assignInto
                posCfg
                team.Tactics.Marking
                tightMask
                frame
                formTargets
                ownPositions
                marks
                active
                opponent.Frame
                oppPositions
                opponentActive
                carrier
                (float ballFx)
                (float ballFy)
                marks

            let maxDefX = float offLine * dir - 1.0
            let marking = team.Tactics.Marking
            let isZonal = marking = FootballEngine.Domain.Marking.Zonal
            let ballFxF = float ballFx
            let ballFyF = float ballFy

            for activeIndex = 0 to active.Length - 1 do
                let i = active.[activeIndex]

                let refinedTarget =
                    if i = gkSlot then
                        sweeperTarget ctx world side gkSlot true ownCarrierSlot ballFxF ballFyF
                    elif marks[i] >= 0 then
                        let oppPt = oppPositions[marks[i]]

                        let tight =
                            (tightMask >>> marks[i]) &&& 1UL = 1UL
                            || (not isZonal && DefensiveShape.holdsMan posCfg marking oppPt)

                        DefensiveShape.markPoint posCfg tight oppPt ballFxF ballFyF
                    else
                        formTargets.[i]

                let fx' =
                    if i <> gkSlot then
                        min refinedTarget.X maxDefX
                    else
                        refinedTarget.X

                let wx = fx' * dir
                shapeTargetsX.[i] <- float32 (MatchMath.clamp (-safeHalfLength) safeHalfLength wx)
                shapeTargetsY.[i] <- float32 (MatchMath.clamp (-safeHalfWidth) safeHalfWidth refinedTarget.Y)
        else
            System.Array.Fill(team.Shape.Marks, -1)

            let evalParams: FieldEvaluator.EvaluatorParams =
                { TeammateWeight = posCfg.EvalTeammateWeight
                  OpponentWeight = posCfg.EvalOpponentWeight
                  ProgressWeight = posCfg.EvalGoalWeight
                  OppOurWeight = float posCfg.EvalOppOurWeight
                  SearchRadius = float posCfg.EvalSearchRadius
                  CandidateCount = posCfg.EvalCandidateCount
                  MinTeammateDist = float posCfg.EvalMinTeammateDist
                  OffsideX = ValueSome(float offLine * dir) }

            let freeMovement = team.Tactics.Movement = FootballEngine.Domain.Movement.Free

            let freeParams =
                { evalParams with
                    SearchRadius = float posCfg.FreeSearchRadius }

            let tmCount = active.Length
            let oppCount = opponentActive.Length
            let simdOwnX = posCache.OwnX
            let simdOwnY = posCache.OwnY
            let simdOppX = posCache.OppX
            let simdOppY = posCache.OppY
            let ownPosX32 = frame.PosX
            let ownPosY32 = frame.PosY
            let oppPosX32 = opponent.Frame.PosX
            let oppPosY32 = opponent.Frame.PosY
            let dir32 = float32 dir

            for ai = 0 to tmCount - 1 do
                let s = active[ai]
                simdOwnX[ai] <- ownPosX32[s] * dir32
                simdOwnY[ai] <- ownPosY32[s]

            for ai = tmCount to simdOwnX.Length - 1 do
                simdOwnX[ai] <- 1e9f
                simdOwnY[ai] <- 1e9f

            for oi = 0 to oppCount - 1 do
                let s = opponentActive[oi]
                simdOppX[oi] <- oppPosX32[s] * dir32
                simdOppY[oi] <- oppPosY32[s]

            for oi = oppCount to simdOppX.Length - 1 do
                simdOppX[oi] <- 1e9f
                simdOppY[oi] <- 1e9f

            let oppCache = opponent.PositionCache
            let hasCarrier = ownCarrierSlot >= 0

            let carrierX =
                if hasCarrier then
                    float frame.PosX.[ownCarrierSlot]
                else
                    0.0

            let carrierY =
                if hasCarrier then
                    float frame.PosY.[ownCarrierSlot]
                else
                    0.0

            let offsideWorld = float offLine

            let strikerShoulder =
                max (float offLine * dir) (float ballFx)
                - float cfg.CollectiveAttack.OffsideMargin

            let strikerShare =
                posCfg.StrikerLineShare
                + posCfg.StrikerLineDirectness * float team.Tactics.Directness

            let refineGroupVal =
                match refineGroup with
                | ValueSome g -> g
                | ValueNone -> -1

            let refineMod = posCfg.RefineGroups

            for activeIndex = 0 to active.Length - 1 do
                let i = active.[activeIndex]
                let boxTarget = boxRun i

                let due =
                    refineGroupVal < 0
                    || i = gkSlot
                    || boxTarget.IsSome
                    || activeIndex % refineMod = refineGroupVal

                if due then
                    let tx = formTargets.[i].X
                    let ty = formTargets.[i].Y
                    let role = frame.SlotRoles.[i]

                    let refinedTarget =
                        if i = gkSlot then
                            sweeperTarget ctx world side gkSlot false ownCarrierSlot (float ballFx) (float ballFy)
                        elif boxTarget.IsSome then
                            boxTarget.Value
                        elif freeMovement && FieldEvaluator.roamsFreely role then
                            let anchor =
                                FieldEvaluator.freeAnchor
                                    posCfg.FreeBallPull
                                    (float posCfg.FreeBallStandoff)
                                    (float ballFx)
                                    (float ballFy)
                                    tx
                                    ty

                            FieldEvaluator.refineIntoSimdBatch
                                freeParams
                                posCache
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
                            FieldEvaluator.refineIntoSimdBatch
                                evalParams
                                posCache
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
                        if role = SlotRole.Striker && boxTarget.IsNone && strikerShoulder > refinedTarget.X then
                            refinedTarget.X + strikerShare * (strikerShoulder - refinedTarget.X)
                        else
                            refinedTarget.X

                    let wx0 = fx' * dir
                    let mutable wy = refinedTarget.Y

                    let wx =
                        if
                            hasCarrier
                            && i <> gkSlot
                            && i <> ownCarrierSlot
                            && boxTarget.IsNone
                            && (role = SlotRole.Striker
                                || role = SlotRole.Winger
                                || role = SlotRole.AttackingMid
                                || role = SlotRole.CenterMid)
                        then
                            let struct (rx, ry) =
                                SpatialControl.refineAttackTargetCached
                                    ctx
                                    side
                                    frame
                                    opponent.Frame
                                    posCache
                                    oppCache
                                    i
                                    carrierX
                                    carrierY
                                    wx0
                                    wy
                                    offsideWorld

                            wy <- ry
                            rx
                        else
                            wx0

                    shapeTargetsX.[i] <- float32 (MatchMath.clamp (-safeHalfLength) safeHalfLength wx)
                    shapeTargetsY.[i] <- float32 (MatchMath.clamp (-safeHalfWidth) safeHalfWidth wy)

    let private positionTeam
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (predX: float<meter>)
        (predY: float<meter>)
        (refineGroup: int voption)
        : unit =
        let team = MatchWorld.team world side
        let frame = team.Frame
        let dir = MatchMath.goalDirection side

        team.Emergent.DefenseLine <- float32 (DefenseLine.secondDeepest world side)

        // Work in the team's attacking frame (attack = +X).
        let ballFx = predX * dir
        let ballFy = predY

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
            positionTeamCore ctx world side team dir ballFx ballFy defending ownCarrierSlot refineGroup

    /// Single per-thread scratch container for outlet sorting so Counterpress performs one TLS read instead of three.
    [<Sealed; AllowNullLiteral>]
    type private OutletScratchState() =
        member val Order: int[] = Array.zeroCreate 24 with get, set
        member val DistanceSq: float[] = Array.zeroCreate 24 with get, set
        member val Depth: float[] = Array.zeroCreate 24 with get, set

        member this.Ensure(count: int) =
            if this.Order.Length < count then
                this.Order <- Array.zeroCreate count
                this.DistanceSq <- Array.zeroCreate count
                this.Depth <- Array.zeroCreate count

    [<AbstractClass; Sealed>]
    type private OutletScratch =
        [<System.ThreadStatic; DefaultValue>]
        static val mutable private state: OutletScratchState

        static member Current(count: int) =
            let mutable s = OutletScratch.state

            if isNull s then
                s <- OutletScratchState()
                OutletScratch.state <- s

            s.Ensure count
            s

    let private sameOpponent (previous: PlayerId voption) (next: PlayerId voption) =
        match previous, next with
        | ValueNone, ValueNone -> true
        | ValueSome a, ValueSome b -> a = b
        | _ -> false

    let inline private assignTask
        (ctx: MatchContext)
        (team: TeamWorld)
        (slot: int)
        (role: DefensiveRole)
        (target: Vec2)
        (opponentId: PlayerId voption)
        =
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
        let tasks = team.Defense.Tasks

        match tasks[slot] with
        | ValueSome previous when
            previous.Role = role
            && previous.Target.X = targetX
            && previous.Target.Y = targetY
            && sameOpponent previous.Opponent opponentId
            ->
            ()
        | _ ->
            tasks[slot] <-
                ValueSome
                    { Role = role
                      Target = Vec2.create targetX targetY
                      Opponent = opponentId }

        team.Frame.DefensiveRoles[slot] <- role

    let private protectDepthSlot
        (ctx: MatchContext)
        (team: TeamWorld)
        (opponent: TeamWorld)
        (oppActive: int[])
        (side: ClubSide)
        (dir: float)
        (ball: Spatial)
        (rest1: int)
        (slot: int)
        =
        if slot >= 0 then
            let cfg = ctx.Config.DefensiveTransition
            let oppFrame = opponent.Frame
            let oppPosX = oppFrame.PosX
            let oppPosY = oppFrame.PosY
            let oppRoles = oppFrame.SlotRoles
            let ballY = float ball.Y
            let isFirst = slot = rest1
            let mutable runner = -1
            let mutable deepest = float ball.X * dir

            for i = 0 to oppActive.Length - 1 do
                let candidate = oppActive[i]

                if oppRoles[candidate] <> SlotRole.Goalkeeper then
                    let cy = float oppPosY[candidate]

                    let sameCorridor = if isFirst then cy <= ballY else cy >= ballY

                    if sameCorridor then
                        let x = float oppPosX[candidate] * dir

                        if x < deepest then
                            runner <- candidate
                            deepest <- x

            let ownSide = if team.Frame.PosY[slot] < 0.0f then -1.0 else 1.0

            let y =
                if runner >= 0 then
                    (ballY + float oppPosY[runner]) / 2.0
                else
                    ballY + ownSide * float cfg.DepthSafety

            let opponentId =
                if runner >= 0 then
                    ValueSome opponent.RosterIds[runner]
                else
                    ValueNone

            let x =
                min (float team.Shape.TargetsX[slot] * dir) (deepest - float cfg.DepthSafety - float cfg.CoverDepth)

            let halfWidth =
                min
                    (float cfg.CentralHalfWidth)
                    (float Pitch.GoalHalfWidth
                     + abs (x * dir - float (MatchMath.ownGoalX side)) * cfg.DepthConeSlope)

            assignTask
                ctx
                team
                slot
                DefensiveRole.ProtectDepth
                (Vec2.create (x * dir * 1.0<meter>) (MatchMath.clamp -halfWidth halfWidth y * 1.0<meter>))
                opponentId

    let private assignRetreatContain
        (ctx: MatchContext)
        (world: World)
        (team: TeamWorld)
        (frame: TeamFrame)
        (active: int[])
        (side: ClubSide)
        (dir: float)
        (ball: Spatial)
        (primary: int)
        (cover: int)
        (rest1: int)
        (rest2: int)
        (nearGoal: bool)
        =
        let cfg = ctx.Config.DefensiveTransition
        let previousTasks = team.Defense.Tasks
        let mutable previous = -1

        for i = 0 to active.Length - 1 do
            let slot = active[i]

            if previous < 0 then
                match previousTasks[slot] with
                | ValueSome task when
                    task.Role = DefensiveRole.Contain
                    || task.Role = DefensiveRole.Engage
                    || task.Role = DefensiveRole.FirstDefender
                    ->
                    previous <- slot
                | _ -> ()

        let target = TransitionGeometry.containPoint ctx world side
        let bx = float ball.X
        let by = float ball.Y
        let towardGoalX = float (MatchMath.ownGoalX side) - bx
        let towardGoalY = -by

        let towardGoal =
            max 1e-6 (sqrt (towardGoalX * towardGoalX + towardGoalY * towardGoalY))

        let invTowardGoal = 1.0 / towardGoal
        let beatenMargin = -float cfg.BeatenMargin
        let posX = frame.PosX
        let posY = frame.PosY
        let roles = frame.SlotRoles

        let inline goalSide slot =
            ((float posX[slot] - bx) * towardGoalX + (float posY[slot] - by) * towardGoalY)
            * invTowardGoal
            >= beatenMargin

        let struct (contain, arrival) =
            TransitionGeometry.chooseSlotFor
                1.0
                ctx
                frame
                target
                (fun slot ->
                    slot = rest1
                    || slot = rest2
                    || slot = primary
                    || slot = cover
                    || not (goalSide slot))
                previous
                cfg.HandoffAdvantage

        let inOwnHalf = bx * dir <= 0.0

        if contain >= 0 && (nearGoal || (inOwnHalf && arrival <= cfg.LocalArrivalWindow)) then
            let supportRadiusSq = float cfg.EngageSupportRadius * float cfg.EngageSupportRadius
            let mutable support = 0

            for i = 0 to active.Length - 1 do
                let slot = active[i]

                if slot <> contain && roles[slot] <> SlotRole.Goalkeeper && goalSide slot then
                    let dx = float posX[slot] - bx
                    let dy = float posY[slot] - by

                    if
                        dx * towardGoalX + dy * towardGoalY >= 0.0
                        && dx * dx + dy * dy <= supportRadiusSq
                    then
                        support <- support + 1

            if support >= cfg.EngageSupportCount then
                assignTask
                    ctx
                    team
                    contain
                    DefensiveRole.Engage
                    (TransitionGeometry.pressPoint ctx world side)
                    ValueNone
            else
                assignTask ctx team contain DefensiveRole.Contain target ValueNone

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
        let active = MatchWorld.activeSlots frame
        let oppActive = MatchWorld.activeSlots opponent.Frame
        let roles = frame.SlotRoles
        Array.fill frame.DefensiveRoles 0 frame.SlotCount DefensiveRole.Unassigned
        Array.fill frame.RoleBias 0 frame.SlotCount 1.0f

        let occupancy = frame.Occupancy

        for slot in 0 .. frame.SlotCount - 1 do
            if
                roles.[slot] = SlotRole.Goalkeeper
                || not (MatchWorld.isActiveSlot occupancy.[slot])
            then
                previousTasks[slot] <- ValueNone

        protectDepthSlot ctx team opponent oppActive side dir ball rest1 rest1
        protectDepthSlot ctx team opponent oppActive side dir ball rest1 rest2

        let inline available slot =
            roles[slot] <> SlotRole.Goalkeeper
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
                assignTask
                    ctx
                    team
                    primary
                    DefensiveRole.FirstDefender
                    (TransitionGeometry.pressPoint ctx world side)
                    ValueNone

                frame.RoleBias[primary] <- float32 (1.0 + ctx.Config.Team.RoleBiasStrength)

            if cover >= 0 then
                assignTask ctx team cover DefensiveRole.Cover (TransitionGeometry.coverPoint ctx world side) ValueNone

            let mutable screens = 0
            let scratch = OutletScratch.Current opponent.Frame.SlotCount
            let order = scratch.Order
            let distancesSq = scratch.DistanceSq
            let depths = scratch.Depth
            let oppPosX = opponent.Frame.PosX
            let oppPosY = opponent.Frame.PosY
            let oppRoles = opponent.Frame.SlotRoles
            let bx = float ball.X
            let by = float ball.Y

            for index in 0 .. oppActive.Length - 1 do
                let slot = oppActive[index]
                let dx = bx - float oppPosX[slot]
                let dy = by - float oppPosY[slot]
                let dSq = dx * dx + dy * dy
                distancesSq[slot] <- dSq
                let depth = float oppPosX[slot] * dir
                depths[slot] <- depth

                let mutable position = index

                while position > 0
                      && (let other = order[position - 1]

                          dSq < distancesSq[other]
                          || (dSq = distancesSq[other]
                              && (depth < depths[other] || (depth = depths[other] && slot < other)))) do
                    order[position] <- order[position - 1]
                    position <- position - 1

                order[position] <- slot

            let hasCarrier, carrierId =
                match world.State.Ball.Control with
                | BallControl.Controlled(_, pid)
                | BallControl.Receiving(_, pid, _) -> true, pid
                | _ -> false, PlayerId -1

            let maxPassDist = float ctx.Config.Actions.MaxPassExecutionDistance
            let maxPassDistSq = maxPassDist * maxPassDist
            let screenFrac = cfg.ScreenFraction
            let approachShift = dir * float cfg.ApproachOffset

            for index in 0 .. oppActive.Length - 1 do
                if screens < screensWanted then
                    let outlet = order[index]
                    let distSq = distancesSq[outlet]

                    if
                        oppRoles[outlet] <> SlotRole.Goalkeeper
                        && not (hasCarrier && opponent.RosterIds[outlet] = carrierId)
                        && distSq <= maxPassDistSq
                    then
                        let ox, oy = float oppPosX[outlet], float oppPosY[outlet]

                        let target =
                            Vec2.create
                                ((bx + (ox - bx) * screenFrac - approachShift) * 1.0<meter>)
                                ((by + (oy - by) * screenFrac) * 1.0<meter>)

                        let outletId = opponent.RosterIds[outlet]
                        let mutable previous = -1
                        let mutable scan = 0

                        while previous < 0 && scan < active.Length do
                            let slot = active[scan]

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
                                (fun slot -> not (available slot) || frame.DefensiveRoles[slot] = DefensiveRole.Screen)
                                previous
                                cfg.HandoffAdvantage

                        if chosen >= 0 && time <= window then
                            assignTask ctx team chosen DefensiveRole.Screen target (ValueSome outletId)
                            screens <- screens + 1
        else
            let nearGoal =
                MatchMath.dist ball.X ball.Y (MatchMath.ownGoalX side) 0.0<meter> < float cfg.EngageGoalDistance

            assignRetreatContain ctx world team frame active side dir ball primary cover rest1 rest2 nearGoal

        // Everyone else takes his place in the zonal shape.
        let defRoles = frame.DefensiveRoles
        let posX = frame.PosX
        let shapeX = team.Shape.TargetsX
        let shapeY = team.Shape.TargetsY
        let marks = team.Shape.Marks
        let ballDirX = float ball.X * dir
        let aheadLimit = ballDirX + float cfg.BeatenMargin
        let retreatCap = ballDirX - float cfg.RetreatBallGap

        for i = 0 to active.Length - 1 do
            let slot = active[i]

            if roles[slot] <> SlotRole.Goalkeeper && defRoles[slot] = DefensiveRole.Unassigned then
                let ty = float shapeY[slot] * 1.0<meter>
                let mark = marks[slot]

                if mark >= 0 then
                    assignTask
                        ctx
                        team
                        slot
                        DefensiveRole.Marker
                        (Vec2.create (float shapeX[slot] * 1.0<meter>) ty)
                        (ValueSome opponent.RosterIds[mark])
                elif float posX[slot] * dir > aheadLimit then
                    let x = min (float shapeX[slot] * dir) retreatCap

                    assignTask
                        ctx
                        team
                        slot
                        DefensiveRole.RecoverShape
                        (Vec2.create (x * dir * 1.0<meter>) ty)
                        ValueNone
                else
                    previousTasks[slot] <- ValueNone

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

        let inline eligible slot =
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

        // The order replaces the two reasons to wait, never the one that protects the goal.
        let ordered =
            OppositionOrders.carrierUnder FootballEngine.Domain.OppositionOrder.PressHard ctx world side
            >= 0

        // How eagerly and how high to press are orders for the rest of the pitch. A ball that has reached a side's own
        // ground is gone out to by any side, the man on it covered: told to sit back, it only watched there too.
        let mustEngage =
            ordered
            || MatchMath.dist ball.X ball.Y (MatchMath.ownGoalX side) 0.0<meter> < float cfg.EngageGoalDistance

        if not mustEngage && float team.Tactics.PressIntensity < cfg.MinimumPressIntensity then
            reason <- OrganizedTacticalRestraint
        elif not mustEngage && float ball.X * dir <= pressGate then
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

    let private stepSide (ctx: MatchContext) (world: World) (side: ClubSide) : unit =
        let tick = world.State.Tick
        let cfg = ctx.Config
        let team = MatchWorld.team world side

        // A team that did not position on the previous update (kick-off, a dead ball) refines everyone.
        let cadence = int cfg.DefensiveTransition.ReevaluateTicks
        let groups = cfg.Positioning.RefineGroups

        let refineGroup =
            if
                groups <= 1
                || team.LastRoleAssignmentTick < 0<subtick>
                || int (tick - team.LastRoleAssignmentTick) > cadence
            then
                ValueNone
            else
                ValueSome((int tick / max 1 cadence) % groups)

        positionTeam ctx world side world.Cognition.PredBallX world.Cognition.PredBallY refineGroup

        match team.Defense.Episode with
        | Some episode when episode.EndedAt.IsNone ->
            let struct (rest1, rest2) = TransitionGeometry.restDefendersV world side

            assignDefensiveTasks
                ctx
                world
                side
                episode.Mode
                (Option.defaultValue -1 episode.Primary)
                (Option.defaultValue -1 episode.Cover)
                rest1
                rest2
        | _ ->
            match world.State.Flow, MatchWorld.sideInPossession ctx world with
            | MatchFlow.Live, ValueSome owner when owner <> side -> assignOrganizedDefense ctx world side
            | _ -> assignRoles ctx world side

        team.LastRoleAssignmentTick <- tick

    let step: SystemStep =
        fun ctx rng world _ ->
            let cfg = ctx.Ctx.Config

            let interceptParams = InterceptTable.parameters cfg.Intercept cfg.Movement cfg.Ball
            InterceptTable.computeBothInto interceptParams world

            // Both teams share the exact same BallStep after computeBothInto, so roll ballInertiaPoint once.
            let ballStep = max 1 world.Home.Intercept.BallStep

            let pred =
                InterceptTable.ballInertiaPoint interceptParams world.State.Ball.Position ballStep

            let cognition = world.Cognition
            cognition.PredBallX <- pred.X
            cognition.PredBallY <- pred.Y

            // World-space SIMD snapshots are only read by refineAttackTargetCached (Controlled) and sweeperTarget (near goal).
            let needSpatialSnapshot =
                match world.State.Ball.Control with
                | BallControl.Controlled _ -> true
                | _ ->
                    abs (float pred.X)
                    >= float Pitch.HalfLength - float cfg.Intelligence.SweeperMaxRange - 1.0

            SpatialControl.refreshTeamSnapshotAndPositions 1.0 needSpatialSnapshot world.Home
            SpatialControl.refreshTeamSnapshotAndPositions -1.0 needSpatialSnapshot world.Away

            match cognition.Lanes with
            | ValueSome lanes ->
                // Cache the away-side lane callback once per (MatchContext, World) so parallel lanes allocate nothing per tick.
                let awayWork =
                    if
                        obj.ReferenceEquals(cognition.PositionAwayCtx, ctx.Ctx)
                        && obj.ReferenceEquals(cognition.PositionAwayWorld, world)
                    then
                        match cognition.PositionAwayWork with
                        | ValueSome w -> w
                        | ValueNone ->
                            let w = fun () -> stepSide ctx.Ctx world ClubSide.Away
                            cognition.PositionAwayWork <- ValueSome w
                            w
                    else
                        let w = fun () -> stepSide ctx.Ctx world ClubSide.Away
                        cognition.PositionAwayCtx <- ctx.Ctx
                        cognition.PositionAwayWorld <- world
                        cognition.PositionAwayWork <- ValueSome w
                        w

                lanes.Start awayWork

                try
                    stepSide ctx.Ctx world ClubSide.Home
                finally
                    lanes.Join()
            | ValueNone ->
                stepSide ctx.Ctx world ClubSide.Home
                stepSide ctx.Ctx world ClubSide.Away

            rng
