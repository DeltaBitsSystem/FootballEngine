namespace FootballEngine.Core.Match

/// AVX2 / Vector256<float32> data-parallel kernels over padded SoA player arrays.
/// Delegates to `Fenix.Engine.Core.Simd`.
module SimdKernels =

    let inline padCount8 (n: int) = Fenix.Engine.Core.Simd.padCount8 n

    let inline markPairMasks32 count margin startX startY reachCache pairCandidates =
        Fenix.Engine.Core.Simd.markPairMasks32 count margin startX startY reachCache pairCandidates

    let inline minDistSq32 count xs ys excludeIndex x y =
        Fenix.Engine.Core.Simd.minDistSq32 count xs ys excludeIndex x y

    let inline countWithinRadii32 count xs ys x y r1Sq r2Sq r3Sq =
        Fenix.Engine.Core.Simd.countWithinRadii32 count xs ys x y r1Sq r2Sq r3Sq
