namespace FootballEngine.Client.Animation

open FootballEngine

open System
open System.Numerics
open FootballEngine.Core.Match

type PoseScratch(rig: RigDefinition) =
    member val Local = Array.zeroCreate<RigLocalPose> rig.Bind.Length
    member val World = Array.create rig.Bind.Length Matrix4x4.Identity

module PoseEvaluation =
    let footTarget config time (foot: FootPlan) =
        if foot.Phase = SupportPhase.Support || foot.Phase = SupportPhase.ToeOff then
            foot.Anchor
        else
            let struct (position, _) = Trajectory.evaluate config.TickSeconds time foot.Segment in position

    let private orientFoot
        (config: AnimationConfig)
        time
        (rig: RigDefinition)
        (world: Matrix4x4[])
        leg
        (foot: FootPlan)
        =
        let pitch =
            if foot.Phase = SupportPhase.Swing || foot.Phase = SupportPhase.Landing then
                let duration = foot.Segment.Finish - foot.ReleaseAt

                let u =
                    Math.Clamp((MotionTime.value time - foot.ReleaseAt) / max 1e-5f duration, 0.0f, 1.0f)

                let lift = MathF.Sin(MathF.PI * u)
                config.FootSwingPitch * lift * lift
            else
                0.0f

        let rotation = Matrix4x4.CreateRotationX pitch

        ConstraintSolve.orient
            rig
            world
            leg
            (Vector3.TransformNormal(Vector3.UnitY, rotation))
            (Vector3.TransformNormal(Vector3.UnitZ, rotation))

    let private armTarget (config: AnimationConfig) speed (world: Matrix4x4[]) (arm: RigLimb) swing =
        let shoulder = world[arm.Upper].Translation
        let elbow = world[arm.Lower].Translation
        let wrist = world[arm.End].Translation
        let upper = Vector3.Distance(shoulder, elbow)
        let lower = Vector3.Distance(elbow, wrist)
        let blend = Math.Clamp(speed * config.ArmBendSpeed, 0.0f, 1.0f)
        let flex = config.ArmIdleFlex + (config.ArmRunFlex - config.ArmIdleFlex) * blend

        let swingAngle =
            Math.Clamp(swing * config.ArmSwing, -flex * config.ArmSwingFlexLimit, flex * config.ArmSwingFlexLimit)
        // Elbow flexion brings the forearm forward; centring both segments around vertical leaves running hands behind the hips.
        let upperAngle = min 0.0f (swingAngle - flex * 0.25f)
        let lowerAngle = upperAngle + flex

        shoulder
        + Vector3(
            0.0f,
            -upper * MathF.Cos(upperAngle) - lower * MathF.Cos(lowerAngle),
            upper * MathF.Sin(upperAngle) + lower * MathF.Sin(lowerAngle)
        )

    let internal orientHand (rig: RigDefinition) (world: Matrix4x4[]) (arm: RigLimb) inward =
        let elbow = world[arm.Lower].Translation
        let wrist = world[arm.End].Translation
        let direction = Vector3.Normalize(wrist - elbow)
        let normal = inward - direction * Vector3.Dot(inward, direction)
        // A palm aimed straight down the forearm has no sideways normal; the hand keeps its current roll instead.
        if normal.LengthSquared() > 1e-8f then
            ConstraintSolve.orient rig world arm (Vector3.Normalize normal) direction

    /// Both palms on the sides of the ball he holds out, across his shoulders.
    let internal holdBall (rig: RigDefinition) (world: Matrix4x4[]) actor (ball: Vector3) (radius: float32) =
        let across =
            world[rig.LeftArm.Upper].Translation - world[rig.RightArm.Upper].Translation

        let lateral = Vector3.Normalize(Vector3(across.X, 0.0f, across.Z))

        ConstraintSolve.limb (rig, world, actor, MotionEffector.LeftHand, rig.LeftArm, ball + lateral * radius)
        |> ignore

        ConstraintSolve.limb (rig, world, actor, MotionEffector.RightHand, rig.RightArm, ball - lateral * radius)
        |> ignore

        orientHand rig world rig.LeftArm (-lateral)
        orientHand rig world rig.RightArm lateral

    /// The arm on the side of the direction is held out straight along it, palm down.
    let internal pointArm (rig: RigDefinition) (world: Matrix4x4[]) actor (direction: Vector3) =
        let across =
            world[rig.LeftArm.Upper].Translation - world[rig.RightArm.Upper].Translation

        let struct (arm, effector) =
            if Vector3.Dot(direction, across) > 0.0f then
                struct (rig.LeftArm, MotionEffector.LeftHand)
            else
                struct (rig.RightArm, MotionEffector.RightHand)

        let shoulder = world[arm.Upper].Translation
        let elbow = world[arm.Lower].Translation

        let reach =
            Vector3.Distance(shoulder, elbow)
            + Vector3.Distance(elbow, world[arm.End].Translation)
        // Just short of full extension, so the two-bone solve keeps a defined elbow plane.
        let target = shoulder + Vector3.Normalize direction * reach * 0.97f
        ConstraintSolve.limb (rig, world, actor, effector, arm, target) |> ignore
        orientHand rig world arm (-Vector3.UnitY)

    let private smoothstep (u: float32) =
        let u = Math.Clamp(u, 0.0f, 1.0f)
        u * u * (3.0f - 2.0f * u)

    let private progress (start: float32) (finish: float32) (time: float32) =
        Math.Clamp((time - start) / max 1e-5f (finish - start), 0.0f, 1.0f)

    let internal throwFade (config: AnimationConfig) =
        config.HandBlendSeconds / config.TickSeconds

    let private throwHold (config: AnimationConfig) (hands: HandOverlay) =
        hands.Start + config.ThrowLoadingHold * (hands.Commit - hands.Start)

    /// Share of the throw in the arms: eases in over the loading, holds through release and follow-through, then
    /// eases out so the running swing takes the arms back.
    let internal throwMix (config: AnimationConfig) time (hands: HandOverlay) =
        let hold = throwHold config hands

        if not hands.Active || hands.IsKeeper || time < hands.Start then
            0.0f
        elif time < hold then
            smoothstep (progress hands.Start hold time)
        elif time <= hands.Finish then
            1.0f
        else
            1.0f - smoothstep (progress hands.Finish (hands.Finish + throwFade config) time)

    /// The chest carries the wind-up arch and then the forward drive; it is the same local channel the lean uses,
    /// so the rig needs no spine corrective for it.
    let internal throwTorsoPitch (config: AnimationConfig) time (hands: HandOverlay) =
        if not hands.Active || hands.IsKeeper || time < hands.Start then
            0.0f
        elif time <= hands.Commit then
            -config.ThrowLoadingArch * smoothstep (progress hands.Start hands.Commit time)
        elif time <= hands.Finish then
            let u = smoothstep (progress hands.Commit hands.Finish time)

            -config.ThrowLoadingArch
            + (config.ThrowLoadingArch + config.ThrowReleaseLean) * u
        else
            config.ThrowReleaseLean
            * (1.0f - smoothstep (progress hands.Finish (hands.Finish + throwFade config) time))

    /// Loading reaches the held ball at the hold, the release accelerates from it (ease-in) to the release point,
    /// and the follow-through eases out to the chest.
    let private throwCentre time (hands: HandOverlay) hold (release: Vector3) (holdPoint: Vector3) (follow: Vector3) =
        if time < hold then
            holdPoint
        elif time < hands.Commit then
            let u = progress hold hands.Commit time
            Vector3.Lerp(holdPoint, release, u * u)
        elif time < hands.Finish then
            Vector3.Lerp(release, follow, smoothstep (progress hands.Commit hands.Finish time))
        else
            follow

    // Blending from the procedural normal keeps the palm from snapping when the throw starts or ends.
    let private palm (ball: Vector3) (hand: Vector3) (procedural: Vector3) (mix: float32) =
        let toBall = ball - hand

        if toBall.LengthSquared() < 1e-8f then
            procedural
        else
            let blended = Vector3.Lerp(procedural, Vector3.Normalize toBall, mix)

            if blended.LengthSquared() < 1e-8f then
                procedural
            else
                blended

    let internal throwArms
        (config: AnimationConfig)
        time
        (hands: HandOverlay)
        (rig: RigDefinition)
        (world: Matrix4x4[])
        (ball: Vector3)
        (leftProcedural: Vector3)
        (rightProcedural: Vector3)
        (leftPalm: Vector3)
        (rightPalm: Vector3)
        =
        let mix = throwMix config time hands

        if mix = 0.0f then
            struct (leftProcedural, rightProcedural, leftPalm, rightPalm)
        else
            let head = world[rig.Head].Translation
            let chest = world[rig.Torso].Translation

            let across =
                world[rig.LeftArm.Upper].Translation - world[rig.RightArm.Upper].Translation

            let lateral = Vector3.Normalize(Vector3(across.X, 0.0f, across.Z))
            let up = Vector3.UnitY
            let forward = Vector3.UnitZ
            let hold = throwHold config hands
            let holdPoint = head + up * config.ThrowHoldUp - forward * config.ThrowHoldBack

            let release =
                head + up * config.ThrowReleaseUp + forward * config.ThrowReleaseForward

            let follow =
                chest + forward * config.ThrowFollowForward - up * config.ThrowFollowDown

            let centre = throwCentre time hands hold release holdPoint follow
            let spacing = lateral * config.ThrowHandSpacing
            let leftThrow = centre + spacing
            let rightThrow = centre - spacing

            struct (Vector3.Lerp(leftProcedural, leftThrow, mix),
                    Vector3.Lerp(rightProcedural, rightThrow, mix),
                    palm ball leftThrow leftPalm mix,
                    palm ball rightThrow rightPalm mix)

    /// Hand point of the arm's socket, the same point the arm solve drives to its target.
    let internal handPoint (world: Matrix4x4[]) (arm: RigLimb) =
        Vector3.Transform(arm.Socket, world[arm.End])

    /// Palm normal of the solved hand in its current pose.
    let internal palmNormal (world: Matrix4x4[]) (arm: RigLimb) =
        Vector3.TransformNormal(arm.SocketNormal, world[arm.End])

    /// Overrides both arms of a throw-in on a solved pose: the arms are solved to the throw targets and the hands
    /// oriented toward the ball. Callers apply it after the legs and before the correctives.
    let internal solveHands
        (config: AnimationConfig)
        time
        (hands: HandOverlay)
        (rig: RigDefinition)
        (world: Matrix4x4[])
        (actor: PlayerId)
        (ball: Vector3)
        (leftProcedural: Vector3)
        (rightProcedural: Vector3)
        (leftPalm: Vector3)
        (rightPalm: Vector3)
        =
        let struct (leftTarget, rightTarget, leftNormal, rightNormal) =
            throwArms config time hands rig world ball leftProcedural rightProcedural leftPalm rightPalm

        ConstraintSolve.limb (rig, world, actor, MotionEffector.LeftHand, rig.LeftArm, leftTarget)
        |> ignore

        ConstraintSolve.limb (rig, world, actor, MotionEffector.RightHand, rig.RightArm, rightTarget)
        |> ignore

        orientHand rig world rig.LeftArm leftNormal
        orientHand rig world rig.RightArm rightNormal

    /// Applies a chest pitch to a solved world pose. The chest is re-posed exactly as a local rotation would be,
    /// and its subtree moves by the change in the chest matrix, so no node is solved twice.
    let internal pitchChest (rig: RigDefinition) (world: Matrix4x4[]) (local: RigLocalPose[]) (pitch: float32) =
        let chest = rig.Torso
        let torso = local[chest]

        let rotated =
            Quaternion.Normalize(torso.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch))

        let parent =
            if rig.Parents[chest] < 0 then
                Matrix4x4.Identity
            else
                world[rig.Parents[chest]]

        let after =
            Matrix4x4.CreateFromQuaternion(rotated)
            * Matrix4x4.CreateTranslation(torso.Translation)
            * parent

        let mutable inverse = Matrix4x4.Identity
        Matrix4x4.Invert(world[chest], &inverse) |> ignore
        let delta = inverse * after

        for node = chest to rig.DescendantEnds[chest] do
            world[node] <- world[node] * delta

    let footTaskTarget config time (foot: FootPlan) (overlay: FootOverlay) =
        if overlay.Active && MotionTime.value time <= overlay.Recovery.Finish then
            let struct (position, _) =
                TaskPlanner.overlayPoint config (MotionTime.value time) overlay

            position
        else
            footTarget config (MotionTime.value time) foot

    let taskSocket config time (overlay: FootOverlay) (leg: RigLimb) stature =
        let mix =
            if overlay.Active && MotionTime.value time <= overlay.Recovery.Finish then
                let struct (value, _) =
                    TaskPlanner.socketState config.TickSeconds (MotionTime.value time) overlay in

                value
            else
                0.0f

        Vector3.Lerp(leg.Socket, leg.BallSocket, mix) * stature

    /// How far the pelvis must drop for the leg to reach `target` with `slack` of its length to spare.
    let requiredPelvisDrop (world: Matrix4x4[]) (leg: RigLimb) target slack =
        let hip = world[leg.Upper].Translation
        let knee = world[leg.Lower].Translation
        let ankle = world[leg.End].Translation
        let targetAnkle = target - Vector3.TransformNormal(leg.Socket, world[leg.End])
        let length = Vector3.Distance(hip, knee) + Vector3.Distance(knee, ankle) - slack

        let horizontal =
            Vector2(targetAnkle.X - hip.X, targetAnkle.Z - hip.Z).LengthSquared()

        let verticalReach = MathF.Sqrt(max 0.0f (length * length - horizontal))
        max 0.0f (hip.Y - targetAnkle.Y - verticalReach)

    let evaluateInto
        (
            config,
            rig: RigDefinition,
            plan: ActorPlan,
            time: MotionTime,
            rootPosition,
            facing,
            scratch: PoseScratch,
            palette: Matrix4x4[],
            offset
        ) =
        BodyPose.initialize config rig plan scratch.Local

        BodyFall.applyLocal
            config
            rig
            plan.Body
            (MotionTime.value time)
            (plan.Root.Morphology.Height / 1.8f)
            scratch.Local

        let torsoPitch = throwTorsoPitch config (MotionTime.value time) plan.Hands

        if torsoPitch <> 0.0f then
            let torso = scratch.Local[rig.Torso]

            scratch.Local[rig.Torso] <-
                { torso with
                    Rotation =
                        Quaternion.Normalize(torso.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitX, torsoPitch)) }

        for node = 0 to rig.Bind.Length - 1 do
            let pose = scratch.Local[node]

            let matrix =
                Matrix4x4.CreateFromQuaternion(pose.Rotation)
                * Matrix4x4.CreateTranslation(pose.Translation)

            scratch.World[node] <-
                if rig.Parents[node] < 0 then
                    matrix
                else
                    matrix * scratch.World[rig.Parents[node]]

        let stature = plan.Root.Morphology.Height / 1.8f

        let leftLeg =
            { rig.LeftLeg with
                Socket = taskSocket config time plan.LeftOverlay rig.LeftLeg stature }

        let rightLeg =
            { rig.RightLeg with
                Socket = taskSocket config time plan.RightOverlay rig.RightLeg stature }

        let leftAim =
            MotionInput.localPoint rootPosition facing (footTaskTarget config time plan.Left plan.LeftOverlay)

        let rightAim =
            MotionInput.localPoint rootPosition facing (footTaskTarget config time plan.Right plan.RightOverlay)

        let left =
            BodyFall.footGoal config (MotionTime.value time) plan.Body leftLeg scratch.World leftAim

        let right =
            BodyFall.footGoal config (MotionTime.value time) plan.Body rightLeg scratch.World rightAim

        let left =
            BodyFall.slideFoot config (MotionTime.value time) plan.Body facing rig scratch.World 0 left

        let leftLeg =
            { leftLeg with
                Pole = BodyFall.slidePole config (MotionTime.value time) plan.Body rig scratch.World 0 leftLeg.Pole }

        let rightLeg =
            { rightLeg with
                Pole = BodyFall.slidePole config (MotionTime.value time) plan.Body rig scratch.World 1 rightLeg.Pole }

        let right =
            BodyFall.slideFoot config (MotionTime.value time) plan.Body facing rig scratch.World 1 right
        // Fix socket orientation before solving its point, then restore it after chain rotations.
        orientFoot config time rig scratch.World leftLeg plan.Left
        orientFoot config time rig scratch.World rightLeg plan.Right

        let pelvisDrop =
            max
                (min
                    (config.PelvisMaxDrop * stature)
                    (max
                        (requiredPelvisDrop scratch.World leftLeg left 0.0f)
                        (requiredPelvisDrop scratch.World rightLeg right 0.0f)))
                (max
                    (BodyFall.crouchDrop config (MotionTime.value time) plan.Body * stature)
                    (BodyFall.slideDrop config (MotionTime.value time) plan.Body rig scratch.World left right stature))

        if pelvisDrop > 0.0f then
            let offset = Matrix4x4.CreateTranslation(0.0f, -pelvisDrop, 0.0f)

            for node = rig.Pelvis to rig.DescendantEnds[rig.Pelvis] do
                scratch.World[node] <- scratch.World[node] * offset

        let leftResidual =
            ConstraintSolve.limb (rig, scratch.World, plan.Root.Actor, MotionEffector.LeftFoot, leftLeg, left)

        let rightResidual =
            ConstraintSolve.limb (rig, scratch.World, plan.Root.Actor, MotionEffector.RightFoot, rightLeg, right)

        orientFoot config time rig scratch.World leftLeg plan.Left
        orientFoot config time rig scratch.World rightLeg plan.Right
        // The topple comes after the legs are solved: the feet are not planted during a fall, so the solve sees the
        // upright body it was posed for, and the arms below are placed on the toppled body.
        BodyFall.applyTopple config rig plan.Body (MotionTime.value time) facing scratch.World

        let speed = Vector3(plan.Root.Velocity.X, plan.Root.Velocity.Y, 0.0f).Length()
        let stride = left.Z - right.Z
        let leftProcedural = armTarget config speed scratch.World rig.LeftArm (-stride)
        let rightProcedural = armTarget config speed scratch.World rig.RightArm stride

        let struct (leftFallen, rightFallen) =
            BodyFall.armTargets
                config
                (MotionTime.value time)
                plan.Body
                facing
                rig
                scratch.World
                leftProcedural
                rightProcedural

        let struct (leftFallen, rightFallen) =
            match
                BodyFall.keeperHands
                    config
                    (MotionTime.value time)
                    plan.Hands
                    rig
                    scratch.World
                    (MotionInput.localPoint rootPosition facing plan.Hands.Ball)
            with
            | ValueSome(struct (leftGoal, rightGoal, weight)) ->
                struct (Vector3.Lerp(leftFallen, leftGoal, weight), Vector3.Lerp(rightFallen, rightGoal, weight))
            | ValueNone ->
                match BodyFall.braceArm config (MotionTime.value time) plan.Body facing rig scratch.World with
                | ValueSome(struct (_, MotionEffector.LeftHand, goal, weight)) ->
                    struct (Vector3.Lerp(leftFallen, goal, weight), rightFallen)
                | ValueSome(struct (_, _, goal, weight)) -> struct (leftFallen, Vector3.Lerp(rightFallen, goal, weight))
                | ValueNone -> struct (leftFallen, rightFallen)

        solveHands
            config
            (MotionTime.value time)
            plan.Hands
            rig
            scratch.World
            plan.Root.Actor
            (MotionInput.localPoint rootPosition facing plan.Hands.Ball)
            leftFallen
            rightFallen
            (-Vector3.UnitX)
            Vector3.UnitX

        BodyFall.clampPitch config rig plan.Body (MotionTime.value time) scratch.World

        ConstraintSolve.correctives rig scratch.World
        BodyFall.applyStagger config rig plan.Body (MotionTime.value time) facing scratch.World
        BodyFall.applyLean config rig plan.Body (MotionTime.value time) facing scratch.World

        match BodyFall.slideHand config (MotionTime.value time) plan.Body facing rig scratch.World with
        | ValueSome(struct (arm, effector, goal, weight)) ->
            BodyFall.solveArmBlended rig scratch.World plan.Root.Actor effector arm goal weight
        | ValueNone -> ()

        for joint = 0 to rig.JointNodes.Length - 1 do
            palette[offset + joint] <-
                rig.InverseBind[joint]
                * Matrix4x4.CreateScale(stature)
                * scratch.World[rig.JointNodes[joint]]

        struct (leftResidual, rightResidual)
