namespace FootballEngine.Core.Match

/// Voronoi-style field evaluator (Gliders2D-inspired, adapted to be pure and
/// deterministic). The formation cannot know the local spacing of a given
/// moment, so the base target is refined against the actual positions: a
/// candidate scores well when it is far from opponents (Voronoi), far enough
/// from teammates (no clumping), and making progress toward the rival goal.
/// No Rng, no World — positions are passed in the team's attacking frame
/// (attack +X).
module FieldEvaluator =

    [<Struct>]
    type EvaluatorParams =
        { TeammateWeight: float
          OpponentWeight: float
          ProgressWeight: float
          OppOurWeight: float
          SearchRadius: float
          CandidateCount: int
          MinTeammateDist: float
          OffsideX: float voption }

    /// The search space for refinement: a fixed, evenly-spaced cloud around
    /// the base point (reproducible every tick, unlike random sampling) plus,
    /// when an offside line is known, a legal option one metre behind it on
    /// the base Y — otherwise the refinement could pick an offside spot.
    let candidates (p: EvaluatorParams) (cx: float) (cy: float) : PositionPoint[] =
        let count = max 1 p.CandidateCount
        let extra = if p.OffsideX.IsSome then 1 else 0
        let pts = Array.zeroCreate (count + extra)
        pts.[0] <- FPoint.ofXY cx cy

        for k in 1 .. count - 1 do
            let ang = 2.0 * System.Math.PI * float (k - 1) / float (count - 1)
            pts.[k] <- FPoint.ofXY (cx + p.SearchRadius * cos ang) (cy + p.SearchRadius * sin ang)

        match p.OffsideX with
        | ValueSome lineX -> pts.[count] <- FPoint.ofXY (lineX - 1.0) cy
        | ValueNone -> ()

        pts

    let private nearestDist (pts: PositionPoint[]) (x: float) (y: float) : float =
        let mutable best = System.Double.MaxValue

        for pt in pts do
            let d = MatchMath.distF32 (float32 x) (float32 y) (float32 pt.X) (float32 pt.Y)

            if d < best then
                best <- d

        best

    /// Quantify how good a candidate spot is (higher is better), so `refine`
    /// can compare every point on one scale. In the team's attacking frame
    /// where attack = +X.
    let score
        (p: EvaluatorParams)
        (teammates: PositionPoint[])
        (opponents: PositionPoint[])
        (x: float)
        (y: float)
        : float =
        // spread: a candidate too close to a teammate is wasteful, so reward
        // standing at least MinTeammateDist away from the nearest one.
        let spread =
            let d = nearestDist teammates x y
            MatchMath.clamp01 ((d - p.MinTeammateDist) / (max 1.0 p.SearchRadius))

        // avoid: staying far from the nearest opponent (Voronoi behaviour) keeps
        // the receiver in free space rather than contested ground.
        let avoid =
            if opponents.Length = 0 then
                1.0
            else
                let d = nearestDist opponents x y
                MatchMath.clamp01 (d / (2.0 * p.SearchRadius))

        let progress = MatchMath.clamp01 (0.5 + x / (2.0 * float Pitch.HalfLength))

        let openness =
            let dOpp = nearestDist opponents x y
            let dOur = nearestDist teammates x y
            MatchMath.clamp -1.0 1.0 ((dOpp - dOur) / (2.0 * max 1.0 p.SearchRadius))

        p.TeammateWeight * spread
        + p.OpponentWeight * avoid
        + p.ProgressWeight * progress
        + p.OppOurWeight * openness

    /// Adjust a coarse formation target using the current local spacing — the
    /// formation cannot see the opponents, so the best-scoring candidate of
    /// the surrounding cloud replaces it.
    let refine
        (p: EvaluatorParams)
        (teammates: PositionPoint[])
        (opponents: PositionPoint[])
        (baseX: float)
        (baseY: float)
        : PositionPoint =
        candidates p baseX baseY
        |> Array.maxBy (fun pt -> score p teammates opponents pt.X pt.Y)

    /// The candidate cloud repeats every call, so its directions are computed once per candidate count.
    /// The table is built whole before it is published, which keeps concurrent matches safe.
    let mutable private unitCircle: struct (float * float)[] = [||]

    let private unitCircleFor (count: int) =
        let table = unitCircle

        if table.Length = count then
            table
        else
            let built =
                Array.init count (fun k ->
                    if k = 0 then
                        struct (0.0, 0.0)
                    else
                        let ang = 2.0 * System.Math.PI * float (k - 1) / float (count - 1)
                        struct (cos ang, sin ang))

            unitCircle <- built
            built

    let inline private scoreAtSimd
        (p: EvaluatorParams)
        (invSpreadDenom: float)
        (invAvoidDenom: float)
        (invProgressDenom: float)
        (invOpenDenom: float)
        (tmX: float32[])
        (tmY: float32[])
        (tmCount: int)
        (excludedTmIdx: int)
        (oppX: float32[])
        (oppY: float32[])
        (oppCount: int)
        (ptX: float)
        (ptY: float)
        : float =
        let px32 = float32 ptX
        let py32 = float32 ptY
        let dOurSq = SimdKernels.minDistSq32 tmCount tmX tmY excludedTmIdx px32 py32

        let dOur =
            if dOurSq = System.Single.MaxValue then
                System.Double.MaxValue
            else
                sqrt (float dOurSq)

        let spread = MatchMath.clamp01 ((dOur - p.MinTeammateDist) * invSpreadDenom)
        let dOppSq = SimdKernels.minDistSq32 oppCount oppX oppY -1 px32 py32

        let dOpp =
            if dOppSq = System.Single.MaxValue then
                System.Double.MaxValue
            else
                sqrt (float dOppSq)

        let avoid =
            if oppCount = 0 then
                1.0
            else
                MatchMath.clamp01 (dOpp * invAvoidDenom)

        let progress = MatchMath.clamp01 (0.5 + ptX * invProgressDenom)
        let openness = MatchMath.clamp -1.0 1.0 ((dOpp - dOur) * invOpenDenom)

        p.TeammateWeight * spread
        + p.OpponentWeight * avoid
        + p.ProgressWeight * progress
        + p.OppOurWeight * openness

    let refineIntoSimd
        (p: EvaluatorParams)
        (tmX: float32[])
        (tmY: float32[])
        (tmCount: int)
        (excludedTmIdx: int)
        (oppX: float32[])
        (oppY: float32[])
        (oppCount: int)
        (baseX: float)
        (baseY: float)
        : PositionPoint =
        let count = max 1 p.CandidateCount
        let directions = unitCircleFor count
        let maxR = max 1.0 p.SearchRadius
        let invSpreadDenom = 1.0 / maxR
        let invAvoidDenom = 1.0 / (2.0 * p.SearchRadius)
        let invProgressDenom = 1.0 / (2.0 * float Pitch.HalfLength)
        let invOpenDenom = 1.0 / (2.0 * maxR)
        let mutable bestX = baseX
        let mutable bestY = baseY

        let mutable bestScore =
            scoreAtSimd
                p
                invSpreadDenom
                invAvoidDenom
                invProgressDenom
                invOpenDenom
                tmX
                tmY
                tmCount
                excludedTmIdx
                oppX
                oppY
                oppCount
                baseX
                baseY

        for k in 1 .. count - 1 do
            let struct (c, s) = directions.[k]
            let cx = baseX + p.SearchRadius * c
            let cy = baseY + p.SearchRadius * s

            let candidateScore =
                scoreAtSimd
                    p
                    invSpreadDenom
                    invAvoidDenom
                    invProgressDenom
                    invOpenDenom
                    tmX
                    tmY
                    tmCount
                    excludedTmIdx
                    oppX
                    oppY
                    oppCount
                    cx
                    cy

            if candidateScore > bestScore then
                bestX <- cx
                bestY <- cy
                bestScore <- candidateScore

        match p.OffsideX with
        | ValueSome lineX ->
            let cx = lineX - 1.0

            let candidateScore =
                scoreAtSimd
                    p
                    invSpreadDenom
                    invAvoidDenom
                    invProgressDenom
                    invOpenDenom
                    tmX
                    tmY
                    tmCount
                    excludedTmIdx
                    oppX
                    oppY
                    oppCount
                    cx
                    baseY

            if candidateScore > bestScore then
                bestX <- cx
                bestY <- baseY
        | ValueNone -> ()

        FPoint.ofXY bestX bestY

    /// Register-resident batch SIMD refinement: loads all teammates and opponents into AVX2 registers once across
    /// every candidate of the ring + offside spot instead of reloading per candidate. Bit-for-bit identical to `refineIntoSimd`.
    let refineIntoSimdBatch
        (p: EvaluatorParams)
        (cache: TeamPositionCache)
        (tmX: float32[])
        (tmY: float32[])
        (tmCount: int)
        (excludedTmIdx: int)
        (oppX: float32[])
        (oppY: float32[])
        (oppCount: int)
        (baseX: float)
        (baseY: float)
        : PositionPoint =
        let count = max 1 p.CandidateCount
        let hasOffside = p.OffsideX.IsSome
        let candCount = if hasOffside then count + 1 else count
        cache.EnsureCandidates candCount

        let directions = unitCircleFor count
        let candX32 = cache.CandX32
        let candY32 = cache.CandY32
        let candX64 = cache.CandX64
        let candY64 = cache.CandY64

        candX64.[0] <- baseX
        candY64.[0] <- baseY
        candX32.[0] <- float32 baseX
        candY32.[0] <- float32 baseY

        for k in 1 .. count - 1 do
            let struct (c, s) = directions.[k]
            let cx = baseX + p.SearchRadius * c
            let cy = baseY + p.SearchRadius * s
            candX64.[k] <- cx
            candY64.[k] <- cy
            candX32.[k] <- float32 cx
            candY32.[k] <- float32 cy

        match p.OffsideX with
        | ValueSome lineX ->
            let cx = lineX - 1.0
            candX64.[count] <- cx
            candY64.[count] <- baseY
            candX32.[count] <- float32 cx
            candY32.[count] <- float32 baseY
        | ValueNone -> ()

        let maxR = max 1.0 p.SearchRadius

        let bestIdx =
            SimdKernels.bestVoronoiCandidate32To64
                tmCount
                tmX
                tmY
                excludedTmIdx
                oppCount
                oppX
                oppY
                candCount
                candX32
                candY32
                candX64
                p.MinTeammateDist
                (1.0 / maxR)
                (1.0 / (2.0 * p.SearchRadius))
                (1.0 / (2.0 * float Pitch.HalfLength))
                (1.0 / (2.0 * maxR))
                p.TeammateWeight
                p.OpponentWeight
                p.ProgressWeight
                p.OppOurWeight

        FPoint.ofXY candX64.[bestIdx] candY64.[bestIdx]

    /// Under free movement everyone in possession leaves his place to support the ball except the keeper and the
    /// centre-backs, who stay as the rest defence that stops the counter when the ball is lost.
    let roamsFreely (role: SlotRole) =
        match role with
        | SlotRole.Goalkeeper
        | SlotRole.Defender -> false
        | _ -> true

    /// A free-moving attacker's anchor: his formation place shifted `pull` of the way toward the ball, but never
    /// closer to it than `standoff`, where he would bring his marker onto the carrier instead of offering a pass.
    let freeAnchor (pull: float) (standoff: float) (ballX: float) (ballY: float) (x: float) (y: float) =
        let dx = ballX - x
        let dy = ballY - y
        let distance = sqrt (dx * dx + dy * dy)
        let shift = min (pull * distance) (max 0.0 (distance - standoff))

        if distance < 1e-6 then
            FPoint.ofXY x y
        else
            FPoint.ofXY (x + shift * dx / distance) (y + shift * dy / distance)
