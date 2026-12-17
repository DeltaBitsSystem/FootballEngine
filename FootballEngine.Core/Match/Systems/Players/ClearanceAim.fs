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
        let turn = abs (atan2 (sin (outgoing - incoming)) (cos (outgoing - incoming)))
        let sigma = spread * (1.0 + turnError * turn)
        let struct (error, next) = Rng.normal 0.0 sigma rng
        let c, s = cos error, sin error
        meetX + ax * c - ay * s, meetY + ax * s + ay * c, next
