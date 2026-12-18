namespace FootballEngine.Core.Match

open FootballEngine

/// Delivery of a restart. Every aerial strike goes through BallFlight.solve with spin and error drawn from the
/// taker's own attributes, the same air model open play uses, so a restart differs by who takes it rather than by a
/// fixed point. Short restarts are ground passes, and a throw is released by the hands.
module SetPieceStrike =

    let private zeroSpin: AngularVelocity =
        { Top = 0.0<radianPerSecond>
          Side = 0.0<radianPerSecond>
          Roll = 0.0<radianPerSecond> }

    let private lerp (lo: float) (hi: float) (t: float) = lo + (hi - lo) * MatchMath.clamp01 t

    let private originOf (ball: BallState) : Vec3 =
        { X = ball.Position.X
          Y = ball.Position.Y
          Z = ball.Position.Z }

    let private keeperY (world: World) (side: ClubSide) : float =
        let opponent = MatchWorld.team world (MatchWorld.oppOf side)

        match opponent.GoalkeeperSlot with
        | Some gk when MatchWorld.isActive opponent.Frame gk -> float (MatchWorld.posY opponent.Frame gk)
        | _ -> 0.0

    /// The delivery leaves the taker on `velocity` and reaches contact through the impulse, which carries the
    /// restart's id so the controller can follow it to its contact.
    let private deliver
        (ctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        (plan: RestartPlan)
        (executor: PlayerId)
        (velocity: LinearVelocity)
        (angular: AngularVelocity)
        (target: Vec2 option)
        (trajectory: TrajectoryIntent)
        (seconds: float)
        : unit =
        let tick = world.State.Tick

        let impulse =
            BallPhysics.createImpulse
                executor
                (originOf world.State.Ball)
                velocity
                angular
                target
                (StrikeKind.Restart plan.Kind)
                (SimTick.ofSubTicks tick)
                (ExecutionContext.SetPiece plan.Kind)
            |> BallPhysics.withRestartId plan.Id

        let arrival =
            tick
            + int (round (seconds * float ctx.Clock.SubTicksPerSecond)) * 1<subtick>
            + 1<subtick>

        BallFootContact.request ctx world buffer impulse trajectory (Some arrival)

    /// Error of a strike: a normal of `sigmaPerMetre * distance` on each axis, drawn in a fixed order.
    let private errorOf (rng: Rng) (sigmaPerMetre: float) (distance: float) : float * float * Rng =
        let struct (ex, rng1) = Rng.normal 0.0 (sigmaPerMetre * distance) rng
        let struct (ey, rng2) = Rng.normal 0.0 (sigmaPerMetre * distance) rng1
        ex, ey, rng2

    let private distanceFrom (origin: Vec3) (x: float) (y: float) =
        MatchMath.dist origin.X origin.Y (x * 1.0<meter>) (y * 1.0<meter>) |> float

    /// Ground pass to a receiver, with the taker's passing error on its line.
    let private groundPass
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (plan: RestartPlan)
        (executor: PlayerId)
        (passing: float)
        (receiver: PlayerId)
        (target: Vec2)
        : Rng =
        let cfg = ctx.Ctx.Config
        let origin = originOf world.State.Ball
        let sc = cfg.SetPiece
        let sigma = sc.CrossErrorBase + sc.CrossErrorSkill * (1.0 - passing / 100.0)

        let ex, ey, rng1 =
            errorOf rng sigma (distanceFrom origin (float target.X) (float target.Y))

        let tx, ty = float target.X + ex, float target.Y + ey
        let dx, dy = tx - float origin.X, ty - float origin.Y
        let distance = max 0.001 (sqrt (dx * dx + dy * dy))

        let speed =
            (BallAero.pass cfg.Ball cfg.Actions.PassArrivalSpeed cfg.Actions.PassArrivalSpeedGain distance).LaunchSpeed

        let velocity: LinearVelocity =
            { X = dx / distance * speed * 1.0<meterPerSecond>
              Y = dy / distance * speed * 1.0<meterPerSecond>
              Z = 0.0<meterPerSecond> }

        deliver
            ctx
            world
            buffer
            plan
            executor
            velocity
            zeroSpin
            (Some { X = target.X; Y = target.Y })
            (TrajectoryIntent.Aimed(executor, receiver, 0.8))
            (distance / speed)

        rng1

    /// Corner or crossed free kick: aimed at the point of the runner who attacks it, at head height, bent by the
    /// taker's foot and Crossing, with error proportional to the distance flown.
    let private cross
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (plan: RestartPlan)
        (executor: PlayerId)
        (profile: PlayerProfile)
        (target: Vec2)
        : Rng =
        let cfg = ctx.Ctx.Config
        let sc = cfg.SetPiece
        let origin = originOf world.State.Ball

        let runner =
            plan.Targets
            |> Array.choose (fun t ->
                match t.Run with
                | ValueSome run when t.Side = plan.Side -> Some(t.Player, run)
                | _ -> None)
            |> Array.sortBy (fun (_, run) -> MatchMath.dist run.X run.Y target.X target.Y)
            |> Array.tryHead

        let receiver, aim =
            match runner with
            | Some(player, run) -> Some player, run
            | None -> None, target

        let distance = max 0.001 (distanceFrom origin (float aim.X) (float aim.Y))
        let crossing = float profile.Crossing
        let sigma = sc.CrossErrorBase + sc.CrossErrorSkill * (1.0 - crossing / 100.0)
        let ex, ey, rng1 = errorOf rng sigma distance

        let struct (height, rng2) =
            Rng.uniform (float sc.CrossArrivalMin) (float sc.CrossArrivalMax) rng1

        let aimX, aimY = float aim.X + ex, float aim.Y + ey

        // An inswinger bends toward the middle: the taker's natural foot on his own flank does that, the other foot
        // has to bend it away.
        let natural =
            match profile.Morphology.PreferredFoot with
            | ContactFoot.Right -> origin.Y < 0.0<meter>
            | _ -> origin.Y > 0.0<meter>

        let bendToward = if natural then 0.0 else aimY
        let sense = Shot.curlSense plan.Side (float origin.Y) bendToward

        let spin: AngularVelocity =
            { Top = -0.4<radianPerSecond>
              Side = sense * sc.SetPieceCurlSpin * crossing / 100.0 * 1.0<radianPerSecond>
              Roll = 0.0<radianPerSecond> }

        let speed = lerp sc.CrossSpeedMin sc.CrossSpeedMax (distance / 40.0)

        let launch =
            BallFlight.solve
                cfg.Ball
                (float (SimulationClock.dt ctx.Clock))
                origin
                { X = aimX * 1.0<meter>
                  Y = aimY * 1.0<meter>
                  Z = height * 1.0<meter> }
                (speed * 1.0<meterPerSecond>)
                spin

        let trajectory =
            match receiver with
            | Some player -> TrajectoryIntent.Aimed(executor, player, crossing / 100.0)
            | None -> TrajectoryIntent.Cleared

        deliver
            ctx
            world
            buffer
            plan
            executor
            launch.Velocity
            spin
            (Some
                { X = aimX * 1.0<meter>
                  Y = aimY * 1.0<meter> })
            trajectory
            launch.Seconds

        rng2

    /// Direct free kick. The aim goes inside the post the keeper covers less, the taker's error is drawn before the
    /// search, and the first launch (fastest first at each spin and curl) that clears the wall's top plus its jump
    /// at the wall line and then passes under the bar is taken. With none, the fastest drive is kept, which stays
    /// low enough to be blocked or saved.
    let private directFreeKick
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (plan: RestartPlan)
        (executor: PlayerId)
        (profile: PlayerProfile)
        : Rng =
        let cfg = ctx.Ctx.Config
        let sc = cfg.SetPiece
        let ball = cfg.Ball
        let dt = float (SimulationClock.dt ctx.Clock)
        let origin = originOf world.State.Ball
        let goalX = float (MatchMath.goalX plan.Side)
        let freeKick = float profile.FreeKick
        let composure = float profile.Composure

        let corner = if keeperY world plan.Side > 0.0 then -1.0 else 1.0

        // The aim sits inside the post by a spread of its own, then by a skill part: a taker who aims at the exact corner
        // leaves the keeper's reach nothing to cover, so the margin is never zero.
        let struct (postAim, rngPost) =
            Rng.uniform (float sc.DirectFreeKickPostAimMin) (float sc.DirectFreeKickPostAimMax) rng

        let margin = postAim + float sc.DirectFreeKickPostMargin * (1.0 - freeKick / 100.0)
        let innerEdge = float Pitch.GoalHalfWidth - float ball.Radius - margin
        let aimY0 = corner * innerEdge

        let struct (aimZ0, rng1) =
            Rng.uniform (float sc.DirectFreeKickAimMin) (float sc.DirectFreeKickAimMax) rngPost

        // Skill error from FreeKick and Composure, as a fraction of the flight to goal; height error is half as wide.
        let sigma =
            sc.FreeKickErrorBase
            + sc.FreeKickErrorSkill * (1.0 - (0.7 * freeKick + 0.3 * composure) / 100.0)

        let reach = max 1.0 (abs (goalX - float origin.X))
        let struct (ex, rng2) = Rng.normal 0.0 (sigma * reach) rng1
        let struct (ez, rng3) = Rng.normal 0.0 (sigma * reach * 0.5) rng2

        let aimY = aimY0 + ex
        let aimZ = max 0.0 (aimZ0 + ez)
        let curlSign = Shot.curlSense plan.Side (float origin.Y) aimY
        let curl = sc.SetPieceCurlSpin * freeKick / 100.0
        let wallLine = float sc.WallDistance
        let wallClear = float sc.WallTopHeight + float sc.WallJumpHeight

        let toGoal =
            max 0.001 (sqrt ((goalX - float origin.X) ** 2.0 + (aimY - float origin.Y) ** 2.0))

        let dirX = (goalX - float origin.X) / toGoal
        let dirY = (aimY - float origin.Y) / toGoal

        let tryLaunch (speed: float) (top: float) (side: float) =
            let spin: AngularVelocity =
                { Top = top * 1.0<radianPerSecond>
                  Side = side * curlSign * 1.0<radianPerSecond>
                  Roll = 0.0<radianPerSecond> }

            let launch =
                BallFlight.solve
                    ball
                    dt
                    origin
                    { X = goalX * 1.0<meter>
                      Y = aimY * 1.0<meter>
                      Z = aimZ * 1.0<meter> }
                    (speed * 1.0<meterPerSecond>)
                    spin

            let angular = BallPhysics.worldSpin launch.Velocity spin

            let fly distance =
                BallFlight.fly ball dt origin launch.Velocity angular dirX dirY distance

            let atWall = fly wallLine
            let atGoal = fly toGoal
            let clears = atWall.Height >= wallClear
            let underBar = atGoal.Height >= 0.0 && atGoal.Height <= float Pitch.GoalHeight
            struct (clears && underBar, launch, spin)

        let candidates =
            [| for speed in sc.DirectFreeKickSpeeds do
                   for top in sc.DirectFreeKickTopSpins do
                       for side in [| 0.0; curl |] do
                           yield speed, top, side |]
            |> Array.sortByDescending (fun (speed, _, _) -> speed)

        let mutable chosen = ValueNone
        let mutable index = 0

        while chosen.IsNone && index < candidates.Length do
            let speed, top, side = candidates[index]
            let struct (ok, launch, spin) = tryLaunch speed top side

            if ok then
                chosen <- ValueSome(speed, launch, spin)

            index <- index + 1

        let speed, launch, spin =
            match chosen with
            | ValueSome found -> found
            | ValueNone ->
                let speed, top, side = candidates[0]
                let struct (_, launch, spin) = tryLaunch speed top side
                speed, launch, spin

        let trajectory =
            TrajectoryIntent.Struck(executor, speed * 1.0<meterPerSecond>, Vec2.create origin.X origin.Y, 0.1)

        deliver
            ctx
            world
            buffer
            plan
            executor
            launch.Velocity
            spin
            (Some
                { X = goalX * 1.0<meter>
                  Y = aimY * 1.0<meter> })
            trajectory
            launch.Seconds

        rng3

    /// Penalty: side and height are drawn once each, the kick is placed inside the post, and placement costs pace.
    /// Error comes from Penalty and Composure, the taker's two attributes at the spot.
    let private penalty
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (plan: RestartPlan)
        (executor: PlayerId)
        (profile: PlayerProfile)
        : Rng =
        let cfg = ctx.Ctx.Config
        let sc = cfg.SetPiece
        let ball = cfg.Ball
        let origin = originOf world.State.Ball
        let goalX = float (MatchMath.goalX plan.Side)
        let penaltyAttr = float profile.Penalty
        let composure = float profile.Composure

        let struct (sideDraw, rng1) = Rng.uniform 0.0 1.0 rng
        let struct (heightDraw, rng2) = Rng.uniform 0.0 1.0 rng1

        // Left and right take the side chance each; the remainder is the centre, a kick a keeper who stays covers.
        let side =
            if sideDraw < sc.PenaltySideChance then -1.0
            elif sideDraw < 2.0 * sc.PenaltySideChance then 1.0
            else 0.0

        let lowMax = float sc.PenaltyLowHeightMax
        let highMax = float Pitch.GoalHeight - 2.0 * float ball.Radius - 0.05

        let struct (aimZ0, rng3) =
            if heightDraw < sc.PenaltyLowChance then
                Rng.uniform (float ball.Radius) lowMax rng2
            else
                Rng.uniform lowMax highMax rng2

        let margin = float sc.PenaltyPostMargin * (1.0 - penaltyAttr / 100.0)
        let innerEdge = float Pitch.GoalHalfWidth - float ball.Radius - margin
        let aimY0 = side * innerEdge
        let placement = MatchMath.clamp01 (abs aimY0 / max 1e-6 innerEdge)

        let power =
            lerp sc.PenaltySpeedMin sc.PenaltySpeedMax (float profile.Strength / 100.0)

        let speed = power * (1.0 - sc.PenaltyPlacementSpeedCost * placement)

        let distance = max 0.001 (abs (goalX - float origin.X))

        let sigma =
            sc.PenaltyErrorBase
            + sc.PenaltyErrorSkill * (1.0 - (0.6 * penaltyAttr + 0.4 * composure) / 100.0)

        let ex, ey, rng4 = errorOf rng3 sigma distance
        let aimY = aimY0 + ey
        let aimZ = max 0.0 (aimZ0 + ex)

        let launch =
            BallFlight.solve
                ball
                (float (SimulationClock.dt ctx.Clock))
                origin
                { X = goalX * 1.0<meter>
                  Y = aimY * 1.0<meter>
                  Z = aimZ * 1.0<meter> }
                (speed * 1.0<meterPerSecond>)
                zeroSpin

        deliver
            ctx
            world
            buffer
            plan
            executor
            launch.Velocity
            zeroSpin
            (Some
                { X = goalX * 1.0<meter>
                  Y = aimY * 1.0<meter> })
            (TrajectoryIntent.Struck(
                executor,
                speed * 1.0<meterPerSecond>,
                Vec2.create origin.X origin.Y,
                sc.PenaltyExpectedGoal
            ))
            launch.Seconds

        rng4

    /// Long goal kick: lofted to the zone, landing where a header can win it, with the taker's kicking error.
    let private clearance
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (plan: RestartPlan)
        (executor: PlayerId)
        (profile: PlayerProfile)
        (target: Vec2)
        : Rng =
        let cfg = ctx.Ctx.Config
        let sc = cfg.SetPiece
        let origin = originOf world.State.Ball
        let distance = max 0.001 (distanceFrom origin (float target.X) (float target.Y))

        let sigma =
            sc.CrossErrorBase + sc.CrossErrorSkill * (1.0 - float profile.Kicking / 100.0)

        let ex, ey, rng1 = errorOf rng sigma distance

        let struct (height, rng2) =
            Rng.uniform (float sc.GoalKickArrivalMin) (float sc.GoalKickArrivalMax) rng1

        let speed = lerp sc.GoalKickSpeedMin sc.GoalKickSpeedMax (distance / 60.0)

        let launch =
            BallFlight.solve
                cfg.Ball
                (float (SimulationClock.dt ctx.Clock))
                origin
                { X = (float target.X + ex) * 1.0<meter>
                  Y = (float target.Y + ey) * 1.0<meter>
                  Z = height * 1.0<meter> }
                (speed * 1.0<meterPerSecond>)
                zeroSpin

        deliver ctx world buffer plan executor launch.Velocity zeroSpin None TrajectoryIntent.Cleared launch.Seconds
        rng2

    /// The thrower holds the ball over his head at the touchline, a stride inside it, and releases it after the
    /// wind-up. The release is solved to the receiver's chest or feet; a long throw needs Strength.
    let private throwIn
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (plan: RestartPlan)
        (executor: PlayerId)
        (slot: int)
        (profile: PlayerProfile)
        (receiver: PlayerId)
        (target: Vec2)
        : Rng =
        let cfg = ctx.Ctx.Config
        let sc = cfg.SetPiece
        let ball = cfg.Ball
        let frame = (MatchWorld.team world plan.Side).Frame
        let throwerX = float (MatchWorld.posX frame slot)
        let throwerY = float (MatchWorld.posY frame slot)
        let inward = if throwerY >= 0.0 then 1.0 else -1.0
        let heldY = inward * (float Pitch.HalfWidth - float ball.Radius)

        MatchWorld.updateBall world (fun current ->
            { current with
                Position =
                    { X = throwerX * 1.0<meter>
                      Y = heldY * 1.0<meter>
                      Z = sc.ThrowInHandHeight
                      Vx = 0.0<meterPerSecond>
                      Vy = 0.0<meterPerSecond>
                      Vz = 0.0<meterPerSecond> }
                Spin =
                    { X = 0.0<radianPerSecond>
                      Y = 0.0<radianPerSecond>
                      Z = 0.0<radianPerSecond> } })

        let origin = originOf world.State.Ball
        let distance = max 0.001 (distanceFrom origin (float target.X) (float target.Y))

        let long =
            distance > float sc.LongThrowDistance
            && int profile.Strength >= sc.LongThrowMinStrength

        let maxSpeed = if long then sc.ThrowInMaxSpeed else sc.ThrowInSpeedMax

        let speed =
            lerp sc.ThrowInSpeedMin maxSpeed (distance / (if long then 30.0 else 20.0))

        let sigma =
            sc.ThrowInErrorBase
            + sc.ThrowInErrorSkill * (1.0 - float profile.Passing / 100.0)

        let ex, ey, rng1 = errorOf rng sigma distance

        let struct (arrival, rng2) =
            Rng.uniform (float sc.ThrowInArrivalMin) (float sc.ThrowInArrivalMax) rng1

        let launch =
            BallFlight.solve
                ball
                (float (SimulationClock.dt ctx.Clock))
                origin
                { X = (float target.X + ex) * 1.0<meter>
                  Y = (float target.Y + ey) * 1.0<meter>
                  Z = arrival * 1.0<meter> }
                (speed * 1.0<meterPerSecond>)
                zeroSpin

        deliver
            ctx
            world
            buffer
            plan
            executor
            launch.Velocity
            zeroSpin
            (Some { X = target.X; Y = target.Y })
            (TrajectoryIntent.Aimed(executor, receiver, 0.8))
            launch.Seconds

        rng2

    /// Runs the delivery of a restart from the taker. Returns the advanced random stream.
    let execute (ctx: SystemContext) (rng: Rng) (world: World) (buffer: EventBuffer) (plan: RestartPlan) : Rng =
        match MatchWorld.slotOf ctx.Ctx plan.Side plan.Executor with
        | ValueNone -> rng
        | ValueSome slot ->
            let profile = MatchWorld.profileOf ctx.Ctx plan.Side slot
            let origin = world.State.Ball.Position

            let fallbackReceiver () : Vec2 =
                Vec2.create (origin.X + 12.0<meter> * MatchMath.goalDirection plan.Side) origin.Y

            let pointOf (receiver: PlayerId) =
                plan.Targets
                |> Array.tryFind (fun item -> item.Player = receiver)
                |> Option.map _.Position
                |> Option.defaultValue (fallbackReceiver ())

            match plan.Action with
            | RestartAction.RestartPass receiver when plan.Kind = SetPieceKind.ThrowIn ->
                // The thrower looks before he throws: the planned man may have been picked up since the plan, so a
                // short option standing clearly freer now gets the ball, thrown to where he stands.
                let separation (pid: PlayerId) =
                    match MatchWorld.slotOf ctx.Ctx plan.Side pid with
                    | ValueSome s ->
                        let frame = (MatchWorld.team world plan.Side).Frame
                        let x, y = MatchWorld.posX frame s, MatchWorld.posY frame s

                        match MatchWorld.nearestActive world (MatchWorld.oppOf plan.Side) x y 30.0 with
                        | Some(_, d) -> d, Vec2.create x y
                        | None -> 30.0, Vec2.create x y
                    | ValueNone -> -1.0, Vec2.create origin.X origin.Y

                let planned, _ = separation receiver

                let freer =
                    plan.Targets
                    |> Array.filter (fun t ->
                        t.Side = plan.Side && t.Player <> receiver && t.Role = RestartRole.ShortOption)
                    |> Array.map (fun t -> t.Player, separation t.Player)
                    |> Array.filter (fun (_, (d, _)) ->
                        d >= planned + float ctx.Ctx.Config.SetPiece.ThrowInSwitchMargin)
                    |> Array.sortByDescending (fun (_, (d, _)) -> d)
                    |> Array.tryHead

                match freer with
                | Some(other, (_, point)) -> throwIn ctx rng world buffer plan plan.Executor slot profile other point
                | None ->
                    // A receiver on a check run meets the throw where his run ends, not where he stood for it.
                    let point =
                        plan.Targets
                        |> Array.tryFind (fun t -> t.Player = receiver)
                        |> Option.bind (fun t -> t.Run |> ValueOption.toOption)
                        |> Option.defaultWith (fun () -> pointOf receiver)

                    throwIn ctx rng world buffer plan plan.Executor slot profile receiver point
            | RestartAction.RestartPass receiver ->
                // A goal kick is struck by the keeper's boot, so his kicking sets its error; any other pass is passing.
                let attribute =
                    if plan.Kind = SetPieceKind.GoalKick then
                        float profile.Kicking
                    else
                        float profile.Passing

                groundPass ctx rng world buffer plan plan.Executor attribute receiver (pointOf receiver)
            | RestartAction.RestartCross(x, y) -> cross ctx rng world buffer plan plan.Executor profile { X = x; Y = y }
            | RestartAction.RestartShot _ when plan.Kind = SetPieceKind.Penalty ->
                penalty ctx rng world buffer plan plan.Executor profile
            | RestartAction.RestartShot _ -> directFreeKick ctx rng world buffer plan plan.Executor profile
            | RestartAction.RestartClearance(x, y) ->
                clearance ctx rng world buffer plan plan.Executor profile { X = x; Y = y }
