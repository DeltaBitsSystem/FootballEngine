namespace FootballEngine.Core.Match

/// Steering turns intents into motion with the behaviours a player needs to
/// look alive: arrive (decelerate into the target instead of overshooting),
/// separation (never stack on a teammate), fatigue scaling (tired legs run
/// slower) and smoothing (no teleporting direction changes). Velocity is
/// written back to the frame because other systems — carries, perception —
/// read it.
module PlayerSteering =

    /// Set-piece positioning is uncontested, so a run turns aside from the nearest body ahead of it instead of
    /// pressing into it; contact resolution alone left two players walking into each other frozen chest to chest.
    /// Turning away from the side the body stands on, and to the right when it is dead ahead, means two players
    /// meeting head-on pass each other rather than mirroring each other's step.
    let private sidestep (ctx: MatchContext) (world: World) (side: ClubSide) (slot: int) (ux: float) (uy: float) =
        let frame = (MatchWorld.team world side).Frame
        let px = float frame.PosX.[slot]
        let py = float frame.PosY.[slot]
        let radius = float ctx.Config.Movement.SetPieceAvoidRadius
        let mutable nearest = radius * radius
        let mutable lateral = 0.0
        let mutable bodyX = 0.0
        let mutable bodyY = 0.0
        let mutable found = false

        for otherSide in MatchWorld.sides do
            let other = (MatchWorld.team world otherSide).Frame

            for o in MatchWorld.activeSlots other do
                if otherSide <> side || o <> slot then
                    let ox = float other.PosX.[o] - px
                    let oy = float other.PosY.[o] - py
                    let d2 = ox * ox + oy * oy
                    let ahead = ox * ux + oy * uy

                    if ahead > 0.0 && d2 < nearest then
                        nearest <- d2
                        lateral <- ox * -uy + oy * ux
                        let d = sqrt d2
                        bodyX <- if d > 1e-9 then ox / d else 0.0
                        bodyY <- if d > 1e-9 then oy / d else 0.0
                        found <- true

        if not found then
            ux, uy
        else
            // Positive lateral means the body is on the left, so the run bends right, and vice versa.
            let turn =
                if lateral > 0.0 then -1.0
                else if lateral < 0.0 then 1.0
                else -1.0

            let bend turn =
                let sx, sy = ux - uy * turn, uy + ux * turn
                let n = sqrt (sx * sx + sy * sy)
                sx / n, sy / n

            // A bend that steps off the pitch is held at the line by the boundary, so it is never taken: the other
            // bend is tried, and then each bend slid along the line. A fallback must not head more into the body
            // than the straight run does, or a player boxed in at a corner by the thrower pushes into him and
            // friction pins him there until the restart gives up waiting.
            let onPitch (dx, dy) =
                abs (py + dy * radius) <= float Pitch.HalfWidth
                && abs (px + dx * radius) <= float Pitch.HalfLength

            let slide (dx, dy) =
                let dx =
                    if abs (px + dx * radius) > float Pitch.HalfLength then
                        0.0
                    else
                        dx

                let dy =
                    if abs (py + dy * radius) > float Pitch.HalfWidth then
                        0.0
                    else
                        dy

                let n = sqrt (dx * dx + dy * dy)
                if n < 1e-9 then 0.0, 0.0 else dx / n, dy / n

            let toward (dx, dy) = dx * bodyX + dy * bodyY
            let straight = toward (ux, uy)
            let first, second = bend turn, bend -turn

            if onPitch first then
                first
            else
                [ second; slide first; slide second ]
                |> List.tryFind (fun c -> c <> (0.0, 0.0) && onPitch c && toward c <= straight)
                |> Option.defaultValue first

    /// A target on top of a player lying on the pitch is moved to the edge of his clearance on the player's own side,
    /// so nobody stands on a fallen body, nor walks across it to a target beyond.
    let private clearOfDowned (ctx: MatchContext) (world: World) (side: ClubSide) (slot: int) (tx: float) (ty: float) =
        let radius = float ctx.Config.Movement.DownedBodyClearance
        let own = (MatchWorld.team world side).Frame
        let px = float own.PosX.[slot]
        let py = float own.PosY.[slot]
        let mutable x = tx
        let mutable y = ty

        for otherSide in MatchWorld.sides do
            let other = (MatchWorld.team world otherSide).Frame

            for o in MatchWorld.activeSlots other do
                if
                    (otherSide <> side || o <> slot)
                    && other.ContactState.[o].Status = BodyContactStatus.BodyFalling
                then
                    let bx = float other.PosX.[o]
                    let by = float other.PosY.[o]
                    let ox = x - bx
                    let oy = y - by

                    let sx0 = px - bx
                    let sy0 = py - by
                    let px2 = sx0 * sx0 + sy0 * sy0
                    // The nearest point to the body on the way to the target: a path through the body is turned
                    // round its side instead.
                    let wx = x - px
                    let wy = y - py
                    let w2 = wx * wx + wy * wy

                    let along =
                        if w2 > 1e-9 then
                            MatchMath.clamp 0.0 1.0 (-(sx0 * wx + sy0 * wy) / w2)
                        else
                            0.0

                    let cx = sx0 + wx * along
                    let cy = sy0 + wy * along
                    let c2 = cx * cx + cy * cy

                    if px2 >= radius * radius && along > 0.0 && along < 1.0 && c2 < radius * radius then
                        let c = sqrt c2

                        let ux, uy =
                            if c > 1e-3 then
                                cx / c, cy / c
                            else
                                let w = sqrt w2
                                -wy / w, wx / w

                        x <- bx + ux * radius * 1.1
                        y <- by + uy * radius * 1.1
                    elif ox * ox + oy * oy < radius * radius || px2 < radius * radius then
                        let sx = px - bx
                        let sy = py - by
                        let n = sqrt (sx * sx + sy * sy)

                        // A player exactly on the body has no side of his own; the target's side is the way out.
                        let ux, uy =
                            if n > 1e-3 then
                                sx / n, sy / n
                            else
                                let d = sqrt (ox * ox + oy * oy)
                                if d > 1e-3 then ox / d, oy / d else 1.0, 0.0

                        x <- bx + ux * radius
                        y <- by + uy * radius

        struct (x, y)

    let private stepPlayer
        (ctx: MatchContext)
        (clock: SimulationClock)
        (world: World)
        (side: ClubSide)
        (slot: int)
        (tick: int<subtick>)
        : unit =
        let team = MatchWorld.team world side
        let frame = team.Frame
        let cfg = ctx.Config.Movement

        let tx, ty, activeIntent =
            match frame.SteerIntent.Kind.[slot] with
            | IntentCode.None -> float frame.SteerShapeX.[slot], float frame.SteerShapeY.[slot], false
            | kind when IntentCode.isContinuous kind ->
                float frame.SteerIntent.TargetX.[slot], float frame.SteerIntent.TargetY.[slot], true
            | _ ->
                if tick <= frame.SteerIntent.CommittedUntil.[slot] then
                    float frame.SteerIntent.TargetX.[slot], float frame.SteerIntent.TargetY.[slot], true
                else
                    frame.SteerExit.[slot] <- ExitTrigger.Expired
                    float frame.SteerShapeX.[slot], float frame.SteerShapeY.[slot], false

        let struct (tx, ty) = clearOfDowned ctx world side slot tx ty
        let px = float frame.PosX.[slot]
        let py = float frame.PosY.[slot]

        let restartExecutor =
            match world.State.Flow with
            | MatchFlow.Restart { Plan = Some plan; Phase = phase } when
                plan.Side = side
                && (phase = RestartPhase.Positioning || phase = RestartPhase.Authorized)
                ->
                plan.Executor = team.RosterIds.[slot]
            | _ -> false

        // Only around a mark the laws leave open: a kick-off holds each side in its half, a penalty and a goal kick
        // keep players out of the area, and a dropped ball has one player at it.
        let swaying =
            match world.State.Flow with
            | MatchFlow.Restart { Plan = Some plan; Phase = phase } ->
                (phase = RestartPhase.Positioning || phase = RestartPhase.Authorized)
                && (match plan.Kind with
                    | SetPieceKind.ThrowIn
                    | SetPieceKind.Corner
                    | SetPieceKind.FreeKick
                    | SetPieceKind.IndirectFreeKick -> true
                    | _ -> false)
                && not restartExecutor
                && frame.SteerIntent.Kind.[slot] = IntentCode.SetPieceRun
                && (tx - px) * (tx - px) + (ty - py) * (ty - py) < float cfg.SetPieceIdleSway ** 2.0 * 4.0
            | _ -> false

        // The sway is tangential to the ball, so it can only take a player further from the kick, never closer.
        let tx, ty =
            if swaying then
                let ballX = float world.State.Ball.Position.X
                let ballY = float world.State.Ball.Position.Y
                let rx = tx - ballX
                let ry = ty - ballY
                let r = sqrt (rx * rx + ry * ry)

                if r > 1.0 then
                    let seconds = float tick / float clock.SubTicksPerSecond

                    let phase =
                        2.0 * System.Math.PI * seconds / float cfg.SetPieceIdlePeriod
                        + float slot * 1.7
                        + (if side = ClubSide.Home then 0.0 else 0.9)

                    let offset = float cfg.SetPieceIdleSway * sin phase
                    tx - ry / r * offset, ty + rx / r * offset
                else
                    tx, ty
            else
                tx, ty

        frame.TargetFacing.[slot] <-
            let targetDx = tx - px
            let targetDy = ty - py

            if targetDx * targetDx + targetDy * targetDy > float cfg.FacingIntentDistance ** 2.0 then
                float32 (atan2 targetDy targetDx)
            else
                // Small shape corrections must not turn an otherwise settled player away from play.
                let ballDx, ballDy =
                    float world.State.Ball.Position.X - px, float world.State.Ball.Position.Y - py

                if ballDx * ballDx + ballDy * ballDy > float cfg.FacingIntentDistance ** 2.0 then
                    float32 (atan2 ballDy ballDx)
                else
                    frame.BodyFacing.[slot]

        let dx = tx - px
        let dy = ty - py
        let dist = sqrt (dx * dx + dy * dy)

        if dist > 0.05 then
            let cond = float frame.Condition.[slot]

            // Fatigue scales the whole desired speed: an exhausted player is
            // not just slower — his movement range shrinks with his condition.
            let fatigue = 1.0 - (1.0 - cond) * float cfg.FatigueSpeedDecay

            let phaseBoost =
                match team.Latched.OurPhase with
                | PhaseKind.Attacking -> 0.25
                | PhaseKind.TransitionAttack -> 0.35
                | PhaseKind.Defending -> 0.1
                | PhaseKind.TransitionDefend -> 0.2

            let speedMult =
                let transition = team.Latched.InTransition

                match frame.SteerIntent.Kind.[slot] with
                // The man on the ball must keep pace with the carrier or the carrier simply runs past his path.
                | IntentCode.Contain -> 1.0
                | IntentCode.Cover when transition -> ctx.Config.DefensiveTransition.CoverEffort
                | IntentCode.Mark when transition -> ctx.Config.DefensiveTransition.ScreenEffort
                | IntentCode.Regroup when transition -> ctx.Config.DefensiveTransition.RecoveryEffort
                | IntentCode.BallCarry -> cfg.CarryEffort
                | IntentCode.ExecuteRun
                | IntentCode.Press
                | IntentCode.SetPieceRun -> 1.0
                | _ -> phaseBoost

            let desiredSpeed =
                (float cfg.JogSpeed + (float cfg.SprintSpeed - float cfg.JogSpeed) * speedMult)
                * fatigue

            // Arrive behaviour: inside the reactive radius the player eases
            // into the target, so he stops instead of oscillating around it.
            let speed =
                if dist < float cfg.ReactiveRadius then
                    desiredSpeed * (dist / float cfg.ReactiveRadius)
                else
                    desiredSpeed

            let ux, uy =
                if frame.SteerIntent.Kind.[slot] = IntentCode.SetPieceRun then
                    sidestep ctx world side slot (dx / dist) (dy / dist)
                else
                    dx / dist, dy / dist

            frame.TargetVelX.[slot] <- float32 (ux * speed)
            frame.TargetVelY.[slot] <- float32 (uy * speed)
        else
            frame.TargetVelX.[slot] <- 0.0f
            frame.TargetVelY.[slot] <- 0.0f

        if
            dist < 1.0
            && activeIntent
            && not (IntentCode.isContinuous frame.SteerIntent.Kind.[slot])
        then
            frame.SteerExit.[slot] <- ExitTrigger.ReachedTarget

    let private decayCondition
        (ctx: MatchContext)
        (clock: SimulationClock)
        (world: World)
        (tick: int<subtick>)
        (buffer: EventBuffer)
        : unit =
        let dt = float (SimulationClock.dt clock)
        let cfg = ctx.Config.Movement
        let signal = cfg.FatigueSignalCondition
        let decay = float cfg.ConditionDecayPerSecond * dt
        let recover = float cfg.RecoveryPerSecond * dt

        let ticking =
            world.State.Clock.Tick > 0<subtick>
            && world.State.Clock.Phase <> ClockPhase.HalfTime

        for side in MatchWorld.sides do
            let team = MatchWorld.team world side
            let frame = team.Frame

            for slot in MatchWorld.activeSlots frame do
                let c = float frame.Condition.[slot]

                if ticking then
                    // Tiredness follows effort: condition decays by actual
                    // running speed, and stops (halftime) recover it.
                    let running =
                        sqrt (
                            float frame.VelX.[slot] * float frame.VelX.[slot]
                            + float frame.VelY.[slot] * float frame.VelY.[slot]
                        )
                        / 8.0
                        |> MatchMath.clamp 0.2 1.0

                    let stored = float32 (MatchMath.clamp01 (c - decay * running))
                    let next = float stored
                    frame.Condition.[slot] <- stored

                    // Reported on the crossing, not while below, so the record says when he was spent. The crossing is
                    // read from the stored single, or a value rounded back up over the signal crosses it again.
                    if c >= signal && next < signal then
                        buffer.Events.Add
                            { Tick = tick
                              Data = EventData.ConditionCritical(side, team.RosterIds[slot], int (round (next * 100.0))) }
                elif c < 1.0 then
                    frame.Condition.[slot] <- float32 (min 1.0 (c + recover))

    let step: SystemStep =
        fun ctx rng world buffer ->
            let tick = world.State.Tick

            for side in MatchWorld.sides do
                let frame = (MatchWorld.team world side).Frame

                for slot in MatchWorld.activeSlots frame do
                    stepPlayer ctx.Ctx ctx.Clock world side slot tick

            decayCondition ctx.Ctx ctx.Clock world tick buffer
            rng
