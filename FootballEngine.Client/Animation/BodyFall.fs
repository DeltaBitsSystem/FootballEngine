namespace FootballEngine.Client.Animation

open System
open System.Numerics
open FootballEngine.Core.Match

/// Whole-body fall and stagger. Everything happens in the actor-local frame, where the actor stands at the origin
/// facing +Z, so both pose paths share one body. The topple is a rigid motion of the solved skeleton about the
/// toes or heels, so the body falls the same way whichever matcher or procedural pose it started from.
module BodyFall =
    let private smoothstep (u: float32) =
        let u = Math.Clamp(u, 0.0f, 1.0f)
        u * u * (3.0f - 2.0f * u)

    let private progress (start: float32) (finish: float32) (time: float32) =
        Math.Clamp((time - start) / max 1e-5f (finish - start), 0.0f, 1.0f)

    let private within (body: BodyOverlay) (kind: BodyKind) (time: float32) =
        body.Active && body.Kind = kind && time >= body.Start && time <= body.Finish

    /// Share of the fall in the body, from 0 upright to 1 lying. The topple accelerates from rest, so the body
    /// starts to go at the contact; it lies still until the get-up; the rise eases it back to the clip.
    let fallWeight (config: AnimationConfig) (time: float32) (body: BodyOverlay) =
        if not (within body BodyKind.Fall time) then
            0.0f
        elif time < body.Ground then
            let u = progress body.Start body.Ground time
            u * u
        else
            let riseStart = body.Finish - config.FallGetUpSeconds / config.TickSeconds

            if time < riseStart then
                1.0f
            else
                1.0f - smoothstep (progress riseStart body.Finish time)

    /// A stagger is one lean against the push: it peaks mid-interval and returns the chest upright.
    let staggerWeight (time: float32) (body: BodyOverlay) =
        if not (within body BodyKind.Stagger time) then
            0.0f
        else
            MathF.Sin(MathF.PI * progress body.Start body.Finish time)

    /// Unit horizontal push in the actor-local frame.
    let private localPush (body: BodyOverlay) (facing: float32) =
        let push =
            Vector3.TransformNormal(
                Vector3(body.Direction.X, 0.0f, body.Direction.Y),
                Matrix4x4.CreateRotationY(-facing)
            )

        Vector3.Normalize(Vector3(push.X, 0.0f, push.Z))

    let private bend (local: RigLocalPose[]) (node: int) (angle: float32) =
        let pose = local[node]

        local[node] <-
            { pose with
                Rotation = Quaternion.Normalize(pose.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle)) }

    let private flexLeg (config: AnimationConfig) (local: RigLocalPose[]) (leg: RigLimb) buckle =
        bend local leg.Upper (-config.FallHipFlex * buckle)
        bend local leg.Lower (config.FallKneeFlex * buckle)

    /// The fall replaces the running pose with the rest pose as it takes hold, so a lying body does not keep
    /// running under the clip. Hips and knees then fold in the local pose, before forward kinematics.
    let applyLocal
        (config: AnimationConfig)
        (rig: RigDefinition)
        (body: BodyOverlay)
        (time: float32)
        (stature: float32)
        (local: RigLocalPose[])
        =
        let weight = fallWeight config time body

        if weight > 0.0f then
            for node = 0 to local.Length - 1 do
                let rest = rig.Bind[node]

                local[node] <-
                    { local[node] with
                        Translation = Vector3.Lerp(local[node].Translation, rest.Translation * stature, weight)
                        Rotation = Quaternion.Slerp(local[node].Rotation, rest.Rotation, weight) }

            // Knees buckle in the first part of the topple, before the body has tipped far enough to fall.
            let buckle = min 1.0f (weight / config.FallLegBuckleShare)
            flexLeg config local rig.LeftLeg buckle
            flexLeg config local rig.RightLeg buckle

    /// Where a leg's ankle socket sits in the solved pose. The caller passes the leg with its socket already
    /// resolved, exactly as the solver will see it.
    let footPoint (leg: RigLimb) (world: Matrix4x4[]) =
        let ankle = world[leg.End]
        ankle.Translation + Vector3.TransformNormal(leg.Socket, ankle)

    /// Foot IK is off while the body falls and lies: the target is pulled to the foot's own pose, so the solve
    /// leaves the leg where the fall put it and the blend restores the planted target without a pop.
    let footGoal
        (config: AnimationConfig)
        (time: float32)
        (body: BodyOverlay)
        (leg: RigLimb)
        (world: Matrix4x4[])
        (target: Vector3)
        =
        let weight = fallWeight config time body

        if weight > 0.0f then
            Vector3.Lerp(target, footPoint leg world, weight)
        else
            target

    let private isArm (rig: RigDefinition) (node: int) =
        (node >= rig.LeftArm.Upper && node <= rig.DescendantEnds[rig.LeftArm.Upper])
        || (node >= rig.RightArm.Upper && node <= rig.DescendantEnds[rig.RightArm.Upper])

    /// Arm targets for the fall, blended from the given targets. They are set on the toppled body, so a prone hand
    /// lands on the pitch ahead of the shoulder instead of being carried through it by the topple.
    let armTargets
        (config: AnimationConfig)
        (time: float32)
        (body: BodyOverlay)
        (facing: float32)
        (rig: RigDefinition)
        (world: Matrix4x4[])
        (leftCurrent: Vector3)
        (rightCurrent: Vector3)
        =
        let weight = fallWeight config time body

        if weight <= 0.0f then
            struct (leftCurrent, rightCurrent)
        else
            let across =
                world[rig.LeftArm.Upper].Translation - world[rig.RightArm.Upper].Translation

            let horizontal = Vector3(across.X, 0.0f, across.Z)

            let lateral =
                if horizontal.LengthSquared() > 1e-8f then
                    Vector3.Normalize horizontal
                else
                    Vector3.UnitX

            // Prone hands reach along the toppled front, which is the push; supine hands spread sideways.
            let reach =
                if body.Prone then
                    localPush body facing * config.FallArmReach
                else
                    Vector3.Zero

            let goal (arm: RigLimb) (side: Vector3) =
                let shoulder = world[arm.Upper].Translation

                let landing =
                    if body.Prone then
                        shoulder + reach
                    else
                        shoulder + side * config.FallArmSpread

                Vector3(landing.X, config.FallHandFloor, landing.Z)

            let leftGoal = goal rig.LeftArm lateral
            let rightGoal = goal rig.RightArm (-lateral)

            struct (Vector3.Lerp(leftCurrent, leftGoal, weight), Vector3.Lerp(rightCurrent, rightGoal, weight))

    /// Topples the solved skeleton: the body turns toward the push by at most the yaw limit, then rotates about the
    /// horizontal axis through the root's ground point. The pivot cannot be ahead of the head: a pivot in front of
    /// it would make the head rise before it fell. The toes, which the rotation drives into the pitch, are lifted
    /// clear here. The arms are left out of the lift because they are placed on the pitch afterwards.
    let applyTopple
        (config: AnimationConfig)
        (rig: RigDefinition)
        (body: BodyOverlay)
        (time: float32)
        (facing: float32)
        (world: Matrix4x4[])
        =
        let weight = fallWeight config time body

        if weight > 0.0f then
            let push = localPush body facing

            let pitch =
                (if body.Prone then
                     config.FallPronePitch
                 else
                     config.FallSupinePitch)
                * weight

            let axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, push))
            let tilt = Quaternion.CreateFromAxisAngle(axis, pitch)
            // The chest faces the push when prone and away from it when supine; the turn follows that chest.
            let chest = if body.Prone then push else -push

            let turn =
                Math.Clamp(MathF.Atan2(chest.X, chest.Z), -config.FallYawLimit, config.FallYawLimit)
                * weight

            let pivot =
                if body.Prone then
                    Vector3.Zero
                else
                    -push * config.FallSupinePivotBack

            let motion =
                Matrix4x4.CreateTranslation(-pivot)
                * Matrix4x4.CreateRotationY turn
                * Matrix4x4.CreateFromQuaternion tilt
                * Matrix4x4.CreateTranslation pivot

            for node = 0 to world.Length - 1 do
                world[node] <- world[node] * motion

            // The clamp ramps in with the topple so the first subticks of the fall move the head down, not the feet up.
            let clamp = smoothstep (pitch / config.FallClampAngle)
            let mutable lowest = Single.MaxValue

            for node = 0 to world.Length - 1 do
                if not (isArm rig node) then
                    lowest <- min lowest world[node].Translation.Y

            if lowest < 0.0f then
                let lift = Matrix4x4.CreateTranslation(0.0f, -lowest * clamp, 0.0f)

                for node = 0 to world.Length - 1 do
                    world[node] <- world[node] * lift

    /// Final clamp after the arms are placed: an elbow that the solve drops below the pitch lifts the whole body by
    /// that depth, so no node is ever under the pitch.
    let clampPitch (config: AnimationConfig) (body: BodyOverlay) (time: float32) (world: Matrix4x4[]) =
        let weight = fallWeight config time body

        if weight > 0.0f then
            let angle =
                (if body.Prone then
                     config.FallPronePitch
                 else
                     config.FallSupinePitch)
                * weight

            let clamp = smoothstep (angle / config.FallClampAngle)
            let mutable lowest = Single.MaxValue

            for node = 0 to world.Length - 1 do
                lowest <- min lowest world[node].Translation.Y

            if lowest < 0.0f then
                let lift = Matrix4x4.CreateTranslation(0.0f, -lowest * clamp, 0.0f)

                for node = 0 to world.Length - 1 do
                    world[node] <- world[node] * lift

    /// The chest leans against the push and comes back; only the torso subtree moves, so the legs stay as matched.
    let applyStagger
        (config: AnimationConfig)
        (rig: RigDefinition)
        (body: BodyOverlay)
        (time: float32)
        (facing: float32)
        (world: Matrix4x4[])
        =
        let weight = staggerWeight time body

        if weight > 0.0f then
            let push = localPush body facing
            let chest = world[rig.Torso].Translation
            let axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, push))
            let lean = Quaternion.CreateFromAxisAngle(axis, -config.StaggerPitch * weight)

            let motion =
                Matrix4x4.CreateTranslation(-chest)
                * Matrix4x4.CreateFromQuaternion lean
                * Matrix4x4.CreateTranslation chest

            for node = rig.Torso to rig.DescendantEnds[rig.Torso] do
                world[node] <- world[node] * motion
