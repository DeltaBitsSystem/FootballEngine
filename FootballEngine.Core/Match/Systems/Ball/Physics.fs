namespace FootballEngine.Core.Match

open FootballEngine

/// The ball must behave believably with no agent acting on it: once struck,
/// only physics owns it. Gravity, air drag, ground friction, bounce, stop
/// cutoff, Magnus and spin decay are the whole model — no entity is consulted,
/// so the motion is fully deterministic and can be replayed.
module BallPhysics =

    let private strikeTag (kind: StrikeKind) : uint64 =
        match kind with
        | StrikeKind.Pass -> 1UL
        | StrikeKind.Cross -> 2UL
        | StrikeKind.Clearance -> 3UL
        | StrikeKind.Shot -> 4UL
        | StrikeKind.Header -> 13UL
        | StrikeKind.Restart SetPieceKind.KickOff -> 5UL
        | StrikeKind.Restart SetPieceKind.ThrowIn -> 6UL
        | StrikeKind.Restart SetPieceKind.Corner -> 7UL
        | StrikeKind.Restart SetPieceKind.GoalKick -> 8UL
        | StrikeKind.Restart SetPieceKind.FreeKick -> 9UL
        | StrikeKind.Restart SetPieceKind.Penalty -> 10UL
        | StrikeKind.Restart SetPieceKind.IndirectFreeKick -> 11UL
        | StrikeKind.Restart SetPieceKind.DroppedBall -> 12UL

    let private actionId (tick: SimTick) (actor: PlayerId) (kind: StrikeKind) : ActionId =
        let (PlayerId player) = actor
        let tickValue = uint64 (max 0 (int (SimTick.value tick)))
        let playerValue = uint64 (max 0 player)
        ActionId((tickValue <<< 32) ^^^ ((playerValue &&& 0xFFFFFFUL) <<< 8) ^^^ strikeTag kind)

    let private vec3OfSpatial (p: Spatial) : Vec3 = { X = p.X; Y = p.Y; Z = p.Z }

    let createImpulse
        (actor: PlayerId)
        (origin: Vec3)
        (linearVelocity: LinearVelocity)
        (angularVelocity: AngularVelocity)
        (intendedTarget: Vec2 option)
        (strikeKind: StrikeKind)
        (contactTick: SimTick)
        (executionContext: ExecutionContext)
        : BallImpulse =
        { ActionId = actionId contactTick actor strikeKind
          RestartId = None
          ActorId = actor
          Origin = origin
          LinearVelocity = linearVelocity
          AngularVelocity = angularVelocity
          IntendedTarget = intendedTarget
          StrikeKind = strikeKind
          ContactTick = contactTick
          ExecutionContext = executionContext
          AimSigma = 0.0
          AimVertical = 0.0 }

    /// A strike that carries the aim error of its own model: `sigma` radians on the line to the target and `vertical`
    /// times that above and below it.
    let withAim (sigma: float) (vertical: float) (impulse: BallImpulse) : BallImpulse =
        { impulse with
            AimSigma = sigma
            AimVertical = vertical }

    let withRestartId (restartId: RestartId) (impulse: BallImpulse) : BallImpulse =
        { impulse with
            RestartId = Some restartId }

    let worldSpin (velocity: LinearVelocity) (angular: AngularVelocity) : Spin =
        let horizontal =
            max 1e-10 (sqrt (float velocity.X ** 2.0 + float velocity.Y ** 2.0))

        let forwardX, forwardY =
            float velocity.X / horizontal, float velocity.Y / horizontal

        { X =
            (-forwardY * float angular.Top + forwardX * float angular.Roll)
            * 1.0<radianPerSecond>
          Y =
            (forwardX * float angular.Top + forwardY * float angular.Roll)
            * 1.0<radianPerSecond>
          Z = angular.Side }

    /// Every kick enters the ball state through this function. ArrivalGate is
    /// only a candidate-search hint; the contact system still observes the
    /// integrated path on every live tick.
    let applyImpulse
        (world: World)
        (impulse: BallImpulse)
        (trajectory: TrajectoryIntent)
        (arrivalGate: int<subtick> option)
        : unit =
        let origin = impulse.Origin
        let velocity = impulse.LinearVelocity

        world.Observation.Impulse(world.State.Tick, impulse)

        MatchWorld.updateBall world (fun b ->
            { b with
                Position =
                    { X = origin.X
                      Y = origin.Y
                      Z = origin.Z
                      Vx = velocity.X
                      Vy = velocity.Y
                      Vz = velocity.Z }
                Spin = worldSpin velocity impulse.AngularVelocity
                Control = BallControl.Airborne
                Trajectory = Some trajectory
                ShotStoppedBy = None
                LastTouch = Some impulse.ActorId
                LastStrike = Some impulse.StrikeKind
                StationarySince = None
                GKHoldSince = None
                ArrivalGate = arrivalGate
                PreviousPosition = ValueNone
                Impulse = Some impulse })

    /// The Laws count a goal only once the whole ball is over the line, so the test plane sits one radius behind it.
    let goalCrossing (radius: float<meter>) (previous: Spatial) (current: Spatial) : GoalCrossing option =
        let awayPlane = Pitch.awayGoalX + radius
        let homePlane = Pitch.homeGoalX - radius

        let crossingFor side goalX crossed =
            if crossed then
                let dx = float current.X - float previous.X

                if abs dx < 0.000001 then
                    None
                else
                    let fraction = MatchMath.clamp01 ((float goalX - float previous.X) / dx)

                    Some
                        { Side = side
                          Position =
                            { X = goalX
                              Y =
                                (float previous.Y + (float current.Y - float previous.Y) * fraction)
                                * 1.0<meter>
                              Z =
                                (float previous.Z + (float current.Z - float previous.Z) * fraction)
                                * 1.0<meter> }
                          Fraction = fraction }
            else
                None

        match
            crossingFor ClubSide.Home awayPlane (previous.X < awayPlane && current.X >= awayPlane),
            crossingFor ClubSide.Away homePlane (previous.X > homePlane && current.X <= homePlane)
        with
        | Some crossing, _ -> Some crossing
        | _, Some crossing -> Some crossing
        | _ -> None

    let withinGoalFrame (position: Vec3) : bool =
        abs (float position.Y) <= float Pitch.GoalHalfWidth
        && float position.Z >= 0.0
        && position.Z <= Pitch.GoalHeight

    let step: SystemStep =
        fun ctx rng world _ ->
            let ball = world.State.Ball

            // A held throw or dropped ball is in the hands: it does not fall from the release height until it is let go.
            if
                ball.GKHoldSince.IsSome
                || MatchWorld.holdsThrow ball
                || MatchWorld.holdsDrop world
            then
                rng
            else
                BallDynamics.integrateInPlace
                    ctx.Ctx.Config.Ball
                    (float (SimulationClock.dt ctx.Clock))
                    world.State.Tick
                    ball

                rng
