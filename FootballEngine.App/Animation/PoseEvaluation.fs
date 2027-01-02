namespace FootballEngine.Client.Animation

open FootballEngine

open System
open System.Numerics
open FootballEngine.Core.Match

type PoseScratch(rig: RigDefinition) =
    member val Local = Array.zeroCreate<RigLocalPose> rig.Bind.Length
    member val World = Array.create rig.Bind.Length Matrix4x4.Identity

module PoseEvaluation =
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

    /// Where a goalkeeper keeps a caught ball: against his chest, whichever way he is lying or getting up, and never
    /// under the grass.
    let internal keepPoint (rig: RigDefinition) (world: Matrix4x4[]) (radius: float32) =
        let left = world[rig.LeftArm.Upper].Translation
        let right = world[rig.RightArm.Upper].Translation
        let shoulders = 0.5f * (left + right)
        let up = Vector3.Normalize(shoulders - world[rig.Pelvis].Translation)
        let forward = Vector3.Normalize(Vector3.Cross(left - right, up))
        let point = shoulders - up * 0.2f + forward * (0.17f + radius)
        Vector3(point.X, max (radius + 0.02f) point.Y, point.Z)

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

            // The ball is lifted in front of the body: straight from the hip to the head the hands pass through the
            // shoulders, where the elbows have no side to bend to and flip.
            let lift (from: Vector3) (target: Vector3) (side: Vector3) =
                let front = chest + forward * config.ThrowLiftForward + side
                let early = Vector3.Lerp(from, front, mix)
                Vector3.Lerp(early, Vector3.Lerp(front, target, mix), mix)

            struct (lift leftProcedural leftThrow spacing,
                    lift rightProcedural rightThrow -spacing,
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

        // Elbows out, square to the plane the hands travel in, so the bend never lines up with the reach.
        let elbowsOut (arm: RigLimb) =
            let across =
                world[rig.LeftArm.Upper].Translation - world[rig.RightArm.Upper].Translation

            let outward = if arm.Upper = rig.LeftArm.Upper then across else -across

            { arm with
                Pole = Vector3.Normalize(Vector3(outward.X, 0.0f, outward.Z)) + Vector3.UnitZ * 0.5f }

        // The elbows leave the capture for the throw's own bend over the first of the raise.
        let weight = min 1.0f (throwMix config time hands / 0.6f)

        BodyFall.blendArm rig world rig.LeftArm weight (fun () ->
            ConstraintSolve.limb (rig, world, actor, MotionEffector.LeftHand, elbowsOut rig.LeftArm, leftTarget)
            |> ignore

            orientHand rig world rig.LeftArm leftNormal)

        BodyFall.blendArm rig world rig.RightArm weight (fun () ->
            ConstraintSolve.limb (rig, world, actor, MotionEffector.RightHand, elbowsOut rig.RightArm, rightTarget)
            |> ignore

            orientHand rig world rig.RightArm rightNormal)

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
