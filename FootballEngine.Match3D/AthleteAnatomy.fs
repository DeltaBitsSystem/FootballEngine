namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Client.Animation

/// Which mesh layer a vertex of the character pack belongs to, derived from its glTF node name.
[<Struct>]
type MeshLayer =
    | SkinLayer
    | JerseyLayer
    | ShortsLayer
    | SocksLayer
    | LongSleeveLayer
    | BootsLayer
    | EyesLayer
    | HairOrBeardLayer

/// Coherent athletic somatotype derived from a player's physical attributes and stable personal seed.
[<Struct>]
type AthleteSomatotype =
    {
        /// Upper-body and general skeletal muscle mass (deltoids, arms, chest, trapezius), ~0.40..1.35.
        AthleticMuscle: float32
        /// Footballer-specific lower-body development (quadriceps, glutes, hamstrings, calves), ~0.60..1.40.
        LowerBodyPower: float32
        /// Separation sharpness vs subcutaneous softness, ~0.30..1.25.
        Leanness: float32
        /// Athletic upper-torso V-taper (clavicle/lat shelf relative to waist), ~-0.25..1.05.
        VShape: float32
        /// Subtle hand proportion scale around the wrist pivot so relaxed fists read naturally, ~0.90..0.97.
        HandScale: float32
    }

/// Bone-attached orthonormal cylindrical frame in glTF bind space (Y-up, +Z forward), mirrored onto the left (+X) side.
[<Struct>]
type LimbFrame =
    { Origin: Vector3
      End: Vector3
      Axis: Vector3
      Front: Vector3
      Outward: Vector3
      Length: float32 }

/// Local clearance link from an outer garment vertex to a genuinely nearby (< 22 mm) exposed/rim skin vertex on the
/// same limb. Garment vertices over cut-away skin holes carry no link so clearance never pulls cloth toward distant skin.
[<Struct>]
type ClearanceLink =
    {
        GarmentVertex: int
        Layer: MeshLayer
        SkinVertex: int
        SkinNormal: Vector3
        MinGap: float32
        /// Optional inner solidified lining vertex paired to this outer vertex so cloth thickness stays intact.
        PairedInner: int
    }

/// Immutable per-pack anatomical topology and local clearance links built once at `CharacterAsset.load`.
type AnatomyMap =
    {
        Layers: MeshLayer[]
        /// Dominant limb-group tag per vertex:
        /// 0 = trunk/head, 1 = left arm, 2 = right arm, 3 = left leg, 4 = right leg, 5 = left hand, 6 = right hand.
        Regions: byte[]
        /// Bind-pose arm blend weight (0 on trunk, 1 on upper arm/forearm/hand, smooth across clavicle/axilla).
        ArmWeight: float32[]
        /// Topological anatomical side (+1 for left/+X limb, -1 for right/-X limb) fixed from rest pose so paired
        /// solidified cloth walls never flip mirror sign when heavy builds expand across X = 0.
        Side: float32[]
        UpperArm: LimbFrame
        Forearm: LimbFrame
        Thigh: LimbFrame
        Shin: LimbFrame
        WristLeft: Vector3
        WristRight: Vector3
        HandLeftJoint: int
        HandRightJoint: int
        ClearanceLinks: ClearanceLink[]
    }

