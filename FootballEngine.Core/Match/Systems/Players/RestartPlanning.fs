namespace FootballEngine.Core.Match

open FootballEngine

/// Cognition half of a restart: it chooses the plan and sends players to their marks. It never writes
/// match flow; the plan reaches the state through RestartPlanned so the world side owns every transition.
module RestartPlanning =

    /// Sends a player toward `(x, y)` with the set-piece intent. Re-sent every tick of the restart, because open play
    /// may have overwritten the intent.
    let private sendTo (ctx: MatchContext) (world: World) (side: ClubSide) (player: PlayerId) (x: float) (y: float) =
        match MatchWorld.slotIndex ctx side player with
        | -1 -> ()
        | slot ->
            let frame = (MatchWorld.team world side).Frame
            frame.Intent.Kind.[slot] <- IntentCode.SetPieceRun
            frame.Intent.TargetX.[slot] <- float32 x
            frame.Intent.TargetY.[slot] <- float32 y
            frame.Intent.Phase.[slot] <- IntentPhase.Executing
            frame.Intent.ExitTrigger.[slot] <- ExitTrigger.None

    /// A marker stays goal-side of the runner he marks, so once the kick is authorized his point is the runner's current
    /// position moved toward the goal his side defends. Read every tick: the runner moves to his zone after the command.
    let private markPoint (ctx: MatchContext) (world: World) (target: RestartTarget) (runner: PlayerId) : Vec2 voption =
        let runnerSide = MatchWorld.oppOf target.Side

        match MatchWorld.slotIndex ctx runnerSide runner with
        | -1 -> ValueNone
        | slot ->
            let frame = (MatchWorld.team world runnerSide).Frame
            let x = float (MatchWorld.posX frame slot)
            let y = float (MatchWorld.posY frame slot)
            let dx = float (MatchMath.ownGoalX target.Side) - x
            let dy = -y
            let len = sqrt (dx * dx + dy * dy)
            let depth = float ctx.Config.SetPiece.Layout.MarkerGoalSideDepth

            if len < 1e-6 then
                ValueSome(SetPieceLayout.clampPoint x y)
            else
                ValueSome(SetPieceLayout.clampPoint (x + dx / len * depth) (y + dy / len * depth))

    /// Every player goes to his mark, and a runner attacks his run point while the kick is in flight. The taker goes
    /// to the ball once he is authorized, and stays there until the strike: sent back to his mark he would be out of
    /// reach at contact and the kick would be cancelled over and over. Markers follow their runners once the kick is
    /// authorized, so a runner moving to his zone is still marked goal-side, but never from inside the distance the
    /// law keeps opponents at until the ball is in play.
    let private projectTargets (ctx: MatchContext) (world: World) (plan: RestartPlan) (authorized: bool) =
        let ball = world.State.Ball.Position

        for target in plan.Targets do
            if authorized && target.Player = plan.Executor then
                sendTo ctx world target.Side target.Player (float ball.X) (float ball.Y)
            else
                let followed =
                    match target.Role with
                    | RestartRole.Marker runner when authorized && target.Side <> plan.Side ->
                        match markPoint ctx world target runner with
                        | ValueSome p ->
                            ValueSome(SetPieceLayout.opponentMark ctx.Config.SetPiece plan.Kind plan.Spot p)
                        | ValueNone -> ValueNone
                    | RestartRole.Marker runner when authorized -> markPoint ctx world target runner
                    | _ -> ValueNone

                let point =
                    match followed, target.Run with
                    | ValueSome p, _ -> p
                    | ValueNone, ValueSome run -> run
                    | ValueNone, ValueNone -> target.Position

                sendTo ctx world target.Side target.Player (float point.X) (float point.Y)

    /// The wall of a direct free kick jumps on the first live tick after the strike. Only the wall is sent up: a ball
    /// the body contact path cannot reach is still not blocked.
    let private jumpWall (ctx: MatchContext) (world: World) =
        for side, player in world.WallJumpers do
            match MatchWorld.slotIndex ctx side player with
            | -1 -> ()
            | slot ->
                let frame = (MatchWorld.team world side).Frame

                if MatchWorld.isActive frame slot then
                    frame.JumpRequested.[slot] <- true

        world.WallJumpers <- Array.empty

    let private plan (ctx: SystemContext) (world: World) (restart: RestartState) (buffer: EventBuffer) =
        let data =
            match
                RestartPlanner.plan
                    ctx.Ctx
                    world
                    restart.Id
                    restart.Cause
                    restart.Kind
                    restart.Side
                    restart.Spot.X
                    restart.Spot.Y
                    restart.AwardTick
            with
            | Ok plan -> EventData.RestartPlanned plan
            | Error _ -> EventData.RestartPlanChanged(restart.Id, RestartPlanChangeReason.PlanningFailed)

        buffer.Events.Add { Tick = world.State.Tick; Data = data }

    let step: SystemStep =
        fun ctx rng world buffer ->
            match world.State.Flow with
            | MatchFlow.Restart restart ->
                match restart.Phase, restart.Plan with
                | RestartPhase.Awarded, _ -> plan ctx world restart buffer
                | RestartPhase.Positioning, Some plan -> projectTargets ctx.Ctx world plan false
                | RestartPhase.Authorized, Some plan -> projectTargets ctx.Ctx world plan true
                | RestartPhase.AwaitingContact, Some plan -> projectTargets ctx.Ctx world plan true
                | _ -> ()
            | MatchFlow.Live -> jumpWall ctx.Ctx world
            | _ -> ()

            rng
