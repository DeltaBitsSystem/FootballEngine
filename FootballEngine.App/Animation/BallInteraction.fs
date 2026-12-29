namespace FootballEngine.Client.Animation

open System
open System.Numerics
open FootballEngine.Core.Match

/// Biomechanical parameters for foot-to-ball contact shaping, three-phase swing/cushion kinematics,
/// whole-body touch coupling, and sub-tick ball alignment.
type BallInteractionConfig =
    {
        /// Approach and follow-through windows (s) around contact for dribble touches.
        DribbleLeadSeconds: float32
        DribbleFollowSeconds: float32
        /// Approach and cushion windows (s) around contact for receptions and traps.
        ReceiveLeadSeconds: float32
        ReceiveFollowSeconds: float32
        /// Share of the ball's outgoing speed carried as foot velocity through impact, and its bounds (m/s).
        ImpactSpeedRatio: float32
        MinImpactSpeed: float32
        MaxImpactSpeed: float32
        /// Share of the incoming ball's speed the receiving foot retreats with while cushioning, and its bounds (m/s).
        CushionSpeedRatio: float32
        MinCushionSpeed: float32
        MaxCushionSpeed: float32
        /// Vertical clearance (m at standard stature) lifted over the side of the ball on a sole trap or drag-back.
        SoleClearanceHeight: float32
        /// Anatomical ankle shaping angles (rad): inside turn-out, outside toe-in/inversion, instep plantarflexion, sole dorsiflexion.
        InsideTurnOut: float32
        InsideDorsiflex: float32
        OutsideTurnIn: float32
        OutsideInversion: float32
        OutsidePlantarflex: float32
        InstepPlantarflex: float32
        SoleDorsiflex: float32
        /// Additive whole-body synergy (rad) during dribbling, cuts, receptions and volleys.
        CouplingHipYaw: float32
        CouplingTorsoCounter: float32
        CouplingArmAbduct: float32
        CouplingHeadPitch: float32
        CouplingVolleyTilt: float32
        /// Maximum render-frame sub-tick micro-correction (m) aligning the boot to the interpolated ball sphere.
        SubTickMaxCorrection: float32
    }

module BallInteractionConfig =
    let defaultConfig =
        { DribbleLeadSeconds = 0.24f
          DribbleFollowSeconds = 0.18f
          ReceiveLeadSeconds = 0.30f
          ReceiveFollowSeconds = 0.22f
          ImpactSpeedRatio = 0.42f
          MinImpactSpeed = 0.85f
          MaxImpactSpeed = 2.8f
          CushionSpeedRatio = 0.34f
          MinCushionSpeed = 0.45f
          MaxCushionSpeed = 1.9f
          SoleClearanceHeight = 0.055f
          // Textbook coaching angles, softly constrained by ConstraintSolve.limitAnkle.
          InsideTurnOut = 1.00f
          InsideDorsiflex = 0.07f
          OutsideTurnIn = 0.34f
          OutsideInversion = 0.16f
          OutsidePlantarflex = 0.14f
          InstepPlantarflex = 0.46f
          SoleDorsiflex = 0.28f
          CouplingHipYaw = 0.15f
          CouplingTorsoCounter = 0.11f
          CouplingArmAbduct = 0.22f
          CouplingHeadPitch = 0.30f
          CouplingVolleyTilt = 0.22f
          SubTickMaxCorrection = 0.075f }

    let validate (config: BallInteractionConfig) =
        let positive values =
            values |> Array.forall (fun v -> Single.IsFinite v && v > 0.0f)

        let nonNegative values =
            values |> Array.forall (fun v -> Single.IsFinite v && v >= 0.0f)

        if
            positive
                [| config.DribbleLeadSeconds
                   config.DribbleFollowSeconds
                   config.ReceiveLeadSeconds
                   config.ReceiveFollowSeconds
                   config.ImpactSpeedRatio
                   config.MinImpactSpeed
                   config.MaxImpactSpeed
                   config.CushionSpeedRatio
                   config.MinCushionSpeed
                   config.MaxCushionSpeed
                   config.SoleClearanceHeight
                   config.SubTickMaxCorrection |]
            && nonNegative
                [| config.InsideTurnOut
                   config.InsideDorsiflex
                   config.OutsideTurnIn
                   config.OutsideInversion
                   config.OutsidePlantarflex
                   config.InstepPlantarflex
                   config.SoleDorsiflex
                   config.CouplingHipYaw
                   config.CouplingTorsoCounter
                   config.CouplingArmAbduct
                   config.CouplingHeadPitch
                   config.CouplingVolleyTilt |]
            && config.MaxImpactSpeed >= config.MinImpactSpeed
            && config.MaxCushionSpeed >= config.MinCushionSpeed
            && config.InsideTurnOut <= MathF.PI / 2.0f
            && config.InstepPlantarflex <= MathF.PI / 2.0f
        then
            Ok config
        else
            Error "ball interaction timings, speeds and angles must be finite, non-negative and anatomical"

