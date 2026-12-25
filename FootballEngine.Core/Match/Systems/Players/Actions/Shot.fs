namespace FootballEngine.Core.Match

/// Shot execution: strike the ball and leave behind everything a goal may be
/// judged on — a VAR offside snapshot for close-range attempts (the ones that
/// get disputed) and a memory record so goal-less runs cool shooting (R6).
/// The Shot event is emitted by BallOutcome at resolution, one per attempt,
/// so the viewer sees the shot when it resolves.
module Shot =

    /// Sign of the vertical spin that bends a shot from `y` toward `aimY`. Vertical spin curls the ball to the
    /// left of its travel, so the same bend needs the opposite spin when the attack runs the other way.
    let curlSense (side: ClubSide) (y: float) (aimY: float) : float =
        float (sign (aimY - y)) * MatchMath.goalDirection side

    let launch (ctx: SystemContext) (rng: Rng) (world: World) (buffer: EventBuffer) (side: ClubSide) (slot: int) : Rng =
        let tick = world.State.Tick
        let cfg = ctx.Ctx.Config
        let p = MatchWorld.profileOf ctx.Ctx side slot
        let frame = (MatchWorld.team world side).Frame
        let pid = p.Id

        let x = MatchWorld.posX frame slot
        let y = MatchWorld.posY frame slot

        let xg = PlayerDecision.xGValue ctx.Ctx world side slot
        // Bodies in the lane block the ball, not the strike: only pressure on the shooter widens his error.
        let pressure =
            MatchMath.clamp01 (float (MatchWorld.opponentsNear world side x y 6.0) / 4.0)

        let openness = 1.0 - cfg.Actions.ShotPressureError * pressure

        let radius = float cfg.Ball.Radius
        let goalLineX = float (MatchMath.goalX side)
        let goalDistanceX = abs (goalLineX - float x)

        let finishing =
            DecisionValue.shotSkill cfg.Actions p (sqrt (goalDistanceX * goalDistanceX + float y * float y))
            / 100.0

        // The finisher picks the corner with more room beside the keeper; where he lands is aim plus execution
        // error, so on-target rate, woodwork and misses all come from the same strike rather than a dice roll.
        let keeperY =
            let opponent = MatchWorld.team world (MatchWorld.oppOf side)

            match opponent.GoalkeeperSlot with
            | Some gk when MatchWorld.isActive opponent.Frame gk -> float (MatchWorld.posY opponent.Frame gk)
            | _ -> 0.0

        let corner = if keeperY > 0.0 then -1.0 else 1.0

        let innerEdge =
            float Pitch.GoalHalfWidth
            - radius
            - float cfg.Actions.ShotPostMargin * (1.0 - finishing)

        // Close in the keeper has no time to move, so any placement beats him and the finisher takes the safe one
        // with the side of the foot; from range a ball inside his dive is saved, so the finisher strikes for the
        // corner with the instep and accepts the wider miss.
        let sideFoot =
            let near = float cfg.Actions.ShotSideFootDistance
            let far = float cfg.Actions.ShotInstepDistance
            let distance = sqrt (goalDistanceX * goalDistanceX + float y * float y)
            MatchMath.clamp01 ((far - distance) / (far - near))

        let placementFloor =
            cfg.Actions.ShotRangePlacementFloor
            + (cfg.Actions.ShotPlacementFloor - cfg.Actions.ShotRangePlacementFloor)
              * sideFoot

        let struct (placement, rng1) = Rng.uniform placementFloor 1.0 rng
        let struct (height, rng2) = Rng.uniform 0.0 1.0 rng1
        // Underside heights that keep the whole ball inside the frame.
        let frameTop = float Pitch.GoalHeight - 2.0 * radius - 0.05
        let intendedY = corner * placement * innerEdge
        // Low finishes are the percentage choice, so intended height is skewed toward the ground.
        let intendedZ = height * height * frameTop

        // Most strikes are clean and stray a few degrees; a mis-hit (skewed off the outside, scuffed, struck under
        // the ball) goes wider, slower and higher, so a bad miss is visibly a bad contact.
        let a = cfg.Actions

        let misHitChance =
            MatchMath.clamp01 (
                a.ShotMisHitBase
                + a.ShotMisHitSkill * (1.0 - finishing)
                + a.ShotMisHitPressure * pressure
            )

        let struct (contact, rng2) = Rng.double rng2
        let misHit = contact < misHitChance

        let error =
            (a.ShotErrorBase + a.ShotErrorSkill * (1.0 - finishing))
            * (2.0 - openness)
            * (if misHit then a.ShotMisHitSpread else 1.0)
            * (1.0
               + a.ShotRangeError * max 0.0 (goalDistanceX / float a.ShotSideFootDistance - 1.0))

        let reach = sqrt (goalDistanceX * goalDistanceX + (intendedY - float y) ** 2.0)
        let lift = if misHit then a.ShotMisHitLift * reach else 0.0
        let aimY = intendedY
        // A strike aimed below the ground is a skidding shot along the turf.
        let aimZ = max 0.0 (intendedZ + lift)

        // Tucking a finish inside the post is done with the side of the foot, so placement costs power: the keeper
        // gets more time on the shots aimed furthest from him. From range the side foot gives way to the instep,
        // which keeps the pace whatever the aim.
        let power =
            float cfg.Actions.ShotSpeedBase
            + float cfg.Actions.ShotSpeedStrength * float p.Strength / 100.0

        let speed =
            power
            * (1.0 - cfg.Actions.ShotPlacementSpeedCost * placement * sideFoot)
            * (if misHit then a.ShotMisHitPace else 1.0)

        // Placed finishes curl the ball back toward the aim point; the solver keeps the target, only the path bends.
        let struct (curl, rng') = Rng.uniform 0.0 1.0 rng2

        let curlSpin =
            float cfg.Actions.ShotCurlSpin * curl * float p.Finishing / 100.0
            * curlSense side (float y) aimY

        let angularVelocity =
            { Top = 0.0<radianPerSecond>
              Side = curlSpin * 1.0<radianPerSecond>
              Roll = 0.0<radianPerSecond> }

        let ballPosition = world.State.Ball.Position

        let launch =
            BallFlight.solve
                cfg.Ball
                (float (SimulationClock.dt ctx.Clock))
                { X = ballPosition.X
                  Y = ballPosition.Y
                  Z = ballPosition.Z }
                { X = goalLineX * 1.0<meter>
                  Y = aimY * 1.0<meter>
                  Z = aimZ * 1.0<meter> }
                (speed * 1.0<meterPerSecond>)
                angularVelocity

        let linearVelocity = launch.Velocity
        let goalY = aimY

        let target: Vec2 option =
            Some
                { X = MatchMath.goalX side
                  Y = goalY * 1.0<meter> }

        let impulse =
            BallPhysics.createImpulse
                pid
                { X = world.State.Ball.Position.X
                  Y = world.State.Ball.Position.Y
                  Z = world.State.Ball.Position.Z }
                linearVelocity
                angularVelocity
                target
                StrikeKind.Shot
                (SimTick.ofSubTicks tick)
                ExecutionContext.OpenPlay
            |> BallPhysics.withAim error a.ShotVerticalErrorRatio

        let arrival =
            tick
            + int (round (launch.Seconds * float ctx.Clock.SubTicksPerSecond)) * 1<subtick>
            + 4<subtick>

        BallFootContact.request
            ctx
            world
            buffer
            impulse
            (TrajectoryIntent.Struck(pid, speed * 1.0<meterPerSecond>, Vec2.create x y, xg))
            (Some arrival)

        rng'
