namespace FootballEngine.Core.Match

/// The per-tick pipeline. The order is fixed and is itself the determinism
/// contract: drain events -> flow machine -> systems -> clock. Any reordering
/// would change every match produced from the same seed.
module Stepper =

    let private wrapAngle (angle: float) =
        let turn = 2.0 * System.Math.PI
        angle - turn * floor ((angle + System.Math.PI) / turn)

    /// One step toward a stand at bounded speed: he accelerates to his run speed and brakes to stop on the stand
    /// (v^2 = 2ad), so a far stand is reached at a run and a near one at a walk.
    let private moveOfficial
        (ctx: SystemContext)
        (dt: float)
        (topSpeed: float)
        (lookX: float)
        (lookY: float)
        (targetX: float)
        (targetY: float)
        (official: MatchOfficial)
        : MatchOfficial =
        let cfg = ctx.Ctx.Config.Referee
        let accel = float cfg.OfficialAcceleration
        let dx = targetX - float official.X
        let dy = targetY - float official.Y
        let d2 = dx * dx + dy * dy
        let vx0 = float official.Vx
        let vy0 = float official.Vy

        let struct (x, y, vx, vy, speed) =
            if d2 <= 1e-12 && vx0 = 0.0 && vy0 = 0.0 then
                struct (targetX, targetY, 0.0, 0.0, 0.0)
            else
                let distance = sqrt d2
                let wanted = min topSpeed (sqrt (2.0 * accel * distance))

                let struct (wx, wy) =
                    if distance > 1e-6 then
                        struct (dx / distance * wanted, dy / distance * wanted)
                    else
                        struct (0.0, 0.0)

                let cx = wx - vx0
                let cy = wy - vy0
                let change = sqrt (cx * cx + cy * cy)
                let limit = accel * dt

                let struct (vx1, vy1) =
                    if change > limit then
                        struct (vx0 + cx / change * limit, vy0 + cy / change * limit)
                    else
                        struct (wx, wy)

                let speed1 = sqrt (vx1 * vx1 + vy1 * vy1)

                // A step that would carry him past the stand ends on it, so the braking never oscillates about it.
                if speed1 * dt >= distance then
                    struct (targetX, targetY, 0.0, 0.0, 0.0)
                else
                    struct (float official.X + vx1 * dt, float official.Y + vy1 * dt, vx1, vy1, speed1)

        let desired =
            if speed > float cfg.OfficialFacePlaySpeed then
                atan2 vy vx
            else
                atan2 (lookY - y) (lookX - x)

        let turn = wrapAngle (desired - official.Facing)

        let turning =
            Locomotion.turnRate ctx.Ctx.Config.Movement speed dt official.Turning turn

        let gait =
            if speed = 0.0 then
                official.Gait
            else
                let cycles =
                    Gait.cyclesPerSecond ctx.Ctx.Config.Gait PhysicalMorphology.standard speed

                let g = float32 (Gait.wrap (float official.Gait + cycles * dt))
                // Single precision can round a phase just below one up to one, outside the published range.
                if g >= 1.0f then 0.0f else g

        { X = x * 1.0<meter>
          Y = y * 1.0<meter>
          Vx = vx * 1.0<meterPerSecond>
          Vy = vy * 1.0<meterPerSecond>
          Facing = wrapAngle (official.Facing + turning * dt)
          Turning = turning
          Gait = gait }

    /// Law 11 is judged level with the second-last defender or the ball, whichever is nearer the goal line. Each
    /// assistant holds that line for the goal at the end of his half, and never crosses halfway.
    let private offsideLine (world: World) (goalSign: float) =
        let defending =
            if float (MatchMath.ownGoalX ClubSide.Home) * goalSign > 0.0 then
                ClubSide.Home
            else
                ClubSide.Away

        let frame = (MatchWorld.team world defending).Frame
        let posX = frame.PosX
        let active = MatchWorld.activeSlots frame
        let mutable deepest = -infinity
        let mutable second = -infinity

        for i = 0 to active.Length - 1 do
            let depth = goalSign * float posX[active[i]]

            if depth > deepest then
                second <- deepest
                deepest <- depth
            elif depth > second then
                second <- depth

        let ball = goalSign * float world.State.Ball.Position.X
        goalSign * min (float Pitch.HalfLength) (max 0.0 (max second ball))

    let private updateOfficials (ctx: SystemContext) (world: World) =
        // Every tick: a step every fourth tick moved four ticks of distance at once, so a running assistant jumped in
        // the replay, and the referee reached a dropped-ball stand up to three ticks late.
        do
            let referee = ctx.Ctx.Config.Referee
            let ball = world.State.Ball.Position
            let dt = 1.0 / float ctx.Clock.SubTicksPerSecond

            let struct (refereeX, refereeY, signal) =
                match world.State.Flow with
                // After a goal he walks to the stand he takes for the kick-off, the same one the restart below
                // gives him, so the award does not send him anywhere new.
                | MatchFlow.GoalPause _ ->
                    struct (-float referee.RefereeRestartBehind,
                            -float referee.RefereeRestartSide,
                            RefereeSignal.NoSignal)
                // He holds his place while the review runs: there is no play to follow, and the ball is in the net.
                | MatchFlow.VARReview _ ->
                    struct (float world.Officials.Referee.X, float world.Officials.Referee.Y, RefereeSignal.NoSignal)
                | MatchFlow.Restart restart when restart.Kind = SetPieceKind.DroppedBall ->
                    let struct (x, y) = OfficialStand.drop ctx.Ctx world restart
                    struct (x, y, RefereeSignal.RestartDirection(restart.Kind, restart.Side))
                // The award already fixes kind, side and spot, so the referee points before any plan exists.
                // Standard FIFA diagonal positioning keeps the referee clear of run-ups and the 6-yard box.
                | MatchFlow.Restart restart ->
                    let d = MatchMath.goalDirection restart.Side

                    let x, y =
                        match restart.Kind with
                        | SetPieceKind.Corner ->
                            let gx = float (MatchMath.goalX restart.Side)
                            let oppY = if restart.Spot.Y >= 0.0<meter> then -14.0 else 14.0
                            MatchMath.pitchClamp (gx - 19.0 * d) oppY
                        | SetPieceKind.GoalKick ->
                            let ox = float (MatchMath.ownGoalX restart.Side)
                            MatchMath.pitchClamp (ox + 26.0 * d) -11.0
                        | SetPieceKind.ThrowIn ->
                            let infield = if restart.Spot.Y >= 0.0<meter> then -11.5 else 11.5
                            MatchMath.pitchClamp (float restart.Spot.X - 4.0 * d) (float restart.Spot.Y + infield)
                        | SetPieceKind.Penalty ->
                            let gx = float (MatchMath.goalX restart.Side)
                            MatchMath.pitchClamp (gx - 14.5 * d) 11.5
                        | _ ->
                            let side = float referee.RefereeRestartSide
                            let lateral = if restart.Spot.Y >= 0.0<meter> then -side else side

                            let inward =
                                if restart.Spot.X >= 0.0<meter> then
                                    -float referee.RefereeRestartBehind
                                else
                                    float referee.RefereeRestartBehind

                            MatchMath.pitchClamp (float restart.Spot.X + inward) (float restart.Spot.Y + lateral)

                    struct (x, y, RefereeSignal.RestartDirection(restart.Kind, restart.Side))
                | _ ->
                    let x, y =
                        MatchMath.pitchClamp
                            (float ball.X - float referee.RefereeTrailBehind)
                            (float ball.Y + float referee.RefereeTrailSide)

                    struct (x, y, RefereeSignal.NoSignal)

            let officials = world.Officials
            let lookX, lookY = float ball.X, float ball.Y
            let assistantY = float Pitch.HalfWidth + float referee.AssistantOutside

            // At a corner or a throw on his side the offside line runs through the ball; he gives the taker room by
            // stepping back along his line toward halfway.
            let nearX =
                let x = offsideLine world 1.0

                match world.State.Flow with
                | MatchFlow.Restart restart ->
                    let clearance = float referee.AssistantRestartClearance
                    let dy = -assistantY - float restart.Spot.Y
                    let reach = clearance * clearance - dy * dy

                    if reach > 0.0 && abs (x - float restart.Spot.X) < sqrt reach then
                        float restart.Spot.X - float (sign restart.Spot.X) * sqrt reach
                    else
                        x
                | _ -> x

            let farX =
                let x = offsideLine world (-1.0)

                match world.State.Flow with
                | MatchFlow.Restart restart ->
                    let clearance = float referee.AssistantRestartClearance
                    let dy = assistantY - float restart.Spot.Y
                    let reach = clearance * clearance - dy * dy

                    if reach > 0.0 && abs (x - float restart.Spot.X) < sqrt reach then
                        float restart.Spot.X - float (sign restart.Spot.X) * sqrt reach
                    else
                        x
                | _ -> x

            let refereePace =
                match world.State.Flow with
                | MatchFlow.GoalPause _
                // An official slower than a walk at full run walks no faster than he can run.
                | MatchFlow.VARReview _ -> min (float referee.OfficialWalkSpeed) (float referee.OfficialRunSpeed)
                | _ -> float referee.OfficialRunSpeed

            let run = float referee.OfficialRunSpeed

            world.Officials <-
                { Referee = moveOfficial ctx dt refereePace lookX lookY refereeX refereeY officials.Referee
                  NearAssistant = moveOfficial ctx dt run lookX lookY nearX (-assistantY) officials.NearAssistant
                  FarAssistant = moveOfficial ctx dt run lookX lookY farX assistantY officials.FarAssistant
                  Signal = signal }

    let private stoppageFingerprint (world: World) : int =
        let g = world.State.HomeScore + world.State.AwayScore
        let f = world.Home.Stats.Fouls + world.Away.Stats.Fouls

        let c =
            world.Home.Cards.Yellows
            + world.Away.Cards.Yellows
            + world.Home.Cards.Reds
            + world.Away.Cards.Reds

        let s = world.Home.SubsUsed + world.Away.SubsUsed
        g * 10000 + f * 100 + c * 10 + s

    let private addedTimeFor (ctx: SystemContext) (g: int) (f: int) (c: int) (s: int) : int<subtick> =
        let cfg = ctx.Ctx.Config.Match

        let sec =
            (float cfg.StoppageBasePerHalf)
            + float g * float cfg.StoppagePerGoal
            + float f * float cfg.StoppagePerFoul
            + float c * float cfg.StoppagePerCard
            + float s * float cfg.StoppagePerSub

        let clamped = min sec (float cfg.StoppageMax)
        int (round (clamped * float ctx.Clock.SubTicksPerSecond)) * 1<subtick>

    let private decideStoppage (ctx: SystemContext) (world: World) (playClock: PlayClock) : unit =
        let minute = PlayClock.toMatchMinute playClock

        if minute = 44<matchMin> && world.State.Stoppage.FirstHalfAdded = 0<subtick> then
            let g = world.State.HomeScore + world.State.AwayScore
            let f = world.Home.Stats.Fouls + world.Away.Stats.Fouls

            let c =
                world.Home.Cards.Yellows
                + world.Away.Cards.Yellows
                + world.Home.Cards.Reds
                + world.Away.Cards.Reds

            let s = world.Home.SubsUsed + world.Away.SubsUsed

            world.State <-
                { world.State with
                    Stoppage =
                        { world.State.Stoppage with
                            FirstHalfAdded = addedTimeFor ctx g f c s
                            Half1Fingerprint = stoppageFingerprint world } }
        elif minute = 89<matchMin> && not world.State.Stoppage.Decided then
            let fp1 = world.State.Stoppage.Half1Fingerprint
            let fp2 = stoppageFingerprint world
            // Only second-half incidents count for added time: the first-half
            // fingerprint is subtracted, so stoppage is never double-counted.
            let h2 = max 0 (fp2 - fp1)
            let g2 = h2 / 10000
            let rem = h2 % 10000
            let f2 = rem / 100
            let rem2 = rem % 100
            let c2 = rem2 / 10
            let s2 = rem2 % 10

            world.State <-
                { world.State with
                    Stoppage =
                        { world.State.Stoppage with
                            SecondHalfAdded = addedTimeFor ctx g2 f2 c2 s2
                            Decided = true } }

    let stepInto
        (schedule: CompiledSchedule)
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (output: MatchEvent[])
        : struct (Rng * World * int) =
        let tick = world.State.Tick
        let playClock = MatchClock.playClock world.State.Clock
        let mutable flags = { EventFlags.Bits = 0UL }
        let applied = buffer.Applied
        buffer.Applied.Clear()
        let mutable appliedCount = 0

        // Takes and returns the count so no closure captures a mutable, which would box it per tick.
        let recordApplied (count: int) (ev: MatchEvent) : int =
            if count >= output.Length then
                invalidOp "the per-tick applied event buffer is too small"

            applied.Add ev
            output[count] <- ev

            if world.Observation.Enabled then
                let cause =
                    match ev.Data with
                    | EventData.RestartPlanned { Id = id }
                    | EventData.RestartAuthorized id
                    | EventData.RestartCommandIssued(id, _)
                    | EventData.RestartContact(id, _, _)
                    | EventData.RestartCompleted id
                    | EventData.RestartPlanChanged(id, _) -> ValueSome(RestartReference id)
                    | _ -> world.Observation.ConsumeCause ev

                world.Observation.Record(ev.Tick, cause, EventCommitted ev) |> ignore

            count + 1

        let pendingCount = buffer.Events.Count

        // Event reducers only write Applied/world state; removing the processed
        // prefix afterward preserves newly queued events without copying it.
        for index = 0 to pendingCount - 1 do
            let ev = buffer.Events[index]

            if EventApply.applyBuffered ctx.Ctx world buffer ev then
                let k = MatchEvent.kind ev
                appliedCount <- recordApplied appliedCount ev
                flags <- EventFlags.union flags (EventFlags.ofKind k)
                EventWindow.push world.Home.EventWindow ev.Tick k
                EventWindow.push world.Away.EventWindow ev.Tick k

        if pendingCount > 0 then
            buffer.Events.RemoveRange(0, pendingCount)

        MatchWorld.trackHolder world

        buffer.Flags <- flags

        // Most ticks sit in a flow that never counts down or emits; skipping the call spares a tuple and a state copy.
        let flow' =
            match world.State.Flow with
            | MatchFlow.Live
            | MatchFlow.Restart _
            | MatchFlow.Shootout
            | MatchFlow.MatchEnded -> world.State.Flow
            | current ->
                let next, flowEvents = Flow.tick ctx.Ctx world tick current

                for ev in flowEvents do
                    buffer.Events.Add ev

                world.State.Flow <- next
                next

        // VAR verdict is decided only at review expiry, from the snapshot taken at
        // goal time — never re-simulated, so the outcome is deterministic.
        match flow' with
        | MatchFlow.VARReview(0<tickDelta>, _) ->
            let scoring =
                world.State.VARReview
                |> Option.map (fun review -> review.ScoringSide)
                |> Option.orElse world.State.LastAttackingClub
                |> Option.defaultValue ClubSide.Home

            let verdict =
                if RefereeVAR.isOffside ctx.Ctx world scoring then
                    VARResult.GoalOverturned
                else
                    VARResult.GoalStands

            buffer.Events.Add
                { Tick = tick
                  Data = EventData.VARDecision verdict }
        | _ -> ()

        let mutable rng = rng

        match world.State.Advantage with
        | AdvantageState.AdvantagePending(incident, expiresAt) when tick >= expiresAt ->
            buffer.Events.Add
                { Tick = tick
                  Data = EventData.AdvantageExpired incident.Side }
        | _ -> ()

        // A shootout is played kick by kick: each one is a penalty restart taken by the players, and the next is
        // awarded only once the last is decided and its pause has run.
        if world.State.Flow = MatchFlow.Shootout then
            let book = world.State.Shootout

            if not book.Scheduled then
                buffer.Events.Add
                    { Tick = tick
                      Data = EventData.ShootoutStarted }
            elif not book.Complete && book.InFlight.IsNone && tick >= book.NextKickAt then
                if Shootout.decided ctx.Ctx.Config.Match.ShootoutRounds book then
                    buffer.Events.Add
                        { Tick = tick
                          Data = EventData.ShootoutFinished }
                else
                    let side = Shootout.nextSide book

                    buffer.Events.Add
                        { Tick = tick
                          Data = EventData.SetPieceAt(SetPieceKind.Penalty, side, MatchMath.goalX side, 0.0<meter>) }

        // The match stream advances by exactly one draw per tick whatever the systems consume; each system gets
        // its own stream from that draw (see Rng.stream).
        let struct (stepKey, advanced) = Rng.nextU64 rng
        rng <- advanced
        let cadence = ctx.Ctx.Config.DefensiveTransition.ReevaluateTicks

        // The barrier: the body's verdicts go to cognition and cognition's decisions to the body. The slot cache
        // is filled here because neither half may rebuild a structure the other is reading.
        let scratch = schedule.Scratch
        CognitionLatch.latchAll ctx.Ctx ctx.Clock.SubTicksPerSecond world flags
        MatchWorld.activeSlots world.Home.Frame |> ignore
        MatchWorld.activeSlots world.Away.Frame |> ignore

        let side = world.Cognition

        let cognitionBuffer =
            match side.Buffer with
            | ValueSome cognition -> cognition
            | ValueNone ->
                let cognition =
                    { Events = side.Events
                      Flags = flags
                      Applied = buffer.Applied }

                side.Buffer <- ValueSome cognition
                cognition

        cognitionBuffer.Flags <- flags
        cognitionBuffer.Applied <- buffer.Applied
        let firstBodyEvent = buffer.Events.Count

        let hasCognition =
            scratch.PrepareCognition(tick, playClock, flags.Bits, int cadence, FlowGate.bitOf world.State.Flow)

        if not hasCognition then
            scratch.Begin(ctx, stepKey, tick, playClock, flags.Bits, int cadence, world, buffer, world, cognitionBuffer)

            scratch.RunBody()
        else
            let isRestartFlow =
                match world.State.Flow with
                | MatchFlow.Restart _ -> true
                | _ -> false

            let seen =
                match side.Runner with
                | ValueSome runner when scratch.ShouldOffloadCognition isRestartFlow ->
                    let view = CognitionView.refresh world

                    scratch.Begin(
                        ctx,
                        stepKey,
                        tick,
                        playClock,
                        flags.Bits,
                        int cadence,
                        world,
                        buffer,
                        view,
                        cognitionBuffer
                    )

                    runner.Start scratch.CognitionAction
                    scratch.RunBody()
                    runner.Join()
                    CognitionView.commit view world
                    view
                | _ ->
                    // On one thread (or trivial cognition ticks) cognition runs first on the live teams: what it
                    // reads is then exactly the copy the parallel path takes, so both paths produce the same match.
                    let direct = CognitionView.direct world

                    scratch.Begin(
                        ctx,
                        stepKey,
                        tick,
                        playClock,
                        flags.Bits,
                        int cadence,
                        world,
                        buffer,
                        direct,
                        cognitionBuffer
                    )

                    scratch.RunCognition()
                    scratch.RunBody()
                    direct

            // Cognition's events and evidence enter the record ahead of the body's, in one order on either path.
            if side.Events.Count > 0 then
                if firstBodyEvent = buffer.Events.Count then
                    for i = 0 to side.Events.Count - 1 do
                        buffer.Events.Add side.Events[i]
                else
                    buffer.Events.InsertRange(firstBodyEvent, side.Events)

                side.Events.Clear()

            if seen.Observation.Enabled then
                seen.Observation.Flush()

        // Stoppage must be computed before boundary checks: the half ends at
        // 90 + added, so added time has to exist before the whistle fires.
        decideStoppage ctx world playClock

        match world.State.Flow, world.State.Clock.Phase with
        | (MatchFlow.Live | MatchFlow.Restart _), ClockPhase.FirstHalf ->
            let added = world.State.Stoppage.FirstHalfAdded

            if PlayClock.value playClock >= 108000<subtick> + added then
                buffer.Events.Add
                    { Tick = tick
                      Data = EventData.HalfTime }
        | (MatchFlow.Live | MatchFlow.Restart _), ClockPhase.SecondHalf ->
            let added = world.State.Stoppage.SecondHalfAdded

            if PlayClock.value playClock >= 216000<subtick> + added then
                buffer.Events.Add
                    { Tick = tick
                      Data = EventData.FullTime }
        | (MatchFlow.Live | MatchFlow.Restart _), ClockPhase.ExtraTimeFirstHalf ->
            let period =
                SimulationClock.secondsToSubTicks ctx.Clock ctx.Ctx.Config.Match.ExtraTimePeriodDuration

            if PlayClock.value playClock >= 216000<subtick> + period then
                buffer.Events.Add
                    { Tick = tick
                      Data = EventData.HalfTime }
        | (MatchFlow.Live | MatchFlow.Restart _), ClockPhase.ExtraTimeSecondHalf ->
            let period =
                SimulationClock.secondsToSubTicks ctx.Clock ctx.Ctx.Config.Match.ExtraTimePeriodDuration

            if PlayClock.value playClock >= 216000<subtick> + period * 2 then
                buffer.Events.Add
                    { Tick = tick
                      Data = EventData.FullTime }
        | _ -> ()

        // Clock advances only during play and restarts.
        let running =
            match world.State.Flow with
            | MatchFlow.Live
            | MatchFlow.Restart _ -> true
            | _ -> false

        let stateNow = world.State
        let c = stateNow.Clock

        if running <> c.Running then
            buffer.Events.Add
                { Tick = tick
                  Data = EventData.PlayClockChanged(running, c.Tick) }

        // Momentum is transient by design: it must decay, or one lucky run would color the rest of the match.
        let nextMomentum =
            if abs stateNow.Momentum > 0.0001 then
                stateNow.Momentum * 0.9995
            else
                stateNow.Momentum

        // Update officials before advancing the tick, then write Clock, Momentum and Tick in one state record copy.
        updateOfficials ctx world

        stateNow.Clock <-
            { c with
                Tick = (if running then c.Tick + 1<subtick> else c.Tick)
                Running = running }

        stateNow.Momentum <- nextMomentum
        stateNow.Tick <- tick + 1<subtick>

        struct (rng, world, appliedCount)

    /// Test and tooling adapter. Runtime sessions use stepInto so no mutable
    /// collection escapes the tick owner.
    let step
        (systems: SystemSpec list)
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        : Rng * World * ResizeArray<MatchEvent> =
        let output = Array.zeroCreate<MatchEvent> 256

        let struct (rng', world', count) =
            stepInto (ScheduleCompiler.compile systems) ctx rng world buffer output

        let applied = ResizeArray<MatchEvent>(count)

        for i = 0 to count - 1 do
            applied.Add output[i]

        rng', world', applied
