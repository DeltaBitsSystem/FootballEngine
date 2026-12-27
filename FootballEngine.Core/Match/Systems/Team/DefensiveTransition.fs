namespace FootballEngine.Core.Match

open System
open FootballEngine.Domain
open FootballEngine.Core.Match

module TransitionGeometry =
    let outfielder (frame: TeamFrame) slot =
        slot >= 0
        && slot < frame.SlotCount
        && MatchWorld.isActive frame slot
        && frame.SlotRoles[slot] <> SlotRole.Goalkeeper

    let arrivalTimeFor effort (ctx: MatchContext) (frame: TeamFrame) slot (target: Vec2) =
        let cfg = ctx.Config.Movement

        let dx, dy =
            float target.X - float frame.PosX[slot], float target.Y - float frame.PosY[slot]

        let rawDist = sqrt (dx * dx + dy * dy)
        let distance = max 0.0 (rawDist - float ctx.Config.Ball.FootReach)

        let speed =
            (float cfg.JogSpeed + (float cfg.SprintSpeed - float cfg.JogSpeed) * effort)
            * Locomotion.freshness cfg frame.Condition[slot] frame.Reserve[slot]

        let seconds =
            if distance = 0.0 then
                0.0
            elif speed <= 0.0 then
                System.Double.PositiveInfinity
            else
                let initial = (float frame.VelX[slot] * dx + float frame.VelY[slot] * dy) / rawDist
                Locomotion.timeToCover speed (float cfg.SprintTau) initial distance

        seconds * 1.0<second>

    let arrivalTime ctx frame slot target =
        arrivalTimeFor 1.0 ctx frame slot target

    let restDefendersV (world: World) side : struct (int * int) =
        let frame = (MatchWorld.team world side).Frame
        let dir = MatchMath.goalDirection side
        let positions = frame.PosX
        let mutable first = -1
        let mutable second = -1

        let before slot current =
            current < 0
            || float positions[slot] * dir < float positions[current] * dir
            || (positions[slot] = positions[current] && slot < current)

        for slot in MatchWorld.activeSlots frame do
            if outfielder frame slot then
                if before slot first then
                    second <- first
                    first <- slot
                elif before slot second then
                    second <- slot

        struct (first, second)

    /// A spot `distance` goal-side of where the carrier will be, on the line from the ball to the centre of the goal:
    /// the line a shot or a run at goal takes, so standing on it is what makes the carrier go round.
    let private goalSidePoint (ctx: MatchContext) (world: World) side (distance: float) =
        let cfg = ctx.Config.DefensiveTransition
        let ball = world.State.Ball.Position
        let bx = float (ball.X + ball.Vx * cfg.CarrierPrediction)
        let by = float (ball.Y + ball.Vy * cfg.CarrierPrediction)
        let gx = float (MatchMath.ownGoalX side) - bx
        let gy = -by
        let length = sqrt (gx * gx + gy * gy)

        let x, y =
            if length > distance then
                MatchMath.pitchClamp (bx + gx / length * distance) (by + gy / length * distance)
            else
                MatchMath.pitchClamp bx by

        Vec2.create (x * 1.0<meter>) (y * 1.0<meter>)

    /// Curves the first defender's approach angle between the goal-side line and the carrier's best interior passing
    /// lane (cover shadow), cutting off the central pivot while forcing the carrier toward the touchline.
    let coverShadowPoint (ctx: MatchContext) (world: World) side (distance: float) =
        let cfg = ctx.Config.DefensiveTransition
        let blend = ctx.Config.Intelligence.CoverShadowBlend
        let ball = world.State.Ball.Position
        let bx = float (ball.X + ball.Vx * cfg.CarrierPrediction)
        let by = float (ball.Y + ball.Vy * cfg.CarrierPrediction)
        let gx = float (MatchMath.ownGoalX side) - bx
        let gy = -by
        let gLen = sqrt (gx * gx + gy * gy)

        if gLen <= distance || blend <= 0.0 then
            goalSidePoint ctx world side distance
        else
            let gDirX, gDirY = gx / gLen, gy / gLen
            let oppFrame = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
            let oppActive = MatchWorld.activeSlots oppFrame
            let oppRoles = oppFrame.SlotRoles
            let oppPosX = oppFrame.PosX
            let oppPosY = oppFrame.PosY
            let absByPlus5 = abs by + 5.0
            let mutable bestDistSq = 22.0 * 22.0
            let mutable pivotX, pivotY = 0.0, 0.0
            let mutable foundPivot = false

            for i = 0 to oppActive.Length - 1 do
                let opp = oppActive.[i]

                if oppRoles.[opp] <> SlotRole.Goalkeeper then
                    let ox, oy = float oppPosX.[opp], float oppPosY.[opp]
                    // Interior support option: closer to the central corridor than the carrier.
                    if abs oy < absByPlus5 then
                        let dx, dy = ox - bx, oy - by
                        let dSq = dx * dx + dy * dy

                        if dSq >= 30.25 && dSq < bestDistSq then
                            bestDistSq <- dSq
                            pivotX <- ox
                            pivotY <- oy
                            foundPivot <- true

            if not foundPivot then
                goalSidePoint ctx world side distance
            else
                let bestDist = sqrt bestDistSq
                let px, py = (pivotX - bx) / bestDist, (pivotY - by) / bestDist
                let mx = gDirX * (1.0 - blend) + px * blend
                let my = gDirY * (1.0 - blend) + py * blend
                let mLen = sqrt (mx * mx + my * my)

                if mLen > 1e-5 then
                    let x, y =
                        MatchMath.pitchClamp (bx + mx / mLen * distance) (by + my / mLen * distance)

                    Vec2.create (x * 1.0<meter>) (y * 1.0<meter>)
                else
                    goalSidePoint ctx world side distance

    let pressPoint (ctx: MatchContext) (world: World) side =
        coverShadowPoint ctx world side (float ctx.Config.DefensiveTransition.ApproachOffset)

    let containPoint (ctx: MatchContext) (world: World) side =
        goalSidePoint ctx world side (float ctx.Config.DefensiveTransition.ContainDistance)

    let coverPoint (ctx: MatchContext) (world: World) side =
        let ball = world.State.Ball.Position

        Vec2.create
            (ball.X
             - MatchMath.goalDirection side * ctx.Config.DefensiveTransition.CoverDepth)
            ball.Y

    /// `chooseFor` without options or tuples: -1 stands for no slot. Inline so the exclusion test is not a closure
    /// allocated on every evaluation. Prunes distant slots against a strict speed upper bound (timeToCover clamps
    /// initial speed to `top <= maxEffortSpeed`), saving ~70% of Newton/exp evaluations with identical results.
    let inline chooseSlotFor
        effort
        (ctx: MatchContext)
        (frame: TeamFrame)
        (target: Vec2)
        ([<InlineIfLambda>] excluded: int -> bool)
        (previous: int)
        margin
        : struct (int * float<second>) =
        let active = MatchWorld.activeSlots frame
        let roles = frame.SlotRoles
        let posX = frame.PosX
        let posY = frame.PosY
        let tx = float target.X
        let ty = float target.Y
        let cfg = ctx.Config.Movement

        let maxEffortSpeed =
            float cfg.JogSpeed + (float cfg.SprintSpeed - float cfg.JogSpeed) * effort

        let footReach = float ctx.Config.Ball.FootReach

        let mutable nearest = -1
        let mutable nearestSq = System.Double.PositiveInfinity
        let mutable eligibleMask = 0UL
        let mutable previousEligible = false

        for i = 0 to active.Length - 1 do
            let slot = active[i]

            if roles[slot] <> SlotRole.Goalkeeper && not (excluded slot) then
                if slot < 64 then
                    eligibleMask <- eligibleMask ||| (1UL <<< slot)

                if slot = previous then
                    previousEligible <- true

                let dx = tx - float posX[slot]
                let dy = ty - float posY[slot]
                let dSq = dx * dx + dy * dy

                if dSq < nearestSq || (dSq = nearestSq && nearest >= 0 && slot < nearest) then
                    nearestSq <- dSq
                    nearest <- slot

        if nearest < 0 then
            struct (-1, System.Double.MaxValue * 1.0<second>)
        else
            let mutable best = nearest
            let mutable time = arrivalTimeFor effort ctx frame nearest target

            let mutable prevTime =
                if nearest = previous then
                    time
                else
                    System.Double.MaxValue * 1.0<second>

            let mutable boundSq =
                if System.Double.IsPositiveInfinity(float time) || maxEffortSpeed <= 0.0 then
                    System.Double.PositiveInfinity
                else
                    let b = float time * maxEffortSpeed + footReach + 1e-3
                    b * b

            for i = 0 to active.Length - 1 do
                let slot = active[i]

                if
                    slot <> nearest
                    && (if slot < 64 then
                            (eligibleMask &&& (1UL <<< slot)) <> 0UL
                        else
                            roles[slot] <> SlotRole.Goalkeeper && not (excluded slot))
                then
                    let dx = tx - float posX[slot]
                    let dy = ty - float posY[slot]
                    let dSq = dx * dx + dy * dy

                    if dSq <= boundSq then
                        let candidate = arrivalTimeFor effort ctx frame slot target

                        if slot = previous then
                            prevTime <- candidate

                        if candidate < time || (candidate = time && slot < best) then
                            best <- slot
                            time <- candidate

                            if not (System.Double.IsPositiveInfinity(float time)) && maxEffortSpeed > 0.0 then
                                let b = float time * maxEffortSpeed + footReach + 1e-3
                                boundSq <- b * b

            if previousEligible then
                if prevTime = System.Double.MaxValue * 1.0<second> then
                    let dx = tx - float posX[previous]
                    let dy = ty - float posY[previous]

                    let holdBound =
                        if System.Double.IsPositiveInfinity(float time) || maxEffortSpeed <= 0.0 then
                            System.Double.PositiveInfinity
                        else
                            let b = float (time + margin) * maxEffortSpeed + footReach + 1e-3
                            b * b

                    if dx * dx + dy * dy <= holdBound then
                        prevTime <- arrivalTimeFor effort ctx frame previous target

                if prevTime <= time + margin then
                    struct (previous, prevTime)
                else
                    struct (best, time)
            else
                struct (best, time)

    let chooseFor effort (ctx: MatchContext) (frame: TeamFrame) target excluded previous margin =
        let struct (slot, time) =
            chooseSlotFor effort ctx frame target excluded (Option.defaultValue -1 previous) margin

        (if slot >= 0 then Some slot else None), time

    let choose ctx frame target excluded previous margin =
        chooseFor 1.0 ctx frame target excluded previous margin

