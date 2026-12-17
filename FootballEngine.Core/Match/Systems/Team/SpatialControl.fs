namespace FootballEngine.Core.Match

/// Shared physical pitch-control evaluator: answers who reaches any point (x, y) on the pitch first given real
/// player positions, velocities, acceleration caps and fatigue. Pure and zero-allocation in hot loops, so TeamAttack,
/// TeamPosition, DefensiveShape, Planner and PlayerDecision all share one spatial language without calling each other.
module SpatialControl =

    /// Minimum time (seconds) for `slot` on `frame` to reach `(targetX, targetY)`, honouring velocity projection,
    /// acceleration limit and fatigue decay.
    let inline arrivalSeconds
        (cfg: MovementConfig)
        (footReach: float)
        (frame: TeamFrame)
        (slot: int)
        (targetX: float)
        (targetY: float)
        : float =
        let dx = targetX - float frame.PosX.[slot]
        let dy = targetY - float frame.PosY.[slot]
        let rawDist = sqrt (dx * dx + dy * dy)
        let dist = max 0.0 (rawDist - footReach)

        if dist <= 1e-6 then
            0.0
        else
            let maxSpeed =
                float cfg.SprintSpeed
                * (1.0 - (1.0 - float frame.Condition.[slot]) * cfg.FatigueSpeedDecay)

            if maxSpeed <= 1e-4 then
                System.Double.PositiveInfinity
            else
                let accel = float cfg.Acceleration * max 0.1 (min 1.0 cfg.Smoothing)

                let initial =
                    MatchMath.clamp
                        0.0
                        maxSpeed
                        ((float frame.VelX.[slot] * dx + float frame.VelY.[slot] * dy) / rawDist)

                let accelDist = (maxSpeed * maxSpeed - initial * initial) / (2.0 * accel)

                if dist <= accelDist then
                    (sqrt (initial * initial + 2.0 * accel * dist) - initial) / accel
                else
                    (maxSpeed - initial) / accel + (dist - accelDist) / maxSpeed

    /// Fastest arrival time (seconds) among all active outfielders of `frame` (optionally excluding one slot).
    let fastestOutfieldArrival
        (cfg: MovementConfig)
        (footReach: float)
        (frame: TeamFrame)
        (excludeSlot: int)
        (targetX: float)
        (targetY: float)
        : float =
        let sprint = float cfg.SprintSpeed
        let slots = MatchWorld.activeSlots frame
        let posX = frame.PosX
        let posY = frame.PosY
        let roles = frame.SlotRoles
        let tx32 = float32 targetX
        let ty32 = float32 targetY

        // The nearest man is timed first, so his arrival bounds everyone else's from the start.
        let mutable nearest = -1
        let mutable nearestSq = System.Single.MaxValue

        for i = 0 to slots.Length - 1 do
            let slot = slots.[i]

            if slot <> excludeSlot && roles.[slot] <> SlotRole.Goalkeeper then
                let dx = tx32 - posX.[slot]
                let dy = ty32 - posY.[slot]
                let dSq = dx * dx + dy * dy

                if dSq < nearestSq then
                    nearestSq <- dSq
                    nearest <- slot

        if nearest < 0 then
            System.Double.PositiveInfinity
        else
            let mutable best = arrivalSeconds cfg footReach frame nearest targetX targetY

            let mutable boundSq =
                if System.Double.IsPositiveInfinity best then
                    System.Single.MaxValue
                else
                    let b = float32 (best * sprint + footReach + 1e-3)
                    b * b

            for i = 0 to slots.Length - 1 do
                let slot = slots.[i]

                if slot <> nearest && slot <> excludeSlot && roles.[slot] <> SlotRole.Goalkeeper then
                    let dx = tx32 - posX.[slot]
                    let dy = ty32 - posY.[slot]
                    // Nobody covers ground faster than a sprint, so a man whose straight run at sprint speed already
                    // takes longer than the best cannot beat it: skipping him changes no answer and saves the exact
                    // arrival, which pitch control asks for thousands of times a second. The millimetre keeps
                    // rounding in the exact formula from ever mattering.
                    if System.Double.IsPositiveInfinity best || dx * dx + dy * dy < boundSq then
                        let t = arrivalSeconds cfg footReach frame slot targetX targetY

                        if t < best then
                            best <- t
                            let b = float32 (best * sprint + footReach + 1e-3)
                            boundSq <- b * b

            best

    /// Physical pitch-control probability in [0, 1] that `side` controls `(x, y)` before the opponent, using a
    /// logistic curve over the arrival-time margin `(tOpp - tOwn) / ArrivalScaleSeconds`.
    let controlAt
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (excludeOwnSlot: int)
        (x: float<meter>)
        (y: float<meter>)
        : float =
        let mCfg = ctx.Config.Movement
        let reach = float ctx.Config.Ball.FootReach
        let scale = float ctx.Config.Intelligence.ArrivalScaleSeconds
        let ownFrame = (MatchWorld.team world side).Frame
        let oppFrame = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
        let tx, ty = float x, float y
        let tOwn = fastestOutfieldArrival mCfg reach ownFrame excludeOwnSlot tx ty
        let tOpp = fastestOutfieldArrival mCfg reach oppFrame -1 tx ty

        if System.Double.IsPositiveInfinity tOwn && System.Double.IsPositiveInfinity tOpp then
            0.5
        elif System.Double.IsPositiveInfinity tOwn then
            0.0
        elif System.Double.IsPositiveInfinity tOpp then
            1.0
        else
            let margin = (tOpp - tOwn) / max 0.05 scale
            1.0 / (1.0 + exp (-margin))

    /// Pitch-control probability for a specific `ownSlot` racing all active opponents to `(x, y)` with a given ball
    /// flight time `flightSeconds`.
    let slotControlAt
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (ownSlot: int)
        (x: float<meter>)
        (y: float<meter>)
        (flightSeconds: float)
        : float =
        let mCfg = ctx.Config.Movement
        let reach = float ctx.Config.Ball.FootReach
        let scale = float ctx.Config.Intelligence.ArrivalScaleSeconds
        let ownFrame = (MatchWorld.team world side).Frame
        let oppFrame = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
        let tx, ty = float x, float y
        let tOwn = max flightSeconds (arrivalSeconds mCfg reach ownFrame ownSlot tx ty)
        let tOpp = max flightSeconds (fastestOutfieldArrival mCfg reach oppFrame -1 tx ty)
        let margin = (tOpp - tOwn) / max 0.05 scale
        1.0 / (1.0 + exp (-margin))

    /// Evaluates pitch control along a passing lane from `(fromX, fromY)` to `(toX, toY)` by checking the midpoint
    /// and destination; returns the minimum control along the lane so intercepted lanes score low.
    let laneControl
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (passerSlot: int)
        (receiverSlot: int)
        (toX: float<meter>)
        (toY: float<meter>)
        : float =
        let ownFrame = (MatchWorld.team world side).Frame
        let fx, fy = float ownFrame.PosX.[passerSlot], float ownFrame.PosY.[passerSlot]
        let tx, ty = float toX, float toY
        let dist = sqrt ((tx - fx) * (tx - fx) + (ty - fy) * (ty - fy))

        let passSpeed =
            max
                10.0
                (float ctx.Config.Actions.PassArrivalSpeed
                 + float ctx.Config.Actions.PassArrivalSpeedGain * dist * 0.5)

        let flight = dist / passSpeed
        let destControl = slotControlAt ctx world side receiverSlot toX toY flight
        let midX = ((fx + tx) * 0.5) * 1.0<meter>
        let midY = ((fy + ty) * 0.5) * 1.0<meter>
        let midControl = controlAt ctx world side passerSlot midX midY
        min destControl (0.4 + 0.6 * midControl)

    /// True when an active opponent stands close enough to the carrier -> candidate passing lane to cast a cover
    /// shadow over that receiving pocket.
    let inCoverShadow (oppFrame: TeamFrame) (carrierX: float) (carrierY: float) (candX: float) (candY: float) : bool =
        let dx = candX - carrierX
        let dy = candY - carrierY
        let len2 = dx * dx + dy * dy

        if len2 < 4.0 then
            false
        else
            let shadowRadiusSq = 1.6 * 1.6
            let mutable shadowed = false
            let opps = MatchWorld.activeSlots oppFrame
            let mutable idx = 0

            while not shadowed && idx < opps.Length do
                let opp = opps.[idx]
                let ox = float oppFrame.PosX.[opp] - carrierX
                let oy = float oppFrame.PosY.[opp] - carrierY
                let t = (ox * dx + oy * dy) / len2

                if t > 0.12 && t < 0.90 then
                    let px = t * dx
                    let py = t * dy
                    let distSq = (ox - px) * (ox - px) + (oy - py) * (oy - py)

                    if distSq <= shadowRadiusSq then
                        shadowed <- true

                idx <- idx + 1

            shadowed

    /// Decoy/pinning run value in [0, 1]: moving laterally away from the carrier's corridor while tightly tracked by
    /// a nearby marker pulls that defender out of the central passing/driving lane.
    let decoyDragValue
        (oppFrame: TeamFrame)
        (dragRadius: float)
        (carrierX: float)
        (carrierY: float)
        (playerX: float)
        (playerY: float)
        (candX: float)
        (candY: float)
        : float =
        let curLat = abs (playerY - carrierY)
        let candLat = abs (candY - carrierY)

        if candLat <= curLat + 1.5 then
            0.0
        else
            let markerRadiusSq = 4.5 * 4.5
            let dragRadiusSq = dragRadius * dragRadius
            let mutable dragged = 0.0

            for opp in MatchWorld.activeSlots oppFrame do
                let ox = float oppFrame.PosX.[opp]
                let oy = float oppFrame.PosY.[opp]
                let dPlayerSq = (ox - playerX) * (ox - playerX) + (oy - playerY) * (oy - playerY)

                if dPlayerSq <= markerRadiusSq then
                    let dCarrierSq =
                        (ox - carrierX) * (ox - carrierX) + (oy - carrierY) * (oy - carrierY)

                    if dCarrierSq <= dragRadiusSq then
                        let pull = MatchMath.clamp01 ((candLat - curLat) / 6.0)

                        if pull > dragged then
                            dragged <- pull

            dragged

    /// Ideal-observer off-ball value of occupying `(candX, candY)` relative to the ball carrier: combines physical
    /// pitch control weighted by goal proximity, cover-shadow escape, and decoy-run marker drag.
    let offBallSpaceValue
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        (carrierX: float)
        (carrierY: float)
        (candX: float)
        (candY: float)
        : float =
        let iCfg = ctx.Config.Intelligence
        let ownFrame = (MatchWorld.team world side).Frame
        let oppFrame = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
        let cxM = candX * 1.0<meter>
        let cyM = candY * 1.0<meter>
        let ctrl = controlAt ctx world side -1 cxM cyM
        let distGoal = MatchMath.distanceToGoal side cxM cyM
        let threat = exp (-distGoal / 28.0)

        let clearBonus =
            if inCoverShadow oppFrame carrierX carrierY candX candY then
                0.0
            else
                iCfg.CoverShadowEscapeWeight

        let px = float ownFrame.PosX.[slot]
        let py = float ownFrame.PosY.[slot]

        let decoyBonus =
            0.25
            * decoyDragValue oppFrame (float iCfg.DecoyDragRadius) carrierX carrierY px py candX candY

        ctrl * (0.4 + 0.6 * threat) + clearBonus + decoyBonus

    /// Shifts an attacking off-ball anchor toward the highest-value local pocket (escaping cover shadows or dragging
    /// a marker), smoothly degraded by `(Positioning + Vision) / 200` and cognitive vitality.
    let refineAttackTarget
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        (carrierX: float)
        (carrierY: float)
        (baseX: float)
        (baseY: float)
        (offsideWorldX: float)
        : struct (float * float) =
        let iCfg = ctx.Config.Intelligence
        let frame = (MatchWorld.team world side).Frame
        let p = MatchWorld.profileOf ctx side slot

        let awareness =
            MatchMath.clamp01 ((float p.Positioning + float p.Vision) / 200.0)
            * float frame.Cognitive.[slot]

        let blend = MatchMath.clamp01 (iCfg.OffBallValueWeight * awareness)

        if blend <= 0.05 then
            struct (baseX, baseY)
        else
            let dir = MatchMath.goalDirection side
            let step = 4.5
            let inset = float ctx.Config.Positioning.TargetInset
            let halfL = float Pitch.HalfLength - inset
            let halfW = float Pitch.HalfWidth - inset
            let inward = if baseY >= 0.0 then -1.0 else 1.0
            let mutable bestX = baseX
            let mutable bestY = baseY

            let mutable bestScore =
                offBallSpaceValue ctx world side slot carrierX carrierY baseX baseY

            // 5-point local stencil: center (already scored), forward-in, forward-out, wide-in, wide-out. Plain
            // arithmetic per candidate: a tuple per candidate cost more than scoring it.
            for k = 0 to 3 do
                let rawX = if k < 2 then baseX + dir * step else baseX
                let lateral = if k % 2 = 0 then inward * step else -inward * step
                let rawY = baseY + lateral
                let clamped = MatchMath.clamp (-halfL) halfL rawX

                let cx =
                    if dir > 0.0 then
                        min clamped (offsideWorldX - 0.8)
                    else
                        max clamped (offsideWorldX + 0.8)

                let cy = MatchMath.clamp (-halfW) halfW rawY
                let score = offBallSpaceValue ctx world side slot carrierX carrierY cx cy

                if score > bestScore then
                    bestScore <- score
                    bestX <- cx
                    bestY <- cy

            struct (baseX + (bestX - baseX) * blend, baseY + (bestY - baseY) * blend)
