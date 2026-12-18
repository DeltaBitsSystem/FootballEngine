namespace FootballEngine.Client.Animation

open System
open System.Numerics
open Fenix.Engine.Core

/// Critically damped per-actor biomechanical state: smoothed acceleration (for banking & COM drop),
/// inertial gaze (neck/head anticipation), and banking roll. Stored per actor in `Chain` / `PoseScratch`.
[<Struct>]
type BiomechanicsState =
    { LastTime: float32
      SmoothedAccel: Vector3
      AccelVel: Vector3
      GazeYaw: float32
      GazeYawVel: float32
      GazePitch: float32
      GazePitchVel: float32
      BankRoll: float32
      BankRollVel: float32 }

    static member Zero =
        { LastTime = -1.0f
          SmoothedAccel = Vector3.Zero
          AccelVel = Vector3.Zero
          GazeYaw = 0.0f
          GazeYawVel = 0.0f
          GazePitch = 0.0f
          GazePitchVel = 0.0f
          BankRoll = 0.0f
          BankRollVel = 0.0f }

/// Human biomechanical overlays applied on top of retargeted motion:
/// 1) Centripetal banking & longitudinal pitch + COM drop on sharp cuts and sprints.
/// 2) Critically damped inertial gaze (neck + head) for natural ball/pass anticipation.
/// 3) Arm counterbalance during turns and fatigue posture droop at low physical condition.
module MotionBiomechanics =

    let private accelDamping = SpringDamper.halfLifeToDamping 0.10f
    let private gazeDamping = SpringDamper.halfLifeToDamping 0.09f
    let private bankDamping = SpringDamper.halfLifeToDamping 0.11f

    let private isFiniteVec3 (v: Vector3) =
        Single.IsFinite v.X && Single.IsFinite v.Y && Single.IsFinite v.Z

    let private isFiniteState (s: BiomechanicsState) =
        Single.IsFinite s.LastTime
        && isFiniteVec3 s.SmoothedAccel
        && isFiniteVec3 s.AccelVel
        && Single.IsFinite s.GazeYaw
        && Single.IsFinite s.GazeYawVel
        && Single.IsFinite s.GazePitch
        && Single.IsFinite s.GazePitchVel
        && Single.IsFinite s.BankRoll
        && Single.IsFinite s.BankRollVel

    /// Advances `state` for `time` (in subticks) and layers locomotion banking, COM drop,
    /// inertial gaze, arm counterbalance, and fatigue posture onto `local`.
    let apply
        (config: AnimationConfig)
        (rig: RigDefinition)
        (plan: ActorPlan)
        (time: float32)
        (facing: float32)
        (upright: float32)
        (airborne: float32)
        (state: byref<BiomechanicsState>)
        (local: RigLocalPose[])
        =
        if not (isFiniteState state) || (state.LastTime >= 0.0f && time < state.LastTime) then
            state <- BiomechanicsState.Zero

        let dt =
            if state.LastTime < 0.0f then
                config.TickSeconds
            else
                Math.Clamp((time - state.LastTime) * config.TickSeconds, 0.0f, 0.10f)

        // Transform linear acceleration + centripetal turn acceleration (ω × v) into actor-local space (+Z forward, +X left).
        let speedVec = MotionInput.vector plan.Root.Velocity
        let omega = Vector3(0.0f, plan.Root.AngularVelocity, 0.0f)
        let centripetal = Vector3.Cross(omega, speedVec)
        let worldAccel = plan.Acceleration + centripetal

        let rawLocalAccel =
            Vector3.TransformNormal(worldAccel, Matrix4x4.CreateRotationY(-facing))

        let localAccel =
            if isFiniteVec3 rawLocalAccel then
                rawLocalAccel
            else
                Vector3.Zero

        let struct (nextAccel, nextAccelVel) =
            if dt > 1e-5f then
                SpringDamper.trackVec3 state.SmoothedAccel state.AccelVel localAccel accelDamping dt
            else
                struct (localAccel, Vector3.Zero)

        // Target banking roll into lateral/centripetal acceleration and pitch into sprint/braking.
        // Inactive during body overlays (falls, slides, tackles, dives) so authored contact physics stay exact.
        let active =
            if plan.Body.Active then
                0.0f
            else
                upright * (1.0f - airborne)

        let targetBank = Math.Clamp(-nextAccel.X * 0.036f, -0.26f, 0.26f) * active

        let struct (nextBank, nextBankVel) =
            if dt > 1e-5f then
                SpringDamper.trackScalar state.BankRoll state.BankRollVel targetBank bankDamping dt
            else
                struct (targetBank, 0.0f)

        let targetPitch = Math.Clamp(nextAccel.Z * 0.018f, -0.12f, 0.16f) * active

        // Fatigue posture: tired players (< 65% condition) carry subtle forward chest slump and shoulder droop.
        let fatigue = Math.Clamp((0.65f - plan.Root.Condition) / 0.65f, 0.0f, 1.0f) * active

        let fatiguePitch = fatigue * 0.075f
        let totalPitch = targetPitch + fatiguePitch

        // Apply torso banking roll + pitch + subtle twist into turn.
        let gazeX = if Single.IsFinite plan.Gaze.X then plan.Gaze.X else 0.0f
        let gazeY = if Single.IsFinite plan.Gaze.Y then plan.Gaze.Y else 0.0f
        let torsoYaw = Math.Clamp(gazeX * 0.18f, -0.22f, 0.22f) * active

        if abs nextBank > 1e-4f || abs totalPitch > 1e-4f || abs torsoYaw > 1e-4f then
            let torso = local[rig.Torso]

            local[rig.Torso] <-
                { torso with
                    Rotation =
                        Quaternion.Normalize(
                            torso.Rotation
                            * Quaternion.CreateFromYawPitchRoll(torsoYaw, totalPitch, nextBank)
                        ) }

        // Arm counterbalance during hard banking turns + subtle shoulder droop on fatigue.
        let armCounter = nextBank * 0.45f + fatigue * 0.05f

        if abs armCounter > 1e-4f then
            let leftArm = local[rig.LeftArm.Upper]
            let rightArm = local[rig.RightArm.Upper]

            local[rig.LeftArm.Upper] <-
                { leftArm with
                    Rotation =
                        Quaternion.Normalize(
                            leftArm.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, armCounter)
                        ) }

            local[rig.RightArm.Upper] <-
                { rightArm with
                    Rotation =
                        Quaternion.Normalize(
                            rightArm.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -armCounter)
                        ) }

        // Critically damped inertial gaze (neck takes NeckShare, head takes the remainder).
        let targetYaw = Math.Clamp(gazeX - torsoYaw, -config.MaxGazeYaw, config.MaxGazeYaw)

        let targetPitchGaze =
            Math.Clamp(gazeY - totalPitch, -config.MaxGazePitch, config.MaxGazePitch)

        let struct (gazeYaw, gazeYawVel) =
            if dt > 1e-5f then
                SpringDamper.trackScalar state.GazeYaw state.GazeYawVel targetYaw gazeDamping dt
            else
                struct (targetYaw, 0.0f)

        let struct (gazePitch, gazePitchVel) =
            if dt > 1e-5f then
                SpringDamper.trackScalar state.GazePitch state.GazePitchVel targetPitchGaze gazeDamping dt
            else
                struct (targetPitchGaze, 0.0f)

        let neckYaw =
            Math.Clamp(gazeYaw * config.NeckShare, -config.MaxNeckYaw, config.MaxNeckYaw)

        let neckPitch =
            Math.Clamp(gazePitch * config.NeckShare, -config.MaxNeckPitch, config.MaxNeckPitch)

        let neck = local[rig.Neck]

        local[rig.Neck] <-
            { neck with
                Rotation =
                    Quaternion.Normalize(neck.Rotation * Quaternion.CreateFromYawPitchRoll(neckYaw, neckPitch, 0.0f)) }

        let head = local[rig.Head]

        local[rig.Head] <-
            { head with
                Rotation =
                    Quaternion.Normalize(
                        head.Rotation
                        * Quaternion.CreateFromYawPitchRoll(gazeYaw - neckYaw, gazePitch - neckPitch, 0.0f)
                    ) }

        state <-
            { LastTime = time
              SmoothedAccel = nextAccel
              AccelVel = nextAccelVel
              GazeYaw = gazeYaw
              GazeYawVel = gazeYawVel
              GazePitch = gazePitch
              GazePitchVel = gazePitchVel
              BankRoll = nextBank
              BankRollVel = nextBankVel }
