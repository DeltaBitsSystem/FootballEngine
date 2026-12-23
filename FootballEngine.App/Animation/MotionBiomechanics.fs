namespace FootballEngine.Client.Animation

open System
open System.Numerics
open Fenix.Engine.Core

type PostureConfig =
    {
        /// Share of the inclination that would balance the body against its own acceleration, and the most it leans.
        LeanShare: float32
        MaxLean: float32
        LeanHalfLife: float32
        /// Share of the lean's sideways travel the feet take, away from the push.
        FeetShare: float32
        /// How far the hips sink into a lean, as a share of their height per square radian.
        LeanDrop: float32
        /// Share of the lean the neck takes back, so the eyes stay level.
        HeadLevel: float32
        /// Yaw (rad) the head turns alone before the shoulders follow, the share they take past it, and their most.
        HeadFreeYaw: float32
        /// Share of a look the neck takes; the head turns the rest.
        NeckShare: float32
        TorsoShare: float32
        MaxTorsoYaw: float32
        MaxHeadYaw: float32
        MaxHeadPitch: float32
        HeadHalfLife: float32
        TorsoHalfLife: float32
        /// Condition under which tiredness shows, and the chest slump (rad) of an exhausted player.
        TiredCondition: float32
        TiredSlump: float32
    }

module PostureConfig =
    let defaultConfig =
        {
          // The capture already leans with its own steady run; the rest of the balance is Core's starts, stops and cuts.
          LeanShare = 0.6f
          MaxLean = 0.28f
          LeanHalfLife = 0.09f
          // The middle of the body is a little over the hips, so the feet move about as far as the hips do.
          FeetShare = 0.5f
          // Knees bend into a cut: 5 cm at the deepest lean, which keeps the outside leg on the grass.
          LeanDrop = 0.7f
          HeadLevel = 0.6f
          HeadFreeYaw = 0.5f
          NeckShare = 0.45f
          TorsoShare = 0.45f
          MaxTorsoYaw = 0.55f
          // A neck turns about 70 degrees each way; the shoulders give the rest of a look behind.
          MaxHeadYaw = 1.2f
          MaxHeadPitch = 0.45f
          // A quick glance takes the head a quarter of a second, at 10 rad/s at most; the shoulders lag it.
          HeadHalfLife = 0.065f
          TorsoHalfLife = 0.11f
          TiredCondition = 0.65f
          TiredSlump = 0.075f }

    let validate (config: PostureConfig) =
        let values =
            [| config.LeanShare
               config.MaxLean
               config.LeanHalfLife
               config.FeetShare
               config.LeanDrop
               config.HeadLevel
               config.HeadFreeYaw
               config.NeckShare
               config.TorsoShare
               config.MaxTorsoYaw
               config.MaxHeadYaw
               config.MaxHeadPitch
               config.HeadHalfLife
               config.TorsoHalfLife
               config.TiredCondition
               config.TiredSlump |]

        if
            values |> Array.forall (fun value -> Single.IsFinite value && value > 0.0f)
            && config.LeanShare <= 1.0f
            && config.HeadLevel <= 1.0f
            && config.FeetShare <= 1.0f
            && config.TorsoShare <= 1.0f
            && config.MaxLean < MathF.PI / 4.0f
            && config.MaxHeadYaw < MathF.PI / 2.0f
        then
            Ok config
        else
            Error "posture limits must be positive, shares at most 1 and angles anatomical"

/// The weight and the attention of a body at a tick: how far it leans, in the world so that turning does not swing the
/// lean round with it, and where the head and the shoulders have got to on their way to the gaze.
[<Struct>]
type PostureState =
    {
        Lean: Vector3
        LeanVelocity: Vector3
        /// Head yaw and pitch, and shoulder yaw, relative to the body.
        Look: Vector3
        LookVelocity: Vector3
    }

    static member Zero =
        { Lean = Vector3.Zero
          LeanVelocity = Vector3.Zero
          Look = Vector3.Zero
          LookVelocity = Vector3.Zero }

