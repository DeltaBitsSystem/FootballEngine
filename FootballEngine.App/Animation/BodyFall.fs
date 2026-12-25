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

/// What the viewer adds to the pose for a contact: a stagger, an arm held out, a tackle's lean, a slide, a landing.
/// Everything happens in the actor-local frame, where the actor stands at the origin facing +Z.
module BodyFall =
    let private smoothstep (u: float32) =
        let u = Math.Clamp(u, 0.0f, 1.0f)
        u * u * (3.0f - 2.0f * u)

    let private progress (start: float32) (finish: float32) (time: float32) =
        Math.Clamp((time - start) / max 1e-5f (finish - start), 0.0f, 1.0f)

    let private within (body: BodyOverlay) (kind: BodyKind) (time: float32) =
        body.Active && body.Kind = kind && time >= body.Start && time <= body.Finish

    let private lerp (a: float32) (b: float32) (u: float32) = a + (b - a) * u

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

    /// Where a leg's ankle socket sits in the solved pose. The caller passes the leg with its socket already
    /// resolved, exactly as the solver will see it.
    let footPoint (leg: RigLimb) (world: Matrix4x4[]) =
        let ankle = world[leg.End]
        ankle.Translation + Vector3.TransformNormal(leg.Socket, ankle)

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
