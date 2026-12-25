namespace FootballEngine.Core.Match

/// The part of the boot that meets a kicked ball and what it does to the strike. The surface is chosen when the
/// kick is requested, so the viewer can prepare the matching swing; the strike is shaped at contact, from the
/// kicker's technique, pressure and balance at that instant, by swinging at the ball.
module StrikeTechnique =

    let private surfaceConfig (cfg: StrikeTechniqueConfig) surface =
        match surface with
        | StrikeSurface.Inside -> cfg.Inside
        | StrikeSurface.Instep -> cfg.Instep
        | StrikeSurface.Outside -> cfg.Outside

    /// Positive for the right boot, whose inside faces left and curls the ball right to left (counter-clockwise
    /// seen from above, positive side spin).
    let footSign foot =
        match foot with
        | ContactFoot.Right -> 1.0
        | ContactFoot.Left -> -1.0

    let choose (cfg: StrikeTechniqueConfig) (impulse: BallImpulse) (foot: ContactFoot) (facing: float) =
        let vx, vy = float impulse.LinearVelocity.X, float impulse.LinearVelocity.Y
        let forward = cos facing * vx + sin facing * vy
        let leftward = -sin facing * vx + cos facing * vy
        // Measured toward the kicking foot's outer side: right of the body for the right boot.
        let outward = -footSign foot * atan2 leftward forward
        let vz = float impulse.LinearVelocity.Z
        let speed = sqrt (vx * vx + vy * vy + vz * vz)

        // A hard strike is driven with the laces whichever way it goes; a slow curled one is bent with the inside of the
        // boot, which is what gives it its side spin, and a slow one far across the body is flicked with the outside.
        if speed >= float cfg.InstepSpeed then
            StrikeSurface.Instep
        elif abs (float impulse.AngularVelocity.Side) > 1e-6 then
            StrikeSurface.Inside
        elif outward > cfg.OutsideAngle then
            StrikeSurface.Outside
        else
            StrikeSurface.Inside

    /// Technique that governs a strike kind, in [0, 1].
    let technique (profile: PlayerProfile) kind =
        match kind with
        | StrikeKind.Cross -> float profile.Crossing / 100.0
        | StrikeKind.Shot -> float profile.Finishing / 100.0
        | StrikeKind.Header -> float profile.Heading / 100.0
        | _ -> float profile.Passing / 100.0

    /// Direction error (radians, one sigma) of a strike from this surface.
    let spread (cfg: StrikeTechniqueConfig) surface technique opponents composure offBalance =
        let s = surfaceConfig cfg surface

        let pressure =
            float opponents
            * cfg.PressureSpreadPerOpponent
            * (1.0 - cfg.ComposureShield * composure)

        s.Spread
        * (1.0 - cfg.TechniqueShare * MatchMath.clamp01 technique)
        * (1.0 + pressure)
        * (if offBalance then cfg.OffBalanceSpread else 1.0)

    /// How far behind the body a strike goes: 0 while the hips do not get in the way, 1 straight behind.
    let turned (cfg: StrikeTechniqueConfig) (facing: float) (direction: float) =
        let angle = abs (atan2 (sin (direction - facing)) (cos (direction - facing)))
        MatchMath.clamp01 ((angle - cfg.TurnFree) / (System.Math.PI - cfg.TurnFree))

    let offBalance (frame: TeamFrame) slot =
        let state = frame.ContactState[slot]

        state.Status <> BodyContactStatus.BodyStable
        || state.Support = BodySupport.NoBodySupport

    /// Side spin the surface puts on a strike, in the sense of the foot and the surface; zero for the laces.
    let surfaceSpin (cfg: StrikeTechniqueConfig) foot surface speed =
        let sense = if surface = StrikeSurface.Outside then -1.0 else 1.0
        sense * footSign foot * (surfaceConfig cfg surface).SideSpinPerSpeed * speed

    let private worldVector (spin: Spin) : Swing.Vector =
        Swing.vector (float spin.X) (float spin.Y) (float spin.Z)

    /// The ball a strike sends away, found by swinging at it. The decision's velocity and spin are what the swing is
    /// solved for; the kicker's technique, the pressure on him and his balance then move the contact point and the
    /// speed of the foot, and the collision decides what leaves. A shot, a header and a set-piece strike carry the
    /// aim error of their own model in the impulse; every other strike takes it from the surface. Returns the
    /// impulse the ball leaves with, the contact point on the ball and the advanced stream.
    let strike
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        (foot: ContactFoot)
        (surface: StrikeSurface)
        (impulse: BallImpulse)
        (rng: Rng)
        : struct (BallImpulse * Vec3 * Rng) =
        let cfg = ctx.Config
        let ball = world.State.Ball
        let frame = (MatchWorld.team world side).Frame
        let profile = MatchWorld.profileOf ctx side slot
        let unbalanced = offBalance frame slot
        let header = impulse.StrikeKind = StrikeKind.Header

        let swingSurface =
            if header then
                Swing.Surface.Head
            else
                Swing.ofStrike surface

        let skill = technique profile impulse.StrikeKind

        let ownsAim =
            match impulse.StrikeKind with
            | StrikeKind.Shot
            | StrikeKind.Header
            | StrikeKind.Restart _ -> true
            | _ -> false

        let sigma, vertical =
            if ownsAim then
                impulse.AimSigma, impulse.AimVertical
            else
                let opponents =
                    MatchWorld.opponentsNear
                        world
                        side
                        (MatchWorld.posX frame slot)
                        (MatchWorld.posY frame slot)
                        (float cfg.StrikeTechnique.PressureRadius)

                spread cfg.StrikeTechnique surface skill opponents (float profile.Composure / 100.0) unbalanced,
                cfg.Swing.VerticalRatio

        let vx, vy = float impulse.LinearVelocity.X, float impulse.LinearVelocity.Y
        let planar = sqrt (vx * vx + vy * vy)

        // A header carries its own turn error, and the taker of a dead ball sets himself before he strikes it.
        let behind =
            match impulse.StrikeKind with
            | StrikeKind.Header
            | StrikeKind.Restart _ -> 0.0
            | _ -> turned cfg.StrikeTechnique (float frame.BodyFacing[slot]) (atan2 vy vx)

        let onTurf = float ball.Position.Z < 0.01

        // A boot cannot spin a ball as fast as a ball rolls; the turf does that under a ball struck flat along it. A
        // ground ball that was asked to leave rolling is struck through its centre and leaves rolling at its pace.
        let rolls =
            onTurf
            && abs (float impulse.LinearVelocity.Z) < 0.5
            && impulse.AngularVelocity.Top > 0.0<radianPerSecond>
            && planar > 1e-6

        let wanted =
            if rolls then
                { impulse.AngularVelocity with
                    Top = 0.0<radianPerSecond> }
            elif ownsAim || header then
                impulse.AngularVelocity
            else
                { impulse.AngularVelocity with
                    Side =
                        impulse.AngularVelocity.Side
                        + surfaceSpin cfg.StrikeTechnique foot surface planar * 1.0<radianPerSecond> }

        let incoming: Swing.Incoming =
            { BallVelocity = Swing.vector (float ball.Position.Vx) (float ball.Position.Vy) (float ball.Position.Vz)
              BallSpin = worldVector ball.Spin }

        let solved =
            Swing.solve
                cfg.Swing
                cfg.Ball
                swingSurface
                incoming
                (Swing.vector vx vy (float impulse.LinearVelocity.Z))
                (worldVector (BallPhysics.worldSpin impulse.LinearVelocity wanted))

        let speedSigma =
            cfg.Swing.SpeedErrorTechnique * (1.0 - skill)
            + (if unbalanced then cfg.Swing.SpeedErrorOffBalance else 0.0)

        let fastest =
            Swing.maxSpeed cfg.Swing swingSurface (float profile.Strength) (skill * 100.0) unbalanced
            * (1.0 - cfg.StrikeTechnique.TurnSpeedCost * behind)

        let sigma = sigma * (1.0 + cfg.StrikeTechnique.TurnSpread * behind)

        let radius = float cfg.Ball.Radius

        let struct (swing, rng) =
            Swing.execute
                cfg.Ball
                solved
                (radius * sigma / Swing.directionGain cfg.Swing cfg.Ball swingSurface)
                vertical
                speedSigma
                fastest
                rng

        let result =
            Swing.contact cfg.Swing cfg.Ball swingSurface swing.Foot swing.Contact incoming

        let velocityZ =
            if onTurf && result.Velocity.Z < 0.0 then
                0.0
            else
                result.Velocity.Z

        let outPlanar =
            max 1e-10 (sqrt (result.Velocity.X * result.Velocity.X + result.Velocity.Y * result.Velocity.Y))

        let fx, fy = result.Velocity.X / outPlanar, result.Velocity.Y / outPlanar

        let top =
            if rolls then
                float impulse.AngularVelocity.Top * outPlanar / planar
            else
                -fy * result.Spin.X + fx * result.Spin.Y

        let leaves =
            { impulse with
                LinearVelocity =
                    { X = result.Velocity.X * 1.0<meterPerSecond>
                      Y = result.Velocity.Y * 1.0<meterPerSecond>
                      Z = velocityZ * 1.0<meterPerSecond> }
                AngularVelocity =
                    { Top = top * 1.0<radianPerSecond>
                      Side = result.Spin.Z * 1.0<radianPerSecond>
                      Roll = (fx * result.Spin.X + fy * result.Spin.Y) * 1.0<radianPerSecond> } }

        let point: Vec3 =
            { X = ball.Position.X + swing.Contact.X * 1.0<meter>
              Y = ball.Position.Y + swing.Contact.Y * 1.0<meter>
              Z = ball.Position.Z + cfg.Ball.Radius + swing.Contact.Z * 1.0<meter> }

        struct (leaves, point, rng)
