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
                * Locomotion.freshness cfg frame.Condition.[slot] frame.Reserve.[slot]

            if maxSpeed <= 1e-4 then
                System.Double.PositiveInfinity
            else
                let initial =
                    (float frame.VelX.[slot] * dx + float frame.VelY.[slot] * dy) / rawDist

                Locomotion.timeToCover maxSpeed (float cfg.SprintTau) initial dist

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
            let sprintTau = float cfg.SprintTau
            let mutable best = arrivalSeconds cfg footReach frame nearest targetX targetY

            if best <= 0.0 then
                0.0
            else
                let mutable bestFinite = not (System.Double.IsPositiveInfinity best)

                let mutable boundSq =
                    if bestFinite then
                        let b = float32 (best * sprint + footReach + 1e-3)
                        b * b
                    else
                        System.Single.MaxValue

                // Lazily computed on the first candidate that passes speed pruning, avoiding exp when nearest is alone.
                let mutable bestTauFadeReady = false
                let mutable bestTauFade = 0.0

                let velX = frame.VelX
                let velY = frame.VelY
                let conditions = frame.Condition
                let reserves = frame.Reserve

                for i = 0 to slots.Length - 1 do
                    let slot = slots.[i]

                    if slot <> nearest && slot <> excludeSlot && roles.[slot] <> SlotRole.Goalkeeper then
                        let dx32 = tx32 - posX.[slot]
                        let dy32 = ty32 - posY.[slot]
                        let dSq32 = dx32 * dx32 + dy32 * dy32

                        if not bestFinite || dSq32 < boundSq then
                            let maxSpeed = sprint * Locomotion.freshness cfg conditions.[slot] reserves.[slot]

                            if maxSpeed > 1e-4 then
                                let passSpeedBound =
                                    if bestFinite then
                                        let pb = float32 (best * maxSpeed + footReach + 1e-3)
                                        dSq32 < pb * pb
                                    else
                                        true

                                if passSpeedBound then
                                    let dx = targetX - float posX.[slot]
                                    let dy = targetY - float posY.[slot]
                                    let rawDist = sqrt (dx * dx + dy * dy)
                                    let dist = max 0.0 (rawDist - footReach)

                                    if dist <= 1e-6 then
                                        best <- 0.0
                                        bestFinite <- true
                                        boundSq <- 0.0f
                                        bestTauFadeReady <- false
                                    else
                                        let initial = (float velX.[slot] * dx + float velY.[slot] * dy) / rawDist

                                        let mayBeat =
                                            if bestFinite then
                                                if not bestTauFadeReady then
                                                    bestTauFade <- sprintTau * (1.0 - exp (-best / sprintTau))
                                                    bestTauFadeReady <- true

                                                let start = MatchMath.clamp 0.0 maxSpeed initial
                                                let deficit = maxSpeed - start
                                                let maxDistInBest = maxSpeed * best - deficit * bestTauFade
                                                maxDistInBest + 2e-4 >= dist
                                            else
                                                true

                                        if mayBeat then
                                            let t = Locomotion.timeToCover maxSpeed sprintTau initial dist

                                            if t < best then
                                                best <- t
                                                bestFinite <- true
                                                bestTauFadeReady <- false

                                                if best <= 0.0 then
                                                    boundSq <- 0.0f
                                                else
                                                    let b = float32 (best * sprint + footReach + 1e-3)
                                                    boundSq <- b * b

                best

    /// SIMD-accelerated fastest outfield arrival using a pre-gathered `TeamPositionCache` snapshot and caller-owned
    /// `distSqScratch` buffer (race-free under parallel Home/Away lanes). Computes `freshness` and `exp(-best/tau)`
    /// lazily only for candidates that survive AVX2 squared-distance and per-player speed pruning. When `cutoffTime`
    /// is finite and any player arrives in `<= cutoffTime`, returns early since the caller already knows its verdict.
    /// Bit-for-bit identical to `fastestOutfieldArrival` when `cutoffTime = Double.NegativeInfinity`.
    let fastestOutfieldArrivalCached
        (cfg: MovementConfig)
        (footReach: float)
        (frame: TeamFrame)
        (cache: TeamPositionCache)
        (distSqScratch: float32[])
        (excludeIndex: int)
        (cutoffTime: float)
        (targetX: float)
        (targetY: float)
        : float =
        let count = cache.OutfieldCount

        if count <= 0 then
            System.Double.PositiveInfinity
        else
            let nearest =
                SimdKernels.distSqAndNearest32
                    count
                    cache.OutfieldX32
                    cache.OutfieldY32
                    excludeIndex
                    (float32 targetX)
                    (float32 targetY)
                    distSqScratch

            if nearest < 0 then
                System.Double.PositiveInfinity
            else
                let outSlot = cache.OutfieldSlot
                let sprint = float cfg.SprintSpeed
                let sprintTau = float cfg.SprintTau

                let mutable best =
                    arrivalSeconds cfg footReach frame outSlot.[nearest] targetX targetY

                // Zero arrival or an arrival already at/below the caller's cutoff cannot change the decision.
                if best <= 0.0 || best <= cutoffTime then
                    best
                else
                    let mutable bestFinite = not (System.Double.IsPositiveInfinity best)

                    let mutable boundSq =
                        if bestFinite then
                            let b = float32 (best * sprint + footReach + 1e-3)
                            b * b
                        else
                            System.Single.MaxValue

                    let mutable candMask =
                        if bestFinite then
                            SimdKernels.maskLessThan32 count distSqScratch boundSq
                        else
                            ((1u <<< count) - 1u)
                            &&& (if excludeIndex >= 0 && excludeIndex < count then
                                     ~~~(1u <<< excludeIndex)
                                 else
                                     System.UInt32.MaxValue)

                    candMask <- candMask &&& ~~~(1u <<< nearest)

                    if candMask <> 0u then
                        // Exact distance covered in `best` seconds is convex/increasing in t; evaluate exp lazily
                        // only if at least one candidate survives per-player speed pruning.
                        let mutable bestTauFadeReady = false
                        let mutable bestTauFade = 0.0
                        let posX = frame.PosX
                        let posY = frame.PosY
                        let velX = frame.VelX
                        let velY = frame.VelY
                        let conditions = frame.Condition
                        let reserves = frame.Reserve

                        while candMask <> 0u do
                            let idx = System.Numerics.BitOperations.TrailingZeroCount candMask
                            candMask <- candMask &&& (candMask - 1u)
                            let dSq32 = distSqScratch.[idx]

                            if not bestFinite || dSq32 < boundSq then
                                let slot = outSlot.[idx]
                                let maxSpeed = sprint * Locomotion.freshness cfg conditions.[slot] reserves.[slot]

                                if maxSpeed > 1e-4 then
                                    let passSpeedBound =
                                        if bestFinite then
                                            let pb = float32 (best * maxSpeed + footReach + 1e-3)
                                            dSq32 < pb * pb
                                        else
                                            true

                                    if passSpeedBound then
                                        let dx = targetX - float posX.[slot]
                                        let dy = targetY - float posY.[slot]
                                        let rawDist = sqrt (dx * dx + dy * dy)
                                        let dist = max 0.0 (rawDist - footReach)

                                        if dist <= 1e-6 then
                                            best <- 0.0
                                            candMask <- 0u
                                        else
                                            let initial = (float velX.[slot] * dx + float velY.[slot] * dy) / rawDist

                                            let mayBeat =
                                                if bestFinite then
                                                    if not bestTauFadeReady then
                                                        bestTauFade <- sprintTau * (1.0 - exp (-best / sprintTau))
                                                        bestTauFadeReady <- true

                                                    let start = MatchMath.clamp 0.0 maxSpeed initial
                                                    let deficit = maxSpeed - start
                                                    let maxDistInBest = maxSpeed * best - deficit * bestTauFade
                                                    maxDistInBest + 2e-4 >= dist
                                                else
                                                    true

                                            if mayBeat then
                                                let t = Locomotion.timeToCover maxSpeed sprintTau initial dist

                                                if t < best then
                                                    best <- t
                                                    bestTauFadeReady <- false

                                                    if best <= 0.0 || best <= cutoffTime then
                                                        candMask <- 0u
                                                    else
                                                        bestFinite <- true
                                                        let b = float32 (best * sprint + footReach + 1e-3)
                                                        boundSq <- b * b

                    best

    /// Refreshes a team's per-tick attacking/mirrored `PositionPoint` arrays and, when `needSpatialSnapshot` is true,
    /// its world-space SIMD snapshot (`WorldAll*`, `OutfieldSlot/X32/Y32`) before parallel lane work.
    let refreshTeamSnapshotAndPositions (dir: float) (needSpatialSnapshot: bool) (team: TeamWorld) : unit =
        let frame = team.Frame
        let cache = team.PositionCache
        let slotCount = frame.SlotCount

        if team.OwnPositions.Length <> slotCount then
            team.OwnPositions <- Array.zeroCreate slotCount

        if team.MirroredPositions.Length <> slotCount then
            team.MirroredPositions <- Array.zeroCreate slotCount

        let posX = frame.PosX
        let posY = frame.PosY
        let ownPos = team.OwnPositions
        let mirPos = team.MirroredPositions
        let negDir = -dir

        for i = 0 to slotCount - 1 do
            let x = float posX.[i]
            let y = float posY.[i]
            ownPos.[i] <- FPoint.ofXY (x * dir) y
            mirPos.[i] <- FPoint.ofXY (x * negDir) y

        if not needSpatialSnapshot then
            cache.WorldAllCount <- 0
            cache.OutfieldCount <- 0
        else
            let active = MatchWorld.activeSlots frame
            let roles = frame.SlotRoles
            let allCount = min active.Length cache.WorldAllX.Length
            let mutable outCount = 0
            let outCap = cache.OutfieldX32.Length
            let wAllX = cache.WorldAllX
            let wAllY = cache.WorldAllY
            let outSlot = cache.OutfieldSlot
            let outX32 = cache.OutfieldX32
            let outY32 = cache.OutfieldY32

            for i = 0 to allCount - 1 do
                let slot = active.[i]
                let x32 = posX.[slot]
                let y32 = posY.[slot]
                wAllX.[i] <- float x32
                wAllY.[i] <- float y32

                if roles.[slot] <> SlotRole.Goalkeeper && outCount < outCap then
                    outSlot.[outCount] <- slot
                    outX32.[outCount] <- x32
                    outY32.[outCount] <- y32
                    outCount <- outCount + 1

            cache.WorldAllCount <- allCount
            cache.OutfieldCount <- outCount

            for i = allCount to wAllX.Length - 1 do
                wAllX.[i] <- 1e9
                wAllY.[i] <- 1e9

            for i = outCount to outCap - 1 do
                outX32.[i] <- 1e9f
                outY32.[i] <- 1e9f

    /// Cached SIMD version of `refineAttackTarget`: uses pre-gathered `ownCache`/`oppCache`, hoists the invariant
    /// `hasDraggableMarker` check once across all 5 stencil points, batches all 5 cover-shadow tests into a single
    /// AVX2 call, deduplicates clamped stencil points, and prunes candidates whose upper bound cannot beat `bestScore`.
    let refineAttackTargetCached
        (ctx: MatchContext)
        (side: ClubSide)
        (frame: TeamFrame)
        (oppFrame: TeamFrame)
        (ownCache: TeamPositionCache)
        (oppCache: TeamPositionCache)
        (slot: int)
        (carrierX: float)
        (carrierY: float)
        (baseX: float)
        (baseY: float)
        (offsideWorldX: float)
        : struct (float * float) =
        let iCfg = ctx.Config.Intelligence
        let p = MatchWorld.profileOf ctx side slot

        let awareness =
            MatchMath.clamp01 ((float p.Positioning + float p.Vision) / 200.0)
            * float frame.Cognitive.[slot]

        let blend = MatchMath.clamp01 (iCfg.OffBallValueWeight * awareness)

        if blend <= 0.05 then
            struct (baseX, baseY)
        else
            let mCfg = ctx.Config.Movement
            let reach = float ctx.Config.Ball.FootReach
            let invScale = max 0.05 (float iCfg.ArrivalScaleSeconds)
            let clearWeight = iCfg.CoverShadowEscapeWeight
            let dir = MatchMath.goalDirection side
            let rivalGoalX = dir * float Pitch.HalfLength
            let step = 4.5
            let inset = float ctx.Config.Positioning.TargetInset
            let halfL = float Pitch.HalfLength - inset
            let halfW = float Pitch.HalfWidth - inset
            let inward = if baseY >= 0.0 then -1.0 else 1.0
            let distSqScratch = ownCache.DistSqScratch

            // Decoy marker proximity depends only on the player and carrier, never on the stencil candidate.
            let px = float frame.PosX.[slot]
            let py = float frame.PosY.[slot]
            let curLat = abs (py - carrierY)
            let dragRadiusSq = float iCfg.DecoyDragRadius * float iCfg.DecoyDragRadius
            let mutable hasDraggableMarker = false
            let mutable oi = 0
            let oppAllCount = oppCache.WorldAllCount
            let oppAllX = oppCache.WorldAllX
            let oppAllY = oppCache.WorldAllY

            while not hasDraggableMarker && oi < oppAllCount do
                let ox = oppAllX.[oi]
                let oy = oppAllY.[oi]
                let dPlayerSq = (ox - px) * (ox - px) + (oy - py) * (oy - py)

                if dPlayerSq <= 20.25 then
                    let dCarrierSq =
                        (ox - carrierX) * (ox - carrierX) + (oy - carrierY) * (oy - carrierY)

                    if dCarrierSq <= dragRadiusSq then
                        hasDraggableMarker <- true

                oi <- oi + 1

            // Build all 5 stencil points up front, deduplicating points that collapse on touchline/offside clamps,
            // then test all cover-shadow segments in one register-resident AVX2 pass.
            let stX = ownCache.StencilX
            let stY = ownCache.StencilY
            stX.[0] <- baseX
            stY.[0] <- baseY
            let mutable stCount = 1

            let fwdRawX = MatchMath.clamp (-halfL) halfL (baseX + dir * step)

            let fwdX =
                if dir > 0.0 then
                    min fwdRawX (offsideWorldX - 0.8)
                else
                    max fwdRawX (offsideWorldX + 0.8)

            let stayRawX = MatchMath.clamp (-halfL) halfL baseX

            let stayX =
                if dir > 0.0 then
                    min stayRawX (offsideWorldX - 0.8)
                else
                    max stayRawX (offsideWorldX + 0.8)

            let yIn = MatchMath.clamp (-halfW) halfW (baseY + inward * step)
            let yOut = MatchMath.clamp (-halfW) halfW (baseY - inward * step)

            for k = 0 to 3 do
                let cx = if k < 2 then fwdX else stayX
                let cy = if k % 2 = 0 then yIn else yOut
                let mutable dup = false
                let mutable prev = 0

                while not dup && prev < stCount do
                    if stX.[prev] = cx && stY.[prev] = cy then
                        dup <- true
                    else
                        prev <- prev + 1

                if not dup then
                    stX.[stCount] <- cx
                    stY.[stCount] <- cy
                    stCount <- stCount + 1

            let shadowMask =
                SimdKernels.anyPointNearSegmentsFromOrigin64
                    oppAllCount
                    oppAllX
                    oppAllY
                    carrierX
                    carrierY
                    stCount
                    stX
                    stY
                    4.0
                    0.12
                    0.90
                    2.56

            let mutable bestX = baseX
            let mutable bestY = baseY
            let mutable bestScore = System.Double.NegativeInfinity

            for k = 0 to stCount - 1 do
                let cx = stX.[k]
                let cy = stY.[k]

                let clearBonus =
                    if (shadowMask &&& (1u <<< k)) <> 0u then
                        0.0
                    else
                        clearWeight

                let decoyBonus =
                    if hasDraggableMarker then
                        let candLat = abs (cy - carrierY)

                        if candLat > curLat + 1.5 then
                            0.25 * MatchMath.clamp01 ((candLat - curLat) / 6.0)
                        else
                            0.0
                    else
                        0.0

                let bonus = clearBonus + decoyBonus

                // Exact upper-bound pruning: ctrl <= 1.0 and threat <= 1.0, so if even ctrl=1 cannot beat bestScore
                // we skip sqrt, exp(-distGoal/28), both arrival races and exp(-margin) without changing any decision.
                if 1.0 + bonus > bestScore then
                    let gdx = cx - rivalGoalX
                    let distGoal = sqrt (gdx * gdx + cy * cy)
                    let threat = exp (-distGoal / 28.0)
                    let threatScale = 0.4 + 0.6 * threat

                    if threatScale + bonus > bestScore then
                        let tOwn =
                            fastestOutfieldArrivalCached
                                mCfg
                                reach
                                frame
                                ownCache
                                distSqScratch
                                -1
                                System.Double.NegativeInfinity
                                cx
                                cy

                        // Exact opponent arrival cutoff: to beat bestScore we need ctrl > (bestScore - bonus) / threatScale,
                        // so any opponent arriving at or below `oppCutoff` already proves this candidate cannot win.
                        let oppCutoff =
                            if not (System.Double.IsPositiveInfinity tOwn) && bestScore > bonus then
                                let needCtrl = (bestScore - bonus) / threatScale

                                if needCtrl > 0.0 && needCtrl < 1.0 then
                                    tOwn + invScale * log (needCtrl / (1.0 - needCtrl)) - 1e-6
                                else
                                    System.Double.NegativeInfinity
                            else
                                System.Double.NegativeInfinity

                        let tOpp =
                            fastestOutfieldArrivalCached mCfg reach oppFrame oppCache distSqScratch -1 oppCutoff cx cy

                        if tOpp > oppCutoff then
                            let ctrl =
                                if System.Double.IsPositiveInfinity tOwn && System.Double.IsPositiveInfinity tOpp then
                                    0.5
                                elif System.Double.IsPositiveInfinity tOwn then
                                    0.0
                                elif System.Double.IsPositiveInfinity tOpp then
                                    1.0
                                else
                                    let margin = (tOpp - tOwn) / invScale
                                    1.0 / (1.0 + exp (-margin))

                            let score = ctrl * threatScale + bonus

                            if score > bestScore then
                                bestScore <- score
                                bestX <- cx
                                bestY <- cy

            struct (baseX + (bestX - baseX) * blend, baseY + (bestY - baseY) * blend)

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
                (float (MatchWorld.passArrivalSpeed ctx.Config world side)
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
            * decoyDragValue oppFrame (float iCfg.DecoyDragRadius) carrierX carrierY px py candY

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
