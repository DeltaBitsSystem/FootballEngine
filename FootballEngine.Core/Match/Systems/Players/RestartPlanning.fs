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

    /// Deterministic runner start delay in [0, RunnerStaggerMaxSeconds] so box attackers peel and dart at staggered
    /// human intervals during the taker's approach rather than launching on the exact same millisecond.
    let private runnerDelay (cfg: SetPieceConfig) (plan: RestartPlan) (PlayerId pid) : float =
        let (RestartId raw) = plan.Id
        let mutable z = raw ^^^ (uint64 (uint32 pid) * 0x9E3779B97F4A7C15UL)
        z <- (z ^^^ (z >>> 30)) * 0xBF58476D1CE4E5B9UL
        z <- (z ^^^ (z >>> 27)) * 0x94D049BB133111EBUL
        let u = float ((z ^^^ (z >>> 31)) >>> 11) / 9007199254740992.0
        u * float cfg.RunnerStaggerMaxSeconds

    /// Marker reaction lag after the marked runner starts: alert defenders with high Anticipation and Marking match
    /// the burst quickly, while less alert markers lose a split-second of separation.
    let private markerDelay (ctx: MatchContext) (side: ClubSide) (marker: PlayerId) : float =
        let cfg = ctx.Config.SetPiece
        let lo, hi = float cfg.MarkerReactionMinSeconds, float cfg.MarkerReactionMaxSeconds

        match MatchWorld.slotOf ctx side marker with
        | ValueSome slot ->
            let p = MatchWorld.profileOf ctx side slot
            let awareness = MatchMath.clamp01 ((float p.Anticipation + float p.Marking) / 200.0)
            hi - (hi - lo) * awareness
        | ValueNone -> (lo + hi) * 0.5

    /// Every player goes to his mark, and a runner leaves it for his run point on his staggered timing once the kick is
    /// authorized. The taker goes to the ball once he is authorized, and stays there until the strike: sent back to his
    /// mark he would be out of reach at contact and the kick would be cancelled over and over. Markers react to their
    /// runners after a natural anticipation lag so real box separation emerges while always respecting opponent laws.
    let private projectTargets
        (ctx: MatchContext)
        (world: World)
        (plan: RestartPlan)
        (authorized: bool)
        (authorizedElapsed: float)
        =
        let ball = world.State.Ball.Position
        let cfg = ctx.Config.SetPiece

        let staggered =
            plan.Kind = SetPieceKind.Corner
            || plan.Kind = SetPieceKind.FreeKick
            || plan.Kind = SetPieceKind.IndirectFreeKick

        for target in plan.Targets do
            if authorized && target.Player = plan.Executor then
                sendTo ctx world target.Side target.Player (float ball.X) (float ball.Y)
            else
                let followed =
                    match target.Role with
                    | RestartRole.Marker runner when authorized ->
                        let ready =
                            not staggered
                            || authorizedElapsed
                               >= runnerDelay cfg plan runner + markerDelay ctx target.Side target.Player

                        if ready then
                            match markPoint ctx world target runner with
                            | ValueSome p when target.Side <> plan.Side ->
                                ValueSome(SetPieceLayout.opponentMark cfg plan.Kind plan.Spot p)
                            | ValueSome p -> ValueSome p
                            | ValueNone -> ValueNone
                        else
                            ValueNone
                    | _ -> ValueNone

                let point =
                    match followed, target.Run with
                    | ValueSome p, _ -> p
                    // Sent early, a runner waits in his zone behind the line, alone and never on the mark the controller
                    // waits for. Only a throw-in runner checks to his point first: that is where he is thrown the ball.
                    | ValueNone, ValueSome run when
                        plan.Kind = SetPieceKind.ThrowIn
                        || (authorized
                            && (not staggered || authorizedElapsed >= runnerDelay cfg plan target.Player))
                        ->
                        run
                    | ValueNone, _ -> target.Position

                sendTo ctx world target.Side target.Player (float point.X) (float point.Y)

    /// While the ball of a corner or a crossed free kick is in the air the runners attack their points and the markers
    /// stay with them. Open play would send both back to their shape and leave the header to whoever was nearest.
    let private holdRuns (ctx: MatchContext) (world: World) (plan: RestartPlan) =
        for target in plan.Targets do
            if target.Player <> plan.Executor then
                match target.Role, target.Run with
                | RestartRole.Marker runner, _ ->
                    match markPoint ctx world target runner with
                    | ValueSome p -> sendTo ctx world target.Side target.Player (float p.X) (float p.Y)
                    | ValueNone -> ()
                | _, ValueSome run -> sendTo ctx world target.Side target.Player (float run.X) (float run.Y)
                | _ -> ()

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

        match data with
        | EventData.RestartPlanned plan ->
            for side, call in SetPieceLayout.routines ctx.Ctx world plan.Kind plan.Side plan.Spot do
                buffer.Events.Add
                    { Tick = world.State.Tick
                      Data = EventData.RoutineCalled(plan.Id, side, call) }
        | _ -> ()

    let step: SystemStep =
        fun ctx rng world buffer ->
            match world.State.Flow with
            | MatchFlow.Restart restart ->
                match restart.Phase, restart.Plan with
                | RestartPhase.Awarded, _ -> plan ctx world restart buffer
                | RestartPhase.Positioning, Some plan -> projectTargets ctx.Ctx world plan false 0.0
                | (RestartPhase.Authorized | RestartPhase.AwaitingContact), Some plan ->
                    let elapsed =
                        match restart.AuthorizedTick with
                        | Some since -> float (world.State.Tick - since) / float ctx.Clock.SubTicksPerSecond
                        | None -> 10.0

                    projectTargets ctx.Ctx world plan true elapsed
                | _ -> ()
            | MatchFlow.Live ->
                match world.Delivery with
                | ValueSome plan -> holdRuns ctx.Ctx world plan
                | ValueNone -> ()
            | _ -> ()

            rng
