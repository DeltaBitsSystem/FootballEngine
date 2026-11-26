namespace FootballEngine.Core.Match

/// The per-tick pipeline. The order is fixed and is itself the determinism
/// contract: drain events -> flow machine -> systems -> clock. Any reordering
/// would change every match produced from the same seed.
module Stepper =

    let private updateOfficials (world: World) =
        let ball = world.State.Ball.Position

        let refereeX, refereeY, signal =
            match world.State.Flow with
            // The award already fixes kind, side and spot, so the referee points before any plan exists.
            | MatchFlow.Restart restart ->
                let lateral = if restart.Spot.Y >= 0.0<meter> then -4.0 else 4.0

                let x, y =
                    MatchMath.pitchClamp (float restart.Spot.X - 5.0) (float restart.Spot.Y + lateral)

                x, y, RefereeSignal.RestartDirection(restart.Kind, restart.Side)
            | _ ->
                let x, y = MatchMath.pitchClamp (float ball.X - 7.0) (float ball.Y + 5.0)
                x, y, RefereeSignal.NoSignal

        let assistantX =
            MatchMath.clamp (-(float Pitch.HalfLength)) (float Pitch.HalfLength) (float ball.X)

        world.Officials <-
            { Referee =
                { X = refereeX * 1.0<meter>
                  Y = refereeY * 1.0<meter> }
              NearAssistant =
                { X = assistantX * 1.0<meter>
                  Y = -Pitch.HalfWidth }
              FarAssistant =
                { X = assistantX * 1.0<meter>
                  Y = Pitch.HalfWidth }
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

    let private addedTimeFor (ctx: SystemContext) (world: World) (g: int) (f: int) (c: int) (s: int) : int<subtick> =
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
                            FirstHalfAdded = addedTimeFor ctx world g f c s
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
                            SecondHalfAdded = addedTimeFor ctx world g2 f2 c2 s2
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
        let simTick = SimTick.ofSubTicks tick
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

        buffer.Flags <- flags

        // Most ticks sit in a flow that never counts down or emits; skipping the call spares a tuple and a state copy.
        let flow' =
            match world.State.Flow with
            | MatchFlow.Live
            | MatchFlow.Restart _
            | MatchFlow.Shootout
            | MatchFlow.MatchEnded -> world.State.Flow
            | current ->
                let next, flowEvents = Flow.tick ctx.Clock ctx.Ctx world tick current

                for ev in flowEvents do
                    buffer.Events.Add ev

                world.State <- { world.State with Flow = next }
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
        let stepKey, advanced = Rng.nextU64 rng
        rng <- advanced
        let cadence = ctx.Ctx.Config.DefensiveTransition.ReevaluateTicks

        // The barrier: the body's verdicts go to cognition and cognition's decisions to the body. The slot cache
        // is filled here because neither half may rebuild a structure the other is reading.
        CognitionLatch.latchAll world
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

        let scratch = schedule.Scratch

        let seen =
            match side.Runner with
            | ValueNone ->
                // On one thread cognition runs first, on the live teams: what it reads is then exactly the copy
                // the parallel path takes, so both paths produce the same match.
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
            | ValueSome runner ->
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

        // Cognition's events and evidence enter the record ahead of the body's, in one order on either path.
        buffer.Events.InsertRange(firstBodyEvent, side.Events)
        side.Events.Clear()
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
        match world.State.Flow with
        | MatchFlow.Live
        | MatchFlow.Restart _ ->
            let c = world.State.Clock

            world.State <-
                { world.State with
                    Clock = { c with Tick = c.Tick + 1<subtick> } }
        | _ -> ()

        // Momentum is transient by design: it must decay, or one lucky run would
        // color the rest of the match.
        if abs world.State.Momentum > 0.0001 then
            world.State <-
                { world.State with
                    Momentum = world.State.Momentum * 0.9995 }

        updateOfficials world

        world.State <-
            { world.State with
                Tick = tick + 1<subtick> }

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