module AthleteAnatomy =
    let inline private clamp01 (x: float32) = Math.Clamp(x, 0.0f, 1.0f)

    let inline private smoothstep (edge0: float32) (edge1: float32) (x: float32) =
        if edge0 = edge1 then
            if x >= edge1 then 1.0f else 0.0f
        else
            let t = clamp01 ((x - edge0) / (edge1 - edge0))
            t * t * (3.0f - 2.0f * t)

    /// Asymmetric C1/C2-smooth bell peaking at `peak` between `start` and `finish`, zero outside `[start, finish]`.
    let inline private bell (start: float32) (peak: float32) (finish: float32) (x: float32) =
        if x <= start || x >= finish then
            0.0f
        elif x <= peak then
            let t = (x - start) / max 1e-5f (peak - start)
            t * t * (3.0f - 2.0f * t)
        else
            let t = (finish - x) / max 1e-5f (finish - peak)
            t * t * (3.0f - 2.0f * t)

    /// Smooth angular window around `centreDeg` with half-width `halfWidthDeg`, wrapping cleanly at ±180°.
    let inline private angularWindow (centreDeg: float32) (halfWidthDeg: float32) (angleDeg: float32) =
        let mutable delta = angleDeg - centreDeg

        while delta > 180.0f do
            delta <- delta - 360.0f

        while delta < -180.0f do
            delta <- delta + 360.0f

        let u = abs delta / max 1.0f halfWidthDeg

        if u >= 1.0f then
            0.0f
        else
            let c = 1.0f - u * u
            c * c

    /// Smooth muscular belly contribution in a limb's cylindrical frame.
    let inline private belly
        (along: float32)
        (angleDeg: float32)
        (a0: float32)
        (aPeak: float32)
        (a1: float32)
        (centreDeg: float32)
        (halfDeg: float32)
        (heightM: float32)
        =
        heightM * bell a0 aPeak a1 along * angularWindow centreDeg halfDeg angleDeg

    /// Smooth maximum so adjacent muscle bellies form natural anatomical furrows rather than stacking linearly.
    let inline private smoothMax (a: float32) (b: float32) (k: float32) =
        let h = clamp01 (0.5f + 0.5f * (b - a) / max 1e-5f k)
        b * h + a * (1.0f - h) + k * h * (1.0f - h) * 0.25f

    /// Derives a coherent athletic footballer somatotype from physical stats and stable personal seed.
    let somatotype (physique: PlayerPhysique) (id: PlayerId) : AthleteSomatotype =
        let stature = float32 physique.HeightCm / 180.0f
        let refMass = float32 physique.WeightKg / (stature * stature * stature)
        let youth = float32 (max 0 (22 - physique.Age)) * 0.10f

        let strengthNorm =
            Math.Clamp((float32 physique.Strength - 12.0f) / 7.0f - youth, -1.0f, 1.0f)

        let softMass = clamp01 ((refMass - 82.0f) / 16.0f)
        let slightMass = clamp01 ((72.0f - refMass) / 14.0f)

        let personal salt =
            (PlayerLook.chance id salt - 0.5f) * 0.14f

        let muscle =
            Math.Clamp(0.84f + 0.36f * strengthNorm - 0.16f * slightMass + personal 4101u, 0.40f, 1.35f)

        // Footballers across all positions develop strong lower-body musculature, even lean nimble wingers.
        let lowerPower =
            Math.Clamp(0.92f + 0.34f * strengthNorm - 0.10f * slightMass + personal 4102u, 0.60f, 1.40f)

        let leanness =
            Math.Clamp(
                0.86f + 0.26f * strengthNorm - 0.42f * softMass
                + 0.10f * slightMass
                + personal 4103u,
                0.30f,
                1.25f
            )

        let vShape =
            Math.Clamp(0.45f + 0.45f * strengthNorm - 0.45f * softMass + personal 4104u, -0.25f, 1.05f)

        // Refine slightly oversized base fists gently, scaling cleanly with strength.
        let handScale = Math.Clamp(0.935f + 0.025f * strengthNorm, 0.90f, 0.97f)

        { AthleticMuscle = muscle
          LowerBodyPower = lowerPower
          Leanness = leanness
          VShape = vShape
          HandScale = handScale }

    let private classifyNode (name: string) =
        if name = "FE Skin" then SkinLayer
        elif name = "FE Jersey" then JerseyLayer
        elif name = "FE Shorts" then ShortsLayer
        elif name = "FE Socks" then SocksLayer
        elif name = "FE Sleeve long" then LongSleeveLayer
        elif name = "FE Boots" then BootsLayer
        elif name = "FE Eyes" then EyesLayer
        else HairOrBeardLayer

    let private regionOfJoint (name: string) : byte =
        let isLeft = name.EndsWith(".L", StringComparison.Ordinal)

        if
            name.StartsWith("hand", StringComparison.Ordinal)
            || name.StartsWith("index_", StringComparison.Ordinal)
            || name.StartsWith("middle_", StringComparison.Ordinal)
            || name.StartsWith("ring_", StringComparison.Ordinal)
            || name.StartsWith("little_", StringComparison.Ordinal)
            || name.StartsWith("thumb_", StringComparison.Ordinal)
        then
            if isLeft then 5uy else 6uy
        elif
            name.StartsWith("upper_arm", StringComparison.Ordinal)
            || name.StartsWith("elbow", StringComparison.Ordinal)
            || name.StartsWith("forearm", StringComparison.Ordinal)
            || name.StartsWith("axilla", StringComparison.Ordinal)
        then
            if isLeft then 1uy else 2uy
        elif
            name.StartsWith("thigh", StringComparison.Ordinal)
            || name.StartsWith("knee", StringComparison.Ordinal)
            || name.StartsWith("shin", StringComparison.Ordinal)
            || name.StartsWith("foot", StringComparison.Ordinal)
            || name.StartsWith("toe", StringComparison.Ordinal)
            || name.StartsWith("hip_support", StringComparison.Ordinal)
        then
            if isLeft then 3uy else 4uy
        else
            0uy

    let private isArmJoint (name: string) =
        name.StartsWith("upper_arm", StringComparison.Ordinal)
        || name.StartsWith("elbow", StringComparison.Ordinal)
        || name.StartsWith("forearm", StringComparison.Ordinal)
        || name.StartsWith("axilla", StringComparison.Ordinal)
        || name.StartsWith("hand", StringComparison.Ordinal)
        || name.StartsWith("index_", StringComparison.Ordinal)
        || name.StartsWith("middle_", StringComparison.Ordinal)
        || name.StartsWith("ring_", StringComparison.Ordinal)
        || name.StartsWith("little_", StringComparison.Ordinal)
        || name.StartsWith("thumb_", StringComparison.Ordinal)

    let private makeFrame (origin: Vector3) (finish: Vector3) (frontHint: Vector3) (outHint: Vector3) : LimbFrame =
        let diff = finish - origin
        let length = max 1e-4f (diff.Length())
        let axis = diff / length
        let frontProj = frontHint - axis * Vector3.Dot(frontHint, axis)

        let front =
            if frontProj.LengthSquared() > 1e-6f then
                Vector3.Normalize frontProj
            else
                Vector3.UnitZ

        let outCandidate = Vector3.Cross(axis, front)

        let outward =
            if Vector3.Dot(outCandidate, outHint) >= 0.0f then
                Vector3.Normalize outCandidate
            else
                -Vector3.Normalize outCandidate

        { Origin = origin
          End = finish
          Axis = axis
          Front = front
          Outward = outward
          Length = length }

    let private jointBindWorld (rig: RigDefinition) (name: string) : Vector3 =
        let jointIndex =
            rig.JointNodes
            |> Array.tryFindIndex (fun node -> rig.Names[node] = name)
            |> Option.defaultWith (fun () -> invalidOp $"Missing required anatomical joint '{name}'.")

        let mutable bindWorld = Matrix4x4.Identity
        Matrix4x4.Invert(rig.InverseBind[jointIndex], &bindWorld) |> ignore
        bindWorld.Translation

    let private dominantJoint (joints: Vector4) (weights: Vector4) =
        let mutable bestJ = int joints.X
        let mutable bestW = weights.X

        if weights.Y > bestW then
            bestW <- weights.Y
            bestJ <- int joints.Y

        if weights.Z > bestW then
            bestW <- weights.Z
            bestJ <- int joints.Z

        if weights.W > bestW then
            bestJ <- int joints.W

        bestJ

    /// Builds the anatomical rig frames and local skin-to-garment clearance links once when the character pack loads.
    let buildMap
        (positions: Vector3[])
        (normals: Vector3[])
        (joints: Vector4[])
        (weights: Vector4[])
        (blocks: struct (string * int * int)[])
        (rig: RigDefinition)
        : AnatomyMap =
        let count = positions.Length
        let layers = Array.create count HairOrBeardLayer
        let mutable cursor = 0

        for struct (nodeName, _, blockCount) in blocks do
            let layer = classifyNode nodeName

            for i = 0 to blockCount - 1 do
                if cursor + i < count then
                    layers[cursor + i] <- layer

            cursor <- cursor + blockCount

        let jointRegions =
            rig.JointNodes |> Array.map (fun node -> regionOfJoint rig.Names[node])

        let jointIsArm =
            rig.JointNodes |> Array.map (fun node -> isArmJoint rig.Names[node])

        let jointSide =
            rig.JointNodes
            |> Array.map (fun node ->
                let name = rig.Names[node]

                if name.EndsWith ".L" then 1
                elif name.EndsWith ".R" then -1
                else 0)

        let regions =
            Array.init count (fun v ->
                let j = dominantJoint joints[v] weights[v]

                if j >= 0 && j < jointRegions.Length then
                    jointRegions[j]
                else
                    0uy)

        let side =
            Array.init count (fun v ->
                let j = dominantJoint joints[v] weights[v]
                let js = if j >= 0 && j < jointSide.Length then jointSide[j] else 0

                if js <> 0 then float32 js
                elif positions[v].X >= 0.0f then 1.0f
                else -1.0f)

        // Smooth arm membership from skinning weights so shoulder/deltoid transitions across clavicle -> upper_arm
        // are C2-continuous with zero sharp creases on either skin or jersey.
        let armWeight =
            Array.init count (fun v ->
                let j, w = joints[v], weights[v]
                let mutable sum = 0.0f

                let add idx weight =
                    if idx >= 0 && idx < jointIsArm.Length && jointIsArm[idx] then
                        sum <- sum + weight

                add (int j.X) w.X
                add (int j.Y) w.Y
                add (int j.Z) w.Z
                add (int j.W) w.W
                clamp01 sum)

        let skinIndices =
            [| for v = 0 to count - 1 do
                   if layers[v] = SkinLayer then
                       yield v |]

        let garmentIndices =
            [| for v = 0 to count - 1 do
                   match layers[v] with
                   | JerseyLayer
                   | ShortsLayer
                   | SocksLayer
                   | LongSleeveLayer -> yield v
                   | _ -> () |]

        let garmentByLayer =
            garmentIndices |> Array.groupBy (fun v -> layers[v]) |> Map.ofArray

        let skinDomJoint =
            skinIndices |> Array.map (fun s -> dominantJoint joints[s] weights[s])

        // Build ONLY genuinely local clearance links (< 26 mm radial, aligned normal, same limb & side).
        // Vertices over cut-away skin holes (middle of back, lower shin inside sock) get NO link, so clearance never
        // pulls garments toward distant skin across a hole or across the inner-thigh midline.
        let rawLinks =
            garmentIndices
            |> Array.Parallel.choose (fun v ->
                let layer = layers[v]
                let p = positions[v]
                let n = normals[v]
                let domJ = dominantJoint joints[v] weights[v]

                let vSide =
                    if domJ >= 0 && domJ < jointSide.Length then
                        jointSide[domJ]
                    else
                        0

                let vArm = domJ >= 0 && domJ < jointIsArm.Length && jointIsArm[domJ]

                // Never expand socks below the boot collar (Y <= 0.145).
                if layer = SocksLayer && p.Y <= 0.145f then
                    None
                else
                    let maxDist =
                        match layer with
                        | SocksLayer -> 0.016f
                        | LongSleeveLayer -> 0.018f
                        | ShortsLayer -> 0.026f
                        | _ -> 0.024f

                    let minGap =
                        match layer with
                        | SocksLayer -> 0.0036f
                        | LongSleeveLayer -> 0.0030f
                        | ShortsLayer -> 0.0045f
                        | _ -> 0.0042f

                    let mutable bestScore = Single.MaxValue
                    let mutable bestSkin = -1

                    for k = 0 to skinIndices.Length - 1 do
                        let s = skinIndices[k]
                        let domS = skinDomJoint[k]

                        let sSide =
                            if domS >= 0 && domS < jointSide.Length then
                                jointSide[domS]
                            else
                                0

                        let sArm = domS >= 0 && domS < jointIsArm.Length && jointIsArm[domS]

                        if vArm = sArm && (vSide = 0 || sSide = 0 || vSide = sSide) then
                            let sp = positions[s]
                            let sn = normals[s]

                            let sameLegSide =
                                (layer <> ShortsLayer && layer <> SocksLayer)
                                || abs p.X <= 0.002f
                                || p.X * sp.X >= 0.0f

                            // Aligned outward normal (excludes inner cloth lining and opposite-leg walls).
                            if sameLegSide && Vector3.Dot(n, sn) > 0.50f then
                                let diff = p - sp
                                let d2 = diff.LengthSquared()

                                if d2 < maxDist * maxDist then
                                    let height = Vector3.Dot(diff, sn)
                                    let tangent2 = d2 - height * height

                                    // Must sit strictly outside this skin point in rest pose (not an inner lining or rim).
                                    if height > 0.0002f && height < maxDist && tangent2 < 0.012f * 0.012f then
                                        let sameJointBonus = if domS = domJ then 0.0f else 0.0002f
                                        let score = d2 + sameJointBonus

                                        if score < bestScore then
                                            bestScore <- score
                                            bestSkin <- s

                    if bestSkin < 0 then
                        None
                    else
                        Some(v, layer, bestSkin, normals[bestSkin], minGap))

        let outerSet = System.Collections.Generic.HashSet<int>(rawLinks.Length)

        for v, _, _, _, _ in rawLinks do
            outerSet.Add v |> ignore

        let claimedInner = System.Collections.Generic.HashSet<int>()

        let links =
            rawLinks
            |> Array.map (fun (v, layer, bestSkin, skinNormal, minGap) ->
                let p = positions[v]
                let n = normals[v]
                // Pair with inner solidified lining vertex (within 5 mm, opposite normal) only if it is not itself
                // an outer garment vertex or already paired, so cloth thickness stays intact without interfering.
                let mutable pairedInner = -1

                match Map.tryFind layer garmentByLayer with
                | Some sameLayer ->
                    let mutable bestInnerD2 = 0.005f * 0.005f

                    for other in sameLayer do
                        if
                            other <> v
                            && not (outerSet.Contains other)
                            && not (claimedInner.Contains other)
                            && Vector3.Dot(n, normals[other]) < -0.35f
                        then
                            let d2 = Vector3.DistanceSquared(p, positions[other])

                            if d2 < bestInnerD2 then
                                bestInnerD2 <- d2
                                pairedInner <- other
                | None -> ()

                if pairedInner >= 0 then
                    claimedInner.Add pairedInner |> ignore

                { GarmentVertex = v
                  Layer = layer
                  SkinVertex = bestSkin
                  SkinNormal = skinNormal
                  MinGap = minGap
                  PairedInner = pairedInner })

        let upperArmOrigin = jointBindWorld rig "upper_arm.L"
        let forearmOrigin = jointBindWorld rig "forearm.L"
        let handOrigin = jointBindWorld rig "hand.L"
        let handRight = jointBindWorld rig "hand.R"
        let thighOrigin = jointBindWorld rig "thigh.L"
        let shinOrigin = jointBindWorld rig "shin.L"
        let footOrigin = jointBindWorld rig "foot.L"

        let index01 = jointBindWorld rig "index_01.L"
        let little01 = jointBindWorld rig "little_01.L"
        let thumbSide = Vector3.Normalize(index01 - little01)

        let handLeftJoint =
            rig.JointNodes |> Array.findIndex (fun node -> rig.Names[node] = "hand.L")

        let handRightJoint =
            rig.JointNodes |> Array.findIndex (fun node -> rig.Names[node] = "hand.R")

        { Layers = layers
          Regions = regions
          ArmWeight = armWeight
          Side = side
          UpperArm = makeFrame upperArmOrigin forearmOrigin Vector3.UnitZ Vector3.UnitX
          Forearm = makeFrame forearmOrigin handOrigin thumbSide Vector3.UnitX
          Thigh = makeFrame thighOrigin shinOrigin Vector3.UnitZ Vector3.UnitX
          Shin = makeFrame shinOrigin footOrigin Vector3.UnitZ Vector3.UnitX
          WristLeft = handOrigin
          WristRight = handRight
          HandLeftJoint = handLeftJoint
          HandRightJoint = handRightJoint
          ClearanceLinks = links }

    /// Evaluates cylindrical limb coordinates for a mirrored point `q` (`q.X >= 0`).
    let inline private limbCoords (frame: LimbFrame) (q: Vector3) =
        let rel = q - frame.Origin
        let proj = Vector3.Dot(rel, frame.Axis)
        let along = proj / frame.Length
        let radial = rel - frame.Axis * proj
        let radius = radial.Length()
        let front = Vector3.Dot(radial, frame.Front)
        let outward = Vector3.Dot(radial, frame.Outward)
        let angleDeg = MathF.Atan2(outward, front) * (180.0f / MathF.PI)

        let dir = if radius > 1e-5f then radial / radius else frame.Outward

        struct (along, angleDeg, radius, dir)

    /// Mirrors a left-side (+X) displacement vector back onto the vertex's actual side.
    let inline private mirrorBack (signX: float32) (v: Vector3) = Vector3(v.X * signX, v.Y, v.Z)

    /// Evaluates the continuous C2 3D anatomical displacement field for any vertex on skin or over-body garments.
    /// Evaluating one unified analytical field directly on skin, socks, shorts and jersey guarantees smooth athletic
    /// contours everywhere — even over cut-away skin holes where nearest-neighbor transfer would fail.
    let private anatomicalDelta
        (map: AnatomyMap)
        (soma: AthleteSomatotype)
        (wristLeft: Vector3)
        (wristRight: Vector3)
        (layer: MeshLayer)
        (region: byte)
        (armW: float32)
        (signX: float32)
        (p: Vector3)
        : Vector3 =
        let q = Vector3(signX * p.X, p.Y, p.Z)
        let muscle = soma.AthleticMuscle
        let lower = soma.LowerBodyPower
        let lean = soma.Leanness
        let vShape = soma.VShape
        let mutable delta = Vector3.Zero

        // Protect boot/ankle fit below Y = 0.145 m (boots never deform).
        let aboveBoot = smoothstep 0.145f 0.210f q.Y

        let isLeg =
            layer = SocksLayer || layer = ShortsLayer || region = 3uy || region = 4uy

        let isArmOrJersey =
            layer = LongSleeveLayer
            || layer = JerseyLayer
            || region = 1uy
            || region = 2uy
            || region = 5uy
            || region = 6uy

        // ---- 1. LOWER BODY: Quadriceps, Hamstrings, Glutes, Diamond Calves & Achilles Taper ----
        if isLeg && q.Y < 1.08f && aboveBoot > 0.0f then
            let struct (tAlong, tAng, _, tDir) = limbCoords map.Thigh q

            if tAlong > -0.22f && tAlong < 1.08f && layer <> SocksLayer then
                // Broad, seamless athletic quadriceps & hamstrings (no sharp carved grooves between muscle heads).
                let vLat = belly tAlong tAng 0.12f 0.48f 0.92f 64.0f 66.0f (0.0112f * lower)
                let rectus = belly tAlong tAng 0.10f 0.44f 0.90f 4.0f 54.0f (0.0080f * lower)

                let vmo =
                    belly tAlong tAng 0.52f 0.78f 0.97f -40.0f 50.0f (0.0086f * lower * (0.65f + 0.35f * lean))

                // Rounded hamstrings & glutes with generous fascia blending.
                let hamLat = belly tAlong tAng 0.18f 0.52f 0.92f 148.0f 58.0f (0.0078f * lower)
                let hamMed = belly tAlong tAng 0.18f 0.52f 0.92f -148.0f 58.0f (0.0072f * lower)
                let glute = belly tAlong tAng -0.20f 0.02f 0.28f 156.0f 74.0f (0.0085f * lower)

                let mutable thighPush = smoothMax vLat rectus 0.0035f
                thighPush <- smoothMax thighPush vmo 0.0032f
                thighPush <- smoothMax thighPush hamLat 0.0035f
                thighPush <- smoothMax thighPush hamMed 0.0035f
                thighPush <- smoothMax thighPush glute 0.0038f

                // Gentle soft popliteal hollow behind knee (skin only; no pinched knee-side dents).
                let kneeHollow =
                    if layer = SkinLayer then
                        belly tAlong tAng 0.90f 0.99f 1.07f 180.0f 44.0f (0.0016f * lean)
                    else
                        0.0f

                let shortsFollow = if layer = ShortsLayer then 0.88f else 1.0f
                delta <- delta + mirrorBack signX (tDir * ((thighPush - kneeHollow) * shortsFollow))

            // Calves: high athletic diamond gastrocnemius (medial slightly lower than lateral) + crisp Achilles taper.
            if layer = SkinLayer || layer = SocksLayer then
                let struct (sAlong, sAng, _, sDir) = limbCoords map.Shin q

                if sAlong > 0.06f && sAlong < 0.88f then
                    let gastroMed = belly sAlong sAng 0.12f 0.36f 0.64f -142.0f 48.0f (0.0115f * lower)
                    let gastroLat = belly sAlong sAng 0.10f 0.30f 0.57f 138.0f 46.0f (0.0102f * lower)
                    let tibialis = belly sAlong sAng 0.14f 0.38f 0.68f 34.0f 32.0f (0.0036f * lower)

                    let mutable shinPush = smoothMax gastroMed gastroLat 0.0022f
                    shinPush <- smoothMax shinPush tibialis 0.0016f

                    // Crisp distal calf taper beside the Achilles tendon (strictly above boot collar).
                    let achillesPinch =
                        belly sAlong sAng 0.58f 0.72f 0.84f 118.0f 40.0f (0.0030f * lean)
                        + belly sAlong sAng 0.58f 0.72f 0.84f -118.0f 40.0f (0.0030f * lean)

                    // Extra 2.2 mm smooth radial ease at the sock top cuff so thick calves never poke through the rim.
                    let sockCuffEase =
                        if layer = SocksLayer then
                            0.0022f * smoothstep 0.39f 0.455f q.Y
                        else
                            0.0f

                    delta <-
                        delta
                        + mirrorBack signX (sDir * ((shinPush - achillesPinch) * aboveBoot + sockCuffEase))

        // ---- 2. ARMS, DELTOIDS, FOREARMS & HANDS (C2-blended by skinning ArmWeight!) ----
        if isArmOrJersey && armW > 0.001f && q.Y > 0.82f && q.Y < 1.56f then
            let struct (uAlong, uAng, _, uDir) = limbCoords map.UpperArm q

            if uAlong > -0.14f && uAlong < 1.06f then
                // Smooth, continuous circumferential arm volume + broad overlapping deltoid, biceps and triceps masses
                // so light rolls organically across the skin with zero carved troughs or elbow steps.
                let upperBase = bell 0.04f 0.48f 0.96f uAlong * (0.0032f * muscle)
                let deltLat = belly uAlong uAng -0.12f 0.18f 0.50f 88.0f 72.0f (0.0094f * muscle)
                let deltFront = belly uAlong uAng -0.10f 0.16f 0.46f 30.0f 62.0f (0.0066f * muscle)
                let deltBack = belly uAlong uAng -0.10f 0.18f 0.46f 146.0f 62.0f (0.0066f * muscle)

                let biceps = belly uAlong uAng 0.20f 0.56f 0.94f 6.0f 72.0f (0.0086f * muscle)
                let brachialis = belly uAlong uAng 0.36f 0.68f 0.96f 68.0f 64.0f (0.0062f * muscle)
                let triLat = belly uAlong uAng 0.14f 0.48f 0.88f 136.0f 68.0f (0.0086f * muscle)
                let triLong = belly uAlong uAng 0.12f 0.50f 0.90f -152.0f 72.0f (0.0080f * muscle)

                let mutable armPush = smoothMax upperBase deltLat 0.0035f
                armPush <- smoothMax armPush deltFront 0.0035f
                armPush <- smoothMax armPush deltBack 0.0035f
                armPush <- smoothMax armPush biceps 0.0035f
                armPush <- smoothMax armPush brachialis 0.0032f
                armPush <- smoothMax armPush triLat 0.0035f
                armPush <- smoothMax armPush triLong 0.0035f

                let sleeveFollow = if layer = JerseyLayer then 0.92f else 1.0f
                delta <- delta + mirrorBack signX (uDir * (armPush * armW * sleeveFollow))

            if layer = SkinLayer || layer = LongSleeveLayer then
                let struct (fAlong, fAng, _, fDir) = limbCoords map.Forearm q

                if fAlong > -0.12f && fAlong < 0.90f then
                    // Seamless proximal forearm volume tapering smoothly into an athletic wrist (zero vertical crease).
                    let foreBase = bell -0.12f 0.24f 0.82f fAlong * (0.0036f * muscle)
                    let brachio = belly fAlong fAng -0.10f 0.24f 0.76f 32.0f 82.0f (0.0074f * muscle)
                    let flexor = belly fAlong fAng -0.06f 0.26f 0.74f -128.0f 86.0f (0.0068f * muscle)
                    let dorsal = belly fAlong fAng -0.04f 0.28f 0.72f 112.0f 82.0f (0.0054f * muscle)

                    let mutable forePush = smoothMax foreBase brachio 0.0035f
                    forePush <- smoothMax forePush flexor 0.0035f
                    forePush <- smoothMax forePush dorsal 0.0035f
                    delta <- delta + mirrorBack signX (fDir * (forePush * armW))

                // Subtle proportional hand refinement around the shaped wrist joint so relaxed fists read naturally.
                if layer = SkinLayer && (region = 5uy || region = 6uy) then
                    let wrist = if region = 5uy then wristLeft else wristRight
                    let handBlend = smoothstep 0.90f 1.06f fAlong
                    let shrink = (1.0f - soma.HandScale) * handBlend
                    delta <- delta - (p - wrist) * shrink

        // ---- 3. TRUNK, TRAPEZIUS, NECK, PECTORALS & V-TAPER (C2-blended by 1 - ArmWeight!) ----
        let trunkW = 1.0f - armW

        if
            (layer = SkinLayer || layer = JerseyLayer || layer = ShortsLayer)
            && trunkW > 0.001f
        then
            // Keep facial geometry strictly faithful to the 31 MakeHuman face axes.
            let belowFace = 1.0f - smoothstep 1.565f 1.605f q.Y

            if belowFace > 0.0f && q.Y > 0.84f then
                let clothScale = if layer = JerseyLayer then 0.92f else 1.0f

                // Smooth athletic trapezius slope connecting neck to shoulders (no boxy spikes!).
                let trapY = bell 1.42f 1.50f 1.585f q.Y
                let trapX = bell 0.04f 0.10f 0.185f q.X
                let trapBack = smoothstep 0.05f -0.04f q.Z
                let trap = trapY * trapX * trapBack * muscle * belowFace * trunkW * clothScale
                delta <- delta + Vector3(0.0f, 0.0048f * trap, -0.0028f * trap)

                // Subtle sternocleidomastoid / athletic neck breadth on skin.
                if layer = SkinLayer then
                    let neckY = bell 1.47f 1.535f 1.595f q.Y
                    let neckX = bell 0.025f 0.052f 0.078f q.X
                    let neckFront = smoothstep -0.03f 0.03f q.Z
                    let neck = neckY * neckX * neckFront * muscle * belowFace * trunkW
                    delta <- delta + Vector3(signX * 0.0026f * neck, 0.0f, 0.0018f * neck)

                // Upper chest pectoral shelf + lateral latissimus V-taper.
                let pecY = bell 1.22f 1.35f 1.47f q.Y
                let pecX = bell 0.02f 0.105f 0.195f q.X
                let pecFront = smoothstep 0.02f 0.09f q.Z
                let pec = pecY * pecX * pecFront * muscle * trunkW * clothScale
                delta <- delta + Vector3(signX * 0.0025f * pec, 0.0f, 0.0060f * pec)

                let latY = bell 1.14f 1.31f 1.45f q.Y
                let latX = smoothstep 0.09f 0.16f q.X
                let latBack = smoothstep 0.04f -0.04f q.Z
                let lat = latY * latX * latBack * max 0.0f vShape * trunkW * clothScale
                delta <- delta + Vector3(signX * 0.0062f * lat, 0.0f, -0.0028f * lat)

                // Trim athletic waist on lean/muscular builds without breaking weight-axis monotonicity.
                let waistTuck = max 0.0f (vShape * lean)

                if waistTuck > 0.01f then
                    let wY = bell 0.95f 1.07f 1.20f q.Y
                    let wX = 1.0f - smoothstep 0.14f 0.21f q.X
                    let wFront = smoothstep -0.07f 0.05f q.Z
                    let tuckAmt = wY * wX * wFront * waistTuck * trunkW * clothScale
                    delta <- delta + Vector3(-signX * 0.0028f * tuckAmt, 0.0f, -0.0040f * tuckAmt)

                // Upper glute fullness on pelvis/shorts.
                let hipY = bell 0.85f 0.96f 1.06f q.Y
                let hipBack = smoothstep -0.02f -0.08f q.Z
                let hipX = bell 0.01f 0.09f 0.18f q.X
                let hipGlute = hipY * hipBack * hipX * lower * trunkW * clothScale

                delta <-
                    delta
                    + Vector3(signX * 0.0020f * hipGlute, 0.0014f * hipGlute, -0.0070f * hipGlute)

        // ---- 4. TAILORED MATCH SHORTS: reduce stiff cardboard trapezoid hem flare over outer thigh ----
        if layer = ShortsLayer then
            let hemShare = 1.0f - smoothstep 0.64f 0.88f q.Y
            let outerSide = smoothstep 0.115f 0.175f q.X
            let pullIn = 0.016f * hemShare * outerSide
            delta <- delta + Vector3(-signX * pullIn, 0.0f, 0.0f)

        delta

    /// Applies volumetric 3D footballer musculature, athletic proportions, tailored shorts drape, and strict local
    /// zero-poke-through clearance in-place on `moved`. Leaves `FE Boots` and facial identity untouched.
    let sculpt (map: AnatomyMap) (soma: AthleteSomatotype) (jointOffsets: Vector3[]) (moved: Vector3[]) =
        let wristLeft =
            if map.HandLeftJoint < jointOffsets.Length then
                map.WristLeft + jointOffsets[map.HandLeftJoint]
            else
                map.WristLeft

        let wristRight =
            if map.HandRightJoint < jointOffsets.Length then
                map.WristRight + jointOffsets[map.HandRightJoint]
            else
                map.WristRight

        // 1. Evaluate the unified C2 anatomical field on Skin, Jersey, Shorts, Socks, and LongSleeve.
        for v = 0 to moved.Length - 1 do
            let layer = map.Layers[v]

            match layer with
            | SkinLayer
            | JerseyLayer
            | ShortsLayer
            | SocksLayer
            | LongSleeveLayer ->
                let delta =
                    anatomicalDelta
                        map
                        soma
                        wristLeft
                        wristRight
                        layer
                        map.Regions[v]
                        map.ArmWeight[v]
                        map.Side[v]
                        moved[v]

                moved[v] <- moved[v] + delta
            | BootsLayer
            | EyesLayer
            | HairOrBeardLayer -> ()

        // 2. Local zero-poke-through clearance guarantee (only where genuine skin lies within 22 mm underneath).
        for i = 0 to map.ClearanceLinks.Length - 1 do
            let link = map.ClearanceLinks[i]
            let v = link.GarmentVertex
            let skinPos = moved[link.SkinVertex]
            let signedGap = Vector3.Dot(moved[v] - skinPos, link.SkinNormal)

            if signedGap < link.MinGap then
                let push = link.SkinNormal * (link.MinGap - signedGap)
                moved[v] <- moved[v] + push

                if link.PairedInner >= 0 then
                    moved[link.PairedInner] <- moved[link.PairedInner] + push
