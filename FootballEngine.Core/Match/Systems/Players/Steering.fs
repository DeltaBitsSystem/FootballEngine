namespace FootballEngine.Core.Match

/// Steering turns intents into motion with the behaviours a player needs to
/// look alive: arrive (decelerate into the target instead of overshooting),
/// separation (never stack on a teammate), fatigue scaling (tired legs run
/// slower) and smoothing (no teleporting direction changes). Velocity is
/// written back to the frame because other systems — carries, perception —
/// read it.
module PlayerSteering =

    /// The slot of the runner a man marks at a restart whose runs have started, or -1.
    let private markedRunner (ctx: MatchContext) (world: World) (side: ClubSide) (slot: int) : int =
        let plan =
            match world.State.Flow with
            | MatchFlow.Restart { Plan = Some plan
                                  Phase = (RestartPhase.Authorized | RestartPhase.AwaitingContact) } -> ValueSome plan
            | MatchFlow.Live -> world.Delivery
            | _ -> ValueNone

        match plan with
        | ValueNone -> -1
        | ValueSome plan ->
            let player = (MatchWorld.profileOf ctx side slot).Id
            let mutable runner = -1
            let mutable i = 0

            while runner < 0 && i < plan.Targets.Length do
                let target = plan.Targets[i]

                if target.Side = side && target.Player = player then
                    match target.Role with
                    | RestartRole.Marker marked -> runner <- MatchWorld.slotIndex ctx (MatchWorld.oppOf side) marked
                    | _ -> i <- plan.Targets.Length

                i <- i + 1

            runner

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
            struct (ux, uy)
        else
            // Positive lateral means the body is on the left, so the run bends right, and vice versa.
            let turn =
                if lateral > 0.0 then -1.0
                else if lateral < 0.0 then 1.0
                else -1.0

            let inline bend turn =
                let sx = ux - uy * turn
                let sy = uy + ux * turn
                let n = sqrt (sx * sx + sy * sy)
                struct (sx / n, sy / n)

            let halfW = float Pitch.HalfWidth
            let halfL = float Pitch.HalfLength

            let inline onPitch dx dy =
                abs (py + dy * radius) <= halfW && abs (px + dx * radius) <= halfL

            let inline slide dx dy =
                let sdx = if abs (px + dx * radius) > halfL then 0.0 else dx
                let sdy = if abs (py + dy * radius) > halfW then 0.0 else dy
                let n = sqrt (sdx * sdx + sdy * sdy)

                if n < 1e-9 then
                    struct (0.0, 0.0)
                else
                    struct (sdx / n, sdy / n)

            let straight = ux * bodyX + uy * bodyY
            let struct (f1x, f1y) = bend turn

            if onPitch f1x f1y then
                struct (f1x, f1y)
            else
                let struct (f2x, f2y) = bend -turn

                if
                    (f2x <> 0.0 || f2y <> 0.0)
                    && onPitch f2x f2y
                    && (f2x * bodyX + f2y * bodyY) <= straight
                then
                    struct (f2x, f2y)
                else
                    let struct (s1x, s1y) = slide f1x f1y

                    if
                        (s1x <> 0.0 || s1y <> 0.0)
                        && onPitch s1x s1y
                        && (s1x * bodyX + s1y * bodyY) <= straight
                    then
                        struct (s1x, s1y)
                    else
                        let struct (s2x, s2y) = slide f2x f2y

                        if
                            (s2x <> 0.0 || s2y <> 0.0)
                            && onPitch s2x s2y
                            && (s2x * bodyX + s2y * bodyY) <= straight
                        then
                            struct (s2x, s2y)
                        else
                            struct (f1x, f1y)

    /// A target inside a body's clearance, or beyond it on a path through it, moved to the clearance's edge: on the
    /// player's own side of the body, or round the side his path passes nearest.
    let private roundBody (bx: float) (by: float) (radius: float) (px: float) (py: float) (x: float) (y: float) =
        let ox = x - bx
        let oy = y - by
        let sx0 = px - bx
        let sy0 = py - by
        let px2 = sx0 * sx0 + sy0 * sy0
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

            let sx, sy =
                if c > 1e-3 then
                    cx / c, cy / c
                else
                    let w = sqrt w2
                    -wy / w, wx / w

            // Round the body along the tangent on that side and a radius past it: a straight line to a point beside
            // the body cuts the chord of the clearance, and a player close to it walked onto the lying man.
            let d = sqrt px2
            let r = min (radius * 1.1) d
            let theta = atan2 sy0 sx0
            let alpha = acos (r / d)

            let toward a =
                cos (theta + a) * sx + sin (theta + a) * sy

            let a = if toward alpha >= toward -alpha then alpha else -alpha
            let tx, ty = r * cos (theta + a), r * sin (theta + a)
            let dx, dy = tx - sx0, ty - sy0
            let length = sqrt (dx * dx + dy * dy)

            let ux, uy =
                if length > 1e-3 then
                    dx / length, dy / length
                else
                    let px, py = -sin theta, cos theta
                    if px * sx + py * sy >= 0.0 then px, py else -px, -py

            struct (bx + tx + ux * radius, by + ty + uy * radius)
        elif ox * ox + oy * oy < radius * radius || px2 < radius * radius then
            let n = sqrt px2

            // A player exactly on the body has no side of his own; the target's side is the way out.
            let ux, uy =
                if n > 1e-3 then
                    sx0 / n, sy0 / n
                else
                    let d = sqrt (ox * ox + oy * oy)
                    if d > 1e-3 then ox / d, oy / d else 1.0, 0.0

            struct (bx + ux * radius, by + uy * radius)
        else
            struct (x, y)

    /// A target on top of a player lying on the pitch is moved to the edge of his clearance on the player's own side,
    /// so nobody stands on a fallen body, nor walks across it to a target beyond. A defender going to the ball goes
    /// round the carrier's body the same way: run through it, he ends up on the carrier's back with the ball shielded
    /// from him, and can neither get goal-side nor reach the ball.
    let private clearOfBodies
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        (tx: float)
        (ty: float)
        (hasFallingBody: bool)
        =
        let radius = float ctx.Config.Movement.DownedBodyClearance
        let own = (MatchWorld.team world side).Frame
        let px = float own.PosX.[slot]
        let py = float own.PosY.[slot]
        let mutable x = tx
        let mutable y = ty

        // The carrier first: a fallen body is the harder limit, so it has the last word on the target.
        match own.SteerIntent.Kind.[slot], world.State.Ball.Control with
        | (IntentCode.Press | IntentCode.Contain | IntentCode.Engage),
          (BallControl.Controlled(owner, carrier) | BallControl.Receiving(owner, carrier, _)) when owner <> side ->
            let carrierSlot = MatchWorld.slotIndex ctx owner carrier

            if carrierSlot >= 0 then
                let carrierFrame = (MatchWorld.team world owner).Frame

                let struct (nx, ny) =
                    roundBody
                        (float carrierFrame.PosX.[carrierSlot])
                        (float carrierFrame.PosY.[carrierSlot])
                        (float ctx.Config.Movement.CarrierBodyClearance)
                        px
                        py
                        x
                        y

                x <- nx
                y <- ny
        | _ -> ()

        if hasFallingBody then
            for otherSide in MatchWorld.sides do
                let other = (MatchWorld.team world otherSide).Frame

                for o in MatchWorld.activeSlots other do
                    if
                        (otherSide <> side || o <> slot)
                        && other.ContactState.[o].Status = BodyContactStatus.BodyFalling
                    then
                        let struct (nx, ny) =
                            roundBody (float other.PosX.[o]) (float other.PosY.[o]) radius px py x y

                        x <- nx
                        y <- ny

        struct (x, y)

    /// How far off the nearest opponent stands in the way he is going, within 60 degrees of it.
    let private roomAhead (world: World) side (frame: TeamFrame) slot (dx: float) (dy: float) : float =
        let opponents = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
        let px, py = float frame.PosX[slot], float frame.PosY[slot]
        let heading2 = dx * dx + dy * dy
        let mutable nearest = System.Double.MaxValue

        for o in MatchWorld.activeSlots opponents do
            let ox, oy = float opponents.PosX[o] - px, float opponents.PosY[o] - py
            let distance2 = ox * ox + oy * oy
            let along = ox * dx + oy * dy

            if along > 0.0 && 4.0 * along * along >= distance2 * heading2 then
                nearest <- min nearest distance2

        sqrt nearest

    let private stepPlayer
        (ctx: MatchContext)
        (clock: SimulationClock)
        (world: World)
        (side: ClubSide)
        (slot: int)
        (tick: int<subtick>)
        (hasFallingBody: bool)
        : unit =
        let team = MatchWorld.team world side
        let frame = team.Frame
        let cfg = ctx.Config.Movement

        let struct (tx, ty, activeIntent) =
            match frame.SteerIntent.Kind.[slot] with
            | IntentCode.None -> struct (float frame.SteerShapeX.[slot], float frame.SteerShapeY.[slot], false)
            | kind when IntentCode.isContinuous kind ->
                struct (float frame.SteerIntent.TargetX.[slot], float frame.SteerIntent.TargetY.[slot], true)
            | _ ->
                if tick <= frame.SteerIntent.CommittedUntil.[slot] then
                    struct (float frame.SteerIntent.TargetX.[slot], float frame.SteerIntent.TargetY.[slot], true)
                else
                    frame.SteerExit.[slot] <- ExitTrigger.Expired
                    struct (float frame.SteerShapeX.[slot], float frame.SteerShapeY.[slot], false)

        let px = float frame.PosX.[slot]
        let py = float frame.PosY.[slot]
        let ball = world.State.Ball.Position

        // A man whose ball is out of his boot's reach goes to it before he goes anywhere else: turning for his next
        // target, he left it behind him and a rival walked onto it.
        let chasesBall =
            match world.State.Flow, world.State.Ball.Control with
            | MatchFlow.Live, BallControl.Controlled(owner, carrier) when
                owner = side && carrier = team.RosterIds.[slot]
                ->
                let bx, by = float ball.X - px, float ball.Y - py
                bx * bx + by * by > float ctx.Config.Ball.FootReach ** 2.0
            | _ -> false

        // A keeper who has just gone down on the ball gets up with it before he goes anywhere: the time is that of the
        // save the viewer is told of. Walking off at once, he was metres away from where he still lay on the grass.
        let gettingUp =
            match world.State.Ball.GKHoldSince, world.State.Ball.Control with
            | Some since, BallControl.Controlled(owner, keeper) ->
                owner = side
                && keeper = team.RosterIds.[slot]
                && tick
                   <= since
                      + ctx.Config.Keeper.HandWindow
                      + ctx.Config.ContactAction.SlideGroundDuration
            | _ -> false

        let struct (tx, ty) =
            if gettingUp then struct (px, py)
            elif chasesBall then struct (float ball.X, float ball.Y)
            else clearOfBodies ctx world side slot tx ty hasFallingBody

        let restartExecutor =
            match world.State.Flow with
            | MatchFlow.Restart { Plan = Some plan; Phase = phase } when
                plan.Side = side
                && (phase = RestartPhase.Positioning || phase = RestartPhase.Authorized)
                ->
                plan.Executor = team.RosterIds.[slot]
            | _ -> false

        // Organic pre-restart micro-movement across ALL set pieces (never breaking a single law):
        // - Corner/FreeKick/ThrowIn: dual-harmonic non-periodic tangential jockeying (wall stays tight shoulder-to-shoulder).
        // - KickOff: subtle own-half & outside-circle-safe micro-shifting so players stay loose instead of statues.
        // - GoalKick: subtle outside-box-safe micro-shifting for waiting players.
        // - Penalty: defending keeper performs authentic lateral goal-line mind-games sway while arc players shift subtly.
        let swayDist = float cfg.SetPieceIdleSway

        let restartPlanInfo =
            match world.State.Flow with
            | MatchFlow.Restart { Plan = Some plan; Phase = phase } when
                (phase = RestartPhase.Positioning || phase = RestartPhase.Authorized)
                && not restartExecutor
                && frame.SteerIntent.Kind.[slot] = IntentCode.SetPieceRun
                && swayDist > 0.0
                && (tx - px) * (tx - px) + (ty - py) * (ty - py) < swayDist * swayDist * 4.0
                ->
                let pid = team.RosterIds.[slot]
                let mutable role = RestartRole.Support
                let mutable i = 0

                while i < plan.Targets.Length do
                    if plan.Targets[i].Player = pid then
                        role <- plan.Targets[i].Role
                        i <- plan.Targets.Length
                    else
                        i <- i + 1

                ValueSome(struct (plan, role))
            | _ -> ValueNone

        let isPenaltyGkSway =
            match restartPlanInfo with
            | ValueSome(struct (plan, RestartRole.Goalkeeper)) when
                plan.Kind = SetPieceKind.Penalty && side <> plan.Side
                ->
                true
            | _ -> false

        let tx, ty =
            match restartPlanInfo with
            | ValueNone -> tx, ty
            | ValueSome(struct (plan, role)) ->
                let seconds = float tick / float clock.SubTicksPerSecond
                let seed = float slot * 1.73 + (if side = ClubSide.Home then 0.0 else 0.91)
                let period = float cfg.SetPieceIdlePeriod
                let wave1 = sin (2.0 * System.Math.PI * seconds / period + seed)
                let wave2 = sin (2.0 * System.Math.PI * seconds / (period * 0.618) + seed * 2.1)
                let wave = 0.68 * wave1 + 0.32 * wave2

                match plan.Kind, role with
                | (SetPieceKind.FreeKick | SetPieceKind.IndirectFreeKick), RestartRole.Wall ->
                    // Defensive wall holds shoulder-to-shoulder discipline rather than drifting apart.
                    tx, ty
                | SetPieceKind.Penalty, RestartRole.Goalkeeper when side <> plan.Side ->
                    // Law 14: keeper stays strictly on the goal line with a calm, balanced lateral shuffle
                    // (low lateral acceleration so he stays planted and poised instead of leaning over like a sprint cut).
                    let gkSway = 0.20 * sin (2.0 * System.Math.PI * seconds / 3.8 + seed)

                    let clampedY =
                        MatchMath.clamp
                            (-float Pitch.GoalHalfWidth + 0.6)
                            (float Pitch.GoalHalfWidth - 0.6)
                            (ty + gkSway)

                    tx, clampedY
                | SetPieceKind.Penalty, _ ->
                    // Arc players shift subtly sideways along the arc without ever stepping into the box or closer to spot.
                    let shiftY = swayDist * 0.30 * wave
                    let candidateY = ty + shiftY
                    let dxS = tx - float plan.Spot.X
                    let dyS = candidateY - float plan.Spot.Y

                    let minR =
                        float ctx.Config.SetPiece.WallDistance
                        + float ctx.Config.SetPiece.TargetTolerance

                    if
                        dxS * dxS + dyS * dyS >= minR * minR
                        && not (Pitch.isInPenaltyArea plan.Side (tx * 1.0<meter>) (candidateY * 1.0<meter>))
                    then
                        tx, candidateY
                    else
                        tx, ty
                | SetPieceKind.KickOff, _ ->
                    // Subtle lateral & own-half safe micro-shift so nobody looks frozen like a statue before the whistle.
                    let shift = swayDist * 0.35 * wave

                    let candidateY =
                        MatchMath.clamp (-float Pitch.HalfWidth + 1.0) (float Pitch.HalfWidth - 1.0) (ty + shift)

                    if
                        side <> plan.Side
                        && tx * tx + candidateY * candidateY < (SetPieceLayout.CentreCircleRadius
                                                                + float ctx.Config.SetPiece.SettleTolerance)
                                                               ** 2.0
                    then
                        tx, ty
                    else
                        tx, candidateY
                | SetPieceKind.GoalKick, _ ->
                    let shift = swayDist * 0.40 * wave

                    let candidateY =
                        MatchMath.clamp (-float Pitch.HalfWidth + 1.0) (float Pitch.HalfWidth - 1.0) (ty + shift)

                    if
                        side <> plan.Side
                        && Pitch.isInPenaltyArea plan.Side (tx * 1.0<meter>) (candidateY * 1.0<meter>)
                    then
                        tx, ty
                    else
                        tx, candidateY
                | (SetPieceKind.ThrowIn | SetPieceKind.Corner | SetPieceKind.FreeKick | SetPieceKind.IndirectFreeKick),
                  _ ->
                    // Tangential dual-harmonic jockeying around the spot: never brings any player closer to the ball.
                    let ballX = float world.State.Ball.Position.X
                    let ballY = float world.State.Ball.Position.Y
                    let rx = tx - ballX
                    let ry = ty - ballY
                    let r = sqrt (rx * rx + ry * ry)

                    if r > 1.0 then
                        let offset = swayDist * wave
                        tx - ry / r * offset, ty + rx / r * offset
                    else
                        tx, ty
                | _ -> tx, ty

        // The man containing the carrier faces the ball while he gives ground: turned to run, he cannot see the touch
        // he is waiting for, nor check the carrier's cut. Out of position he turns and sprints to his spot first:
        // shuffling there at backpedal pace, he lost every race with a carrier and let him walk into the box.
        let jockeyDist = float cfg.JockeyDistance
        let offBallWatchDist = float cfg.OffBallWatchDistance
        let facingDist = float cfg.FacingIntentDistance
        let facingDistSq = facingDist * facingDist
        let targetDistSq = (tx - px) * (tx - px) + (ty - py) * (ty - py)

        let speedSq =
            float frame.VelX.[slot] * float frame.VelX.[slot]
            + float frame.VelY.[slot] * float frame.VelY.[slot]

        let slowAdjustSpeed = float cfg.WalkSpeed * 1.5

        let isOffBallShape =
            frame.SteerIntent.Kind.[slot] = IntentCode.Cover
            || frame.SteerIntent.Kind.[slot] = IntentCode.Mark
            || frame.SteerIntent.Kind.[slot] = IntentCode.Regroup
            || frame.SteerIntent.Kind.[slot] = IntentCode.None

        let watchesBall =
            ((frame.SteerIntent.Kind.[slot] = IntentCode.Contain
              || frame.SteerIntent.Kind.[slot] = IntentCode.Engage)
             && targetDistSq <= jockeyDist * jockeyDist)
            || (isOffBallShape
                && targetDistSq <= offBallWatchDist * offBallWatchDist
                && speedSq <= slowAdjustSpeed * slowAdjustSpeed)

        // A man winding up a kick turns his hips into it, whatever way he was running.
        let strikeFacing =
            match world.State.Ball.PendingStrike with
            | Some pending when pending.Side = side && pending.Slot = slot && not pending.Hands ->
                let velocity = pending.Impulse.LinearVelocity
                ValueSome(float32 (atan2 (float velocity.Y) (float velocity.X)))
            | _ -> ValueNone

        let setPieceFacing =
            match world.State.Flow with
            | MatchFlow.Restart({ Phase = RestartPhase.Awarded | RestartPhase.Positioning
                                  Plan = Some plan } as r) when r.Side = side && team.RosterIds.[slot] = plan.Executor ->
                let d = MatchMath.goalDirection side

                match r.Kind with
                | SetPieceKind.Corner ->
                    // Look into the penalty box toward teammates while signaling the delivery.
                    let bx = float (MatchMath.goalX side) - 10.5 * d
                    ValueSome(float32 (atan2 (0.0 - py) (bx - px)))
                | SetPieceKind.ThrowIn ->
                    // Face inward onto the pitch scanning checking/peeling options rather than toward the ad boards.
                    let inwardY = -MatchMath.signOf(float r.Spot.Y)
                    ValueSome(float32 (atan2 inwardY (0.25 * d)))
                | SetPieceKind.KickOff ->
                    // Face forward across halfway toward the opponent's half.
                    ValueSome(if d > 0.0 then 0.0f else float32 System.Math.PI)
                | _ -> ValueNone
            | _ -> ValueNone

        frame.TargetFacing.[slot] <-
            let targetDx = tx - px
            let targetDy = ty - py

            if strikeFacing.IsSome then
                strikeFacing.Value
            elif not watchesBall && targetDx * targetDx + targetDy * targetDy > facingDistSq then
                float32 (atan2 targetDy targetDx)
            elif setPieceFacing.IsSome then
                setPieceFacing.Value
            else
                // Small shape corrections must not turn an otherwise settled player away from play.
                let ballDx, ballDy =
                    float world.State.Ball.Position.X - px, float world.State.Ball.Position.Y - py

                if ballDx * ballDx + ballDy * ballDy > facingDistSq then
                    float32 (atan2 ballDy ballDx)
                else
                    frame.BodyFacing.[slot]

        let dx = tx - px
        let dy = ty - py
        let dist = sqrt (dx * dx + dy * dy)

        // A target that rides on a moving man is chased at his velocity plus the correction toward it. Arrival alone
        // slows down as it closes, so a defender steering at a running carrier settled a few metres behind his mark
        // and never came near the ball.
        // Live play has a run to follow, and so has a restart from the authorization until its ball is played; a
        // stopped match or a man on the ground leaves only his spot.
        let leadX, leadY =
            match frame.SteerIntent.Kind.[slot], world.State.Ball.Control with
            | IntentCode.SetPieceRun, _ ->
                match markedRunner ctx world side slot with
                | -1 -> 0.0, 0.0
                | runner ->
                    let opponentFrame = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
                    let share = ctx.Config.SetPiece.Layout.MarkerPaceShare
                    float opponentFrame.VelX.[runner] * share, float opponentFrame.VelY.[runner] * share
            | _ when world.State.Flow <> MatchFlow.Live -> 0.0, 0.0
            | _ when chasesBall -> float ball.Vx, float ball.Vy
            | (IntentCode.Press | IntentCode.Contain | IntentCode.Engage),
              (BallControl.Controlled(owner, carrier) | BallControl.Receiving(owner, carrier, _)) when owner <> side ->
                let carrierSlot = MatchWorld.slotIndex ctx owner carrier
                let carrierFrame = (MatchWorld.team world owner).Frame

                if
                    carrierSlot >= 0
                    && carrierFrame.ContactState.[carrierSlot].Status <> BodyContactStatus.BodyFalling
                then
                    let vx = float carrierFrame.VelX.[carrierSlot]
                    let vy = float carrierFrame.VelY.[carrierSlot]

                    if frame.SteerIntent.Kind.[slot] = IntentCode.Engage then
                        // He follows the carrier across but not back toward goal: holding his ground is what makes
                        // the carrier come into his reach instead of walking him into the box.
                        let gx = float (MatchMath.ownGoalX side) - float world.State.Ball.Position.X
                        let gy = -float world.State.Ball.Position.Y
                        let length = max 1e-6 (sqrt (gx * gx + gy * gy))
                        let retreat = max 0.0 ((vx * gx + vy * gy) / length)
                        vx - retreat * gx / length, vy - retreat * gy / length
                    else
                        vx, vy
                else
                    0.0, 0.0
            | IntentCode.Mark, _ when frame.SteerMarks.[slot] >= 0 ->
                let opponentFrame = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
                let mark = frame.SteerMarks.[slot]
                float opponentFrame.VelX.[mark], float opponentFrame.VelY.[mark]
            | _ -> 0.0, 0.0

        if dist > 0.05 || leadX <> 0.0 || leadY <> 0.0 then

            // Fatigue scales the whole desired speed: an exhausted player is
            // not just slower — his movement range shrinks with his condition.
            let fatigue = Locomotion.freshness cfg frame.Condition.[slot] frame.Reserve.[slot]

            // A side in a hurry runs to offer itself; a patient one walks into its places and saves its legs.
            let tempoEffort =
                ctx.Config.TacticalTradeoffs.TempoSupportEffort
                * MatchWorld.tempoShift world side

            let phaseBoost =
                match team.Latched.OurPhase with
                | PhaseKind.Attacking -> max 0.0 (cfg.AttackShapeEffort + tempoEffort)
                | PhaseKind.TransitionAttack -> max 0.0 (cfg.BreakShapeEffort + tempoEffort)
                | PhaseKind.Defending -> cfg.DefendShapeEffort
                | PhaseKind.TransitionDefend -> cfg.RetreatShapeEffort

            // A man keeping his place eases his pace over a long gap. A marker, a man regrouping and one taking his
            // place at a dead ball ease over a shorter one, the regrouping man from a jog: their duty has a reason to
            // hurry only while the gap is large. The rest (pressing, a run, the carrier) go at their effort.
            let mutable shapePace = false
            let mutable dutyFloor = ValueNone

            let speedMult =
                let transition = team.Latched.InTransition

                match frame.SteerIntent.Kind.[slot] with
                // The man on the ball must keep pace with the carrier or the carrier simply runs past his path.
                | IntentCode.Contain
                | IntentCode.Engage -> 1.0
                | IntentCode.Cover when transition -> ctx.Config.DefensiveTransition.CoverEffort
                | IntentCode.Mark ->
                    dutyFloor <- ValueSome(float cfg.WalkSpeed)
                    ctx.Config.DefensiveTransition.MarkEffort
                // A man behind the play or guarding depth is out of place by definition; jogging back once the
                // transition latch had cleared left him outside the post while the carrier walked into the box.
                | IntentCode.Regroup ->
                    dutyFloor <- ValueSome(float cfg.JogSpeed)
                    ctx.Config.DefensiveTransition.RecoveryEffort
                | IntentCode.BallCarry ->
                    let room = roomAhead world side frame slot dx dy

                    let share =
                        MatchMath.clamp01 (
                            (room - float cfg.CloseControlDistance)
                            / float (cfg.CarryOpenRoom - cfg.CloseControlDistance)
                        )

                    cfg.CarryEffort + (cfg.CarryOpenEffort - cfg.CarryEffort) * share
                | IntentCode.SetPieceRun when world.State.Flow <> MatchFlow.Live ->
                    dutyFloor <- ValueSome(float cfg.WalkSpeed)
                    1.0
                | IntentCode.ExecuteRun
                | IntentCode.Press
                | IntentCode.SetPieceRun -> 1.0
                | _ ->
                    shapePace <- true
                    phaseBoost

            // His own legs set the pace: a quick man jogs and sprints quicker than a slow one.
            let runningSpeed =
                (float cfg.JogSpeed + (float cfg.SprintSpeed - float cfg.JogSpeed) * speedMult)
                * Locomotion.topSpeed cfg (MatchWorld.profileOf ctx side slot)
                / float cfg.SprintSpeed

            // A ball pushed ahead at running pace is a ball an opponent beside it can reach; near one, the carrier
            // keeps it under his feet, and that costs pace.
            let runningSpeed =
                if frame.SteerIntent.Kind.[slot] = IntentCode.BallCarry then
                    let opponents = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
                    let ballX = float world.State.Ball.Position.X
                    let ballY = float world.State.Ball.Position.Y
                    let mutable nearest = System.Double.MaxValue

                    for o in MatchWorld.activeSlots opponents do
                        let ox = float opponents.PosX.[o] - ballX
                        let oy = float opponents.PosY.[o] - ballY
                        nearest <- min nearest (ox * ox + oy * oy)

                    let pressure =
                        MatchMath.clamp01 (1.0 - sqrt nearest / float cfg.CloseControlDistance)

                    runningSpeed
                    + (min runningSpeed (float cfg.CloseControlSpeed) - runningSpeed) * pressure
                else
                    runningSpeed

            let desiredSpeed = runningSpeed * fatigue

            // Arrive behaviour: inside the reactive radius the player eases
            // into the target, so he stops instead of oscillating around it.
            let speed =
                if dist <= 0.05 then
                    0.0
                elif dist < float cfg.ReactiveRadius then
                    // A man a stride or two from his place steps into it; easing in from his running pace kept the
                    // shape jogging after a spot that moves with every pass, two fifths of the match at 2 to 4 m/s.
                    // The keeper's place is his angle on the ball, and he keeps it at his full pace.
                    let arrival =
                        if isPenaltyGkSway then
                            min desiredSpeed (float cfg.WalkSpeed * 0.45)
                        elif frame.SlotRoles.[slot] = SlotRole.Goalkeeper then
                            desiredSpeed
                        elif shapePace then
                            min desiredSpeed (float cfg.WalkSpeed)
                        else
                            match dutyFloor with
                            | ValueSome floor -> min desiredSpeed floor
                            | ValueNone -> desiredSpeed

                    arrival * (dist / float cfg.ReactiveRadius)
                elif shapePace then
                    let walk = min desiredSpeed (float cfg.WalkSpeed)

                    let share =
                        MatchMath.clamp01 (
                            (dist - float cfg.ReactiveRadius)
                            / (float cfg.PaceEaseDistance - float cfg.ReactiveRadius)
                        )

                    walk + (desiredSpeed - walk) * share
                else
                    match dutyFloor with
                    | ValueSome floor ->
                        let floor = min desiredSpeed floor

                        let share =
                            MatchMath.clamp01 (
                                (dist - float cfg.ReactiveRadius)
                                / (float cfg.DutyEaseDistance - float cfg.ReactiveRadius)
                            )

                        floor + (desiredSpeed - floor) * share
                    | ValueNone -> desiredSpeed

            // Nobody arrives faster than his legs can stop him there. Easing in with the distance alone asked for twice
            // the braking the studs hold, so receivers ran across the line of the pass and watched it roll by. A man who
            // is late for the ball runs through it instead.
            let speed =
                let braking =
                    Locomotion.grip cfg (MatchEnvironment.grip ctx.Environment) * cfg.BrakeStepShare

                let stopping = sqrt (2.0 * braking * dist)

                match frame.SteerIntent.Kind.[slot] with
                // These go for the ball or the man on it, and arrive at the pace that gets them there first.
                | IntentCode.BallCarry
                | IntentCode.Press
                | IntentCode.Contain
                | IntentCode.Engage
                | IntentCode.Recover -> speed
                | IntentCode.ExecuteRun ->
                    let inTime =
                        match world.State.Ball.ArrivalGate with
                        | Some gate when gate > tick -> dist * float clock.SubTicksPerSecond / float (gate - tick)
                        | _ -> 0.0

                    min speed (max stopping inTime)
                | _ -> min speed stopping

            let struct (ux, uy) =
                if dist <= 0.05 then
                    struct (0.0, 0.0)
                elif frame.SteerIntent.Kind.[slot] = IntentCode.SetPieceRun then
                    sidestep ctx world side slot (dx / dist) (dy / dist)
                else
                    struct (dx / dist, dy / dist)

            if leadX = 0.0 && leadY = 0.0 then
                let capped = min speed desiredSpeed
                frame.TargetVelX.[slot] <- float32 (ux * capped)
                frame.TargetVelY.[slot] <- float32 (uy * capped)
            else
                let vx = leadX + ux * speed
                let vy = leadY + uy * speed
                let total = sqrt (vx * vx + vy * vy)
                let cap = if total > desiredSpeed then desiredSpeed / total else 1.0
                frame.TargetVelX.[slot] <- float32 (vx * cap)
                frame.TargetVelY.[slot] <- float32 (vy * cap)
        else
            frame.TargetVelX.[slot] <- 0.0f
            frame.TargetVelY.[slot] <- 0.0f

        if
            dist < 1.0
            && activeIntent
            && not (IntentCode.isContinuous frame.SteerIntent.Kind.[slot])
        then
            frame.SteerExit.[slot] <- ExitTrigger.ReachedTarget

    let step: SystemStep =
        fun ctx rng world _ ->
            let tick = world.State.Tick
            let mutable hasFallingBody = false

            for side in MatchWorld.sides do
                if not hasFallingBody then
                    let frame = (MatchWorld.team world side).Frame
                    let slots = MatchWorld.activeSlots frame

                    for i = 0 to slots.Length - 1 do
                        if frame.ContactState.[slots[i]].Status = BodyContactStatus.BodyFalling then
                            hasFallingBody <- true

            for side in MatchWorld.sides do
                let frame = (MatchWorld.team world side).Frame

                for slot in MatchWorld.activeSlots frame do
                    stepPlayer ctx.Ctx ctx.Clock world side slot tick hasFallingBody

            rng
