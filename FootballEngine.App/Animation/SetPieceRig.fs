namespace FootballEngine.Client.Animation

open System
open System.Numerics

/// Precomputed rig-space arm targets for one set-piece posture, solved once against the canonical bind skeleton
/// (same zero-allocation analytical IK idiom as Carriage.fs).
[<Struct>]
type private SetPieceArmPose =
    { Upper: Quaternion
      Lower: Quaternion
      Hand: Quaternion }

/// Precomputed procedural set-piece rig evaluator: zero per-frame allocations, smooth C1 joint blending,
/// anatomically clean arm twist distribution, rich per-player posture variants, and foot-IK coordination.
type SetPieceRig
    private
    (
        rig: RigDefinition,
        wallGroinArms: SetPieceArmPose[],
        wallCrossedArms: SetPieceArmPose[],
        wallMixedArms: SetPieceArmPose[],
        hipsArms: SetPieceArmPose[],
        raiseLeft: SetPieceArmPose,
        raiseRight: SetPieceArmPose,
        ballHoldArms: SetPieceArmPose[],
        beckonLeft: SetPieceArmPose,
        beckonRight: SetPieceArmPose,
        directLeft: SetPieceArmPose,
        directRight: SetPieceArmPose,
        boxSprintArms: SetPieceArmPose[],
        boxScreenLeftArms: SetPieceArmPose[],
        boxScreenRightArms: SetPieceArmPose[],
        boxLowGuardArms: SetPieceArmPose[],
        gkReadyArms: SetPieceArmPose[],
        clapOpenArms: SetPieceArmPose[],
        clapShutArms: SetPieceArmPose[],
        quadHoldLeft: SetPieceArmPose,
        quadBalRight: SetPieceArmPose,
        quadHoldRight: SetPieceArmPose,
        quadBalLeft: SetPieceArmPose,
        lungeLeftArms: SetPieceArmPose[],
        lungeRightArms: SetPieceArmPose[],
        sockPullArms: SetPieceArmPose[],
        twistArms: SetPieceArmPose[],
        bounceArms: SetPieceArmPose[],
        valid: bool
    ) =

    static let turn (axis: Vector3) angle =
        Quaternion.CreateFromAxisAngle(axis, angle)

    static let unit (seed: uint64) (salt: uint64) =
        let mutable h = seed ^^^ (salt * 0x9E3779B97F4A7C15UL)
        h <- (h ^^^ (h >>> 30)) * 0xBF58476D1CE4E5B9UL
        h <- (h ^^^ (h >>> 27)) * 0x94D049BB133111EBUL
        h <- h ^^^ (h >>> 31)
        float32 (h &&& 0xFFFFFFUL) / 16777215.0f

    let spine = rig.Parents[rig.Neck]
    let lumbar = rig.Parents[spine]
    let leftClavicle = rig.Parents[rig.LeftArm.Upper]
    let rightClavicle = rig.Parents[rig.RightArm.Upper]

    let trunkJoints =
        [| rig.Pelvis; lumbar; spine; rig.Neck; rig.Head; leftClavicle; rightClavicle |]

    let uprightRot (joint: int) =
        let bind = rig.Bind[joint].Rotation

        if joint = spine then
            bind * turn Vector3.UnitX -0.06f
        elif joint = rig.Neck then
            bind * turn Vector3.UnitX -0.01f
        elif joint = rig.Head then
            bind * turn Vector3.UnitX 0.07f
        elif joint = leftClavicle then
            turn Vector3.UnitZ -0.13f * bind
        elif joint = rightClavicle then
            turn Vector3.UnitZ 0.13f * bind
        else
            bind

    static let blendArm (local: RigLocalPose[]) (limb: RigLimb) (target: SetPieceArmPose) (weight: float32) =
        if weight > 0.0f then
            local[limb.Upper] <-
                { local[limb.Upper] with
                    Rotation = Quaternion.Slerp(local[limb.Upper].Rotation, target.Upper, weight) }

            local[limb.Lower] <-
                { local[limb.Lower] with
                    Rotation = Quaternion.Slerp(local[limb.Lower].Rotation, target.Lower, weight) }

            local[limb.End] <-
                { local[limb.End] with
                    Rotation = Quaternion.Slerp(local[limb.End].Rotation, target.Hand, weight) }

    static let blendArmsLerp
        (local: RigLocalPose[])
        (leftLimb: RigLimb)
        (rightLimb: RigLimb)
        (a: SetPieceArmPose[])
        (b: SetPieceArmPose[])
        (mix: float32)
        (weight: float32)
        =
        if weight > 0.0f then
            let blendOne (limb: RigLimb) (p0: SetPieceArmPose) (p1: SetPieceArmPose) =
                local[limb.Upper] <-
                    { local[limb.Upper] with
                        Rotation =
                            Quaternion.Slerp(
                                local[limb.Upper].Rotation,
                                Quaternion.Slerp(p0.Upper, p1.Upper, mix),
                                weight
                            ) }

                local[limb.Lower] <-
                    { local[limb.Lower] with
                        Rotation =
                            Quaternion.Slerp(
                                local[limb.Lower].Rotation,
                                Quaternion.Slerp(p0.Lower, p1.Lower, mix),
                                weight
                            ) }

                local[limb.End] <-
                    { local[limb.End] with
                        Rotation =
                            Quaternion.Slerp(local[limb.End].Rotation, Quaternion.Slerp(p0.Hand, p1.Hand, mix), weight) }

            blendOne leftLimb a[0] b[0]
            blendOne rightLimb a[1] b[1]

    static let addLocalRot (local: RigLocalPose[]) (joint: int) (delta: Quaternion) (weight: float32) =
        if joint >= 0 && weight > 0.0f then
            let current = local[joint]
            let target = Quaternion.Normalize(current.Rotation * delta)

            local[joint] <-
                { current with
                    Rotation = Quaternion.Slerp(current.Rotation, target, weight) }

    static member Create(rig: RigDefinition) =
        let node name = Array.IndexOf(rig.Names, name)

        let emptyArm =
            { Upper = Quaternion.Identity
              Lower = Quaternion.Identity
              Hand = Quaternion.Identity }

        let emptyPair = [| emptyArm; emptyArm |]

        if
            [| "index_01.L"
               "middle_01.L"
               "little_01.L"
               "index_01.R"
               "middle_01.R"
               "little_01.R" |]
            |> Array.exists (fun name -> node name < 0)
        then
            SetPieceRig(
                rig,
                emptyPair,
                emptyPair,
                emptyPair,
                emptyPair,
                emptyArm,
                emptyArm,
                emptyPair,
                emptyArm,
                emptyArm,
                emptyArm,
                emptyArm,
                emptyPair,
                emptyPair,
                emptyPair,
                emptyPair,
                emptyPair,
                emptyPair,
                emptyPair,
                emptyArm,
                emptyArm,
                emptyArm,
                emptyArm,
                emptyPair,
                emptyPair,
                emptyPair,
                emptyPair,
                emptyPair,
                false
            )
        else
            let count = rig.Bind.Length
            let world = Array.create count Quaternion.Identity
            let at = Array.create count Vector3.Zero

            let spineNode = rig.Parents[rig.Neck]
            let leftClav = rig.Parents[rig.LeftArm.Upper]
            let rightClav = rig.Parents[rig.RightArm.Upper]

            let upright joint =
                let bind = rig.Bind[joint].Rotation

                if joint = spineNode then bind * turn Vector3.UnitX -0.06f
                elif joint = rig.Neck then bind * turn Vector3.UnitX -0.01f
                elif joint = rig.Head then bind * turn Vector3.UnitX 0.07f
                elif joint = leftClav then turn Vector3.UnitZ -0.13f * bind
                elif joint = rightClav then turn Vector3.UnitZ 0.13f * bind
                else bind

            for index = 0 to count - 1 do
                let parent = rig.Parents[index]
                let rot = upright index

                if parent < 0 then
                    world[index] <- rot
                    at[index] <- rig.Bind[index].Translation
                else
                    world[index] <- Quaternion.Normalize(world[parent] * rot)
                    at[index] <- at[parent] + Vector3.Transform(rig.Bind[index].Translation, world[parent])

            let across (axis: Vector3) (v: Vector3) =
                let proj = v - axis * Vector3.Dot(v, axis)

                if proj.LengthSquared() > 1e-8f then
                    Vector3.Normalize proj
                else
                    Vector3.UnitZ

            let align (from: Vector3) (fromSide: Vector3) (target: Vector3) (targetSide: Vector3) =
                let first = ConstraintSolve.between from target

                let carried =
                    across target (Vector3.Transform(across (Vector3.Normalize from) fromSide, first))

                let wanted = across target targetSide

                let angle =
                    MathF.Atan2(Vector3.Dot(Vector3.Cross(carried, wanted), target), Vector3.Dot(carried, wanted))

                Quaternion.Normalize(turn target angle * first)

            let pose
                (limb: RigLimb)
                (side: float32)
                (upper: Vector3)
                (lower: Vector3)
                (fingers: Vector3)
                (palm: Vector3)
                =
                let upper = Vector3.Normalize upper
                let lower = Vector3.Normalize lower
                let bindUpper = Vector3.Normalize(at[limb.Lower] - at[limb.Upper])
                let bindLower = Vector3.Normalize(at[limb.End] - at[limb.Lower])
                let suffix = if side > 0.0f then ".L" else ".R"
                let bindFingers = Vector3.Normalize(at[node $"middle_01{suffix}"] - at[limb.End])

                let bindPalm =
                    let across' =
                        across bindFingers (at[node $"little_01{suffix}"] - at[node $"index_01{suffix}"])

                    let normal = Vector3.Cross(bindFingers, across')
                    if normal.X * side > 0.0f then -normal else normal

                let bindHinge = Vector3.Cross(bindUpper, bindLower)
                let hinge = Vector3.Cross(upper, lower)

                let upperTurn =
                    Quaternion.Slerp(
                        ConstraintSolve.between bindUpper upper,
                        align bindUpper bindHinge upper hinge,
                        0.35f
                    )

                let lowerTurn = align bindLower bindHinge lower hinge
                let fingers = Vector3.Normalize fingers
                let handTurn = align bindFingers bindPalm fingers (across fingers palm)

                let twist =
                    let carried = across lower (Vector3.Transform(bindPalm, lowerTurn))
                    let wanted = across lower (Vector3.Transform(bindPalm, handTurn))
                    MathF.Atan2(Vector3.Dot(Vector3.Cross(carried, wanted), lower), Vector3.Dot(carried, wanted))

                let worldUpper = upperTurn * world[limb.Upper]
                let worldLower = turn lower (0.5f * twist) * lowerTurn * world[limb.Lower]
                let worldHand = handTurn * world[limb.End]
                let clavicle = world[rig.Parents[limb.Upper]]

                { Upper = Quaternion.Normalize(Quaternion.Inverse clavicle * worldUpper)
                  Lower = Quaternion.Normalize(Quaternion.Inverse worldUpper * worldLower)
                  Hand = Quaternion.Normalize(Quaternion.Inverse worldLower * worldHand) }

            let reach
                (limb: RigLimb)
                (side: float32)
                (wrist: Vector3)
                (pole: Vector3)
                (fingers: Vector3)
                (palm: Vector3)
                =
                let shoulder = at[limb.Upper]
                let a = Vector3.Distance(at[limb.Lower], shoulder)
                let b = Vector3.Distance(at[limb.End], at[limb.Lower])
                let toWrist = wrist - shoulder
                let distance = Math.Clamp(toWrist.Length(), abs (a - b) + 0.01f, a + b - 0.005f)
                let line = Vector3.Normalize toWrist
                let along = (a * a - b * b + distance * distance) / (2.0f * distance)
                let out = MathF.Sqrt(max 0.0f (a * a - along * along))
                let elbow = shoulder + line * along + across line pole * out
                pose limb side (elbow - shoulder) (shoulder + line * distance - elbow) fingers palm

            let pair builder =
                [| builder rig.LeftArm 1.0f; builder rig.RightArm -1.0f |]

            // 1a. Wall Variant 0: Classic groin protection (hands cleanly separated by 5 cm, zero hand-merging).
            let wallGroinArms =
                pair (fun limb side ->
                    reach
                        limb
                        side
                        (Vector3(side * 0.068f, 0.90f, 0.285f))
                        (Vector3(side * 0.88f, -0.35f, 0.65f))
                        (Vector3(-side * 0.42f, -0.86f, 0.20f))
                        (Vector3(-side * 0.22f, 0.10f, -0.97f)))

            // 1b. Wall Variant 1: Forearms crossed protectively across stomach/lower chest.
            let wallCrossedArms =
                [| reach
                       rig.LeftArm
                       1.0f
                       (Vector3(-0.07f, 1.13f, 0.28f))
                       (Vector3(0.85f, -0.55f, 0.45f))
                       (Vector3(-0.92f, 0.15f, -0.25f))
                       (Vector3(0.10f, 0.15f, -0.98f))
                   reach
                       rig.RightArm
                       -1.0f
                       (Vector3(0.08f, 1.07f, 0.305f))
                       (Vector3(-0.85f, -0.55f, 0.45f))
                       (Vector3(0.92f, 0.15f, -0.25f))
                       (Vector3(-0.10f, 0.15f, -0.98f)) |]

            // 1c. Wall Variant 2: Asymmetric guard (one hand low over groin, opposite forearm comfortably across midsection).
            let wallMixedArms =
                [| reach
                       rig.LeftArm
                       1.0f
                       (Vector3(0.055f, 0.89f, 0.285f))
                       (Vector3(0.85f, -0.35f, 0.65f))
                       (Vector3(-0.40f, -0.88f, 0.20f))
                       (Vector3(-0.20f, 0.10f, -0.97f))
                   reach
                       rig.RightArm
                       -1.0f
                       (Vector3(0.01f, 1.09f, 0.32f))
                       (Vector3(-0.85f, -0.55f, 0.45f))
                       (Vector3(0.85f, 0.20f, -0.20f))
                       (Vector3(-0.15f, 0.15f, -0.97f)) |]

            // 2. Poised hands-on-hips reserved for penalty / direct-FK takers and occasional distant breathers.
            let hipsArms =
                pair (fun limb side ->
                    reach
                        limb
                        side
                        (Vector3(side * 0.238f, 1.035f, -0.045f))
                        (Vector3(side, 0.0f, -0.15f))
                        (Vector3(-0.38f * side, -0.42f, 0.82f))
                        (Vector3(-side, -0.1f, -0.2f)))

            // 3. Natural angled corner signal (~130 deg abduction with gentle elbow flex, zero short-sleeve stretching!).
            let raiseArm limb side =
                reach
                    limb
                    side
                    (Vector3(side * 0.34f, 1.80f, 0.26f))
                    (Vector3(side * 0.50f, 0.08f, 0.85f))
                    (Vector3(-side * 0.12f, 0.94f, 0.28f))
                    (Vector3(-side * 0.78f, 0.0f, 0.62f))

            let raiseLeft = raiseArm rig.LeftArm 1.0f
            let raiseRight = raiseArm rig.RightArm -1.0f

            // 4. Throw-in taker holding the ball comfortably at mid-chest (not crammed under chin).
            let ballHoldArms =
                pair (fun limb side ->
                    reach
                        limb
                        side
                        (Vector3(side * 0.125f, 1.24f, 0.31f))
                        (Vector3(side * 0.78f, -0.55f, 0.22f))
                        (Vector3(-side * 0.15f, 0.35f, 0.92f))
                        (Vector3(-side, 0.05f, -0.10f)))

            // 5. Receiver calling/beckoning for the ball.
            let beckonArm limb side =
                reach
                    limb
                    side
                    (Vector3(side * 0.30f, 1.48f, 0.36f))
                    (Vector3(side * 0.65f, -0.60f, 0.25f))
                    (Vector3(-side * 0.10f, 0.68f, 0.72f))
                    (Vector3(-side * 0.35f, 0.20f, 0.91f))

            let beckonLeft = beckonArm rig.LeftArm 1.0f
            let beckonRight = beckonArm rig.RightArm -1.0f

            // 6. GK / captain directing traffic: extended pointing/waving arm out front-side.
            let directArm limb side =
                reach
                    limb
                    side
                    (Vector3(side * 0.48f, 1.54f, 0.46f))
                    (Vector3(side * 0.65f, -0.55f, 0.15f))
                    (Vector3(side * 0.42f, 0.22f, 0.88f))
                    (Vector3(-side * 0.15f, -0.85f, 0.50f))

            let directLeft = directArm rig.LeftArm 1.0f
            let directRight = directArm rig.RightArm -1.0f

            // 7a. Box Variant 0: Coiled sprinter crouch (compact athletic arms, zero rigid outward A-pose).
            let boxSprintArms =
                [| reach
                       rig.LeftArm
                       1.0f
                       (Vector3(0.24f, 1.06f, 0.34f))
                       (Vector3(0.45f, -0.78f, 0.18f))
                       (Vector3(-0.10f, 0.10f, 0.98f))
                       (Vector3(-0.90f, -0.25f, 0.32f))
                   reach
                       rig.RightArm
                       -1.0f
                       (Vector3(-0.27f, 0.98f, -0.06f))
                       (Vector3(-0.45f, -0.60f, -0.65f))
                       (Vector3(0.08f, -0.62f, 0.76f))
                       (Vector3(0.90f, -0.20f, 0.35f)) |]

            // 7b. Box Variant 1: Natural bent-elbow screening / marker-feeling stance (compact & never stiff!).
            let screenArms (leadSide: float32) =
                if leadSide > 0.0f then
                    [| reach
                           rig.LeftArm
                           1.0f
                           (Vector3(0.34f, 1.12f, 0.32f))
                           (Vector3(0.75f, -0.62f, -0.20f))
                           (Vector3(0.35f, -0.15f, 0.92f))
                           (Vector3(-0.45f, -0.82f, 0.35f))
                       reach
                           rig.RightArm
                           -1.0f
                           (Vector3(-0.24f, 0.96f, 0.30f))
                           (Vector3(-0.62f, -0.70f, 0.12f))
                           (Vector3(0.12f, -0.25f, 0.95f))
                           (Vector3(0.85f, -0.35f, 0.35f)) |]
                else
                    [| reach
                           rig.LeftArm
                           1.0f
                           (Vector3(0.24f, 0.96f, 0.30f))
                           (Vector3(0.62f, -0.70f, 0.12f))
                           (Vector3(-0.12f, -0.25f, 0.95f))
                           (Vector3(-0.85f, -0.35f, 0.35f))
                       reach
                           rig.RightArm
                           -1.0f
                           (Vector3(-0.34f, 1.12f, 0.32f))
                           (Vector3(-0.75f, -0.62f, -0.20f))
                           (Vector3(-0.35f, -0.15f, 0.92f))
                           (Vector3(0.45f, -0.82f, 0.35f)) |]

            let boxScreenLeftArms = screenArms 1.0f
            let boxScreenRightArms = screenArms -1.0f

            // 7c. Box Variant 2: Low balanced ready crouch (forearms comfortably forward-down, elbows near ribs).
            let boxLowGuardArms =
                pair (fun limb side ->
                    reach
                        limb
                        side
                        (Vector3(side * 0.27f, 0.95f, 0.32f))
                        (Vector3(side * 0.50f, -0.80f, -0.18f))
                        (Vector3(-side * 0.08f, -0.25f, 0.96f))
                        (Vector3(-side * 0.80f, -0.42f, 0.40f)))

            // 7d. Dedicated Goalkeeper Set-Ready: unmistakable deep athletic crouch, wide poised gloves!
            let gkReadyArms =
                pair (fun limb side ->
                    reach
                        limb
                        side
                        (Vector3(side * 0.42f, 1.09f, 0.40f))
                        (Vector3(side * 0.78f, -0.62f, 0.10f))
                        (Vector3(-side * 0.08f, 0.28f, 0.95f))
                        (Vector3(-side * 0.55f, -0.12f, 0.82f)))

            // 8. Encouraging clap: open vs together at chest height.
            let clapOpenArms =
                pair (fun limb side ->
                    reach
                        limb
                        side
                        (Vector3(side * 0.18f, 1.24f, 0.31f))
                        (Vector3(side * 0.80f, -0.55f, -0.10f))
                        (Vector3(-side * 0.15f, 0.45f, 0.88f))
                        (Vector3(-side, 0.05f, -0.05f)))

            let clapShutArms =
                pair (fun limb side ->
                    reach
                        limb
                        side
                        (Vector3(side * 0.045f, 1.24f, 0.32f))
                        (Vector3(side * 0.75f, -0.60f, -0.10f))
                        (Vector3(-side * 0.15f, 0.55f, 0.82f))
                        (Vector3(-side, 0.0f, -0.05f)))

            // 9. Unmistakable Quad Stretch: same-side hand gripping lifted ankle behind glute; opposite arm extended wide for balance.
            let quadHold limb side =
                reach
                    limb
                    side
                    (Vector3(side * 0.135f, 0.85f, -0.27f))
                    (Vector3(side * 0.45f, -0.30f, -0.85f))
                    (Vector3(-side * 0.12f, -0.86f, -0.48f))
                    (Vector3(-side * 0.50f, 0.30f, 0.80f))

            let quadBal limb side =
                reach
                    limb
                    side
                    (Vector3(side * 0.64f, 1.26f, 0.12f))
                    (Vector3(side * 0.45f, -0.75f, -0.35f))
                    (Vector3(side * 0.90f, -0.18f, 0.38f))
                    (Vector3(-side * 0.15f, -0.95f, 0.25f))

            let quadHoldLeft = quadHold rig.LeftArm 1.0f
            let quadBalRight = quadBal rig.RightArm -1.0f
            let quadHoldRight = quadHold rig.RightArm -1.0f
            let quadBalLeft = quadBal rig.LeftArm 1.0f

            // 10. Deep Groin Lunge Stretch: hands planted squarely on the bent thigh/knee.
            let lungeArms (lungeSide: float32) =
                pair (fun limb side ->
                    reach
                        limb
                        side
                        (Vector3(lungeSide * 0.18f + side * 0.08f, 0.78f, 0.32f))
                        (Vector3(side * 0.75f, -0.35f, 0.30f))
                        (Vector3(-side * 0.10f, -0.58f, 0.80f))
                        (Vector3(-side * 0.22f, -0.92f, -0.28f)))

            let lungeLeftArms = lungeArms 1.0f
            let lungeRightArms = lungeArms -1.0f

            // 11. Deep Hamstring / Shin-Pull Stretch: both arms reaching down toward shins/boots while trunk hinges forward.
            let sockPullArms =
                pair (fun limb side ->
                    reach
                        limb
                        side
                        (Vector3(side * 0.14f, 0.86f, 0.36f))
                        (Vector3(side * 0.60f, -0.55f, 0.35f))
                        (Vector3(-side * 0.15f, -0.82f, 0.54f))
                        (Vector3(-side * 0.80f, -0.35f, -0.45f)))

            // 12. Wide dynamic arm-swing arms for TorsoTwistStretch (unmistakable wingspan!).
            let twistArms =
                pair (fun limb side ->
                    reach
                        limb
                        side
                        (Vector3(side * 0.52f, 1.24f, 0.24f))
                        (Vector3(side * 0.55f, -0.75f, -0.20f))
                        (Vector3(side * 0.65f, -0.10f, 0.75f))
                        (Vector3(-side * 0.30f, -0.92f, 0.22f)))

            // 13. Loose low athletic arms for ToeBounceWarmup (hands shaking loose below hips, NOT elbows out on hips!).
            let bounceArms =
                pair (fun limb side ->
                    reach
                        limb
                        side
                        (Vector3(side * 0.28f, 0.96f, 0.22f))
                        (Vector3(side * 0.45f, -0.82f, -0.25f))
                        (Vector3(-side * 0.08f, -0.68f, 0.72f))
                        (Vector3(-side * 0.88f, -0.30f, 0.30f)))

            SetPieceRig(
                rig,
                wallGroinArms,
                wallCrossedArms,
                wallMixedArms,
                hipsArms,
                raiseLeft,
                raiseRight,
                ballHoldArms,
                beckonLeft,
                beckonRight,
                directLeft,
                directRight,
                boxSprintArms,
                boxScreenLeftArms,
                boxScreenRightArms,
                boxLowGuardArms,
                gkReadyArms,
                clapOpenArms,
                clapShutArms,
                quadHoldLeft,
                quadBalRight,
                quadHoldRight,
                quadBalLeft,
                lungeLeftArms,
                lungeRightArms,
                sockPullArms,
                twistArms,
                bounceArms,
                true
            )

    /// Returns which leg (0 = left, 1 = right, -1 = none) is lifted for a standing stretch, plus its smooth 0..1 weight.
    member _.LiftedLeg(pose: SetPiecePose) : struct (int * float32) =
        if not valid || pose.Weight <= 0.0f then
            struct (-1, 0.0f)
        else
            match pose.Routine with
            | QuadStretch ->
                let leg = if pose.Side >= 0.0f then 0 else 1
                struct (leg, pose.Weight)
            | _ -> struct (-1, 0.0f)

    /// Extra vertical pelvis drop (m) requested by crouched / lunging / goalkeeper / bouncing set-piece routines.
    member _.PelvisDrop(pose: SetPiecePose, stature: float32) : float32 =
        if not valid || pose.Weight <= 0.0f then
            0.0f
        else
            let t = pose.PhaseSeconds
            let rate = 0.88f + 0.24f * unit pose.Seed 11UL
            let variant = int (pose.Seed % 3UL)

            let raw =
                match pose.Routine with
                | GroinLungeStretch -> 0.165f + 0.025f * MathF.Sin(t * 1.4f * rate)
                | PullSocksAdjust ->
                    let pulse = 0.5f - 0.5f * MathF.Cos(min (t * 2.0f) (2.0f * MathF.PI))
                    0.08f + 0.09f * pulse
                | ToeBounceWarmup ->
                    let bounce = 0.5f + 0.5f * MathF.Sin(t * 14.5f * rate)
                    0.025f + 0.042f * bounce * bounce
                | BoxJostleReady ->
                    let baseDrop =
                        if variant = 0 then 0.135f
                        elif variant = 1 then 0.105f
                        else 0.120f

                    baseDrop + 0.015f * MathF.Sin(t * 2.6f * rate)
                | GoalkeeperSetReady ->
                    let bounce = 0.5f + 0.5f * MathF.Sin(t * 12.5f * rate)
                    0.155f + 0.028f * bounce * bounce
                | WallProtect ->
                    // Subtle individual knee crouch variation across wall defenders (0..4.5 cm).
                    0.045f * unit pose.Seed 43UL
                | ThrowInHoldAndScan -> 0.045f
                | CornerSignalRaise -> 0.035f
                | _ -> 0.0f

            raw * stature * pose.Weight

    /// Applies the active set-piece routine smoothly to the actor's local joint pose (zero heap allocations).
    member _.Apply(local: RigLocalPose[], pose: SetPiecePose, stature: float32, weight: float32, arms: float32) =
        if valid && weight > 0.001f && pose.Routine <> NoRoutine then
            // First stand the trunk & clavicles onto the exact upright base that arm IK was solved against,
            // matching Carriage.Stand so precomputed arm poses never drift into the torso on crouched clips.
            for j = 0 to trunkJoints.Length - 1 do
                let joint = trunkJoints[j]

                local[joint] <-
                    { local[joint] with
                        Rotation = Quaternion.Slerp(local[joint].Rotation, uprightRot joint, weight) }

            let pelvisBind = rig.Bind[rig.Pelvis].Translation
            let standHips = Vector3(0.0f, pelvisBind.Y, pelvisBind.Z - 0.02f) * stature

            local[rig.Pelvis] <-
                { local[rig.Pelvis] with
                    Translation = Vector3.Lerp(local[rig.Pelvis].Translation, standHips, weight) }

            let t = pose.PhaseSeconds
            let rate = 0.88f + 0.24f * unit pose.Seed 17UL
            let phase = 6.2831853f * unit pose.Seed 19UL
            let armW = weight * arms
            let s = pose.Side
            let variant = int (pose.Seed % 3UL)

            match pose.Routine with
            | NoRoutine -> ()

            | QuadStretch ->
                let sway = 0.008f * MathF.Sin(t * 2.1f * rate + phase)
                let pelvis = local[rig.Pelvis]

                local[rig.Pelvis] <-
                    { pelvis with
                        Translation =
                            pelvis.Translation
                            + Vector3((-s * 0.060f + sway) * stature * weight, 0.0f, 0.0f) }

                addLocalRot local lumbar (turn Vector3.UnitZ (s * 0.06f) * turn Vector3.UnitX 0.10f) weight
                addLocalRot local spine (turn Vector3.UnitZ (-s * 0.05f) * turn Vector3.UnitY (s * 0.10f)) weight
                addLocalRot local rig.Head (turn Vector3.UnitY (0.14f * MathF.Sin(t * 0.9f + phase))) weight

                if s >= 0.0f then
                    blendArm local rig.LeftArm quadHoldLeft armW
                    blendArm local rig.RightArm quadBalRight armW
                else
                    blendArm local rig.RightArm quadHoldRight armW
                    blendArm local rig.LeftArm quadBalLeft armW

            | GroinLungeStretch ->
                let pulse = 0.5f + 0.5f * MathF.Sin(t * 1.4f * rate)
                let shiftX = s * (0.155f + 0.028f * pulse) * stature * weight
                let pelvis = local[rig.Pelvis]

                local[rig.Pelvis] <-
                    { pelvis with
                        Translation = pelvis.Translation + Vector3(shiftX, 0.0f, 0.030f * stature * weight) }

                let pitch = 0.44f + 0.09f * pulse
                addLocalRot local lumbar (turn Vector3.UnitX (pitch * 0.55f) * turn Vector3.UnitZ (-s * 0.08f)) weight
                addLocalRot local spine (turn Vector3.UnitX (pitch * 0.45f) * turn Vector3.UnitY (-s * 0.12f)) weight
                addLocalRot local rig.Neck (turn Vector3.UnitX (-pitch * 0.55f)) weight

                addLocalRot
                    local
                    rig.Head
                    (turn Vector3.UnitX (-pitch * 0.30f)
                     * turn Vector3.UnitY (0.18f * MathF.Sin(t * 0.8f + phase)))
                    weight

                let targetArms = if s >= 0.0f then lungeLeftArms else lungeRightArms
                blendArm local rig.LeftArm targetArms[0] armW
                blendArm local rig.RightArm targetArms[1] armW

            | ToeBounceWarmup ->
                let bounce = MathF.Sin(t * 14.5f * rate)
                let sway = MathF.Sin(t * 3.6f * rate + phase)
                let pelvis = local[rig.Pelvis]

                local[rig.Pelvis] <-
                    { pelvis with
                        Translation = pelvis.Translation + Vector3(0.028f * sway * stature * weight, 0.0f, 0.0f) }

                addLocalRot
                    local
                    spine
                    (turn Vector3.UnitX (0.11f + 0.03f * bounce) * turn Vector3.UnitY (0.08f * sway))
                    weight

                addLocalRot local rig.Head (turn Vector3.UnitY (0.18f * MathF.Sin(t * 1.1f + phase))) weight
                blendArm local rig.LeftArm bounceArms[0] armW
                blendArm local rig.RightArm bounceArms[1] armW
                addLocalRot local rig.LeftArm.Lower (turn rig.LeftArm.HingeAxis (0.18f * bounce)) armW
                addLocalRot local rig.RightArm.Lower (turn rig.RightArm.HingeAxis (-0.18f * bounce)) armW

            | TorsoTwistStretch ->
                let twist = MathF.Sin(t * 2.6f * rate + phase)
                addLocalRot local lumbar (turn Vector3.UnitY (0.28f * twist)) weight
                addLocalRot local spine (turn Vector3.UnitY (0.34f * twist) * turn Vector3.UnitZ (0.05f * twist)) weight
                addLocalRot local rig.Neck (turn Vector3.UnitY (-0.28f * twist)) weight
                addLocalRot local rig.Head (turn Vector3.UnitY (-0.22f * twist)) weight
                blendArm local rig.LeftArm twistArms[0] armW
                blendArm local rig.RightArm twistArms[1] armW
                addLocalRot local leftClavicle (turn Vector3.UnitY (0.16f * twist)) armW
                addLocalRot local rightClavicle (turn Vector3.UnitY (0.16f * twist)) armW

            | PullSocksAdjust ->
                let pulse = 0.5f - 0.5f * MathF.Cos(min (t * 2.0f) (2.0f * MathF.PI))
                let pitch = 0.58f * (0.45f + 0.55f * pulse)
                let tug = 0.10f * MathF.Sin(t * 9.5f) * pulse
                addLocalRot local lumbar (turn Vector3.UnitX (pitch * 0.55f)) weight
                addLocalRot local spine (turn Vector3.UnitX (pitch * 0.45f + tug * 0.2f)) weight
                addLocalRot local rig.Head (turn Vector3.UnitX (0.22f * pulse)) weight
                blendArm local rig.LeftArm sockPullArms[0] armW
                blendArm local rig.RightArm sockPullArms[1] armW
                addLocalRot local rig.LeftArm.Lower (turn rig.LeftArm.HingeAxis tug) armW
                addLocalRot local rig.RightArm.Lower (turn rig.RightArm.HingeAxis tug) armW

            | ClapEncourage ->
                let clapWave = 0.5f + 0.5f * MathF.Sin(t * 17.5f * rate)
                let shut = clapWave * clapWave
                let nod = 0.08f * MathF.Sin(t * 5.8f * rate)
                addLocalRot local spine (turn Vector3.UnitX -0.05f) weight

                addLocalRot
                    local
                    rig.Head
                    (turn Vector3.UnitX nod
                     * turn Vector3.UnitY (0.18f * MathF.Sin(t * 1.2f + phase)))
                    weight

                blendArmsLerp local rig.LeftArm rig.RightArm clapOpenArms clapShutArms shut armW

            | WallProtect ->
                // Three distinct authentic defensive-wall arm postures + personal stance, shoulder roll, and gaze
                // so a 4-man wall never looks like 4 cloned mannequins.
                let breath = 0.018f * MathF.Sin(t * 1.8f * rate + phase)
                let headYaw = (unit pose.Seed 37UL - 0.5f) * 0.30f
                let headPitch = (unit pose.Seed 39UL - 0.5f) * 0.12f
                let bodyYaw = (unit pose.Seed 41UL - 0.5f) * 0.14f
                let shiftX = (unit pose.Seed 47UL - 0.5f) * 0.065f
                let pelvis = local[rig.Pelvis]

                local[rig.Pelvis] <-
                    { pelvis with
                        Translation = pelvis.Translation + Vector3(shiftX * stature * weight, 0.0f, 0.0f) }

                let wallPitch = 0.04f + 0.06f * unit pose.Seed 53UL
                addLocalRot local lumbar (turn Vector3.UnitY (bodyYaw * 0.5f)) weight

                addLocalRot
                    local
                    spine
                    (turn Vector3.UnitX (wallPitch - breath) * turn Vector3.UnitY (bodyYaw * 0.5f))
                    weight

                addLocalRot
                    local
                    rig.Head
                    (turn Vector3.UnitY (headYaw + 0.08f * MathF.Sin(t * 0.7f + phase))
                     * turn Vector3.UnitX headPitch)
                    weight

                let chosenWall =
                    if variant = 0 then wallGroinArms
                    elif variant = 1 then wallCrossedArms
                    else wallMixedArms

                blendArm local rig.LeftArm chosenWall[0] armW
                blendArm local rig.RightArm chosenWall[1] armW

            | CornerSignalRaise ->
                // Body already faces into the penalty box (via Steering); raise 1 or 2 arms with gentle clavicle lift
                // so the short sleeve deforms cleanly with zero armpit stretching.
                let bothArms = unit pose.Seed 29UL < 0.30f
                let liftWave = 0.03f * MathF.Sin(t * 2.2f)
                addLocalRot local spine (turn Vector3.UnitX -0.04f) weight
                addLocalRot local rig.Head (turn Vector3.UnitY (0.14f * MathF.Sin(t * 0.9f + phase))) weight

                if bothArms then
                    blendArm local rig.LeftArm raiseLeft armW
                    blendArm local rig.RightArm raiseRight armW
                    addLocalRot local leftClavicle (turn Vector3.UnitZ (0.08f + liftWave)) armW
                    addLocalRot local rightClavicle (turn Vector3.UnitZ (-0.08f - liftWave)) armW
                elif s >= 0.0f then
                    blendArm local rig.LeftArm raiseLeft armW
                    addLocalRot local leftClavicle (turn Vector3.UnitZ (0.08f + liftWave)) armW
                else
                    blendArm local rig.RightArm raiseRight armW
                    addLocalRot local rightClavicle (turn Vector3.UnitZ (-0.08f - liftWave)) armW

            | ThrowInHoldAndScan ->
                // Relaxed athletic stance holding ball comfortably at mid-chest while scanning teammates left-right.
                let scan = MathF.Sin(t * 1.45f * rate + phase)
                let pump = 0.05f * MathF.Sin(t * 2.8f * rate)
                addLocalRot local lumbar (turn Vector3.UnitX 0.07f * turn Vector3.UnitY (0.10f * scan)) weight
                addLocalRot local spine (turn Vector3.UnitY (0.16f * scan) * turn Vector3.UnitX 0.06f) weight
                addLocalRot local rig.Neck (turn Vector3.UnitY (0.18f * scan)) weight
                addLocalRot local rig.Head (turn Vector3.UnitY (0.24f * scan) * turn Vector3.UnitX -0.06f) weight
                blendArm local rig.LeftArm ballHoldArms[0] armW
                blendArm local rig.RightArm ballHoldArms[1] armW
                addLocalRot local rig.LeftArm.Lower (turn rig.LeftArm.HingeAxis pump) armW
                addLocalRot local rig.RightArm.Lower (turn rig.RightArm.HingeAxis pump) armW

            | CallForBall ->
                let wave = 0.16f * MathF.Sin(t * 5.2f * rate)
                addLocalRot local spine (turn Vector3.UnitY (s * 0.12f) * turn Vector3.UnitX 0.06f) weight
                addLocalRot local rig.Head (turn Vector3.UnitY (-s * 0.10f)) weight

                if s >= 0.0f then
                    blendArm local rig.LeftArm beckonLeft armW
                    addLocalRot local rig.LeftArm.Lower (turn rig.LeftArm.HingeAxis wave) armW
                else
                    blendArm local rig.RightArm beckonRight armW
                    addLocalRot local rig.RightArm.Lower (turn rig.RightArm.HingeAxis wave) armW

            | DirectTraffic ->
                let sweep = MathF.Sin(t * 2.3f * rate + phase)
                let wave = 0.18f * MathF.Sin(t * 5.6f * rate)
                addLocalRot local spine (turn Vector3.UnitY (0.20f * sweep) * turn Vector3.UnitX -0.03f) weight
                addLocalRot local rig.Head (turn Vector3.UnitY (0.24f * sweep)) weight

                if s >= 0.0f then
                    blendArm local rig.LeftArm directLeft armW
                    addLocalRot local leftClavicle (turn Vector3.UnitY (0.14f * sweep)) armW
                    addLocalRot local rig.LeftArm.Lower (turn rig.LeftArm.HingeAxis wave) armW
                else
                    blendArm local rig.RightArm directRight armW
                    addLocalRot local rightClavicle (turn Vector3.UnitY (0.14f * sweep)) armW
                    addLocalRot local rig.RightArm.Lower (turn rig.RightArm.HingeAxis wave) armW

            | FocusedBreath ->
                let breath = MathF.Sin(t * 1.55f * rate + phase)
                let glance = MathF.Sin(t * 0.75f * rate + phase * 1.3f)
                addLocalRot local spine (turn Vector3.UnitX (-0.03f - 0.035f * breath)) weight

                addLocalRot
                    local
                    rig.Head
                    (turn Vector3.UnitY (0.18f * glance) * turn Vector3.UnitX (0.04f * breath))
                    weight

                blendArm local rig.LeftArm hipsArms[0] armW
                blendArm local rig.RightArm hipsArms[1] armW

            | BoxJostleReady ->
                // Three genuinely distinct athletic box silhouettes (sprinter lean, screening arm-out, low guard)
                // so a crowded corner/FK penalty box looks alive instead of repeating hands-on-hips!
                let rock = MathF.Sin(t * 2.6f * rate + phase)
                let scan = MathF.Sin(t * 2.1f * rate + phase * 0.7f)
                let pelvis = local[rig.Pelvis]

                local[rig.Pelvis] <-
                    { pelvis with
                        Translation =
                            pelvis.Translation
                            + Vector3((0.035f * rock + 0.025f * s) * stature * weight, 0.0f, 0.035f * stature * weight) }

                let leanPitch =
                    if variant = 0 then 0.38f
                    elif variant = 1 then 0.28f
                    else 0.32f

                let openYaw = s * (0.16f + 0.08f * rock)

                addLocalRot
                    local
                    lumbar
                    (turn Vector3.UnitX (leanPitch * 0.52f) * turn Vector3.UnitY (openYaw * 0.6f))
                    weight

                addLocalRot
                    local
                    spine
                    (turn Vector3.UnitX (leanPitch * 0.48f) * turn Vector3.UnitY (openYaw * 0.4f))
                    weight

                addLocalRot local rig.Neck (turn Vector3.UnitX (-leanPitch * 0.55f)) weight

                addLocalRot
                    local
                    rig.Head
                    (turn Vector3.UnitY (0.28f * scan - openYaw * 0.4f)
                     * turn Vector3.UnitX (-leanPitch * 0.25f))
                    weight

                let chosenBox =
                    if variant = 0 then
                        boxSprintArms
                    elif variant = 1 then
                        (if s >= 0.0f then boxScreenLeftArms else boxScreenRightArms)
                    else
                        boxLowGuardArms

                blendArm local rig.LeftArm chosenBox[0] armW
                blendArm local rig.RightArm chosenBox[1] armW

            | GoalkeeperSetReady ->
                // Unmistakable crouched athletic goalkeeper ready stance: knees bent, torso forward, gloves poised!
                let bounce = MathF.Sin(t * 12.5f * rate)
                let sway = MathF.Sin(t * 2.4f * rate + phase)
                let pelvis = local[rig.Pelvis]

                local[rig.Pelvis] <-
                    { pelvis with
                        Translation =
                            pelvis.Translation
                            + Vector3(0.055f * sway * stature * weight, 0.0f, 0.030f * stature * weight) }

                addLocalRot local lumbar (turn Vector3.UnitX 0.22f * turn Vector3.UnitZ (0.04f * sway)) weight
                addLocalRot local spine (turn Vector3.UnitX (0.20f + 0.025f * bounce)) weight
                addLocalRot local rig.Neck (turn Vector3.UnitX -0.24f) weight
                addLocalRot local rig.Head (turn Vector3.UnitX -0.12f * turn Vector3.UnitY (0.12f * sway)) weight
                blendArm local rig.LeftArm gkReadyArms[0] armW
                blendArm local rig.RightArm gkReadyArms[1] armW
                addLocalRot local rig.LeftArm.Lower (turn rig.LeftArm.HingeAxis (0.08f * bounce)) armW
                addLocalRot local rig.RightArm.Lower (turn rig.RightArm.HingeAxis (0.08f * bounce)) armW
