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

    /// Progress through the get-up in [0, 1], or -1 before it. The rise cannot start before the body has landed.
    let private rise (config: AnimationConfig) (time: float32) (body: BodyOverlay) =
        let riseStart =
            max body.Ground (body.Finish - config.FallGetUpSeconds / config.TickSeconds)

        if time < riseStart then
            -1.0f
        else
            progress riseStart body.Finish time

    let private lerp (a: float32) (b: float32) (u: float32) = a + (b - a) * u

    [<Struct>]
    type private Held =
        { Rest: float32
          Hip: float32
          Knee: float32
          Pitch: float32
          Snap: float32
          Hands: float32 }

    let private upright =
        { Rest = 0.0f
          Hip = 0.0f
          Knee = 0.0f
          Pitch = 0.0f
          Snap = 0.0f
          Hands = 0.0f }

    let private toward (a: GetUpPose) (b: GetUpPose) (u: float32) : GetUpPose =
        { Pitch = lerp a.Pitch b.Pitch u
          Hip = lerp a.Hip b.Hip u
          Knee = lerp a.Knee b.Knee u }

    /// How the body is held at a time: Rest is the share of the clip replaced by the lying body, Hip and Knee the
    /// leg flexion, Pitch the signed topple angle (positive toward the push), Snap how firmly the body is set down
    /// on the pitch and Hands how firmly the hands are placed on it. A player gets up the way he would on a pitch:
    /// prone he pushes up on straight arms and draws his knees under him, supine he sits up on his hands and draws
    /// his feet in, and both rise out of a crouch over the feet, so the body never lifts off the pitch as a plank.
    let private stage (config: AnimationConfig) (time: float32) (body: BodyOverlay) =
        let lying: GetUpPose =
            { Pitch =
                if body.Prone then
                    config.FallPronePitch
                else
                    config.FallSupinePitch
              Hip = config.FallHipFlex
              Knee = config.FallKneeFlex }

        if not (within body BodyKind.Fall time) then
            upright
        elif time < body.Ground then
            // The topple accelerates from rest, so the body starts to go at the contact; the knees buckle first.
            let u = progress body.Start body.Ground time
            let w = u * u
            let buckle = min 1.0f (w / config.FallLegBuckleShare)

            { Rest = w
              Hip = lying.Hip * buckle
              Knee = lying.Knee * buckle
              Pitch = lying.Pitch * w
              Snap = 0.0f
              Hands = w }
        else
            let r = rise config time body

            let first, second =
                if body.Prone then
                    config.FallPushUpPose, config.FallKneelPose
                else
                    config.FallSitUpPose, config.FallSitTuckPose

            // Prone he leans on toward the push over his feet; supine he rocks forward against it onto them.
            let crouch =
                if body.Prone then
                    config.FallCrouchPose
                else
                    { config.FallCrouchPose with
                        Pitch = -config.FallCrouchPose.Pitch }

            let span (a: float32) (b: float32) = smoothstep ((r - a) / (b - a))

            let held (pose: GetUpPose) rest hands =
                { Rest = rest
                  Hip = pose.Hip
                  Knee = pose.Knee
                  Pitch = pose.Pitch
                  Snap = rest
                  Hands = hands }

            if r < 0.0f then
                { held lying 1.0f 1.0f with
                    Snap = 0.0f }
            elif r < config.FallPushUpShare then
                held (toward lying first (span 0.0f config.FallPushUpShare)) 1.0f 1.0f
            elif r < config.FallTuckShare then
                held (toward first second (span config.FallPushUpShare config.FallTuckShare)) 1.0f 1.0f
            elif r < config.FallCrouchShare then
                let u = span config.FallTuckShare config.FallCrouchShare
                // The hands leave the pitch as the weight comes over the feet.
                held (toward second crouch u) 1.0f (1.0f - u)
            else
                let u = span config.FallCrouchShare 1.0f
                let rest = 1.0f - u

                let standing: GetUpPose =
                    { Pitch = 0.0f
                      Hip = 0.0f
                      Knee = 0.0f }

                held (toward crouch standing u) rest 0.0f

    /// Share of the fall in the body, from 0 upright to 1 lying or getting up; it falls to 0 as he stands.
    let fallWeight (config: AnimationConfig) (time: float32) (body: BodyOverlay) = (stage config time body).Rest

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

    let private flexLeg (local: RigLocalPose[]) (leg: RigLimb) hip knee =
        bend local leg.Upper (-hip)
        bend local leg.Lower knee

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
        let held = stage config time body
        let weight = held.Rest

        if weight > 0.0f then
            for node = 0 to local.Length - 1 do
                let rest = rig.Bind[node]

                local[node] <-
                    { local[node] with
                        Translation = Vector3.Lerp(local[node].Translation, rest.Translation * stature, weight)
                        Rotation = Quaternion.Slerp(local[node].Rotation, rest.Rotation, weight) }

            flexLeg local rig.LeftLeg held.Hip held.Knee
            flexLeg local rig.RightLeg held.Hip held.Knee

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

    /// The skinned body hangs from the pelvis; the nodes above it (the armature root at the actor's ground point)
    /// carry no mesh, and measuring the pitch from them would hold the body up off it by the legs' fold.
    let private isBody (rig: RigDefinition) (node: int) =
        node >= rig.Pelvis && node <= rig.DescendantEnds[rig.Pelvis]

    /// Arm targets for the fall, blended from the given targets. They are set on the toppled body, so a prone hand
    /// lands on the pitch ahead of the shoulder instead of being carried through it by the topple. Through the get-up
    /// the hands carry the body: under the shoulders for a push-up, behind the hips to sit up, and on the pitch ahead
    /// of the feet in the crouch, until he stands and the clip takes the arms back.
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
        let held = stage config time body
        let weight = held.Hands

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

            let push = localPush body facing
            let r = rise config time body

            let goal (arm: RigLimb) (side: Vector3) =
                let shoulder = world[arm.Upper].Translation

                // Prone hands reach along the toppled front, which is the push; supine hands spread sideways.
                let lying =
                    if body.Prone then
                        shoulder + push * config.FallArmReach
                    else
                        shoulder + side * config.FallArmSpread

                // Getting up the hands bear the weight: prone under the shoulders, supine behind the hips, beside
                // the body so the arms are not crossed under it.
                let support =
                    if body.Prone then
                        shoulder + push * config.FallSupportReach
                    else
                        shoulder + side * (config.FallArmSpread * 0.4f) + push * config.FallSitUpBack

                let landing =
                    if r < 0.0f then
                        lying
                    else
                        Vector3.Lerp(lying, support, smoothstep (r / config.FallPushUpShare))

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
        let held = stage config time body
        let weight = held.Rest
        let pitch = held.Pitch
        let snap = held.Snap

        if weight > 0.0f then
            let push = localPush body facing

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
            let clamp = smoothstep (abs pitch / config.FallClampAngle)
            let mutable lowest = Single.MaxValue

            for node = 0 to world.Length - 1 do
                if isBody rig node && not (isArm rig node) then
                    lowest <- min lowest world[node].Translation.Y

            // Getting up, the body is also set down: the folded legs and the lesser pitch would otherwise hold it
            // above the pitch, rising before it had pushed itself up.
            let offset =
                if lowest < 0.0f then
                    -lowest * max clamp snap
                else
                    -lowest * snap

            if offset <> 0.0f then
                let lift = Matrix4x4.CreateTranslation(0.0f, offset, 0.0f)

                for node = 0 to world.Length - 1 do
                    world[node] <- world[node] * lift

    /// Final clamp after the arms are placed: an elbow that the solve drops below the pitch lifts the whole body by
    /// that depth, so no node is ever under the pitch.
    let clampPitch
        (config: AnimationConfig)
        (rig: RigDefinition)
        (body: BodyOverlay)
        (time: float32)
        (world: Matrix4x4[])
        =
        let held = stage config time body
        let angle = held.Pitch

        if held.Rest > 0.0f then
            let clamp = max held.Snap (smoothstep (abs angle / config.FallClampAngle))
            let mutable lowest = Single.MaxValue

            // Getting up the arms are braced against the pitch, and lifting the body for an elbow folded through it
            // would raise him off his hands, the levitation the staged rise exists to remove.
            for node = 0 to world.Length - 1 do
                if isBody rig node && (held.Snap <= 0.0f || not (isArm rig node)) then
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
