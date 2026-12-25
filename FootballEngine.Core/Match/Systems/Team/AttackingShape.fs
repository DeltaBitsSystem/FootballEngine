namespace FootballEngine.Core.Match

open FootballEngine.Domain

/// Where a side with the ball stands: the counterpart of the block `DefensiveShape` defends in.
///
/// Positions are in the team's attacking frame (attack +X, own goal at -HalfLength), as in `positionTeam`. Pure,
/// deterministic and allocation-free.
module AttackingShape =

    /// Moves the formation's outfield targets into the block a side attacks in. The formation keeps each man's place
    /// between the back line and the forwards; the back line follows the ball `AttackLineGap` behind it, from
    /// `AttackLineDeepest` out of its goal up to `AttackLinePush` beyond the manager's line, and the forwards stand up
    /// to `AttackBlockLength` ahead of it, never past `shoulder`, the last legal spot on the rival line.
    let blockInto
        (cfg: PositioningConfig)
        (frame: TeamFrame)
        (active: int[])
        (lineHeight: float)
        (shoulder: float)
        (ballX: float)
        (targets: PositionPoint[])
        : unit =
        let ownGoal = -float Pitch.HalfLength
        let mutable back = System.Double.MaxValue
        let mutable front = System.Double.MinValue

        for slot in active do
            if frame.SlotRoles[slot] <> SlotRole.Goalkeeper then
                back <- min back targets[slot].X
                front <- max front targets[slot].X

        if back < front then
            let deepest = ownGoal + float cfg.AttackLineDeepest

            let height =
                float cfg.OrdinaryLine
                + cfg.AttackLineShare * (lineHeight - float cfg.OrdinaryLine)

            let line =
                max deepest (min (ownGoal + height + float cfg.AttackLinePush) (ballX - float cfg.AttackLineGap))

            let depth =
                max 0.0 (min (float cfg.AttackBlockLength) (shoulder - line)) / (front - back)

            for slot in active do
                if frame.SlotRoles[slot] <> SlotRole.Goalkeeper then
                    let target = targets[slot]
                    targets[slot] <- FPoint.ofXY (line + (target.X - back) * depth) target.Y
