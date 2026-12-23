namespace FootballEngine.Client.Animation

open System
open System.Numerics

/// Where a man at rest puts his hands.
[<Struct>]
type HandRest =
    | AtSides
    | OnHips

/// How a player stands when nothing asks anything of him. The capture's only standing takes are a ready crouch, knees
/// bent 36 degrees, which is right for a defender about to move and wrong for ten men waiting for a throw-in. Angles are
/// radians, lengths metres at standard stature.
type CarriageConfig =
    {
        /// The upper arm hanging at the side: how far it stands out from the body and swings forward, from straight down.
        HangOut: float32
        HangForward: float32
        /// The bend his elbow keeps, and how far the back of the hand turns to the front.
        HangElbow: float32
        HangPronation: float32
        /// The share of the upper arm's turn about its own length that the shoulder takes; the elbow takes the rest.
        ShoulderTwist: float32
        /// The chest opens by this angle from the rig's own upright.
        ChestLift: float32
        /// The rig is bound with its arms half raised; hanging, their weight draws the shoulders down by this much.
        ShouldersDown: float32
        /// How far the neck comes back over the shoulders.
        NeckBack: float32
        /// He rests on one leg at a time: how far the hips go over it, and how much its side of them rises.
        LoadShift: float32
        LoadTilt: float32
        /// Shifts of weight a second.
        LoadRate: float32
        /// The hips stand this far behind the middle of the feet's contact, over the arch rather than the ball.
        HipsBack: float32
        /// What a standing leg keeps in hand before it is straight: a knee a few degrees off its lock.
        KneeSlack: float32
        /// Chest rise of a breath.
        Breath: float32
        /// How long he keeps his hands in one place, how long they take to move, and the share of the time they spend on
        /// the hips; the rest they hang.
        HandsSeconds: float32
        HandsMoveSeconds: float32
        OnHipsShare: float32
        /// How closed the hands are, from the rig's open hand at 0 to a loose fist at 1.
        RestingGrip: float32
        RunningGrip: float32
        /// Defending and diving hands stay ready to balance and to catch.
        GuardGrip: float32
        /// How far each phalanx turns between the open hand and the fist: knuckle, middle joint and tip.
        FingerCurl: Vector3
        ThumbCurl: Vector3
        /// What each finger adds to the one before it, index to little: a relaxed hand closes from the little finger.
        CurlStep: float32
        /// Seconds he takes to settle into standing, and his hands to close.
        BlendSeconds: float32
        /// Seconds he takes to come off it onto bent knees when a ball asks for a foot.
        ReleaseSeconds: float32
    }

