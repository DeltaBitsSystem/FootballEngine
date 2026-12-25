namespace FootballEngine.Core.Match

/// Goalkeeper distribution: restart the attack from the back with the least
/// risky option. The target is the same under any pressure — the teammate who
/// is nearest and least marked — but pressure spoils the delivery: a hurried
/// GK passes worse than a calm one.
module GK =

    let distribute (ctx: SystemContext) (rng: Rng) (world: World) (buffer: EventBuffer) (side: ClubSide) : Rng =
        let holdTicks =
            float ctx.Ctx.Config.Keeper.HoldSeconds * float ctx.Clock.SubTicksPerSecond

        match world.State.Ball.GKHoldSince with
        | Some since when float (world.State.Tick - since) < holdTicks -> rng
        | held ->
            // A held ball is released to the feet for the kick or roll; the strike then starts from the ground.
            if held.IsSome then
                MatchWorld.updateBall world (fun ball ->
                    { ball with
                        Position = { ball.Position with Z = 0.0<meter> } })

            let frame = (MatchWorld.team world side).Frame
            let gk = MatchWorld.posX frame 0
            let gkY = MatchWorld.posY frame 0
            let cfg = ctx.Ctx.Config
            let dir = MatchMath.goalDirection side

            let ownGoals, oppGoals =
                match side with
                | ClubSide.Home -> world.State.HomeScore, world.State.AwayScore
                | ClubSide.Away -> world.State.AwayScore, world.State.HomeScore

            // Late lead calls for safe short tempo management; otherwise open counter outlets upfield earn priority.
            let minute = SimulationClock.toMatchMinute world.State.Clock.Tick
            let protectLead = minute >= 75<matchMin> && ownGoals > oppGoals

            let pressure =
                MatchWorld.opponentsNear world side gk gkY (float cfg.Actions.GkDistributionPressureRadius)

            let targetSlot =
                let mutable best = -1
                let mutable bestScore = System.Double.MaxValue

                let ball = world.State.Ball.Position

                for s2 in MatchWorld.activeSlots frame do
                    if
                        s2 <> 0
                        && not (
                            MatchMath.passEntersOwnGoalArea
                                side
                                ball.X
                                ball.Y
                                (MatchWorld.posX frame s2)
                                (MatchWorld.posY frame s2)
                                cfg.Actions.PassOwnGoalAreaOverrun
                                cfg.Actions.PassOwnLineOverrun
                        )
                    then
                        let tx = MatchWorld.posX frame s2
                        let ty = MatchWorld.posY frame s2
                        let nearOpp = MatchWorld.opponentsNear world side tx ty 4.0
                        let d = MatchMath.dist gk gkY tx ty
                        let laneCtrl = SpatialControl.laneControl ctx.Ctx world side 0 s2 tx ty

                        // Fast counter launch bonus: open forward/winger beyond midfield with clear pitch control.
                        let counterDiscount =
                            if
                                not protectLead
                                && nearOpp = 0
                                && laneCtrl >= 0.62
                                && float tx * dir > 5.0
                                && (frame.SlotRoles.[s2] = SlotRole.Striker
                                    || frame.SlotRoles.[s2] = SlotRole.Winger
                                    || frame.SlotRoles.[s2] = SlotRole.AttackingMid)
                            then
                                28.0
                            else
                                0.0

                        // Lower score is better: reward pitch control along the lane, penalize marked outlets.
                        let score = d + float nearOpp * 7.5 + (1.0 - laneCtrl) * 18.0 - counterDiscount

                        if score < bestScore then
                            bestScore <- score
                            best <- s2

                best

            if pressure > 0 then
                if targetSlot >= 0 then
                    Pass.launch ctx rng world buffer side 0 targetSlot -0.25
                else
                    rng
            else if targetSlot >= 0 then
                Pass.launch ctx rng world buffer side 0 targetSlot 0.25
            else
                rng
