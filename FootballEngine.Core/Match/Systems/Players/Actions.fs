namespace FootballEngine.Core.Match

/// Proposals stay separate from movement so choosing an action cannot overwrite a committed run.
module Actions =

    let private executeDecision
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (side: ClubSide)
        (slot: int)
        (choice: PlayerActionChoice)
        : Rng =
        match choice with
        | DeliverPass targetSlot -> Pass.launch ctx rng world buffer side slot targetSlot 0.0
        | TakeShot -> Shot.launch ctx rng world buffer side slot
        | ContestDuel -> Duel.adjudicate ctx rng world buffer side slot
        | ClearBall ->
            let tick = world.State.Tick
            let p = MatchWorld.profileOf ctx.Ctx side slot
            let pid = p.Id
            let frame = (MatchWorld.team world side).Frame
            let x = MatchWorld.posX frame slot
            let y = MatchWorld.posY frame slot
            let dir = float (MatchMath.goalDirection side)
            let actions = ctx.Ctx.Config.Actions

            let struct (distance, r1) =
                Rng.uniform (float actions.FootClearanceMinDistance) (float actions.FootClearanceMaxDistance) rng

            let struct (arrival, r2) =
                Rng.uniform (float actions.FootClearanceArrivalMin) (float actions.FootClearanceArrivalMax) r1

            let struct (speed, r3) =
                Rng.uniform (float actions.FootClearanceSpeedMin) (float actions.FootClearanceSpeedMax) r2

            // Up the pitch and out toward the flank the ball is on, away from the middle in front of goal.
            let limitX = float Pitch.HalfLength - 1.0
            let limitY = float Pitch.HalfWidth - 1.0
            let shift = if float y >= 0.0 then 1.0 else -1.0

            let targetX =
                MatchMath.clamp (-limitX) limitX (float x + dir * distance) * 1.0<meter>

            let targetY =
                MatchMath.clamp (-limitY) limitY (float y + shift * float actions.FootClearanceLateralShift)
                * 1.0<meter>

            let launch =
                BallFlight.solve
                    ctx.Ctx.Config.Ball
                    (float (SimulationClock.dt ctx.Clock))
                    { X = world.State.Ball.Position.X
                      Y = world.State.Ball.Position.Y
                      Z = world.State.Ball.Position.Z }
                    { X = targetX
                      Y = targetY
                      Z = arrival * 1.0<meter> }
                    (speed * 1.0<meterPerSecond>)
                    { Top = 0.0<radianPerSecond>
                      Side = 0.0<radianPerSecond>
                      Roll = 0.0<radianPerSecond> }

            let linearVelocity = launch.Velocity

            let angularVelocity =
                { Top = 0.0<radianPerSecond>
                  Side = 0.0<radianPerSecond>
                  Roll = 0.0<radianPerSecond> }

            let impulse =
                BallPhysics.createImpulse
                    pid
                    { X = world.State.Ball.Position.X
                      Y = world.State.Ball.Position.Y
                      Z = world.State.Ball.Position.Z }
                    linearVelocity
                    angularVelocity
                    (Some { X = targetX; Y = targetY })
                    StrikeKind.Clearance
                    (SimTick.ofSubTicks tick)
                    ExecutionContext.OpenPlay

            let arrivalTick =
                tick
                + int (round (launch.Seconds * float ctx.Clock.SubTicksPerSecond)) * 1<subtick>

            BallFootContact.request ctx world buffer impulse (TrajectoryIntent.Cleared) (Some arrivalTick)

            r3
        | DeliverCross -> Cross.launch ctx rng world buffer side slot

    let private prepareChallenges (ctx: SystemContext) (world: World) =
        match world.State.Ball.Control with
        | BallControl.Controlled(ownerSide, ownerId)
        | BallControl.Receiving(ownerSide, ownerId, _) when world.State.Flow = MatchFlow.Live ->
            let ownerFrame = (MatchWorld.team world ownerSide).Frame
            // -1 when the holder is in neither lineup.
            let ownerSlot = MatchWorld.slotIndex ctx.Ctx ownerSide ownerId
            let ball = world.State.Ball.Position
            let config = ctx.Ctx.Config.ContactAction
            let movement = ctx.Ctx.Config.Movement

            let preparation =
                float config.StandingTacklePreparation / float ctx.Clock.SubTicksPerSecond

            let slidePreparation =
                float config.SlidingTacklePreparation / float ctx.Clock.SubTicksPerSecond

            for side in MatchWorld.sides do
                if side <> ownerSide then
                    let team = MatchWorld.team world side

                    for slot in MatchWorld.activeSlots team.Frame do
                        let pid = team.RosterIds[slot]
                        let intent = team.Frame.SteerIntent.Kind[slot]

                        let profile = MatchWorld.profileOf ctx.Ctx side slot

                        let engaging =
                            intent = IntentCode.Press
                            || intent = IntentCode.Recover
                            || intent = IntentCode.Engage

                        // Shape duties do not stop an outfielder from playing a ball that is already at his boot; only
                        // the players sent to engage also close distance to make a challenge. A player on the ground
                        // challenges nobody.
                        if
                            pid <> ownerId
                            && not profile.IsGK
                            && team.Frame.ContactState[slot].Status <> BodyContactStatus.BodyFalling
                        then
                            let dx = float ball.X - float team.Frame.PosX[slot]
                            let dy = float ball.Y - float team.Frame.PosY[slot]

                            let closing =
                                if engaging then
                                    Locomotion.topSpeed movement profile
                                else
                                    0.0

                            let reach = float config.FootReach + closing * preparation
                            let slideReach = float config.SlidingReach + closing * slidePreparation
                            let distanceSquared = dx * dx + dy * dy
                            // A ball moving away from him can only be reached by going to ground; a recovering
                            // defender takes that risk, a presser facing the carrier stays on his feet.
                            let escaping = dx * float ball.Vx + dy * float ball.Vy > 0.0

                            // Where the carrier and the ball will be when the boot commits: a carrier standing between
                            // the defender and the ball shields it, and a goal-side defender reads that and holds.
                            // One the carrier has already got past has nothing left to hold for and goes through the
                            // man: the tactical foul that stops an attack.
                            let ownGoal = float (MatchMath.ownGoalX side)

                            let shielded seconds =
                                match ownerSlot with
                                | carrier when
                                    carrier >= 0
                                    && abs (float ownerFrame.PosX[carrier] - ownGoal)
                                       >= abs (float team.Frame.PosX[slot] - ownGoal)
                                    ->
                                    let px, py = float team.Frame.PosX[slot], float team.Frame.PosY[slot]

                                    let bx, by =
                                        float ball.X + float ball.Vx * seconds, float ball.Y + float ball.Vy * seconds

                                    let cx = float ownerFrame.PosX[carrier] + float ownerFrame.VelX[carrier] * seconds
                                    let cy = float ownerFrame.PosY[carrier] + float ownerFrame.VelY[carrier] * seconds
                                    let sx, sy = bx - px, by - py
                                    let length = sx * sx + sy * sy

                                    let along =
                                        if length > 1e-9 then
                                            ((cx - px) * sx + (cy - py) * sy) / length
                                        else
                                            0.0

                                    let ox, oy = px + sx * along - cx, py + sy * along - cy
                                    let clearance = float config.TackleBodyClearance

                                    along > 0.0 && along < 1.0 && ox * ox + oy * oy < clearance * clearance
                                | _ -> false

                            // A defender goes in when the ball is off the carrier's foot: between two touches, out
                            // far enough that the boot can reach it before his leg, or already nearer the defender
                            // than the carrier. At the carrier's foot the boot finds his shin; challenging there
                            // made every second presser's tackle a trip. Only a recovering defender, beaten and out
                            // of other options, goes in regardless.
                            let exposed =
                                intent = IntentCode.Recover
                                || match ownerSlot with
                                   | carrier when carrier >= 0 ->
                                       let cx = float ball.X - float ownerFrame.PosX[carrier]
                                       let cy = float ball.Y - float ownerFrame.PosY[carrier]
                                       let off = cx * cx + cy * cy

                                       distanceSquared < off
                                       || (engaging || intent = IntentCode.Contain)
                                          && off >= float config.LooseTouchDistance * float config.LooseTouchDistance
                                   | _ -> true

                            // Behind a running carrier the boot reaches his heels before the ball. Only a recovering
                            // defender goes in from there, and he knows it may be a foul; the others wait to come
                            // level.
                            let behind =
                                intent <> IntentCode.Recover
                                && match ownerSlot with
                                   | carrier when carrier >= 0 ->
                                       let vx = float ownerFrame.VelX[carrier]
                                       let vy = float ownerFrame.VelY[carrier]
                                       let rx = float team.Frame.PosX[slot] - float ownerFrame.PosX[carrier]
                                       let ry = float team.Frame.PosY[slot] - float ownerFrame.PosY[carrier]
                                       let speed = sqrt (vx * vx + vy * vy)
                                       let range = sqrt (rx * rx + ry * ry)

                                       speed > float config.RunningCarrierSpeed
                                       && rx * vx + ry * vy < -config.BehindCarrierCosine * speed * range
                                   | _ -> false

                            let shoulderReach = float config.TackleBodyClearance + 0.25

                            let kind =
                                if behind then
                                    ValueNone
                                elif exposed && distanceSquared <= reach * reach && not (shielded preparation) then
                                    ValueSome ContactActionKind.ContactStandingTackle
                                elif
                                    intent = IntentCode.Recover
                                    && exposed
                                    && escaping
                                    && distanceSquared <= slideReach * slideReach
                                    && not (shielded slidePreparation)
                                then
                                    ValueSome ContactActionKind.ContactSlidingTackle
                                elif engaging && distanceSquared <= shoulderReach * shoulderReach then
                                    ValueSome ContactActionKind.ContactShoulderChallenge
                                else
                                    ValueNone

                            match kind with
                            | ValueSome kind ->
                                ContactActionPlanner.prepare ctx world side slot kind (ValueSome ownerId)
                                |> ignore
                            | ValueNone -> ()
        | _ -> ()

    /// Per-thread scratch for the ball's predicted path: it is flown every tick the ball is loose.
    let private path =
        new System.Threading.ThreadLocal<struct (float * float * float)[]>(fun () -> Array.zeroCreate 0)

    /// A defender meeting an opponent's ball near his own goal with a forward at his back puts it away first time,
    /// up the pitch and toward its flank like any clearance, with the error of a boot swung at a moving ball.
    let private volleyClearance
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (side: ClubSide)
        (slot: int)
        (contact: int<subtick>)
        struct (bx: float, by: float, bz: float)
        (incomingVx: float)
        (incomingVy: float)
        : Rng =
        let actions = ctx.Ctx.Config.Actions
        let profile = MatchWorld.profileOf ctx.Ctx side slot
        let dir = float (MatchMath.goalDirection side)

        let struct (distance, r1) =
            Rng.uniform (float actions.FootClearanceMinDistance) (float actions.FootClearanceMaxDistance) rng

        let struct (arrival, r2) =
            Rng.uniform (float actions.FootClearanceArrivalMin) (float actions.FootClearanceArrivalMax) r1

        let struct (speed, r3) =
            Rng.uniform (float actions.FootClearanceSpeedMin) (float actions.FootClearanceSpeedMax) r2

        let limitX = float Pitch.HalfLength - 1.0
        let limitY = float Pitch.HalfWidth - 1.0
        let shift = if by >= 0.0 then 1.0 else -1.0
        let aimX = MatchMath.clamp (-limitX) limitX (bx + dir * distance)

        let aimY =
            MatchMath.clamp (-limitY) limitY (by + shift * float actions.FootClearanceLateralShift)

        let struct (aimX, aimY) =
            ClearanceAim.orBehind actions side bx by aimX aimY incomingVx incomingVy

        let touch =
            MatchMath.clamp01 ((float profile.Dribbling + float profile.Passing) / 200.0)

        let targetX, targetY, r4 =
            ClearanceAim.skew
                bx
                by
                aimX
                aimY
                incomingVx
                incomingVy
                (actions.FirstTimeClearanceErrorBase
                 + actions.FirstTimeClearanceErrorSkill * (1.0 - touch))
                actions.FirstTimeClearanceTurnError
                r3

        let origin: Vec3 =
            { X = bx * 1.0<meter>
              Y = by * 1.0<meter>
              Z = bz * 1.0<meter> }

        let launch =
            BallFlight.solve
                ctx.Ctx.Config.Ball
                (float (SimulationClock.dt ctx.Clock))
                origin
                { X = targetX * 1.0<meter>
                  Y = targetY * 1.0<meter>
                  Z = arrival * 1.0<meter> }
                (speed * 1.0<meterPerSecond>)
                { Top = 0.0<radianPerSecond>
                  Side = 0.0<radianPerSecond>
                  Roll = 0.0<radianPerSecond> }

        let impulse =
            BallPhysics.createImpulse
                profile.Id
                origin
                launch.Velocity
                { Top = 0.0<radianPerSecond>
                  Side = 0.0<radianPerSecond>
                  Roll = 0.0<radianPerSecond> }
                (Some
                    { X = targetX * 1.0<meter>
                      Y = targetY * 1.0<meter> })
                StrikeKind.Clearance
                (SimTick.ofSubTicks contact)
                ExecutionContext.OpenPlay

        let arrivalTick =
            contact
            + int (round (launch.Seconds * float ctx.Clock.SubTicksPerSecond)) * 1<subtick>

        BallFootContact.requestVolley ctx world buffer impulse TrajectoryIntent.Cleared (Some arrivalTick)
        r4

    /// Only a ball the other side played is cleared first time; a shot is blocked, not cleared.
    let private opponentBall (ctx: MatchContext) (ball: BallState) struck side =
        not struck
        && match ball.Impulse with
           | Some impulse -> not (ValueOption.contains side (MatchWorld.sideOfPlayer ctx impulse.ActorId))
           | None -> false

    /// A defender already swinging at the ball does not also set to cushion it.
    let private volleying (ball: BallState) (player: FootballEngine.PlayerId) =
        match ball.PendingStrike with
        | Some pending -> pending.Volley && pending.Impulse.ActorId = player
        | None -> false

    let private prepareReceptions (ctx: SystemContext) (rng: Rng) (world: World) (buffer: EventBuffer) : Rng =
        let mutable rng = rng
        let ball = world.State.Ball
        let cfg = ctx.Ctx.Config.ContactAction

        let horizon =
            // He sets once the ball will reach him within one committed move; the stance is then held while it keeps
            // coming. Setting earlier planted the boot toward where the ball was, not where it would arrive.
            float (cfg.TrapPreparation + cfg.CommittedDuration)
            / float ctx.Clock.SubTicksPerSecond

        let intendedReceiver =
            match ball.Trajectory with
            | Some(TrajectoryIntent.Aimed(_, receiver, _)) -> ValueSome receiver
            | _ -> ValueNone

        let struck, shooterSide =
            match ball.Trajectory with
            | Some(TrajectoryIntent.Struck(shooter, _, _, _)) -> true, MatchWorld.sideOfPlayer ctx.Ctx shooter
            | _ -> false, ValueNone

        // The ball's centre is within reach of the boot this far from the player's centre.
        let reachRadius = float cfg.FootReach + float ctx.Ctx.Config.Ball.Radius

        // A player who has claimed this flight in the air meets it with his head or hands; the ground trap must not
        // also arm for him.
        let claimant =
            match world.AerialClaim, ball.Impulse with
            | ValueSome claim, Some impulse when claim.Flight = impulse.ActionId -> ValueSome claim.Claimant
            | _ -> ValueNone

        match ball.Control with
        | BallControl.Free
        | BallControl.Airborne
        | BallControl.Contesting _ when world.State.Flow = MatchFlow.Live ->
            // The ball over the horizon, flown with the integrator that will fly it: a ball dropping from a long pass
            // curves down under gravity, and a straight-line guess armed the trap too late or not at all.
            let dt = float (SimulationClock.dt ctx.Clock)
            let steps = int (ceil (horizon / dt))

            let pathLength = steps + 1

            if path.Value.Length < pathLength then
                path.Value <- Array.zeroCreate pathLength

            let path = path.Value
            let mutable motion = BallDynamics.motionOf ball
            path[0] <- struct (float ball.Position.X, float ball.Position.Y, float ball.Position.Z)

            for k in 1..steps do
                BallDynamics.advance ctx.Ctx.Config.Ball dt (world.State.Tick + k * 1<subtick>) &motion
                |> ignore

                path[k] <- struct (motion.X, motion.Y, motion.Z)

            for side in MatchWorld.sides do
                let team = MatchWorld.team world side
                let frame = team.Frame

                for slot in MatchWorld.activeSlots frame do
                    let intent = frame.SteerIntent.Kind[slot]
                    // The player a pass is aimed at expects it whatever his current run, so he sets to receive it too.
                    // A pass or a loose ball that runs into anyone's feet is met by a player who sees it coming: a
                    // team-mate it passes, or an opponent standing in its line, sets to take it instead of letting it
                    // bounce off his boots. A shot is thrown a leg at by every defender it passes within reach of:
                    // blocking is half of defending a shot. The shooter's team-mates only meet it when they are already
                    // going for the ball, as a rebound or a deflection on.
                    let pursuing =
                        not struck
                        || shooterSide.IsSome && not (ValueOption.contains side shooterSide)
                        || intent = IntentCode.Recover
                        || intent = IntentCode.Press
                        || intent = IntentCode.ExecuteRun
                        || (match intendedReceiver with
                            | ValueSome receiver -> receiver = team.RosterIds[slot]
                            | ValueNone -> false)

                    let claimed = ValueOption.contains team.RosterIds[slot] claimant

                    if
                        pursuing
                        && not claimed
                        && frame.ContactState[slot].Status <> BodyContactStatus.BodyFalling
                    then
                        // He sets for the first moment the ball enters his reach below his head band: the boot,
                        // the thigh or the chest can cushion it there, and above it the ball is headed.
                        let ceiling =
                            BallFootContact.statureOf (MatchWorld.profileOf ctx.Ctx side slot)
                            * float ctx.Ctx.Config.Aerial.HeadBandLowRatio

                        let px = float frame.PosX[slot]
                        let py = float frame.PosY[slot]
                        let pvx = float frame.VelX[slot]
                        let pvy = float frame.VelY[slot]
                        let pz = float frame.PosZ[slot]
                        let mutable k = 0
                        let mutable meets = false

                        while not meets && k < pathLength do
                            let struct (bx, by, bz) = path[k]
                            let t = float k * dt
                            let dx = bx - (px + pvx * t)
                            let dy = by - (py + pvy * t)

                            meets <- dx * dx + dy * dy <= reachRadius * reachRadius && bz - pz <= ceiling

                            k <- k + 1

                        let meet = k - 1

                        let volleys =
                            meets
                            && meet >= 1
                            && slot <> 0
                            && world.State.Ball.PendingStrike.IsNone
                            && opponentBall ctx.Ctx ball struck side
                            && (let struct (bx, by, bz) = path[meet]
                                let gx = bx - float (MatchMath.ownGoalX side)
                                let clearRange = float ctx.Ctx.Config.Actions.FirstTimeClearanceRange

                                bz - pz <= float ctx.Ctx.Config.Ball.VolleyContactHeight
                                && gx * gx + by * by <= clearRange * clearRange
                                && MatchWorld.opponentsNear
                                    world
                                    side
                                    (bx * 1.0<meter>)
                                    (by * 1.0<meter>)
                                    (float ctx.Ctx.Config.Actions.FirstTimeClearancePressure) > 0)

                        if volleys then
                            let struct (bx, by, _) = path[meet]
                            let struct (ox, oy, _) = path[meet - 1]

                            rng <-
                                volleyClearance
                                    ctx
                                    rng
                                    world
                                    buffer
                                    side
                                    slot
                                    (world.State.Tick + meet * 1<subtick>)
                                    path[meet]
                                    ((bx - ox) / dt)
                                    ((by - oy) / dt)
                        elif meets && not (volleying ball team.RosterIds[slot]) then
                            ContactActionPlanner.prepare ctx world side slot ContactActionKind.ContactTrap ValueNone
                            |> ignore
        | _ -> ()

        rng

    let step: SystemStep =
        fun ctx rng world buffer ->
            let tick = world.State.Tick

            prepareChallenges ctx world
            let mutable r = prepareReceptions ctx rng world buffer

            match world.State.Ball.PendingStrike, MatchWorld.ballCarrier ctx.Ctx world with
            | None, ValueSome(struct (side, slot, _)) ->
                let team = MatchWorld.team world side

                if slot = 0 then
                    r <- GK.distribute ctx r world buffer side
                else
                    match team.PendingActions.TryGetValue slot with
                    // A decision reaches the body the tick after it is taken, as it would from a parallel mind.
                    | true, a when a.DecidedAt >= tick -> ()
                    | true, a when a.ExpiresAt >= tick ->
                        world.Observation.BeginAction (MatchWorld.profileOf ctx.Ctx side slot).Id

                        try
                            r <- executeDecision ctx r world buffer side slot a.Choice
                        finally
                            world.Observation.EndAction()

                        team.PendingActions.Remove slot |> ignore
                    | _ -> ()

            | _ -> ()

            r
