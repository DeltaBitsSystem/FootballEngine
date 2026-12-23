namespace FootballEngine.Client.Animation

open System
open System.Numerics
open FootballEngine.Core.Match

/// One ankle as the bind defines it: the foot's rest turn against the shin, and three orthonormal shin-local axes a
/// turn away from that rest is measured about. Each axis is signed so a positive turn is plantar flexion, toe-out and
/// inversion on either leg. KneeHinge is the knee's hinge in the same shin-local frame: the shin bone's own roll about
/// its length is whatever the leg solve left, so the ankle is measured against the knee's plane instead.
[<Struct>]
type AnkleFrame =
    { Rest: Quaternion
      Hinge: Vector3
      Twist: Vector3
      Roll: Vector3
      KneeHinge: Vector3 }

module ConstraintSolve =
    let internal between (a: Vector3) (b: Vector3) =
        if a.LengthSquared() < 1e-10f || b.LengthSquared() < 1e-10f then
            Quaternion.Identity
        else
            let a = Vector3.Normalize a
            let b = Vector3.Normalize b
            let dot = Math.Clamp(Vector3.Dot(a, b), -1.0f, 1.0f)

            if dot > 0.99999f then
                Quaternion.Identity
            elif dot < -0.99999f then
                let axis = if abs a.X < 0.9f then Vector3.UnitX else Vector3.UnitZ
                Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(a, axis)), MathF.PI)
            else
                Quaternion.Normalize(Quaternion(Vector3.Cross(a, b), 1.0f + dot))

    let private rotate (rig: RigDefinition) (world: Matrix4x4[]) node rotation =
        let pivot = world[node].Translation

        let delta =
            Matrix4x4.CreateTranslation(-pivot)
            * Matrix4x4.CreateFromQuaternion(rotation)
            * Matrix4x4.CreateTranslation(pivot)

        for descendant = node to rig.DescendantEnds[node] do
            world[descendant] <- world[descendant] * delta

    let private bendFrame (upper: Vector3) (normal: Vector3) =
        let longitudinal = Vector3.Normalize upper
        let hinge = Vector3.Normalize normal
        let transverse = Vector3.Normalize(Vector3.Cross(hinge, longitudinal))

        Matrix4x4(
            hinge.X,
            hinge.Y,
            hinge.Z,
            0.0f,
            longitudinal.X,
            longitudinal.Y,
            longitudinal.Z,
            0.0f,
            transverse.X,
            transverse.Y,
            transverse.Z,
            0.0f,
            0.0f,
            0.0f,
            0.0f,
            1.0f
        )

    let limb (rig: RigDefinition, world: Matrix4x4[], actor, effector, chain: RigLimb, target) =
        let hip = world[chain.Upper].Translation
        let knee = world[chain.Lower].Translation
        let endPoint = world[chain.End].Translation
        let socket = Vector3.TransformNormal(chain.Socket, world[chain.End])
        let desiredEnd = target - socket
        let delta = desiredEnd - hip
        let upper = Vector3.Distance(hip, knee)
        let lower = Vector3.Distance(knee, endPoint)

        if delta.LengthSquared() < 1e-10f || upper < 1e-5f || lower < 1e-5f then
            ValueSome(JointLimit(actor, chain.Upper, 0.0f))
        else
            let requested = delta.Length()

            let minimum =
                MathF.Sqrt(
                    max
                        1e-8f
                        (upper * upper
                         + lower * lower
                         + 2.0f * upper * lower * MathF.Cos chain.MaximumFlex)
                )

            let maximum =
                MathF.Sqrt(
                    max
                        1e-8f
                        (upper * upper
                         + lower * lower
                         + 2.0f * upper * lower * MathF.Cos chain.MinimumFlex)
                )

            let distance = Math.Clamp(requested, minimum, maximum)
            let direction = delta / requested
            let projected = chain.Pole - direction * Vector3.Dot(chain.Pole, direction)

            let pole =
                if projected.LengthSquared() > 1e-8f then
                    Vector3.Normalize projected
                else
                    Vector3.Normalize(Vector3.Cross(direction, Vector3.UnitX))

            let along =
                (upper * upper + distance * distance - lower * lower) / (2.0f * distance)

            let height = MathF.Sqrt(max 0.0f (upper * upper - along * along))
            let desiredKnee = hip + direction * along + pole * height
            let desiredEnd = hip + direction * distance

            let originalNormal =
                if chain.HingeAxis.LengthSquared() > 0.5f then
                    Vector3.TransformNormal(chain.HingeAxis, world[chain.Upper])
                else
                    Vector3.Cross(knee - hip, endPoint - knee)

            let desiredNormal = Vector3.Cross(desiredKnee - hip, desiredEnd - desiredKnee)

            let minimal = between (knee - hip) (desiredKnee - hip)

            // A nearly straight input limb has no bend plane: its normal shrinks and flips sign through full
            // extension, and trusting it would twist the whole limb half a turn. Without an authored hinge the
            // solve fades to the minimal rotation as the input bend vanishes (sine of the bend below ~0.2).
            let planeTrust =
                if chain.HingeAxis.LengthSquared() > 0.5f then
                    1.0f
                else
                    let bend =
                        originalNormal.Length()
                        / max 1e-8f (Vector3.Distance(hip, knee) * Vector3.Distance(knee, endPoint))

                    let u = Math.Clamp((bend - 0.08f) / 0.12f, 0.0f, 1.0f)
                    u * u * (3.0f - 2.0f * u)

            let upperRotation =
                if
                    planeTrust > 0.0f
                    && originalNormal.LengthSquared() > 1e-12f
                    && desiredNormal.LengthSquared() > 1e-12f
                then
                    // Matching a bone direction alone leaves its hinge twisted relative to the skinned elbow or knee.
                    let originalFrame = bendFrame (knee - hip) originalNormal
                    let desiredFrame = bendFrame (desiredKnee - hip) desiredNormal

                    let planar =
                        Quaternion.Normalize(
                            Quaternion.CreateFromRotationMatrix(Matrix4x4.Transpose(originalFrame) * desiredFrame)
                        )

                    Quaternion.Slerp(minimal, planar, planeTrust)
                else
                    minimal

            rotate rig world chain.Upper upperRotation
            let solvedKnee = world[chain.Lower].Translation
            let solvedEnd = world[chain.End].Translation
            rotate rig world chain.Lower (between (solvedEnd - solvedKnee) (hip + direction * distance - solvedKnee))

            if abs (requested - distance) > 0.001f then
                ValueSome(UnreachableContact(actor, effector, abs (requested - distance)))
            else
                ValueNone

    let orient (rig: RigDefinition) (world: Matrix4x4[]) (chain: RigLimb) normal forward =
        let node = chain.End
        let up = Vector3.TransformNormal(chain.SocketNormal, world[node])
        rotate rig world node (between up normal)
        let current = Vector3.TransformNormal(chain.SocketForward, world[node])
        let projected = current - normal * Vector3.Dot(current, normal)

        if projected.LengthSquared() > 1e-8f then
            rotate rig world node (between projected forward)

    let private rotationOf (matrix: Matrix4x4) =
        Quaternion.Normalize(Quaternion.CreateFromRotationMatrix matrix)

    /// Rotation vector (axis times angle) of a unit quaternion, taken the short way round.
    let private logOf (q: Quaternion) =
        let q = if q.W < 0.0f then Quaternion.Negate q else q
        let axis = Vector3(q.X, q.Y, q.Z)
        let length = axis.Length()

        if length < 1e-7f then
            axis * 2.0f
        else
            axis * (2.0f * MathF.Atan2(length, q.W) / length)

    let private expOf (vector: Vector3) =
        let angle = vector.Length()

        if angle < 1e-7f then
            Quaternion.Normalize(Quaternion(vector * 0.5f, 1.0f))
        else
            Quaternion.CreateFromAxisAngle(vector / angle, angle)

    /// The ankle frame of a leg from the rig's bind world transforms. The shin's long axis runs from knee to ankle,
    /// the foot's length is its bind forward with that axis removed, and the hinge is their cross product, so a
    /// positive turn about it carries the toes down the shin. Lateral is the side of the body the leg is on.
    let ankleFrame (bindWorld: Matrix4x4[]) (leg: RigLimb) =
        let shin = rotationOf bindWorld[leg.Lower]

        let toShin (v: Vector3) =
            Vector3.Transform(v, Quaternion.Inverse shin)

        let twist =
            Vector3.Normalize(toShin (bindWorld[leg.End].Translation - bindWorld[leg.Lower].Translation))

        let forward =
            toShin (Vector3.TransformNormal(leg.SocketForward, bindWorld[leg.End]))

        let forward = Vector3.Normalize(forward - twist * Vector3.Dot(forward, twist))
        let hinge = Vector3.Normalize(Vector3.Cross(forward, twist))
        let up = toShin (Vector3.TransformNormal(leg.SocketNormal, bindWorld[leg.End]))

        let side =
            if bindWorld[leg.Upper].Translation.X >= 0.0f then
                1.0f
            else
                -1.0f

        let lateral = toShin (Vector3.UnitX * side)
        // A turn about an axis moves a vector v by axis x v: toe-out moves the toes laterally, inversion the sole's
        // normal laterally (the sole then faces the other foot).
        let signed (axis: Vector3) (moved: Vector3) =
            if Vector3.Dot(Vector3.Cross(axis, moved), lateral) >= 0.0f then
                axis
            else
                -axis

        { Rest = Quaternion.Normalize(Quaternion.Concatenate(rotationOf bindWorld[leg.End], Quaternion.Inverse shin))
          Hinge = hinge
          Twist = signed twist forward
          Roll = signed forward up
          KneeHinge = Vector3.Normalize(toShin (Vector3.TransformNormal(leg.HingeAxis, bindWorld[leg.Upper]))) }

    /// The shin's rotation turned about its own length until its knee hinge lies along the thigh's: the frame a
    /// true hinge knee would give the shin, whatever roll the leg solve left on the bone.
    let private kneeShin (world: Matrix4x4[]) (leg: RigLimb) (frame: AnkleFrame) =
        let shin = rotationOf world[leg.Lower]
        let along = world[leg.End].Translation - world[leg.Lower].Translation

        if along.LengthSquared() < 1e-10f then
            shin
        else
            let along = Vector3.Normalize along
            let flat (v: Vector3) = v - along * Vector3.Dot(v, along)
            let bone = flat (Vector3.Transform(frame.KneeHinge, shin))
            let knee = flat (Vector3.TransformNormal(leg.HingeAxis, world[leg.Upper]))

            if bone.LengthSquared() < 1e-8f || knee.LengthSquared() < 1e-8f then
                shin
            else
                let angle =
                    MathF.Atan2(Vector3.Dot(along, Vector3.Cross(bone, knee)), Vector3.Dot(bone, knee))

                Quaternion.Normalize(Quaternion.Concatenate(shin, Quaternion.CreateFromAxisAngle(along, angle)))

    /// Flexion, toe-out and inversion of the foot against its shin (radians), each positive that way.
    let ankleAngles (world: Matrix4x4[]) (leg: RigLimb) (frame: AnkleFrame) =
        let relative =
            Quaternion.Concatenate(rotationOf world[leg.End], Quaternion.Inverse(kneeShin world leg frame))

        let turn =
            logOf (Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Inverse frame.Rest, relative)))

        Vector3(Vector3.Dot(turn, frame.Hinge), Vector3.Dot(turn, frame.Twist), Vector3.Dot(turn, frame.Roll))

    /// Holds a value inside [-below, above], easing into each end over `band` of its range: continuous with a
    /// continuous slope, so a joint reaching its limit slows down instead of stopping dead.
    let softLimit (band: float32) (below: float32) (above: float32) (value: float32) =
        let ease limit value =
            let start = limit * (1.0f - band)

            if value <= start || band <= 0.0f then
                min value limit
            else
                let room = limit - start
                start + room * (1.0f - MathF.Exp(-(value - start) / room))

        if value >= 0.0f then
            ease above value
        else
            -(ease below -value)

    /// Turns the foot about the ankle until its flexion, twist and roll against the shin lie inside the ankle's
    /// range; the shin and everything above it stay put. True when the foot moved.
    let limitAnkle
        (rig: RigDefinition)
        (world: Matrix4x4[])
        (leg: RigLimb)
        (frame: AnkleFrame)
        (limits: AnimationConfig)
        =
        let angles = ankleAngles world leg frame
        let band = limits.AnkleSoftBand

        let held =
            Vector3(
                softLimit band limits.AnkleDorsiflexion limits.AnklePlantarflexion angles.X,
                softLimit band limits.AnkleToeIn limits.AnkleToeOut angles.Y,
                softLimit band limits.AnkleEversion limits.AnkleInversion angles.Z
            )

        if Vector3.DistanceSquared(held, angles) < 1e-10f then
            false
        else
            let shin = kneeShin world leg frame
            let foot = rotationOf world[leg.End]
            let turn = frame.Hinge * held.X + frame.Twist * held.Y + frame.Roll * held.Z

            let target =
                Quaternion.Concatenate(Quaternion.Concatenate(frame.Rest, expOf turn), shin)

            rotate rig world leg.End (Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Inverse foot, target)))
            true

    /// The orientation a foot takes near and on the grass: its heading stays; its roll about its own length goes by
    /// `level`; and by `ground`, how planted it is, a small pitch, which on a planted foot is capture noise, lies
    /// flat while a heel strike or toe-off pitch well past `flatPitch` keeps its roll. With both weights 0 the captured
    /// frame comes back exactly. Everything is measured from the foot's lateral axis, which stays near level however
    /// steep the toe-off: its own forward passes the vertical there, and a heading read from it spun the foot round.
    /// Returns the sole's normal and the foot's forward.
    let levelFoot (normal: Vector3) (forward: Vector3) (level: float32) (ground: float32) (flatPitch: float32) =
        let side = Vector3.Cross(forward, normal)
        let horizontal = Vector3(side.X, 0.0f, side.Z)
        let length = horizontal.Length()
        // A foot lying on its edge has no heading to keep; levelling fades out before that.
        let heading = Math.Clamp((length - 0.3f) / 0.3f, 0.0f, 1.0f)
        let level = level * heading
        let ground = ground * heading

        if level <= 0.0f && ground <= 0.0f then
            struct (normal, forward)
        else
            let flat = horizontal / length

            let turn =
                Quaternion.Slerp(Quaternion.Identity, between side flat, Math.Clamp(level, 0.0f, 1.0f))

            let forward = Vector3.Transform(forward, turn)
            let normal = Vector3.Transform(normal, turn)
            let ahead = Vector3.Cross(Vector3.UnitY, flat)
            let pitch = MathF.Atan2(-forward.Y, Vector3.Dot(forward, ahead))
            // Never much steeper than the pitch itself, so a heel that passes from flat to raised in two hundredths of
            // a second does not whip the shin with it.
            let keep = pitch * pitch / (pitch * pitch + flatPitch * flatPitch)
            let axis = Vector3.Normalize(Vector3.Cross(forward, normal))
            let ease = Quaternion.CreateFromAxisAngle(axis, pitch * (1.0f - keep) * ground)
            struct (Vector3.Transform(normal, ease), Vector3.Transform(forward, ease))

    /// The toes' rest turn against the foot, from the bind.
    let toeRest (bindWorld: Matrix4x4[]) (leg: RigLimb) toe =
        Quaternion.Normalize(
            Quaternion.Concatenate(rotationOf bindWorld[toe], Quaternion.Inverse(rotationOf bindWorld[leg.End]))
        )

    /// Lays a planted foot's toes along the grass, by how planted it is: on a flat foot they keep their bind bend,
    /// and when the heel lifts over the ball they stay level instead of digging the boot's toe into the turf.
    let flattenToes (rig: RigDefinition) (world: Matrix4x4[]) (leg: RigLimb) toe (rest: Quaternion) (weight: float32) =
        if toe >= 0 && weight > 0.0f then
            let rigid =
                Quaternion.Normalize(Quaternion.Concatenate(rest, rotationOf world[leg.End]))

            let forward =
                Vector3.Normalize(Vector3.TransformNormal(leg.SocketForward, world[leg.End]))

            let level = Vector3(forward.X, 0.0f, forward.Z)

            let flat =
                if forward.Y < 0.0f && level.LengthSquared() > 1e-6f then
                    Quaternion.Normalize(Quaternion.Concatenate(rigid, between forward level))
                else
                    rigid

            let current = rotationOf world[toe]
            let target = Quaternion.Slerp(current, flat, min 1.0f weight)
            rotate rig world toe (Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Inverse current, target)))

    let correctives (rig: RigDefinition) (world: Matrix4x4[]) =
        for rule in rig.Correctives do
            let parent = rig.Parents[rule.Source]
            let mutable parentRotation = world[parent]
            parentRotation.Translation <- Vector3.Zero
            let mutable sourceRotation = world[rule.Source]
            sourceRotation.Translation <- Vector3.Zero
            let mutable supportRotation = world[rule.Support]
            supportRotation.Translation <- Vector3.Zero

            let basis =
                sourceRotation * Matrix4x4.Transpose(parentRotation) * rule.SourceBindInverse

            let delta = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix basis)
            let half = Quaternion.Slerp(Quaternion.Identity, delta, rule.Weight)

            let desired =
                Matrix4x4.CreateFromQuaternion(half) * rule.SupportBindRotation * parentRotation

            let relative = Matrix4x4.Transpose(supportRotation) * desired
            let pivot = world[rule.Support].Translation

            let correction =
                Matrix4x4.CreateTranslation(-pivot)
                * relative
                * Matrix4x4.CreateTranslation(pivot)

            for descendant = rule.Support to rig.DescendantEnds[rule.Support] do
                world[descendant] <- world[descendant] * correction
