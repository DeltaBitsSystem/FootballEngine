namespace FootballEngine.Client.Animation

open System
open System.Numerics
open Fenix.Engine.Core
open FootballEngine.Core.Match

/// How far a player is into holding another one off. Directions are in the world.
[<Struct>]
type BraceState =
    {
        Weight: float32
        Rate: float32
        /// Where the other player is, and the eased direction the body answers to.
        Goal: Vector3
        Toward: Vector3
        TowardRate: Vector3
        Left: bool
        /// Seconds the arm stays out without another contact.
        Hold: float32
    }

    static member None =
        { Weight = 0.0f
          Rate = 0.0f
          Goal = Vector3.UnitZ
          Toward = Vector3.UnitZ
          TowardRate = Vector3.Zero
          Left = true
          Hold = 0.0f }

/// Whole-body fall and stagger. Everything happens in the actor-local frame, where the actor stands at the origin
/// facing +Z, The topple is a rigid motion of the solved skeleton about the
/// toes or heels, so the body falls the same way whatever pose it started from.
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
        let getUpSeconds =
            if body.Kind = BodyKind.Dive then
                config.DiveGetUpSeconds
            else
                config.FallGetUpSeconds

        let riseStart = max body.Ground (body.Finish - getUpSeconds / config.TickSeconds)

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
        let isDive = within body BodyKind.Dive time

        let lying: GetUpPose =
            if isDive then
                { Pitch = config.DivePitch
                  Hip = config.DiveHipFlex
                  Knee = config.DiveKneeFlex }
            else
                { Pitch =
                    if body.Prone then
                        config.FallPronePitch
                    else
                        config.FallSupinePitch
                  Hip = config.FallHipFlex
                  Knee = config.FallKneeFlex }

        if not (within body BodyKind.Fall time || isDive) then
            upright
        else
            let ground =
                if isDive then
                    let ramp = config.ContactRampSeconds / config.TickSeconds
                    min (max body.Ground (body.Start + ramp)) (body.Finish - 1.0f)
                else
                    body.Ground

            if time < ground then
                let u = progress body.Start ground time

                if isDive then
                    // A keeper launches smoothly toward the shot, extending the body without pinning hands to the pitch.
                    let w = smoothstep u

                    { Rest = w
                      Hip = lying.Hip * w
                      Knee = lying.Knee * w
                      Pitch = lying.Pitch * w
                      Snap = 0.0f
                      Hands = 0.0f }
                else
                    // The topple accelerates from rest, so the body starts to go at the contact; the knees buckle first.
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

                let held (pose: GetUpPose) rest hands snap =
                    { Rest = rest
                      Hip = pose.Hip
                      Knee = pose.Knee
                      Pitch = pose.Pitch
                      Snap = snap
                      Hands = hands }

                if r < 0.0f then
                    held lying 1.0f (if isDive then 0.0f else 1.0f) 0.0f
                elif r < config.FallPushUpShare then
                    let u = span 0.0f config.FallPushUpShare
                    // Ease Snap and Hands in during the push-up so a diving keeper never teleports onto the pitch.
                    let hands = if isDive then u else 1.0f
                    let snap = if isDive then u else 1.0f
                    held (toward lying first u) 1.0f hands snap
                elif r < config.FallTuckShare then
                    held (toward first second (span config.FallPushUpShare config.FallTuckShare)) 1.0f 1.0f 1.0f
                elif r < config.FallCrouchShare then
                    let u = span config.FallTuckShare config.FallCrouchShare
                    // The hands leave the pitch as the weight comes over the feet.
                    held (toward second crouch u) 1.0f (1.0f - u) 1.0f
                else
                    let u = span config.FallCrouchShare 1.0f
                    let rest = 1.0f - u

                    let standing: GetUpPose =
                        { Pitch = 0.0f
                          Hip = 0.0f
                          Knee = 0.0f }

                    held (toward crouch standing u) rest 0.0f rest

    /// Share of the fall in the body, from 0 upright to 1 lying or getting up; it falls to 0 as he stands.
    let fallWeight (config: AnimationConfig) (time: float32) (body: BodyOverlay) = (stage config time body).Rest

    /// Share of the pitch-support hands during a fall or get-up, 0 while a diving keeper is reaching for the ball.
    let handWeight (config: AnimationConfig) (time: float32) (body: BodyOverlay) = (stage config time body).Hands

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

    /// Share of airborne knee tuck in [0, 1] when a jumping player's root is off the pitch.
    let airborneWeight (rootHeight: float32) =
        if rootHeight <= 0.03f then
            0.0f
        else
            smoothstep ((rootHeight - 0.03f) / 0.32f)

    /// While airborne from a jump, fold hips and knees slightly so the legs tuck athletically instead of dangling.
    let applyAirborne (rig: RigDefinition) (rootHeight: float32) (local: RigLocalPose[]) =
        let w = airborneWeight rootHeight

        if w > 0.0f then
            flexLeg local rig.LeftLeg (0.24f * w) (0.48f * w)
            flexLeg local rig.RightLeg (0.24f * w) (0.48f * w)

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

            // Asin(chest.X) matches Atan2 in the forward hemisphere and stays continuous when the push passes behind
            // the actor, avoiding the +-pi branch cut that snapped a diving keeper's yaw by 2 * FallYawLimit in one frame.
            let turn =
                Math.Clamp(MathF.Asin(Math.Clamp(chest.X, -1.0f, 1.0f)), -config.FallYawLimit, config.FallYawLimit)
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

    /// How much of a body contact or tackle is in the body: it builds up to the contact, over at least the ramp, and
    /// eases back through the recovery, so the player leans in or goes down, meets the other body or the ball, and
    /// comes back to his run. A contact announced late peaks just after it lands rather than popping into place.
    let contactWeight (config: AnimationConfig) (time: float32) (body: BodyOverlay) =
        if not (within body BodyKind.Lunge time || within body BodyKind.Slide time) then
            0.0f
        else
            let ramp = config.ContactRampSeconds / config.TickSeconds
            let peak = min (max body.Ground (body.Start + ramp)) (body.Finish - 1.0f)

            // A slider stays down while Core holds him on the ground and only rises over the get-up at its end.
            let release =
                if body.Kind = BodyKind.Slide then
                    max peak (body.Finish - config.SlideGetUpSeconds / config.TickSeconds)
                else
                    peak

            if time < peak then
                smoothstep (progress body.Start peak time)
            elif time < release then
                1.0f
            else
                1.0f - smoothstep (progress release body.Finish time)

    /// Hip drop of a body contact, tackle or jump landing, in metres at standard stature. The feet stay on their
    /// targets, so the solve bends the knees under the lowered hips.
    let crouchDrop (config: AnimationConfig) (time: float32) (body: BodyOverlay) =
        if within body BodyKind.Landing time then
            let u = progress body.Start body.Finish time
            MathF.Sin(MathF.PI * u) * config.LandingDrop
        else
            let weight = contactWeight config time body

            if weight <= 0.0f then
                0.0f
            else
                match body.Kind with
                | BodyKind.Lunge -> weight * config.LungeDrop
                | _ -> 0.0f

    /// Hip drop of a slide, in the units of the solve: as low as the leading leg needs to arrive nearly straight on
    /// its target, never lower than SlideDrop. A ball far ahead takes the hips all the way down; one at the feet
    /// barely lowers them, since a folded leg could not reach it.
    let slideDrop
        (config: AnimationConfig)
        (time: float32)
        (body: BodyOverlay)
        (rig: RigDefinition)
        (world: Matrix4x4[])
        (leftTarget: Vector3)
        (rightTarget: Vector3)
        (stature: float32)
        =
        let weight = contactWeight config time body

        if weight <= 0.0f || body.Kind <> BodyKind.Slide then
            0.0f
        else
            let struct (leg, target) =
                if body.RightLeads then
                    struct (rig.RightLeg, rightTarget)
                else
                    struct (rig.LeftLeg, leftTarget)

            let hip = world[leg.Upper].Translation
            let knee = world[leg.Lower].Translation
            let ankle = world[leg.End].Translation

            let reach =
                (Vector3.Distance(hip, knee) + Vector3.Distance(knee, ankle))
                * config.SlideLegExtension

            let across = Vector2(target.X - hip.X, target.Z - hip.Z).LengthSquared()
            let height = hip.Y - target.Y
            let wanted = height - MathF.Sqrt(max 0.0f (reach * reach - across))
            weight * Math.Clamp(wanted, 0.0f, config.SlideDrop * stature)

    /// Holding another player off, one tick on. Core tells of each contact on its own, two or three a second while the
    /// ball is shielded; to the body they are one: the arm goes out ahead of the first and comes in after the last.
    let advanceBrace
        (config: AnimationConfig)
        (dt: float32)
        (facing: float32)
        (contact: Vector3 voption)
        (state: BraceState)
        =
        let hold =
            match contact with
            | ValueSome _ -> config.BraceHoldSeconds
            | ValueNone -> max 0.0f (state.Hold - dt)

        let free = state.Weight < 0.02f

        let toward =
            match contact with
            | ValueSome toward when free -> toward
            | ValueSome toward -> state.Goal + (toward - state.Goal) * min 1.0f (dt / config.ContactRampSeconds)
            | ValueNone -> state.Goal

        // Positive when the other player is on the left.
        let side = toward.X * MathF.Cos facing - toward.Z * MathF.Sin facing
        let left = if free then side >= 0.0f else state.Left

        // Once he has gone round to the other side the arm comes in before the other one goes out.
        let crossed = (if left then side else -side) < -0.35f
        let goal = if hold > 0.0f && not crossed then 1.0f else 0.0f
        let damping = SpringDamper.halfLifeToDamping (0.3f * config.ContactRampSeconds)

        let struct (gap, rate) =
            SpringDamper.decayVec3
                (Vector3(state.Weight - goal, 0.0f, 0.0f))
                (Vector3(state.Rate, 0.0f, 0.0f))
                damping
                dt

        let struct (turn, turnRate) =
            if free then
                struct (Vector3.Zero, Vector3.Zero)
            else
                SpringDamper.decayVec3 (state.Toward - toward) state.TowardRate damping dt

        { Weight = Math.Clamp(goal + gap.X, 0.0f, 1.0f)
          Rate = rate.X
          Goal = toward
          Toward = toward + turn
          TowardRate = turnRate
          Left = left
          Hold = hold }

    let braceBetween (a: BraceState) (b: BraceState) (u: float32) =
        { b with
            Weight = a.Weight + (b.Weight - a.Weight) * u
            Toward = Vector3.Lerp(a.Toward, b.Toward, u) }

    let private braceToward (facing: float32) (state: BraceState) =
        let local = Vector3.TransformNormal(state.Toward, Matrix4x4.CreateRotationY -facing)

        if local.LengthSquared() > 1e-6f then
            Vector3.Normalize local
        else
            Vector3.UnitZ

    /// The arm on the other player's side goes out toward him, forearm across, to hold him off. Returns the arm, its
    /// effector and the hand's goal.
    let braceArm
        (config: AnimationConfig)
        (facing: float32)
        (rig: RigDefinition)
        (world: Matrix4x4[])
        (state: BraceState)
        =
        let struct (arm, effector) =
            if state.Left then
                struct (rig.LeftArm, MotionEffector.LeftHand)
            else
                struct (rig.RightArm, MotionEffector.RightHand)

        struct (arm,
                effector,
                world[arm.Upper].Translation + braceToward facing state * config.BraceArmReach
                - Vector3.UnitY * config.BraceHandDrop)

    /// The chest leans into the other player and turns that shoulder to him.
    let applyBrace
        (config: AnimationConfig)
        (facing: float32)
        (rig: RigDefinition)
        (world: Matrix4x4[])
        (state: BraceState)
        =
        if state.Weight > 0.0f then
            let toward = braceToward facing state

            let across =
                world[rig.LeftLeg.Upper].Translation - world[rig.RightLeg.Upper].Translation

            let across = Vector3(across.X, 0.0f, across.Z)

            let side =
                if across.LengthSquared() > 1e-8f then
                    Vector3.Normalize across
                else
                    Vector3.UnitX

            let near = if state.Left then side else -side
            let angle = MathF.Atan2(Vector3.Cross(near, toward).Y, Vector3.Dot(near, toward))
            let twist = Math.Clamp(angle, -config.BraceTwist, config.BraceTwist) * state.Weight
            let axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, toward))
            let chest = world[rig.Torso].Translation

            let motion =
                Matrix4x4.CreateTranslation -chest
                * Matrix4x4.CreateFromQuaternion(
                    Quaternion.CreateFromAxisAngle(Vector3.UnitY, twist)
                    * Quaternion.CreateFromAxisAngle(axis, config.BracePitch * state.Weight)
                )
                * Matrix4x4.CreateTranslation chest

            for node = rig.Torso to rig.DescendantEnds[rig.Torso] do
                world[node] <- world[node] * motion

    /// The trailing foot of a slide folds in under its hip while the leading one keeps its target on the ball.
    /// Foot 0 is the left. Targets are in the actor-local frame of the solve.
    let slideFoot
        (config: AnimationConfig)
        (time: float32)
        (body: BodyOverlay)
        (facing: float32)
        (rig: RigDefinition)
        (world: Matrix4x4[])
        (foot: int)
        (target: Vector3)
        =
        let weight = contactWeight config time body
        let trailing = if body.RightLeads then 0 else 1

        if weight <= 0.0f || body.Kind <> BodyKind.Slide || foot <> trailing then
            target
        else
            let toward = localPush body facing
            let leg = if foot = 0 then rig.LeftLeg else rig.RightLeg
            let hip = world[leg.Upper].Translation
            let tuck = Vector3(hip.X, target.Y, hip.Z) - toward * config.SlideTuckBack
            Vector3.Lerp(target, tuck, weight)

    /// The trailing knee of a slide folds outward, the shin on its side under the thigh; bent forward like a stride
    /// it would go through the pitch under the lowered hips. Returns the knee pole for the solve of leg `foot`.
    let slidePole
        (config: AnimationConfig)
        (time: float32)
        (body: BodyOverlay)
        (rig: RigDefinition)
        (world: Matrix4x4[])
        (foot: int)
        (pole: Vector3)
        =
        let weight = contactWeight config time body
        let trailing = if body.RightLeads then 0 else 1

        if weight <= 0.0f || body.Kind <> BodyKind.Slide || foot <> trailing then
            pole
        else
            let leg = if foot = 0 then rig.LeftLeg else rig.RightLeg
            let lateral = world[leg.Upper].Translation - world[rig.Pelvis].Translation
            let outward = Vector3(lateral.X, 0.0f, lateral.Z)

            if outward.LengthSquared() < 1e-8f || pole.LengthSquared() < 1e-8f then
                pole
            else
                let turned = Vector3.Lerp(Vector3.Normalize pole, Vector3.Normalize outward, weight)

                if turned.LengthSquared() < 1e-8f then
                    pole
                else
                    Vector3.Normalize turned * pole.Length()

    /// The trailing hand of a slide props the body on the pitch a little behind its shoulder. Solved after the lean,
    /// on the final chest. Returns the arm, its effector, the hand's goal and the slide's weight.
    let slideHand
        (config: AnimationConfig)
        (time: float32)
        (body: BodyOverlay)
        (facing: float32)
        (rig: RigDefinition)
        (world: Matrix4x4[])
        =
        let weight = contactWeight config time body

        if weight <= 0.0f || body.Kind <> BodyKind.Slide then
            ValueNone
        else
            let toward = localPush body facing

            let struct (arm, effector) =
                if body.RightLeads then
                    struct (rig.LeftArm, MotionEffector.LeftHand)
                else
                    struct (rig.RightArm, MotionEffector.RightHand)

            let shoulder = world[arm.Upper].Translation

            let goal =
                Vector3(shoulder.X, config.FallHandFloor, shoulder.Z)
                - toward * config.SlideHandBack

            ValueSome(struct (arm, effector, goal, weight))

    /// Both hands of a goalkeeper reaching for a save or gather. Returns the left and right glove targets in actor-local
    /// space and the blend weight; fades out before a diving keeper enters his get-up so the hands can push off the pitch.
    let keeperHands
        (config: AnimationConfig)
        (time: float32)
        (hands: HandOverlay)
        (rig: RigDefinition)
        (world: Matrix4x4[])
        (ballLocal: Vector3)
        =
        if not hands.Active || not hands.IsKeeper || time < hands.Start then
            ValueNone
        else
            let fade = config.HandBlendSeconds / config.TickSeconds
            let ramp = config.ContactRampSeconds / config.TickSeconds
            let endAt = hands.Finish
            let releaseAt = max hands.Start (endAt - fade)

            if time > endAt then
                ValueNone
            else
                let reachPeak = min releaseAt (max hands.Commit (hands.Start + ramp))

                let weight =
                    if time < reachPeak then
                        smoothstep (progress hands.Start reachPeak time)
                    elif time <= releaseAt then
                        1.0f
                    else
                        1.0f - smoothstep (progress releaseAt endAt time)

                if weight <= 0.0f then
                    ValueNone
                else
                    let across =
                        world[rig.LeftArm.Upper].Translation - world[rig.RightArm.Upper].Translation

                    let lateral =
                        if across.LengthSquared() > 1e-8f then
                            Vector3.Normalize across
                        else
                            Vector3.UnitX

                    let offset = lateral * config.KeeperHandSpacing
                    ValueSome(struct (ballLocal + offset, ballLocal - offset, weight))

    /// The chest leans into the contact, and for a body contact turns so the near shoulder leads; a slider leans
    /// back away from the ball; a header arches back on approach and snaps forward into the ball at contact.
    /// Only the torso subtree moves, after the legs are solved, so the feet stay where the solve planted them.
    let applyLean
        (config: AnimationConfig)
        (rig: RigDefinition)
        (body: BodyOverlay)
        (time: float32)
        (facing: float32)
        (world: Matrix4x4[])
        =
        if within body BodyKind.Header time then
            let toward = localPush body facing
            let chest = world[rig.Torso].Translation
            let axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, toward))

            let pitch =
                if time < body.Ground then
                    -config.HeaderCockPitch * smoothstep (progress body.Start body.Ground time)
                else
                    let snapEnd = body.Ground + (body.Finish - body.Ground) * 0.35f

                    if time < snapEnd then
                        let u = smoothstep (progress body.Ground snapEnd time)

                        -config.HeaderCockPitch
                        + (config.HeaderCockPitch + config.HeaderStrikePitch) * u
                    else
                        config.HeaderStrikePitch
                        * (1.0f - smoothstep (progress snapEnd body.Finish time))

            if abs pitch > 1e-5f then
                let rotation = Quaternion.CreateFromAxisAngle(axis, pitch)

                let motion =
                    Matrix4x4.CreateTranslation(-chest)
                    * Matrix4x4.CreateFromQuaternion rotation
                    * Matrix4x4.CreateTranslation chest

                for node = rig.Torso to rig.DescendantEnds[rig.Torso] do
                    world[node] <- world[node] * motion
        else
            let weight = contactWeight config time body

            if weight > 0.0f then
                let toward = localPush body facing
                let chest = world[rig.Torso].Translation
                let axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, toward))

                let pitch =
                    match body.Kind with
                    | BodyKind.Lunge -> config.LungePitch * weight
                    | _ -> -config.SlidePitch * weight

                let rotation = Quaternion.CreateFromAxisAngle(axis, pitch)

                let motion =
                    Matrix4x4.CreateTranslation(-chest)
                    * Matrix4x4.CreateFromQuaternion rotation
                    * Matrix4x4.CreateTranslation chest

                for node = rig.Torso to rig.DescendantEnds[rig.Torso] do
                    world[node] <- world[node] * motion

    /// Runs a solve on an arm and keeps `weight` of it over the arm as it was. Blending the solved joints, not the goal,
    /// keeps the elbow continuous as a contact fades: a two-bone solve onto the hand's own point still turns the
    /// elbow to its pole, and stopping it would snap the arm back to the capture.
    let blendArm (rig: RigDefinition) (world: Matrix4x4[]) (arm: RigLimb) (weight: float32) (solve: unit -> unit) =
        if weight >= 1.0f then
            solve ()
        elif weight > 0.0f then
            let first = arm.Upper
            let count = rig.DescendantEnds[arm.Upper] - first + 1
            let saved = System.Buffers.ArrayPool<Matrix4x4>.Shared.Rent count

            try
                Array.blit world first saved 0 count
                solve ()

                for index = 0 to count - 1 do
                    let mutable s0 = Vector3.Zero
                    let mutable r0 = Quaternion.Identity
                    let mutable t0 = Vector3.Zero
                    let mutable s1 = Vector3.Zero
                    let mutable r1 = Quaternion.Identity
                    let mutable t1 = Vector3.Zero

                    if
                        Matrix4x4.Decompose(saved[index], &s0, &r0, &t0)
                        && Matrix4x4.Decompose(world[first + index], &s1, &r1, &t1)
                    then
                        world[first + index] <-
                            Matrix4x4.CreateScale(Vector3.Lerp(s0, s1, weight))
                            * Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(r0, r1, weight))
                            * Matrix4x4.CreateTranslation(Vector3.Lerp(t0, t1, weight))
            finally
                System.Buffers.ArrayPool<Matrix4x4>.Shared.Return saved

    let solveArmBlended
        (rig: RigDefinition)
        (world: Matrix4x4[])
        actor
        (effector: MotionEffector)
        (arm: RigLimb)
        (goal: Vector3)
        (weight: float32)
        =
        blendArm rig world arm weight (fun () ->
            ConstraintSolve.limb (rig, world, actor, effector, arm, goal) |> ignore)