module MotionBiomechanics =
    let private gravity = 9.81f

    let private finite (v: Vector3) =
        Single.IsFinite v.X && Single.IsFinite v.Y && Single.IsFinite v.Z

    /// One tick toward the lean that balances `acceleration` (world, m/s²) and toward `gaze` (yaw and pitch, rad).
    let advance (config: PostureConfig) dt (acceleration: Vector3) (gaze: Vector2) (state: PostureState) =
        let push =
            if finite acceleration then
                Vector3(acceleration.X, 0.0f, acceleration.Z)
            else
                Vector3.Zero

        let size = push.Length()

        let target =
            if size < 1e-4f then
                Vector3.Zero
            else
                push / size * min config.MaxLean (config.LeanShare * MathF.Atan(size / gravity))

        let struct (lean, leanVelocity) =
            SpringDamper.trackVec3
                state.Lean
                state.LeanVelocity
                target
                (SpringDamper.halfLifeToDamping config.LeanHalfLife)
                dt

        let yaw = if Single.IsFinite gaze.X then gaze.X else 0.0f
        let pitch = if Single.IsFinite gaze.Y then gaze.Y else 0.0f

        let torso =
            float32 (sign yaw)
            * min config.MaxTorsoYaw (config.TorsoShare * max 0.0f (abs yaw - config.HeadFreeYaw))

        let struct (torsoYaw, torsoVelocity) =
            SpringDamper.trackScalar
                state.Look.Z
                state.LookVelocity.Z
                torso
                (SpringDamper.halfLifeToDamping config.TorsoHalfLife)
                dt

        let damping = SpringDamper.halfLifeToDamping config.HeadHalfLife

        // The head aims with what the shoulders have not given yet, so it arrives first and eases back as they follow.
        let struct (headYaw, headVelocity) =
            SpringDamper.trackScalar
                state.Look.X
                state.LookVelocity.X
                (Math.Clamp(yaw - torsoYaw, -config.MaxHeadYaw, config.MaxHeadYaw))
                damping
                dt

        let struct (headPitch, pitchVelocity) =
            SpringDamper.trackScalar
                state.Look.Y
                state.LookVelocity.Y
                (Math.Clamp(pitch, -config.MaxHeadPitch, config.MaxHeadPitch))
                damping
                dt

        { Lean = lean
          LeanVelocity = leanVelocity
          Look = Vector3(headYaw, headPitch, torsoYaw)
          LookVelocity = Vector3(headVelocity, pitchVelocity, torsoVelocity) }

    let private smooth (dt: float32) (a: Vector3) (va: Vector3) (b: Vector3) (vb: Vector3) (u: float32) =
        let u2 = u * u
        let u3 = u2 * u

        a * (2.0f * u3 - 3.0f * u2 + 1.0f)
        + va * (dt * (u3 - 2.0f * u2 + u))
        + b * (3.0f * u2 - 2.0f * u3)
        + vb * (dt * (u3 - u2))

    /// The posture between two ticks. Each tick's speed belongs to both spans it joins: a head a metre and a half up
    /// shows the corner a straight line would leave at every tick.
    let between dt (a: PostureState) (b: PostureState) u =
        { b with
            Lean = smooth dt a.Lean a.LeanVelocity b.Lean b.LeanVelocity u
            Look = smooth dt a.Look a.LookVelocity b.Look b.LookVelocity u }

    let private turnBefore (local: RigLocalPose[]) node (rotation: Quaternion) =
        local[node] <-
            { local[node] with
                Rotation = Quaternion.Normalize(rotation * local[node].Rotation) }

    let private turnAfter (local: RigLocalPose[]) node (rotation: Quaternion) =
        local[node] <-
            { local[node] with
                Rotation = Quaternion.Normalize(local[node].Rotation * rotation) }

    // Height (m at standard stature) of standing hips, the arm the lean carries them on.
    let private hipHeight = 0.93f

    /// How far a lean takes the hips and the feet from where the capture has them, in the world. A body in balance turns
    /// about its middle: the feet go out as far as the rest goes in, and Core's root stays under its weight.
    let hips (config: PostureConfig) (stature: float32) (posture: PostureState) =
        posture.Lean * (hipHeight * stature * (1.0f - config.FeetShare))

    let counter (config: PostureConfig) (stature: float32) (posture: PostureState) =
        posture.Lean * (-hipHeight * stature * config.FeetShare)

    /// Layers a posture onto a captured pose. `share` is how much of it applies: a body falling, diving or in the air
    /// belongs to that motion.
    let apply
        (config: PostureConfig)
        (rig: RigDefinition)
        (condition: float32)
        (facing: float32)
        (share: float32)
        (posture: PostureState)
        (local: RigLocalPose[])
        =
        let look = posture.Look

        let lean =
            Vector3.TransformNormal(posture.Lean, Matrix4x4.CreateRotationY -facing) * share

        let angle = lean.Length()

        // The whole body tilts about the ground under it, as weight against a push does; the leg solve keeps the feet.
        if angle > 1e-4f then
            let axis = Vector3(lean.Z, 0.0f, -lean.X) / angle
            let tilt = Quaternion.CreateFromAxisAngle(axis, angle)

            let hips = local[rig.Pelvis].Translation
            let tilted = Vector3.Transform(hips, tilt)

            local[rig.Pelvis] <-
                { local[rig.Pelvis] with
                    Translation =
                        Vector3(
                            tilted.X - (tilted.X - hips.X) * config.FeetShare,
                            tilted.Y - config.LeanDrop * hips.Y * angle * angle,
                            tilted.Z - (tilted.Z - hips.Z) * config.FeetShare
                        ) }

            turnBefore local rig.Pelvis tilt
            turnBefore local rig.Neck (Quaternion.CreateFromAxisAngle(axis, -angle * config.HeadLevel))

        let slump =
            share
            * config.TiredSlump
            * Math.Clamp((config.TiredCondition - condition) / config.TiredCondition, 0.0f, 1.0f)

        turnAfter local rig.Torso (Quaternion.CreateFromYawPitchRoll(look.Z * share, slump, 0.0f))

        let pitch = look.Y - slump
        let neckYaw = look.X * config.NeckShare
        let neckPitch = pitch * config.NeckShare
        turnAfter local rig.Neck (Quaternion.CreateFromYawPitchRoll(neckYaw, neckPitch, 0.0f))
        turnAfter local rig.Head (Quaternion.CreateFromYawPitchRoll(look.X - neckYaw, pitch - neckPitch, 0.0f))
