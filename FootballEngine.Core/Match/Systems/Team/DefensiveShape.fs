namespace FootballEngine.Core.Match

open FootballEngine.Domain

/// Where a side without the ball stands and whom each man marks, under the manager's marking choice.
///
/// Zonal: each outfielder owns the zone around his formation anchor; the most pressing opponent inside it is his, and
/// a man who walks into the next zone is handed over. Man-to-man: each outfielder takes the free opponent nearest him
/// when the side loses the ball and follows him anywhere, tighter, until the ball is won back; the shape bends to the
/// opponents' movement, and the deepest `ManToManSpareMen` mark nobody and sweep behind the duels. Mixed: zonal,
/// except that a man within `MixedManRange` of goal is held on to and marked tight, so nobody is handed over in the box. A marker stands goal-side of his man, turned toward the ball so he also sits
/// in the passing lane; a zone with nobody in it is held at the anchor, which keeps the block's shape.
///
/// Positions are in the team's attacking frame (attack +X, own goal at -HalfLength), as in `positionTeam`. Pure and
/// deterministic: the assignment is a greedy closest-pair match with ties broken by slot.
module DefensiveShape =

    /// Single per-thread scratch container so assign/assignInto performs one TLS read instead of six.
    [<Sealed; AllowNullLiteral>]
    type private ScratchState() =
        member val Marked: int[] = Array.zeroCreate 24 with get, set
        member val AttSlots: int[] = Array.zeroCreate 24 with get, set
        member val AttGoalSq: float[] = Array.zeroCreate 24 with get, set
        member val DefSlots: int[] = Array.zeroCreate 24 with get, set
        member val DefOriginX: float[] = Array.zeroCreate 24 with get, set
        member val DefOriginY: float[] = Array.zeroCreate 24 with get, set

        member this.Ensure(own: int, opponents: int) =
            if this.Marked.Length < own then
                this.Marked <- Array.zeroCreate own

            if this.AttSlots.Length < opponents then
                this.AttSlots <- Array.zeroCreate opponents
                this.AttGoalSq <- Array.zeroCreate opponents

            if this.DefSlots.Length < own then
                this.DefSlots <- Array.zeroCreate own
                this.DefOriginX <- Array.zeroCreate own
                this.DefOriginY <- Array.zeroCreate own

    [<AbstractClass; Sealed>]
    type private Scratch =
        [<System.ThreadStatic; DefaultValue>]
        static val mutable private state: ScratchState

        static member Current(own: int, opponents: int) =
            let mutable s = Scratch.state

            if isNull s then
                s <- ScratchState()
                Scratch.state <- s

            s.Ensure(own, opponents)
            s

    /// Moves the formation's outfield targets into the block a side defends in. The formation keeps each man's place
    /// relative to his team-mates; the back line stands at the manager's line height, `lineHeight` metres from goal,
    /// drops to stay `LineBallGap` behind the ball, and never comes closer to goal than `OwnGoalStandoff`. The depth
    /// from the back line to the forwards is squeezed to `BlockLength`, so the lines stay close enough to deny the
    /// space between them. Within `CompactionRange` of goal the block also closes toward the line from the ball to the
    /// goal centre, by up to `LaneCompaction` of each man's distance from it, so bodies stand where a shot would go.
    let blockInto
        (cfg: PositioningConfig)
        (frame: TeamFrame)
        (active: int[])
        (lineHeight: float)
        (ballX: float)
        (ballY: float)
        (targets: PositionPoint[])
        : unit =
        let ownGoal = -float Pitch.HalfLength
        let roles = frame.SlotRoles
        let mutable back = System.Double.MaxValue
        let mutable front = System.Double.MinValue

        for i = 0 to active.Length - 1 do
            let slot = active.[i]

            if roles.[slot] <> SlotRole.Goalkeeper then
                let tx = targets.[slot].X

                if tx < back then
                    back <- tx

                if tx > front then
                    front <- tx

        if back <= front then
            let line =
                max (ownGoal + float cfg.OwnGoalStandoff) (min (ownGoal + lineHeight) (ballX - float cfg.LineBallGap))

            let span = front - back

            let squeeze =
                if span > float cfg.BlockLength then
                    float cfg.BlockLength / span
                else
                    1.0

            let ballGoal = sqrt ((ballX - ownGoal) * (ballX - ownGoal) + ballY * ballY)
            let range = float cfg.CompactionRange

            let compaction =
                if range > 0.0 then
                    cfg.LaneCompaction * MatchMath.clamp01 ((range - ballGoal) / range)
                else
                    0.0

            let invBallGoalX = 1.0 / max 1e-6 (ballX - ownGoal)

            for i = 0 to active.Length - 1 do
                let slot = active.[i]

                if roles.[slot] <> SlotRole.Goalkeeper then
                    let target = targets.[slot]
                    let x = line + (target.X - back) * squeeze
                    // The lane's y at this depth, held at the ball's y for a man level with or beyond the ball.
                    let along = MatchMath.clamp01 ((x - ownGoal) * invBallGoalX)
                    let laneY = ballY * along
                    targets.[slot] <- FPoint.ofXY x (target.Y + (laneY - target.Y) * compaction)

    /// Back-line chain shift (bascula): when a fullback is drawn far ahead of the back line pressing or caught upfield,
    /// the remaining back-line defenders shift laterally across toward the vacated flank so the near centre-back covers
    /// the wide channel and the opposite fullback tucks in toward the back post.
    let private applyBackLineChainShiftCore
        (threshold: float)
        (fraction: float)
        (frame: TeamFrame)
        (active: int[])
        (dir: float)
        (targets: PositionPoint[])
        : unit =
        let mutable backLineX = System.Double.MaxValue
        let roles = frame.SlotRoles

        for i = 0 to active.Length - 1 do
            let slot = active.[i]
            let r = roles.[slot]

            if r = SlotRole.Defender || r = SlotRole.FullBack then
                let tx = targets.[slot].X

                if tx < backLineX then
                    backLineX <- tx

        if backLineX < System.Double.MaxValue then
            let mutable vacatedSlot = -1
            let mutable vacatedY = 0.0
            let posX = frame.PosX
            let posY = frame.PosY

            for i = 0 to active.Length - 1 do
                let slot = active.[i]

                if vacatedSlot < 0 && roles.[slot] = SlotRole.FullBack then
                    let actualX = float posX.[slot] * dir

                    if actualX - backLineX > threshold then
                        vacatedSlot <- slot
                        vacatedY <- float posY.[slot] * dir

            if vacatedSlot >= 0 then
                let halfW = float Pitch.HalfWidth - 2.0

                for i = 0 to active.Length - 1 do
                    let slot = active.[i]
                    let r = roles.[slot]

                    if slot <> vacatedSlot && (r = SlotRole.Defender || r = SlotRole.FullBack) then
                        let t = targets.[slot]
                        let shiftedY = MatchMath.clamp -halfW halfW (t.Y + (vacatedY - t.Y) * fraction)
                        targets.[slot] <- FPoint.ofXY t.X shiftedY

    let applyBackLineChainShift
        (iCfg: IntelligenceConfig)
        (frame: TeamFrame)
        (active: int[])
        (dir: float)
        (targets: PositionPoint[])
        : unit =
        let fraction = iCfg.BackLineShiftFraction

        if fraction > 0.0 then
            applyBackLineChainShiftCore (float iCfg.BackLineShiftThreshold) fraction frame active dir targets

    /// Defenders whose task is the ball itself mark nobody, so the opponent they would have taken stays free for a
    /// team-mate instead of being claimed by a man who is not there.
    let private marks (frame: TeamFrame) slot =
        frame.SlotRoles[slot] <> SlotRole.Goalkeeper
        && (match frame.DefensiveRoles[slot] with
            | DefensiveRole.FirstDefender
            | DefensiveRole.Contain
            | DefensiveRole.Engage
            | DefensiveRole.Cover -> false
            | _ -> true)

    let private goalDistanceOf (point: PositionPoint) =
        let goalX = -float Pitch.HalfLength
        sqrt ((point.X - goalX) * (point.X - goalX) + point.Y * point.Y)

    let private within (range: float<meter>) (point: PositionPoint) =
        let gx = point.X + float Pitch.HalfLength
        gx * gx + point.Y * point.Y <= float range * float range

    /// Whether a marker stays with this man instead of handing him over, and marks him at man-marking distance.
    let holdsMan (cfg: PositioningConfig) (marking: Marking) (opponent: PositionPoint) =
        match marking with
        | Marking.ManToMan -> within cfg.ManToManRange opponent
        | Marking.Mixed -> within cfg.MixedManRange opponent
        | Marking.Zonal -> false

    /// More than the square of any distance on the pitch, so taking it off a key puts that key first.
    [<Literal>]
    let private OrderedFirst = 1e6

    /// Writes each defender's marked opponent slot (or -1) directly into `targetMarks` without an intermediate copy.
    /// An attacker in `tight` is under an order: he is marked first, wherever he is and whatever the scheme, and his
    /// marker keeps him.
    /// Pre-sorts eligible attackers once by goal distance and tracks free defenders with a bitmask (O(N^2) vs O(N^3)).
    let assignInto
        (cfg: PositioningConfig)
        (marking: Marking)
        (tight: uint64)
        (frame: TeamFrame)
        (anchors: PositionPoint[])
        (positions: PositionPoint[])
        (previous: int[])
        (defenders: int[])
        (opponentFrame: TeamFrame)
        (opponents: PositionPoint[])
        (attackers: int[])
        (carrier: int)
        (ballX: float)
        (ballY: float)
        (targetMarks: int[])
        : unit =
        let scratch = Scratch.Current(frame.SlotCount, opponentFrame.SlotCount)
        let attSlots = scratch.AttSlots
        let attGoalSq = scratch.AttGoalSq
        let defSlots = scratch.DefSlots
        let defOriginX = scratch.DefOriginX
        let defOriginY = scratch.DefOriginY
        let roles = frame.SlotRoles
        let defRoles = frame.DefensiveRoles

        let inline canMark slot =
            roles.[slot] <> SlotRole.Goalkeeper
            && (match defRoles.[slot] with
                | DefensiveRole.FirstDefender
                | DefensiveRole.Contain
                | DefensiveRole.Engage
                | DefensiveRole.Cover -> false
                | _ -> true)

        // Snapshot sticky previous marks before overwriting targetMarks (which may alias `previous`).
        let mutable stickyDefMask = 0UL
        let mutable takenOppMask = 0UL
        let mutable spareDefMask = 0UL
        let manToMan = marking = Marking.ManToMan
        let ownGoalX = -float Pitch.HalfLength
        let oppRoles = opponentFrame.SlotRoles

        let inline ordered attacker = (tight >>> attacker) &&& 1UL = 1UL

        if marking = Marking.Zonal && tight = 0UL then
            // Zonal marking never holds sticky marks or designates ManToMan spare men.
            System.Array.Fill(targetMarks, -1)
        else
            let mutable attackerMask = 0UL

            for i = 0 to attackers.Length - 1 do
                attackerMask <- attackerMask ||| (1UL <<< attackers[i])

            if manToMan then
                for _ in 1 .. cfg.ManToManSpareMen do
                    let mutable deepest = -1

                    for di = 0 to defenders.Length - 1 do
                        let defender = defenders[di]

                        if
                            (spareDefMask &&& (1UL <<< defender)) = 0UL
                            && canMark defender
                            && (deepest < 0
                                || anchors[defender].X < anchors[deepest].X
                                || (anchors[defender].X = anchors[deepest].X && defender < deepest))
                        then
                            deepest <- defender

                    if deepest >= 0 then
                        spareDefMask <- spareDefMask ||| (1UL <<< deepest)

            // Resolve sticky holdsMan assignments from `previous` into a temporary mask before clearing targetMarks.
            // Because `previous` and `targetMarks` may be the same array (`team.Shape.Marks`), we keep sticky slots in place
            // and clear non-sticky slots cleanly.
            let oppSlotCount = opponentFrame.SlotCount

            for di = 0 to defenders.Length - 1 do
                let defender = defenders[di]

                let attacker =
                    if defender < previous.Length then
                        previous[defender]
                    else
                        -1

                if
                    attacker >= 0
                    && attacker < oppSlotCount
                    && (spareDefMask &&& (1UL <<< defender)) = 0UL
                    && canMark defender
                    && attacker <> carrier
                    && oppRoles[attacker] <> SlotRole.Goalkeeper
                    && ((attackerMask >>> attacker) &&& 1UL) <> 0UL
                    && (takenOppMask &&& (1UL <<< attacker)) = 0UL
                    && (ordered attacker || holdsMan cfg marking opponents[attacker])
                then
                    stickyDefMask <- stickyDefMask ||| (1UL <<< defender)
                    takenOppMask <- takenOppMask ||| (1UL <<< attacker)
                    targetMarks[defender] <- attacker

            for i = 0 to targetMarks.Length - 1 do
                if i >= 64 || (stickyDefMask &&& (1UL <<< i)) = 0UL then
                    targetMarks[i] <- -1

        // Collect eligible remaining attackers once and insertion-sort by (goalSq, slot).
        let ballGoal = goalDistanceOf (FPoint.ofXY ballX ballY)
        let maxGoalDist = ballGoal + float cfg.MarkBehindBall
        let maxGoalDistSq = maxGoalDist * maxGoalDist
        let manRangeSq = float cfg.ManToManRange * float cfg.ManToManRange
        let mutable attCount = 0

        for ai = 0 to attackers.Length - 1 do
            let candidate = attackers[ai]

            if
                (takenOppMask &&& (1UL <<< candidate)) = 0UL
                && candidate <> carrier
                && oppRoles[candidate] <> SlotRole.Goalkeeper
            then
                let pt = opponents[candidate]
                let gx = pt.X - ownGoalX
                let fromGoal = gx * gx + pt.Y * pt.Y
                // An ordered man goes ahead of any other, and among several the nearest to goal still comes first.
                let d2 =
                    if ordered candidate then
                        fromGoal - OrderedFirst
                    else
                        fromGoal

                if d2 <= maxGoalDistSq || (manToMan && d2 <= manRangeSq) then
                    let mutable pos = attCount

                    while pos > 0
                          && (d2 < attGoalSq[pos - 1]
                              || (d2 = attGoalSq[pos - 1] && candidate < attSlots[pos - 1])) do
                        attSlots[pos] <- attSlots[pos - 1]
                        attGoalSq[pos] <- attGoalSq[pos - 1]
                        pos <- pos - 1

                    attSlots[pos] <- candidate
                    attGoalSq[pos] <- d2
                    attCount <- attCount + 1

        if attCount > 0 then
            // Collect free eligible defenders once into contiguous arrays tracked by a bitmask.
            let mutable defCount = 0

            for di = 0 to defenders.Length - 1 do
                let defender = defenders[di]

                if
                    (stickyDefMask &&& (1UL <<< defender)) = 0UL
                    && (spareDefMask &&& (1UL <<< defender)) = 0UL
                    && canMark defender
                then
                    let origin = if manToMan then positions[defender] else anchors[defender]
                    defSlots[defCount] <- defender
                    defOriginX[defCount] <- origin.X
                    defOriginY[defCount] <- origin.Y
                    defCount <- defCount + 1

            let mutable freeDefMask =
                if defCount >= 64 then
                    System.UInt64.MaxValue
                else
                    (1UL <<< defCount) - 1UL

            let radiusSq =
                if manToMan then
                    System.Double.MaxValue
                else
                    let r = float cfg.MarkZoneRadius
                    r * r

            let mutable k = 0

            while k < attCount && freeDefMask <> 0UL do
                let attacker = attSlots[k]
                let ox = opponents[attacker].X
                let oy = opponents[attacker].Y

                let mutable bestSq =
                    if ordered attacker then
                        System.Double.MaxValue
                    else
                        radiusSq

                let mutable bestIdx = -1
                let mutable bestDefSlot = -1
                let mutable m = freeDefMask

                while m <> 0UL do
                    let j = System.Numerics.BitOperations.TrailingZeroCount m
                    m <- m &&& (m - 1UL)
                    let dx = defOriginX[j] - ox
                    let dy = defOriginY[j] - oy
                    let d2 = dx * dx + dy * dy
                    let dSlot = defSlots[j]

                    if d2 < bestSq || (d2 = bestSq && bestDefSlot >= 0 && dSlot < bestDefSlot) then
                        bestSq <- d2
                        bestIdx <- j
                        bestDefSlot <- dSlot

                if bestIdx >= 0 then
                    targetMarks[bestDefSlot] <- attacker
                    freeDefMask <- freeDefMask &&& ~~~(1UL <<< bestIdx)

                k <- k + 1

    /// The opponent slot each defender marks, or -1, indexed by slot. Returns a per-thread scratch buffer.
    let assign
        (cfg: PositioningConfig)
        (marking: Marking)
        (tight: uint64)
        (frame: TeamFrame)
        (anchors: PositionPoint[])
        (positions: PositionPoint[])
        (previous: int[])
        (defenders: int[])
        (opponentFrame: TeamFrame)
        (opponents: PositionPoint[])
        (attackers: int[])
        (carrier: int)
        (ballX: float)
        (ballY: float)
        : int[] =
        let scratch = Scratch.Current(frame.SlotCount, opponentFrame.SlotCount)
        let marked = scratch.Marked

        assignInto
            cfg
            marking
            tight
            frame
            anchors
            positions
            previous
            defenders
            opponentFrame
            opponents
            attackers
            carrier
            ballX
            ballY
            marked

        marked

    /// The spot a marker takes: goal-side of the opponent, turned toward the ball by `MarkBallSide`, and further off
    /// him the further he is from the ball, since a man far from play can only receive a long pass the marker has
    /// time to read. A man held on to is marked at the tighter man-marking distance.
    let markPoint
        (cfg: PositioningConfig)
        (tight: bool)
        (opponent: PositionPoint)
        (ballX: float)
        (ballY: float)
        : PositionPoint =
        let gx = -float Pitch.HalfLength - opponent.X
        let gy = -opponent.Y
        let goalDistance = max 1e-6 (sqrt (gx * gx + gy * gy))
        let gDirX = gx / goalDistance
        let gDirY = gy / goalDistance
        let bx = ballX - opponent.X
        let by = ballY - opponent.Y
        let ballDistance = sqrt (bx * bx + by * by)

        let towardBallX, towardBallY =
            if ballDistance < 1e-6 then
                gDirX, gDirY
            else
                bx / ballDistance, by / ballDistance

        let share = cfg.MarkBallSide
        let ux = (1.0 - share) * gDirX + share * towardBallX
        let uy = (1.0 - share) * gDirY + share * towardBallY
        let length = max 1e-6 (sqrt (ux * ux + uy * uy))

        let gap =
            if tight then
                float cfg.ManMarkDistance + cfg.ManMarkSlackPerMeter * ballDistance
            else
                float cfg.MarkDistance + cfg.MarkSlackPerMeter * ballDistance

        FPoint.ofXY (opponent.X + gap * ux / length) (opponent.Y + gap * uy / length)
