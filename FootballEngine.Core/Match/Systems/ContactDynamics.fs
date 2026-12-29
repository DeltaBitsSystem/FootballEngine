namespace FootballEngine.Core.Match

open FootballEngine

open System
open System.Numerics
open System.Runtime.CompilerServices

/// Where a ball surface sits: on the body, or placed in the world by a committed save or block.
[<Struct>]
type private Placement =
    | OnBody
    | Gloves
    | Lunge

[<Struct>]
type private ImpactCandidate =
    { Fraction: float
      PlayerA: int
      PlayerB: int
      IsBall: bool
      Surface: ContactSurface
      FootFraction: float
      Placement: Placement }

/// The sole 40 Hz integrator for player roots and the ball. Candidate scans use
/// fixed-capacity per-match scratch; rendering and event capture never feed back.
module ContactDynamics =
    let private wrapAngle angle =
        if angle > System.Math.PI || angle <= -System.Math.PI then
            angle - 2.0 * System.Math.PI * System.Math.Round(angle / (2.0 * System.Math.PI))
        else
            angle

    let private playerValue (PlayerId value) = value

    let private surfaceTag surface =
        match surface with
        | ContactSurface.ContactTorso -> 0
        | ContactSurface.ContactHead -> 1
        | ContactSurface.ContactLeg -> 2
        | ContactSurface.ContactFoot -> 3
        | ContactSurface.ContactHand -> 4
        | ContactSurface.ContactBall -> 5

    let private profileAt (ctx: MatchContext) (scratch: ContactScratch) index =
        MatchWorld.profileOf ctx scratch.Sides[index] scratch.Slots[index]

    let private playerIdAt ctx scratch index = (profileAt ctx scratch index).Id

    let private actionAt (frame: TeamFrame) slot : ContactAction voption =
        let actions = frame.ContactActions

        if
            actions[slot].IsSome
            && actions[slot].Value.Phase = ContactActionPhase.ContactActionCommitted
        then
            actions[slot]
        else
            ValueNone

    /// A boot challenge whose leg is still out: committed, or completed on the ball but within the committed window,
    /// when a late follow-through can still catch the opponent's legs.
    let private bootChallenge
        (config: ContactActionConfig)
        (tick: int<subtick>)
        (actions: ContactAction voption[])
        (generations: int[])
        slot
        : ContactAction voption =
        if actions[slot].IsSome then
            let action = actions[slot].Value

            if
                (action.Kind = ContactActionKind.ContactStandingTackle
                 || action.Kind = ContactActionKind.ContactSlidingTackle)
                && action.Generation = generations[slot]
                && (action.Phase = ContactActionPhase.ContactActionCommitted
                    || action.Phase = ContactActionPhase.ContactActionCompleted
                       && tick < action.CommitAt + config.CommittedDuration)
            then
                ValueSome action
            else
                ValueNone
        else
            ValueNone

    let private footPositionFor
        (ctx: MatchContext)
        (bodyFacing: float32[])
        slot
        (action: ContactAction voption)
        (morphology: PhysicalMorphology)
        rootX
        rootY
        forwardFraction
        : struct (float * float * float) =
        let baseFacing = float bodyFacing[slot]

        let facing =
            match action with
            | ValueSome committed ->
                let targetAngle =
                    atan2 (float committed.PredictedY - rootY) (float committed.PredictedX - rootX)

                let change = wrapAngle (targetAngle - baseFacing)

                baseFacing
                + MatchMath.clamp
                    (-float ctx.Config.ContactAction.MaximumReorientation)
                    (float ctx.Config.ContactAction.MaximumReorientation)
                    change
            | ValueNone -> baseFacing

        let footLength =
            if morphology.FootLength > 0.0f then
                float morphology.FootLength
            else
                float ctx.Config.Contact.FootRadius * 2.0

        let errorX, errorY, errorZ =
            match action with
            | ValueSome committed -> float committed.ErrorX, float committed.ErrorY, float committed.ErrorZ
            | ValueNone -> 0.0, 0.0, 0.0

        let extends =
            match action with
            | ValueSome committed ->
                match committed.Kind with
                | ContactActionKind.ContactTrap
                | ContactActionKind.ContactStrike
                | ContactActionKind.ContactStandingTackle
                | ContactActionKind.ContactSlidingTackle -> true
                | _ -> false
            | ValueNone -> false

        match action with
        | ValueSome committed when extends ->
            let dx = float committed.PredictedX - rootX
            let dy = float committed.PredictedY - rootY
            let distance = sqrt (dx * dx + dy * dy)
            let change = wrapAngle (atan2 dy dx - baseFacing)

            // A committed boot is planted where the ball will be, not under the hips: a player meets a ball beside him
            // by stretching the leg sideways. Behind him he cannot, so that falls back to the reoriented stance.
            if distance > 1e-6 && abs change <= System.Math.PI / 2.0 then
                let limit =
                    match committed.Kind with
                    | ContactActionKind.ContactSlidingTackle -> ctx.Config.ContactAction.SlidingReach
                    | _ -> ctx.Config.ContactAction.FootReach

                let reach = min distance (float limit)
                let along = max 0.0 (reach - footLength * (0.8 - forwardFraction))

                struct (rootX + dx / distance * along + errorX, rootY + dy / distance * along + errorY, errorZ)
            else
                struct (rootX + cos facing * footLength * forwardFraction + errorX,
                        rootY + sin facing * footLength * forwardFraction + errorY,
                        errorZ)
        | _ ->
            struct (rootX + cos facing * footLength * forwardFraction + errorX,
                    rootY + sin facing * footLength * forwardFraction + errorY,
                    errorZ)

    let private footPosition
        ctx
        (bodyFacing: float32[])
        (action: ContactAction voption)
        slot
        morphology
        rootX
        rootY
        forwardFraction
        =
        footPositionFor ctx bodyFacing slot action morphology rootX rootY forwardFraction

    let private footContactRadius (contact: ContactConfig) =
        let radius = float contact.FootRadius
        // The shared centerline envelope covers lateral reach of two planted boots without another collision scan.
        sqrt (2.0 * radius * radius)

    let private contactControl (ball: BallState) : ContactControlSnapshot =
        match ball.Control with
        | BallControl.Controlled(side, player) when ball.GKHoldSince.IsSome ->
            { Kind = ContactControlKind.HeldBall
              Side = ValueSome side
              Player = ValueSome player }
        | BallControl.Controlled(side, player) ->
            { Kind = ContactControlKind.ControlledBall
              Side = ValueSome side
              Player = ValueSome player }
        | BallControl.Receiving(side, player, _) ->
            { Kind = ContactControlKind.ReceivingBall
              Side = ValueSome side
              Player = ValueSome player }
        | BallControl.Contesting side ->
            { Kind = ContactControlKind.ContestedBall
              Side = ValueSome side
              Player = ValueNone }
        | BallControl.Airborne ->
            { Kind = ContactControlKind.UncontrolledBall
              Side = ValueNone
              Player = ValueNone }
        | BallControl.Free ->
            { Kind = ContactControlKind.UncontrolledBall
              Side = ValueNone
              Player = ValueNone }

    let private ballContactAllowed (world: World) (ball: BallState) =
        match world.State.Flow with
        | MatchFlow.Restart restart ->
            if restart.Phase = RestartPhase.AwaitingContact && restart.CommandIssued then
                let pendingRestartStrike =
                    match ball.PendingStrike with
                    | Some pending ->
                        match pending.Impulse.RestartId with
                        | Some rid -> rid = restart.Id
                        | None -> false
                    | None -> false

                pendingRestartStrike
                || (match ball.Impulse with
                    | Some impulse ->
                        match impulse.RestartId with
                        | Some rid -> rid = restart.Id
                        | None -> false
                    | None -> false)
            else
                false
        | _ -> true

    let private playerAt (world: World) (scratch: ContactScratch) index =
        MatchWorld.team world scratch.Sides[index], scratch.Slots[index]

    let private predictedAxis position velocity acceleration duration =
        position + velocity * duration + 0.5 * acceleration * duration * duration

    let private sweptTime x0 y0 z0 x1 y1 z1 radius =
        let dx, dy, dz = x1 - x0, y1 - y0, z1 - z0
        let c = x0 * x0 + y0 * y0 + z0 * z0 - radius * radius
        let a = dx * dx + dy * dy + dz * dz
        let b = 2.0 * (x0 * dx + y0 * dy + z0 * dz)

        if c <= 0.0 then
            ValueSome 0.0
        elif a <= 1e-18 then
            ValueNone
        else
            let discriminant = b * b - 4.0 * a * c

            if discriminant < 0.0 then
                ValueNone
            else
                let time = (-b - sqrt discriminant) / (2.0 * a)

                if time >= 0.0 && time <= 1.0 then
                    ValueSome time
                else
                    ValueNone

    /// Simultaneous impacts order by (lower player id, higher player id, surface), a ball impact sorting after any
    /// pair; the ids come from the per-body cache, so no profile lookup or tuple is needed per comparison.
    let private candidateKeyLess (scratch: ContactScratch) (candidate: ImpactCandidate) (previous: ImpactCandidate) =
        let ids = scratch.BodyPlayer

        let inline lowKey (impact: ImpactCandidate) =
            if impact.IsBall || ids[impact.PlayerA] <= ids[impact.PlayerB] then
                ids[impact.PlayerA]
            else
                ids[impact.PlayerB]

        let inline highKey (impact: ImpactCandidate) =
            if impact.IsBall then
                Int32.MaxValue
            elif ids[impact.PlayerA] <= ids[impact.PlayerB] then
                ids[impact.PlayerB]
            else
                ids[impact.PlayerA]

        let candidateLow, previousLow = lowKey candidate, lowKey previous

        if candidateLow <> previousLow then
            candidateLow < previousLow
        else
            let candidateHigh, previousHigh = highKey candidate, highKey previous

            if candidateHigh <> previousHigh then
                candidateHigh < previousHigh
            else
                surfaceTag candidate.Surface < surfaceTag previous.Surface

    let private considerCandidate
        (tolerance: float)
        (scratch: ContactScratch)
        (candidate: ImpactCandidate)
        (best: byref<ImpactCandidate voption>)
        =
        match best with
        | ValueNone -> best <- ValueSome candidate
        | ValueSome previous when candidate.Fraction < previous.Fraction - tolerance -> best <- ValueSome candidate
        | ValueSome previous when
            abs (candidate.Fraction - previous.Fraction) <= tolerance
            && candidateKeyLess scratch candidate previous
            ->
            best <- ValueSome candidate
        | _ -> ()

    /// Broad-phase bounds, once per tick: actions and morphology do not change within it. Every surface stays
    /// within Reach of its root (head at the full height, a committed boot at most the longer leg reach plus the
    /// foot and its execution error); BodyReach is the horizontal part a body or boot can meet another body with.
    /// Bodies, or a body and the ball, further apart than their bounds plus the step's travel cannot touch, so
    /// skipping them changes no result: every narrow test would miss.
    let private legReachOf (cfg: ContactConfig) (actionCfg: ContactActionConfig) =
        max (float actionCfg.FootReach) (float actionCfg.SlidingReach)
        + float cfg.LegRadius
        + footContactRadius cfg

    /// How far from its root any surface of a body with no action under way is: the corner of the box that holds its
    /// head, its hands and its planted feet.
    let private restingReach (cfg: ContactConfig) (scratch: ContactScratch) a =
        let across =
            2.0 * scratch.Radius[a]
            + scratch.FootLength[a]
            + 2.0 * float cfg.FootRadius
            + footContactRadius cfg

        let up = scratch.Height[a] + float cfg.HeadRadius
        sqrt (across * across + up * up)

    let private computeBodyReach
        (ctx: MatchContext)
        (world: World)
        (scratch: ContactScratch)
        (actions: ContactAction voption[])
        (generations: int[])
        legReach
        a
        slot
        =
        let cfg = ctx.Config.Contact
        let foot = scratch.FootLength[a] + float cfg.FootRadius * 2.0

        let error =
            match actions[slot] with
            | ValueSome action ->
                let ex, ey, ez = float action.ErrorX, float action.ErrorY, float action.ErrorZ
                sqrt (ex * ex + ey * ey + ez * ez)
            | ValueNone -> 0.0

        scratch.BodyReach[a] <- scratch.Radius[a] + legReach + foot + error
        scratch.MayBoot[a] <- (bootChallenge ctx.Config.ContactAction world.State.Tick actions generations slot).IsSome
        scratch.Reach[a] <- scratch.Height[a] + scratch.BodyReach[a]

    /// Marks the bodies that can still meet the ball before the tick ends: a necessary condition for findEarliest's
    /// per-step bound, so skipping the rest changes no result. Within the remaining time a body stays within its
    /// constant-acceleration travel of where it is now, and the ball within its speed plus what gravity and spin
    /// can add (drag, turf, bounces and the frame only slow it; Magnus does no work), so a body outside
    /// reach + both travels fails every step's test. Velocities change at impacts, so it is refreshed after each.
    let private ballTravelBound (ctx: MatchContext) (ball: BallState) remaining =
        let gravity = float ctx.Config.Ball.Gravity
        let p = ball.Position
        let spin = ball.Spin

        let spinSpeed =
            sqrt (
                float spin.X * float spin.X
                + float spin.Y * float spin.Y
                + float spin.Z * float spin.Z
            )

        let ballSpeed =
            sqrt (float p.Vx * float p.Vx + float p.Vy * float p.Vy + float p.Vz * float p.Vz)
            + spinSpeed * float ball.Radius

        ballSpeed * remaining + 0.5 * gravity * remaining * remaining

    let private markBallCandidates
        (ctx: MatchContext)
        (world: World)
        (scratch: ContactScratch)
        (ball: BallState)
        remaining
        =
        let ballTravel = ballTravelBound ctx ball remaining
        let mutable mask = 0UL

        let bx, by, bz =
            float ball.Position.X, float ball.Position.Y, float (ball.Position.Z + ball.Radius)

        let gravity = float ctx.Config.Ball.Gravity
        let ballRadius = float ball.Radius
        let margin = 0.05
        let halfGravRemSq = 0.5 * gravity * remaining * remaining
        let homeDive = world.Home.Dive.IsSome || world.Home.Block.IsSome
        let awayDive = world.Away.Dive.IsSome || world.Away.Block.IsSome
        let sides = scratch.Sides
        let startX = scratch.StartX
        let startY = scratch.StartY
        let startZ = scratch.StartZ
        let velZ = scratch.VelocityZ
        let reach = scratch.Reach
        let travel = scratch.Travel

        for a = 0 to scratch.Count - 1 do
            let teamDive = if sides[a] = ClubSide.Home then homeDive else awayDive

            if teamDive then
                mask <- mask ||| (1UL <<< a)
            else
                let dx, dy, dz = bx - startX[a], by - startY[a], bz - startZ[a]
                let vertical = abs velZ[a] * remaining + halfGravRemSq

                let bound = reach[a] + ballRadius + ballTravel + travel[a] + vertical + margin

                if dx * dx + dy * dy + dz * dz <= bound * bound then
                    mask <- mask ||| (1UL <<< a)

        scratch.BallCandidateMask <- mask

    let private markPairMasksFromCache (scratch: ContactScratch) =
        let struct (outerMask, activeMask) =
            SimdKernels.markPairMasks32Active
                scratch.Count
                0.051f
                scratch.StartX32
                scratch.StartY32
                scratch.ReachCache32
                scratch.PairCandidates

        scratch.PairOuterMask <- outerMask
        scratch.PairActiveMask <- activeMask

    let private markPairMasks (scratch: ContactScratch) =
        let count = scratch.Count
        let bodyReach = scratch.BodyReach
        let travel = scratch.Travel
        let reachCache32 = scratch.ReachCache32

        let mayBoot = scratch.MayBoot
        let radius = scratch.Radius
        let mutable anyBoot = false

        for a = 0 to count - 1 do
            anyBoot <- anyBoot || mayBoot[a]

        // Two bodies meet at the torso unless one of them has a boot out, so without a challenge on the pitch only
        // those a step from touching are pairs. Counting every man's leg made pairs of all the markers, every tick.
        for a = 0 to count - 1 do
            reachCache32[a] <- float32 ((if anyBoot then bodyReach[a] else radius[a]) + travel[a])

        markPairMasksFromCache scratch

    let private markPairCandidates (scratch: ContactScratch) remaining =
        let count = scratch.Count
        let startX = scratch.StartX
        let startY = scratch.StartY
        let startX32 = scratch.StartX32
        let startY32 = scratch.StartY32
        let velX = scratch.VelocityX
        let velY = scratch.VelocityY
        let accX = scratch.AccelerationX
        let accY = scratch.AccelerationY
        let travel = scratch.Travel
        let halfRemSq = 0.5 * remaining * remaining

        for a = 0 to count - 1 do
            startX32[a] <- float32 startX[a]
            startY32[a] <- float32 startY[a]
            let vx = velX[a]
            let vy = velY[a]
            let ax = accX[a]
            let ay = accY[a]

            travel[a] <- sqrt (vx * vx + vy * vy) * remaining + sqrt (ax * ax + ay * ay) * halfRemSq

        markPairMasks scratch

    /// A boot that misses the ball can still meet the victim's legs; a module function, not a closure over the
    /// running best, so the scan allocates nothing per pair.
    let private considerBoot
        (ctx: MatchContext)
        (world: World)
        (scratch: ContactScratch)
        (cfg: ContactConfig)
        tackler
        victim
        tx0
        ty0
        tx1
        ty1
        vx0
        vy0
        vx1
        vy1
        (best: byref<ImpactCandidate voption>)
        =
        let tacklerFrame = (MatchWorld.team world scratch.Sides[tackler]).Frame
        let tacklerSlot = scratch.Slots[tackler]
        let victimFrame = (MatchWorld.team world scratch.Sides[victim]).Frame

        let challenge =
            bootChallenge
                ctx.Config.ContactAction
                world.State.Tick
                tacklerFrame.ContactActions
                tacklerFrame.ContactGeneration
                tacklerSlot

        match challenge with
        | ValueSome _ when
            victimFrame.ContactState[scratch.Slots[victim]].Status
            <> BodyContactStatus.BodyFalling
            ->
            let morphology = (profileAt ctx scratch tackler).Morphology

            let struct (footX0, footY0, _) =
                footPositionFor ctx tacklerFrame.BodyFacing tacklerSlot challenge morphology tx0 ty0 0.8

            let struct (footX1, footY1, _) =
                footPositionFor ctx tacklerFrame.BodyFacing tacklerSlot challenge morphology tx1 ty1 0.8

            match
                sweptTime
                    (vx0 - footX0)
                    (vy0 - footY0)
                    0.0
                    (vx1 - footX1)
                    (vy1 - footY1)
                    0.0
                    (footContactRadius cfg + float cfg.LegRadius)
            with
            | ValueSome fraction ->
                considerCandidate
                    cfg.SimultaneousTolerance
                    scratch
                    { Fraction = fraction
                      PlayerA = tackler
                      PlayerB = victim
                      IsBall = false
                      Surface = ContactSurface.ContactFoot
                      FootFraction = 0.8
                      Placement = Placement.OnBody }
                    &best
            | ValueNone -> ()
        | _ -> ()

    /// One body surface swept against the ball's path over the step.
    let private considerBallSurface
        (cfg: ContactConfig)
        (scratch: ContactScratch)
        (ballRadius: float)
        b0x
        b0y
        b0z
        b1x
        b1y
        b1z
        a
        placement
        surface
        cx0
        cy0
        cz0
        cx1
        cy1
        cz1
        surfaceRadius
        footFraction
        (best: byref<ImpactCandidate voption>)
        =
        match
            sweptTime
                (b0x - cx0)
                (b0y - cy0)
                (b0z - cz0)
                (b1x - cx1)
                (b1y - cy1)
                (b1z - cz1)
                (surfaceRadius + ballRadius)
        with
        | ValueSome fraction ->
            considerCandidate
                cfg.SimultaneousTolerance
                scratch
                { Fraction = fraction
                  PlayerA = a
                  PlayerB = -1
                  IsBall = true
                  Surface = surface
                  FootFraction = footFraction
                  Placement = placement }
                &best
        | ValueNone -> ()

    let private findEarliest
        (ctx: MatchContext)
        (world: World)
        (scratch: ContactScratch)
        (ball: BallState)
        (ballMotion: BallDynamics.Motion)
        (ballCanMove: bool)
        (spinDecay: float)
        (duration: float)
        : struct (ImpactCandidate voption * BallDynamics.Motion * GoalFrameContact voption) =
        let cfg = ctx.Config.Contact
        let mutable best = ValueNone
        let mutable endMotion = ballMotion
        let mutable frameContact = ValueNone

        if ballCanMove then
            frameContact <- BallDynamics.advanceWithDecay ctx.Config.Ball duration spinDecay world.State.Tick &endMotion

        // Broad-phase already accumulated PairOuterMask and PairActiveMask inside SIMD, so no 22-body scan here.
        let ballCandMask = scratch.BallCandidateMask
        let candidateMask = ballCandMask ||| scratch.PairOuterMask
        let activeMask = ballCandMask ||| scratch.PairActiveMask
        let pairCandidates = scratch.PairCandidates

        if candidateMask = 0UL then
            struct (ValueNone, endMotion, frameContact)
        else
            let startX = scratch.StartX
            let startY = scratch.StartY
            let startZ = scratch.StartZ
            let velX = scratch.VelocityX
            let velY = scratch.VelocityY
            let accX = scratch.AccelerationX
            let accY = scratch.AccelerationY
            let endX = scratch.EndX
            let endY = scratch.EndY
            let travel = scratch.Travel

            let ballTravel =
                let dx, dy, dz =
                    endMotion.X - ballMotion.X, endMotion.Y - ballMotion.Y, endMotion.Z - ballMotion.Z

                sqrt (dx * dx + dy * dy + dz * dz)

            let mutable m = activeMask

            while m <> 0UL do
                let a = System.Numerics.BitOperations.TrailingZeroCount m
                m <- m &&& (m - 1UL)
                let sx, sy = startX[a], startY[a]
                let x1 = predictedAxis sx velX[a] accX[a] duration
                let y1 = predictedAxis sy velY[a] accY[a] duration
                let dx, dy = x1 - sx, y1 - sy
                endX[a] <- x1
                endY[a] <- y1
                travel[a] <- sqrt (dx * dx + dy * dy)

            let ballRadius = float ball.Radius
            let b0x, b0y, b0z = ballMotion.X, ballMotion.Y, ballMotion.Z + ballRadius
            let b1x, b1y, b1z = endMotion.X, endMotion.Y, endMotion.Z + ballRadius
            let bMinZ = min b0z b1z - ballRadius - 1e-9
            let bMaxZ = max b0z b1z + ballRadius + 1e-9
            let footRadius = scratch.FootContactRadius
            let headRadius = float cfg.HeadRadius
            let legRadius = float cfg.LegRadius
            let handRadius = float cfg.HandRadius
            let footZBase = float cfg.FootRadius * 0.65
            let ballAllowed = ballContactAllowed world ball
            let mutable candIter = candidateMask

            while candIter <> 0UL do
                let a = System.Numerics.BitOperations.TrailingZeroCount candIter
                candIter <- candIter &&& (candIter - 1UL)
                let mutable pending = pairCandidates[a]
                let isBallCand = (ballCandMask &&& (1UL <<< a)) <> 0UL
                let ax0, ay0, az0 = startX[a], startY[a], startZ[a]
                let ax1, ay1 = endX[a], endY[a]

                while pending <> 0UL do
                    let b = System.Numerics.BitOperations.TrailingZeroCount pending
                    pending <- pending &&& (pending - 1UL)
                    let dx, dy = scratch.StartX[b] - ax0, scratch.StartY[b] - ay0

                    let bound =
                        scratch.BodyReach[a]
                        + scratch.BodyReach[b]
                        + scratch.Travel[a]
                        + scratch.Travel[b]

                    if dx * dx + dy * dy <= bound * bound then
                        // The relative path is the straight segment sweptTime tests, at most both travels long: torsos
                        // further apart than their radii plus that cannot meet, so the test is skipped, not changed.
                        let torsoBound =
                            scratch.Radius[a]
                            + scratch.Radius[b]
                            + scratch.Travel[a]
                            + scratch.Travel[b]
                            + 1e-9

                        if
                            (scratch.ResolvedBodyRows[a] &&& (1UL <<< b)) = 0UL
                            && dx * dx + dy * dy <= torsoBound * torsoBound
                        then
                            let bx0, by0, bz0 = scratch.StartX[b], scratch.StartY[b], scratch.StartZ[b]
                            let bx1, by1 = scratch.EndX[b], scratch.EndY[b]
                            let relativeX0, relativeY0 = bx0 - ax0, by0 - ay0
                            let relativeX1, relativeY1 = bx1 - ax1, by1 - ay1
                            let radius = scratch.Radius[a] + scratch.Radius[b]

                            match sweptTime relativeX0 relativeY0 0.0 relativeX1 relativeY1 0.0 radius with
                            | ValueSome fraction ->
                                let za = predictedAxis az0 scratch.VelocityZ[a] 0.0 (duration * fraction)
                                let zb = predictedAxis bz0 scratch.VelocityZ[b] 0.0 (duration * fraction)
                                let aLow = za + scratch.Height[a] * cfg.CapsuleLowerHeightRatio
                                let aHigh = za + scratch.Height[a] * cfg.CapsuleUpperHeightRatio
                                let bLow = zb + scratch.Height[b] * cfg.CapsuleLowerHeightRatio
                                let bHigh = zb + scratch.Height[b] * cfg.CapsuleUpperHeightRatio

                                if aLow <= bHigh && bLow <= aHigh then
                                    considerCandidate
                                        cfg.SimultaneousTolerance
                                        scratch
                                        { Fraction = fraction
                                          PlayerA = a
                                          PlayerB = b
                                          IsBall = false
                                          Surface = ContactSurface.ContactTorso
                                          FootFraction = 0.0
                                          Placement = Placement.OnBody }
                                        &best
                            | ValueNone -> ()

                        // A tackle that misses the ball meets the legs: tripping and kicking are the boot striking them (Law 12).
                        // Only opponents are scanned; a boot among teammates is an accident the torso solver already separates.
                        if
                            scratch.Sides[a] <> scratch.Sides[b]
                            && (scratch.MayBoot[a] || scratch.MayBoot[b])
                        then
                            let bx0, by0 = scratch.StartX[b], scratch.StartY[b]
                            let bx1, by1 = scratch.EndX[b], scratch.EndY[b]

                            considerBoot ctx world scratch cfg a b ax0 ay0 ax1 ay1 bx0 by0 bx1 by1 &best
                            considerBoot ctx world scratch cfg b a bx0 by0 bx1 by1 ax0 ay0 ax1 ay1 &best

                if isBallCand then
                    let side, slot = scratch.Sides[a], scratch.Slots[a]
                    let team = MatchWorld.team world side
                    let px0, py0, pz0 = ax0, ay0, az0
                    let pz1 = predictedAxis pz0 scratch.VelocityZ[a] 0.0 duration

                    // Most players are nowhere near the ball; the cheap bound runs before any per-player lookup.
                    let ballNear =
                        let dx, dy, dz = b0x - px0, b0y - py0, b0z - pz0

                        let bound =
                            scratch.Reach[a] + ballRadius + ballTravel + scratch.Travel[a] + abs (pz1 - pz0)

                        dx * dx + dy * dy + dz * dz <= bound * bound
                        // A dive's gloves wait at a fixed point in the world, not relative to the keeper's root.
                        || team.Dive.IsSome
                        || team.Block.IsSome

                    if ballNear && ballAllowed && (scratch.ResolvedBallMask &&& (1UL <<< a)) = 0UL then
                        let frame = team.Frame
                        let actorId = team.RosterIds[slot]
                        let px1, py1 = ax1, ay1

                        let ownerIsActor =
                            match ball.Control with
                            | BallControl.Controlled(ownerSide, owner)
                            | BallControl.Receiving(ownerSide, owner, _) -> ownerSide = side && owner = actorId
                            | _ -> false

                        let isPendingStrikeActor =
                            match ball.PendingStrike with
                            | Some pending -> pending.Side = side && pending.Slot = slot
                            | None -> false

                        let isCommittingStrikeActor =
                            match ball.Impulse with
                            | Some impulse ->
                                impulse.ActorId = actorId
                                && world.State.Tick - SimTick.value impulse.ContactTick <= cfg.StrikeSeparation
                            | None -> false

                        if not ownerIsActor && not isPendingStrikeActor && not isCommittingStrikeActor then
                            let h = scratch.Height[a]
                            let pzMin = min pz0 pz1
                            let pzMax = max pz0 pz1

                            // Exact Z-band rejection: a surface whose vertical envelope never overlaps the ball's Z span
                            // cannot satisfy |bZ(t) - cZ(t)| <= r + ballRadius anywhere on [0, 1].
                            let torsoOff = h * 0.52
                            let torsoRadius = scratch.Radius[a]

                            if
                                pzMax + torsoOff + torsoRadius >= bMinZ
                                && pzMin + torsoOff - torsoRadius <= bMaxZ
                            then
                                considerBallSurface
                                    cfg
                                    scratch
                                    ballRadius
                                    b0x
                                    b0y
                                    b0z
                                    b1x
                                    b1y
                                    b1z
                                    a
                                    Placement.OnBody
                                    ContactSurface.ContactTorso
                                    px0
                                    py0
                                    (pz0 + torsoOff)
                                    px1
                                    py1
                                    (pz1 + torsoOff)
                                    torsoRadius
                                    0.0
                                    &best

                            let headOff = h * 0.91

                            if pzMax + headOff + headRadius >= bMinZ && pzMin + headOff - headRadius <= bMaxZ then
                                considerBallSurface
                                    cfg
                                    scratch
                                    ballRadius
                                    b0x
                                    b0y
                                    b0z
                                    b1x
                                    b1y
                                    b1z
                                    a
                                    Placement.OnBody
                                    ContactSurface.ContactHead
                                    px0
                                    py0
                                    (pz0 + headOff)
                                    px1
                                    py1
                                    (pz1 + headOff)
                                    headRadius
                                    0.0
                                    &best

                            let legOff = h * 0.20

                            if pzMax + legOff + legRadius >= bMinZ && pzMin + legOff - legRadius <= bMaxZ then
                                considerBallSurface
                                    cfg
                                    scratch
                                    ballRadius
                                    b0x
                                    b0y
                                    b0z
                                    b1x
                                    b1y
                                    b1z
                                    a
                                    Placement.OnBody
                                    ContactSurface.ContactLeg
                                    px0
                                    py0
                                    (pz0 + legOff)
                                    px1
                                    py1
                                    (pz1 + legOff)
                                    legRadius
                                    0.0
                                    &best

                            let contactAction = actionAt frame slot
                            let bf = frame.BodyFacing[slot]

                            let footErrZ =
                                match contactAction with
                                | ValueSome committed -> float committed.ErrorZ
                                | ValueNone -> 0.0

                            let footZOff = footZBase + footErrZ

                            if pzMax + footZOff + footRadius >= bMinZ && pzMin + footZOff - footRadius <= bMaxZ then
                                // Hoist foot ray geometry once per endpoint instead of recomputing atan2/sin/cos 6 times.
                                let footLength =
                                    let fl = scratch.FootLength[a]
                                    if fl > 0.0 then fl else float cfg.FootRadius * 2.0

                                match contactAction with
                                | ValueNone ->
                                    if bf <> scratch.CachedFacing[a] then
                                        let struct (sy, sx) = sinCos (float bf)
                                        scratch.CachedFacing[a] <- bf
                                        scratch.CachedSinFacing[a] <- sy
                                        scratch.CachedCosFacing[a] <- sx

                                    let stepX = scratch.CachedCosFacing[a] * footLength
                                    let stepY = scratch.CachedSinFacing[a] * footLength
                                    let fz0 = pz0 + footZBase
                                    let fz1 = pz1 + footZBase

                                    for feature = 0 to 2 do
                                        let footFraction = float feature * 0.4

                                        considerBallSurface
                                            cfg
                                            scratch
                                            ballRadius
                                            b0x
                                            b0y
                                            b0z
                                            b1x
                                            b1y
                                            b1z
                                            a
                                            Placement.OnBody
                                            ContactSurface.ContactFoot
                                            (px0 + stepX * footFraction)
                                            (py0 + stepY * footFraction)
                                            fz0
                                            (px1 + stepX * footFraction)
                                            (py1 + stepY * footFraction)
                                            fz1
                                            footRadius
                                            footFraction
                                            &best
                                | ValueSome committed ->
                                    let baseFacing = float bf
                                    let errorX, errorY = float committed.ErrorX, float committed.ErrorY
                                    let maxReorient = float ctx.Config.ContactAction.MaximumReorientation

                                    let extends =
                                        match committed.Kind with
                                        | ContactActionKind.ContactTrap
                                        | ContactActionKind.ContactStrike
                                        | ContactActionKind.ContactStandingTackle
                                        | ContactActionKind.ContactSlidingTackle -> true
                                        | _ -> false

                                    let limit =
                                        if committed.Kind = ContactActionKind.ContactSlidingTackle then
                                            float ctx.Config.ContactAction.SlidingReach
                                        else
                                            float ctx.Config.ContactAction.FootReach

                                    let dx0 = float committed.PredictedX - px0
                                    let dy0 = float committed.PredictedY - py0
                                    let change0 = wrapAngle (atan2 dy0 dx0 - baseFacing)
                                    let dist0 = if extends then sqrt (dx0 * dx0 + dy0 * dy0) else 0.0
                                    let inFront0 = extends && dist0 > 1e-6 && abs change0 <= System.Math.PI / 2.0
                                    let reach0 = if inFront0 then min dist0 limit else 0.0

                                    let dirX0, dirY0 =
                                        if inFront0 then
                                            dx0 / dist0, dy0 / dist0
                                        else
                                            let f0 = baseFacing + MatchMath.clamp -maxReorient maxReorient change0
                                            let struct (s0, c0) = sinCos f0
                                            c0 * footLength, s0 * footLength

                                    let dx1 = float committed.PredictedX - px1
                                    let dy1 = float committed.PredictedY - py1
                                    let change1 = wrapAngle (atan2 dy1 dx1 - baseFacing)
                                    let dist1 = if extends then sqrt (dx1 * dx1 + dy1 * dy1) else 0.0
                                    let inFront1 = extends && dist1 > 1e-6 && abs change1 <= System.Math.PI / 2.0
                                    let reach1 = if inFront1 then min dist1 limit else 0.0

                                    let dirX1, dirY1 =
                                        if inFront1 then
                                            dx1 / dist1, dy1 / dist1
                                        else
                                            let f1 = baseFacing + MatchMath.clamp -maxReorient maxReorient change1
                                            let struct (s1, c1) = sinCos f1
                                            c1 * footLength, s1 * footLength

                                    let fz0 = pz0 + footZBase + footErrZ
                                    let fz1 = pz1 + footZBase + footErrZ

                                    for feature = 0 to 2 do
                                        let footFraction = float feature * 0.4

                                        let footX0, footY0 =
                                            if inFront0 then
                                                let along = max 0.0 (reach0 - footLength * (0.8 - footFraction))
                                                px0 + dirX0 * along + errorX, py0 + dirY0 * along + errorY
                                            else
                                                px0 + dirX0 * footFraction + errorX, py0 + dirY0 * footFraction + errorY

                                        let footX1, footY1 =
                                            if inFront1 then
                                                let along = max 0.0 (reach1 - footLength * (0.8 - footFraction))
                                                px1 + dirX1 * along + errorX, py1 + dirY1 * along + errorY
                                            else
                                                px1 + dirX1 * footFraction + errorX, py1 + dirY1 * footFraction + errorY

                                        considerBallSurface
                                            cfg
                                            scratch
                                            ballRadius
                                            b0x
                                            b0y
                                            b0z
                                            b1x
                                            b1y
                                            b1z
                                            a
                                            Placement.OnBody
                                            ContactSurface.ContactFoot
                                            footX0
                                            footY0
                                            fz0
                                            footX1
                                            footY1
                                            fz1
                                            footRadius
                                            footFraction
                                            &best

                            // A receiver set to cushion the ball keeps his arms out of its way; with the hands in the
                            // sweep, a ball dropping onto his chest met an arm first in one long pass in ten.
                            let armsClear =
                                match contactAction with
                                | ValueSome prepared -> prepared.Kind = ContactActionKind.ContactTrap
                                | ValueNone -> false

                            let handOff = h * 0.68

                            if
                                not armsClear
                                && pzMax + handOff + handRadius >= bMinZ
                                && pzMin + handOff - handRadius <= bMaxZ
                            then
                                if bf <> scratch.CachedFacing[a] then
                                    let struct (sy, sx) = sinCos (float bf)
                                    scratch.CachedFacing[a] <- bf
                                    scratch.CachedSinFacing[a] <- sy
                                    scratch.CachedCosFacing[a] <- sx

                                let shoulderWidth = scratch.ShoulderWidth[a]

                                let lateralX, lateralY =
                                    -scratch.CachedSinFacing[a] * shoulderWidth * 0.55,
                                    scratch.CachedCosFacing[a] * shoulderWidth * 0.55

                                for hand = 0 to 1 do
                                    let sign = float (2 * hand - 1)

                                    considerBallSurface
                                        cfg
                                        scratch
                                        ballRadius
                                        b0x
                                        b0y
                                        b0z
                                        b1x
                                        b1y
                                        b1z
                                        a
                                        Placement.OnBody
                                        ContactSurface.ContactHand
                                        (px0 + lateralX * sign)
                                        (py0 + lateralY * sign)
                                        (pz0 + handOff)
                                        (px1 + lateralX * sign)
                                        (py1 + lateralY * sign)
                                        (pz1 + handOff)
                                        handRadius
                                        0.0
                                        &best

                            // The gloves wait where the dive put them; the swept test against the ball's path decides the save.
                            match team.Dive with
                            | ValueSome dive when
                                dive.KeeperSlot = slot
                                && abs (int (world.State.Tick - dive.ContactAt))
                                   <= int ctx.Config.Keeper.HandWindow
                                ->
                                let hx, hy, hz = float dive.Hand.X, float dive.Hand.Y, float dive.Hand.Z

                                considerBallSurface
                                    cfg
                                    scratch
                                    ballRadius
                                    b0x
                                    b0y
                                    b0z
                                    b1x
                                    b1y
                                    b1z
                                    a
                                    Placement.Gloves
                                    ContactSurface.ContactHand
                                    hx
                                    hy
                                    hz
                                    hx
                                    hy
                                    hz
                                    (float ctx.Config.Keeper.HandRadius)
                                    0.0
                                    &best
                            | _ -> ()

                            // A lunging boot waits where the block put it, like a keeper's gloves.
                            match team.Block with
                            | ValueSome block when
                                block.BlockerSlot = slot
                                && abs (int (world.State.Tick - block.ContactAt))
                                   <= int ctx.Config.ContactAction.BlockWindow
                                ->
                                let fx, fy, fz = float block.Foot.X, float block.Foot.Y, float block.Foot.Z

                                considerBallSurface
                                    cfg
                                    scratch
                                    ballRadius
                                    b0x
                                    b0y
                                    b0z
                                    b1x
                                    b1y
                                    b1z
                                    a
                                    Placement.Lunge
                                    ContactSurface.ContactFoot
                                    fx
                                    fy
                                    fz
                                    fx
                                    fy
                                    fz
                                    footRadius
                                    0.0
                                    &best
                            | _ -> ()

            struct (best, endMotion, frameContact)

    /// Hoisted-constant turn-rate calculation matching Locomotion.turnRate bit-for-bit without per-body recomputation.
    let inline private fastTurnRate
        standingTurn
        sprintTurnDelta
        sprintSpeed
        turnChange
        turnAccelDtSq
        durationSafe
        speed
        oldRate
        angleError
        =
        let braking =
            turnChange * (sqrt (0.25 + 2.0 * abs angleError / turnAccelDtSq) - 0.5)

        let turnLimit = standingTurn + sprintTurnDelta * min 1.0 (speed / sprintSpeed)
        let limit = min turnLimit braking
        let wanted = max -limit (min limit (angleError / durationSafe))
        oldRate + max -turnChange (min turnChange (wanted - oldRate))

    // No top-level guard inside advanceSideMask so F# emits a single flat method instead of a $cont split.
    let private advanceSideMask
        (movement: MovementConfig)
        (frame: TeamFrame)
        (scratch: ContactScratch)
        (mask: uint64)
        (gravity: float)
        (duration: float)
        (durationSafe: float)
        =
        let halfLen = float Pitch.HalfLength
        let halfWid = float Pitch.HalfWidth
        let turnAccel = float movement.TurningAcceleration
        let turnChange = turnAccel * durationSafe
        let turnAccelDtSq = turnAccel * durationSafe * durationSafe
        let standingTurn = float movement.StandingTurnRate
        let sprintTurnDelta = float movement.SprintTurnRate - standingTurn
        let sprintSpeed = float movement.SprintSpeed

        let slots = scratch.Slots
        let startX = scratch.StartX
        let startY = scratch.StartY
        let startZ = scratch.StartZ
        let velX = scratch.VelocityX
        let velY = scratch.VelocityY
        let velZ = scratch.VelocityZ
        let accX = scratch.AccelerationX
        let accY = scratch.AccelerationY
        let targetFacingArr = frame.TargetFacing
        let bodyFacingArr = frame.BodyFacing
        let bodyAngVelArr = frame.BodyAngularVelocity
        let bodyAngAccArr = frame.BodyAngularAcceleration

        let mutable pending = mask

        while pending <> 0UL do
            let index = System.Numerics.BitOperations.TrailingZeroCount pending
            pending <- pending &&& (pending - 1UL)
            let slot = slots[index]

            let x0 = startX[index]
            let y0 = startY[index]
            let z0 = startZ[index]
            let vx0 = velX[index]
            let vy0 = velY[index]
            let vz0 = velZ[index]
            let ax = accX[index]
            let ay = accY[index]

            let x = predictedAxis x0 vx0 ax duration
            let y = predictedAxis y0 vy0 ay duration
            let vx = vx0 + ax * duration
            let vy = vy0 + ay * duration
            let airborne = z0 > 0.0 || vz0 > 0.0
            let zAcceleration = if airborne then -gravity else 0.0
            let z = predictedAxis z0 vz0 zAcceleration duration
            let vz = vz0 + zAcceleration * duration
            let grounded = z <= 0.0 && vz <= 0.0

            startX[index] <- MatchMath.clamp (-halfLen) halfLen x
            startY[index] <- MatchMath.clamp (-halfWid) halfWid y

            if grounded then
                startZ[index] <- 0.0
                velZ[index] <- 0.0
            else
                startZ[index] <- max 0.0 z
                velZ[index] <- vz

            velX[index] <- vx
            velY[index] <- vy

            let target = float targetFacingArr[slot]
            let current = float bodyFacingArr[slot]
            let rawDiff = target - current

            let angleError =
                if rawDiff >= -System.Math.PI && rawDiff < System.Math.PI then
                    rawDiff
                else
                    wrapAngle rawDiff

            let oldRate = float bodyAngVelArr[slot]

            if angleError = 0.0 && oldRate = 0.0 then
                bodyAngAccArr[slot] <- 0.0f
            else
                let speed = sqrt (vx * vx + vy * vy)

                let rate =
                    fastTurnRate
                        standingTurn
                        sprintTurnDelta
                        sprintSpeed
                        turnChange
                        turnAccelDtSq
                        durationSafe
                        speed
                        oldRate
                        angleError

                bodyAngVelArr[slot] <- float32 rate
                bodyAngAccArr[slot] <- float32 ((rate - oldRate) / durationSafe)
                let nextFacing = current + rate * duration

                bodyFacingArr[slot] <-
                    float32 (
                        if nextFacing >= -System.Math.PI && nextFacing < System.Math.PI then
                            nextFacing
                        else
                            wrapAngle nextFacing
                    )

    let private advancePlayers (ctx: SystemContext) (world: World) (scratch: ContactScratch) (mask: uint64) duration =
        if mask <> 0UL then
            let movement = ctx.Ctx.Config.Movement
            let gravity = float ctx.Ctx.Config.Ball.Gravity
            let durationSafe = max duration 1e-9
            let homeCount = scratch.HomeCount

            let homeMask =
                if homeCount >= 64 then
                    mask
                else
                    mask &&& ((1UL <<< homeCount) - 1UL)

            let awayMask = mask &&& (~~~homeMask)

            if homeMask <> 0UL then
                advanceSideMask movement world.Home.Frame scratch homeMask gravity duration durationSafe

            if awayMask <> 0UL then
                advanceSideMask movement world.Away.Frame scratch awayMask gravity duration durationSafe

    /// Computes gait-limited velocity on cache miss; kept out of line so the hot loop stays small in registers.
    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private computeGaitLimited
        (movement: MovementConfig)
        (scratch: ContactScratch)
        (bodyIndex: int)
        (tvx: float32)
        (tvy: float32)
        (bf: float32)
        : struct (float * float) =
        let vx = float tvx
        let vy = float tvy

        if bf <> scratch.CachedFacing[bodyIndex] then
            let struct (sy, sx) = sinCos (float bf)
            scratch.CachedFacing[bodyIndex] <- bf
            scratch.CachedSinFacing[bodyIndex] <- sy
            scratch.CachedCosFacing[bodyIndex] <- sx

        let fy = scratch.CachedSinFacing[bodyIndex]
        let fx = scratch.CachedCosFacing[bodyIndex]
        let forward = vx * fx + vy * fy
        let lateral = -vx * fy + vy * fx
        let side = float movement.SidestepSpeed
        let back = float movement.BackpedalSpeed

        // An ellipse in the body's frame: forward is left to the steering's own pace, the rest is bounded.
        let excess =
            if forward >= 0.0 then
                abs lateral / side
            else
                sqrt ((forward / back) * (forward / back) + (lateral / side) * (lateral / side))

        let outX, outY =
            if excess > 1.0 then
                let lateral = lateral / excess
                let forward = if forward >= 0.0 then forward else forward / excess
                forward * fx - lateral * fy, forward * fy + lateral * fx
            else
                vx, vy

        scratch.CachedTargetVx[bodyIndex] <- tvx
        scratch.CachedTargetVy[bodyIndex] <- tvy
        scratch.CachedGaitFacing[bodyIndex] <- bf
        scratch.CachedGaitX[bodyIndex] <- outX
        scratch.CachedGaitY[bodyIndex] <- outY
        struct (outX, outY)

    /// Cold wrong-foot plant check; only reached when running fast and reversing direction.
    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private checkWrongFootTrigger
        (agency: AgencyConfig)
        (movement: MovementConfig)
        (wrongFootCos: float)
        (frame: TeamFrame)
        (slot: int)
        (tick: int<subtick>)
        (perSecond: int)
        (speedSq: float)
        (wantedSq: float)
        (dot: float)
        =
        let speed = sqrt speedSq

        if
            speed >= float agency.WrongFootSpeed
            && dot < wrongFootCos * speed * sqrt wantedSq
        then
            let seconds =
                float agency.WrongFootSeconds * min 1.0 (speed / float movement.SprintSpeed)

            frame.MotorCommitUntil[slot] <- tick + max 1 (int (seconds * float perSecond)) * 1<subtick>
            frame.MotorCommitScale[slot] <- float32 agency.WrongFootScale

    let private pinnedRestartExecutor (world: World) side slot =
        match world.State.Flow with
        | MatchFlow.Restart restart when
            restart.Phase = RestartPhase.Positioning
            || restart.Phase = RestartPhase.Authorized
            || restart.Phase = RestartPhase.AwaitingContact
            ->
            match restart.Plan with
            | Some plan -> plan.Side = side && plan.Executor = (MatchWorld.team world side).RosterIds[slot]
            | None -> false
        | _ -> false

    let private effectiveInverseMass (ctx: MatchContext) (world: World) (scratch: ContactScratch) index =
        let frame = (MatchWorld.team world scratch.Sides[index]).Frame
        let slot = scratch.Slots[index]
        let profile = profileAt ctx scratch index

        let mass =
            if
                System.Double.IsFinite(float profile.Morphology.Mass)
                && profile.Morphology.Mass >= 40.0f
            then
                float profile.Morphology.Mass
            else
                float ctx.Config.Contact.FallbackMass

        let state = frame.ContactState[slot]

        let scale =
            if
                scratch.StartZ[index] > 0.0
                || scratch.VelocityZ[index] > 0.0
                || state.Support = BodySupport.NoBodySupport
            then
                ctx.Config.Contact.AirborneInverseMassScale
            else
                ctx.Config.Contact.SupportedInverseMassScale

        if pinnedRestartExecutor world scratch.Sides[index] slot then
            0.0
        else
            float scale / max 1.0 mass

    let private actionFor (world: World) (scratch: ContactScratch) index =
        let team, slot = playerAt world scratch index
        actionAt team.Frame slot

    let private updateBodyResponse
        (ctx: MatchContext)
        (world: World)
        (scratch: ContactScratch)
        index
        (byOpponent: bool)
        impulseX
        impulseY
        : unit =
        let team, slot = playerAt world scratch index
        let frame = team.Frame
        let deltaVelocityX = impulseX * effectiveInverseMass ctx world scratch index
        let deltaVelocityY = impulseY * effectiveInverseMass ctx world scratch index

        let deltaSpeed =
            sqrt (deltaVelocityX * deltaVelocityX + deltaVelocityY * deltaVelocityY)

        let old = frame.ContactState[slot]
        let perturbationX = float old.PerturbationX + deltaVelocityX
        let perturbationY = float old.PerturbationY + deltaVelocityY

        let speed =
            sqrt (
                float frame.VelX[slot] * float frame.VelX[slot]
                + float frame.VelY[slot] * float frame.VelY[slot]
            )

        let struct (offset, baseEdge, reach) =
            Balance.ofBody
                ctx.Config.Contact
                (MatchWorld.profileOf ctx scratch.Sides[index] slot)
                speed
                (sqrt (perturbationX * perturbationX + perturbationY * perturbationY))

        let stability = Balance.stability offset reach

        // A body already on its way down is not lifted back to a stagger by a smaller second bump.
        let nextStatus =
            if offset >= reach || old.Status = BodyContactStatus.BodyFalling then
                BodyContactStatus.BodyFalling
            elif offset >= baseEdge && deltaSpeed > 0.0 then
                BodyContactStatus.BodyStaggering
            else
                old.Status

        let changed = nextStatus <> old.Status

        // ExitsAt = EnteredAt marks a fall or stagger that announceBody has not yet timed and published.
        let exitsAt = if changed then world.State.Tick else old.ExitsAt

        frame.ContactState[slot] <-
            { old with
                Stability = float32 stability
                PerturbationX = float32 perturbationX
                PerturbationY = float32 perturbationY
                Status = nextStatus
                EnteredAt = if changed then world.State.Tick else old.EnteredAt
                ExitsAt = exitsAt
                LastContactAt = world.State.Tick
                LastOpponentContactAt =
                    if byOpponent then
                        world.State.Tick
                    else
                        old.LastOpponentContactAt
                Support =
                    if
                        nextStatus = BodyContactStatus.BodyFalling
                        || scratch.StartZ[index] > 0.0
                        || scratch.VelocityZ[index] > 0.0
                    then
                        BodySupport.NoBodySupport
                    else
                        BodySupport.DoubleFootSupport }

    let private resolveBodyContact
        (ctx: SystemContext)
        (world: World)
        (scratch: ContactScratch)
        (candidate: ImpactCandidate)
        (fraction: float)
        : ContactRecord voption =
        let a, b = candidate.PlayerA, candidate.PlayerB
        let ax, ay = scratch.StartX[a], scratch.StartY[a]
        let bx, by = scratch.StartX[b], scratch.StartY[b]
        let dx, dy = bx - ax, by - ay
        let distance = sqrt (dx * dx + dy * dy)

        let idA, idB = playerIdAt ctx.Ctx scratch a, playerIdAt ctx.Ctx scratch b

        let nx, ny =
            if distance > 1e-9 then dx / distance, dy / distance
            elif idA < idB then 0.0, 1.0
            else 0.0, -1.0

        let relativeX = scratch.VelocityX[b] - scratch.VelocityX[a]
        let relativeY = scratch.VelocityY[b] - scratch.VelocityY[a]
        let relativeZ = scratch.VelocityZ[b] - scratch.VelocityZ[a]
        let normalSpeed = relativeX * nx + relativeY * ny
        let inverseA = effectiveInverseMass ctx.Ctx world scratch a
        let inverseB = effectiveInverseMass ctx.Ctx world scratch b
        let inverseSum = max 1e-12 (inverseA + inverseB)
        let contactCfg = ctx.Ctx.Config.Contact

        let normalImpulse =
            if normalSpeed < -float contactCfg.VelocitySlop then
                -(1.0 + contactCfg.BodyRestitution) * normalSpeed / inverseSum
            else
                0.0

        let tangentX, tangentY = -ny, nx
        let tangentSpeed = relativeX * tangentX + relativeY * tangentY

        let tangentImpulse =
            MatchMath.clamp
                (-contactCfg.BodyFriction * normalImpulse)
                (contactCfg.BodyFriction * normalImpulse)
                (-tangentSpeed / inverseSum)

        let impulseX = normalImpulse * nx + tangentImpulse * tangentX
        let impulseY = normalImpulse * ny + tangentImpulse * tangentY

        let stateBeforeA =
            (MatchWorld.team world scratch.Sides[a]).Frame.ContactState[scratch.Slots[a]]

        let stateBeforeB =
            (MatchWorld.team world scratch.Sides[b]).Frame.ContactState[scratch.Slots[b]]

        let supportBeforeA = stateBeforeA.Support
        let supportBeforeB = stateBeforeB.Support

        scratch.VelocityX[a] <- scratch.VelocityX[a] - impulseX * inverseA
        scratch.VelocityY[a] <- scratch.VelocityY[a] - impulseY * inverseA
        scratch.VelocityX[b] <- scratch.VelocityX[b] + impulseX * inverseB
        scratch.VelocityY[b] <- scratch.VelocityY[b] + impulseY * inverseB

        let penetration = max 0.0 (scratch.Radius[a] + scratch.Radius[b] - distance)

        let correction =
            min (float contactCfg.MaximumPositionCorrection) (penetration * contactCfg.PositionCorrectionPercent)

        let correctionA = correction * inverseA / inverseSum
        let correctionB = correction * inverseB / inverseSum
        scratch.StartX[a] <- scratch.StartX[a] - nx * correctionA
        scratch.StartY[a] <- scratch.StartY[a] - ny * correctionA
        scratch.StartX[b] <- scratch.StartX[b] + nx * correctionB
        scratch.StartY[b] <- scratch.StartY[b] + ny * correctionB

        let opponents = scratch.Sides[a] <> scratch.Sides[b]
        updateBodyResponse ctx.Ctx world scratch a opponents (-impulseX) (-impulseY)
        updateBodyResponse ctx.Ctx world scratch b opponents impulseX impulseY

        let actionA, actionB = actionFor world scratch a, actionFor world scratch b

        let actorIndex, otherIndex, action =
            match actionA, actionB with
            | ValueSome action, _ -> a, b, ValueSome action
            | _, ValueSome action -> b, a, ValueSome action
            | _ when idA <= idB -> a, b, ValueNone
            | _ -> b, a, ValueNone

        let actorSide, actorSlot = scratch.Sides[actorIndex], scratch.Slots[actorIndex]
        let otherSide, otherSlot = scratch.Sides[otherIndex], scratch.Slots[otherIndex]

        let actorId, otherId =
            playerIdAt ctx.Ctx scratch actorIndex, playerIdAt ctx.Ctx scratch otherIndex

        let actorIsA = actorIndex = a
        let actorNormalX, actorNormalY = if actorIsA then nx, ny else -nx, -ny

        let actorRelativeX, actorRelativeY, actorRelativeZ =
            if actorIsA then
                relativeX, relativeY, relativeZ
            else
                -relativeX, -relativeY, -relativeZ

        let actorFrame = (MatchWorld.team world actorSide).Frame
        let otherFrame = (MatchWorld.team world otherSide).Frame

        let actorSupportBefore = if actorIsA then supportBeforeA else supportBeforeB

        let actorSupportAfter = actorFrame.ContactState[actorSlot].Support

        let statusChanged =
            (MatchWorld.team world scratch.Sides[a]).Frame.ContactState[scratch.Slots[a]].Status
            <> stateBeforeA.Status
            || (MatchWorld.team world scratch.Sides[b]).Frame.ContactState[scratch.Slots[b]].Status
               <> stateBeforeB.Status

        // Bodies leaning on each other in a crowd are resting contact: the solver keeps them apart, but without a
        // challenge, a fall or a stagger there is nothing to report. A record each was most of what it allocated.
        if
            action.IsNone
            && not statusChanged
            && -normalSpeed < float ctx.Ctx.Config.ContactAction.NewImpactThreshold
        then
            ValueNone
        else
            let recordId = ContactId world.NextContactId
            world.NextContactId <- world.NextContactId + 1UL
            let pointX = (ax + nx * scratch.Radius[a] + bx - nx * scratch.Radius[b]) * 0.5
            let pointY = (ay + ny * scratch.Radius[a] + by - ny * scratch.Radius[b]) * 0.5

            let actionId =
                match action with
                | ValueSome a -> ValueSome a.Id
                | ValueNone -> ValueNone

            let actionKind =
                match action with
                | ValueSome a -> ValueSome a.Kind
                | ValueNone -> ValueNone

            ValueSome
                { Id = recordId
                  Actor = actorId
                  ActorGeneration = actorFrame.ContactGeneration[actorSlot]
                  Other = ValueSome otherId
                  OtherGeneration = ValueSome otherFrame.ContactGeneration[otherSlot]
                  Action = actionId
                  ActionKind = actionKind
                  Tick = world.State.Tick
                  Fraction = fraction
                  PointX = pointX * 1.0<meter>
                  PointY = pointY * 1.0<meter>
                  PointZ = ((scratch.StartZ[a] + scratch.StartZ[b]) * 0.5) * 1.0<meter>
                  NormalX = actorNormalX
                  NormalY = actorNormalY
                  NormalZ = 0.0
                  SurfaceA = ContactSurface.ContactTorso
                  SurfaceB = ContactSurface.ContactTorso
                  RelativeVelocityX = actorRelativeX * 1.0<meterPerSecond>
                  RelativeVelocityY = actorRelativeY * 1.0<meterPerSecond>
                  RelativeVelocityZ = actorRelativeZ * 1.0<meterPerSecond>
                  NormalImpulse = normalImpulse
                  TangentialImpulse = abs tangentImpulse
                  SupportBefore = actorSupportBefore
                  SupportAfter = actorSupportAfter
                  BallTouched = false
                  BallTouchOrder = ValueNone
                  ControlBefore = contactControl world.State.Ball
                  ControlAfter = contactControl world.State.Ball }

    /// The boot meets the opponent's leg. The leg is swept rather than bounced (no restitution) and the hit lands
    /// below the centre of mass, so the victim takes a destabilising torque on top of the linear push.
    let private resolveBootContact
        (ctx: SystemContext)
        (world: World)
        (scratch: ContactScratch)
        (candidate: ImpactCandidate)
        (fraction: float)
        (action: ContactAction)
        : ContactRecord =
        let tackler, victim = candidate.PlayerA, candidate.PlayerB
        let tacklerSide, tacklerSlot = scratch.Sides[tackler], scratch.Slots[tackler]
        let victimSide, victimSlot = scratch.Sides[victim], scratch.Slots[victim]
        let tacklerFrame = (MatchWorld.team world tacklerSide).Frame
        let victimFrame = (MatchWorld.team world victimSide).Frame
        let morphology = (profileAt ctx.Ctx scratch tackler).Morphology

        let struct (footX, footY, footZ) =
            footPositionFor
                ctx.Ctx
                tacklerFrame.BodyFacing
                tacklerSlot
                (ValueSome action)
                morphology
                scratch.StartX[tackler]
                scratch.StartY[tackler]
                candidate.FootFraction

        let legX, legY = scratch.StartX[victim], scratch.StartY[victim]
        let dx, dy = legX - footX, legY - footY
        let distance = sqrt (dx * dx + dy * dy)

        let nx, ny =
            if distance > 1e-9 then
                dx / distance, dy / distance
            else
                let facing = float tacklerFrame.BodyFacing[tacklerSlot]
                cos facing, sin facing

        let relativeX = scratch.VelocityX[victim] - scratch.VelocityX[tackler]
        let relativeY = scratch.VelocityY[victim] - scratch.VelocityY[tackler]
        let relativeZ = scratch.VelocityZ[victim] - scratch.VelocityZ[tackler]
        let normalSpeed = relativeX * nx + relativeY * ny
        let inverseTackler = effectiveInverseMass ctx.Ctx world scratch tackler
        let inverseVictim = effectiveInverseMass ctx.Ctx world scratch victim
        let contactCfg = ctx.Ctx.Config.Contact

        let normalImpulse =
            if normalSpeed < -float contactCfg.VelocitySlop then
                -normalSpeed / max 1e-12 (inverseTackler + inverseVictim)
            else
                0.0

        let impulseX, impulseY = normalImpulse * nx, normalImpulse * ny
        let supportBefore = tacklerFrame.ContactState[tacklerSlot].Support
        scratch.VelocityX[tackler] <- scratch.VelocityX[tackler] - impulseX * inverseTackler
        scratch.VelocityY[tackler] <- scratch.VelocityY[tackler] - impulseY * inverseTackler
        scratch.VelocityX[victim] <- scratch.VelocityX[victim] + impulseX * inverseVictim
        scratch.VelocityY[victim] <- scratch.VelocityY[victim] + impulseY * inverseVictim
        updateBodyResponse ctx.Ctx world scratch tackler true (-impulseX) (-impulseY)
        updateBodyResponse ctx.Ctx world scratch victim true impulseX impulseY
        let recordId = ContactId world.NextContactId
        world.NextContactId <- world.NextContactId + 1UL

        { Id = recordId
          Actor = action.Actor
          ActorGeneration = tacklerFrame.ContactGeneration[tacklerSlot]
          Other = ValueSome(playerIdAt ctx.Ctx scratch victim)
          OtherGeneration = ValueSome victimFrame.ContactGeneration[victimSlot]
          Action = ValueSome action.Id
          ActionKind = ValueSome action.Kind
          Tick = world.State.Tick
          Fraction = fraction
          PointX = (footX + legX) * 0.5 * 1.0<meter>
          PointY = (footY + legY) * 0.5 * 1.0<meter>
          PointZ = (scratch.StartZ[tackler] + footZ + float contactCfg.FootRadius) * 1.0<meter>
          NormalX = nx
          NormalY = ny
          NormalZ = 0.0
          SurfaceA = ContactSurface.ContactFoot
          SurfaceB = ContactSurface.ContactLeg
          RelativeVelocityX = relativeX * 1.0<meterPerSecond>
          RelativeVelocityY = relativeY * 1.0<meterPerSecond>
          RelativeVelocityZ = relativeZ * 1.0<meterPerSecond>
          NormalImpulse = normalImpulse
          TangentialImpulse = 0.0
          SupportBefore = supportBefore
          SupportAfter = tacklerFrame.ContactState[tacklerSlot].Support
          BallTouched = false
          BallTouchOrder = ValueNone
          ControlBefore = contactControl world.State.Ball
          ControlAfter = contactControl world.State.Ball }

    let private resolveBallContact
        (ctx: SystemContext)
        (world: World)
        (scratch: ContactScratch)
        (candidate: ImpactCandidate)
        (fraction: float)
        (ball: BallState)
        (contactOrder: int)
        : BallState * ContactRecord * bool =
        let index = candidate.PlayerA
        let side, slot = scratch.Sides[index], scratch.Slots[index]
        let frame = (MatchWorld.team world side).Frame
        let profile = profileAt ctx.Ctx scratch index
        let facing = float frame.BodyFacing[slot]
        let morphology = profile.Morphology
        let height = scratch.Height[index]

        let surfaceX, surfaceY, surfaceZ, surfaceRadius =
            match candidate.Surface with
            | ContactSurface.ContactHead ->
                scratch.StartX[index],
                scratch.StartY[index],
                scratch.StartZ[index] + height * 0.91,
                float ctx.Ctx.Config.Contact.HeadRadius
            | ContactSurface.ContactLeg ->
                scratch.StartX[index],
                scratch.StartY[index],
                scratch.StartZ[index] + height * 0.20,
                float ctx.Ctx.Config.Contact.LegRadius
            | ContactSurface.ContactFoot when candidate.Placement = Placement.Lunge ->
                match (MatchWorld.team world side).Block with
                | ValueSome block ->
                    float block.Foot.X, float block.Foot.Y, float block.Foot.Z, footContactRadius ctx.Ctx.Config.Contact
                | ValueNone ->
                    scratch.StartX[index],
                    scratch.StartY[index],
                    scratch.StartZ[index] + float ctx.Ctx.Config.Contact.FootRadius,
                    footContactRadius ctx.Ctx.Config.Contact
            | ContactSurface.ContactFoot ->
                let struct (footX, footY, footZ) =
                    footPosition
                        ctx.Ctx
                        frame.BodyFacing
                        (actionAt frame slot)
                        slot
                        morphology
                        scratch.StartX[index]
                        scratch.StartY[index]
                        candidate.FootFraction

                footX,
                footY,
                scratch.StartZ[index] + float ctx.Ctx.Config.Contact.FootRadius * 0.65 + footZ,
                footContactRadius ctx.Ctx.Config.Contact
            | ContactSurface.ContactHand when candidate.Placement = Placement.Gloves ->
                match (MatchWorld.team world side).Dive with
                | ValueSome dive ->
                    float dive.Hand.X, float dive.Hand.Y, float dive.Hand.Z, float ctx.Ctx.Config.Keeper.HandRadius
                | ValueNone ->
                    scratch.StartX[index],
                    scratch.StartY[index],
                    scratch.StartZ[index] + height * 0.68,
                    float ctx.Ctx.Config.Keeper.HandRadius
            | ContactSurface.ContactHand ->
                let lateralX, lateralY = -sin facing, cos facing
                let ballX, ballY = float ball.Position.X, float ball.Position.Y

                let sign =
                    if
                        (ballX - scratch.StartX[index]) * lateralX
                        + (ballY - scratch.StartY[index]) * lateralY
                        >= 0.0
                    then
                        1.0
                    else
                        -1.0

                let width =
                    if morphology.ShoulderWidth > 0.0f then
                        float morphology.ShoulderWidth
                    else
                        scratch.Radius[index] * 2.0

                scratch.StartX[index] + lateralX * width * 0.55 * sign,
                scratch.StartY[index] + lateralY * width * 0.55 * sign,
                scratch.StartZ[index] + height * 0.68,
                float ctx.Ctx.Config.Contact.HandRadius
            | _ ->
                scratch.StartX[index],
                scratch.StartY[index],
                scratch.StartZ[index] + height * 0.52,
                scratch.Radius[index]

        let ballCenterZ = float (ball.Position.Z + ball.Radius)

        let dx, dy, dz =
            float ball.Position.X - surfaceX, float ball.Position.Y - surfaceY, ballCenterZ - surfaceZ

        let distance = sqrt (dx * dx + dy * dy + dz * dz)

        let nx, ny, nz =
            if distance > 1e-9 then
                dx / distance, dy / distance, dz / distance
            else
                let sideSign = if (playerValue profile.Id &&& 1) = 0 then 1.0 else -1.0
                cos facing * sideSign, sin facing * sideSign, 0.0

        // A stretching keeper turns his palm the way he is reaching and pushes the ball on round the post or over
        // the bar; with a sphere for gloves every parry came back into play and no save ever gave a corner.
        let nx, ny, nz =
            match (candidate.Placement = Placement.Gloves), (MatchWorld.team world side).Dive with
            | true, ValueSome dive when dive.Stretch > 0.0 ->
                let lateral = float dive.Hand.Y - scratch.StartY[index]
                let up = max 0.0 (float dive.Hand.Z - (scratch.StartZ[index] + height))
                let length = sqrt (lateral * lateral + up * up)

                if length > 1e-9 then
                    let turn = tan (float ctx.Ctx.Config.Keeper.ParryTurnAtStretch * dive.Stretch)
                    let tx = nx
                    let ty = ny + turn * lateral / length
                    let tz = nz + turn * up / length
                    let norm = sqrt (tx * tx + ty * ty + tz * tz)
                    tx / norm, ty / norm, tz / norm
                else
                    nx, ny, nz
            | _ -> nx, ny, nz

        let relativeX = float ball.Position.Vx - scratch.VelocityX[index]
        let relativeY = float ball.Position.Vy - scratch.VelocityY[index]
        let relativeZ = float ball.Position.Vz - scratch.VelocityZ[index]
        let normalSpeed = relativeX * nx + relativeY * ny + relativeZ * nz
        let inversePlayer = effectiveInverseMass ctx.Ctx world scratch index
        let inverseBall = 1.0 / float ctx.Ctx.Config.Contact.BallMass
        let inverseSum = inversePlayer + inverseBall
        let contactCfg = ctx.Ctx.Config.Contact

        // A set receiver cushions the ball on the boot, the thigh or the chest; only a ball at head height is
        // headed (AerialPlay). With the foot alone, every long pass that dropped above the ankle bounced away.
        let action = actionAt frame slot

        let isTrap =
            match action with
            | ValueSome prepared -> prepared.Kind = ContactActionKind.ContactTrap
            | ValueNone -> false

        let trapping =
            (candidate.Surface = ContactSurface.ContactFoot
             || candidate.Surface = ContactSurface.ContactLeg
             || candidate.Surface = ContactSurface.ContactTorso)
            && isTrap
        // First touch is ball control: the feel of the boot (dribbling) and the weight given to the ball (passing).
        // What a receiver lacks in it shows more while he is off balance.
        let missingTouch =
            let touch = (float profile.Dribbling + float profile.Passing) / 200.0
            let missing = 1.0 - MatchMath.clamp01 touch

            if StrikeTechnique.offBalance frame slot then
                min 1.0 (missing * contactCfg.OffBalanceTrapMiss)
            else
                missing

        let material =
            match candidate.Surface with
            | ContactSurface.ContactFoot -> contactCfg.BallFoot
            | ContactSurface.ContactLeg -> contactCfg.BallLeg
            | ContactSurface.ContactHead -> contactCfg.BallHead
            | _ -> contactCfg.BallTorso

        // How much of what a perfect first touch would do this one does: the share of the ideal give and of the
        // ball's sliding the receiver matches.
        let quality = MatchMath.clamp01 (1.0 - contactCfg.TrapMiss * missingTouch)

        // An opponent's shot or cross too fast to cushion is blocked: whatever meets it, it comes off a braced limb.
        // A cross met by a leg thrown across the crosser is no reception either; cushioned, every blocked cross was
        // kept by the defence and hardly any went behind for a corner. A keeper's body block is KeeperSave's to decide.
        let opponentStrike =
            match ball.Trajectory, ball.Impulse with
            | Some(TrajectoryIntent.Struck(shooter, _, _, _)), _ -> ValueSome shooter
            | _, Some impulse when impulse.StrikeKind = StrikeKind.Cross && not trapping -> ValueSome impulse.ActorId
            | _ -> ValueNone

        let blockedShot =
            match opponentStrike with
            | ValueSome striker when
                not profile.IsGK
                && not (ValueOption.contains side (MatchWorld.sideOfPlayer ctx.Ctx striker))
                ->
                let v = ball.Position

                sqrt (float v.Vx * float v.Vx + float v.Vy * float v.Vy + float v.Vz * float v.Vz) > float
                    contactCfg.ShotCushionSpeed
            | _ -> false

        let restitution =
            if candidate.Placement = Placement.Gloves then
                ctx.Ctx.Config.Keeper.ParryRestitution
            elif blockedShot then
                contactCfg.ShotBlockRestitution
            else
                material.Restitution

        // A trap draws the surface back along the ball's path. Giving e/(1+e) of the closing speed leaves the ball
        // at rest on the surface; the receiver gives his share of that, no faster than the surface can move.
        let give =
            if trapping && not blockedShot && normalSpeed < 0.0 then
                min (float material.MaxGive) (quality * restitution * -normalSpeed / (1.0 + restitution))
            else
                0.0

        let closing = normalSpeed + give

        let normalImpulse =
            if closing < -float contactCfg.VelocitySlop then
                -(1.0 + restitution) * closing / inverseSum
            else
                0.0

        let tangentX0 = relativeX - normalSpeed * nx
        let tangentY0 = relativeY - normalSpeed * ny
        let tangentZ0 = relativeZ - normalSpeed * nz

        let tangentLength =
            sqrt (tangentX0 * tangentX0 + tangentY0 * tangentY0 + tangentZ0 * tangentZ0)

        let coulomb = min (material.Friction * normalImpulse) (tangentLength / inverseSum)
        // A trap moves the surface with the ball across it too, matching the share of its sliding his touch allows;
        // a passive touch only grips it up to Coulomb friction.
        let tangentImpulse =
            if trapping then
                max coulomb (quality * tangentLength / inverseSum)
            else
                coulomb

        let tangentX, tangentY, tangentZ =
            if tangentLength > 1e-9 then
                -tangentX0 / tangentLength * tangentImpulse,
                -tangentY0 / tangentLength * tangentImpulse,
                -tangentZ0 / tangentLength * tangentImpulse
            else
                0.0, 0.0, 0.0

        let impulseX, impulseY, impulseZ =
            normalImpulse * nx + tangentX, normalImpulse * ny + tangentY, normalImpulse * nz + tangentZ

        scratch.VelocityX[index] <- scratch.VelocityX[index] - impulseX * inversePlayer
        scratch.VelocityY[index] <- scratch.VelocityY[index] - impulseY * inversePlayer
        // The pitch supports a standing body: the ground takes the vertical share of a ball impact,
        // otherwise a rising ball would lift the player into a flight that no jump started.
        let standing = scratch.StartZ[index] <= 0.0 && scratch.VelocityZ[index] <= 0.0

        if not standing then
            scratch.VelocityZ[index] <- scratch.VelocityZ[index] - impulseZ * inversePlayer

        let penetration = max 0.0 (surfaceRadius + float ball.Radius - distance)
        // An initially overlapping ball already leaving the boot clears naturally; pushing it again invents travel.
        let correction =
            if normalSpeed > float contactCfg.VelocitySlop then
                0.0
            else
                min (float contactCfg.MaximumPositionCorrection) (penetration * contactCfg.PositionCorrectionPercent)

        // The ball under one man's control that brushes another who is not challenging for it takes a new path but keeps
        // its owner: he still has it while he can run onto it. When any slow touch of a boot changed hands, two men a
        // step apart traded the ball hundreds of times a match without either going for it.
        let brushed =
            candidate.Placement = Placement.OnBody
            && ball.PendingStrike.IsNone
            && (actionAt frame slot).IsNone
            && (match ball.Control with
                | BallControl.Controlled(_, holder)
                | BallControl.Receiving(_, holder, _) -> holder <> profile.Id
                | _ -> false)

        let correctedBall =
            { ball with
                Position =
                    { ball.Position with
                        X = ball.Position.X + nx * correction * 1.0<meter>
                        Y = ball.Position.Y + ny * correction * 1.0<meter>
                        Z = max 0.0<meter> (ball.Position.Z + nz * correction * 1.0<meter>)
                        Vx = (float ball.Position.Vx + impulseX * inverseBall) * 1.0<meterPerSecond>
                        Vy = (float ball.Position.Vy + impulseY * inverseBall) * 1.0<meterPerSecond>
                        Vz = (float ball.Position.Vz + impulseZ * inverseBall) * 1.0<meterPerSecond> }
                Trajectory = ball.Trajectory
                FootMotion = if ball.PendingStrike.IsSome then None else ball.FootMotion
                PendingStrike = None
                StationarySince = None
                GKHoldSince = None
                Control = if brushed then ball.Control else BallControl.Free
                LastTouch = Some profile.Id
                LastStrike = MatchWorld.touchStrike ball profile.Id }

        let oldState = frame.ContactState[slot]
        updateBodyResponse ctx.Ctx world scratch index false (-impulseX) (-impulseY)
        let currentState = frame.ContactState[slot]
        let controlBefore = contactControl ball
        let relativeAfterX = float correctedBall.Position.Vx - scratch.VelocityX[index]
        let relativeAfterY = float correctedBall.Position.Vy - scratch.VelocityY[index]
        let relativeAfterZ = float correctedBall.Position.Vz - scratch.VelocityZ[index]

        let relativeAfterSpeed =
            sqrt (
                relativeAfterX * relativeAfterX
                + relativeAfterY * relativeAfterY
                + relativeAfterZ * relativeAfterZ
            )

        let incomingSpeed =
            sqrt (relativeX * relativeX + relativeY * relativeY + relativeZ * relativeZ)

        let controlledContact =
            not brushed
            && (candidate.Surface = ContactSurface.ContactFoot || trapping)
            && currentState.Support <> BodySupport.NoBodySupport
            && currentState.Status <> BodyContactStatus.BodyFalling
            && relativeAfterSpeed <= float contactCfg.BallControlSpeed
            && not blockedShot
            && (incomingSpeed <= float contactCfg.BallControlSpeed || isTrap)
            && world.State.Flow = MatchFlow.Live
        // A set keeper holds what he can; at full stretch only softer shots stick, the rest are parried.
        let caught =
            (candidate.Placement = Placement.Gloves)
            && world.State.Flow = MatchFlow.Live
            && (let stretch =
                    match (MatchWorld.team world side).Dive with
                    | ValueSome dive -> dive.Stretch
                    | ValueNone -> 0.0

                incomingSpeed
                <= float ctx.Ctx.Config.Keeper.CatchSpeed
                   * (0.55 + 0.45 * float profile.Positioning / 100.0)
                   * (1.0 - 0.5 * stretch))

        let controlAfter =
            if controlledContact || caught then
                { Kind = ContactControlKind.ReceivingBall
                  Side = ValueSome side
                  Player = ValueSome profile.Id }
            else
                { Kind = ContactControlKind.UncontrolledBall
                  Side = ValueNone
                  Player = ValueNone }

        let correctedBall =
            if caught then
                { correctedBall with
                    Position =
                        { correctedBall.Position with
                            Vx = scratch.VelocityX[index] * 1.0<meterPerSecond>
                            Vy = scratch.VelocityY[index] * 1.0<meterPerSecond>
                            Vz = 0.0<meterPerSecond> }
                    Control = BallControl.Controlled(side, profile.Id)
                    GKHoldSince = Some world.State.Tick }
            elif controlledContact then
                // Near his own goal the touch kills the ball's run toward it: a defender running back plants and turns
                // with the ball instead of taking it on at his pace into his own net.
                let ownGoal = float (MatchMath.ownGoalX side)
                let bx = float correctedBall.Position.X
                let by = float correctedBall.Position.Y
                let gx = ownGoal - bx
                let gy = -by
                let goalDistance = sqrt (gx * gx + gy * gy)
                let vx = float correctedBall.Position.Vx
                let vy = float correctedBall.Position.Vy

                let toward =
                    if goalDistance > 1e-6 then
                        (vx * gx + vy * gy) / goalDistance
                    else
                        0.0

                let position =
                    if goalDistance < float contactCfg.OwnGoalTrapRange && toward > 0.0 then
                        { correctedBall.Position with
                            Vx = (vx - toward * gx / goalDistance) * 1.0<meterPerSecond>
                            Vy = (vy - toward * gy / goalDistance) * 1.0<meterPerSecond> }
                    else
                        correctedBall.Position


                // A controlled touch cushions the ball over a long contact; the foot's friction leaves it rolling
                // with its new velocity. Spin the trap left behind would otherwise survive into the next strike, whose
                // impulse cannot remove a component along its own direction, and curve the pass along the grass.
                let radius = float correctedBall.Radius

                let spin =
                    if correctedBall.Position.Z <= correctedBall.Radius then
                        { X = -float position.Vy / radius * 1.0<radianPerSecond>
                          Y = float position.Vx / radius * 1.0<radianPerSecond>
                          Z = 0.0<radianPerSecond> }
                    else
                        correctedBall.Spin

                { correctedBall with
                    Position = position
                    Spin = spin
                    Control = BallControl.Receiving(side, profile.Id, world.State.Tick) }
            else
                correctedBall

        let recordId = ContactId world.NextContactId
        world.NextContactId <- world.NextContactId + 1UL

        let actionId =
            match action with
            | ValueSome a -> ValueSome a.Id
            | ValueNone -> ValueNone

        let actionKind =
            match action with
            | ValueSome a -> ValueSome a.Kind
            | ValueNone -> ValueNone

        let record =
            { Id = recordId
              Actor = profile.Id
              ActorGeneration = frame.ContactGeneration[slot]
              Other = ValueNone
              OtherGeneration = ValueNone
              Action = actionId
              ActionKind = actionKind
              Tick = world.State.Tick
              Fraction = fraction
              PointX = (float ball.Position.X - nx * float ball.Radius) * 1.0<meter>
              PointY = (float ball.Position.Y - ny * float ball.Radius) * 1.0<meter>
              PointZ = (ballCenterZ - nz * float ball.Radius) * 1.0<meter>
              NormalX = nx
              NormalY = ny
              NormalZ = nz
              SurfaceA = candidate.Surface
              SurfaceB = ContactSurface.ContactBall
              RelativeVelocityX = relativeX * 1.0<meterPerSecond>
              RelativeVelocityY = relativeY * 1.0<meterPerSecond>
              RelativeVelocityZ = relativeZ * 1.0<meterPerSecond>
              NormalImpulse = normalImpulse
              TangentialImpulse = tangentImpulse
              SupportBefore = oldState.Support
              SupportAfter = currentState.Support
              BallTouched = true
              BallTouchOrder = ValueSome contactOrder
              ControlBefore = controlBefore
              ControlAfter = controlAfter }

        let lostControlledBall =
            match ball.Control, controlledContact || brushed with
            | (BallControl.Controlled _ | BallControl.Receiving _), false -> true
            | _ -> false

        correctedBall, record, lostControlledBall

    let private bothSides = [| ClubSide.Home; ClubSide.Away |]

    /// An action outlives its purpose when the ball changes hands: a shield needs its own actor on the ball, a
    /// challenge needs its target on it.
    let private remainsRelevant hasOwner (owner: PlayerId) (action: ContactAction) =
        match action.Kind, action.Target with
        | ContactActionKind.ContactShield, _ -> hasOwner && owner = action.Actor
        | ContactActionKind.ContactStandingTackle, ValueSome target
        | ContactActionKind.ContactSlidingTackle, ValueSome target
        | ContactActionKind.ContactShoulderChallenge, ValueSome target -> hasOwner && owner = target
        | _ -> true

    /// Whether the ball is still on its way to this player's boot: closing on him and passing within his reach.
    let private ballComing (ctx: SystemContext) (world: World) (frame: TeamFrame) slot =
        let ball = world.State.Ball
        let dx = float ball.Position.X - float frame.PosX[slot]
        let dy = float ball.Position.Y - float frame.PosY[slot]
        let vx = float ball.Position.Vx - float frame.VelX[slot]
        let vy = float ball.Position.Vy - float frame.VelY[slot]
        let speedSquared = vx * vx + vy * vy

        let reach =
            float ctx.Ctx.Config.ContactAction.FootReach + float ctx.Ctx.Config.Ball.Radius

        if speedSquared <= 1e-9 then
            dx * dx + dy * dy <= reach * reach
        else
            let approach = -(dx * vx + dy * vy) / speedSquared
            let cx, cy = dx + vx * max 0.0 approach, dy + vy * max 0.0 approach
            approach > 0.0 && cx * cx + cy * cy <= reach * reach

    let private advanceActionCommitments (ctx: SystemContext) (world: World) (buffer: EventBuffer) (rng: Rng) : Rng =
        let mutable currentRng = rng
        let tick = world.State.Tick
        let cfg = ctx.Ctx.Config.ContactAction

        let hasOwner, owner =
            match world.State.Ball.Control with
            | BallControl.Controlled(_, player)
            | BallControl.Receiving(_, player, _) -> true, player
            | _ -> false, PlayerId -1

        for sideIndex = 0 to 1 do
            let side = bothSides[sideIndex]
            let frame = (MatchWorld.team world side).Frame

            let contactActions = frame.ContactActions

            for slot in MatchWorld.activeSlots frame do
                // Check the 1-byte ValueOption tag in place before copying the 96-byte ContactAction struct.
                if contactActions[slot].IsSome then
                    let action = contactActions[slot].Value

                    if not (remainsRelevant hasOwner owner action) then
                        if
                            action.Phase <> ContactActionPhase.ContactActionCompleted
                            && action.Phase <> ContactActionPhase.ContactActionCancelled
                        then
                            ContactActionPlanner.publish world action MotionEvidencePhase.Cancelled ValueNone

                        contactActions[slot] <- ValueNone
                    elif action.Generation <> frame.ContactGeneration[slot] || tick >= action.EndsAt then
                        if
                            action.Phase <> ContactActionPhase.ContactActionCompleted
                            && action.Phase <> ContactActionPhase.ContactActionCancelled
                        then
                            ContactActionPlanner.publish world action MotionEvidencePhase.Cancelled ValueNone

                        contactActions[slot] <- ValueNone
                    elif
                        action.Phase = ContactActionPhase.ContactActionPreparing
                        && tick >= action.CommitAt
                    then
                        let profile = MatchWorld.profileOf ctx.Ctx side slot
                        // Each action is placed by the skill it is: a tackle by the defender's tackling, a first touch
                        // by the feel and weight of the boot, a shield by close control. One shared dribbling term made a
                        // good tackler with heavy feet miss the ball, and left Tackling with no effect on any match.
                        let skill =
                            match action.Kind with
                            | ContactActionKind.ContactStandingTackle
                            | ContactActionKind.ContactSlidingTackle
                            | ContactActionKind.ContactShoulderChallenge -> float profile.Tackling
                            | ContactActionKind.ContactContain -> float profile.Marking
                            | ContactActionKind.ContactTrap -> (float profile.Dribbling + float profile.Passing) / 2.0
                            | _ -> float profile.Dribbling

                        let technique = MatchMath.clamp01 ((skill + float profile.Composure) / 200.0)
                        // Fatigue degrades placement, rather than making every ordinary pass physically untrappable.
                        let scale =
                            float cfg.ExecutionErrorScale * (1.0 - technique * float frame.Condition[slot])

                        let struct (errorX, nextRng) = Rng.uniform (-scale) scale currentRng
                        currentRng <- nextRng
                        let struct (errorY, nextRng) = Rng.uniform (-scale) scale currentRng
                        currentRng <- nextRng
                        let struct (errorZ, nextRng) = Rng.uniform (-scale) scale currentRng
                        currentRng <- nextRng
                        let magnitude = sqrt (errorX * errorX + errorY * errorY + errorZ * errorZ)
                        let limit = float cfg.MaximumExecutionError

                        let factor =
                            if magnitude > limit && magnitude > 0.0 then
                                limit / magnitude
                            else
                                1.0

                        // A challenger watches the ball through his wind-up and commits the leg to where it is going
                        // then. Aimed at the point read when he first decided, the boot found a dribbled ball's last
                        // touch gone and the carrier's shin where it had been.
                        let challenge =
                            action.Kind = ContactActionKind.ContactStandingTackle
                            || action.Kind = ContactActionKind.ContactSlidingTackle

                        let predictedX, predictedY =
                            if challenge then
                                let ball = world.State.Ball.Position
                                let lead = float cfg.CommittedDuration / float ctx.Clock.SubTicksPerSecond * 0.5

                                (float ball.X + float ball.Vx * lead) * 1.0<meter>,
                                (float ball.Y + float ball.Vy * lead) * 1.0<meter>
                            else
                                action.PredictedX, action.PredictedY

                        contactActions[slot] <-
                            ValueSome
                                { action with
                                    Phase = ContactActionPhase.ContactActionCommitted
                                    PredictedX = predictedX
                                    PredictedY = predictedY
                                    ErrorX = float32 (errorX * factor)
                                    ErrorY = float32 (errorY * factor)
                                    ErrorZ = float32 (errorZ * factor) }

                        // A slide is the price of the extra reach: the tackler is on the ground until the action ends, and
                        // cannot recover the ball or a beaten duel during it.
                        if action.Kind = ContactActionKind.ContactSlidingTackle then
                            let state = frame.ContactState[slot]

                            frame.ContactState[slot] <-
                                { state with
                                    Status = BodyContactStatus.BodyFalling
                                    EnteredAt = tick
                                    ExitsAt = action.EndsAt
                                    Support = BodySupport.NoBodySupport }
                    elif
                        action.Phase = ContactActionPhase.ContactActionCommitted
                        && tick >= action.CommitAt + cfg.CommittedDuration
                        && not (
                            action.Kind = ContactActionKind.ContactTrap
                            && tick < action.CommitAt + cfg.TrapHoldLimit
                            && ballComing ctx world frame slot
                        )
                    then
                        // A challenge whose leg came back without the ball while its man still has it is a duel the
                        // carrier won: the boot found nothing, so it never reached the ball-contact path.
                        match action.Kind, action.Target, world.State.Ball.Control with
                        | (ContactActionKind.ContactStandingTackle | ContactActionKind.ContactSlidingTackle),
                          ValueSome target,
                          (BallControl.Controlled(_, holder) | BallControl.Receiving(_, holder, _)) when holder = target ->
                            buffer.Events.Add
                                { Tick = tick
                                  Data =
                                    EventData.Dribble(
                                        target,
                                        true,
                                        world.State.Ball.Position.X,
                                        world.State.Ball.Position.Y
                                    ) }
                        | _ -> ()

                        // Recovery runs from the moment the move ends: a receiver who held his stance for a slow ball
                        // is free again as soon as he stops waiting for it. A slider keeps the end he was given, the
                        // moment he is back on his feet.
                        contactActions[slot] <-
                            ValueSome
                                { action with
                                    Phase = ContactActionPhase.ContactActionRecovering
                                    EndsAt =
                                        if action.Kind = ContactActionKind.ContactSlidingTackle then
                                            action.EndsAt
                                        else
                                            tick + cfg.RecoveryDuration }
                    elif
                        action.Phase = ContactActionPhase.ContactActionCommitted
                        && action.Kind = ContactActionKind.ContactTrap
                    then
                        // The stance is held for as long as the ball keeps coming, so the boot follows it. Left where the
                        // ball was first read, the foot stayed behind while the man ran on and the pass rolled past him.
                        let ball = world.State.Ball.Position
                        let dt = SimulationClock.dt ctx.Clock

                        contactActions[slot] <-
                            ValueSome
                                { action with
                                    PredictedX = ball.X + ball.Vx * dt
                                    PredictedY = ball.Y + ball.Vy * dt }

        currentRng

    let private ensureConfigCache (ctx: SystemContext) (scratch: ContactScratch) (dt: float) =
        let cfg = ctx.Ctx.Config
        let envGrip = MatchEnvironment.grip ctx.Ctx.Environment

        let cfgMatch =
            match scratch.CachedConfig with
            | ValueSome cached -> obj.ReferenceEquals(cached, cfg)
            | ValueNone -> false

        if not cfgMatch || scratch.CachedDt <> dt || scratch.CachedEnvGrip <> envGrip then
            let segments = max 1 cfg.Contact.CurvedPathSegments
            let segmentDuration = dt / float segments
            scratch.CachedConfig <- ValueSome(cfg :> obj)
            scratch.CachedDt <- dt
            scratch.CachedEnvGrip <- envGrip
            scratch.SegmentSpinDecay <- cfg.Ball.SpinDecay ** segmentDuration
            scratch.WrongFootCos <- cos cfg.Agency.WrongFootAngle
            scratch.TurfGrip <- Locomotion.grip cfg.Movement envGrip
            scratch.FootContactRadius <- footContactRadius cfg.Contact
            scratch.LegReach <- legReachOf cfg.Contact cfg.ContactAction

            if not cfgMatch then
                let bodyPlayer = scratch.BodyPlayer
                let cachedFacing = scratch.CachedFacing
                let cachedGaitFacing = scratch.CachedGaitFacing

                for i = 0 to bodyPlayer.Length - 1 do
                    bodyPlayer[i] <- System.Int32.MinValue
                    cachedFacing[i] <- System.Single.NaN
                    cachedGaitFacing[i] <- System.Single.NaN

    // Cold slow-paths kept NoInlining so initializeBodies' hot per-slot loop stays small and register-resident.
    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private populateBodyMorphology
        (ctx: MatchContext)
        (scratch: ContactScratch)
        (side: ClubSide)
        (slot: int)
        (count: int)
        (actorValue: int)
        =
        let contactCfg = ctx.Config.Contact
        let movementCfg = ctx.Config.Movement
        let gaitCfg = ctx.Config.Gait
        let profile = MatchWorld.profileOf ctx side slot
        let morphology = profile.Morphology

        let validMorphology =
            System.Double.IsFinite(float morphology.Height)
            && System.Double.IsFinite(float morphology.Mass)
            && System.Double.IsFinite(float morphology.ShoulderWidth)
            && morphology.Height >= 1.0f
            && morphology.ShoulderWidth > 0.0f

        let h =
            if validMorphology then
                float morphology.Height
            else
                float movementCfg.StandingHeight

        let r =
            if validMorphology then
                max 0.05 (float morphology.ShoulderWidth * contactCfg.BodyRadiusScale)
            else
                float contactCfg.BodyRadiusFallback

        let fl = float morphology.FootLength
        let bbr = r + scratch.LegReach + fl
        scratch.Height[count] <- h
        scratch.Radius[count] <- r
        scratch.Tau[count] <- Locomotion.tau movementCfg profile
        scratch.FootLength[count] <- fl
        scratch.Morphology[count] <- morphology
        let leg = float (morphology.ThighLength + morphology.ShinLength)
        scratch.GaitLegScale[count] <- sqrt (float gaitCfg.ReferenceLegLength / leg)
        scratch.BaseBodyReach[count] <- bbr
        scratch.BaseReach[count] <- restingReach contactCfg scratch count

        scratch.ShoulderWidth[count] <-
            if morphology.ShoulderWidth > 0.0f then
                float morphology.ShoulderWidth
            else
                r * 2.0

        scratch.BodyPlayer[count] <- actorValue

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private updateOffBalanceSlot
        (ctx: MatchContext)
        (side: ClubSide)
        (slot: int)
        (contactStates: BodyContactState[])
        (state: BodyContactState)
        (support: BodySupport)
        (tick: int<subtick>)
        (stabilityDecay: float)
        (vLen: float)
        : BodyContactState =
        let contactCfg = ctx.Config.Contact
        // A body going down spends the push in the fall: on the ground there is no base left to step for.
        let perturbationDecay =
            if state.Status = BodyContactStatus.BodyFalling then
                0.0
            else
                stabilityDecay

        let pbx = float state.PerturbationX * perturbationDecay
        let pby = float state.PerturbationY * perturbationDecay

        let struct (offset, _, reach) =
            Balance.ofBody contactCfg (MatchWorld.profileOf ctx side slot) vLen (sqrt (pbx * pbx + pby * pby))

        let stability =
            if offset < 0.002 then
                1.0
            else
                Balance.stability offset reach

        let recoveredStatus =
            match state.Status with
            | BodyContactStatus.BodyFalling when
                tick >= state.ExitsAt && stability >= contactCfg.RecoverStabilityThreshold
                ->
                BodyContactStatus.BodyRecovering
            | BodyContactStatus.BodyStaggering when stability >= contactCfg.RecoverStabilityThreshold ->
                BodyContactStatus.BodyRecovering
            | BodyContactStatus.BodyRecovering when
                tick > state.EnteredAt && stability >= contactCfg.RecoverStabilityThreshold
                ->
                BodyContactStatus.BodyStable
            | _ -> state.Status

        let next =
            { state with
                Stability = float32 stability
                PerturbationX = if stability >= 1.0 then 0.0f else float32 pbx
                PerturbationY = if stability >= 1.0 then 0.0f else float32 pby
                Status = recoveredStatus
                EnteredAt =
                    if recoveredStatus <> state.Status then
                        tick
                    else
                        state.EnteredAt
                Support = support }

        contactStates[slot] <- next
        next

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private applyFallingAcceleration
        (contactCfg: ContactConfig)
        (state: BodyContactState)
        (tick: int<subtick>)
        (perSecond: int)
        (dtBound: float)
        (vx: float)
        (vy: float)
        (vLen: float)
        (accXArr: float[])
        (accYArr: float[])
        (count: int)
        : float =
        let groundedAt =
            float state.EnteredAt + float contactCfg.FallToGroundSeconds * float perSecond

        let remaining = max dtBound ((groundedAt - float tick) / float perSecond)
        let acceleration = min (vLen / remaining) (vLen / dtBound)
        let factor = if vLen > 1e-9 then acceleration / vLen else 0.0
        accXArr[count] <- -vx * factor
        accYArr[count] <- -vy * factor
        if vLen > 1e-9 then acceleration else 0.0

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private applyJumpRequest
        (movementCfg: MovementConfig)
        (world: World)
        (buffer: EventBuffer)
        (frame: TeamFrame)
        (velZArr: float[])
        (slot: int)
        (count: int)
        (actorId: PlayerId)
        (px32: float32)
        (py32: float32)
        =
        let tick = world.State.Tick

        let fatigue =
            Locomotion.freshness movementCfg frame.Condition[slot] frame.Reserve[slot]

        let vz32 = float32 (float movementCfg.JumpSpeed * fatigue)
        frame.VelZ[slot] <- vz32
        velZArr[count] <- float vz32
        let seq = frame.JumpSequence[slot] + 1UL
        frame.JumpSequence[slot] <- seq

        world.Motion.Append
            { Sequence = 0UL
              TaskId = seq
              Actor = actorId
              Generation = frame.ContactGeneration[slot]
              Family = MotionFamily.Jump
              Effector = MotionEffector.Body
              Surface = TouchSurface.Unspecified
              Phase = MotionEvidencePhase.Confirmed
              OccurredAt = tick
              AvailableAt = tick + 1<subtick>
              StartedAt = tick
              CommitAt = tick
              EndsAt = tick + 80<subtick>
              PredictedPoint = Vector3(px32, py32, 0.0f)
              ConfirmedPoint = ValueSome(Vector3(px32, py32, 0.0f))
              BallCenter =
                Vector3(
                    float32 world.State.Ball.Position.X,
                    float32 world.State.Ball.Position.Y,
                    float32 world.State.Ball.Position.Z
                )
              IncomingVelocity = ValueNone
              OutgoingVelocity = ValueNone }
        |> ignore

        buffer.Events.Add
            { Tick = tick
              Data = EventData.PlayerBodyFlight(actorId, seq, true) }

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private fixupFallingBodies
        (world: World)
        (contactCfg: ContactConfig)
        (scratch: ContactScratch)
        (fallingMask: uint64)
        (tick: int<subtick>)
        (perSecond: int)
        (dt: float)
        (dtBound: float)
        (ballX: float)
        (ballY: float)
        (ballZ: float)
        (ballBaseBound: float)
        (ballCandMask: uint64)
        : uint64 =
        let mutable mask = ballCandMask
        let mutable pending = fallingMask

        while pending <> 0UL do
            let idx = System.Numerics.BitOperations.TrailingZeroCount pending
            pending <- pending &&& (pending - 1UL)
            let frame = (MatchWorld.team world scratch.Sides[idx]).Frame
            let slot = scratch.Slots[idx]
            let state = frame.ContactState[slot]
            let vx = scratch.VelocityX[idx]
            let vy = scratch.VelocityY[idx]

            let vLen =
                if vx = 0.0 && vy = 0.0 then
                    0.0
                else
                    sqrt (vx * vx + vy * vy)

            let aLen =
                applyFallingAcceleration
                    contactCfg
                    state
                    tick
                    perSecond
                    dtBound
                    vx
                    vy
                    vLen
                    scratch.AccelerationX
                    scratch.AccelerationY
                    idx

            let bodyTravel = vLen * dt + 0.5 * aLen * dt * dt
            scratch.Travel[idx] <- bodyTravel
            scratch.ReachCache32[idx] <- float32 (scratch.BodyReach[idx] + bodyTravel)

            let dx = ballX - scratch.StartX[idx]
            let dy = ballY - scratch.StartY[idx]
            let dz = ballZ - scratch.StartZ[idx]

            let bound =
                scratch.Reach[idx]
                + ballBaseBound
                + bodyTravel
                + abs scratch.VelocityZ[idx] * dt

            let bit = 1UL <<< idx

            if dx * dx + dy * dy + dz * dz <= bound * bound then
                mask <- mask ||| bit
            else
                mask <- mask &&& (~~~bit)

        mask

    let private initializeBodies (ctx: SystemContext) (world: World) (buffer: EventBuffer) : unit =
        let scratch = world.Contact
        let contactCfg = ctx.Ctx.Config.Contact
        let movementCfg = ctx.Ctx.Config.Movement
        let dt = float (SimulationClock.dt ctx.Clock)
        ensureConfigCache ctx scratch dt
        let mutable count = 0
        let dtBound = max dt 1e-9
        let legReach = scratch.LegReach
        let ball = world.State.Ball
        let ballTravel = ballTravelBound ctx.Ctx ball dt
        let ballRadius = float ball.Radius
        let ballX = float ball.Position.X
        let ballY = float ball.Position.Y
        let ballZ = float (ball.Position.Z + ball.Radius)
        let halfGravityDtSq = 0.5 * float ctx.Ctx.Config.Ball.Gravity * dt * dt
        let ballBaseBound = ballRadius + ballTravel + halfGravityDtSq + 0.05
        let tick = world.State.Tick
        let perSecond = ctx.Clock.SubTicksPerSecond
        let stabilityDecay = max 0.0 (1.0 - contactCfg.StabilityRecoveryPerSecond * dt)

        let agency = ctx.Ctx.Config.Agency
        let wrongFootCos = scratch.WrongFootCos
        let wrongFootSpeedSq = float agency.WrongFootSpeed * float agency.WrongFootSpeed
        let turfGrip = scratch.TurfGrip
        let capacity = scratch.Sides.Length
        let mutable fallingMask = 0UL

        for sideIndex = 0 to 1 do
            let side = bothSides[sideIndex]
            let team = MatchWorld.team world side
            let frame = team.Frame
            let rosterIds = team.RosterIds
            let activeSlots = MatchWorld.activeSlots frame

            for slotIdx = 0 to activeSlots.Length - 1 do
                let slot = activeSlots[slotIdx]

                if count < capacity then
                    let actorId = rosterIds[slot]
                    let actorValue = playerValue actorId

                    if scratch.BodyPlayer[count] <> actorValue then
                        populateBodyMorphology ctx.Ctx scratch side slot count actorValue

                    scratch.Sides[count] <- side
                    scratch.Slots[count] <- slot
                    let px32 = frame.PosX[slot]
                    let py32 = frame.PosY[slot]
                    let pz32 = frame.PosZ[slot]
                    let vx32 = frame.VelX[slot]
                    let vy32 = frame.VelY[slot]
                    let vz32 = frame.VelZ[slot]
                    let px = float px32
                    let py = float py32
                    let pz = float pz32
                    let vx = float vx32
                    let vy = float vy32
                    let vz = float vz32
                    scratch.StartX[count] <- px
                    scratch.StartY[count] <- py
                    scratch.StartX32[count] <- px32
                    scratch.StartY32[count] <- py32
                    scratch.StartZ[count] <- pz
                    scratch.VelocityX[count] <- vx
                    scratch.VelocityY[count] <- vy
                    scratch.VelocityZ[count] <- vz
                    let grounded = pz32 = 0.0f && vz32 = 0.0f
                    scratch.AirborneAtStart[count] <- pz > 0.0 || vz > 0.0

                    // Inspect ContactState in place via array element address to avoid copying 40 bytes per player-tick.
                    let contactStates = frame.ContactState
                    let mutable status = contactStates[slot].Status

                    let support =
                        if grounded then
                            BodySupport.DoubleFootSupport
                        else
                            BodySupport.NoBodySupport

                    if
                        not (
                            status = BodyContactStatus.BodyStable
                            && contactStates[slot].Stability >= 1.0f
                            && contactStates[slot].PerturbationX = 0.0f
                            && contactStates[slot].PerturbationY = 0.0f
                            && contactStates[slot].Support = support
                        )
                    then
                        let vLen =
                            if vx = 0.0 && vy = 0.0 then
                                0.0
                            else
                                sqrt (vx * vx + vy * vy)

                        let next =
                            updateOffBalanceSlot
                                ctx.Ctx
                                side
                                slot
                                contactStates
                                contactStates[slot]
                                support
                                tick
                                stabilityDecay
                                vLen

                        status <- next.Status

                    if status = BodyContactStatus.BodyFalling then
                        fallingMask <- fallingMask ||| (1UL <<< count)
                        scratch.TargetX[count] <- 0.0
                        scratch.TargetY[count] <- 0.0
                        scratch.EffTau[count] <- 1.0
                        scratch.EffGrip[count] <- 1.0
                        scratch.CommitScale[count] <- 1.0
                    else
                        let scale =
                            if status = BodyContactStatus.BodyStaggering then
                                contactCfg.StaggerAccelerationScale
                            else
                                1.0

                        let tvx = frame.TargetVelX[slot]
                        let tvy = frame.TargetVelY[slot]

                        let struct (targetX, targetY) =
                            if tvx = 0.0f && tvy = 0.0f then
                                struct (0.0, 0.0)
                            else
                                let bf = frame.BodyFacing[slot]

                                if
                                    bf = scratch.CachedGaitFacing[count]
                                    && tvx = scratch.CachedTargetVx[count]
                                    && tvy = scratch.CachedTargetVy[count]
                                then
                                    struct (scratch.CachedGaitX[count], scratch.CachedGaitY[count])
                                else
                                    computeGaitLimited movementCfg scratch count tvx tvy bf

                        let speedSq = vx * vx + vy * vy
                        let wantedSq = targetX * targetX + targetY * targetY

                        if
                            speedSq >= wrongFootSpeedSq
                            && wantedSq > 0.25
                            && tick >= frame.MotorCommitUntil[slot]
                        then
                            let dot = vx * targetX + vy * targetY

                            if wrongFootCos >= 0.0 || dot < 0.0 then
                                checkWrongFootTrigger
                                    agency
                                    movementCfg
                                    wrongFootCos
                                    frame
                                    slot
                                    tick
                                    perSecond
                                    speedSq
                                    wantedSq
                                    dot

                        scratch.TargetX[count] <- targetX
                        scratch.TargetY[count] <- targetY

                        scratch.EffTau[count] <-
                            scratch.Tau[count]
                            / max
                                0.05
                                (scale
                                 * Locomotion.freshness movementCfg frame.Condition[slot] frame.Reserve[slot])

                        scratch.EffGrip[count] <- turfGrip * scale

                        scratch.CommitScale[count] <-
                            if tick < frame.MotorCommitUntil[slot] then
                                float frame.MotorCommitScale[slot]
                            else
                                1.0

                    if frame.JumpRequested[slot] then
                        frame.JumpRequested[slot] <- false

                        if grounded && world.State.Flow = MatchFlow.Live then
                            applyJumpRequest
                                movementCfg
                                world
                                buffer
                                frame
                                scratch.VelocityZ
                                slot
                                count
                                actorId
                                px32
                                py32

                    if frame.ContactActions[slot].IsNone then
                        scratch.BodyReach[count] <- scratch.BaseBodyReach[count]
                        scratch.MayBoot[count] <- false
                        scratch.Reach[count] <- scratch.BaseReach[count]
                    else
                        computeBodyReach
                            ctx.Ctx
                            world
                            scratch
                            frame.ContactActions
                            frame.ContactGeneration
                            legReach
                            count
                            slot

                    count <- count + 1
                else
                    scratch.SaturationCount <- scratch.SaturationCount + 1UL

            if sideIndex = 0 then
                scratch.HomeCount <- count

        scratch.Count <- count

        // 4-wide AVX2 double-precision steering acceleration, travel, reachCache32 and ball candidate mask.
        let mutable ballCandMask =
            SimdKernels.solveBoundedSteering64
                count
                dt
                dtBound
                (float movementCfg.StepAcceleration)
                movementCfg.BrakeTauShare
                movementCfg.BrakeStepShare
                ballX
                ballY
                ballZ
                ballBaseBound
                scratch.StartX
                scratch.StartY
                scratch.StartZ
                scratch.VelocityX
                scratch.VelocityY
                scratch.VelocityZ
                scratch.TargetX
                scratch.TargetY
                scratch.EffTau
                scratch.EffGrip
                scratch.CommitScale
                scratch.BodyReach
                scratch.Reach
                scratch.AccelerationX
                scratch.AccelerationY
                scratch.Travel
                scratch.ReachCache32

        if fallingMask <> 0UL then
            ballCandMask <-
                fixupFallingBodies
                    world
                    contactCfg
                    scratch
                    fallingMask
                    tick
                    perSecond
                    dt
                    dtBound
                    ballX
                    ballY
                    ballZ
                    ballBaseBound
                    ballCandMask

        if world.Home.Dive.IsSome && scratch.HomeCount > 0 then
            let homeMask =
                if scratch.HomeCount >= 64 then
                    UInt64.MaxValue
                else
                    (1UL <<< scratch.HomeCount) - 1UL

            ballCandMask <- ballCandMask ||| homeMask

        if world.Away.Dive.IsSome && scratch.HomeCount < count then
            let awayCount = count - scratch.HomeCount

            let awayMask =
                (if awayCount >= 64 then
                     UInt64.MaxValue
                 else
                     (1UL <<< awayCount) - 1UL)
                <<< scratch.HomeCount

            ballCandMask <- ballCandMask ||| awayMask

        scratch.BallCandidateMask <- ballCandMask

        for a = count to scratch.StartX32.Length - 1 do
            scratch.StartX32[a] <- 1e9f
            scratch.StartY32[a] <- 1e9f
            scratch.ReachCache32[a] <- 0.0f

        markPairMasksFromCache scratch

    /// A ball that runs into the boot of a man with no contact of his own in hand still leaves him with a new path.
    /// The viewer sees it as the touch it is instead of a ball that turns on its own.
    let private publishPassiveTouch (ctx: MatchContext) (world: World) side slot (record: ContactRecord) =
        let frame = (MatchWorld.team world side).Frame
        let facing = float frame.BodyFacing[slot]
        let dx = float record.PointX - float frame.PosX[slot]
        let dy = float record.PointY - float frame.PosY[slot]
        let radius = float ctx.Config.Ball.Radius

        let centre =
            System.Numerics.Vector3(
                float32 (float record.PointX + record.NormalX * radius),
                float32 (float record.PointY + record.NormalY * radius),
                float32 (float record.PointZ + record.NormalZ * radius)
            )

        let point =
            System.Numerics.Vector3(float32 record.PointX, float32 record.PointY, float32 record.PointZ)

        world.Motion.Append
            { Sequence = 0UL
              TaskId = 0x4000000000000000UL ||| world.Motion.NextSequence
              Actor = record.Actor
              Generation = record.ActorGeneration
              Family = MotionFamily.Trap
              Effector =
                if cos facing * dy - sin facing * dx >= 0.0 then
                    MotionEffector.LeftFoot
                else
                    MotionEffector.RightFoot
              Surface =
                if float world.State.Ball.Position.Z > 0.30 then
                    TouchSurface.VolleyInside
                else
                    TouchSurface.Inside
              Phase = MotionEvidencePhase.Confirmed
              OccurredAt = record.Tick
              AvailableAt = record.Tick + 1<subtick>
              StartedAt = record.Tick
              CommitAt = record.Tick
              EndsAt = record.Tick
              PredictedPoint = point
              ConfirmedPoint = ValueSome point
              BallCenter = centre
              IncomingVelocity =
                ValueSome(
                    System.Numerics.Vector3(
                        float32 world.State.Ball.Position.Vx,
                        float32 world.State.Ball.Position.Vy,
                        float32 world.State.Ball.Position.Vz
                    )
                )
              OutgoingVelocity = ValueNone }
        |> ignore

    let private publishContact (ctx: MatchContext) (world: World) (buffer: EventBuffer) (record: ContactRecord) =
        let event =
            { Tick = world.State.Tick
              Data = EventData.PhysicalContact record }

        buffer.Events.Add event

        match record.Action, MatchWorld.sideOfPlayer ctx record.Actor with
        | ValueSome actionId, ValueSome side ->
            match MatchWorld.slotOf ctx side record.Actor with
            | ValueSome slot ->
                let frame = (MatchWorld.team world side).Frame

                match frame.ContactActions[slot] with
                | ValueSome action when
                    action.Id = actionId
                    && (record.BallTouched || action.Kind <> ContactActionKind.ContactTrap)
                    ->
                    ContactActionPlanner.publish
                        world
                        action
                        MotionEvidencePhase.Confirmed
                        (ValueSome(
                            System.Numerics.Vector3(float32 record.PointX, float32 record.PointY, float32 record.PointZ)
                        ))

                    frame.ContactActions[slot] <-
                        ValueSome
                            { action with
                                Phase = ContactActionPhase.ContactActionCompleted }
                | _ -> ()
            | ValueNone -> ()

            if world.Observation.Enabled then
                world.Observation.Associate(event, ActionCause actionId)
        | ValueNone, ValueSome side when record.BallTouched && record.SurfaceA = ContactSurface.ContactFoot ->
            match MatchWorld.slotOf ctx side record.Actor with
            | ValueSome slot -> publishPassiveTouch ctx world side slot record
            | ValueNone -> ()
        | _ -> ()

    /// Times and publishes a fall or stagger a contact caused this tick; a foul fells its victim whatever the
    /// impulse, since the boot took his standing leg. A body that drops without evidence and an event is invisible.
    let private announceBody
        (ctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        (pid: PlayerId)
        (foul: FoulSeverity voption)
        : unit =
        match MatchWorld.sideOfPlayer ctx.Ctx pid with
        | ValueNone -> ()
        | ValueSome side ->
            match MatchWorld.slotOf ctx.Ctx side pid with
            | ValueNone -> ()
            | ValueSome slot ->
                let frame = (MatchWorld.team world side).Frame
                let tick = world.State.Tick
                let cfg = ctx.Ctx.Config.Contact
                let perSecond = float ctx.Clock.SubTicksPerSecond

                let ticks (seconds: float) =
                    int (round (seconds * perSecond)) * 1<subtick>

                let old = frame.ContactState[slot]

                let state =
                    if foul.IsSome && old.Status <> BodyContactStatus.BodyFalling then
                        { old with
                            Status = BodyContactStatus.BodyFalling
                            EnteredAt = tick
                            ExitsAt = tick
                            Support = BodySupport.NoBodySupport }
                    else
                        old

                let fresh = state.EnteredAt = tick && state.ExitsAt = tick

                if fresh then
                    // A tripped runner goes down along his run; one knocked over standing goes the way he was pushed.
                    let vx, vy = float frame.VelX[slot], float frame.VelY[slot]

                    let dirX, dirY =
                        if vx * vx + vy * vy > 1.0 then
                            vx, vy
                        else
                            float state.PerturbationX, float state.PerturbationY

                    let length = sqrt (dirX * dirX + dirY * dirY)

                    let ux, uy =
                        if length > 1e-6 then
                            dirX / length, dirY / length
                        else
                            let facing = float frame.BodyFacing[slot]
                            cos facing, sin facing

                    let px, py = float frame.PosX[slot], float frame.PosY[slot]
                    let ball = world.State.Ball

                    let falls = state.Status = BodyContactStatus.BodyFalling

                    // Contact resolution draws no randomness (its RNG stream is the duel's), so what follows a fall
                    // varies by a hash of who fell and when: reproducible, and not the same every fall. The salt keeps
                    // the time down and the injury independent of each other.
                    let fallHash (salt: uint64) =
                        let h =
                            (uint64 (int tick) * 0x9E3779B97F4A7C15UL)
                            ^^^ (uint64 (playerValue pid) * 0xBF58476D1CE4E5B9UL)
                            ^^^ salt

                        let h = (h ^^^ (h >>> 31)) * 0x94D049BB133111EBUL
                        float ((h ^^^ (h >>> 29)) >>> 11) / 9007199254740992.0

                    // The harm of a fall is the energy the body takes into the ground: what it carried from its run
                    // and what the challenge added. A fall at a walk rarely hurts; one at a sprint, with a shove, can.
                    let impact =
                        let pushX = float state.PerturbationX
                        let pushY = float state.PerturbationY
                        (vx * vx + vy * vy + pushX * pushX + pushY * pushY) * cfg.FallInjuryPerEnergy

                    // Only a fair challenge in open play: after a foul the restart is the free kick, and the injury
                    // pause would replace it. Keepers are left out because their replacement must be a keeper. A fall
                    // from a collision with a team-mate is no challenge: he gets up and play goes on.
                    let injured =
                        falls
                        && foul.IsNone
                        && state.LastOpponentContactAt = tick
                        && world.State.Flow = MatchFlow.Live
                        && (MatchWorld.profileOf ctx.Ctx side slot).Role <> SlotRole.Goalkeeper
                        && fallHash 0xD6E8FEB86659FD93UL < impact

                    let struct (commitAt, exitsAt) =
                        if injured then
                            // He stays down for the whole stoppage; he is carried off before he could get up.
                            let toGround = ticks (float cfg.FallToGroundSeconds)
                            let pause = float ctx.Ctx.Config.Match.InjuryPauseDuration
                            struct (tick + toGround, tick + toGround + ticks (pause + float cfg.GetUpSeconds))
                        elif falls then
                            let mixed = fallHash 0UL

                            let ground =
                                float cfg.GroundSecondsMin
                                + mixed * float (cfg.GroundSecondsMax - cfg.GroundSecondsMin)

                            let extra =
                                match foul with
                                | ValueSome FoulSeverity.RedWorthy -> float cfg.GroundExcessiveExtra
                                | ValueSome FoulSeverity.YellowWorthy -> float cfg.GroundRecklessExtra
                                | _ -> 0.0

                            let toGround = ticks (float cfg.FallToGroundSeconds)
                            struct (tick + toGround, tick + toGround + ticks (ground + extra + float cfg.GetUpSeconds))
                        else
                            struct (tick + ticks 0.15, tick + ticks (float cfg.StaggerSeconds))

                    frame.ContactState[slot] <- { state with ExitsAt = exitsAt }

                    world.Motion.Append
                        { Sequence = 0UL
                          // Its own high bit keeps body tasks apart from contact actions, which use 0x8000... ids.
                          TaskId = 0x4000000000000000UL ||| world.Motion.NextSequence
                          Actor = pid
                          Generation = frame.ContactGeneration[slot]
                          Family = if falls then MotionFamily.Fall else MotionFamily.Reaction
                          Effector = MotionEffector.Body
                          Surface = TouchSurface.Unspecified
                          Phase = MotionEvidencePhase.Confirmed
                          OccurredAt = tick
                          AvailableAt = tick + 1<subtick>
                          StartedAt = tick
                          CommitAt = commitAt
                          EndsAt = exitsAt
                          PredictedPoint = Vector3(float32 (px + ux * 1.2), float32 (py + uy * 1.2), 0.0f)
                          ConfirmedPoint = ValueNone
                          BallCenter =
                            Vector3(
                                float32 ball.Position.X,
                                float32 ball.Position.Y,
                                float32 (ball.Position.Z + ball.Radius)
                            )
                          IncomingVelocity =
                            ValueSome(Vector3(float32 (ux * max 1.0 length), float32 (uy * max 1.0 length), 0.0f))
                          OutgoingVelocity = ValueNone }
                    |> ignore

                    if falls then
                        buffer.Events.Add
                            { Tick = tick
                              Data = EventData.PlayerDown(pid, foul) }

                    if injured then
                        let severity =
                            if fallHash 0xA0761D6478BD642FUL < cfg.FallInjurySevereShare then
                                4
                            else
                                3

                        buffer.Events.Add
                            { Tick = tick
                              Data = EventData.Injury(pid, severity) }

    /// The frame and slot whose action `record` came from, while that action is still the one under way.
    let private actionOf (ctx: MatchContext) (world: World) (record: ContactRecord) : struct (TeamFrame * int) voption =
        match MatchWorld.sideOfPlayer ctx record.Actor with
        | ValueSome side ->
            match MatchWorld.slotOf ctx side record.Actor, record.Action with
            | ValueSome slot, ValueSome id ->
                let frame = (MatchWorld.team world side).Frame

                match frame.ContactActions[slot] with
                | ValueSome action when action.Id = id -> ValueSome(struct (frame, slot))
                | _ -> ValueNone
            | _ -> ValueNone
        | ValueNone -> ValueNone

    let private alreadySanctioned ctx world record =
        match actionOf ctx world record with
        | ValueSome(struct (frame, slot)) ->
            match frame.ContactActions[slot] with
            | ValueSome action -> action.Sanctioned
            | ValueNone -> false
        | ValueNone -> false

    let private sanction ctx world record =
        match actionOf ctx world record with
        | ValueSome(struct (frame, slot)) ->
            match frame.ContactActions[slot] with
            | ValueSome action -> frame.ContactActions[slot] <- ValueSome { action with Sanctioned = true }
            | ValueNone -> ()
        | ValueNone -> ()

    /// ballFirst: the challenge had already played the ball. That is a fair tackle unless the follow-through is
    /// dangerous, so only DangerousBallFirstSpeed and above makes it a foul.
    let private emitContactFoul
        (ctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        (record: ContactRecord)
        (ballFirst: bool)
        =
        let config = ctx.Ctx.Config.ContactAction

        let relativeSpeed =
            sqrt (
                float record.RelativeVelocityX * float record.RelativeVelocityX
                + float record.RelativeVelocityY * float record.RelativeVelocityY
                + float record.RelativeVelocityZ * float record.RelativeVelocityZ
            )

        let challenge =
            match record.ActionKind with
            | ValueSome ContactActionKind.ContactShoulderChallenge
            | ValueSome ContactActionKind.ContactStandingTackle
            | ValueSome ContactActionKind.ContactSlidingTackle -> true
            | _ -> false

        let onTheBall =
            match record.ActionKind with
            | ValueSome ContactActionKind.ContactShield
            | ValueSome ContactActionKind.ContactTrap -> true
            | _ -> false

        // A boot on the legs without the ball is a trip at far lower speed than a body charge (Law 12: careless means a
        // lack of consideration, not a fast impact); only a brush as two players step together is play on.
        let trip =
            record.SurfaceA = ContactSurface.ContactFoot
            && record.SurfaceB = ContactSurface.ContactLeg

        let threshold =
            if ballFirst then config.DangerousBallFirstSpeed
            elif trip then config.TripCarelessSpeed
            else config.CarelessRelativeSpeed

        let velocityOf (player: PlayerId) =
            match MatchWorld.sideOfPlayer ctx.Ctx player with
            | ValueSome side ->
                match MatchWorld.slotOf ctx.Ctx side player with
                | ValueSome slot ->
                    let frame = (MatchWorld.team world side).Frame
                    ValueSome(struct (side, float frame.VelX[slot], float frame.VelY[slot]))
                | ValueNone -> ValueNone
            | ValueNone -> ValueNone

        // Who fouls whom, and the offender's own speed: the challenger on the man he challenged, or an opponent who
        // runs into the man shielding or receiving the ball. The normal points from the actor to the other body.
        let offence =
            match record.Other with
            | ValueSome victim when
                challenge
                && (trip && not ballFirst || record.NormalImpulse > 0.0)
                && relativeSpeed >= float threshold
                ->
                // Force is what the offender brings: a carrier running onto a boot doubles the closing speed without
                // the challenge being any more violent, so severity reads the offender's own speed, capped by the
                // closing one.
                let own =
                    match velocityOf record.Actor with
                    | ValueSome(struct (_, vx, vy)) -> min relativeSpeed (sqrt (vx * vx + vy * vy))
                    | ValueNone -> relativeSpeed

                ValueSome(struct (record.Actor, victim, own))
            | ValueSome charger when onTheBall && record.NormalImpulse > 0.0 ->
                match velocityOf record.Actor, velocityOf charger with
                | ValueSome(struct (actorSide, _, _)), ValueSome(struct (chargerSide, vx, vy)) when
                    actorSide <> chargerSide
                    ->
                    let into = -(vx * record.NormalX + vy * record.NormalY)

                    // Only a charge into his back is careless (Law 12): met from the front or the side, the man on
                    // the ball sees the challenge and it is a contest for the ball. Counting every closing body sent
                    // markers into receivers in the box and gave over two penalties a match.
                    let fromBehind =
                        match MatchWorld.slotOf ctx.Ctx actorSide record.Actor with
                        | ValueSome slot ->
                            let facing = float (MatchWorld.team world actorSide).Frame.BodyFacing[slot]
                            cos facing * record.NormalX + sin facing * record.NormalY < -config.BehindCarrierCosine
                        | ValueNone -> false

                    if fromBehind && into >= float config.ChargeCarelessSpeed then
                        // His own run makes it careless, but the force is what the two bodies meet with: a man running
                        // against another's back at his pace was cautioned as if he had flown into him.
                        ValueSome(struct (charger, record.Actor, min into relativeSpeed))
                    else
                        ValueNone
                | _ -> ValueNone
            | _ -> ValueNone

        match offence with
        | ValueSome _ when alreadySanctioned ctx.Ctx world record -> ValueNone
        | ValueSome(struct (offender, victim, offenderSpeed)) ->
            sanction ctx.Ctx world record

            let severity =
                if offenderSpeed >= float config.ExcessiveRelativeSpeed then
                    FoulSeverity.RedWorthy
                elif offenderSpeed >= float config.RecklessRelativeSpeed then
                    FoulSeverity.YellowWorthy
                else
                    FoulSeverity.Tactical

            let foul =
                { Tick = world.State.Tick
                  Data = EventData.Foul(offender, victim, severity, CardDecision.NoCard, (record.PointX, record.PointY)) }

            buffer.Events.Add foul

            if world.Observation.Enabled then
                match record.Action with
                | ValueSome action -> world.Observation.Associate(foul, ActionCause action)
                | ValueNone -> ()

            ValueSome(victim, severity)
        | ValueNone -> ValueNone

    let private settleBodies ctx world buffer (record: ContactRecord) foul =
        match foul with
        | ValueSome(victim, severity) -> announceBody ctx world buffer victim (ValueSome severity)
        | ValueNone -> ()

        announceBody ctx world buffer record.Actor ValueNone

        match record.Other with
        | ValueSome other -> announceBody ctx world buffer other ValueNone
        | ValueNone -> ()

    let private materializeBall
        (cfg: BallConfig)
        (ball: BallState)
        (ballMotion: BallDynamics.Motion)
        (ballOrientation: Quaternion)
        (ballFrameContact: GoalFrameContact voption)
        (ballStationarySince: int<subtick> option)
        prevPos
        =
        { ball with
            Radius = cfg.Radius
            Position =
                { X = ballMotion.X * 1.0<meter>
                  Y = ballMotion.Y * 1.0<meter>
                  Z = ballMotion.Z * 1.0<meter>
                  Vx = ballMotion.Vx * 1.0<meterPerSecond>
                  Vy = ballMotion.Vy * 1.0<meterPerSecond>
                  Vz = ballMotion.Vz * 1.0<meterPerSecond> }
            Spin =
                { X = ballMotion.Wx * 1.0<radianPerSecond>
                  Y = ballMotion.Wy * 1.0<radianPerSecond>
                  Z = ballMotion.Wz * 1.0<radianPerSecond> }
            Orientation = ballOrientation
            StationarySince = ballStationarySince
            FrameContact = ballFrameContact
            PreviousPosition = prevPos }

    let private applyBallMotionInPlace
        (cfg: BallConfig)
        (ball: BallState)
        (ballMotion: BallDynamics.Motion)
        (ballOrientation: Quaternion)
        (ballFrameContact: GoalFrameContact voption)
        (ballStationarySince: int<subtick> option)
        prevPos
        : unit =
        ball.Radius <- cfg.Radius

        ball.Position <-
            { X = ballMotion.X * 1.0<meter>
              Y = ballMotion.Y * 1.0<meter>
              Z = ballMotion.Z * 1.0<meter>
              Vx = ballMotion.Vx * 1.0<meterPerSecond>
              Vy = ballMotion.Vy * 1.0<meterPerSecond>
              Vz = ballMotion.Vz * 1.0<meterPerSecond> }

        ball.Spin <-
            { X = ballMotion.Wx * 1.0<radianPerSecond>
              Y = ballMotion.Wy * 1.0<radianPerSecond>
              Z = ballMotion.Wz * 1.0<radianPerSecond> }

        ball.Orientation <- ballOrientation
        ball.StationarySince <- ballStationarySince
        ball.FrameContact <- ballFrameContact
        ball.PreviousPosition <- prevPos

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    let private emitLanding
        (world: World)
        (buffer: EventBuffer)
        (ball: BallState)
        (actorId: PlayerId)
        (jumpSeq: uint64)
        (contactGen: int)
        (px: float32)
        (py: float32)
        =
        let tick = world.State.Tick

        buffer.Events.Add
            { Tick = tick
              Data = EventData.PlayerBodyFlight(actorId, jumpSeq, false) }

        world.Motion.Append
            { Sequence = 0UL
              TaskId = jumpSeq
              Actor = actorId
              Generation = contactGen
              Family = MotionFamily.Landing
              Effector = MotionEffector.Body
              Surface = TouchSurface.Unspecified
              Phase = MotionEvidencePhase.Confirmed
              OccurredAt = tick
              AvailableAt = tick + 1<subtick>
              StartedAt = tick
              CommitAt = tick
              EndsAt = tick
              PredictedPoint = Vector3(px, py, 0.0f)
              ConfirmedPoint = ValueSome(Vector3(px, py, 0.0f))
              BallCenter = Vector3(float32 ball.Position.X, float32 ball.Position.Y, float32 ball.Position.Z)
              IncomingVelocity = ValueNone
              OutgoingVelocity = ValueNone }
        |> ignore

    /// Fast path: all bodies deferred; consumes SIMD-integrated EndX/EndY/EndVx/EndVy/Travel/EndSpeed with zero sqrt for travel or speed.
    let private finalizeAllDeferredRange
        (ctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        (team: TeamWorld)
        (scratch: ContactScratch)
        (ball: BallState)
        (dt: float)
        (startIdx: int)
        (endIdx: int)
        =
        let frame = team.Frame
        let rosterIds = team.RosterIds
        let movement = ctx.Ctx.Config.Movement
        let gravity = float ctx.Ctx.Config.Ball.Gravity
        let durationSafe = max dt 1e-9
        let turnAccel = float movement.TurningAcceleration
        let turnChange = turnAccel * durationSafe
        let turnAccelDtSq = turnAccel * durationSafe * durationSafe
        let standingTurn = float movement.StandingTurnRate
        let sprintTurnDelta = float movement.SprintTurnRate - standingTurn
        let sprintSpeed = float movement.SprintSpeed

        let gait = ctx.Ctx.Config.Gait
        let standingSpeed = float gait.StandingSpeed
        let standingSpeedSq = standingSpeed * standingSpeed
        let stepFreqMax = gait.StepFrequencyMax
        let stepFreqBase = gait.StepFrequencyBase
        let stepFreqPerSpeed = gait.StepFrequencyPerSpeed

        for index = startIdx to endIdx - 1 do
            let slot = scratch.Slots[index]
            let wasAirborne = scratch.AirborneAtStart[index]
            let z0 = scratch.StartZ[index]
            let vz0 = scratch.VelocityZ[index]
            let svx = scratch.EndVx[index]
            let svy = scratch.EndVy[index]
            let airborne = z0 > 0.0 || vz0 > 0.0
            let zAccel = if airborne then -gravity else 0.0
            let zRaw = predictedAxis z0 vz0 zAccel dt
            let vzRaw = vz0 + zAccel * dt
            let isGrounded = zRaw <= 0.0 && vzRaw <= 0.0
            let sz = if isGrounded then 0.0 else max 0.0 zRaw
            let svz = if isGrounded then 0.0 else vzRaw

            let px32 = float32 scratch.EndX[index]
            let py32 = float32 scratch.EndY[index]
            frame.PosX[slot] <- px32
            frame.PosY[slot] <- py32
            frame.PosZ[slot] <- float32 sz
            frame.VelX[slot] <- float32 svx
            frame.VelY[slot] <- float32 svy
            frame.VelZ[slot] <- float32 svz

            let stepTravel = scratch.Travel[index]

            if stepTravel > 0.0 then
                frame.BodyTravelDistance[slot] <- frame.BodyTravelDistance[slot] + float32 stepTravel

            let target = float frame.TargetFacing[slot]
            let current = float frame.BodyFacing[slot]
            let rawDiff = target - current

            let angleError =
                if rawDiff >= -System.Math.PI && rawDiff < System.Math.PI then
                    rawDiff
                else
                    wrapAngle rawDiff

            let oldRate = float frame.BodyAngularVelocity[slot]
            let speed = scratch.EndSpeed[index]

            if angleError = 0.0 && oldRate = 0.0 then
                frame.BodyAngularAcceleration[slot] <- 0.0f
            else
                let rate =
                    fastTurnRate
                        standingTurn
                        sprintTurnDelta
                        sprintSpeed
                        turnChange
                        turnAccelDtSq
                        durationSafe
                        speed
                        oldRate
                        angleError

                frame.BodyAngularVelocity[slot] <- float32 rate
                frame.BodyAngularAcceleration[slot] <- float32 ((rate - oldRate) / durationSafe)
                let nextFacing = current + rate * dt

                frame.BodyFacing[slot] <-
                    float32 (
                        if nextFacing >= -System.Math.PI && nextFacing < System.Math.PI then
                            nextFacing
                        else
                            wrapAngle nextFacing
                    )

            if isGrounded && not wasAirborne && svx * svx + svy * svy > standingSpeedSq then
                let stepFreq = min stepFreqMax (stepFreqBase + stepFreqPerSpeed * speed)
                let cycles = (0.5 * stepFreq) * scratch.GaitLegScale[index]
                let phase = float32 (Gait.wrap (float frame.GaitPhase[slot] + cycles * dt))
                frame.GaitPhase[slot] <- if phase >= 1.0f then 0.0f else phase

            if wasAirborne && isGrounded then
                emitLanding
                    world
                    buffer
                    ball
                    rosterIds[slot]
                    frame.JumpSequence[slot]
                    frame.ContactGeneration[slot]
                    px32
                    py32

            let finalSupport =
                if isGrounded then
                    BodySupport.DoubleFootSupport
                else
                    BodySupport.NoBodySupport

            if frame.ContactState[slot].Support <> finalSupport then
                frame.ContactState[slot] <-
                    { frame.ContactState[slot] with
                        Support = finalSupport }

    /// Write-back only when all bodies were already advanced in scratch (after an impact).
    let private writeBackRange
        (ctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        (team: TeamWorld)
        (scratch: ContactScratch)
        (ball: BallState)
        (dt: float)
        (startIdx: int)
        (endIdx: int)
        =
        let frame = team.Frame
        let rosterIds = team.RosterIds
        let posXArr = frame.PosX
        let posYArr = frame.PosY
        let posZArr = frame.PosZ
        let velXArr = frame.VelX
        let velYArr = frame.VelY
        let velZArr = frame.VelZ
        let travelDistArr = frame.BodyTravelDistance
        let gaitPhaseArr = frame.GaitPhase
        let contactStateArr = frame.ContactState
        let jumpSeqArr = frame.JumpSequence
        let contactGenArr = frame.ContactGeneration

        let slotsArr = scratch.Slots
        let startXArr = scratch.StartX
        let startYArr = scratch.StartY
        let startZArr = scratch.StartZ
        let scratchVelX = scratch.VelocityX
        let scratchVelY = scratch.VelocityY
        let scratchVelZ = scratch.VelocityZ
        let airborneArr = scratch.AirborneAtStart
        let gaitLegScaleArr = scratch.GaitLegScale

        let gait = ctx.Ctx.Config.Gait
        let standingSpeed = float gait.StandingSpeed
        let standingSpeedSq = standingSpeed * standingSpeed
        let stepFreqMax = gait.StepFrequencyMax
        let stepFreqBase = gait.StepFrequencyBase
        let stepFreqPerSpeed = gait.StepFrequencyPerSpeed

        for index = startIdx to endIdx - 1 do
            let slot = slotsArr[index]
            let wasAirborne = airborneArr[index]
            let oldX, oldY = float posXArr[slot], float posYArr[slot]
            let sx, sy, sz = startXArr[index], startYArr[index], startZArr[index]
            let svx, svy, svz = scratchVelX[index], scratchVelY[index], scratchVelZ[index]
            let px32 = float32 sx
            let py32 = float32 sy
            posXArr[slot] <- px32
            posYArr[slot] <- py32
            posZArr[slot] <- float32 sz
            velXArr[slot] <- float32 svx
            velYArr[slot] <- float32 svy
            velZArr[slot] <- float32 svz

            let dxTravel, dyTravel = sx - oldX, sy - oldY

            if dxTravel <> 0.0 || dyTravel <> 0.0 then
                travelDistArr[slot] <- travelDistArr[slot] + float32 (sqrt (dxTravel * dxTravel + dyTravel * dyTravel))

            let isGrounded = sz = 0.0 && svz = 0.0

            if isGrounded && not wasAirborne then
                let speedSq = svx * svx + svy * svy

                if speedSq > standingSpeedSq then
                    let speed = sqrt speedSq
                    let stepFreq = min stepFreqMax (stepFreqBase + stepFreqPerSpeed * speed)
                    let cycles = (0.5 * stepFreq) * gaitLegScaleArr[index]
                    let phase = float32 (Gait.wrap (float gaitPhaseArr[slot] + cycles * dt))
                    gaitPhaseArr[slot] <- if phase >= 1.0f then 0.0f else phase

            if wasAirborne && isGrounded then
                emitLanding world buffer ball rosterIds[slot] jumpSeqArr[slot] contactGenArr[slot] px32 py32

            let finalSupport =
                if isGrounded then
                    BodySupport.DoubleFootSupport
                else
                    BodySupport.NoBodySupport

            if contactStateArr[slot].Support <> finalSupport then
                contactStateArr[slot] <-
                    { contactStateArr[slot] with
                        Support = finalSupport }

    /// Mixed path: deferred bodies consume SIMD-integrated EndX/EndY/EndVx/EndVy/Travel/EndSpeed; candidate bodies
    /// write back from ContactScratch; preserves ascending body-index order for landing events.
    let private finalizeSideRange
        (ctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        (team: TeamWorld)
        (scratch: ContactScratch)
        (ball: BallState)
        (deferredMask: uint64)
        (dt: float)
        (startIdx: int)
        (endIdx: int)
        =
        let frame = team.Frame
        let rosterIds = team.RosterIds
        let movement = ctx.Ctx.Config.Movement
        let gravity = float ctx.Ctx.Config.Ball.Gravity
        let durationSafe = max dt 1e-9
        let turnAccel = float movement.TurningAcceleration
        let turnChange = turnAccel * durationSafe
        let turnAccelDtSq = turnAccel * durationSafe * durationSafe
        let standingTurn = float movement.StandingTurnRate
        let sprintTurnDelta = float movement.SprintTurnRate - standingTurn
        let sprintSpeed = float movement.SprintSpeed

        let gait = ctx.Ctx.Config.Gait
        let standingSpeed = float gait.StandingSpeed
        let standingSpeedSq = standingSpeed * standingSpeed
        let stepFreqMax = gait.StepFrequencyMax
        let stepFreqBase = gait.StepFrequencyBase
        let stepFreqPerSpeed = gait.StepFrequencyPerSpeed

        for index = startIdx to endIdx - 1 do
            let slot = scratch.Slots[index]
            let wasAirborne = scratch.AirborneAtStart[index]

            if (deferredMask &&& (1UL <<< index)) <> 0UL then
                let z0 = scratch.StartZ[index]
                let vz0 = scratch.VelocityZ[index]
                let svx = scratch.EndVx[index]
                let svy = scratch.EndVy[index]
                let airborne = z0 > 0.0 || vz0 > 0.0
                let zAccel = if airborne then -gravity else 0.0
                let zRaw = predictedAxis z0 vz0 zAccel dt
                let vzRaw = vz0 + zAccel * dt
                let isGrounded = zRaw <= 0.0 && vzRaw <= 0.0
                let sz = if isGrounded then 0.0 else max 0.0 zRaw
                let svz = if isGrounded then 0.0 else vzRaw

                let px32 = float32 scratch.EndX[index]
                let py32 = float32 scratch.EndY[index]
                frame.PosX[slot] <- px32
                frame.PosY[slot] <- py32
                frame.PosZ[slot] <- float32 sz
                frame.VelX[slot] <- float32 svx
                frame.VelY[slot] <- float32 svy
                frame.VelZ[slot] <- float32 svz

                let stepTravel = scratch.Travel[index]

                if stepTravel > 0.0 then
                    frame.BodyTravelDistance[slot] <- frame.BodyTravelDistance[slot] + float32 stepTravel

                let target = float frame.TargetFacing[slot]
                let current = float frame.BodyFacing[slot]
                let rawDiff = target - current

                let angleError =
                    if rawDiff >= -System.Math.PI && rawDiff < System.Math.PI then
                        rawDiff
                    else
                        wrapAngle rawDiff

                let oldRate = float frame.BodyAngularVelocity[slot]
                let speed = scratch.EndSpeed[index]

                if angleError = 0.0 && oldRate = 0.0 then
                    frame.BodyAngularAcceleration[slot] <- 0.0f
                else
                    let rate =
                        fastTurnRate
                            standingTurn
                            sprintTurnDelta
                            sprintSpeed
                            turnChange
                            turnAccelDtSq
                            durationSafe
                            speed
                            oldRate
                            angleError

                    frame.BodyAngularVelocity[slot] <- float32 rate
                    frame.BodyAngularAcceleration[slot] <- float32 ((rate - oldRate) / durationSafe)
                    let nextFacing = current + rate * dt

                    frame.BodyFacing[slot] <-
                        float32 (
                            if nextFacing >= -System.Math.PI && nextFacing < System.Math.PI then
                                nextFacing
                            else
                                wrapAngle nextFacing
                        )

                if isGrounded && not wasAirborne && svx * svx + svy * svy > standingSpeedSq then
                    let stepFreq = min stepFreqMax (stepFreqBase + stepFreqPerSpeed * speed)
                    let cycles = (0.5 * stepFreq) * scratch.GaitLegScale[index]
                    let phase = float32 (Gait.wrap (float frame.GaitPhase[slot] + cycles * dt))
                    frame.GaitPhase[slot] <- if phase >= 1.0f then 0.0f else phase

                if wasAirborne && isGrounded then
                    emitLanding
                        world
                        buffer
                        ball
                        rosterIds[slot]
                        frame.JumpSequence[slot]
                        frame.ContactGeneration[slot]
                        px32
                        py32

                let finalSupport =
                    if isGrounded then
                        BodySupport.DoubleFootSupport
                    else
                        BodySupport.NoBodySupport

                if frame.ContactState[slot].Support <> finalSupport then
                    frame.ContactState[slot] <-
                        { frame.ContactState[slot] with
                            Support = finalSupport }
            else
                let oldX, oldY = float frame.PosX[slot], float frame.PosY[slot]
                let sx, sy, sz = scratch.StartX[index], scratch.StartY[index], scratch.StartZ[index]

                let svx, svy, svz =
                    scratch.VelocityX[index], scratch.VelocityY[index], scratch.VelocityZ[index]

                let px32 = float32 sx
                let py32 = float32 sy
                frame.PosX[slot] <- px32
                frame.PosY[slot] <- py32
                frame.PosZ[slot] <- float32 sz
                frame.VelX[slot] <- float32 svx
                frame.VelY[slot] <- float32 svy
                frame.VelZ[slot] <- float32 svz

                let dxTravel, dyTravel = sx - oldX, sy - oldY

                if dxTravel <> 0.0 || dyTravel <> 0.0 then
                    frame.BodyTravelDistance[slot] <-
                        frame.BodyTravelDistance[slot]
                        + float32 (sqrt (dxTravel * dxTravel + dyTravel * dyTravel))

                let isGrounded = sz = 0.0 && svz = 0.0

                // Airborne the legs do not cycle, and standing they do not either: landing or setting off resumes the
                // stride where it stopped instead of starting mid-swing.
                if isGrounded && not wasAirborne then
                    let speedSq = svx * svx + svy * svy

                    if speedSq > standingSpeedSq then
                        let speed = sqrt speedSq
                        let stepFreq = min stepFreqMax (stepFreqBase + stepFreqPerSpeed * speed)
                        let cycles = (0.5 * stepFreq) * scratch.GaitLegScale[index]
                        let phase = float32 (Gait.wrap (float frame.GaitPhase[slot] + cycles * dt))
                        // Single precision can round a phase just below one up to one, outside the published range.
                        frame.GaitPhase[slot] <- if phase >= 1.0f then 0.0f else phase

                if wasAirborne && isGrounded then
                    emitLanding
                        world
                        buffer
                        ball
                        rosterIds[slot]
                        frame.JumpSequence[slot]
                        frame.ContactGeneration[slot]
                        px32
                        py32

                let finalSupport =
                    if isGrounded then
                        BodySupport.DoubleFootSupport
                    else
                        BodySupport.NoBodySupport

                if frame.ContactState[slot].Support <> finalSupport then
                    frame.ContactState[slot] <-
                        { frame.ContactState[slot] with
                            Support = finalSupport }

    let private solve (ctx: SystemContext) (world: World) (buffer: EventBuffer) (rng: Rng) : Rng =
        let scratch = world.Contact
        let ballCfg = ctx.Ctx.Config.Ball
        let dt = float (SimulationClock.dt ctx.Clock)
        let segments = max 1 ctx.Ctx.Config.Contact.CurvedPathSegments
        let segmentDuration = dt / float segments
        let segmentSpinDecay = scratch.SegmentSpinDecay
        let originalBallPosition = world.State.Ball.Position
        let mutable ball = world.State.Ball
        let mutable ballMotion = BallDynamics.motionOf ball
        let mutable ballOrientation = ball.Orientation
        let mutable ballFrameContact = ball.FrameContact
        let mutable ballStationarySince = ball.StationarySince

        let mutable ballCanMove =
            ball.GKHoldSince.IsNone && not (MatchWorld.holdsDrop world)

        let mutable ballDirty = false
        let mutable currentRng = rng
        let mutable contactOrder = 0
        let mutable tickElapsed = 0.0
        let mutable tickImpacts = 0
        let mutable touchedBodyRows = 0UL

        let allMask =
            if scratch.Count >= 64 then
                System.UInt64.MaxValue
            else
                (1UL <<< scratch.Count) - 1UL

        let mutable stepMask = scratch.BallCandidateMask ||| scratch.PairActiveMask
        let anyTickCandidate = stepMask <> 0UL
        let mutable deferredMask = allMask &&& (~~~stepMask)

        if not anyTickCandidate then
            if ballCanMove then
                for _ = 0 to segments - 1 do
                    let stepFrameContact =
                        BallDynamics.advanceWithDecay
                            ballCfg
                            segmentDuration
                            segmentSpinDecay
                            world.State.Tick
                            &ballMotion

                    if ballMotion.Wx <> 0.0 || ballMotion.Wy <> 0.0 || ballMotion.Wz <> 0.0 then
                        ballOrientation <-
                            BallDynamics.orientationStepComponents
                                ballOrientation
                                ballMotion.Wx
                                ballMotion.Wy
                                ballMotion.Wz
                                segmentDuration

                    if stepFrameContact.IsSome then
                        ballFrameContact <- stepFrameContact

                    let moving =
                        ballMotion.Vx <> 0.0
                        || ballMotion.Vy <> 0.0
                        || ballMotion.Vz <> 0.0
                        || ballMotion.Z > 0.0

                    ballStationarySince <-
                        if moving then
                            None
                        else
                            match ballStationarySince with
                            | Some _ -> ballStationarySince
                            | None -> Some world.State.Tick

                ballDirty <- true

            // Defer all bodies directly into finalizeSideRange so they integrate and write back in one pass.
            deferredMask <- allMask
            tickElapsed <- dt

        let segmentCount = if anyTickCandidate then segments else 0

        for segment = 0 to segmentCount - 1 do
            let mutable remaining = segmentDuration
            let mutable segmentElapsed = 0.0
            let mutable segmentImpacts = 0
            let mutable saturated = false

            while remaining > ctx.Ctx.Config.Contact.ToiTolerance && not saturated do
                let spinDecay =
                    if remaining = segmentDuration then
                        segmentSpinDecay
                    else
                        -1.0

                let struct (candidate, endMotion, stepFrameContact) =
                    findEarliest ctx.Ctx world scratch ball ballMotion ballCanMove spinDecay remaining

                match candidate with
                | ValueNone ->
                    advancePlayers ctx world scratch stepMask remaining

                    if ballCanMove then
                        ballMotion <- endMotion

                        if endMotion.Wx <> 0.0 || endMotion.Wy <> 0.0 || endMotion.Wz <> 0.0 then
                            ballOrientation <-
                                BallDynamics.orientationStepComponents
                                    ballOrientation
                                    endMotion.Wx
                                    endMotion.Wy
                                    endMotion.Wz
                                    remaining

                        if stepFrameContact.IsSome then
                            ballFrameContact <- stepFrameContact

                        let moving =
                            endMotion.Vx <> 0.0
                            || endMotion.Vy <> 0.0
                            || endMotion.Vz <> 0.0
                            || endMotion.Z > 0.0

                        ballStationarySince <-
                            if moving then
                                None
                            else
                                match ballStationarySince with
                                | Some _ -> ballStationarySince
                                | None -> Some world.State.Tick

                        ballDirty <- true

                    tickElapsed <- tickElapsed + remaining
                    segmentElapsed <- segmentElapsed + remaining
                    remaining <- 0.0
                | ValueSome impact when segmentImpacts >= ctx.Ctx.Config.Contact.MaximumImpactIterations ->
                    scratch.SaturationCount <- scratch.SaturationCount + 1UL
                    saturated <- true

                    if impact.IsBall then
                        ballMotion.Vx <- 0.0
                        ballMotion.Vy <- 0.0
                        ballMotion.Vz <- 0.0
                        ballDirty <- true
                    else
                        scratch.VelocityX[impact.PlayerA] <- 0.0
                        scratch.VelocityY[impact.PlayerA] <- 0.0
                        scratch.VelocityX[impact.PlayerB] <- 0.0
                        scratch.VelocityY[impact.PlayerB] <- 0.0
                | ValueSome impact ->
                    // An impact can change velocities and pull previously inactive bodies into range; sync them first.
                    if deferredMask <> 0UL then
                        if tickElapsed > 0.0 then
                            advancePlayers ctx world scratch deferredMask tickElapsed

                        stepMask <- allMask
                        deferredMask <- 0UL

                    if ballDirty then
                        ball <-
                            materializeBall
                                ballCfg
                                ball
                                ballMotion
                                ballOrientation
                                ballFrameContact
                                ballStationarySince
                                ball.PreviousPosition

                        ballDirty <- false

                    let advanceBy = max 0.0 (remaining * impact.Fraction)

                    if advanceBy > 0.0 then
                        advancePlayers ctx world scratch stepMask advanceBy

                        if ballCanMove then
                            let integrated = BallDynamics.integrate ballCfg advanceBy world.State.Tick ball
                            ball <- integrated
                            ballMotion <- BallDynamics.motionOf integrated
                            ballOrientation <- integrated.Orientation
                            ballFrameContact <- integrated.FrameContact
                            ballStationarySince <- integrated.StationarySince
                            ballCanMove <- integrated.GKHoldSince.IsNone && not (MatchWorld.holdsDrop world)

                        tickElapsed <- tickElapsed + advanceBy
                        segmentElapsed <- segmentElapsed + advanceBy
                        remaining <- remaining - advanceBy

                    let fraction =
                        MatchMath.clamp01 ((float segment * segmentDuration + segmentElapsed) / dt)

                    if impact.IsBall then
                        let cancelledStrike =
                            match ball.PendingStrike with
                            | Some pending when
                                pending.Side <> scratch.Sides[impact.PlayerA]
                                || pending.Slot <> scratch.Slots[impact.PlayerA]
                                ->
                                Some pending.Impulse.ActorId
                            | _ -> None

                        let updatedBall, record, lostControl =
                            resolveBallContact ctx world scratch impact fraction ball (contactOrder + 1)

                        ball <- updatedBall
                        ballMotion <- BallDynamics.motionOf updatedBall
                        ballOrientation <- updatedBall.Orientation
                        ballFrameContact <- updatedBall.FrameContact
                        ballStationarySince <- updatedBall.StationarySince
                        ballCanMove <- updatedBall.GKHoldSince.IsNone && not (MatchWorld.holdsDrop world)
                        ballDirty <- false
                        scratch.ResolvedBallMask <- scratch.ResolvedBallMask ||| (1UL <<< impact.PlayerA)
                        contactOrder <- contactOrder + 1
                        publishContact ctx.Ctx world buffer record

                        // A challenge's boot on a ball an opponent held takes it from him, whoever collects it next.
                        match record.ActionKind, record.ControlBefore.Side, record.ControlBefore.Player with
                        | ValueSome(ContactActionKind.ContactStandingTackle | ContactActionKind.ContactSlidingTackle),
                          ValueSome holderSide,
                          ValueSome holder when holderSide <> scratch.Sides[impact.PlayerA] ->
                            buffer.Events.Add
                                { Tick = world.State.Tick
                                  Data = EventData.Tackle(record.Actor, holder) }

                            buffer.Events.Add
                                { Tick = world.State.Tick
                                  Data = EventData.Dribble(holder, false, record.PointX, record.PointY) }
                        | _ -> ()

                        match cancelledStrike with
                        | Some actor ->
                            world.Observation.CancelImpulse()

                            buffer.Events.Add
                                { Tick = world.State.Tick
                                  Data = EventData.FootStrikeCancelled actor }
                        | None -> ()

                        if lostControl then
                            buffer.Events.Add
                                { Tick = world.State.Tick
                                  Data = EventData.BallLoose(ball.Position.X, ball.Position.Y) }
                    elif impact.Surface = ContactSurface.ContactFoot then
                        let tacklerFrame = (MatchWorld.team world scratch.Sides[impact.PlayerA]).Frame
                        let tacklerSlot = scratch.Slots[impact.PlayerA]

                        match
                            bootChallenge
                                ctx.Ctx.Config.ContactAction
                                world.State.Tick
                                tacklerFrame.ContactActions
                                tacklerFrame.ContactGeneration
                                tacklerSlot
                        with
                        | ValueSome action ->
                            let ballFirst = action.Phase = ContactActionPhase.ContactActionCompleted
                            let record = resolveBootContact ctx world scratch impact fraction action
                            publishContact ctx.Ctx world buffer record
                            let foul = emitContactFoul ctx world buffer record ballFirst
                            settleBodies ctx world buffer record foul
                            // One leg strike per challenge: the boot is spent, and a lingering overlap must not
                            // re-trip the same player every remaining subtick.
                            tacklerFrame.ContactActions[tacklerSlot] <-
                                ValueSome
                                    { action with
                                        Phase = ContactActionPhase.ContactActionRecovering
                                        Sanctioned = action.Sanctioned || foul.IsSome }
                        | ValueNone -> ()
                    else
                        let record = resolveBodyContact ctx world scratch impact fraction

                        scratch.ResolvedBodyRows[impact.PlayerA] <-
                            scratch.ResolvedBodyRows[impact.PlayerA] ||| (1UL <<< impact.PlayerB)

                        touchedBodyRows <- touchedBodyRows ||| (1UL <<< impact.PlayerA)

                        match record with
                        | ValueSome record ->
                            publishContact ctx.Ctx world buffer record
                            let foul = emitContactFoul ctx world buffer record false
                            settleBodies ctx world buffer record foul
                        | ValueNone -> ()

                    segmentImpacts <- segmentImpacts + 1
                    tickImpacts <- tickImpacts + 1
                    // markPairCandidates refreshes scratch.Travel[a] which markBallCandidates reads.
                    markPairCandidates scratch (max 0.0 (dt - tickElapsed))
                    markBallCandidates ctx.Ctx world scratch ball (max 0.0 (dt - tickElapsed))

                    if advanceBy <= ctx.Ctx.Config.Contact.ToiTolerance then
                        remaining <- max 0.0 (remaining - ctx.Ctx.Config.Contact.ToiTolerance)
                        tickElapsed <- tickElapsed + ctx.Ctx.Config.Contact.ToiTolerance
                        segmentElapsed <- segmentElapsed + ctx.Ctx.Config.Contact.ToiTolerance

            if saturated && remaining > 0.0 then
                // Saturation constrains the implicated bodies; unrelated bodies and the ball still consume the subtick.
                advancePlayers ctx world scratch stepMask remaining

                if ballCanMove then
                    if ballDirty then
                        ball <-
                            materializeBall
                                ballCfg
                                ball
                                ballMotion
                                ballOrientation
                                ballFrameContact
                                ballStationarySince
                                ball.PreviousPosition

                    let integrated = BallDynamics.integrate ballCfg remaining world.State.Tick ball
                    ball <- integrated
                    ballMotion <- BallDynamics.motionOf integrated
                    ballOrientation <- integrated.Orientation
                    ballFrameContact <- integrated.FrameContact
                    ballStationarySince <- integrated.StationarySince
                    ballCanMove <- integrated.GKHoldSince.IsNone && not (MatchWorld.holdsDrop world)
                    ballDirty <- false

        if ballDirty then
            applyBallMotionInPlace
                ballCfg
                ball
                ballMotion
                ballOrientation
                ballFrameContact
                ballStationarySince
                (if ballCanMove then
                     ValueSome originalBallPosition
                 else
                     ball.PreviousPosition)

            ballDirty <- false
        elif ballCanMove then
            ball.PreviousPosition <- ValueSome originalBallPosition

        let homeCount = scratch.HomeCount
        let totalCount = scratch.Count

        // Vectorize 2D integration for all deferred ticks (both all-deferred and the ~90% mixed-deferred path).
        if deferredMask <> 0UL && totalCount > 0 then
            SimdKernels.integrateKinematics2D64
                totalCount
                dt
                (float Pitch.HalfLength)
                (float Pitch.HalfWidth)
                scratch.StartX
                scratch.StartY
                scratch.VelocityX
                scratch.VelocityY
                scratch.AccelerationX
                scratch.AccelerationY
                scratch.EndX
                scratch.EndY
                scratch.EndVx
                scratch.EndVy
                scratch.Travel
                scratch.EndSpeed

        if deferredMask = allMask then
            if homeCount > 0 then
                finalizeAllDeferredRange ctx world buffer world.Home scratch ball dt 0 homeCount

            if homeCount < totalCount then
                finalizeAllDeferredRange ctx world buffer world.Away scratch ball dt homeCount totalCount
        elif deferredMask = 0UL then
            if homeCount > 0 then
                writeBackRange ctx world buffer world.Home scratch ball dt 0 homeCount

            if homeCount < totalCount then
                writeBackRange ctx world buffer world.Away scratch ball dt homeCount totalCount
        else
            if homeCount > 0 then
                finalizeSideRange ctx world buffer world.Home scratch ball deferredMask dt 0 homeCount

            if homeCount < totalCount then
                finalizeSideRange ctx world buffer world.Away scratch ball deferredMask dt homeCount totalCount

        if not (obj.ReferenceEquals(world.State.Ball, ball)) then
            world.State.Ball <- ball

        let mutable rows = touchedBodyRows

        while rows <> 0UL do
            let row = System.Numerics.BitOperations.TrailingZeroCount rows
            rows <- rows &&& (rows - 1UL)
            scratch.ResolvedBodyRows[row] <- 0UL

        scratch.ResolvedBallMask <- 0UL

        let _ = tickElapsed, tickImpacts
        currentRng

    let step: SystemStep =
        fun ctx rng world buffer ->
            let rng = advanceActionCommitments ctx world buffer rng
            initializeBodies ctx world buffer
            solve ctx world buffer rng
