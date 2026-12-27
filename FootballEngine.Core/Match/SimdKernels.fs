namespace FootballEngine.Core.Match

/// AVX2 / Vector256<float32> data-parallel kernels over padded SoA player arrays.
/// Delegates to `Fenix.Engine.Core.Simd`.
module SimdKernels =

    let inline padCount8 (n: int) = Fenix.Engine.Core.Simd.padCount8 n

    let inline markPairMasks32 count margin startX startY reachCache pairCandidates =
        Fenix.Engine.Core.Simd.markPairMasks32 count margin startX startY reachCache pairCandidates

    let inline markPairMasks32Active count margin startX startY reachCache pairCandidates =
        Fenix.Engine.Core.Simd.markPairMasks32Active count margin startX startY reachCache pairCandidates

    let inline minDistSq32 count xs ys excludeIndex x y =
        Fenix.Engine.Core.Simd.minDistSq32 count xs ys excludeIndex x y

    let inline countWithinRadii32 count xs ys x y r1Sq r2Sq r3Sq =
        Fenix.Engine.Core.Simd.countWithinRadii32 count xs ys x y r1Sq r2Sq r3Sq

    let inline solveBoundedSteering64
        count
        dt
        dtBound
        stepAccel
        brakeTauShare
        brakeStepShare
        ballX
        ballY
        ballZ
        ballBaseBound
        posX
        posY
        posZ
        velX
        velY
        velZ
        targetX
        targetY
        tau
        grip
        commit
        bodyReach
        fullReach
        accX
        accY
        travel
        reachCache32
        =
        Fenix.Engine.Core.Simd.solveBoundedSteering64
            count
            dt
            dtBound
            stepAccel
            brakeTauShare
            brakeStepShare
            ballX
            ballY
            ballZ
            ballBaseBound
            posX
            posY
            posZ
            velX
            velY
            velZ
            targetX
            targetY
            tau
            grip
            commit
            bodyReach
            fullReach
            accX
            accY
            travel
            reachCache32

    let inline integrateKinematics2D64
        count
        dt
        halfLen
        halfWid
        startX
        startY
        velX
        velY
        accX
        accY
        outX
        outY
        outVx
        outVy
        outTravel
        outSpeed
        =
        Fenix.Engine.Core.Simd.integrateKinematics2D64
            count
            dt
            halfLen
            halfWid
            startX
            startY
            velX
            velY
            accX
            accY
            outX
            outY
            outVx
            outVy
            outTravel
            outSpeed

    let inline minDistSqPairBatch32
        tmCount
        tmX
        tmY
        excludedTmIdx
        oppCount
        oppX
        oppY
        candCount
        candX
        candY
        outTmMinSq
        outOppMinSq
        =
        Fenix.Engine.Core.Simd.minDistSqPairBatch32
            tmCount
            tmX
            tmY
            excludedTmIdx
            oppCount
            oppX
            oppY
            candCount
            candX
            candY
            outTmMinSq
            outOppMinSq

    let inline minDistPairBatch32To64
        tmCount
        tmX
        tmY
        excludedTmIdx
        oppCount
        oppX
        oppY
        candCount
        candX
        candY
        outTmDist
        outOppDist
        =
        Fenix.Engine.Core.Simd.minDistPairBatch32To64
            tmCount
            tmX
            tmY
            excludedTmIdx
            oppCount
            oppX
            oppY
            candCount
            candX
            candY
            outTmDist
            outOppDist

    let inline bestVoronoiCandidate32To64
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
        minTmDist
        invSpreadDenom
        invAvoidDenom
        invProgressDenom
        invOpenDenom
        tmW
        oppW
        progW
        openW
        =
        Fenix.Engine.Core.Simd.bestVoronoiCandidate32To64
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
            minTmDist
            invSpreadDenom
            invAvoidDenom
            invProgressDenom
            invOpenDenom
            tmW
            oppW
            progW
            openW

    let inline distSqAndNearest32 count xs ys excludeIndex qx qy outDistSq =
        Fenix.Engine.Core.Simd.distSqAndNearest32 count xs ys excludeIndex qx qy outDistSq

    let inline maskLessThan32 count distSq boundSq =
        Fenix.Engine.Core.Simd.maskLessThan32 count distSq boundSq

    let inline anyPointNearSegment64 count px py ax ay dx dy len2 tMin tMax radiusSq =
        Fenix.Engine.Core.Simd.anyPointNearSegment64 count px py ax ay dx dy len2 tMin tMax radiusSq

    let inline anyPointNearSegmentsFromOrigin64 obsCount obsX obsY ax ay segCount bx by minLen2 tMin tMax radiusSq =
        Fenix.Engine.Core.Simd.anyPointNearSegmentsFromOrigin64
            obsCount
            obsX
            obsY
            ax
            ay
            segCount
            bx
            by
            minLen2
            tMin
            tMax
            radiusSq

    let inline blend3ClampedInterleaved2D64 count s0X s0Y w0 s1X s1Y w1 s2X s2Y w2 minX maxX addX minY maxY outXY =
        Fenix.Engine.Core.Simd.blend3ClampedInterleaved2D64
            count
            s0X
            s0Y
            w0
            s1X
            s1Y
            w1
            s2X
            s2Y
            w2
            minX
            maxX
            addX
            minY
            maxY
            outXY

    let inline firstStepWithinReach64 startStep endStepInclusive xs ys reachesSq px py =
        Fenix.Engine.Core.Simd.firstStepWithinReach64 startStep endStepInclusive xs ys reachesSq px py
