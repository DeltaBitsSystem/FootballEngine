namespace FootballEngine.Core.Match

/// The error of a clearance met out of a flight, shared by the header and the first-time boot.
module ClearanceAim =
    let private turnFrom (vx: float) (vy: float) (ax: float) (ay: float) =
        let cross, dot = vx * ay - vy * ax, vx * ax + vy * ay
        abs (atan2 cross dot)

    /// Where a hurried defender puts the ball he meets by his own goal line: up the pitch at the target given, or
    /// behind for a corner when that turns the ball less. Only from wide of the posts, and away from them.
    let orBehind
        (actions: ActionsConfig)
        (side: ClubSide)
        (meetX: float)
        (meetY: float)
        (targetX: float)
        (targetY: float)
        (incomingVx: float)
        (incomingVy: float)
        : struct (float * float) =
        let dir = MatchMath.goalDirection side
        let toLine = (meetX - float (MatchMath.ownGoalX side)) * dir
        let wide = abs meetY - float Pitch.GoalHalfWidth

        if
            toLine > float actions.ClearBehindDistance
            || wide < float actions.BackPassPostMargin
        then
            struct (targetX, targetY)
        else
            let run = toLine + float actions.ClearBehindOvershoot
            let outward = if meetY < 0.0 then -1.0 else 1.0
            let behindX, behindY = meetX - dir * run, meetY + outward * run

            if
                turnFrom incomingVx incomingVy (behindX - meetX) (behindY - meetY) < turnFrom
                    incomingVx
                    incomingVy
                    (targetX - meetX)
                    (targetY - meetY)
            then
                struct (behindX, behindY)
            else
                struct (targetX, targetY)

    /// The aim from the meeting point to the target turned by a normal error whose spread grows with the angle between
    /// the ball's incoming path and the aim: redirecting a ball costs accuracy in proportion to how far it is turned.
    let skew
        (meetX: float)
        (meetY: float)
        (targetX: float)
        (targetY: float)
        (incomingVx: float)
        (incomingVy: float)
        (spread: float)
        (turnError: float)
        (rng: Rng)
        =
        let ax, ay = targetX - meetX, targetY - meetY
        let incoming = atan2 incomingVy incomingVx
        let outgoing = atan2 ay ax
        let signed = atan2 (sin (outgoing - incoming)) (cos (outgoing - incoming))
        let turn = abs signed
        let sigma = spread * (1.0 + turnError * turn)
        let struct (error, next) = Rng.normal 0.0 sigma rng
        // Mistimed at worst, the ball skims on along the line it came in on or goes straight back up it. An error free to
        // turn it further sent defenders' headers behind them into their own net from 30 m.
        let turned = MatchMath.clamp -spread (System.Math.PI + spread) (turn + error)
        let shift = (if signed < 0.0 then -1.0 else 1.0) * (turned - turn)
        let c, s = cos shift, sin shift
        meetX + ax * c - ay * s, meetY + ax * s + ay * c, next
