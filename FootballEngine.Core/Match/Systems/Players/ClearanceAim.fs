namespace FootballEngine.Core.Match

/// The error of a clearance met out of a flight, shared by the header and the first-time boot.
module ClearanceAim =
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
