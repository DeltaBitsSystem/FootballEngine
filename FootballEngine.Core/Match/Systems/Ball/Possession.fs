namespace FootballEngine.Core.Match

/// Control of the ball must keep behaving like football in every state: a
/// carried ball follows the dribbler, a received ball gets a grace period
/// before it is fully under control, and a free ball cannot stay dead —
/// someone eventually claims it.
module BallPossession =

    /// A player can claim an uncontrolled ball only after ContactDynamics records an attainable touch.
    /// How far the nearest opponent on the pitch is from a man.
    let private room (world: World) side slot =
        let frame = (MatchWorld.team world side).Frame
        let others = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
        let x, y = frame.PosX[slot], frame.PosY[slot]
        let mutable nearest = System.Single.MaxValue

        for other = 0 to others.PosX.Length - 1 do
            if MatchWorld.isActiveSlot others.Occupancy[other] then
                let dx, dy = others.PosX[other] - x, others.PosY[other] - y
                nearest <- min nearest (dx * dx + dy * dy)

        sqrt (float nearest)

    /// Steps he lets the ball run before he touches it again.
    let private stepsBetweenTouches (cfg: BallConfig) speed turning room =
        if turning > cfg.CarryTurnRate then
            1
        elif speed >= float cfg.CarrySprintSpeed && room >= float cfg.CarrySprintRoom then
            cfg.CarrySprintSteps
        elif speed >= float cfg.CarryRunSpeed && room >= float cfg.CarryRunRoom then
            cfg.CarryRunSteps
        else
            1

    /// Whether a carried ball is still his: low enough for a boot and no further than he can run onto.
    let private onLeash (cfg: BallConfig) (world: World) side slot =
        let frame = (MatchWorld.team world side).Frame
        let ball = world.State.Ball.Position

        let dx, dy =
            float ball.X - float frame.PosX[slot], float ball.Y - float frame.PosY[slot]

        MatchWorld.isActiveSlot frame.Occupancy[slot]
        && dx * dx + dy * dy <= float cfg.CarryLeash ** 2.0
        && abs (float ball.Z - float frame.PosZ[slot]) <= float cfg.FootContactHeight

    let private carry (ctx: SystemContext) (world: World) (buffer: EventBuffer) side slot pid =
        let ball = world.State.Ball
        let tick = world.State.Tick
        let frame = (MatchWorld.team world side).Frame
        let cfg = ctx.Ctx.Config.Ball

        if (MatchWorld.profileOf ctx.Ctx side slot).IsGK && ball.GKHoldSince.IsSome then
            // A hand-held ball is an explicit attachment, unlike an outfield player's intermittent touches.
            MatchWorld.updateBall world (fun ball ->
                { ball with
                    Position =
                        { ball.Position with
                            X = MatchWorld.posX frame slot
                            Y = MatchWorld.posY frame slot
                            Vx = 0.0<meterPerSecond>
                            Vy = 0.0<meterPerSecond>
                            Vz = 0.0<meterPerSecond> } })
        elif not (onLeash cfg world side slot) then
            buffer.Events.Add
                { Tick = tick
                  Data = EventData.BallLoose(ball.Position.X, ball.Position.Y) }
        elif ball.PendingStrike.IsNone then
            let gait = ctx.Ctx.Config.Gait
            let vx, vy = float frame.VelX[slot], float frame.VelY[slot]
            let morphology = (MatchWorld.profileOf ctx.Ctx side slot).Morphology

            // Airborne the stride clock holds, so it cannot time a touch.
            let cycles =
                if frame.PosZ[slot] > 0.0f then
                    0.0
                else
                    Gait.cyclesPerSecond gait morphology (sqrt (vx * vx + vy * vy))

            let phase = float frame.GaitPhase[slot]
            let previous = phase - cycles * float (SimulationClock.dt ctx.Clock)

            // The latest occurrence of a touch point at or before this tick, compared with where the clock stood a
            // tick ago.
            let crossed point =
                point + floor (phase - point) > previous

            let crossing =
                if cycles > 0.0 && crossed gait.CarryTouchPhase then
                    ValueSome gait.CarryTouchPhase
                elif cycles > 0.0 && crossed (gait.CarryTouchPhase + 0.5) then
                    ValueSome(gait.CarryTouchPhase + 0.5)
                else
                    ValueNone

            let touch =
                match ball.AnnouncedTouch, ball.FootMotion with
                // An announced touch is a commitment, like a strike's wind-up: the boot is already swinging to the
                // tick and face it was sent to, so it lands then, whatever the stride clock has drifted to since.
                | ValueSome announced, _ when announced.Motion.Actor = pid ->
                    if tick + 1<subtick> = announced.Motion.ContactAt then
                        ValueSome announced.Motion.Foot
                    else
                        ValueNone
                | _, Some motion when motion.Actor = pid ->
                    if tick + 1<subtick> - motion.ContactAt < cfg.CarryTouchInterval then
                        ValueNone
                    elif cycles = 0.0 then
                        ValueSome(BallFootContact.lateralFoot world side slot)
                    else
                        match crossing with
                        | ValueSome point -> ValueSome(Gait.swingFoot point)
                        | ValueNone -> ValueNone
                // The first touch is a reception: it cannot wait for the stride.
                | _, _ -> ValueSome(BallFootContact.lateralFoot world side slot)

            match touch with
            | ValueNone -> ()
            // The boot cannot get there yet: he runs on and takes it on a later step.
            | ValueSome _ when not (BallFootContact.reachable ctx.Ctx world side slot) ->
                BallFootContact.withdrawTouch world
            | ValueSome touchFoot ->
                let facing = float frame.BodyFacing[slot]
                let technique = float (MatchWorld.profileOf ctx.Ctx side slot).Dribbling / 100.0

                let error =
                    cfg.CarryTechniqueError * (1.0 - technique * float frame.Condition[slot])

                let lead = float cfg.CarryOffset * (1.0 + error)

                let perSecond = float ctx.Clock.SubTicksPerSecond

                let steps =
                    stepsBetweenTouches
                        cfg
                        (sqrt (vx * vx + vy * vy))
                        (abs (float frame.BodyAngularVelocity[slot]))
                        (room world side slot)

                // Half a step short of the ones he lets go, so the crossing it waits for is the last of them.
                let minimumTicks =
                    if cycles > 0.0 then
                        max (int cfg.CarryTouchInterval) (int ((float steps - 0.5) * 0.5 / cycles * perSecond))
                    else
                        int cfg.CarryTouchInterval

                // The next touch is the first crossing of a touch point once the minimum interval has passed, at
                // the current cadence; standing, it is the interval itself. Ticks are counted the way the crossing
                // test above detects them.
                let struct (nextTicks, nextFoot) =
                    if cycles > 0.0 then
                        let mutable best = System.Int32.MaxValue
                        let mutable foot = touchFoot

                        for candidate in 0..1 do
                            let point =
                                if candidate = 0 then
                                    gait.CarryTouchPhase
                                else
                                    gait.CarryTouchPhase + 0.5

                            let mutable lap = Gait.wrap (point - phase)

                            while int (ceil (lap / cycles * perSecond)) < minimumTicks do
                                lap <- lap + 1.0

                            let ticks = int (ceil (lap / cycles * perSecond))

                            if ticks < best then
                                best <- ticks
                                foot <- Gait.swingFoot point

                        struct (best, foot)
                    else
                        struct (minimumTicks, touchFoot)

                let interval = float nextTicks / perSecond
                let dt = float (SimulationClock.dt ctx.Clock)

                // The ball under the dynamics the engine will apply until the next touch is detected.
                let rolled launchX launchY : struct (float * float * float * float) =
                    let mutable rolling = BallDynamics.motionOf ball
                    rolling.Vx <- launchX
                    rolling.Vy <- launchY

                    for step = 1 to nextTicks do
                        BallDynamics.advance cfg dt (tick + step * 1<subtick>) &rolling |> ignore

                    struct (rolling.X, rolling.Y, rolling.Vx, rolling.Vy)

                // At the next touch the ball sits ahead of the carrier along the touching foot's natural lateral lane
                // (not dead-center between the shins) once moving, so running dribbles read cleanly off the boot.
                let moveSpeed = sqrt (vx * vx + vy * vy)
                let footLane = if nextFoot = ContactFoot.Left then 1.0 else -1.0
                let laneOffset = 0.085 * min 1.0 (moveSpeed / 1.8) * footLane

                let targetX =
                    float frame.PosX[slot] + vx * interval + cos facing * lead
                    - sin facing * laneOffset

                let targetY =
                    float frame.PosY[slot]
                    + vy * interval
                    + sin facing * lead
                    + cos facing * laneOffset

                let mutable desiredX = (targetX - float ball.Position.X) / interval
                let mutable desiredY = (targetY - float ball.Position.Y) / interval

                // Two corrections absorb rolling loss and spin; the residual is well under a centimetre.
                for _ in 1..2 do
                    let struct (arrivedX, arrivedY, _, _) = rolled desiredX desiredY
                    desiredX <- desiredX + (targetX - arrivedX) / interval
                    desiredY <- desiredY + (targetY - arrivedY) / interval

                let speed = sqrt (desiredX * desiredX + desiredY * desiredY)

                let scale =
                    if speed > float cfg.CarryMaxSpeed then
                        float cfg.CarryMaxSpeed / speed
                    else
                        1.0

                let nextX, nextY = desiredX * scale, desiredY * scale

                let firstTouch =
                    match ball.FootMotion with
                    | Some motion -> motion.Actor <> pid
                    | None -> true

                let kind =
                    if firstTouch then
                        FootTouchKind.Receive
                    else
                        FootTouchKind.Carry

                let prevVx, prevVy = float ball.Position.Vx, float ball.Position.Vy

                let carrySurface =
                    if firstTouch then
                        BallFootContact.chooseReceiveSurface
                            touchFoot
                            facing
                            (float ball.Position.Z)
                            prevVx
                            prevVy
                            nextX
                            nextY
                    else
                        BallFootContact.chooseCarrySurface touchFoot facing prevVx prevVy nextX nextY

                BallFootContact.recordTouch
                    ctx
                    world
                    buffer
                    side
                    slot
                    touchFoot
                    kind
                    (nextX - prevVx)
                    (nextY - prevVy)
                    (float ball.Position.Vz)
                // A finite touch changes momentum once; the position and spin subsequently evolve in BallDynamics.
                let currentBall = world.State.Ball

                currentBall.Position <-
                    { currentBall.Position with
                        Vx = nextX * 1.0<meterPerSecond>
                        Vy = nextY * 1.0<meterPerSecond> }

                // Impart coherent rolling and subtle surface-matched cut spin immediately off the boot.
                let radius = max 0.05 (float currentBall.Radius)
                let rollWx = -nextY / radius
                let rollWy = nextX / radius

                let cutSideSpin =
                    let dvx, dvy = nextX - prevVx, nextY - prevVy
                    let deltaSpeed = sqrt (dvx * dvx + dvy * dvy)

                    match carrySurface with
                    | TouchSurface.Outside -> -StrikeTechnique.footSign touchFoot * 1.6 * deltaSpeed
                    | TouchSurface.Inside -> StrikeTechnique.footSign touchFoot * 1.2 * deltaSpeed
                    | _ -> 0.0

                currentBall.Spin <-
                    { X = (0.35 * float currentBall.Spin.X + 0.65 * rollWx) * 1.0<radianPerSecond>
                      Y = (0.35 * float currentBall.Spin.Y + 0.65 * rollWy) * 1.0<radianPerSecond>
                      Z = (0.50 * float currentBall.Spin.Z + 0.50 * cutSideSpin) * 1.0<radianPerSecond> }

                currentBall.GKHoldSince <- None
                currentBall.StationarySince <- None
                currentBall.Impulse <- None

                // The next touch is known now: its tick, its foot and where the ball will be. Publishing it lets the
                // viewer swing that boot to the ball from toe-off instead of snapping it there at contact.
                let contact = tick + 1<subtick> + nextTicks * 1<subtick>

                // Standing, no toe-off times the swing: the foot reaches over the whole interval.
                let lead =
                    if cycles > 0.0 then
                        int (round (gait.CarrySwingLead / cycles * perSecond)) * 1<subtick>
                    else
                        nextTicks * 1<subtick>

                let struct (ballX, ballY, nextVx, nextVy) = rolled nextX nextY

                let nextSurface =
                    BallFootContact.chooseCarrySurface nextFoot facing nextVx nextVy nextVx nextVy

                let nextStrikeSurface =
                    match nextSurface with
                    | TouchSurface.Instep
                    | TouchSurface.VolleyInstep -> StrikeSurface.Instep
                    | TouchSurface.Outside -> StrikeSurface.Outside
                    | _ -> StrikeSurface.Inside

                BallFootContact.announceTouch
                    world
                    { Actor = pid
                      Foot = nextFoot
                      Kind = FootTouchKind.Carry
                      Surface = nextStrikeSurface
                      StartedAt = max (tick + 1<subtick>) (contact - lead)
                      ContactAt = contact
                      EndsAt = contact + cfg.CarryTouchInterval
                      Point = BallFootContact.rearPoint cfg ballX ballY nextVx nextVy
                      BallCenter =
                        { X = ballX * 1.0<meter>
                          Y = ballY * 1.0<meter>
                          Z = cfg.Radius } }
                    nextSurface

    let step: SystemStep =
        fun ctx rng world buffer ->
            let tick = world.State.Tick
            let cfg = ctx.Ctx.Config

            match world.State.Ball.Control with
            | BallControl.Controlled(side, pid) ->
                match MatchWorld.slotIndex ctx.Ctx side pid with
                | -1 -> rng
                | slot ->
                    carry ctx world buffer side slot pid
                    rng
            | BallControl.Receiving(side, pid, since) ->
                if tick - since >= cfg.Ball.ReceptionGrace then
                    buffer.Events.Add
                        { Tick = tick
                          Data = EventData.Possession(side, pid) }

                rng
            | BallControl.Free
            | BallControl.Airborne
            | BallControl.Contesting _ -> rng
