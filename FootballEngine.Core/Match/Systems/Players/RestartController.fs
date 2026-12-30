namespace FootballEngine.Core.Match

open FootballEngine

/// World half of a restart and the owner of its phase transitions. Awarding and planning arrive as events
/// reduced by EventApply; this controller owns authorization, command issue, contact observation and the
/// single return to live play.
module RestartController =

    let private setRestart world state =
        world.State <-
            { world.State with
                Flow = MatchFlow.Restart state }

    let private secondsOf (ctx: SystemContext) (ticks: int<subtick>) : float =
        float ticks / float ctx.Clock.SubTicksPerSecond

    let private subticksOf (ctx: SystemContext) (seconds: float<second>) : int<subtick> =
        int (round (float seconds * float ctx.Clock.SubTicksPerSecond)) * 1<subtick>

    /// Deterministic unit draw in [-1, 1] from a restart's identity and award tick, so setup timing varies
    /// naturally across restarts without touching the sporting RNG or shifting replays.
    let private prepJitter (plan: RestartPlan) : float =
        let (RestartId raw) = plan.Id
        let mutable z = raw ^^^ (uint64 (int plan.AwardTick) * 0x9E3779B97F4A7C15UL)
        z <- (z ^^^ (z >>> 30)) * 0xBF58476D1CE4E5B9UL
        z <- (z ^^^ (z >>> 27)) * 0x94D049BB133111EBUL
        z <- z ^^^ (z >>> 31)
        let u = float (z >>> 11) / 9007199254740992.0
        u * 2.0 - 1.0

    /// Law-driven base time the referee gives a kind before it may be taken; short free kicks resume briskly while
    /// direct free kicks wait for the wall.
    let preparationOf (cfg: SetPieceConfig) (plan: RestartPlan) : float<second> =
        match plan.Kind, plan.Action with
        | SetPieceKind.Penalty, _ when
            (match plan.Cause with
             | RestartCause.ShootoutKick _ -> true
             | _ -> false)
            ->
            cfg.ShootoutKickPrep
        | SetPieceKind.KickOff, _ -> cfg.KickOffPrep
        | SetPieceKind.ThrowIn, _ -> cfg.ThrowInPrep
        | SetPieceKind.Corner, _ -> cfg.CornerPrep
        | SetPieceKind.GoalKick, _ -> cfg.GoalKickPrep
        | SetPieceKind.FreeKick, RestartAction.RestartShot _ -> cfg.DirectFreeKickPrep
        | (SetPieceKind.FreeKick | SetPieceKind.IndirectFreeKick), RestartAction.RestartPass _ -> cfg.QuickFreeKickPrep
        | SetPieceKind.FreeKick, _
        | SetPieceKind.IndirectFreeKick, _ -> cfg.FreeKickPrep
        | SetPieceKind.Penalty, _ -> cfg.PenaltyPrep
        | SetPieceKind.DroppedBall, _ -> cfg.DroppedBallPrep

    /// Effective preparation time for this specific restart: base kind timing modulated by natural human spread and
    /// match-state urgency (a trailing side hurries late; a leading side manages the clock).
    let private preparationFor (ctx: SystemContext) (world: World) (plan: RestartPlan) : float =
        let cfg = ctx.Ctx.Config.SetPiece
        let roam = ctx.Ctx.Config.StoppageRoam
        let baseSec = float (preparationOf cfg plan)

        let urgency =
            match plan.Kind with
            | SetPieceKind.KickOff
            | SetPieceKind.Penalty
            | SetPieceKind.DroppedBall -> 1.0
            | _ ->
                let ownGoals, oppGoals =
                    if plan.Side = ClubSide.Home then
                        world.State.HomeScore, world.State.AwayScore
                    else
                        world.State.AwayScore, world.State.HomeScore

                let minute = PlayClock.toMatchMinute (MatchClock.playClock world.State.Clock)

                if ownGoals < oppGoals && minute >= roam.HurryMinute then
                    cfg.PrepHurryScale
                elif ownGoals > oppGoals && minute >= roam.TimeWasteMinute then
                    cfg.PrepDelayScale
                else
                    1.0

        let spread = 1.0 + cfg.PrepVariance * prepJitter plan
        max 0.5 (baseSec * urgency * spread)

    /// The settle watch belongs to the restart being set up and is re-sampled every StallWindowSeconds. It is kept on
    /// World because the controller is the only system that reads or writes it; a new restart starts an empty watch.
    let private refreshWatch (ctx: SystemContext) (world: World) (plan: RestartPlan) : RestartSettleWatch =
        let now = world.State.Tick
        let cfg = ctx.Ctx.Config.SetPiece
        let window = subticksOf ctx cfg.StallWindowSeconds

        match world.RestartSettle with
        | ValueSome watch when
            watch.Restart = plan.Id
            && watch.Sampled.Length = plan.Targets.Length
            && now - watch.Since < window
            ->
            watch
        | existing ->
            let targets = plan.Targets
            let current = Array.zeroCreate<Vec2> targets.Length

            for i = 0 to targets.Length - 1 do
                let target = targets[i]

                current[i] <-
                    match MatchWorld.slotIndex ctx.Ctx target.Side target.Player with
                    | -1 -> Vec2.create 0.0<meter> 0.0<meter>
                    | slot ->
                        let frame = (MatchWorld.team world target.Side).Frame
                        Vec2.create (MatchWorld.posX frame slot) (MatchWorld.posY frame slot)

            let stallDistance = float cfg.StallDistance

            let watch =
                match existing with
                | ValueSome watch when watch.Restart = plan.Id && watch.Sampled.Length = current.Length ->
                    // At a throw-in the stall is judged by progress toward the mark rather than by movement: a
                    // team-mate jostled around a body keeps moving without coming closer and held the throw.
                    let stalled = Array.zeroCreate<bool> current.Length

                    for i = 0 to current.Length - 1 do
                        stalled[i] <-
                            if plan.Kind = SetPieceKind.ThrowIn then
                                let mark = targets[i].Position
                                let now' = MatchMath.dist current[i].X current[i].Y mark.X mark.Y
                                let before = MatchMath.dist watch.Sampled[i].X watch.Sampled[i].Y mark.X mark.Y
                                float (before - now') < stallDistance
                            else
                                let moved =
                                    MatchMath.dist current[i].X current[i].Y watch.Sampled[i].X watch.Sampled[i].Y

                                moved < stallDistance

                    { watch with
                        Since = now
                        Sampled = current
                        Stalled = stalled }
                | _ ->
                    { Restart = plan.Id
                      Since = now
                      Sampled = current
                      Stalled = Array.create targets.Length false }

            world.RestartSettle <- ValueSome watch
            watch

    /// Every player on the pitch stands within the settle tolerance of his mark, or has stalled short of it: a body in
    /// the way holds him, and he will not come closer while the restart waits for him.
    let private settled (ctx: SystemContext) (world: World) (plan: RestartPlan) (watch: RestartSettleWatch) : bool =
        let tolerance = float ctx.Ctx.Config.SetPiece.SettleTolerance

        // A throw-in is taken as soon as the thrower and the team-mates he can find are there; the referee does not
        // wait for the rest of the pitch to reshape, which held every throw for over ten seconds.
        let waitsFor (target: RestartTarget) =
            plan.Kind <> SetPieceKind.ThrowIn
            || target.Player = plan.Executor
            || (match plan.Action with
                | RestartAction.RestartPass receiver -> target.Player = receiver
                | _ -> false)
            || (target.Side = plan.Side
                && MatchMath.dist target.Position.X target.Position.Y plan.Spot.X plan.Spot.Y
                   <= float ctx.Ctx.Config.SetPiece.ThrowInSettleRadius)

        let targets = plan.Targets
        let mutable ok = true
        let mutable i = 0

        while ok && i < targets.Length do
            let target = targets[i]

            if waitsFor target then
                match MatchWorld.slotIndex ctx.Ctx target.Side target.Player with
                | -1 -> ()
                | slot ->
                    let frame = (MatchWorld.team world target.Side).Frame

                    if MatchWorld.isActive frame slot && not watch.Stalled.[i] then
                        // A throw-in runner is sent to where his check run ends before the throw, so that is where he
                        // is set; measured against his mark he was never set and held the throw until he stalled.
                        let point =
                            match target.Run with
                            | ValueSome run when plan.Kind = SetPieceKind.ThrowIn -> run
                            | _ -> target.Position

                        let dx = float (MatchWorld.posX frame slot) - float point.X
                        let dy = float (MatchWorld.posY frame slot) - float point.Y

                        // A throw-in runner still arriving at full speed runs past a ball thrown to his point.
                        let still =
                            plan.Kind <> SetPieceKind.ThrowIn
                            || (let vx = float frame.VelX[slot]
                                let vy = float frame.VelY[slot]
                                sqrt (vx * vx + vy * vy) <= float ctx.Ctx.Config.SetPiece.ThrowInSettleSpeed)

                        if not (sqrt (dx * dx + dy * dy) <= tolerance && still) then
                            ok <- false

            i <- i + 1

        ok

    /// A thrower does not throw to a man who is being closed down: the throw waits until the planned receiver or a
    /// short option has ThrowInFreeDistance to his nearest opponent.
    let private someoneFree (ctx: SystemContext) (world: World) (plan: RestartPlan) : bool =
        plan.Kind <> SetPieceKind.ThrowIn
        || (let free = float ctx.Ctx.Config.SetPiece.ThrowInFreeDistance
            let frame = (MatchWorld.team world plan.Side).Frame

            plan.Targets
            |> Array.exists (fun t ->
                let candidate =
                    t.Side = plan.Side
                    && (t.Role = RestartRole.ShortOption
                        || (match plan.Action with
                            | RestartAction.RestartPass receiver -> t.Player = receiver
                            | _ -> false))

                candidate
                && (match MatchWorld.slotIndex ctx.Ctx t.Side t.Player with
                    | -1 -> false
                    | slot ->
                        let x, y = MatchWorld.posX frame slot, MatchWorld.posY frame slot

                        match MatchWorld.nearestActive world (MatchWorld.oppOf plan.Side) x y free with
                        | Some _ -> false
                        | None -> true)))

    /// The law of the restart, read where the players stand: at a kick-off every player in his own half and every
    /// opponent outside the centre circle (Law 8); at a free kick or corner opponents 9.15 m away, save defenders on
    /// their own goal line between the posts at an indirect free kick (Laws 13, 17); at a throw-in opponents 2 m away
    /// (Law 15). The other kinds are held by their marks and checked by RestartRules.
    let private lawful (ctx: SystemContext) (world: World) (plan: RestartPlan) : bool =
        let tolerance = float ctx.Ctx.Config.SetPiece.RestartLawTolerance
        let sx, sy = float plan.Spot.X, float plan.Spot.Y
        let opponents = MatchWorld.oppOf plan.Side
        let oppFrame = (MatchWorld.team world opponents).Frame

        let oppTeam = MatchWorld.team world opponents

        // A player still walking to a mark on the far side of the ball is clear now but will cross the zone while
        // the kick is run up, so the rest of his path to the mark must stay clear too.
        let pathClear (required: float) (x: float) (y: float) (slot: int) =
            let pid = oppTeam.RosterIds.[slot]

            match plan.Targets |> Array.tryFind (fun t -> t.Player = pid) with
            | None -> true
            | Some t ->
                let tx, ty = float t.Position.X, float t.Position.Y
                let dx, dy = tx - x, ty - y
                let len2 = dx * dx + dy * dy

                let f =
                    if len2 < 1e-9 then
                        0.0
                    else
                        max 0.0 (min 1.0 (((sx - x) * dx + (sy - y) * dy) / len2))

                let cx, cy = x + f * dx, y + f * dy
                sqrt ((cx - sx) ** 2.0 + (cy - sy) ** 2.0) >= required

        let opponentsClear (required: float) (exempt: float -> float -> bool) =
            MatchWorld.activeSlots oppFrame
            |> Array.forall (fun slot ->
                let x, y =
                    float (MatchWorld.posX oppFrame slot), float (MatchWorld.posY oppFrame slot)

                let ahead = float ctx.Ctx.Config.SetPiece.RestartLawLookahead
                let fx = x + float oppFrame.VelX.[slot] * ahead
                let fy = y + float oppFrame.VelY.[slot] * ahead

                exempt x y
                // The full distance, not less the tolerance: a player still easing to a stop drifts a few tenths
                // of a metre inward while the taker runs up.
                || (sqrt ((x - sx) ** 2.0 + (y - sy) ** 2.0) >= required
                    && sqrt ((fx - sx) ** 2.0 + (fy - sy) ** 2.0) >= required
                    && pathClear required x y slot))

        match plan.Kind with
        | SetPieceKind.KickOff ->
            [ ClubSide.Home; ClubSide.Away ]
            |> List.forall (fun side ->
                let frame = (MatchWorld.team world side).Frame
                let own = float (sign (float (MatchMath.ownGoalX side)))

                MatchWorld.activeSlots frame
                |> Array.forall (fun slot -> float (MatchWorld.posX frame slot) * own >= -tolerance))
            && opponentsClear SetPieceLayout.CentreCircleRadius (fun _ _ -> false)
        | SetPieceKind.Corner
        | SetPieceKind.FreeKick -> opponentsClear (float ctx.Ctx.Config.SetPiece.WallDistance) (fun _ _ -> false)
        | SetPieceKind.IndirectFreeKick ->
            let goalLine = float (MatchMath.ownGoalX opponents)

            opponentsClear (float ctx.Ctx.Config.SetPiece.WallDistance) (fun x y ->
                abs (x - goalLine) <= tolerance && abs y <= float Pitch.GoalHalfWidth)
        | SetPieceKind.ThrowIn -> opponentsClear SetPieceLayout.ThrowInOpponentDistance (fun _ _ -> false)
        | _ -> true

    /// Authorization waits for the kind's preparation and for the players to settle. The referee stops waiting
    /// once the preparation has run for MaxSetupExtraSeconds more, so a restart never waits for ever.
    let private setUp
        (ctx: SystemContext)
        (world: World)
        (restart: RestartState)
        (plan: RestartPlan)
        (watch: RestartSettleWatch)
        : bool =
        let cfg = ctx.Ctx.Config.SetPiece
        let elapsed = secondsOf ctx (world.State.Tick - restart.AwardTick)
        let preparation = preparationFor ctx world plan

        let cap = preparation + float cfg.MaxSetupExtraSeconds

        elapsed >= preparation
        && ((settled ctx world plan watch && someoneFree ctx world plan) || elapsed >= cap)
        && (lawful ctx world plan || elapsed >= cap + float cfg.RestartLawfulMaxWait)

    /// A restart that every wait has passed and the rules still refuse is given up on: the referee lets it be taken
    /// rather than hold the match without end. A whole further lawful wait past the last one, so it never decides
    /// a restart in ordinary play; it only turns a match that would stall into one that goes on.
    let private overdue (ctx: SystemContext) (world: World) (restart: RestartState) (plan: RestartPlan) =
        let cfg = ctx.Ctx.Config.SetPiece
        let elapsed = secondsOf ctx (world.State.Tick - restart.AwardTick)

        elapsed
        >= preparationFor ctx world plan
           + float cfg.MaxSetupExtraSeconds
           + 2.0 * float cfg.RestartLawfulMaxWait

    let private authorize
        (ctx: SystemContext)
        (world: World)
        (restart: RestartState)
        (plan: RestartPlan)
        (buffer: EventBuffer)
        =
        let watch = refreshWatch ctx world plan

        // Fast active-slot check avoids allocating RestartRules.validate violation lists on every positioning tick.
        let executorGone =
            match MatchWorld.slotIndex ctx.Ctx plan.Side plan.Executor with
            | -1 -> true
            | slot -> not (MatchWorld.isActive (MatchWorld.team world plan.Side).Frame slot)

        // A substitute who came on after planning has no mark and would stand where the replaced man left the
        // pitch, wherever the law needs him; only a new plan places him.
        let mutable unplanned = ValueNone
        let targets = plan.Targets

        for side in MatchWorld.sides do
            if unplanned.IsNone then
                let team = MatchWorld.team world side
                let active = MatchWorld.activeSlots team.Frame

                for s = 0 to active.Length - 1 do
                    if unplanned.IsNone then
                        let pid = team.RosterIds.[active[s]]
                        let mutable found = false

                        for ti = 0 to targets.Length - 1 do
                            if targets[ti].Player = pid then
                                found <- true

                        if not found then
                            unplanned <- ValueSome pid

        // An executor sent off or injured after planning never becomes ready; only a new plan picks a taker on the pitch.
        if executorGone then
            setRestart
                world
                { restart with
                    Plan = None
                    Phase = RestartPhase.Awarded }

            buffer.Events.Add
                { Tick = world.State.Tick
                  Data = EventData.RestartPlanChanged(plan.Id, RestartPlanChangeReason.ExecutorInvalidated) }
        elif unplanned.IsSome then
            setRestart
                world
                { restart with
                    Plan = None
                    Phase = RestartPhase.Awarded }

            buffer.Events.Add
                { Tick = world.State.Tick
                  Data =
                    EventData.RestartPlanChanged(
                        plan.Id,
                        RestartPlanChangeReason.ParticipantInvalidated unplanned.Value
                    ) }
        // The referee holds a dropped ball out in his hands, so it is not released before he stands at it holding
        // it at the release height.
        elif
            setUp ctx world restart plan watch
            && (plan.Kind <> SetPieceKind.DroppedBall
                || OfficialStand.atDrop ctx.Ctx world restart
                   && world.State.Ball.Position.Z >= ctx.Ctx.Config.SetPiece.DroppedBallReleaseHeight)
            && ((RestartRules.validate ctx.Ctx world plan).Valid
                || overdue ctx world restart plan)
        then
            setRestart
                world
                { restart with
                    Phase = RestartPhase.Authorized
                    AuthorizedTick = Some world.State.Tick
                    ApproachSince = None }

            buffer.Events.Add
                { Tick = world.State.Tick
                  Data = EventData.RestartAuthorized plan.Id }

    /// The keeper's commitment to a penalty, drawn once when the kick is ordered: a side with the dive chance each
    /// way, or the middle. The keeper's dive then reads it in KeeperSave.
    let private commitKeeper (ctx: SystemContext) (rng: Rng) (world: World) (plan: RestartPlan) : Rng =
        let cfg = ctx.Ctx.Config.SetPiece
        let keeperSide = MatchWorld.oppOf plan.Side
        let struct (draw, rng1) = Rng.uniform 0.0 1.0 rng

        let y =
            if draw < cfg.PenaltyKeeperSideChance then
                -float Pitch.GoalHalfWidth * cfg.PenaltyKeeperDiveFraction
            elif draw < 2.0 * cfg.PenaltyKeeperSideChance then
                float Pitch.GoalHalfWidth * cfg.PenaltyKeeperDiveFraction
            else
                0.0

        (MatchWorld.team world keeperSide).PenaltyGuess <- ValueSome { Y = y; Struck = false }

        rng1

    let private issueNow
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (restart: RestartState)
        (plan: RestartPlan)
        (buffer: EventBuffer)
        : Rng =
        let rng =
            if plan.Kind = SetPieceKind.Penalty then
                commitKeeper ctx rng world plan
            else
                rng

        let rng = SetPieceStrike.execute ctx rng world buffer plan

        setRestart
            world
            { restart with
                Phase = RestartPhase.AwaitingContact
                CommandIssued = true
                ApproachSince = None }

        buffer.Events.Add
            { Tick = world.State.Tick
              Data = EventData.RestartCommandIssued(plan.Id, plan.Executor) }

        rng

    /// The taker runs at the ball for up to ApproachTimeoutSeconds. He strikes once he is in reach; a run that never
    /// arrives is replanned, because a restart the taker cannot reach would only be cancelled again.
    let private issue
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (restart: RestartState)
        (plan: RestartPlan)
        (buffer: EventBuffer)
        : Rng =
        let inReach =
            match MatchWorld.slotOf ctx.Ctx plan.Side plan.Executor with
            | ValueSome slot -> BallFootContact.reachable ctx.Ctx world plan.Side slot
            | ValueNone -> false

        if inReach || not (RestartPlanner.needsRunUp ctx.Ctx plan) then
            issueNow ctx rng world restart plan buffer
        else
            let tick = world.State.Tick

            match restart.ApproachSince with
            | None ->
                setRestart
                    world
                    { restart with
                        ApproachSince = Some tick }

                rng
            | Some since when tick - since < subticksOf ctx ctx.Ctx.Config.SetPiece.ApproachTimeoutSeconds -> rng
            | Some _ ->
                setRestart
                    world
                    { restart with
                        Plan = None
                        Phase = RestartPhase.Awarded
                        AuthorizedTick = None
                        ApproachSince = None }

                buffer.Events.Add
                    { Tick = tick
                      Data = EventData.RestartPlanChanged(plan.Id, RestartPlanChangeReason.ExecutorInvalidated) }

                rng

    /// The players a direct free kick's wall brought: they jump on the first live tick after the strike.
    let private wallOf (plan: RestartPlan) : (ClubSide * PlayerId) array =
        match plan.Kind, plan.Action with
        | SetPieceKind.FreeKick, RestartAction.RestartShot _ ->
            let opponents = MatchWorld.oppOf plan.Side

            plan.Targets
            |> Array.choose (fun target ->
                match target.Role with
                | RestartRole.Wall when target.Side = opponents -> Some(target.Side, target.Player)
                | _ -> None)
        | _ -> Array.empty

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

    /// A delivery lasts until somebody plays the ball or it comes down: any later touch replaces the restart's impulse.
    let private stillInTheAir (world: World) : bool =
        match world.State.Ball.Control, world.State.Ball.Impulse with
        | BallControl.Airborne, Some { StrikeKind = StrikeKind.Restart _ } -> true
        | _ -> false

    /// Law 8.2: the ball lies where play stopped until the referee reaches it; he then picks it up and holds it out
    /// at the release height until the restart is authorized.
    let private holdDrop (ctx: SystemContext) (world: World) (restart: RestartState) =
        let cfg = ctx.Ctx.Config.SetPiece
        let position = world.State.Ball.Position

        let z =
            if OfficialStand.atDrop ctx.Ctx world restart then
                let lift =
                    cfg.DroppedBallLiftSpeed * (1.0<second> / float ctx.Clock.SubTicksPerSecond)

                min cfg.DroppedBallReleaseHeight (position.Z + lift)
            else
                position.Z

        if
            position.Z <> z
            || position.Vx <> 0.0<meterPerSecond>
            || position.Vy <> 0.0<meterPerSecond>
            || position.Vz <> 0.0<meterPerSecond>
        then
            MatchWorld.updateBall world (fun ball ->
                { ball with
                    Position =
                        { position with
                            Z = z
                            Vx = 0.0<meterPerSecond>
                            Vy = 0.0<meterPerSecond>
                            Vz = 0.0<meterPerSecond> } })

    /// He then lets it fall, and it is in play only once it touches the ground, so the receiver is not sent to it
    /// before. Ball physics carries the fall; a ball rising again has already bounced off the ground.
    let private dropLanded (world: World) : bool =
        let position = world.State.Ball.Position
        position.Z <= 0.0<meter> || position.Vz > 0.0<meterPerSecond>

    let step: SystemStep =
        fun ctx rng world buffer ->
            let mutable rng = rng

            match world.State.Flow with
            | MatchFlow.Restart restart ->
                match restart.Phase, restart.Plan with
                | (RestartPhase.Awarded | RestartPhase.Positioning), _ when restart.Kind = SetPieceKind.DroppedBall ->
                    holdDrop ctx world restart

                    match restart.Phase, restart.Plan with
                    | RestartPhase.Positioning, Some plan -> authorize ctx world restart plan buffer
                    | _ -> ()
                | RestartPhase.Positioning, Some plan -> authorize ctx world restart plan buffer
                | RestartPhase.Authorized, Some plan when plan.Kind = SetPieceKind.DroppedBall && not (dropLanded world) ->
                    ()
                | RestartPhase.Authorized, Some plan -> rng <- issue ctx rng world restart plan buffer
                | RestartPhase.AwaitingContact, Some plan ->
                    for ev in buffer.Applied do
                        match ev.Data with
                        | EventData.RestartContact(id, actor, kind) when
                            id = plan.Id && actor = plan.Executor && kind = plan.Kind
                            ->
                            // The wall is recorded here because the restart's plan is gone once play is live.
                            world.WallJumpers <- wallOf plan

                            world.Delivery <-
                                if SetPieceLayout.delivered ctx.Ctx plan.Kind plan.Side plan.Spot then
                                    ValueSome plan
                                else
                                    ValueNone

                            setRestart
                                world
                                { restart with
                                    Phase = RestartPhase.Completed
                                    ContactObserved = true }

                            buffer.Events.Add
                                { Tick = world.State.Tick
                                  Data = EventData.RestartCompleted plan.Id }
                        | EventData.FootStrikeCancelled actor when actor = plan.Executor ->
                            MatchWorld.placeDeadBall world restart.Spot

                            setRestart
                                world
                                { restart with
                                    Phase = RestartPhase.Positioning
                                    CommandIssued = false
                                    AuthorizedTick = None
                                    ApproachSince = None }
                        | _ -> ()
                | RestartPhase.Completed, _ ->
                    // A shootout kick goes live only to be decided: BallOutcome reads the attempt and no other
                    // goal or restart can come of it.
                    let shootout =
                        match restart.Cause, restart.Plan with
                        | RestartCause.ShootoutKick _, Some plan ->
                            { world.State.Shootout with
                                InFlight =
                                    ValueSome
                                        { Side = plan.Side
                                          Taker = plan.Executor
                                          Since = world.State.Tick } }
                        | _ -> world.State.Shootout

                    world.State <-
                        { world.State with
                            Flow = MatchFlow.Live
                            Shootout = shootout }
                // Awarded restarts are planned by RestartPlanning, and a plan-less restart has nothing to drive.
                | _ -> ()
            | MatchFlow.Live ->
                jumpWall ctx.Ctx world

                if world.Delivery.IsSome && not (stillInTheAir world) then
                    world.Delivery <- ValueNone
            | _ -> ()

            rng