/// A struct so the per-cadence verdict allocates nothing; a slot of -1 is no player.
[<Struct>]
type TransitionAssessment =
    { Primary: int
      Cover: int
      Arrival: float<second>
      CoverArrival: float<second>
      ArrivalWindow: float<second>
      LocalPlayers: int
      Opponents: int
      DepthRunners: int
      Reason: TransitionReason
      Viable: bool }

/// One immediate tactical owner; the minute-scale directive remains a strategic preference, not a loss detector.
module TeamTransition =
    let assess (ctx: MatchContext) (world: World) side (episode: DefensiveEpisode) =
        let cfg = ctx.Config.DefensiveTransition
        let team = MatchWorld.team world side
        let frame = team.Frame
        let opponent = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
        let dir = MatchMath.goalDirection side
        let ball = world.State.Ball.Position
        let struct (rest1, rest2) = TransitionGeometry.restDefendersV world side

        let struct (primary, arrival) =
            TransitionGeometry.chooseSlotFor
                1.0
                ctx
                frame
                (TransitionGeometry.pressPoint ctx world side)
                (fun slot ->
                    slot = rest1
                    || slot = rest2
                    || float team.Frame.Condition[slot] < cfg.MinimumPressCondition
                    || float team.Frame.PosX[slot] * dir > float ball.X * dir + float cfg.BeatenMargin)
                (Option.defaultValue -1 episode.Primary)
                cfg.HandoffAdvantage

        let coverTarget = TransitionGeometry.coverPoint ctx world side

        let struct (cover, coverArrival) =
            TransitionGeometry.chooseSlotFor
                cfg.CoverEffort
                ctx
                frame
                coverTarget
                (fun slot ->
                    slot = primary
                    || slot = rest1
                    || slot = rest2
                    || float team.Frame.PosX[slot] * dir > float ball.X * dir
                    || float team.Frame.Condition[slot] < cfg.MinimumPressCondition)
                (Option.defaultValue -1 episode.Cover)
                cfg.HandoffAdvantage

        let mutable local, opponents, depth = 0, 0, 0
        let target = Vec2.create ball.X ball.Y

        for slot in MatchWorld.activeSlots frame do
            if
                TransitionGeometry.outfielder frame slot
                && float frame.Condition[slot] >= cfg.MinimumPressCondition
                && TransitionGeometry.arrivalTime ctx frame slot target <= cfg.LocalArrivalWindow
            then
                local <- local + 1

        let depthLine =
            if rest2 < 0 then
                float (MatchMath.ownGoalX side) * dir
            else
                float frame.PosX[rest2] * dir

        for slot in MatchWorld.activeSlots opponent do
            if TransitionGeometry.outfielder opponent slot then
                if
                    TransitionGeometry.arrivalTime ctx opponent slot target
                    <= cfg.LocalArrivalWindow
                then
                    opponents <- opponents + 1

                if
                    float opponent.PosX[slot] * dir < depthLine - float cfg.DepthSafety
                    && abs (float opponent.PosY[slot]) <= float cfg.CentralHalfWidth
                then
                    depth <- depth + 1

        let window =
            cfg.BaseArrivalWindow
            + float team.Tactics.PressIntensity * cfg.PressArrivalExtension

        let nearGoal =
            MatchMath.dist ball.X ball.Y (MatchMath.ownGoalX side) 0.0<meter> < float cfg.ThreatGoalDistance

        let reason =
            if
                float team.Tactics.PressIntensity < cfg.MinimumPressIntensity
                && OppositionOrders.carrierUnder OppositionOrder.PressHard ctx world side < 0
            then
                TacticalRestraint
            elif depth > 0 || rest2 < 0 || (nearGoal && coverArrival > arrival) then
                DepthThreat
            elif primary < 0 || arrival > window then
                ArrivalTooLate
            elif local < cfg.MinimumLocalPlayers || local < opponents + cfg.LocalSurplus then
                Outnumbered
            elif cover < 0 || coverArrival > cfg.CoverArrivalWindow then
                MissingCover
            else
                LocalAdvantage

        { Primary = primary
          Cover = cover
          Arrival = arrival
          CoverArrival = coverArrival
          ArrivalWindow = window
          LocalPlayers = local
          Opponents = opponents
          DepthRunners = depth
          Reason = reason
          Viable = reason = LocalAdvantage }

    let private emit (world: World) (buffer: EventBuffer) side (episode: DefensiveEpisode) change cause =
        let ev =
            { Tick = world.State.Tick
              Data = EventData.DefensiveTransition(side, episode.Id, change) }

        world.Observation.Associate(ev, cause)
        buffer.Events.Add ev

    /// Every outfielder is behind the ball and standing on his retreat task. A loop keeps the tick's allocation
    /// flat; the short-circuit order is the one `Array.forall` had.
    let private allSettled (team: TeamWorld) side (ball: Spatial) tolerance (beatenMargin: float<meter>) =
        let frame = team.Frame
        let dir = MatchMath.goalDirection side
        let slots = MatchWorld.activeSlots frame
        let mutable settled = true
        let mutable index = 0

        while settled && index < slots.Length do
            let slot = slots[index]

            if TransitionGeometry.outfielder frame slot then
                match team.Defense.Tasks[slot] with
                | ValueSome task ->
                    settled <-
                        float frame.PosX[slot] * dir <= float ball.X * dir
                        && MatchMath.dist
                            (MatchWorld.posX frame slot)
                            (MatchWorld.posY frame slot)
                            task.Target.X
                            task.Target.Y
                           <= float tolerance
                // A man holding his zone has no task: he is settled while he is not beaten, the same margin that
                // would send him back. Requiring a task of everyone meant a retreat that reached its shape could
                // never be declared organised.
                | ValueNone -> settled <- float frame.PosX[slot] * dir <= float ball.X * dir + float beatenMargin

            index <- index + 1

        settled

    let private update (ctx: MatchContext) (world: World) buffer side =
        let team = MatchWorld.team world side
        let tick = world.State.Tick

        match team.Defense.Episode with
        | Some episode when episode.EndedAt.IsNone ->
            if world.State.Flow <> MatchFlow.Live then
                team.Defense.Episode <-
                    Some
                        { episode with
                            EndedAt = Some tick
                            Outcome = Some Interrupted }

                DefensiveTransitionState.clearTasks team.Frame team.Defense

                let evidence =
                    world.Observation.Record(
                        tick,
                        ValueSome(EventCause episode.Id),
                        TransitionEnded(side, episode.Id, Interrupted, episode.Reason)
                    )

                emit
                    world
                    buffer
                    side
                    episode
                    (Finished Interrupted)
                    (evidence
                     |> ValueOption.map ResolutionCause
                     |> ValueOption.defaultValue (EventCause episode.Id))
            else
                let cfg = ctx.Config.DefensiveTransition
                let assessment = assess ctx world side episode

                let progression =
                    (float episode.Origin.X - float world.State.Ball.Position.X)
                    * MatchMath.goalDirection side

                let firstBeaten =
                    match episode.Primary with
                    | Some slot ->
                        float team.Frame.PosX[slot] * MatchMath.goalDirection side > float world.State.Ball.Position.X
                                                                                     * MatchMath.goalDirection side
                                                                                     + float cfg.BeatenMargin
                    | None -> false

                let broken =
                    progression > float cfg.EscapeProgress || (firstBeaten && not assessment.Viable)

                let elapsed = tick - episode.LostAt >= cfg.MaxPressDuration

                let forced =
                    broken
                    || assessment.Primary < 0
                    || assessment.Cover < 0
                    || assessment.Reason = DepthThreat
                    || assessment.Reason = MissingCover
                    || episode.Tactics <> team.Tactics
                    || episode.ParticipationRevision <> team.Frame.ActiveCache.Revision

                let struct (mode, reason) =
                    if episode.Mode = Retreat then
                        struct (Retreat, episode.Reason)
                    elif broken then
                        struct (Retreat, PressureBroken)
                    elif elapsed then
                        struct (Retreat, PressWindowElapsed)
                    elif episode.Mode = Assessing || forced || tick >= episode.CommitUntil then
                        struct ((if assessment.Viable then Counterpress else Retreat), assessment.Reason)
                    else
                        struct (episode.Mode, episode.Reason)

                let primary = if mode = Counterpress then assessment.Primary else -1
                let cover = if mode = Counterpress then assessment.Cover else -1

                let slotOfOption (slot: int option) =
                    match slot with
                    | Some slot -> slot
                    | None -> -1

                let primaryChanged = primary <> slotOfOption episode.Primary
                let coverChanged = cover <> slotOfOption episode.Cover

                let changed = mode <> episode.Mode || primaryChanged || coverChanged

                let player slot =
                    if slot >= 0 then Some team.RosterIds[slot] else None

                let cause =
                    if changed && world.Observation.Enabled then
                        world.Observation.Record(
                            tick,
                            ValueSome(EventCause episode.Id),
                            TransitionEvaluated
                                { Side = side
                                  Episode = episode.Id
                                  Mode = mode
                                  Reason = reason
                                  Primary = player primary
                                  Cover = player cover
                                  Arrival = assessment.Arrival
                                  ArrivalWindow = assessment.ArrivalWindow
                                  CoverArrival = assessment.CoverArrival
                                  LocalPlayers = assessment.LocalPlayers
                                  Opponents = assessment.Opponents
                                  DepthRunners = assessment.DepthRunners }
                        )
                        |> ValueOption.map DecisionCause
                        |> ValueOption.defaultValue (EventCause episode.Id)
                    else
                        EventCause episode.Id

                if mode <> episode.Mode then
                    emit world buffer side episode (ModeSelected(mode, reason)) cause

                if primaryChanged || coverChanged then
                    emit world buffer side episode (Handoff(player primary, player cover)) cause

                let settled =
                    episode.Mode = Retreat
                    && mode = Retreat
                    && assessment.DepthRunners = 0
                    && allSettled team side world.State.Ball.Position cfg.SettledTolerance cfg.BeatenMargin

                let stabilizing =
                    if settled then
                        match episode.StabilizingSince with
                        | Some _ as since -> since
                        | None -> Some tick
                    else
                        None

                let finished =
                    stabilizing
                    |> Option.exists (fun since -> tick - since >= cfg.StabilizationHold)

                let outcome =
                    if reason = PressureBroken then PressureBeaten
                    elif reason = PressWindowElapsed then Retreated
                    else Stabilized

                // The episode is owned by this system, so each reassessment updates it in place; copying the record
                // every cadence was the largest steady allocation of the team layer.
                if mode <> episode.Mode then
                    episode.ModeSince <- tick
                    episode.CommitUntil <- tick + cfg.Commitment

                episode.Mode <- mode
                episode.Reason <- reason

                if primaryChanged then
                    episode.Primary <- (if primary >= 0 then Some primary else None)

                if coverChanged then
                    episode.Cover <- (if cover >= 0 then Some cover else None)

                episode.EvaluatedAt <- tick
                episode.Tactics <- team.Tactics
                episode.ParticipationRevision <- team.Frame.ActiveCache.Revision
                episode.StabilizingSince <- stabilizing

                if finished then
                    team.Defense.Episode <-
                        Some
                            { episode with
                                EndedAt = Some tick
                                Outcome = Some outcome }

                    DefensiveTransitionState.clearTasks team.Frame team.Defense

                    let evidence =
                        world.Observation.Record(
                            tick,
                            ValueSome cause,
                            TransitionEnded(side, episode.Id, outcome, reason)
                        )

                    emit
                        world
                        buffer
                        side
                        episode
                        (Finished outcome)
                        (evidence |> ValueOption.map ResolutionCause |> ValueOption.defaultValue cause)
        | _ -> ()

    /// Detects real collective pressing triggers (back-pass to keeper/CB, touchline back-to-goal reception, or a
    /// loose ball in the opponent's half) so the team surges in coordinated traps instead of pressing flatly.
    let detectPressTrigger (ctx: MatchContext) (world: World) (side: ClubSide) : PressTriggerKind =
        let oppSide = MatchWorld.oppOf side
        let oppDir = MatchMath.goalDirection oppSide
        let ball = world.State.Ball.Position
        let bx, by = float ball.X, float ball.Y

        match world.State.Ball.Control with
        | BallControl.Controlled(owner, playerId)
        | BallControl.Receiving(owner, playerId, _) when owner = oppSide ->
            let oppTeam = MatchWorld.team world oppSide
            let cSlot = MatchWorld.slotIndex ctx oppSide playerId

            if OppositionOrders.carrierUnder OppositionOrder.PressHard ctx world side >= 0 then
                OrderedPress
            elif cSlot >= 0 then
                let facing = float oppTeam.Frame.BodyFacing.[cSlot]
                let facingOwnGoal = cos facing * oppDir < -0.25

                let isDeepOrKeeper =
                    oppTeam.Frame.SlotRoles.[cSlot] = SlotRole.Goalkeeper || bx * oppDir < -22.0

                if isDeepOrKeeper && facingOwnGoal then BackPassTrap
                elif abs by > 24.0 && facingOwnGoal then TouchlineBackToGoal
                else NoTrigger
            else
                NoTrigger
        | BallControl.Free when bx * MatchMath.goalDirection side > 5.0 ->
            let ownFrame = (MatchWorld.team world side).Frame

            let tArr =
                SpatialControl.fastestOutfieldArrival
                    ctx.Config.Movement
                    (float ctx.Config.Ball.FootReach)
                    ownFrame
                    -1
                    bx
                    by

            if tArr < 1.8 then LooseControlTouch else NoTrigger
        | _ -> NoTrigger

    /// Puts an order on the record at the moment it is carried out: as its man gets the ball. The marks are still those of
    /// the last positioning, before the carrier stops being marked and starts being pressed, so it is said once.
    let private reportOrder (ctx: MatchContext) (world: World) (buffer: EventBuffer) side (detected: PressTriggerKind) =
        let team = MatchWorld.team world side

        let report slot order =
            buffer.Events.Add
                { Tick = world.State.Tick
                  Data =
                    EventData.OrderCarriedOut(
                        side,
                        (MatchWorld.team world (MatchWorld.oppOf side)).RosterIds[slot],
                        order
                    ) }

        if detected = OrderedPress && team.Defense.PressTrigger <> OrderedPress then
            report (OppositionOrders.carrierUnder OppositionOrder.PressHard ctx world side) OppositionOrder.PressHard

        let marked = OppositionOrders.carrierUnder OppositionOrder.TightMark ctx world side

        if marked >= 0 && Array.IndexOf(team.Shape.Marks, marked) >= 0 then
            report marked OppositionOrder.TightMark

    let private updatePressTrigger (ctx: MatchContext) (world: World) (buffer: EventBuffer) (side: ClubSide) : unit =
        let team = MatchWorld.team world side
        let tick = world.State.Tick
        let detected = detectPressTrigger ctx world side
        reportOrder ctx world buffer side detected

        if detected <> NoTrigger then
            team.Defense.PressTrigger <- detected
            team.Defense.PressTriggerUntil <- tick + ctx.Config.Intelligence.PressTriggerDuration
        elif tick >= team.Defense.PressTriggerUntil then
            team.Defense.PressTrigger <- NoTrigger

    let step: SystemStep =
        fun ctx rng world buffer ->
            update ctx.Ctx world buffer ClubSide.Home
            update ctx.Ctx world buffer ClubSide.Away
            updatePressTrigger ctx.Ctx world buffer ClubSide.Home
            updatePressTrigger ctx.Ctx world buffer ClubSide.Away
            rng
