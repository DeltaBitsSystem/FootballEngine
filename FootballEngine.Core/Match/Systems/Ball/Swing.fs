namespace FootballEngine.Core.Match

/// A strike as a collision between a moving part of the body and the ball. The decision asks for a ball velocity and
/// spin; `solve` finds the contact point on the ball and the speed and direction of the effector that produce it,
/// and `contact` is the forward model that turns any swing back into the ball that leaves. Technique, pressure and
/// balance perturb the swing in `execute`, so a miss is a contact that went off-centre or slow.
module Swing =

    /// A vector in the world frame: metres, metres per second or radians per second.
    [<Struct>]
    type Vector = { X: float; Y: float; Z: float }

    /// The part of the body that meets the ball.
    [<Struct; RequireQualifiedAccess>]
    type Surface =
        | Instep
        | Inside
        | Outside
        | Head

    /// The ball just before contact: its velocity and its spin.
    [<Struct>]
    type Incoming =
        { BallVelocity: Vector
          BallSpin: Vector }

    /// The ball just after contact.
    [<Struct>]
    type Outgoing = { Velocity: Vector; Spin: Vector }

    /// One swing: the effector's velocity and the contact point relative to the ball's centre.
    [<Struct>]
    type Strike = { Foot: Vector; Contact: Vector }

    let zero: Vector = { X = 0.0; Y = 0.0; Z = 0.0 }

    let vector x y z : Vector = { X = x; Y = y; Z = z }

    let private add (a: Vector) (b: Vector) : Vector =
        { X = a.X + b.X
          Y = a.Y + b.Y
          Z = a.Z + b.Z }

    let private sub (a: Vector) (b: Vector) : Vector =
        { X = a.X - b.X
          Y = a.Y - b.Y
          Z = a.Z - b.Z }

    let private scale (a: Vector) k : Vector =
        { X = a.X * k
          Y = a.Y * k
          Z = a.Z * k }

    let private dot (a: Vector) (b: Vector) = a.X * b.X + a.Y * b.Y + a.Z * b.Z

    let private cross (a: Vector) (b: Vector) : Vector =
        { X = a.Y * b.Z - a.Z * b.Y
          Y = a.Z * b.X - a.X * b.Z
          Z = a.X * b.Y - a.Y * b.X }

    let length (a: Vector) = sqrt (dot a a)

    let ofStrike surface =
        match surface with
        | StrikeSurface.Instep -> Surface.Instep
        | StrikeSurface.Inside -> Surface.Inside
        | StrikeSurface.Outside -> Surface.Outside

    let surfaceOf (cfg: SwingConfig) surface =
        match surface with
        | Surface.Instep -> cfg.Instep
        | Surface.Inside -> cfg.Inside
        | Surface.Outside -> cfg.Outside
        | Surface.Head -> cfg.Head

    /// Fastest the effector of this surface moves for this player: the surface's speed scaled by Strength and
    /// technique (both 0 to 100) and cut when he is off balance.
    let maxSpeed (cfg: SwingConfig) surface strength technique offBalance =
        let factor =
            cfg.SpeedBase
            + cfg.SpeedPerStrength * (strength - 50.0)
            + cfg.SpeedPerTechnique * (technique - 50.0)

        float (surfaceOf cfg surface).MaxSpeed
        * max 0.0 factor
        * (if offBalance then cfg.OffBalanceSpeed else 1.0)

    /// The ball that leaves a collision with the effector moving at `foot`, touching the ball `contact` away from its
    /// centre. The normal impulse comes from the effective mass and the restitution of the surface; friction acts
    /// along the sliding direction up to the Coulomb limit or the grip that would stop the sliding. A swing that
    /// does not close on the ball leaves it as it was.
    let contact
        (cfg: SwingConfig)
        (ball: BallConfig)
        surface
        (foot: Vector)
        (contactPoint: Vector)
        (incoming: Incoming)
        : Outgoing =
        let s = surfaceOf cfg surface
        let effector = float s.EffectiveMass
        let mass = ball.Mass
        let radius = float ball.Radius
        let inertiaRatio = ball.InertiaRatio
        let reach = max 1e-9 (length contactPoint)
        let normal = scale contactPoint (-1.0 / reach)

        let surfaceVelocity =
            add incoming.BallVelocity (cross incoming.BallSpin contactPoint)

        let relative = sub foot surfaceVelocity
        let closing = dot relative normal

        if closing <= 0.0 then
            { Velocity = incoming.BallVelocity
              Spin = incoming.BallSpin }
        else
            let normalImpulse =
                (1.0 + s.Restitution) * (effector * mass / (effector + mass)) * closing

            let sliding = sub relative (scale normal closing)
            let slide = length sliding
            let grip = mass * inertiaRatio / (1.0 + inertiaRatio) * slide

            let tangentImpulse =
                if slide < 1e-9 then
                    0.0
                else
                    min (cfg.Friction * normalImpulse) grip / slide

            let impulse = add (scale normal normalImpulse) (scale sliding tangentImpulse)
            let inertia = inertiaRatio * mass * radius * radius

            { Velocity = add incoming.BallVelocity (scale impulse (1.0 / mass))
              Spin = add incoming.BallSpin (scale (cross contactPoint impulse) (1.0 / inertia)) }

    /// How much of a contact offset reaches the ball's direction. A normal impulse along a normal turned by `d / radius`
    /// turns the ball by as much, but the foot's path sticks to the surface and drags the ball back toward it by the
    /// grip a ball of this inertia allows, so only this share of the turn remains.
    let directionGain (cfg: SwingConfig) (ball: BallConfig) surface =
        let s = surfaceOf cfg surface
        let effector = float s.EffectiveMass
        let normal = (1.0 + s.Restitution) * effector / (effector + ball.Mass)
        let grip = ball.InertiaRatio / (1.0 + ball.InertiaRatio)
        1.0 - grip / normal

    /// The swing that sends the ball away with `wantedVelocity` and `wantedSpin`. The contact point is where the
    /// off-centre impulse that changes the ball's spin by the wanted amount meets the ball, kept within
    /// `MaxOffset` of the centre line because a boot cannot grip further out. The effector starts along the contact
    /// normal at the speed the normal impulse needs, then sixteen fixed corrections close what friction and the
    /// offset leave open.
    let solve
        (cfg: SwingConfig)
        (ball: BallConfig)
        surface
        (incoming: Incoming)
        (wantedVelocity: Vector)
        (wantedSpin: Vector)
        : Strike =
        let radius = float ball.Radius
        let change = sub wantedVelocity incoming.BallVelocity
        let changeSquared = dot change change

        if changeSquared < 1e-10 then
            { Foot = zero
              Contact = vector (-radius) 0.0 0.0 }
        else
            let spinChange = sub wantedSpin incoming.BallSpin
            let inertia = ball.InertiaRatio * radius * radius
            let offset = scale (cross change spinChange) (inertia / changeSquared)
            let offsetLength = length offset
            let limit = cfg.MaxOffset * radius

            let offset =
                if offsetLength > limit then
                    scale offset (limit / offsetLength)
                else
                    offset

            let depth = sqrt (max 0.0 (radius * radius - dot offset offset))
            let contactPoint = sub offset (scale change (depth / sqrt changeSquared))
            let normal = scale contactPoint (-1.0 / max 1e-9 (length contactPoint))
            let s = surfaceOf cfg surface
            let effector = float s.EffectiveMass
            let gain = (effector + ball.Mass) / ((1.0 + s.Restitution) * effector)

            let surfaceVelocity =
                add incoming.BallVelocity (cross incoming.BallSpin contactPoint)

            let closing = max 0.0 (dot change normal) * gain + dot surfaceVelocity normal
            let mutable foot = scale normal closing

            for _ in 1..16 do
                let result = contact cfg ball surface foot contactPoint incoming
                foot <- add foot (scale (sub wantedVelocity result.Velocity) gain)

            { Foot = foot; Contact = contactPoint }

    /// The swing as the player executes it. The contact point is moved over the ball's surface by a normal offset of
    /// `sigma` metres across the line of the strike and `vertical` times that along it, so a lateral miss of `d`
    /// turns the ball by about `d / radius`. The effector's speed is off by a relative `speedSigma` and cannot
    /// exceed `fastest`: a ball the player cannot produce comes out slower. Draws three normals in a fixed order.
    let execute
        (ball: BallConfig)
        (strike: Strike)
        sigma
        vertical
        speedSigma
        fastest
        (rng: Rng)
        : struct (Strike * Rng) =
        let radius = float ball.Radius
        let reach = max 1e-9 (length strike.Contact)
        let normal = scale strike.Contact (-1.0 / reach)
        let flat = sqrt (normal.X * normal.X + normal.Y * normal.Y)

        let across =
            if flat < 1e-6 then
                vector 0.0 1.0 0.0
            else
                vector (-normal.Y / flat) (normal.X / flat) 0.0

        let along = cross normal across
        let struct (lateral, rng1) = Rng.normal 0.0 sigma rng
        let struct (up, rng2) = Rng.normal 0.0 (sigma * vertical) rng1
        let struct (error, rng3) = Rng.normal 0.0 speedSigma rng2
        let moved = add strike.Contact (add (scale across lateral) (scale along up))
        let contactPoint = scale moved (radius / max 1e-9 (length moved))
        let speed = length strike.Foot * max 0.0 (1.0 + error)
        let capped = min speed fastest

        let foot =
            if speed < 1e-9 then
                strike.Foot
            else
                scale strike.Foot (capped / length strike.Foot)

        struct ({ Foot = foot; Contact = contactPoint }, rng3)
