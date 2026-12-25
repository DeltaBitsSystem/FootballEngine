namespace FootballEngine.Core.Match

open FootballEngine

/// The players' own movement while a goal or its VAR review holds play. No restart is being set up then, and the
/// systems that steer and move bodies in open play are gated off, so this system owns the bodies until the kick-off
/// is awarded: the scorer runs off to celebrate and the team-mates near him follow, the side that conceded stands
/// and trudges back, and once the celebration breaks up both sides head for their kick-off places at a pace the
/// score and the clock decide. During a review nobody knows yet if the goal stands, so after the celebration they
/// wait, drifting only part of the way back.
module StoppageRoam =

    type private Stage =
        | Celebrating
        | Returning
        | Reviewing
        /// The final whistle: nobody has a kick-off to go to, so each player eases to a stop where he is.
        | Finished

    let private bodyCount (world: World) =
        world.Home.Frame.SlotCount + world.Away.Frame.SlotCount

    let private indexOf (world: World) (side: ClubSide) (slot: int) =
        if side = ClubSide.Home then
            slot
        else
            world.Home.Frame.SlotCount + slot

    /// Who scored and for which side, from the flow itself or, during a review, from the goal under review.
    let private goalOf (world: World) : struct (ClubSide voption * PlayerId option) =
        match world.State.Flow with
        | MatchFlow.GoalPause(_, side, scorer) -> struct (ValueSome side, scorer)
        | MatchFlow.VARReview _ ->
            match world.State.VARReview with
            | Some review -> struct (ValueSome review.ScoringSide, review.Scorer)
            | None -> struct (ValueNone, None)
        | _ -> struct (ValueNone, None)

    /// Kick-off places in pitch coordinates: the formation's shape with the ball on the centre spot, kept in the
    /// side's own half and out of the centre circle. The two players who take the kick-off walk the last metres to
    /// the ball once the restart lays them out.
    let private anchorsOf (ctx: MatchContext) (world: World) (side: ClubSide) : struct (float32[] * float32[]) =
        let team = MatchWorld.team world side
        let n = team.Frame.SlotCount
        let cfg = ctx.Config.StoppageRoam
        let dir = MatchMath.goalDirection side
        let lineup = MatchWorld.lineup ctx side

        // TeamPosition builds the formation on the first live tick; a stoppage before it has only the lineup bases.
        let local =
            match team.FormationCache with
            | Some formation when formation.SlotCount = n -> Formation.query formation 0.0<meter> 0.0<meter>
            | _ ->
                Array.init n (fun i ->
                    if i < lineup.BasePositions.Length then
                        ({ X = float lineup.BasePositions.[i].X
                           Y = float lineup.BasePositions.[i].Y }
                        : PositionPoint)
                    else
                        ({ X = -float Pitch.HalfLength * 0.5
                           Y = 0.0 }
                        : PositionPoint))

        let circle = SetPieceLayout.CentreCircleRadius + float cfg.KickOffHalfMargin
        let halfLength = float Pitch.HalfLength - float cfg.KickOffHalfMargin
        let halfWidth = float Pitch.HalfWidth - float cfg.KickOffHalfMargin
        let xs = Array.zeroCreate<float32> n
        let ys = Array.zeroCreate<float32> n

        for i = 0 to n - 1 do
            let x = MatchMath.clamp (-halfLength) (-float cfg.KickOffHalfMargin) local.[i].X
            let y = MatchMath.clamp (-halfWidth) halfWidth local.[i].Y
            let r = sqrt (x * x + y * y)

            let struct (x, y) =
                if r >= circle then struct (x, y)
                elif r < 1e-6 then struct (-circle, 0.0)
                else struct (x / r * circle, y / r * circle)

            xs.[i] <- float32 (x * dir)
            ys.[i] <- float32 y

        struct (xs, ys)

    /// The scorer heads for the nearer corner flag of the goal he scored in, a few metres in from it, but runs no
    /// further than the configured distance from where he stands.
    let private celebrationSpot (cfg: StoppageRoamConfig) (side: ClubSide) (x: float) (y: float) =
        let dir = MatchMath.goalDirection side
        let inset = float cfg.CelebrationSpotInset
        let cornerX = float (MatchMath.goalX side) - dir * inset
        let cornerY = (if y >= 0.0 then 1.0 else -1.0) * (float Pitch.HalfWidth - inset)
        let dx = cornerX - x
        let dy = cornerY - y
        let d = sqrt (dx * dx + dy * dy)
        let reach = float cfg.CelebrationMaxRun

        if d <= reach || d < 1e-6 then
            struct (cornerX, cornerY)
        else
            struct (x + dx / d * reach, y + dy / d * reach)

    let private start (ctx: MatchContext) (world: World) (tick: int<subtick>) (buffer: EventBuffer) =
        let cfg = ctx.Config.StoppageRoam
        let struct (scoringSide, scorer) = goalOf world
        let struct (homeX, homeY) = anchorsOf ctx world ClubSide.Home
        let struct (awayX, awayY) = anchorsOf ctx world ClubSide.Away

        // An own goal names a scorer from the other side; the side that benefits has nobody to celebrate with.
        let scorerSlot =
            match scoringSide, scorer with
            | ValueSome side, Some id ->
                let team = MatchWorld.team world side

                MatchWorld.activeSlots team.Frame
                |> Array.tryFind (fun slot -> team.RosterIds.[slot] = id)
                |> Option.defaultValue -1
            | _ -> -1

        let joiners, spotX, spotY =
            match scoringSide with
            | ValueSome side when scorerSlot >= 0 ->
                let frame = (MatchWorld.team world side).Frame
                let sx = float frame.PosX.[scorerSlot]
                let sy = float frame.PosY.[scorerSlot]
                let struct (cx, cy) = celebrationSpot cfg side sx sy
                let radius = float cfg.CelebrationJoinRadius
                let joiners = Array.zeroCreate frame.SlotCount

                for slot in MatchWorld.activeSlots frame do
                    if slot <> scorerSlot && frame.SlotRoles.[slot] <> SlotRole.Goalkeeper then
                        let dx = float frame.PosX.[slot] - sx
                        let dy = float frame.PosY.[slot] - sy
                        joiners.[slot] <- dx * dx + dy * dy <= radius * radius

                match scorer with
                | Some id ->
                    buffer.Events.Add
                        { Tick = tick
                          Data = EventData.GoalCelebration(id, side, cx * 1.0<meter>, cy * 1.0<meter>) }
                | None -> ()

                joiners, cx, cy
            | ValueSome side -> Array.zeroCreate (MatchWorld.team world side).Frame.SlotCount, 0.0, 0.0
            | ValueNone -> Array.empty, 0.0, 0.0

        // The side that restarts sends its kick-off taker to the ball, chosen as the restart will choose him, so the
        // award does not wait for him to walk in from his place outside the circle.
        let kickerSlot =
            match Flow.kickOffSide world world.State.Flow with
            | ValueSome kicking ->
                let spot = Vec2.create 0.0<meter> 0.0<meter>

                match SetPieceTakers.executor ctx world SetPieceKind.KickOff kicking spot with
                | ValueSome slot ->
                    let xs = if kicking = ClubSide.Home then homeX else awayX
                    let ys = if kicking = ClubSide.Home then homeY else awayY
                    xs.[slot] <- float32 (-float cfg.KickerBehindBall * MatchMath.goalDirection kicking)
                    ys.[slot] <- 0.0f
                    slot
                | ValueNone -> -1
            | ValueNone -> -1

        let bodies = bodyCount world

        let state =
            { Since = tick
              LastTick = tick
              ScoringSide = scoringSide
              ScorerSlot = scorerSlot
              KickerSlot = kickerSlot
              CelebrationX = spotX
              CelebrationY = spotY
              Joiners = joiners
              HomeAnchorX = homeX
              HomeAnchorY = homeY
              AwayAnchorX = awayX
              AwayAnchorY = awayY
              HomeHoldX = Array.zeroCreate world.Home.Frame.SlotCount
              HomeHoldY = Array.zeroCreate world.Home.Frame.SlotCount
              AwayHoldX = Array.zeroCreate world.Away.Frame.SlotCount
              AwayHoldY = Array.zeroCreate world.Away.Frame.SlotCount
              WantX = Array.zeroCreate bodies
              WantY = Array.zeroCreate bodies
              Held = Array.zeroCreate bodies
              Waiting = false
              Regrouping = false
              Settled = false
              SettledKey = -1
              HomePace = RegroupPace.Walking
              AwayPace = RegroupPace.Walking }

        world.Roam <- ValueSome state
        state

    /// A goal pause continues the stoppage the previous tick was in; any gap means play restarted in between.
    let private current (ctx: MatchContext) (world: World) (tick: int<subtick>) (buffer: EventBuffer) =
        match world.Roam with
        | ValueSome state when
            tick >= state.LastTick
            && tick - state.LastTick <= 1<subtick>
            && state.WantX.Length = bodyCount world
            ->
            state.LastTick <- tick
            state
        | _ -> start ctx world tick buffer

    let private anchorX (state: StoppageRoamState) side slot =
        float (
            if side = ClubSide.Home then
                state.HomeAnchorX.[slot]
            else
                state.AwayAnchorX.[slot]
        )

    let private anchorY (state: StoppageRoamState) side slot =
        float (
            if side = ClubSide.Home then
                state.HomeAnchorY.[slot]
            else
                state.AwayAnchorY.[slot]
        )

    let private paceSpeed (ctx: MatchContext) (pace: RegroupPace) =
        match pace with
        | RegroupPace.Waiting -> float ctx.Config.Movement.WalkSpeed
        | RegroupPace.Strolling -> float ctx.Config.StoppageRoam.StrollSpeed
        | RegroupPace.Walking -> float ctx.Config.Movement.WalkSpeed
        | RegroupPace.Jogging -> float ctx.Config.Movement.JogSpeed

    /// A side behind late in the match hurries to restart, a side ahead late takes its time; otherwise they walk.
    let regroupPace (cfg: StoppageRoamConfig) (own: int) (other: int) (minute: int<matchMin>) : RegroupPace =
        if own < other && minute >= cfg.HurryMinute then
            RegroupPace.Jogging
        elif own > other && minute >= cfg.TimeWasteMinute then
            RegroupPace.Strolling
        else
            RegroupPace.Walking

    /// The longest time home at a jog among the players on the pitch, counting the time to stop the pace he still
    /// carries, so the return starts early enough for the last of them.
    let private longestReturn (movement: MovementConfig) (world: World) (state: StoppageRoamState) =
        let jog = float movement.JogSpeed
        let accel = Locomotion.averagePropulsion movement
        let mutable longest = 0.0

        for side in MatchWorld.sides do
            let frame = (MatchWorld.team world side).Frame

            for slot in MatchWorld.activeSlots frame do
                let dx = anchorX state side slot - float frame.PosX.[slot]
                let dy = anchorY state side slot - float frame.PosY.[slot]
                let vx = float frame.VelX.[slot]
                let vy = float frame.VelY.[slot]
                let carried = sqrt (vx * vx + vy * vy)
                longest <- max longest (sqrt (dx * dx + dy * dy) / jog + (carried + jog) / accel)

        longest

    let private stageOf
        (ctx: SystemContext)
        (world: World)
        (state: StoppageRoamState)
        (elapsed: float)
        (secondsLeft: float voption)
        : Stage =
        let cfg = ctx.Ctx.Config.StoppageRoam
        let celebrationOver = elapsed >= float cfg.CelebrationSeconds

        match world.State.Flow, secondsLeft with
        | MatchFlow.VARReview _, _ -> if celebrationOver then Reviewing else Celebrating
        | MatchFlow.FullTimeReview _, _ -> Finished
        // A break between periods has no goal to celebrate: they go straight to the kick-off that ends it.
        | MatchFlow.HalfTime _, _
        | MatchFlow.ExtraTimeBreak _, _ -> Returning
        | _, ValueSome left ->
            // A short pause cuts the celebration: the players leave once only a jog home in time remains. Once they
            // have left they do not celebrate again, so the longest way home is not measured twice.
            if
                state.Regrouping
                || celebrationOver
                || left
                   <= float cfg.ArrivalMargin + longestReturn ctx.Ctx.Config.Movement world state
            then
                Returning
            else
                Celebrating
        | _, ValueNone -> if celebrationOver then Returning else Celebrating

    let private announce
        (ctx: MatchContext)
        (world: World)
        (state: StoppageRoamState)
        stage
        tick
        (buffer: EventBuffer)
        =
        match stage with
        | Returning when not state.Regrouping ->
            state.Regrouping <- true
            let minute = PlayClock.toMatchMinute (MatchClock.playClock world.State.Clock)
            let home = world.State.HomeScore
            let away = world.State.AwayScore

            match world.State.Flow with
            | MatchFlow.GoalPause _
            | MatchFlow.VARReview _ ->
                state.HomePace <- regroupPace ctx.Config.StoppageRoam home away minute
                state.AwayPace <- regroupPace ctx.Config.StoppageRoam away home minute
            // In a break the clock is stopped: there is no time to win or waste by the pace back.
            | _ ->
                state.HomePace <- RegroupPace.Walking
                state.AwayPace <- RegroupPace.Walking

            for side, pace in [ ClubSide.Home, state.HomePace; ClubSide.Away, state.AwayPace ] do
                buffer.Events.Add
                    { Tick = tick
                      Data = EventData.Regroup(side, pace) }
        | Reviewing
        | Finished when not state.Waiting ->
            state.Waiting <- true

            let share =
                if stage = Finished then
                    0.0
                else
                    ctx.Config.StoppageRoam.WaitDriftShare

            for side in MatchWorld.sides do
                let frame = (MatchWorld.team world side).Frame

                let holdX =
                    if side = ClubSide.Home then
                        state.HomeHoldX
                    else
                        state.AwayHoldX

                let holdY =
                    if side = ClubSide.Home then
                        state.HomeHoldY
                    else
                        state.AwayHoldY

                let grip =
                    Locomotion.grip ctx.Config.Movement (MatchEnvironment.grip ctx.Environment)

                for slot in MatchWorld.activeSlots frame do
                    // The wait starts where he comes to rest, not where the whistle caught him: a man stopped on the
                    // spot he was crossing at a run brakes past it and would walk back to it.
                    let vx = float frame.VelX.[slot]
                    let vy = float frame.VelY.[slot]
                    let carry = sqrt (vx * vx + vy * vy) / (2.0 * grip)
                    let px = float frame.PosX.[slot] + vx * carry
                    let py = float frame.PosY.[slot] + vy * carry
                    holdX.[slot] <- float32 (px + (anchorX state side slot - px) * share)
                    holdY.[slot] <- float32 (py + (anchorY state side slot - py) * share)
                    state.Held.[indexOf world side slot] <- true

                buffer.Events.Add
                    { Tick = tick
                      Data = EventData.Regroup(side, RegroupPace.Waiting) }
        | _ -> ()

    /// Where one player is going this tick and the most pace he wants for it.
    let private goal
        (ctx: MatchContext)
        (world: World)
        (state: StoppageRoamState)
        (stage: Stage)
        (elapsed: float)
        (secondsLeft: float voption)
        (side: ClubSide)
        (slot: int)
        : struct (float * float * float) =
        let cfg = ctx.Config.StoppageRoam
        let frame = (MatchWorld.team world side).Frame
        let px = float frame.PosX.[slot]
        let py = float frame.PosY.[slot]
        let homeX = anchorX state side slot
        let homeY = anchorY state side slot
        let walk = float ctx.Config.Movement.WalkSpeed
        // A pattern, not `=`: generic equality on a voption boxes both sides, every player, every tick.
        let scoring =
            match state.ScoringSide with
            | ValueSome scorer -> scorer = side
            | ValueNone -> false

        match stage with
        | Reviewing
        | Finished ->
            let holdX =
                if side = ClubSide.Home then
                    state.HomeHoldX
                else
                    state.AwayHoldX

            let holdY =
                if side = ClubSide.Home then
                    state.HomeHoldY
                else
                    state.AwayHoldY

            // A player who came on after the wait began has no hold; he waits where he is.
            if not state.Held.[indexOf world side slot] then
                struct (px, py, walk)
            else
                struct (float holdX.[slot], float holdY.[slot], walk)
        | Returning ->
            let pace =
                if side = ClubSide.Home then
                    state.HomePace
                else
                    state.AwayPace

            let basePace = paceSpeed ctx pace

            // Whatever the mood, nobody may make the kick-off wait: a long way home is walked faster.
            let needed =
                match secondsLeft with
                | ValueSome left ->
                    let d = sqrt ((homeX - px) * (homeX - px) + (homeY - py) * (homeY - py))
                    // Floored so the last half second never asks for an infinite pace; the jog cap holds anyway.
                    d / max 0.5 (left - float cfg.ArrivalMargin)
                | ValueNone -> 0.0

            struct (homeX, homeY, min (float ctx.Config.Movement.JogSpeed) (max basePace needed))
        | Celebrating when scoring && slot = state.ScorerSlot ->
            struct (state.CelebrationX, state.CelebrationY, float cfg.CelebrationRunSpeed)
        | Celebrating when
            scoring
            && state.ScorerSlot >= 0
            && slot < state.Joiners.Length
            && state.Joiners.[slot]
            ->
            // They run to where he is going, not after him: chasing his path left them a stride behind all the way.
            let sx = state.CelebrationX
            let sy = state.CelebrationY
            let mutable count = 0
            let mutable rank = 0

            for other in MatchWorld.activeSlots frame do
                if other < state.Joiners.Length && state.Joiners.[other] then
                    if other < slot then
                        rank <- rank + 1

                    count <- count + 1

            // The group closes round the scorer on the side facing the pitch, each team-mate at his own place in
            // the ring so they hug him instead of running into one point.
            let inward = atan2 (-sy) (-sx)
            let angle = inward + 2.0 * System.Math.PI * float rank / float (max 1 count)
            let ring = float cfg.CelebrationRingRadius
            struct (sx + ring * cos angle, sy + ring * sin angle, float cfg.CelebrationJoinSpeed)
        | Celebrating when scoring -> struct (homeX, homeY, walk)
        | Celebrating when frame.SlotRoles.[slot] = SlotRole.Goalkeeper ->
            // The beaten keeper goes to the ball in his net, on his own goal line.
            let ball = world.State.Ball.Position

            let lineX =
                float (MatchMath.ownGoalX side)
                + MatchMath.goalDirection side * float cfg.KeeperLineInset

            let y =
                MatchMath.clamp (-float Pitch.GoalHalfWidth) (float Pitch.GoalHalfWidth) (float ball.Y)

            struct (lineX, y, walk)
        | Celebrating when elapsed < float cfg.ConcededStandSeconds -> struct (px, py, 0.0)
        | Celebrating -> struct (homeX, homeY, float cfg.StrollSpeed)

    let private choose
        (ctx: MatchContext)
        (perSecond: int)
        (world: World)
        (state: StoppageRoamState)
        (stage: Stage)
        (elapsed: float)
        (secondsLeft: float voption)
        =
        let cfg = ctx.Config.StoppageRoam
        let movement = ctx.Config.Movement
        let accel = Locomotion.averagePropulsion movement
        let tolerance = float cfg.ArrivalTolerance
        let separation = float cfg.SeparationRadius
        let separationSq = separation * separation
        let push = float cfg.SeparationSpeed
        let homeFrame = world.Home.Frame
        let awayFrame = world.Away.Frame
        let homeActive = MatchWorld.activeSlots homeFrame
        let awayActive = MatchWorld.activeSlots awayFrame
        let homePosX = homeFrame.PosX
        let homePosY = homeFrame.PosY
        let awayPosX = awayFrame.PosX
        let awayPosY = awayFrame.PosY
        let tick = world.State.Tick
        let contact = ctx.Config.Contact

        // The contact system that stands a felled body up does not run in a stoppage, so its status would stay down
        // for the whole pause; no fall lasts longer than reaching the ground, the longest time on it and getting up.
        let longestFall =
            int (
                float (contact.FallToGroundSeconds + contact.GroundSecondsMax + contact.GetUpSeconds)
                * float perSecond
            )
            * 1<subtick>

        for sideIndex = 0 to 1 do
            let side = if sideIndex = 0 then ClubSide.Home else ClubSide.Away
            let frame = if sideIndex = 0 then homeFrame else awayFrame
            let active = if sideIndex = 0 then homeActive else awayActive
            let posX = if sideIndex = 0 then homePosX else awayPosX
            let posY = if sideIndex = 0 then homePosY else awayPosY
            let contactStates = frame.ContactState
            let conditions = frame.Condition

            for ai = 0 to active.Length - 1 do
                let slot = active.[ai]
                let index = indexOf world side slot
                let px = float posX.[slot]
                let py = float posY.[slot]
                let contactState = contactStates.[slot]
                let status = contactState.Status

                // A player on his way to the ground or getting up from it does not walk off until the fall is over.
                if
                    (status = BodyContactStatus.BodyFalling
                     || status = BodyContactStatus.BodyRecovering)
                    && tick - contactState.EnteredAt < longestFall
                then
                    state.WantX.[index] <- 0.0
                    state.WantY.[index] <- 0.0
                else
                    let struct (tx, ty, pace) = goal ctx world state stage elapsed secondsLeft side slot
                    let tx = MatchMath.clamp (-float Pitch.HalfLength) (float Pitch.HalfLength) tx
                    let ty = MatchMath.clamp (-float Pitch.HalfWidth) (float Pitch.HalfWidth) ty
                    let dx = tx - px
                    let dy = ty - py
                    let d = sqrt (dx * dx + dy * dy)

                    // Fatigue slows the walk back as it slows the run: a spent player trails in last.
                    let fatigue = Locomotion.freshness movement conditions.[slot] frame.Reserve.[slot]

                    let mutable wx = 0.0
                    let mutable wy = 0.0

                    if d > tolerance && pace > 0.0 then
                        // Braking distance: he slows onto his place instead of overshooting it.
                        let speed = min (pace * fatigue) (sqrt (2.0 * accel * (d - tolerance)))
                        wx <- dx / d * speed
                        wy <- dy / d * speed

                    if separation > 0.0 then
                        for otherIndex = 0 to 1 do
                            let other = if otherIndex = 0 then ClubSide.Home else ClubSide.Away
                            let otherActive = if otherIndex = 0 then homeActive else awayActive
                            let otherPosX = if otherIndex = 0 then homePosX else awayPosX
                            let otherPosY = if otherIndex = 0 then homePosY else awayPosY

                            for oi = 0 to otherActive.Length - 1 do
                                let o = otherActive.[oi]

                                if other <> side || o <> slot then
                                    let ox = px - float otherPosX.[o]
                                    let oy = py - float otherPosY.[o]
                                    let od2 = ox * ox + oy * oy

                                    if od2 < separationSq then
                                        let od = sqrt od2
                                        let strength = push * (separation - od) / separation

                                        // Two bodies on one spot part by their place in the order, so both never
                                        // pick the same way.
                                        if od > 1e-6 then
                                            wx <- wx + ox / od * strength
                                            wy <- wy + oy / od * strength
                                        elif index < indexOf world other o then
                                            wy <- wy - strength
                                        else
                                            wy <- wy + strength

                    state.WantX.[index] <- wx
                    state.WantY.[index] <- wy

    let private move (ctx: SystemContext) (world: World) (state: StoppageRoamState) =
        let movement = ctx.Ctx.Config.Movement
        let cfg = ctx.Ctx.Config.StoppageRoam
        let gait = ctx.Ctx.Config.Gait
        let dt = 1.0 / float ctx.Clock.SubTicksPerSecond
        let accel = Locomotion.averagePropulsion movement
        let gravity = float ctx.Ctx.Config.Ball.Gravity
        let halfLength = float Pitch.HalfLength
        let halfWidth = float Pitch.HalfWidth

        for side in MatchWorld.sides do
            let frame = (MatchWorld.team world side).Frame

            for slot in MatchWorld.activeSlots frame do
                let index = indexOf world side slot
                let wx = state.WantX.[index]
                let wy = state.WantY.[index]
                let vx0 = float frame.VelX.[slot]
                let vy0 = float frame.VelY.[slot]

                // Half the men stand through most of a stoppage; a body at rest has nothing to move, turn or step.
                if
                    wx = 0.0
                    && wy = 0.0
                    && vx0 = 0.0
                    && vy0 = 0.0
                    && frame.PosZ.[slot] = 0.0f
                    && frame.VelZ.[slot] = 0.0f
                    && frame.BodyAngularVelocity.[slot] = 0.0f
                then
                    frame.TargetVelX.[slot] <- 0.0f
                    frame.TargetVelY.[slot] <- 0.0f
                    frame.TargetFacing.[slot] <- frame.BodyFacing.[slot]
                    frame.BodyAngularAcceleration.[slot] <- 0.0f
                else
                    let cx = wx - vx0
                    let cy = wy - vy0
                    let change = sqrt (cx * cx + cy * cy)
                    let limit = accel * dt

                    let struct (vx, vy) =
                        if change > limit then
                            struct (vx0 + cx / change * limit, vy0 + cy / change * limit)
                        else
                            struct (wx, wy)

                    // A velocity too small to stride with is a standing body: it must read zero, or the viewer plays
                    // a step on the spot. Half the standing speed, so braking onto a place still ends in a stride.
                    let struct (vx, vy) =
                        if
                            wx = 0.0
                            && wy = 0.0
                            && vx * vx + vy * vy < float gait.StandingSpeed ** 2.0 * 0.25
                        then
                            struct (0.0, 0.0)
                        else
                            struct (vx, vy)

                    let x0 = float frame.PosX.[slot]
                    let y0 = float frame.PosY.[slot]
                    let rawX = x0 + vx * dt
                    let rawY = y0 + vy * dt
                    let x = MatchMath.clamp (-halfLength) halfLength rawX
                    let y = MatchMath.clamp (-halfWidth) halfWidth rawY

                    // A body stopped by the line keeps no pace into it: a stored velocity would carry him on the spot.
                    let vx = if x <> rawX then 0.0 else vx
                    let vy = if y <> rawY then 0.0 else vy
                    frame.PosX.[slot] <- float32 x
                    frame.PosY.[slot] <- float32 y
                    frame.VelX.[slot] <- float32 vx
                    frame.VelY.[slot] <- float32 vy
                    frame.TargetVelX.[slot] <- float32 wx
                    frame.TargetVelY.[slot] <- float32 wy

                    // A player caught in the air by the whistle (a header that scored) still lands.
                    let z0 = float frame.PosZ.[slot]
                    let vz0 = float frame.VelZ.[slot]
                    let airborne = z0 > 0.0 || vz0 > 0.0

                    if airborne then
                        let vz = vz0 - gravity * dt
                        let z = z0 + vz * dt

                        if z <= 0.0 then
                            frame.PosZ.[slot] <- 0.0f
                            frame.VelZ.[slot] <- 0.0f
                        else
                            frame.PosZ.[slot] <- float32 z
                            frame.VelZ.[slot] <- float32 vz

                    let travelled = sqrt ((x - x0) * (x - x0) + (y - y0) * (y - y0))

                    if travelled > 0.0 then
                        frame.BodyTravelDistance.[slot] <- frame.BodyTravelDistance.[slot] + float32 travelled

                    let speed = sqrt (vx * vx + vy * vy)
                    let facing = float frame.BodyFacing.[slot]

                    let desired = if speed > float cfg.TurnSpeed then atan2 vy vx else facing

                    let error = MatchMath.wrapAngle (desired - facing)
                    let oldRate = float frame.BodyAngularVelocity.[slot]
                    let rate = Locomotion.turnRate movement speed dt oldRate error
                    frame.TargetFacing.[slot] <- float32 desired
                    frame.BodyFacing.[slot] <- float32 (MatchMath.wrapAngle (facing + rate * dt))
                    frame.BodyAngularVelocity.[slot] <- float32 rate
                    frame.BodyAngularAcceleration.[slot] <- float32 ((rate - oldRate) / dt)

                    // The stride follows the pace, as in open play, so the feet keep time with the ground covered.
                    if not airborne && speed > float gait.StandingSpeed then
                        let morphology = (MatchWorld.profileOf ctx.Ctx side slot).Morphology
                        let cycles = Gait.cyclesPerSecond gait morphology speed
                        let phase = float32 (Gait.wrap (float frame.GaitPhase.[slot] + cycles * dt))
                        frame.GaitPhase.[slot] <- if phase >= 1.0f then 0.0f else phase

    let private settledKey (ctx: MatchContext) (world: World) (stage: Stage) (elapsed: float) =
        let stageCode =
            match stage with
            | Celebrating -> 0
            | Returning -> 1
            | Reviewing -> 2
            | Finished -> 3

        let standOver =
            if elapsed >= float ctx.Config.StoppageRoam.ConcededStandSeconds then
                1
            else
                0

        // The occupancy revisions change with every substitution and every player sent off: a man who came on
        // where another stood has his own place to walk to.
        let occupancy =
            world.Home.Frame.ActiveCache.Revision * 7919
            + world.Away.Frame.ActiveCache.Revision

        (occupancy * 4 + stageCode) * 2 + standOver

    let private isSettled (world: World) (state: StoppageRoamState) =
        let mutable settled = true

        for side in MatchWorld.sides do
            let frame = (MatchWorld.team world side).Frame

            for slot in MatchWorld.activeSlots frame do
                let index = indexOf world side slot

                if
                    state.WantX.[index] <> 0.0
                    || state.WantY.[index] <> 0.0
                    || frame.VelX.[slot] <> 0.0f
                    || frame.VelY.[slot] <> 0.0f
                    || frame.PosZ.[slot] <> 0.0f
                    || frame.VelZ.[slot] <> 0.0f
                then
                    settled <- false

        settled

    let step: SystemStep =
        fun ctx rng world buffer ->
            let tick = world.State.Tick
            let state = current ctx.Ctx world tick buffer
            let elapsed = float (tick - state.Since) / float ctx.Clock.SubTicksPerSecond

            let secondsLeft =
                match world.State.Flow with
                | MatchFlow.GoalPause(remaining, _, _)
                | MatchFlow.HalfTime remaining
                | MatchFlow.ExtraTimeBreak remaining -> ValueSome(float remaining / float ctx.Clock.SubTicksPerSecond)
                | _ -> ValueNone

            let stage = stageOf ctx world state elapsed secondsLeft
            announce ctx.Ctx world state stage tick buffer
            let key = settledKey ctx.Ctx world stage elapsed

            // Everyone in place and nothing changed: the bodies would only be rewritten with what they hold.
            if not (state.Settled && state.SettledKey = key) then
                // Ten looks a second are plenty for a walk; the body still moves every tick.
                if int tick % 4 = 0 || state.SettledKey <> key || tick = state.Since then
                    choose ctx.Ctx ctx.Clock.SubTicksPerSecond world state stage elapsed secondsLeft

                move ctx world state
                state.Settled <- isSettled world state
                state.SettledKey <- key

            rng