module CarriageConfig =
    let defaultConfig =
        { // Clear of a muscular back, which holds the arm off the ribs.
          HangOut = 0.14f
          HangForward = 0.02f
          HangElbow = 0.24f
          HangPronation = 0.7f
          ShoulderTwist = 0.35f
          ChestLift = 0.06f
          ShouldersDown = 0.13f
          NeckBack = 0.07f
          LoadShift = 0.03f
          // More tilt than this reads as a posed hip rather than a rested leg.
          LoadTilt = 0.026f
          LoadRate = 0.045f
          HipsBack = 0.02f
          // 3 mm of an 0.875 m leg is a 9 degree knee.
          KneeSlack = 0.003f
          Breath = 0.012f
          HandsSeconds = 16.0f
          HandsMoveSeconds = 0.9f
          OnHipsShare = 0.3f
          RestingGrip = 0.6f
          RunningGrip = 1.0f
          GuardGrip = 0.15f
          FingerCurl = Vector3(0.36f, 0.56f, 0.36f)
          ThumbCurl = Vector3(0.05f, 0.22f, 0.26f)
          CurlStep = 0.05f
          BlendSeconds = 0.6f
          ReleaseSeconds = 0.2f }

    let validate (config: CarriageConfig) =
        let share value = value >= 0.0f && value <= 1.0f

        let angle value =
            Single.IsFinite value && abs value <= MathF.PI / 2.0f

        let angles (value: Vector3) =
            angle value.X && angle value.Y && angle value.Z

        let small value = value >= 0.0f && value <= 0.1f
        let positive value = Single.IsFinite value && value > 0.0f

        if
            share config.RestingGrip
            && share config.RunningGrip
            && share config.GuardGrip
            && share config.OnHipsShare
            && share config.ShoulderTwist
            && angle config.HangOut
            && angle config.HangForward
            && angle config.HangElbow
            && angle config.HangPronation
            && angle config.ChestLift
            && angle config.ShouldersDown
            && angle config.NeckBack
            && angle config.CurlStep
            && angles config.FingerCurl
            && angles config.ThumbCurl
            && small config.LoadShift
            && small config.LoadTilt
            && small config.HipsBack
            && small config.Breath
            && small config.KneeSlack
            && config.KneeSlack > 0.0f
            && positive config.LoadRate
            && positive config.HandsMoveSeconds
            && Single.IsFinite config.HandsSeconds
            && config.HandsSeconds > config.HandsMoveSeconds
            && positive config.BlendSeconds
            && positive config.ReleaseSeconds
        then
            Ok()
        else
            Error
                "the carriage needs shares from 0 to 1, angles under a right angle, lengths under 0.1 m and positive times"

/// What one man at rest is doing at an instant, fixed by his seed and the clock, so the same instant looks the same
/// however it is reached.
[<Struct>]
type Repose =
    {
        /// The leg that carries him, 1 the left and -1 the right, and everything between while he changes.
        Load: float32
        /// The breath he is in, -1 to 1.
        Breath: float32
        Before: HandRest
        Hands: HandRest
        /// How far the hands are from where they were to where they are going.
        Moved: float32
    }

module Repose =
    let private unit (seed: uint64) (salt: uint64) =
        let mutable h = seed ^^^ (salt * 0x9E3779B97F4A7C15UL)
        h <- (h ^^^ (h >>> 30)) * 0xBF58476D1CE4E5B9UL
        h <- (h ^^^ (h >>> 27)) * 0x94D049BB133111EBUL
        h <- h ^^^ (h >>> 31)
        float32 (h &&& 0xFFFFFFUL) / 16777215.0f

    let private smooth (u: float32) = u * u * (3.0f - 2.0f * u)

    let at (config: CarriageConfig) (seed: uint64) (seconds: float32) =
        let turn = 2.0f * MathF.PI
        let rate = config.LoadRate * (0.8f + 0.4f * unit seed 21UL)

        // He settles on a leg and stays on it: a sine cut flat, not a pendulum.
        let load =
            Math.Clamp(2.6f * MathF.Sin(turn * (rate * seconds + unit seed 22UL)), -1.0f, 1.0f)

        let breath =
            MathF.Sin(turn * ((0.22f + 0.08f * unit seed 23UL) * seconds + unit seed 24UL))

        let length = config.HandsSeconds * (0.75f + 0.5f * unit seed 25UL)
        let clock = seconds / length + 64.0f + unit seed 26UL
        let slot = MathF.Floor clock

        let hands slot =
            let pick = unit seed (1000UL + uint64 (max 0.0f slot))

            if pick < config.OnHipsShare then OnHips else AtSides

        { Load = 1.5f * load - 0.5f * load * load * load
          Breath = breath
          Before = hands (slot - 1.0f)
          Hands = hands slot
          Moved = smooth (Math.Clamp((clock - slot) * length / config.HandsMoveSeconds, 0.0f, 1.0f)) }

/// The rotations of one arm at rest, in its parents' frames.
[<Struct>]
type private ArmRest =
    { Upper: Quaternion
      Lower: Quaternion
      Hand: Quaternion }

