namespace FootballEngine.Client.Animation

open FootballEngine

open System
open System.Collections.Generic
open System.Numerics
open Fenix.Engine.Core
open FootballEngine.Core.Match

module internal Rotation =
    let log (q: Quaternion) = SpringDamper.toRotationVector q

    let exp (v: Vector3) = SpringDamper.fromRotationVector v

    let wrap (angle: float32) =
        let mutable a = angle

        while a > MathF.PI do
            a <- a - 2.0f * MathF.PI

        while a < -MathF.PI do
            a <- a + 2.0f * MathF.PI

        a

/// Feature rows for every frame plus the subset a search may land on. Values are normalised per feature group and
/// weighted, so a squared distance is directly the matching cost.
type MotionFeatures =
    {
        Dimensions: int
        Values: float32[]
        Mean: float32[]
        Scale: float32[]
        Candidates: int[]
        Index: MotionFeatureIndex
        ClipOf: int[]
        Speed: float32[]
        /// Capture stride phase on Core's convention (left strike 0, right strike 0.5), NaN where the clip does not
        /// stride, and its rate in cycles per capture frame.
        Phase: float32[]
        PhaseRate: float32[]
        /// Strikes in the action families, ordered by clip and contact frame.
        Strikes: MotionStrike[]
    }

module MotionFeatures =
    let dimensions = 29
    let paddedDimensions = Simd.padCount8 dimensions
    /// Future samples in database frames (60 Hz): one, two and three thirds of a second ahead.
    let futureFrames = [| 20; 40; 60 |]
    let chunkSize = 16
    let groupSize = 16

    let trajectoryOnly =
        Array.init paddedDimensions (fun d -> if d < dimensions && (d < 12 || d >= 24) then 1.0f else 0.0f)

    let full =
        Array.init paddedDimensions (fun d -> if d < dimensions then 1.0f else 0.0f)

    /// Standing, Core's stride clock holds and must not pull the pose toward any phase.
    let trajectoryOnlyStill =
        Array.init paddedDimensions (fun d -> if d < 12 || (d >= 24 && d < 27) then 1.0f else 0.0f)

    let fullStill = Array.init paddedDimensions (fun d -> if d < 27 then 1.0f else 0.0f)

    /// Phase from the contact labels: a left strike is 0 and a right strike 0.5, linear in between. Gaps longer
    /// than a slow walking step are pauses, not strides.
    let internal stridePhase (db: MotionDatabase) (clip: MotionClip) (phase: float32[]) (rate: float32[]) =
        let last = clip.Start + clip.Count - 1
        let longest = db.RateHz
        let strikes = ResizeArray<struct (int * float32)>()

        for frame = clip.Start + 1 to last do
            let now, before = db.Contacts[frame], db.Contacts[frame - 1]

            if now &&& 1uy <> 0uy && before &&& 1uy = 0uy then
                strikes.Add(struct (frame, 0.0f))

            if now &&& 2uy <> 0uy && before &&& 2uy = 0uy then
                strikes.Add(struct (frame, 0.5f))

        for frame = clip.Start to last do
            phase[frame] <- Single.NaN
            rate[frame] <- 0.0f

        let span i =
            let struct (fa, a) = strikes[i]
            let struct (fb, b) = strikes[i + 1]
            let delta = b - a - MathF.Floor(b - a)
            // Two strikes of the same foot in a row: a whole cycle with the other strike unlabelled.
            let delta = if delta = 0.0f then 1.0f else delta
            struct (fa, a, fb, delta)

        for i = 0 to strikes.Count - 2 do
            let struct (fa, a, fb, delta) = span i

            if fb - fa <= longest then
                // The first and last spans extend to the clip edges at their own cadence.
                let first = if i = 0 then clip.Start else fa
                let past = if i = strikes.Count - 2 then last else fb - 1
                let perFrame = delta / float32 (fb - fa)

                for frame = first to past do
                    let value = a + perFrame * float32 (frame - fa)
                    phase[frame] <- value - MathF.Floor value
                    rate[frame] <- perFrame

    let internal drivenNodes (db: MotionDatabase) (rig: RigDefinition) =
        db.DrivenJoints |> Array.map (fun name -> Array.IndexOf(rig.Names, name))

    /// Joint-local pose of a database frame at the given stature; undriven joints keep their bind.
    let internal framePose
        (db: MotionDatabase)
        (rig: RigDefinition)
        (nodes: int[])
        stature
        frame
        (local: RigLocalPose[])
        =
        for node = 0 to rig.Bind.Length - 1 do
            local[node] <-
                { rig.Bind[node] with
                    Translation = rig.Bind[node].Translation * stature }

        for joint = 0 to nodes.Length - 1 do
            local[nodes[joint]] <-
                { local[nodes[joint]] with
                    Rotation = db.Rotation(frame, joint) }

        local[rig.Pelvis] <-
            { local[rig.Pelvis] with
                Translation = db.Pelvis[frame] * stature }

    let internal forward (rig: RigDefinition) (local: RigLocalPose[]) (world: Matrix4x4[]) =
        for node = 0 to rig.Bind.Length - 1 do
            let pose = local[node]

            let matrix =
                Matrix4x4.CreateFromQuaternion(pose.Rotation)
                * Matrix4x4.CreateTranslation(pose.Translation)

            world[node] <-
                if rig.Parents[node] < 0 then
                    matrix
                else
                    matrix * world[rig.Parents[node]]

    let internal sole (world: Matrix4x4[]) (leg: RigLimb) stature =
        world[leg.End].Translation
        + Vector3.TransformNormal(leg.Socket * stature, world[leg.End])

    let internal toWorld (groundX: float32) (groundZ: float32) (yaw: float32) (local: Vector3) =
        Vector3.Transform(local, Matrix4x4.CreateRotationY yaw)
        + Vector3(groundX, 0.0f, groundZ)

    let internal toLocal (yaw: float32) (delta: Vector3) =
        Vector3.Transform(delta, Matrix4x4.CreateRotationY(-yaw))

    let private validNodes (db: MotionDatabase) (rig: RigDefinition) =
        let nodes = drivenNodes db rig

        if nodes |> Array.exists (fun node -> node < 0) then
            Error "motion database drives joints the rig does not have"
        elif Array.IndexOf(db.DrivenJoints, rig.Names[rig.Pelvis]) < 0 then
            Error "motion database does not drive the pelvis"
        else
            // The pelvis offset is stored relative to the ground point, so every ancestor must be an identity bind.
            let mutable ancestor = rig.Parents[rig.Pelvis]
            let mutable identity = true

            while ancestor >= 0 do
                let bind = rig.Bind[ancestor]

                if
                    bind.Translation.LengthSquared() > 1e-8f
                    || abs (abs bind.Rotation.W - 1.0f) > 1e-5f
                then
                    identity <- false

                ancestor <- rig.Parents[ancestor]

            if identity then
                Ok nodes
            else
                Error "pelvis ancestors are not identity binds"

    /// The database with every clip of `families` appended again reflected across the body's sagittal plane: the
    /// left joints take the right ones' motion and the trajectory turns the other way. Reflection happens on world
    /// transforms, with a per-joint correction that maps the bind pose onto itself, so it does not depend on the
    /// left and right bones having mirrored axes.
    let withMirroredActions (db: MotionDatabase) (rig: RigDefinition) (families: string[]) =
        validNodes db rig
        |> Result.map (fun nodes ->
            let families = Set.ofArray families
            let sources = db.Clips |> Array.filter (fun clip -> families.Contains clip.Family)

            if sources.Length = 0 then
                db
            else
                let counterpart (name: string) =
                    let swapped =
                        if name.EndsWith ".L" then name[.. name.Length - 3] + ".R"
                        elif name.EndsWith ".R" then name[.. name.Length - 3] + ".L"
                        else name

                    Array.IndexOf(rig.Names, swapped)

                let mirrorNode = rig.Names |> Array.map counterpart
                let reflect = Matrix4x4.CreateScale(-1.0f, 1.0f, 1.0f)
                let count = rig.Bind.Length
                let bindLocal = Array.copy rig.Bind
                let bindWorld = Array.create count Matrix4x4.Identity
                forward rig bindLocal bindWorld

                let rotationOnly (m: Matrix4x4) =
                    Matrix4x4(
                        m.M11,
                        m.M12,
                        m.M13,
                        0.0f,
                        m.M21,
                        m.M22,
                        m.M23,
                        0.0f,
                        m.M31,
                        m.M32,
                        m.M33,
                        0.0f,
                        0.0f,
                        0.0f,
                        0.0f,
                        1.0f
                    )

                let invert (m: Matrix4x4) =
                    match Matrix4x4.Invert m with
                    | true, inverse -> inverse
                    | false, _ -> Matrix4x4.Identity

                // W'_j = B_j · M · B_m⁻¹ · W_m · M: at bind (W_m = B_m) this is B_j, so the rest pose is a fixed point.
                let correction =
                    Array.init count (fun node ->
                        let m = mirrorNode[node]

                        rotationOnly bindWorld[node] * reflect * invert (rotationOnly bindWorld[m]))

                let joints = db.DrivenJoints.Length
                let total = sources |> Array.sumBy _.Count
                let start = db.FrameCount
                let groundX = Array.zeroCreate<float32> total
                let groundZ = Array.zeroCreate<float32> total
                let yaw = Array.zeroCreate<float32> total
                let pelvis = Array.zeroCreate<Vector3> total
                let contacts = Array.zeroCreate<byte> total
                let rotations = Array.zeroCreate<Quaternion> (total * joints)
                let local = Array.zeroCreate<RigLocalPose> count
                let world = Array.create count Matrix4x4.Identity
                let mirrored = Array.create count Matrix4x4.Identity
                let mutable at = 0

                let clips =
                    [| for clip in sources do
                           yield
                               { clip with
                                   Name = clip.Name + "~mirror"
                                   Start = start + at
                                   Count = clip.Count }

                           for frame = clip.Start to clip.Start + clip.Count - 1 do
                               framePose db rig nodes 1.0f frame local
                               forward rig local world

                               for node = 0 to count - 1 do
                                   mirrored[node] <- correction[node] * world[mirrorNode[node]] * reflect

                               for joint = 0 to joints - 1 do
                                   let node = nodes[joint]
                                   let parent = rig.Parents[node]

                                   let relative =
                                       if parent < 0 then
                                           mirrored[node]
                                       else
                                           mirrored[node] * invert mirrored[parent]

                                   rotations[at * joints + joint] <-
                                       Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rotationOnly relative))

                               let parent = rig.Parents[rig.Pelvis]

                               let pelvisLocal =
                                   if parent < 0 then
                                       mirrored[rig.Pelvis]
                                   else
                                       mirrored[rig.Pelvis] * invert mirrored[parent]

                               pelvis[at] <- pelvisLocal.Translation
                               groundX[at] <- -db.GroundX[frame]
                               groundZ[at] <- db.GroundZ[frame]
                               yaw[at] <- -db.Yaw[frame]
                               let bits = int db.Contacts[frame]
                               // Left and right swap in each pair: planted feet in bits 0 and 1, touches in 2 and 3.
                               contacts[at] <- byte (((bits &&& 0b0101) <<< 1) ||| ((bits >>> 1) &&& 0b0101))
                               at <- at + 1 |]

                { db with
                    Clips = Array.append db.Clips clips
                    GroundX = Array.append db.GroundX groundX
                    GroundZ = Array.append db.GroundZ groundZ
                    Yaw = Array.append db.Yaw yaw
                    Pelvis = Array.append db.Pelvis pelvis
                    Contacts = Array.append db.Contacts contacts
                    Rotations = Array.append db.Rotations rotations })

    /// The database with each clip's pelvis raised or lowered so its planted soles stand on the grass. A frame's
    /// need puts the lowest point of its planted feet (midfoot, ball, or the sole under the ankle) at zero; frames
    /// with no foot planted take it from their neighbours, and the lift is averaged over `seconds` so the body never
    /// follows one foot's capture error step by step. The leg solve then plants each foot exactly.
    let grounded (db: MotionDatabase) (rig: RigDefinition) (seconds: float32) =
        validNodes db rig
        |> Result.map (fun nodes ->
            let local = Array.zeroCreate<RigLocalPose> rig.Bind.Length
            let world = Array.create rig.Bind.Length Matrix4x4.Identity
            let pelvis = Array.copy db.Pelvis
            let radius = max 0 (int (seconds * float32 db.RateHz * 0.5f))
            forward rig rig.Bind world
            let parent = rig.Parents[rig.Pelvis]
            let mutable toParent = Matrix4x4.Identity

            if parent >= 0 then
                Matrix4x4.Invert(world[parent], &toParent) |> ignore

            let up = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, toParent))

            let lowest (leg: RigLimb) =
                let ankle = world[leg.End]

                let height (offset: Vector3) =
                    (ankle.Translation + Vector3.TransformNormal(offset, ankle)).Y

                let under =
                    leg.Socket - leg.SocketForward * Vector3.Dot(leg.Socket, leg.SocketForward)

                min (height leg.Socket) (min (height leg.BallSocket) (height under))

            for clip in db.Clips do
                let need = Array.create clip.Count Single.NaN

                for index = 0 to clip.Count - 1 do
                    let frame = clip.Start + index
                    let planted = int db.Contacts[frame] &&& 0b11

                    if planted <> 0 then
                        framePose db rig nodes 1.0f frame local
                        forward rig local world

                        let left =
                            if planted &&& 1 <> 0 then
                                lowest rig.LeftLeg
                            else
                                Single.MaxValue

                        let right =
                            if planted &&& 2 <> 0 then
                                lowest rig.RightLeg
                            else
                                Single.MaxValue

                        need[index] <- -(min left right)

                let known =
                    [| 0 .. clip.Count - 1 |]
                    |> Array.filter (fun index -> not (Single.IsNaN need[index]))

                if known.Length > 0 then
                    // Flight and jumps between stances take the lift of the stances either side.
                    let mutable previous = -1

                    for next in known do
                        for index = previous + 1 to next - 1 do
                            need[index] <-
                                if previous < 0 then
                                    need[next]
                                else
                                    need[previous]
                                    + (need[next] - need[previous]) * float32 (index - previous)
                                      / float32 (next - previous)

                        previous <- next

                    for index = previous + 1 to clip.Count - 1 do
                        need[index] <- need[previous]

                    for index = 0 to clip.Count - 1 do
                        let first = max 0 (index - radius)
                        let last = min (clip.Count - 1) (index + radius)
                        let mutable sum = 0.0f

                        for other = first to last do
                            sum <- sum + need[other]

                        let frame = clip.Start + index
                        pelvis[frame] <- db.Pelvis[frame] + up * (sum / float32 (last - first + 1))

            { db with Pelvis = pelvis })

    let build (db: MotionDatabase) (rig: RigDefinition) (config: MatchingConfig) =
        validNodes db rig
        |> Result.map (fun nodes ->
            let d = dimensions
            let count = db.FrameCount
            let raw = Array.zeroCreate<float32> (count * d)
            let clipOf = Array.zeroCreate<int> count
            let speed = Array.zeroCreate<float32> count
            let local = Array.zeroCreate<RigLocalPose> rig.Bind.Length
            let world = Array.create rig.Bind.Length Matrix4x4.Identity
            let soles = Array.zeroCreate<Vector3> (count * 2)
            let pelvis = Array.zeroCreate<Vector3> count
            let phase = Array.zeroCreate<float32> count
            let phaseRate = Array.zeroCreate<float32> count
            let dt = 1.0f / float32 db.RateHz

            for clip in db.Clips do
                stridePhase db clip phase phaseRate

            for clipIndex = 0 to db.Clips.Length - 1 do
                let clip = db.Clips[clipIndex]

                for frame = clip.Start to clip.Start + clip.Count - 1 do
                    clipOf[frame] <- clipIndex
                    framePose db rig nodes 1.0f frame local
                    forward rig local world
                    let x, z, yaw = db.GroundX[frame], db.GroundZ[frame], db.Yaw[frame]
                    soles[frame * 2] <- toWorld x z yaw (sole world rig.LeftLeg 1.0f)
                    soles[frame * 2 + 1] <- toWorld x z yaw (sole world rig.RightLeg 1.0f)
                    pelvis[frame] <- toWorld x z yaw db.Pelvis[frame]

            for clip in db.Clips do
                let last = clip.Start + clip.Count - 1

                for frame = clip.Start to last do
                    let row = frame * d
                    let x, z, yaw = db.GroundX[frame], db.GroundZ[frame], db.Yaw[frame]

                    // Running captures are single strides of ~1 s, shorter than the trajectory horizon; past the clip the
                    // last frame's velocity and turn rate continue, so its whole length stays searchable.
                    let before = max clip.Start (last - 1)
                    let endVelocityX = db.GroundX[last] - db.GroundX[before]
                    let endVelocityZ = db.GroundZ[last] - db.GroundZ[before]
                    let endTurn = Rotation.wrap (db.Yaw[last] - db.Yaw[before])

                    for k = 0 to futureFrames.Length - 1 do
                        let ahead = frame + futureFrames[k]
                        let future = min last ahead
                        let beyond = float32 (ahead - future)
                        let futureX = db.GroundX[future] + endVelocityX * beyond
                        let futureZ = db.GroundZ[future] + endVelocityZ * beyond
                        let futureYaw = db.Yaw[future] + Math.Clamp(endTurn * beyond, -1.0f, 1.0f)
                        let offset = toLocal yaw (Vector3(futureX - x, 0.0f, futureZ - z))
                        let turn = Rotation.wrap (futureYaw - yaw)
                        raw[row + k * 4] <- offset.X
                        raw[row + k * 4 + 1] <- offset.Z
                        raw[row + k * 4 + 2] <- MathF.Sin turn
                        raw[row + k * 4 + 3] <- MathF.Cos turn

                    // The first frame of a clip has no past; its forward difference stands in.
                    let previous, next =
                        (if frame > clip.Start then
                             frame - 1, frame
                         else
                             frame, min last (frame + 1))

                    for foot = 0 to 1 do
                        let position = toLocal yaw (soles[frame * 2 + foot] - Vector3(x, 0.0f, z))

                        let velocity =
                            toLocal yaw ((soles[next * 2 + foot] - soles[previous * 2 + foot]) / dt)

                        raw[row + 12 + foot * 3] <- position.X
                        raw[row + 13 + foot * 3] <- position.Y
                        raw[row + 14 + foot * 3] <- position.Z
                        raw[row + 18 + foot * 3] <- velocity.X
                        raw[row + 19 + foot * 3] <- velocity.Y
                        raw[row + 20 + foot * 3] <- velocity.Z

                    let pelvisVelocity = toLocal yaw ((pelvis[next] - pelvis[previous]) / dt)
                    raw[row + 24] <- pelvisVelocity.X
                    raw[row + 25] <- pelvisVelocity.Y
                    raw[row + 26] <- pelvisVelocity.Z

                    // A frame that does not stride sits at the circle's centre: equally far from every Core phase.
                    if not (Single.IsNaN phase[frame]) then
                        let angle = 2.0f * MathF.PI * phase[frame]
                        raw[row + 27] <- MathF.Sin angle
                        raw[row + 28] <- MathF.Cos angle

                    let gx = db.GroundX[next] - db.GroundX[previous]
                    let gz = db.GroundZ[next] - db.GroundZ[previous]
                    speed[frame] <- sqrt (gx * gx + gz * gz) / dt

            let families = Set.ofArray config.Families

            let candidates =
                [| for clip in db.Clips do
                       if families.Contains clip.Family then
                           // One past frame for velocity and enough capture ahead to play until the next search.
                           for frame = clip.Start + 1 to clip.Start + clip.Count - 1 - config.HeadroomFrames do
                               frame |]

            let groups =
                [| [| 0; 1; 4; 5; 8; 9 |], config.TrajectoryWeight
                   [| 2; 3; 6; 7; 10; 11 |], config.FacingWeight
                   [| 12..17 |], config.FootPositionWeight
                   [| 18..23 |], config.FootVelocityWeight
                   [| 24..26 |], config.PelvisVelocityWeight
                   [| 27; 28 |], config.PhaseWeight |]

            let mean = Array.zeroCreate<float32> d
            let scale = Array.zeroCreate<float32> d
            let n = float32 (max 1 candidates.Length)

            for dims, weight in groups do
                let mutable variance = 0.0f

                for dim in dims do
                    let mutable sum = 0.0f

                    for frame in candidates do
                        sum <- sum + raw[frame * d + dim]

                    mean[dim] <- sum / n
                    let mutable squares = 0.0f

                    for frame in candidates do
                        let delta = raw[frame * d + dim] - mean[dim]
                        squares <- squares + delta * delta

                    variance <- variance + squares / n

                // A group shares one scale so its dimensions keep their relative geometry.
                let deviation = max 1e-3f (sqrt (variance / float32 dims.Length))

                for dim in dims do
                    scale[dim] <- weight / deviation

            let values = Array.zeroCreate<float32> (count * d)

            for frame = 0 to count - 1 do
                for dim = 0 to d - 1 do
                    values[frame * d + dim] <- (raw[frame * d + dim] - mean[dim]) * scale[dim]

            let index = MotionFeatureIndex.create d values candidates chunkSize groupSize

            let strikes =
                let families = Set.ofArray config.StrikeFamilies
                let receptions = Set.ofArray config.ReceptionFamilies
                let separation = int (config.StrikeSeparationSeconds * float32 db.RateHz)
                let lead = int (config.StrikeLeadSeconds * float32 db.RateHz)
                let follow = int (config.StrikeFollowSeconds * float32 db.RateHz)

                [| for clipIndex = 0 to db.Clips.Length - 1 do
                       let clip = db.Clips[clipIndex]

                       if families.Contains clip.Family then
                           let first, last = clip.Start + 1, clip.Start + clip.Count - 2

                           let footSpeed frame foot =
                               (soles[(frame + 1) * 2 + foot] - soles[(frame - 1) * 2 + foot]).Length()
                               / (2.0f * dt)

                           for foot = 0 to 1 do
                               let planted frame =
                                   (int db.Contacts[frame] >>> (1 - foot)) &&& 1 = 1

                               let mutable lastContact = ValueNone

                               let swingHeight frame foot =
                                   let mutable highest = 0.0f

                                   for at = max clip.Start (frame - lead) to min last (frame + follow) do
                                       highest <- max highest soles[at * 2 + foot].Y

                                   highest

                               for frame = first + 1 to last - 1 do
                                   let v = footSpeed frame foot

                                   if
                                       v >= config.StrikeMinFootSpeed
                                       && v >= footSpeed (frame - 1) foot
                                       && v > footSpeed (frame + 1) foot
                                       && planted frame
                                       && soles[frame * 2 + foot].Y <= config.StrikeMaxContactHeight
                                       && swingHeight frame foot <= config.StrikeMaxSwingHeight
                                       && (match lastContact with
                                           | ValueSome previous -> frame - previous >= separation
                                           | ValueNone -> true)
                                   then
                                       lastContact <- ValueSome frame

                                       yield
                                           { Family = MotionFamily.FootStrike
                                             Clip = clipIndex
                                             Entry = max clip.Start (frame - lead)
                                             Contact = frame
                                             Exit = min (clip.Start + clip.Count - 1) (frame + follow)
                                             Foot = foot
                                             FootSpeed = v }

                       if receptions.Contains clip.Family then
                           for frame = clip.Start to clip.Start + clip.Count - 1 do
                               for foot = 0 to 1 do
                                   if (int db.Contacts[frame] >>> (2 + foot)) &&& 1 = 1 then
                                       yield
                                           { Family = MotionFamily.Reception
                                             Clip = clipIndex
                                             Entry = max clip.Start (frame - lead)
                                             Contact = frame
                                             Exit = min (clip.Start + clip.Count - 1) (frame + follow)
                                             Foot = foot
                                             FootSpeed = 0.0f } |]
                |> Array.sortBy (fun strike -> strike.Clip, strike.Contact)

            { Dimensions = d
              Strikes = strikes
              Values = values
              Mean = mean
              Scale = scale
              Candidates = candidates
              Index = index
              ClipOf = clipOf
              Speed = speed
              Phase = phase
              PhaseRate = phaseRate })

    /// Exact nearest candidate under the masked cost among those cheaper than `limit` (-1 when none is); group and
    /// chunk bounds only skip work that cannot win, so the answer equals a full scan's.
    let search (features: MotionFeatures) (query: float32[]) (mask: float32[]) (limit: float32) =
        MotionFeatureIndex.search features.Index query mask limit

    let cost (features: MotionFeatures) (query: float32[]) (mask: float32[]) frame =
        MotionFeatureIndex.cost features.Index query mask frame
