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

            let distance, r1 =
                Rng.uniform (float actions.FootClearanceMinDistance) (float actions.FootClearanceMaxDistance) rng

            let arrival, r2 =
                Rng.uniform (float actions.FootClearanceArrivalMin) (float actions.FootClearanceArrivalMax) r1

            let speed, r3 =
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
                        let engaging = intent = IntentCode.Press || intent = IntentCode.Recover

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
                                    float movement.SprintSpeed * (0.5 + 0.006 * float profile.Pace)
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

                                    along > 0.0
                                    && along < 1.0
                                    && sqrt (ox * ox + oy * oy) < float config.TackleBodyClearance
                                | _ -> false

                            // Only a player sent to engage goes in while the ball is at the carrier's boot; a containing or
                            // retreating one waits for the touch that leaves it nearer him, since diving in is a trip.
                            let exposed =
                                engaging
                                || match ownerSlot with
                                   | carrier when carrier >= 0 ->
                                       let cx = float ball.X - float ownerFrame.PosX[carrier]
                                       let cy = float ball.Y - float ownerFrame.PosY[carrier]
                                       distanceSquared < cx * cx + cy * cy
                                   | _ -> true

                            let kind =
                                if not exposed then
                                    ValueNone
                                elif distanceSquared <= reach * reach && not (shielded preparation) then
                                    ValueSome ContactActionKind.ContactStandingTackle
                                elif
                                    intent = IntentCode.Recover
                                    && escaping
                                    && distanceSquared <= slideReach * slideReach
                                    && not (shielded slidePreparation)
                                then
                                    ValueSome ContactActionKind.ContactSlidingTackle
                                else
                                    ValueNone

                            match kind with
                            | ValueSome kind ->
                                ContactActionPlanner.prepare ctx world side slot kind (Some ownerId) |> ignore
                            | ValueNone -> ()
        | _ -> ()

    let private prepareReceptions (ctx: SystemContext) (world: World) =
        let ball = world.State.Ball
        let cfg = ctx.Ctx.Config.ContactAction

        let horizon =
            float (cfg.TrapPreparation + cfg.CommittedDuration)
            / float ctx.Clock.SubTicksPerSecond

        let intendedReceiver =
            match ball.Trajectory with
            | Some(TrajectoryIntent.Aimed(_, receiver, _)) -> ValueSome receiver
            | _ -> ValueNone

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
            for side in MatchWorld.sides do
                let team = MatchWorld.team world side
                let frame = team.Frame

                for slot in MatchWorld.activeSlots frame do
                    let intent = frame.SteerIntent.Kind[slot]
                    // The player a pass is aimed at expects it whatever his current run, so he sets to receive it too.
                    let pursuing =
                        intent = IntentCode.Recover
                        || intent = IntentCode.Press
                        || intent = IntentCode.ExecuteRun
                        || (match intendedReceiver with
                            | ValueSome receiver -> receiver = team.RosterIds[slot]
                            | ValueNone -> false)

                    let claimed = claimant = ValueSome team.RosterIds[slot]

                    if
                        pursuing
                        && not claimed
                        && frame.ContactState[slot].Status <> BodyContactStatus.BodyFalling
                    then
                        let dx = float ball.Position.X - float frame.PosX[slot]
                        let dy = float ball.Position.Y - float frame.PosY[slot]
                        let vx = float ball.Position.Vx - float frame.VelX[slot]
                        let vy = float ball.Position.Vy - float frame.VelY[slot]
                        let speedSquared = vx * vx + vy * vy

                        let approach =
                            if speedSquared > 1e-9 then
                                -(dx * vx + dy * vy) / speedSquared
                            else
                                0.0

                        let closestAt = MatchMath.clamp 0.0 horizon approach
                        let closestX, closestY = dx + vx * closestAt, dy + vy * closestAt
                        let height = float ball.Position.Z + float ball.Position.Vz * closestAt

                        // A ball that comes closest after the horizon is set for on a later pass: clamping it to the
                        // horizon armed the trap early, and the boot was recovering when the ball rolled by.
                        if
                            approach <= horizon
                            && closestX * closestX + closestY * closestY <= float cfg.FootReach ** 2.0
                            && abs (height - float frame.PosZ[slot])
                               <= float ctx.Ctx.Config.Ball.FootContactHeight
                        then
                            ContactActionPlanner.prepare ctx world side slot ContactActionKind.ContactTrap None
                            |> ignore
        | _ -> ()

    let step: SystemStep =
        fun ctx rng world buffer ->
            let tick = world.State.Tick
            let mutable r = rng

            prepareChallenges ctx world
            prepareReceptions ctx world

            match world.State.Ball.PendingStrike, MatchWorld.ballCarrier ctx.Ctx world with
            | None, ValueSome(struct (side, slot, _)) ->
                let team = MatchWorld.team world side
                let frame = team.Frame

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