/// The carriage resolved against a rig: a standing trunk, the arms of each hand rest and the finger turns of a closed
/// fist. A rig without fingers keeps its hands as they are.
type Carriage
    private (config: CarriageConfig, rig: RigDefinition, rests: ArmRest[][], fingers: struct (int * float32)[]) =

    static let turn (axis: Vector3) angle =
        Quaternion.CreateFromAxisAngle(axis, angle)

    static let place (pose: RigLocalPose) (local: RigLocalPose[]) joint weight rotation =
        local[joint] <-
            { pose with
                Rotation = Quaternion.Slerp(pose.Rotation, rotation, weight) }

    let spine = rig.Parents[rig.Neck]
    let lumbar = rig.Parents[spine]

    /// The rig's upright with the chest open, for the leg that carries it and the breath it is in.
    let trunk joint load breath =
        let bind = rig.Bind[joint].Rotation

        if joint = rig.Pelvis then
            bind * turn Vector3.UnitZ (load * config.LoadTilt)
        elif joint = lumbar then
            bind * turn Vector3.UnitZ (-0.7f * load * config.LoadTilt)
        elif joint = spine then
            bind
            * turn Vector3.UnitX (-config.ChestLift - breath * config.Breath)
            * turn Vector3.UnitZ (-0.7f * load * config.LoadTilt)
        elif joint = rig.Neck then
            bind
            * turn Vector3.UnitX (config.ChestLift + breath * config.Breath - config.NeckBack)
            * turn Vector3.UnitZ (0.4f * load * config.LoadTilt)
        elif joint = rig.Head then
            bind * turn Vector3.UnitX config.NeckBack
        elif joint = rig.Parents[rig.LeftArm.Upper] then
            turn Vector3.UnitZ -config.ShouldersDown * bind
        elif joint = rig.Parents[rig.RightArm.Upper] then
            turn Vector3.UnitZ config.ShouldersDown * bind
        else
            bind

    let trunkJoints =
        [| rig.Pelvis
           lumbar
           spine
           rig.Neck
           rig.Head
           rig.Parents[rig.LeftArm.Upper]
           rig.Parents[rig.RightArm.Upper] |]

    let limbs = [| rig.LeftArm; rig.RightArm |]

    let rest hands arm =
        match hands with
        | AtSides -> rests[0][arm]
        | OnHips -> rests[1][arm]

    static member Create(config: CarriageConfig, rig: RigDefinition) =
        let node name = Array.IndexOf(rig.Names, name)
        let bare = Carriage(config, rig, [||], [||])

        let turnBy (axis: Vector3) angle =
            Quaternion.CreateFromAxisAngle(axis, angle)

        let count = rig.Bind.Length
        let world = Array.create count Quaternion.Identity
        let at = Array.create count Vector3.Zero

        for index = 0 to count - 1 do
            let parent = rig.Parents[index]
            let rotation = bare.Upright index

            if parent < 0 then
                world[index] <- rotation
                at[index] <- rig.Bind[index].Translation
            else
                world[index] <- Quaternion.Normalize(world[parent] * rotation)
                at[index] <- at[parent] + Vector3.Transform(rig.Bind[index].Translation, world[parent])

        let across (axis: Vector3) (v: Vector3) =
            Vector3.Normalize(v - axis * Vector3.Dot(v, axis))

        /// The rotation that takes one direction and the side it shows onto another pair.
        let align (from: Vector3) (fromSide: Vector3) (target: Vector3) (targetSide: Vector3) =
            let first = ConstraintSolve.between from target

            let carried =
                across target (Vector3.Transform(across (Vector3.Normalize from) fromSide, first))

            let wanted = across target targetSide

            let angle =
                MathF.Atan2(Vector3.Dot(Vector3.Cross(carried, wanted), target), Vector3.Dot(carried, wanted))

            Quaternion.Normalize(turnBy target angle * first)

        /// One arm from its directions: the upper arm, the forearm, where the fingers point and where the palm looks.
        let pose (limb: RigLimb) side (upper: Vector3) (lower: Vector3) (fingers: Vector3) (palm: Vector3) =
            let upper = Vector3.Normalize upper
            let lower = Vector3.Normalize lower
            let bindUpper = Vector3.Normalize(at[limb.Lower] - at[limb.Upper])
            let bindLower = Vector3.Normalize(at[limb.End] - at[limb.Lower])
            let suffix = if side > 0.0f then ".L" else ".R"
            let bindFingers = Vector3.Normalize(at[node $"middle_01{suffix}"] - at[limb.End])

            let bindPalm =
                let across' =
                    across bindFingers (at[node $"little_01{suffix}"] - at[node $"index_01{suffix}"])

                let normal = Vector3.Cross(bindFingers, across')
                // The bind's palm looks at the body.
                if normal.X * side > 0.0f then -normal else normal

            let bindHinge = Vector3.Cross(bindUpper, bindLower)
            let hinge = Vector3.Cross(upper, lower)

            // The arm turns about its own length by up to a right angle with the hand on the hip. Skin takes that up
            // all along the arm; put on the shoulder alone it wrings the sleeve and drags the chest's skin through it.
            let upperTurn =
                Quaternion.Slerp(
                    ConstraintSolve.between bindUpper upper,
                    align bindUpper bindHinge upper hinge,
                    config.ShoulderTwist
                )

            let lowerTurn = align bindLower bindHinge lower hinge
            let fingers = Vector3.Normalize fingers
            let handTurn = align bindFingers bindPalm fingers (across fingers palm)

            // The two bones of the forearm share the hand's twist; left to the wrist alone it wrings the skin.
            let twist =
                let carried = across lower (Vector3.Transform(bindPalm, lowerTurn))
                let wanted = across lower (Vector3.Transform(bindPalm, handTurn))

                MathF.Atan2(Vector3.Dot(Vector3.Cross(carried, wanted), lower), Vector3.Dot(carried, wanted))

            let worldUpper = upperTurn * world[limb.Upper]
            let worldLower = turnBy lower (0.5f * twist) * lowerTurn * world[limb.Lower]
            let worldHand = handTurn * world[limb.End]
            let clavicle = world[rig.Parents[limb.Upper]]

            { Upper = Quaternion.Normalize(Quaternion.Inverse clavicle * worldUpper)
              Lower = Quaternion.Normalize(Quaternion.Inverse worldUpper * worldLower)
              Hand = Quaternion.Normalize(Quaternion.Inverse worldLower * worldHand) }

        /// The arm that brings the wrist to a point, its elbow towards `pole`.
        let reach (limb: RigLimb) side (wrist: Vector3) (pole: Vector3) fingers palm =
            let shoulder = at[limb.Upper]
            let a = Vector3.Distance(at[limb.Lower], shoulder)
            let b = Vector3.Distance(at[limb.End], at[limb.Lower])
            let toWrist = wrist - shoulder
            let distance = Math.Clamp(toWrist.Length(), abs (a - b) + 0.01f, a + b - 0.005f)
            let line = Vector3.Normalize toWrist
            let along = (a * a - b * b + distance * distance) / (2.0f * distance)
            let out = MathF.Sqrt(max 0.0f (a * a - along * along))
            let elbow = shoulder + line * along + across line pole * out
            pose limb side (elbow - shoulder) (shoulder + line * distance - elbow) fingers palm

        if
            [| "index_01.L"
               "middle_01.L"
               "little_01.L"
               "index_01.R"
               "middle_01.R"
               "little_01.R" |]
            |> Array.exists (fun name -> node name < 0)
        then
            bare
        else
            let sides (limb: RigLimb) side =
                let down =
                    Vector3.Normalize(Vector3(side * MathF.Tan config.HangOut, -1.0f, MathF.Tan config.HangForward))

                let forward = across down (Vector3(-0.35f * side, 0.0f, 1.0f))
                let lower = down * MathF.Cos config.HangElbow + forward * MathF.Sin config.HangElbow

                pose
                    limb
                    side
                    down
                    lower
                    (lower + Vector3(0.0f, -0.12f, 0.0f))
                    (Vector3(-side * MathF.Cos config.HangPronation, 0.0f, -MathF.Sin config.HangPronation))

            // The heel of the hand sits on the crest of the hip with the fingers round its front, elbows wide.
            let hips (limb: RigLimb) side =
                reach
                    limb
                    side
                    (Vector3(side * 0.238f, 1.035f, -0.045f))
                    (Vector3(side, 0.0f, -0.15f))
                    (Vector3(-0.38f * side, -0.42f, 0.82f))
                    (Vector3(-side, -0.1f, -0.2f))

            let rests =
                [| sides; hips |]
                |> Array.map (fun rest -> [| rest rig.LeftArm 1.0f; rest rig.RightArm -1.0f |])

            let fingers =
                [| for side in [| ".L"; ".R" |] do
                       for order, finger in Array.indexed [| "index"; "middle"; "ring"; "little" |] do
                           let curl = config.FingerCurl + Vector3(float32 order * config.CurlStep)
                           struct (node $"{finger}_01{side}", curl.X)
                           struct (node $"{finger}_02{side}", curl.Y)
                           struct (node $"{finger}_03{side}", curl.Z)

                       struct (node $"thumb_01{side}", config.ThumbCurl.X)
                       struct (node $"thumb_02{side}", config.ThumbCurl.Y)
                       struct (node $"thumb_03{side}", config.ThumbCurl.Z) |]
                |> Array.filter (fun struct (joint, _) -> joint >= 0)

            Carriage(config, rig, rests, fingers)

    /// The rotation of a joint of the standing trunk, breath and weight at rest.
    member private _.Upright joint = trunk joint 0.0f 0.0f

    /// Stands him up out of the captured crouch by `weight`, and lays his arms at rest by `arms` of it: a throw takes
    /// the arms and leaves him standing. His feet stay where the footwork has them.
    member _.Stand(local: RigLocalPose[], repose: Repose, stature: float32, weight: float32, arms: float32) =
        if weight > 0.0f && rests.Length > 0 then
            let pelvis = rig.Bind[rig.Pelvis].Translation

            let hips =
                Vector3(repose.Load * config.LoadShift, pelvis.Y, pelvis.Z - config.HipsBack)
                * stature

            for joint in trunkJoints do
                place local[joint] local joint weight (trunk joint repose.Load repose.Breath)

            local[rig.Pelvis] <-
                { local[rig.Pelvis] with
                    Translation = Vector3.Lerp(local[rig.Pelvis].Translation, hips, weight) }

            let weight = weight * arms

            for arm = 0 to 1 do
                let limb = limbs[arm]
                let before = rest repose.Before arm
                let after = rest repose.Hands arm

                place
                    local[limb.Upper]
                    local
                    limb.Upper
                    weight
                    (Quaternion.Slerp(before.Upper, after.Upper, repose.Moved))

                place
                    local[limb.Lower]
                    local
                    limb.Lower
                    weight
                    (Quaternion.Slerp(before.Lower, after.Lower, repose.Moved))

                place local[limb.End] local limb.End weight (Quaternion.Slerp(before.Hand, after.Hand, repose.Moved))

    /// Closes the hands from the rig's open hand by `grip`.
    member _.Close(local: RigLocalPose[], grip: float32) =
        if grip > 0.0f then
            // Every phalanx is authored with its hinge along its own X.
            for index = 0 to fingers.Length - 1 do
                let struct (joint, angle) = fingers[index]
                let pose = local[joint]

                local[joint] <-
                    { pose with
                        Rotation = Quaternion.Normalize(pose.Rotation * turn Vector3.UnitX (angle * grip)) }
