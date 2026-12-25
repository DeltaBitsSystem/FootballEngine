namespace FootballEngine.Core.Match

/// Pass execution: launches an aimed delivery at a teammate, judging offside
/// at the moment of the pass — the law applies when the ball is played, not
/// when it lands. Resolution lives in BallContact (which emits the Pass
/// event), so launching and resolving stay one step each.
module Pass =

    /// Launch a pass to a teammate slot. `qualityBonus` lets the GK system
    /// make distribution easier (positive) or hurried (negative); passes
    /// beyond 65 m are refused as a sanity cap on delivery.
    let launch
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (side: ClubSide)
        (slot: int)
        (targetSlot: int)
        (qualityBonus: float)
        : Rng =
        let tick = world.State.Tick
        let cfg = ctx.Ctx.Config
        let p = MatchWorld.profileOf ctx.Ctx side slot
        let frame = (MatchWorld.team world side).Frame
        let pid = p.Id

        let x = MatchWorld.posX frame slot
        let y = MatchWorld.posY frame slot
        let rx = MatchWorld.posX frame targetSlot
        let ry = MatchWorld.posY frame targetSlot

        let d = MatchMath.dist x y rx ry
        let originX = world.State.Ball.Position.X
        let originY = world.State.Ball.Position.Y

        let plan =
            let line = MatchWorld.offsideLine world side
            let plan = PassIntercept.plan cfg world side targetSlot line frame.SteerLaneClear

            if plan.Either then
                let pparams = PassIntercept.passParams cfg.Intercept cfg.Movement cfg.Ball

                let struct (delivery, _, _) =
                    PassIntercept.deliver cfg pparams world side (float p.Passing) targetSlot line plan

                delivery
            else
                plan

        let targetRx = plan.TargetX
        let targetRy = plan.TargetY
        let direction = plan.Length
        let lofted = plan.Lofted
        let actions = cfg.Actions

        let groundPass =
            BallAero.pass cfg.Ball (MatchWorld.passArrivalSpeed cfg world side) actions.PassArrivalSpeedGain direction

        let struct (velocity, spin, flightSeconds) =
            if lofted then
                let reach =
                    MatchMath.clamp01 (
                        (direction - float actions.LoftedPassMinDistance)
                        / (60.0 - float actions.LoftedPassMinDistance)
                    )

                let speed =
                    float actions.LoftedPassSpeedMin
                    + reach * float (actions.LoftedPassSpeedMax - actions.LoftedPassSpeedMin)

                let noSpin =
                    { Top = 0.0<radianPerSecond>
                      Side = 0.0<radianPerSecond>
                      Roll = 0.0<radianPerSecond> }

                let launch =
                    BallFlight.solve
                        cfg.Ball
                        (float (SimulationClock.dt ctx.Clock))
                        { X = originX
                          Y = originY
                          Z = world.State.Ball.Position.Z }
                        { X = targetRx
                          Y = targetRy
                          Z = actions.LoftedPassArrivalHeight }
                        (speed * 1.0<meterPerSecond>)
                        noSpin

                struct (launch.Velocity, noSpin, launch.Seconds)
            else
                let speed = groundPass.LaunchSpeed

                let velocity: LinearVelocity =
                    { X = float (targetRx - originX) / direction * speed * 1.0<meterPerSecond>
                      Y = float (targetRy - originY) / direction * speed * 1.0<meterPerSecond>
                      Z = 0.0<meterPerSecond> }

                let spin =
                    { Top =
                        speed / float cfg.Ball.Radius
                        * cfg.Ball.PassRollingSpinRatio
                        * 1.0<radianPerSecond>
                      Side = 0.0<radianPerSecond>
                      Roll = 0.0<radianPerSecond> }

                struct (velocity, spin, groundPass.Seconds)

        let launchDelivery (quality: float) (rng: Rng) : Rng =
            let linearVelocity = velocity
            let angularVelocity = spin

            let target: Vec2 option = Some { X = targetRx; Y = targetRy }

            let impulse =
                BallPhysics.createImpulse
                    pid
                    { X = world.State.Ball.Position.X
                      Y = world.State.Ball.Position.Y
                      Z = world.State.Ball.Position.Z }
                    linearVelocity
                    angularVelocity
                    target
                    StrikeKind.Pass
                    (SimTick.ofSubTicks tick)
                    ExecutionContext.OpenPlay

            let travelTicks = int (ceil (flightSeconds * float ctx.Clock.SubTicksPerSecond))
            let arrival = tick + travelTicks * 1<subtick>

            BallFootContact.request
                ctx
                world
                buffer
                impulse
                (TrajectoryIntent.Aimed(pid, (MatchWorld.lineup ctx.Ctx side).Profiles.[targetSlot].Id, quality))
                (Some arrival)

            rng

        // R5 — a cognitively tired receiver is harder to feed.
        let receiverCognition = float frame.SteerCognitive.[targetSlot]
        let cognitiveQuality = 0.6 + 0.4 * receiverCognition

        if d > float cfg.Actions.MaxPassExecutionDistance then
            world.Observation.RejectAction(
                tick,
                pid,
                PassDistanceLimit(d * 1.0<meter>, cfg.Actions.MaxPassExecutionDistance)
            )
            |> ignore

            rng
        else
            let struct (jitter, rng') = Rng.uniform (-1.0) 1.0 rng

            let quality =
                MatchMath.clamp01 (
                    cfg.Actions.PassBaseQuality * cognitiveQuality
                    + (float p.Passing - 60.0) * cfg.Actions.PassTechnicalWeight
                    + (float p.Vision - 60.0) * cfg.Actions.PassVisionWeight
                    - d * cfg.Actions.PassDistancePenaltyPerMeter
                    + jitter * cfg.Actions.PassJitterBase
                    + qualityBonus
                )

            launchDelivery quality rng'
