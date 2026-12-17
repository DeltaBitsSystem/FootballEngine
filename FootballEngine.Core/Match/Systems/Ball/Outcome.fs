namespace FootballEngine.Core.Match

open FootballEngine

/// A shot remains unresolved until its actual path is saved, scored, or leaves play.
module BallOutcome =

    let private emit (world: World) tick (buffer: EventBuffer) data =
        let event = { Tick = tick; Data = data }
        buffer.Events.Add event

        if world.Observation.Enabled then
            world.State.Ball.Impulse
            |> Option.iter (fun impulse -> world.Observation.Associate(event, ActionCause impulse.ActionId))

    let private emitSetPiece world tick buffer kind side =
        emit world tick buffer (EventData.SetPiece(kind, side))

    let private goalLineDefender (x: float<meter>) : ClubSide =
        if x > 0.0<meter> then ClubSide.Away else ClubSide.Home

    let private isInGoal (position: Vec3) : bool = BallPhysics.withinGoalFrame position

    let private isGoalkeeper (ctx: MatchContext) player =
        match MatchWorld.sideOfPlayer ctx player with
        | ValueSome side ->
            MatchWorld.slotOf ctx side player
            |> ValueOption.exists (fun slot -> (MatchWorld.profileOf ctx side slot).IsGK)
        | ValueNone -> false

    /// A shot still on its way in is the shooter's goal even off the keeper or a defender, as the scorers' convention
    /// has it: their touch did not make it a goal. A team-mate who redirected it scored it himself.
    let private shotScorer (ctx: SystemContext) (world: World) shooter =
        match world.State.Ball.LastTouch with
        | Some toucher when MatchWorld.sideOfPlayer ctx.Ctx toucher = MatchWorld.sideOfPlayer ctx.Ctx shooter -> toucher
        | _ -> shooter

    let private shotExitResult (ctx: SystemContext) (world: World) shooter defendingSide =
        match world.State.Ball.LastTouch with
        | Some player when
            ValueOption.contains defendingSide (MatchWorld.sideOfPlayer ctx.Ctx player)
            && isGoalkeeper ctx.Ctx player
            ->
            ShotResult.OnTarget true, Some player
        | Some _ when ValueOption.contains defendingSide (MatchWorld.lastTouchSide ctx.Ctx world) ->
            ShotResult.Blocked, None
        | _ -> ShotResult.OffTarget, None

    let private emitShotExit ctx world tick buffer shooter speed xG x y defendingSide =
        let result, keeper = shotExitResult ctx world shooter defendingSide
        emit world tick buffer (EventData.Shot(shooter, result, xG, speed, x, y))

        keeper
        |> Option.iter (fun gk -> emit world tick buffer (EventData.Save(gk, shooter)))

    let private finishBall (world: World) stopVelocity =
        MatchWorld.updateBall world (fun ball ->
            { ball with
                Control = BallControl.Free
                Trajectory = None
                ArrivalGate = None
                PendingStrike = None
                Impulse = None
                StationarySince = None
                GKHoldSince = None
                Position =
                    if stopVelocity then
                        { ball.Position with
                            Vx = 0.0<meterPerSecond>
                            Vy = 0.0<meterPerSecond>
                            Vz = 0.0<meterPerSecond> }
                    else
                        ball.Position })

    /// The ball keeps its velocity so it carries into the net during the goal pause; the kickoff places it again.
    let private resolveGoal (world: World) tick buffer scorer xG scoringSide =
        emit world tick buffer (EventData.Goal(scoringSide, Some scorer, None, xG))
        emit world tick buffer (EventData.MomentumShift scoringSide)

        world.State <-
            { world.State with
                Momentum = world.State.Momentum + (if scoringSide = ClubSide.Home then 0.35 else -0.35) }

        finishBall world false

    /// Law 13.1: a goal straight from an indirect free kick does not count while no other player has touched the
    /// ball since the kick.
    let private isStraightFromIndirect (world: World) : bool =
        world.State.Ball.LastStrike = Some(StrikeKind.Restart SetPieceKind.IndirectFreeKick)

    /// The denied goal restarts the game: a corner for the other side when the kicker put it into his own goal,
    /// otherwise a goal kick for the side defending the goal.
    let private restartIndirectGoalDenied
        (ctx: SystemContext)
        (world: World)
        (tick: int<subtick>)
        (buffer: EventBuffer)
        (scoringSide: ClubSide)
        : unit =
        let defenderSide = MatchWorld.oppOf scoringSide

        match MatchWorld.lastTouchSide ctx.Ctx world with
        | ValueSome kicker when kicker = defenderSide -> emitSetPiece world tick buffer SetPieceKind.Corner scoringSide
        | _ -> emitSetPiece world tick buffer SetPieceKind.GoalKick defenderSide

        finishBall world true

    let private resolveShot
        (ctx: SystemContext)
        (world: World)
        (tick: int<subtick>)
        (buffer: EventBuffer)
        (shooter: PlayerId)
        (speed: float<meterPerSecond>)
        (xG: float)
        (crossing: GoalCrossing)
        : unit =
        let scoringSide = crossing.Side
        let defenderSide = MatchWorld.oppOf scoringSide
        let x, y = crossing.Position.X, crossing.Position.Y

        if isInGoal crossing.Position && isStraightFromIndirect world then
            emit world tick buffer (EventData.Shot(shooter, ShotResult.OnTarget false, xG, speed, x, y))
            restartIndirectGoalDenied ctx world tick buffer scoringSide
        elif isInGoal crossing.Position then
            emit world tick buffer (EventData.Shot(shooter, ShotResult.OnTarget false, xG, speed, x, y))
            resolveGoal world tick buffer (shotScorer ctx world shooter) xG scoringSide
        else
            emitShotExit ctx world tick buffer shooter speed xG x y defenderSide

            if ValueOption.contains defenderSide (MatchWorld.lastTouchSide ctx.Ctx world) then
                emitSetPiece world tick buffer SetPieceKind.Corner scoringSide
            else
                emitSetPiece world tick buffer SetPieceKind.GoalKick defenderSide

            finishBall world true

    /// A line crossing ends the live path; the last physical touch owns its restart.
    let private handleOutOfBounds
        (ctx: SystemContext)
        (world: World)
        (tick: int<subtick>)
        (buffer: EventBuffer)
        : bool =
        let ball = world.State.Ball
        let px, py = ball.Position.X, ball.Position.Y
        // Law 9.1: the ball is out only once wholly over the line. The goal test in goalCrossing uses the same
        // plane, so a ball that can still score is never ruled out first.
        let radius = float ctx.Ctx.Config.Ball.Radius
        let outX = abs (float px) > float Pitch.HalfLength + radius
        let outY = abs (float py) > float Pitch.HalfWidth + radius

        // A thrower's ball is in play by law only once released; it cannot leave the pitch while he holds it.
        if MatchWorld.holdsThrow ball || (not outX && not outY) then
            false
        else
            let lastSide = MatchWorld.lastTouchSide ctx.Ctx world
            let attackingSide = lastSide |> ValueOption.defaultValue ClubSide.Home

            match ball.Trajectory with
            | Some(TrajectoryIntent.Struck(shooter, speed, _, xG)) ->
                let shooterSide =
                    MatchWorld.sideOfPlayer ctx.Ctx shooter
                    |> ValueOption.defaultValue ClubSide.Home

                emitShotExit ctx world tick buffer shooter speed xG px py (MatchWorld.oppOf shooterSide)
            | _ -> ()

            if outX then
                let defender = goalLineDefender px

                if ValueOption.contains defender lastSide then
                    emitSetPiece world tick buffer SetPieceKind.Corner (MatchWorld.oppOf defender)
                else
                    emitSetPiece world tick buffer SetPieceKind.GoalKick defender
            else
                emitSetPiece world tick buffer SetPieceKind.ThrowIn (MatchWorld.oppOf attackingSide)

            MatchWorld.updateBall world (fun current ->
                { current with
                    Control = BallControl.Free
                    Trajectory = None
                    ArrivalGate = None
                    PendingStrike = None
                    LastTouch = None
                    LastStrike = None
                    StationarySince = None
                    Impulse = None
                    Position =
                        { current.Position with
                            Vx = 0.0<meterPerSecond>
                            Vy = 0.0<meterPerSecond>
                            Vz = 0.0<meterPerSecond> } })

            true

    /// Law 10.3: a shootout kick is decided once the ball is in the goal, out of play, held by the goalkeeper, going
    /// away from the goal or dead. It never scores in the match and never awards a restart.
    let private resolveAttempt
        (ctx: SystemContext)
        (world: World)
        (tick: int<subtick>)
        (buffer: EventBuffer)
        (attempt: ShootoutAttempt)
        (previous: Spatial)
        =
        let cfg = ctx.Ctx.Config.Match
        let ball = world.State.Ball
        let p = ball.Position
        let radius = float ctx.Ctx.Config.Ball.Radius
        let dir = MatchMath.goalDirection attempt.Side

        let elapsed = float (tick - attempt.Since) / float ctx.Clock.SubTicksPerSecond

        // Only a ball held is over: a keeper merely set to receive it can still be beaten.
        let keeperHolds =
            match ball.Control with
            | BallControl.Controlled(side, _) -> side <> attempt.Side
            | _ -> false

        let verdict =
            match BallPhysics.goalCrossing ctx.Ctx.Config.Ball.Radius previous p with
            | Some crossing -> ValueSome(isInGoal crossing.Position)
            | None ->
                let outX = abs (float p.X) > float Pitch.HalfLength + radius
                let outY = abs (float p.Y) > float Pitch.HalfWidth + radius
                let vx, vy, vz = float p.Vx, float p.Vy, float p.Vz
                let speed = sqrt (vx * vx + vy * vy + vz * vz)

                if outX || outY || keeperHolds then
                    ValueSome false
                // The strike tick itself may still carry the run-up's ball state; the verdict waits one tick.
                elif tick > attempt.Since && (vx * dir <= 0.0 || speed < float cfg.ShootoutDeadSpeed) then
                    ValueSome false
                elif elapsed > float cfg.ShootoutAttemptTimeout then
                    ValueSome false
                else
                    ValueNone

        match verdict with
        | ValueSome scored -> emit world tick buffer (EventData.ShootoutKick(attempt.Side, attempt.Taker, scored))
        | ValueNone -> ()

    let step: SystemStep =
        fun ctx rng world buffer ->
            let tick = world.State.Tick
            let ball = world.State.Ball
            let firstEvent = buffer.Events.Count
            let mutable shotCrossed = false

            match ball.FrameContact with
            | ValueSome contact when contact.Tick = tick && contact.Part <> GoalFramePart.Net ->
                emit
                    world
                    tick
                    buffer
                    (EventData.Woodwork(
                        contact.Goal,
                        contact.Part,
                        contact.Position.X,
                        contact.Position.Y,
                        contact.Position.Z
                    ))
            | _ -> ()

            let dt = float (SimulationClock.dt ctx.Clock)

            let inferredPrevious =
                { ball.Position with
                    X = (float ball.Position.X - float ball.Position.Vx * dt) * 1.0<meter>
                    Y = (float ball.Position.Y - float ball.Position.Vy * dt) * 1.0<meter>
                    Z = max 0.0 (float ball.Position.Z - float ball.Position.Vz * dt) * 1.0<meter> }

            let previous = ball.PreviousPosition |> ValueOption.defaultValue inferredPrevious

            match world.State.Shootout.InFlight with
            | ValueSome attempt -> resolveAttempt ctx world tick buffer attempt previous
            | ValueNone ->
                match BallPhysics.goalCrossing ctx.Ctx.Config.Ball.Radius previous ball.Position with
                | Some crossing ->
                    match ball.Trajectory with
                    | Some(TrajectoryIntent.Struck(shooter, speed, _, xG)) ->
                        shotCrossed <- true
                        resolveShot ctx world tick buffer shooter speed xG crossing
                    | _ when isInGoal crossing.Position && isStraightFromIndirect world ->
                        shotCrossed <- true
                        restartIndirectGoalDenied ctx world tick buffer crossing.Side
                    | _ when isInGoal crossing.Position ->
                        // The Laws score any ball wholly over the line inside the frame: headers, deflections and
                        // own goals count as much as shots. With no shot on its way, whoever touched it last put it
                        // in, a defender included.
                        match ball.LastTouch with
                        | Some toucher ->
                            shotCrossed <- true

                            // A team-mate's poke, header or deflection that goes in is his shot on target, as the
                            // scorers count it; a defender's is an own goal and no shot at all.
                            if ValueOption.contains crossing.Side (MatchWorld.sideOfPlayer ctx.Ctx toucher) then
                                let speed =
                                    MatchMath.speedOf ball.Position.Vx ball.Position.Vy * 1.0<meterPerSecond>

                                emit
                                    world
                                    tick
                                    buffer
                                    (EventData.Shot(
                                        toucher,
                                        ShotResult.OnTarget false,
                                        0.0,
                                        speed,
                                        crossing.Position.X,
                                        crossing.Position.Y
                                    ))

                            resolveGoal world tick buffer toucher 0.0 crossing.Side
                        | None -> ()
                    | _ -> ()
                | None -> ()

                let exited =
                    if shotCrossed then
                        true
                    else
                        handleOutOfBounds ctx world tick buffer

                if not shotCrossed && not exited then
                    match world.State.Ball.Trajectory, world.State.Ball.StationarySince with
                    | Some(TrajectoryIntent.Struck(shooter, speed, _, xG)), Some _ ->
                        let shooterSide =
                            MatchWorld.sideOfPlayer ctx.Ctx shooter
                            |> ValueOption.defaultValue ClubSide.Home

                        emitShotExit
                            ctx
                            world
                            tick
                            buffer
                            shooter
                            speed
                            xG
                            world.State.Ball.Position.X
                            world.State.Ball.Position.Y
                            (MatchWorld.oppOf shooterSide)

                        finishBall world false
                    | _ -> ()

            if world.Observation.Enabled then
                match ball.Impulse with
                | Some impulse ->
                    for index = firstEvent to buffer.Events.Count - 1 do
                        world.Observation.AssociateDefault(buffer.Events[index], ActionCause impulse.ActionId)
                | None -> ()

            rng