/// Pure biomechanical solver for foot-to-ball interaction: anatomical boot contact surfaces, three-phase C1
/// pre-swing/impact/follow-through & cushion kinematics, ankle/knee orientation shaping, whole-body touch coupling,
/// and sub-tick ball alignment.
module BallInteraction =
    let private ballRadiusM = 0.11f

    let inline private clamp01 (x: float32) = Math.Clamp(x, 0.0f, 1.0f)

    let inline private smoothstep (x: float32) =
        let u = clamp01 x
        u * u * (3.0f - 2.0f * u)

    let inline private horizontal (v: Vector3) = Vector3(v.X, 0.0f, v.Z)

    let inline private wrapAngle (angle: float32) =
        MathF.IEEERemainder(angle, 2.0f * MathF.PI)

    let inline private safeNormalize (fallback: Vector3) (v: Vector3) =
        let sq = v.LengthSquared()
        if sq > 1e-8f then v / MathF.Sqrt sq else fallback

    /// Resolves the anatomical boot surface for a touch: uses Core's published `Surface` directly when specified,
    /// and infers an anatomically consistent fallback otherwise.
    let resolveSurface (touch: BallTouch) (rootYaw: float32) : TouchSurface =
        if touch.Surface <> TouchSurface.Unspecified then
            touch.Surface
        else
            let aerial = touch.Centre.Y > 0.30f
            let outFlat = horizontal touch.Outgoing
            let inFlat = horizontal touch.Incoming
            let outSpeed = outFlat.Length()
            let inSpeed = inFlat.Length()
            let heading = Vector3(MathF.Sin rootYaw, 0.0f, MathF.Cos rootYaw)
            let leftward = Vector3(MathF.Cos rootYaw, 0.0f, -MathF.Sin rootYaw)
            let sideSign = if touch.LeftFoot then 1.0f else -1.0f

            match touch.Family with
            | MotionFamily.FootStrike ->
                if outSpeed >= 18.0f then
                    if aerial then
                        TouchSurface.VolleyInstep
                    else
                        TouchSurface.Instep
                elif aerial then
                    TouchSurface.VolleyInside
                else
                    TouchSurface.Inside
            | MotionFamily.Reception
            | MotionFamily.Trap ->
                if aerial then
                    TouchSurface.VolleyInside
                elif inSpeed > 1.8f && outSpeed < 0.75f then
                    TouchSurface.Sole
                else
                    TouchSurface.Inside
            | MotionFamily.Dribble ->
                if outSpeed > 1e-4f then
                    let fwd = Vector3.Dot(outFlat, heading)
                    let left = Vector3.Dot(outFlat, leftward)
                    let outward = sideSign * MathF.Atan2(left, fwd)

                    if fwd < -0.35f * outSpeed || (inSpeed > 2.2f && outSpeed < 1.1f) then
                        TouchSurface.Sole
                    elif outward < -0.22f then
                        TouchSurface.Inside
                    elif outSpeed >= 5.2f && abs outward <= 0.14f then
                        TouchSurface.Instep
                    elif outSpeed >= 2.8f || outward > 0.14f then
                        TouchSurface.Outside
                    else
                        TouchSurface.Inside
                else
                    TouchSurface.Inside
            | _ -> TouchSurface.Inside

    /// Horizontal unit direction of the touch in world space (the direction the ball is propelled or received along).
    let touchDirection (touch: BallTouch) (rootYaw: float32) : Vector3 =
        let fallback = Vector3(MathF.Sin rootYaw, 0.0f, MathF.Cos rootYaw)
        let outFlat = horizontal touch.Outgoing
        let inFlat = horizontal touch.Incoming
        let toCentre = horizontal (touch.Centre - touch.Point)

        if outFlat.LengthSquared() > 0.09f then
            Vector3.Normalize outFlat
        elif toCentre.LengthSquared() > 1e-5f then
            Vector3.Normalize toCentre
        elif inFlat.LengthSquared() > 0.09f then
            -Vector3.Normalize inFlat
        else
            fallback

    /// World-space yaw the boot will actually hold at impact when presenting `surface` along `touchDir`.
    /// Shared by `bootSoleTarget` and `orientBoot` so the IK sole target and ankle orientation agree to the millimetre.
    let shapedFootYaw
        (config: BallInteractionConfig)
        (surface: TouchSurface)
        (leftFoot: bool)
        (rootYaw: float32)
        (touchDirWorld: Vector3)
        : float32 =
        let side = if leftFoot then 1.0f else -1.0f

        let dirLocal =
            Vector3.Transform(horizontal touchDirWorld, Matrix4x4.CreateRotationY -rootYaw)

        let dir = safeNormalize Vector3.UnitZ dirLocal
        let dirYaw = MathF.Atan2(dir.X, dir.Z)

        let yawOffset =
            match surface with
            | TouchSurface.Inside
            | TouchSurface.VolleyInside -> side * config.InsideTurnOut
            | TouchSurface.Outside -> -side * config.OutsideTurnIn
            | TouchSurface.Instep
            | TouchSurface.VolleyInstep -> side * 0.14f
            | TouchSurface.Sole -> side * 0.08f
            | TouchSurface.Heel -> MathF.PI
            | _ -> 0.0f

        rootYaw + Math.Clamp(wrapAngle (dirYaw + yawOffset), -1.45f, 1.45f)

    /// Computes the world sole position so the rotated anatomical boot surface meets `contactPoint` cleanly on the
    /// ball's outer surface (or atop the crown of the ball for `Sole`).
    let bootSoleTarget
        (config: BallInteractionConfig)
        (surface: TouchSurface)
        (leftFoot: bool)
        (stature: float32)
        (bootLength: float32)
        (bootHalfWidth: float32)
        (bootContactHeight: float32)
        (rootYaw: float32)
        (captureFootYaw: float32)
        (contactPoint: Vector3)
        (ballCentre: Vector3)
        (touchDir: Vector3)
        : Vector3 =
        let activeYaw =
            if surface = TouchSurface.Unspecified then
                captureFootYaw
            else
                shapedFootYaw config surface leftFoot rootYaw touchDir

        match surface with
        | TouchSurface.Sole ->
            // Place the ball of the boot cleanly atop the crown of the ball (no sinking into the sphere).
            let fwd = Vector3(MathF.Sin activeYaw, 0.0f, MathF.Cos activeYaw)
            let crownY = max (ballCentre.Y + ballRadiusM * 0.84f) (ballRadiusM * 1.84f)
            let flat = ballCentre - fwd * (bootLength * 0.52f * stature)
            Vector3(flat.X, crownY, flat.Z)
        | _ ->
            let heightScale =
                match surface with
                | TouchSurface.Inside
                | TouchSurface.VolleyInside -> 0.96f
                | TouchSurface.Outside -> 0.92f
                | TouchSurface.Instep
                | TouchSurface.VolleyInstep -> 1.08f
                | TouchSurface.Heel -> 0.85f
                | _ -> 1.0f

            // Evaluate the exact elliptical boot outline along the rotated foot's actual impact yaw.
            // The boot's forefoot extends ~18% past the midfoot reference length, so scaling forward length keeps
            // the toe tip flush on the ball surface instead of poking inside the sphere.
            FootReach.sole
                (bootLength * 1.08f)
                bootHalfWidth
                (bootContactHeight * heightScale)
                stature
                activeYaw
                contactPoint
                ballCentre

    /// Lead and follow windows (seconds) for this touch family.
    let windows (config: BallInteractionConfig) (family: MotionFamily) =
        match family with
        | MotionFamily.Reception
        | MotionFamily.Trap -> struct (config.ReceiveLeadSeconds, config.ReceiveFollowSeconds)
        | _ -> struct (config.DribbleLeadSeconds, config.DribbleFollowSeconds)

    /// Evaluates the C1-smooth 3-phase foot trajectory offset around contact (`tau = (now - touch.Tick) * dt`, seconds):
    /// - Active touches (dribble/strike): pre-swing backswing -> positive impact velocity through the ball -> follow-through.
    /// - Receptions/traps: meet the ball -> cushion backward along incoming momentum (give-with-ball).
    /// - Sole traps/drags: adds a vertical clearance arc over the side of the ball on approach.
    /// Returns `struct (worldDisplacement, surfaceWeight)` where `displacement = 0` at `tau = 0` (exact contact).
    let phaseKinematics
        (config: BallInteractionConfig)
        (touch: BallTouch)
        (surface: TouchSurface)
        (tau: float32)
        (stature: float32)
        (touchDir: Vector3)
        : struct (Vector3 * float32) =
        let struct (lead, follow) = windows config touch.Family

        if tau <= -lead || tau >= follow then
            struct (Vector3.Zero, 0.0f)
        else
            let influence =
                if tau < 0.0f then
                    smoothstep (1.0f + tau / lead)
                else
                    1.0f - smoothstep (tau / follow)

            // Exact C1 polynomial: zero at entry/exit/impact, continuous slope = +1 at tau = 0.
            let c1Wave =
                if tau < 0.0f then
                    let u = 1.0f + tau / lead
                    lead * (u * u * u - u * u)
                else
                    let u = tau / follow
                    let oneMinus = 1.0f - u
                    follow * u * oneMinus * oneMinus

            let isReceive =
                touch.Family = MotionFamily.Reception || touch.Family = MotionFamily.Trap

            let dir, speed =
                if isReceive then
                    let inFlat = horizontal touch.Incoming
                    let inSpeed = inFlat.Length()

                    if inSpeed > 0.4f then
                        // Foot retreats WITH incoming momentum to cushion the ball.
                        let cushionSpeed =
                            Math.Clamp(
                                inSpeed * config.CushionSpeedRatio,
                                config.MinCushionSpeed,
                                config.MaxCushionSpeed
                            )

                        inFlat / inSpeed, cushionSpeed
                    else
                        -touchDir, config.MinCushionSpeed
                else
                    let outSpeed = (horizontal touch.Outgoing).Length()

                    let impactSpeed =
                        Math.Clamp(outSpeed * config.ImpactSpeedRatio, config.MinImpactSpeed, config.MaxImpactSpeed)

                    touchDir, impactSpeed

            // Horizontal backswing -> impact snap -> follow-through (or forward meet -> cushion back for receptions).
            let horiz = dir * (c1Wave * speed)

            // Subtle natural vertical arc: slight lift during follow-through of a push, or clearing the ball's side for Sole.
            let lift =
                match surface with
                | TouchSurface.Sole ->
                    if tau < 0.0f then
                        let u = 1.0f + tau / lead
                        // Arches smoothly up and over the ball's equator, arriving at 0 extra offset right at tau = 0.
                        config.SoleClearanceHeight
                        * stature
                        * MathF.Sin(MathF.PI * u)
                        * (1.0f - u * 0.35f)
                    else
                        let u = tau / follow
                        config.SoleClearanceHeight * 0.45f * stature * MathF.Sin(MathF.PI * u)
                | _ when not isReceive && tau > 0.0f ->
                    let u = tau / follow
                    let oneMinus = 1.0f - u

                    0.022f
                    * stature
                    * Math.Clamp(speed / 2.2f, 0.4f, 1.2f)
                    * (4.0f * u * oneMinus * oneMinus)
                | _ -> 0.0f

            struct (Vector3(horiz.X, lift, horiz.Z), influence)

    /// Shapes the foot's (sole normal, forward) in actor-local space to present the exact anatomical boot surface
    /// perpendicular to `touchDirLocal`. Always runs before `ConstraintSolve.limitAnkle`, guaranteeing legal ankles.
    let orientBoot
        (config: BallInteractionConfig)
        (surface: TouchSurface)
        (leftFoot: bool)
        (touchDirLocal: Vector3)
        (normal: Vector3)
        (forward: Vector3)
        (weight: float32)
        : struct (Vector3 * Vector3) =
        let w = clamp01 weight

        if w <= 1e-4f || surface = TouchSurface.Unspecified then
            struct (normal, forward)
        else
            let side = if leftFoot then 1.0f else -1.0f
            let dir = safeNormalize Vector3.UnitZ (horizontal touchDirLocal)
            let dirYaw = MathF.Atan2(dir.X, dir.Z)

            // Desired yaw, plantarflexion (+ = toes down), and inversion (+ = sole turns inward / outer edge drops).
            let struct (yawOffset, plantar, inversion) =
                match surface with
                | TouchSurface.Inside
                | TouchSurface.VolleyInside -> struct (side * config.InsideTurnOut, -config.InsideDorsiflex, -0.05f)
                | TouchSurface.Outside ->
                    struct (-side * config.OutsideTurnIn, config.OutsidePlantarflex, config.OutsideInversion)
                | TouchSurface.Instep
                | TouchSurface.VolleyInstep -> struct (side * 0.14f, config.InstepPlantarflex, 0.08f)
                | TouchSurface.Sole -> struct (side * 0.08f, -config.SoleDorsiflex, 0.0f)
                | TouchSurface.Heel -> struct (MathF.PI, 0.0f, 0.0f)
                | _ -> struct (0.0f, 0.0f, 0.0f)

            // Clamp absolute yaw against actor forward so the leg never twists backward unnaturally.
            let targetYaw = Math.Clamp(wrapAngle (dirYaw + yawOffset), -1.45f, 1.45f)
            let baseFwd = Vector3(MathF.Sin targetYaw, 0.0f, MathF.Cos targetYaw)
            let baseUp = Vector3.UnitY

            // Plantarflexion rotates +forward toward -Y around the foot's left axis (Up x Forward).
            let pitchAxis = safeNormalize Vector3.UnitX (Vector3.Cross(baseUp, baseFwd))
            let pitchQ = Quaternion.CreateFromAxisAngle(pitchAxis, plantar)
            let pitchedFwd = Vector3.Transform(baseFwd, pitchQ)
            let pitchedUp = Vector3.Transform(baseUp, pitchQ)

            // Inversion tilts the top of the foot outward (+X for left, -X for right) around the pitched forward axis.
            let rollQ = Quaternion.CreateFromAxisAngle(pitchedFwd, -side * inversion)
            let targetUp = Vector3.Normalize(Vector3.Transform(pitchedUp, rollQ))
            let targetFwd = Vector3.Normalize pitchedFwd

            let blendedUp = safeNormalize targetUp (Vector3.Lerp(normal, targetUp, w))
            let rawFwd = safeNormalize targetFwd (Vector3.Lerp(forward, targetFwd, w))

            let orthoFwd =
                safeNormalize targetFwd (rawFwd - blendedUp * Vector3.Dot(rawFwd, blendedUp))

            struct (blendedUp, orthoFwd)

    /// Knee pole lateral shift in actor-local space so hip and knee rotate organically with the presented boot surface.
    let kneePoleOffset (surface: TouchSurface) (leftFoot: bool) (stature: float32) (weight: float32) : Vector3 =
        let w = clamp01 weight

        if w <= 1e-4f then
            Vector3.Zero
        else
            let side = if leftFoot then 1.0f else -1.0f

            match surface with
            | TouchSurface.Inside
            | TouchSurface.VolleyInside -> Vector3(side * 0.22f * stature * w, 0.0f, -0.04f * stature * w)
            | TouchSurface.Outside -> Vector3(-side * 0.08f * stature * w, 0.0f, 0.04f * stature * w)
            | TouchSurface.Sole -> Vector3(side * 0.06f * stature * w, 0.06f * stature * w, 0.04f * stature * w)
            | _ -> Vector3.Zero

    let private turnLocal (local: RigLocalPose[]) node (rotation: Quaternion) =
        if node >= 0 && node < local.Length then
            local[node] <-
                { local[node] with
                    Rotation = Quaternion.Normalize(local[node].Rotation * rotation) }

    /// Lightweight additive whole-body synergy during dribbling, cuts, receptions and volleys:
    /// opens hips subtly toward the touch surface, counter-rotates the chest, lifts the opposite arm for balance,
    /// tilts the trunk on aerial volleys, and directs a brief pre-contact look down at the ball.
    let applyBodyCoupling
        (config: BallInteractionConfig)
        (rig: RigDefinition)
        (touch: BallTouch)
        (surface: TouchSurface)
        (tau: float32)
        (rootPosition: Vector3)
        (facing: float32)
        (share: float32)
        (local: RigLocalPose[])
        =
        let s = clamp01 share

        if s > 1e-4f then
            let struct (lead, follow) = windows config touch.Family

            if tau > -lead && tau < follow then
                let bell =
                    if tau < 0.0f then
                        smoothstep (1.0f + tau / lead)
                    else
                        1.0f - smoothstep (tau / follow)

                let w = bell * s
                let side = if touch.LeftFoot then 1.0f else -1.0f

                // 1. Hip opening & thoracic counter-rotation matching the boot surface.
                let hipSign =
                    match surface with
                    | TouchSurface.Inside
                    | TouchSurface.VolleyInside -> side
                    | TouchSurface.Outside -> -0.65f * side
                    | TouchSurface.Instep
                    | TouchSurface.VolleyInstep -> 0.55f * side
                    | _ -> 0.35f * side

                let hipYaw = hipSign * config.CouplingHipYaw * w
                let chestYaw = -hipSign * config.CouplingTorsoCounter * w
                turnLocal local rig.Pelvis (Quaternion.CreateFromAxisAngle(Vector3.UnitY, hipYaw))
                turnLocal local rig.Torso (Quaternion.CreateFromAxisAngle(Vector3.UnitY, chestYaw))

                // 2. Lateral trunk lean away from a high volley leg so raised strikes look athletic and balanced.
                let aerialFactor = clamp01 ((touch.Centre.Y - 0.28f) / 0.45f)

                if aerialFactor > 0.01f then
                    let tilt = -side * config.CouplingVolleyTilt * aerialFactor * w
                    turnLocal local rig.Pelvis (Quaternion.CreateFromAxisAngle(Vector3.UnitZ, tilt * 0.55f))
                    turnLocal local rig.Torso (Quaternion.CreateFromAxisAngle(Vector3.UnitZ, tilt * 0.45f))

                // 3. Opposite-arm counterbalance abduction (smooth lift of the opposite upper arm).
                let oppositeArm = if touch.LeftFoot then rig.RightArm else rig.LeftArm
                let armSide = -side
                let abduct = armSide * config.CouplingArmAbduct * (0.65f + 0.35f * aerialFactor) * w
                turnLocal local oppositeArm.Upper (Quaternion.CreateFromAxisAngle(Vector3.UnitZ, abduct))

                // 4. Anticipatory glance down at the ball (peaks just before contact, lifts back to the pitch after).
                let lookWindow =
                    if tau < -0.28f || tau > 0.16f then 0.0f
                    elif tau < -0.02f then smoothstep ((tau + 0.28f) / 0.26f)
                    else 1.0f - smoothstep ((tau + 0.02f) / 0.18f)

                if lookWindow > 1e-4f then
                    let ballLocal = MotionInput.localPoint rootPosition facing touch.Centre

                    let ahead =
                        max 0.25f (MathF.Sqrt(ballLocal.X * ballLocal.X + ballLocal.Z * ballLocal.Z))

                    let desiredPitch =
                        Math.Clamp(
                            MathF.Atan2(max 0.0f (1.45f - ballLocal.Y), ahead) * 0.36f,
                            0.0f,
                            config.CouplingHeadPitch
                        )

                    let pitch = desiredPitch * lookWindow * s
                    turnLocal local rig.Neck (Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch * 0.45f))
                    turnLocal local rig.Head (Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch * 0.55f))

    /// Clamped sub-tick delta between Core's tick-quantised ball center and the render frame's interpolated ball sphere,
    /// active right across contact so 60–144 Hz rendering keeps millimeter boot-to-ball contact without warp artifacts.
    let subTickBallDelta
        (config: BallInteractionConfig)
        (touch: BallTouch)
        (tau: float32)
        (renderedBall: Vector3 voption)
        : Vector3 =
        match renderedBall with
        | ValueNone -> Vector3.Zero
        | ValueSome liveBall ->
            let window = 0.055f
            let proximity = 1.0f - smoothstep (abs tau / window)

            if proximity <= 1e-4f then
                Vector3.Zero
            else
                let delta = liveBall - touch.Centre
                let len = delta.Length()

                if len < 1e-5f || len > 0.35f then
                    // Reject teleport / unrelated ball far from this touch.
                    Vector3.Zero
                else
                    let clamped = min len config.SubTickMaxCorrection
                    delta * (clamped / len * proximity)

    /// Prevents a swinging boot (toe tip to heel) from clipping inside the live rendered ball sphere during
    /// pre-swing, contact, or rapid follow-up transitions. Weighted by `(1 - ground)` so planted feet never slip.
    let preventBallPenetration
        (surface: TouchSurface)
        (stature: float32)
        (ground: float32)
        (soleTargetLocal: Vector3)
        (bootForwardLocal: Vector3)
        (bootNormalLocal: Vector3)
        (ballLocal: Vector3)
        : Vector3 =
        let free = clamp01 (1.0f - ground)

        if free <= 1e-3f then
            soleTargetLocal
        else
            let fwd = safeNormalize Vector3.UnitZ (horizontal bootForwardLocal)
            let up = safeNormalize Vector3.UnitY bootNormalLocal
            // Boot capsule along the sole center at mid-boot height (heel -0.06m to forefoot/toe +0.14m).
            let mid = soleTargetLocal + up * (0.045f * stature)
            let heel = mid - fwd * (0.06f * stature)
            let toe = mid + fwd * (0.14f * stature)
            let seg = toe - heel
            let segSq = seg.LengthSquared()

            let t =
                if segSq > 1e-6f then
                    clamp01 (Vector3.Dot(ballLocal - heel, seg) / segSq)
                else
                    0.5f

            let closest = heel + seg * t
            let diff = closest - ballLocal
            let dist = diff.Length()
            // Ball radius (0.11m) + boot toe-cap half-thickness (~0.022m) keeps the boot flush without clipping.
            let minClearance = ballRadiusM + 0.022f * stature

            if dist >= minClearance || dist > 0.35f then
                soleTargetLocal
            else
                let pen = (minClearance - dist) * free

                if surface = TouchSurface.Sole && closest.Y >= ballLocal.Y + 0.02f then
                    // Sole trap stays cleanly atop the ball crown.
                    soleTargetLocal + Vector3(0.0f, pen, 0.0f)
                else
                    let horizDiff = horizontal diff

                    let pushDir =
                        if horizDiff.LengthSquared() > 1e-6f then
                            Vector3.Normalize horizDiff
                        else
                            -fwd

                    soleTargetLocal + pushDir * pen
