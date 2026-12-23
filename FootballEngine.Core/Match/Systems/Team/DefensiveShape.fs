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

    /// Thread-static because the away half of a tick positions on the lane thread.
    [<AbstractClass; Sealed>]
    type private Scratch =
        [<System.ThreadStatic; DefaultValue>]
        static val mutable private takenBy: int[]

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private marked: int[]

        static member Ensure(own: int, opponents: int) =
            if isNull Scratch.takenBy || Scratch.takenBy.Length < opponents then
                Scratch.takenBy <- Array.zeroCreate opponents

            if isNull Scratch.marked || Scratch.marked.Length < own then
                Scratch.marked <- Array.zeroCreate own

        static member TakenBy = Scratch.takenBy
        static member Marked = Scratch.marked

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
        let mutable back = System.Double.MaxValue
        let mutable front = System.Double.MinValue

        for slot in active do
            if frame.SlotRoles[slot] <> SlotRole.Goalkeeper then
                back <- min back targets[slot].X
                front <- max front targets[slot].X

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

            for slot in active do
                if frame.SlotRoles[slot] <> SlotRole.Goalkeeper then
                    let target = targets[slot]
                    let x = line + (target.X - back) * squeeze
                    // The lane's y at this depth, held at the ball's y for a man level with or beyond the ball.
                    let along = MatchMath.clamp01 ((x - ownGoal) / max 1e-6 (ballX - ownGoal))
                    let laneY = ballY * along
                    targets[slot] <- FPoint.ofXY x (target.Y + (laneY - target.Y) * compaction)

    /// Back-line chain shift (bascula): when a fullback is drawn far ahead of the back line pressing or caught upfield,
    /// the remaining back-line defenders shift laterally across toward the vacated flank so the near centre-back covers
    /// the wide channel and the opposite fullback tucks in toward the back post.
    let applyBackLineChainShift
        (iCfg: IntelligenceConfig)
        (frame: TeamFrame)
        (active: int[])
        (dir: float)
        (targets: PositionPoint[])
        : unit =
        let threshold = float iCfg.BackLineShiftThreshold
        let fraction = iCfg.BackLineShiftFraction

        if fraction > 0.0 then
            let mutable backLineX = System.Double.MaxValue
            let mutable vacatedSlot = -1
            let mutable vacatedY = 0.0

            for slot in active do
                if
                    frame.SlotRoles.[slot] = SlotRole.Defender
                    || frame.SlotRoles.[slot] = SlotRole.FullBack
                then
                    let tx = targets.[slot].X

                    if tx < backLineX then
                        backLineX <- tx

            if backLineX < System.Double.MaxValue then
                for slot in active do
                    if frame.SlotRoles.[slot] = SlotRole.FullBack && vacatedSlot < 0 then
                        let actualX = float frame.PosX.[slot] * dir

                        if actualX - backLineX > threshold then
                            vacatedSlot <- slot
                            vacatedY <- float frame.PosY.[slot] * dir

                if vacatedSlot >= 0 then
                    let halfW = float Pitch.HalfWidth - 2.0

                    for slot in active do
                        if
                            slot <> vacatedSlot
                            && (frame.SlotRoles.[slot] = SlotRole.Defender
                                || frame.SlotRoles.[slot] = SlotRole.FullBack)
                        then
                            let t = targets.[slot]
                            let shiftedY = MatchMath.clamp -halfW halfW (t.Y + (vacatedY - t.Y) * fraction)
                            targets.[slot] <- FPoint.ofXY t.X shiftedY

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

    /// Whether a marker stays with this man instead of handing him over, and marks him at man-marking distance.
    let holdsMan (cfg: PositioningConfig) (marking: Marking) (opponent: PositionPoint) =
        match marking with
        | Marking.ManToMan -> goalDistanceOf opponent <= float cfg.ManToManRange
        | Marking.Mixed -> goalDistanceOf opponent <= float cfg.MixedManRange
        | Marking.Zonal -> false

    /// The opponent slot each defender marks, or -1, indexed by slot. `anchors`, `positions` and `opponents` are
    /// indexed by slot; `previous` is last update's marks. The carrier and the opponents' keeper are never marked: the
    /// first defender owns the carrier. Under zonal marking nor is a man well behind the ball: a pass back to him
    /// threatens nothing, and his marker is needed nearer goal; a man-marker follows his man there too, up to
    /// `ManToManRange` from his own goal. The array is a
    /// per-thread buffer, valid until the next call.
    let assign
        (cfg: PositioningConfig)
        (marking: Marking)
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
        Scratch.Ensure(frame.SlotCount, opponentFrame.SlotCount)
        let marked = Scratch.Marked
        System.Array.Fill(marked, -1)
        let takenBy = Scratch.TakenBy
        System.Array.Fill(takenBy, -1)
        let manToMan = marking = Marking.ManToMan

        // The spare men are the deepest markers by zone: they hold their place behind the duels and take whoever
        // beats his man. Marked -2 so the matching below skips them; reset to -1 before returning.
        if manToMan then
            for _ in 1 .. cfg.ManToManSpareMen do
                let mutable deepest = -1

                for defender in defenders do
                    if
                        marked[defender] = -1
                        && marks frame defender
                        && (deepest < 0
                            || anchors[defender].X < anchors[deepest].X
                            || (anchors[defender].X = anchors[deepest].X && defender < deepest))
                    then
                        deepest <- defender

                if deepest >= 0 then
                    marked[deepest] <- -2
        // A man-marker is not bound to a zone: whoever is nearest him when the ball is lost is his, however far.
        let radius =
            if manToMan then
                System.Double.MaxValue
            else
                float cfg.MarkZoneRadius

        let ballGoal = goalDistanceOf (FPoint.ofXY ballX ballY)
        let behind = float cfg.MarkBehindBall
        let maxGoalDist = ballGoal + behind
        let maxGoalDistSq = maxGoalDist * maxGoalDist
        let manRangeSq = float cfg.ManToManRange * float cfg.ManToManRange
        let ownGoalX = -float Pitch.HalfLength

        let mutable attackerMask = 0UL

        for i = 0 to attackers.Length - 1 do
            attackerMask <- attackerMask ||| (1UL <<< attackers[i])

        let inline markable attacker =
            attacker <> carrier
            && opponentFrame.SlotRoles[attacker] <> SlotRole.Goalkeeper
            && ((attackerMask >>> attacker) &&& 1UL) <> 0UL

        // A man held on to keeps his marker from the last update; only zonal marking re-deals every man each time.
        for defender in defenders do
            let attacker =
                if defender < previous.Length then
                    previous[defender]
                else
                    -1

            if
                attacker >= 0
                && attacker < opponentFrame.SlotCount
                && marked[defender] = -1
                && marks frame defender
                && markable attacker
                && takenBy[attacker] = -1
                && holdsMan cfg marking opponents[attacker]
            then
                marked[defender] <- attacker
                takenBy[attacker] <- defender

        // The most dangerous man is marked first, by the free defender whose zone is nearest him: matching the
        // closest pairs first let a defender take a harmless man beside his zone and leave the striker in front of
        // goal to nobody.
        let radiusSq = if manToMan then System.Double.MaxValue else radius * radius

        let mutable searching = true

        while searching do
            let mutable attacker = -1
            let mutable attackerGoalSq = System.Double.MaxValue

            for ai = 0 to attackers.Length - 1 do
                let candidate = attackers[ai]

                if
                    takenBy[candidate] = -1
                    && candidate <> carrier
                    && opponentFrame.SlotRoles[candidate] <> SlotRole.Goalkeeper
                then
                    let pt = opponents[candidate]
                    let gx = pt.X - ownGoalX
                    let d2 = gx * gx + pt.Y * pt.Y

                    if
                        (d2 <= maxGoalDistSq || (manToMan && d2 <= manRangeSq))
                        && (d2 < attackerGoalSq || (d2 = attackerGoalSq && candidate < attacker))
                    then
                        attacker <- candidate
                        attackerGoalSq <- d2

            if attacker < 0 then
                searching <- false
            else
                let opponent = opponents[attacker]
                let mutable bestSq = radiusSq
                let mutable bestDefender = -1

                for di = 0 to defenders.Length - 1 do
                    let defender = defenders[di]

                    if marked[defender] = -1 && marks frame defender then
                        // A man-marker is matched from where he stands; a zonal defender from his zone.
                        let origin = if manToMan then positions[defender] else anchors[defender]
                        let dx = origin.X - opponent.X
                        let dy = origin.Y - opponent.Y
                        let d2 = dx * dx + dy * dy

                        if d2 < bestSq || (d2 = bestSq && bestDefender >= 0 && defender < bestDefender) then
                            bestSq <- d2
                            bestDefender <- defender

                if bestDefender >= 0 then
                    marked[bestDefender] <- attacker

                // A man nobody can reach is passed over (-2), not retried: the zones are full or too far.
                takenBy[attacker] <- if bestDefender >= 0 then bestDefender else -2

        for defender in defenders do
            if marked[defender] = -2 then
                marked[defender] <- -1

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
        let bx = ballX - opponent.X
        let by = ballY - opponent.Y
        let ballDistance = sqrt (bx * bx + by * by)

        let towardBallX, towardBallY =
            if ballDistance < 1e-6 then
                gx / goalDistance, gy / goalDistance
            else
                bx / ballDistance, by / ballDistance

        let share = cfg.MarkBallSide
        let ux = (1.0 - share) * gx / goalDistance + share * towardBallX
        let uy = (1.0 - share) * gy / goalDistance + share * towardBallY
        let length = max 1e-6 (sqrt (ux * ux + uy * uy))

        let gap =
            if tight then
                float cfg.ManMarkDistance + cfg.ManMarkSlackPerMeter * ballDistance
            else
                float cfg.MarkDistance + cfg.MarkSlackPerMeter * ballDistance

        FPoint.ofXY (opponent.X + gap * ux / length) (opponent.Y + gap * uy / length)
