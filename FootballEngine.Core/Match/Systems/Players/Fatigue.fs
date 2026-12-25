namespace FootballEngine.Core.Match

/// What running costs: the fast reserve a sprint spends and rest gives back, and the match condition that only goes
/// down. It keeps its own clock because tiredness is a matter of time and pace, never of how many events the match had.
module PlayerFatigue =

    /// Ticks between two accounts. The pace of a run hardly changes in a fifth of a second.
    [<Literal>]
    let PeriodTicks = 8

    let private tire
        (ctx: MatchContext)
        (clock: SimulationClock)
        (world: World)
        (tick: int<subtick>)
        (buffer: EventBuffer)
        : unit =
        let dt = float (SimulationClock.dt clock) * float PeriodTicks
        let cfg = ctx.Config.Movement
        let signal = cfg.FatigueSignalCondition
        let decay = float cfg.ConditionDecayPerSecond * dt
        let recover = float cfg.RecoveryPerSecond * dt

        let ticking =
            world.State.Clock.Tick > 0<subtick>
            && world.State.Clock.Phase <> ClockPhase.HalfTime

        let critical = float cfg.CriticalSpeed
        let reserveDistance = float cfg.ReserveDistance
        let refillSeconds = float cfg.ReserveRefillSeconds
        let effortSpeed = float cfg.ConditionEffortSpeed
        let effortSpeedSq = effortSpeed * effortSpeed
        let effortExp = cfg.ConditionEffortExponent

        for side in MatchWorld.sides do
            let team = MatchWorld.team world side
            let frame = team.Frame

            for slot in MatchWorld.activeSlots frame do
                let c = float frame.Condition.[slot]
                let vx0 = float frame.VelX.[slot]
                let vy0 = float frame.VelY.[slot]
                let speed = sqrt (vx0 * vx0 + vy0 * vy0)

                // The fast reserve (D'): running above critical speed spends it metre by metre; below, it refills
                // toward full, faster the easier he runs.
                let reserve = float frame.Reserve.[slot]

                let nextReserve =
                    if speed > critical then
                        reserve - (speed - critical) * dt / reserveDistance
                    else
                        reserve + (1.0 - reserve) * (1.0 - speed / critical) * dt / refillSeconds

                frame.Reserve.[slot] <- float32 (MatchMath.clamp01 nextReserve)

                if ticking then
                    // Tiredness follows effort: condition decays by actual
                    // running speed, and stops (halftime) recover it.
                    let running =
                        let vx = float frame.VelX.[slot]
                        let vy = float frame.VelY.[slot]
                        let speedSq = vx * vx + vy * vy

                        let effort =
                            if effortExp = 2.0 then speedSq / effortSpeedSq
                            elif effortExp = 1.0 then sqrt speedSq / effortSpeed
                            else (sqrt speedSq / effortSpeed) ** effortExp

                        MatchMath.clamp cfg.ConditionEffortFloor 1.0 effort

                    // A fitter man pays less for the same running.
                    let stamina = float (MatchWorld.profileOf ctx side slot).Stamina / 100.0
                    let cost = max 0.2 (1.0 + float cfg.StaminaDrainGain * (0.6 - stamina))
                    let stored = float32 (MatchMath.clamp01 (c - decay * running * cost))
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
            tire ctx.Ctx ctx.Clock world world.State.Tick buffer
            rng
