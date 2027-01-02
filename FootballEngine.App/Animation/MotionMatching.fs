namespace FootballEngine.Client.Animation

open FootballEngine

open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.Numerics
open System.Threading
open Fenix.Engine.Core
open FootballEngine.Core.Match

/// What sets one player's way of standing apart from the next man's, fixed by his seed.
[<Struct>]
type private Character =
    {
        /// Which foot he favours and which shoulder he opens, -1 to 1.
        Bias: float32
        StanceWidth: float32
        SwayRate: float32
        SwayPhase: float32
        BreathRate: float32
        BreathPhase: float32
    }

module private Character =
    let ofSeed (seed: uint64) =
        let unit (salt: uint64) =
            let mutable h = seed ^^^ (salt * 0x9E3779B97F4A7C15UL)
            h <- (h ^^^ (h >>> 30)) * 0xBF58476D1CE4E5B9UL
            h <- (h ^^^ (h >>> 27)) * 0x94D049BB133111EBUL
            h <- h ^^^ (h >>> 31)
            float32 (h &&& 0xFFFFFFUL) / 16777215.0f

        { Bias = unit 4UL * 2.0f - 1.0f
          StanceWidth = unit 5UL * 0.06f
          SwayRate = 0.16f + unit 6UL * 0.09f
          SwayPhase = unit 1UL * 2.0f * MathF.PI
          BreathRate = 0.22f + unit 8UL * 0.08f
          BreathPhase = unit 3UL * 2.0f * MathF.PI }

[<Struct>]
type private RootState =
    { Position: Vector3
      Yaw: float32
      Velocity: Vector3
      Guard: GuardStance }

    static member Zero =
        { Position = Vector3.Zero
          Yaw = 0.0f
          Velocity = Vector3.Zero
          Guard = GuardStance.Relaxed }

/// How a man sets himself to kick a ball: which way he has to face and where he has to be when his boot meets it.
[<Struct>]
type private KickAddress =
    {
        Tick: int
        /// Which way Core has him facing at the touch, and how far he turns from there.
        Facing: float32
        Turn: float32
        /// How far (m) he moves off Core's place, on the pitch.
        Shift: Vector3
    }

    static member None =
        { Tick = Int32.MinValue / 2
          Facing = 0.0f
          Turn = 0.0f
          Shift = Vector3.Zero }

/// A whole-body action the viewer plays, a goalkeeper's dive or a fall. The clip carries him off Core's root and he goes
/// back to it afterwards. Core commits a keeper's gloves to a point and hardly moves him, so a dive sets off from where he
/// stood; a man knocked down is still moved by Core, and the clip only adds how he goes over.
[<Struct>]
type private BodyAct =
    {
        TaskId: uint64
        /// The clip's frame, and the tick it is played at, when he sets off.
        Frame: float32
        From: float32
        Contact: float32
        /// The clip's frame at the contact, the one it waits at with him lying, and its last.
        ContactFrame: float32
        HeldFrame: float32
        LastFrame: float32
        /// The tick he starts to get up at.
        Rise: float32
        /// Whether Core's root carries him, as it does a man who falls.
        Carried: bool
        /// The tick he is on his feet again.
        Until: float32
        /// Where he sets off from, and the way he faces the ball's line.
        Origin: Vector3
        Yaw: float32
        /// What the clip's gloves would miss the ball by, on the pitch.
        Miss: Vector3
        /// Until when he is on his way back, and what he is off Core's root by as he starts.
        Home: float32
        Away: Vector4
    }

    static member None =
        { TaskId = 0UL
          Frame = 0.0f
          From = Single.MinValue
          Contact = Single.MinValue
          ContactFrame = 0.0f
          HeldFrame = 0.0f
          LastFrame = 0.0f
          Rise = Single.MinValue
          Carried = false
          Until = Single.MinValue
          Origin = Vector3.Zero
          Yaw = 0.0f
          Miss = Vector3.Zero
          Home = Single.MinValue
          Away = Vector4.Zero }

type private Chain(start: int, joints: int) =
    member val Start = start
    member val Tick = start with get, set
    member val Frame = 0.0f with get, set
    member val Rate = 1.0f with get, set
    member val SwitchTick = start with get, set
    member val Switched = false with get, set
    member val OffsetX = Array.zeroCreate<Vector3> joints
    member val OffsetV = Array.zeroCreate<Vector3> joints
    member val PelvisX = Vector3.Zero with get, set
    member val PelvisV = Vector3.Zero with get, set
    /// The feet at FeetTick and the tick before it (left, right): a display frame lies between the two.
    member val FeetTick = start - 1 with get, set
    member val Feet = Array.zeroCreate<FootState> 2
    member val FeetBefore = Array.zeroCreate<FootState> 2
    /// Where the capture wanted them at FeetTick.
    member val Goals = Array.zeroCreate<FootGoal> 2
    /// How much the player stands rather than travels, at FeetTick and the tick before, eased so a root that creeps
    /// or trembles never flips him between the two.
    member val Standing = 0.0f with get, set
    member val StandingBefore = 0.0f with get, set
    /// How far he has stood up into his resting carriage and how closed his hands are, at FeetTick and the tick before.
    member val Hang = 0.0f with get, set
    member val HangBefore = 0.0f with get, set
    member val Grip = 0.0f with get, set
    member val GripBefore = 0.0f with get, set
    member val Root = RootState.Zero with get, set

    /// The ball each foot is after or has just played (BallTouch.None for none), and how far it is into reaching it at
    /// FeetTick and the tick before.
    member val Balls = Array.create 2 BallTouch.None

    member val Reach = Array.create 2 FootReach.None
    member val ReachBefore = Array.create 2 FootReach.None
    /// The strike being played (index into the features' strikes), or -1 while the search drives the chain.
    member val Action = -1 with get, set
    /// Core's commit for that strike in subticks, where its contact frame has to land.
    member val ActionContact = 0.0f with get, set
    /// The task last played, so a strike's own recovery does not start it a second time.
    member val ActionTask = 0UL with get, set
    /// The kick he is setting himself for or coming out of, and how far he is off Core's root for it at FeetTick and the
    /// tick before: metres in X and Z, radians in Y, and in W how much of him the kick has.
    member val Address = KickAddress.None with get, set
    member val Set = FootReach.None with get, set
    member val SetBefore = FootReach.None with get, set
    member val Act = BodyAct.None with get, set
    member val Posture = PostureState.Zero with get, set
    member val PostureBefore = PostureState.Zero with get, set
    member val Brace = BraceState.None with get, set
    member val BraceBefore = BraceState.None with get, set
    /// How far (m) the hips sit lower than the capture's for the planted feet to stay in reach, and how fast that changes.
    member val Sink = 0.0f with get, set
    member val SinkVelocity = 0.0f with get, set
    member val SinkBefore = 0.0f with get, set
    member val SinkVelocityBefore = 0.0f with get, set

type private EvalScratch(joints: int) =
    member val MainLocal = Array.zeroCreate<RigLocalPose> joints
    member val GoalLocal = Array.zeroCreate<RigLocalPose> joints
    member val GoalWorld = Array.create joints Matrix4x4.Identity
    member val NextGoals = Array.zeroCreate<FootGoal> 2
    member val QueryPadded = Array.zeroCreate<float32> MotionFeatures.paddedDimensions


/// Motion matching on top of Core's roots. One chain per actor advances on Core's ticks and never on the display's, so
/// the pose at an instant does not depend on the frame rate that led to it. A seek starts a chain a little earlier, so
/// the feet and offsets have settled by the instant asked for.
type MotionMatcher
    (
        db: MotionDatabase,
        rig: RigDefinition,
        animation: AnimationConfig,
        config: MatchingConfig,
        features: MotionFeatures
    ) =
    let nodes = MotionFeatures.drivenNodes db rig
    let joints = nodes.Length
    let framesPerTick = float32 db.RateHz * animation.TickSeconds
    let damping = SpringDamper.halfLifeToDamping config.InertialHalfLife

    let evalScratches =
        new ThreadLocal<EvalScratch>(fun () -> EvalScratch(rig.Bind.Length))

    let caches = ConcurrentDictionary<PlayerId, struct (int * Chain)>()

    let leftToe = Array.IndexOf(rig.Names, "toe.L")
    let rightToe = Array.IndexOf(rig.Names, "toe.R")

    let struct (leftAnkle, rightAnkle, leftToeRest, rightToeRest) =
        let bindWorld = Array.create rig.Bind.Length Matrix4x4.Identity
        MotionFeatures.forward rig rig.Bind bindWorld

        let rest leg toe =
            if toe >= 0 then
                ConstraintSolve.toeRest bindWorld leg toe
            else
                Quaternion.Identity

        struct (ConstraintSolve.ankleFrame bindWorld rig.LeftLeg,
                ConstraintSolve.ankleFrame bindWorld rig.RightLeg,
                rest rig.LeftLeg leftToe,
                rest rig.RightLeg rightToe)

    // Where each gesture of Celebration.clips starts and how many frames its loop has; none in a database without it.
    let moods =
        Celebration.clips
        |> Array.map (fun name ->
            db.Clips
            |> Array.tryFind (fun clip -> clip.Name = name)
            |> Option.map (fun clip -> struct (clip.Start, clip.Count - 1))
            |> Option.defaultValue (struct (0, 0)))

    // The joints a gesture has: everything above the hips.
    let gestured =
        [| for joint = 0 to nodes.Length - 1 do
               if nodes[joint] >= rig.Torso && nodes[joint] < rig.DescendantEnds[rig.Torso] then
                   joint |]

    let carriage = Carriage.Create(config.Carriage, rig)
    let setPieceRig = SetPieceRig.Create(rig)
    let eased (u: float32) = u * u * (3.0f - 2.0f * u)

    let mutable lastStay = 0.0f
    let mutable lastBest = 0.0f
    let mutable lastForced = false
    let mutable searches = 0L
    let mutable strikes = 0L

    let template =
        ActorPlanner.initialize
            animation
            0
            { Actor = PlayerId 0
              Generation = 0
              Position = Vector3.Zero
              Velocity = Vector3.Zero
              Facing = 0.0f
              AngularVelocity = 0.0f
              Condition = 1.0f
              GaitPhase = 0.0f
              Guard = GuardStance.Relaxed
              AttentionTarget = ValueNone
              Morphology = PhysicalMorphology.standard
              Active = false }

    let clipLast frame =
        let clip = db.Clips[features.ClipOf[frame]]
        clip.Start + clip.Count - 1

    let tryPlan (source: IMotionPlanSource) actor tick (plan: byref<ActorPlan>) =
        tick >= 0 && source.TryCopyPlan(actor, { Tick = tick; Fraction = 0.0f }, &plan)

    let rootOf (plan: ActorPlan) =
        { Position = MotionInput.vector plan.Root.Position
          Yaw = MotionInput.facing plan.Root.Facing
          Velocity = MotionInput.vector plan.Root.Velocity
          Guard = plan.Root.Guard }

    /// Core's stride phase at a tick; past the frontier the latest plan's phase stands.
    let phaseAt (source: IMotionPlanSource) actor (tick: int) =
        let mutable plan = template

        if tryPlan source actor tick &plan then
            plan.Root.GaitPhase
        else
            0.0f

    /// Root at a fractional tick. Past the published frontier the source returns its latest plan, which is carried
    /// forward at its own velocity instead of freezing the trajectory.
    let rootAt (source: IMotionPlanSource) actor (time: float32) =
        let tick = int (floor time)
        let mutable plan = template

        if not (tryPlan source actor tick &plan) then
            ValueNone
        else
            let first = rootOf plan

            if plan.Tick < tick then
                let seconds = (time - float32 plan.Tick) * animation.TickSeconds
                let turn = Math.Clamp(plan.Root.AngularVelocity * seconds, -1.0f, 1.0f)

                ValueSome
                    { first with
                        Position = first.Position + first.Velocity * seconds
                        Yaw = first.Yaw + turn }
            else
                let fraction = time - float32 tick
                let mutable next = plan

                if fraction > 0.0f && tryPlan source actor (tick + 1) &next && next.Tick = tick + 1 then
                    let second = rootOf next

                    ValueSome
                        { Position = Vector3.Lerp(first.Position, second.Position, fraction)
                          Yaw = first.Yaw + Rotation.wrap (second.Yaw - first.Yaw) * fraction
                          Velocity = Vector3.Lerp(first.Velocity, second.Velocity, fraction)
                          Guard = first.Guard }
                else
                    ValueSome
                        { first with
                            Position = first.Position + first.Velocity * (fraction * animation.TickSeconds) }

    /// What he is still off Core's root by at a time on his way back from a dive, and how fast that closes.
    let homeward (act: BodyAct) (time: float32) =
        if time < act.Until || time >= act.Home then
            struct (Vector4.Zero, Vector4.Zero)
        else
            let span = act.Home - act.Until
            let u = (time - act.Until) / span
            let slope = -6.0f * u * (1.0f - u) / (span * animation.TickSeconds)
            struct (act.Away * (1.0f - eased u), act.Away * slope)

    /// Core's root, or on the way back from a dive the place he has actually got to.
    let standsAt (source: IMotionPlanSource) actor (chain: Chain) (time: float32) =
        rootAt source actor time
        |> ValueOption.map (fun root ->
            let struct (away, closing) = homeward chain.Act time

            { root with
                Position = root.Position + Vector3(away.X, 0.0f, away.Z)
                Yaw = root.Yaw + away.Y
                Velocity = root.Velocity + Vector3(closing.X, 0.0f, closing.Z) })

    /// How much of the body a dive has: all of it from the push-off until he is on his feet.
    let actWeight (act: BodyAct) (time: float32) =
        let within (ticks: float32) =
            eased (Math.Clamp(ticks * animation.TickSeconds / config.DiveBlendSeconds, 0.0f, 1.0f))

        min (within (time - act.From)) (within (act.Until - time))

    let decay (x0: Vector3) (v0: Vector3) seconds =
        SpringDamper.decayVec3 x0 v0 damping seconds

    let frameAt (chain: Chain) (time: float32) =
        let frame = chain.Frame + framesPerTick * chain.Rate * (time - float32 chain.Tick)
        min frame (float32 (clipLast (int chain.Frame)))

    let clipFirst frame = db.Clips[features.ClipOf[frame]].Start

    let catmullRom (p0: Vector3) (p1: Vector3) (p2: Vector3) (p3: Vector3) (t: float32) =
        let t2 = t * t
        let t3 = t2 * t

        0.5f
        * (2.0f * p1
           + (p2 - p0) * t
           + (2.0f * p0 - 5.0f * p1 + 4.0f * p2 - p3) * t2
           + (3.0f * p1 - p0 - 3.0f * p2 + p3) * t3)

    let catmullRom4 (p0: Vector4) (p1: Vector4) (p2: Vector4) (p3: Vector4) (t: float32) =
        let t2 = t * t
        let t3 = t2 * t

        0.5f
        * (2.0f * p1
           + (p2 - p0) * t
           + (2.0f * p0 - 5.0f * p1 + 4.0f * p2 - p3) * t2
           + (3.0f * p1 - p0 - 3.0f * p2 + p3) * t3)

    let slope4 (p0: Vector4) (p1: Vector4) (p2: Vector4) (p3: Vector4) (t: float32) =
        0.5f
        * ((p2 - p0)
           + 2.0f * (2.0f * p0 - 5.0f * p1 + 4.0f * p2 - p3) * t
           + 3.0f * (3.0f * p1 - p0 - 3.0f * p2 + p3) * t * t)

    let toVector (q: Quaternion) = Vector4(q.X, q.Y, q.Z, q.W)

    /// Control points of the spline through capture frames around `frame`, on the hemisphere of the earlier frame.
    let controls (frame: float32) joint =
        let f1 = int frame
        let last = clipLast f1
        let f2 = min (f1 + 1) last
        let f0 = max (clipFirst f1) (f1 - 1)
        let f3 = min last (f2 + 1)
        let p1 = toVector (db.Rotation(f1, joint))

        let aligned f =
            let p = toVector (db.Rotation(f, joint))
            if Vector4.Dot(p, p1) < 0.0f then -p else p

        struct (aligned f0, p1, aligned f2, aligned f3, frame - float32 f1)

    /// Rotations between capture frames follow a normalised Catmull-Rom spline through the frame quaternions.
    /// Piecewise slerp has a velocity jump at every frame, which fingertips and feet show as a flick when playback
    /// runs faster than capture or the display faster than 60 Hz; capture steps are small enough that the
    /// component-wise spline stays within a fraction of a degree of the tangent-space one at a fraction of its cost.
    let sampleRotation (frame: float32) joint =
        let struct (p0, p1, p2, p3, t) = controls frame joint
        let p = Vector4.Normalize(catmullRom4 p0 p1 p2 p3 t)
        Quaternion(p.X, p.Y, p.Z, p.W)

    let catmullRomSlope (p0: Vector3) (p1: Vector3) (p2: Vector3) (p3: Vector3) (t: float32) =
        0.5f
        * ((p2 - p0)
           + 2.0f * (2.0f * p0 - 5.0f * p1 + 4.0f * p2 - p3) * t
           + 3.0f * (3.0f * p1 - p0 - 3.0f * p2 + p3) * t * t)

    let samplePelvis (frame: float32) =
        let f1 = int frame
        let last = clipLast f1
        let f2 = min (f1 + 1) last
        let f0 = max (clipFirst f1) (f1 - 1)
        let f3 = min last (f2 + 1)
        catmullRom db.Pelvis[f0] db.Pelvis[f1] db.Pelvis[f2] db.Pelvis[f3] (frame - float32 f1)

    /// Parent-space angular velocity of the sampled spline, so a switch hands inertialization the velocity the
    /// viewer actually saw rather than a frame difference the spline never followed.
    let angularVelocity (frame: float32) rate joint =
        let struct (p0, p1, p2, p3, t) = controls frame joint
        let raw = catmullRom4 p0 p1 p2 p3 t
        let length = raw.Length()
        let q = raw / length
        let d = slope4 p0 p1 p2 p3 t
        let dq = (d - q * Vector4.Dot(q, d)) / length
        // ω = 2 q̇ q* in the parent frame, matching the left-multiplied inertialization offset.
        let w =
            Quaternion(dq.X, dq.Y, dq.Z, dq.W)
            * Quaternion.Conjugate(Quaternion(q.X, q.Y, q.Z, q.W))

        Vector3(w.X, w.Y, w.Z) * (2.0f * float32 db.RateHz * rate)

    let pelvisVelocity (frame: float32) rate =
        let f1 = int frame
        let last = clipLast f1
        let f2 = min (f1 + 1) last
        let f0 = max (clipFirst f1) (f1 - 1)
        let f3 = min last (f2 + 1)

        catmullRomSlope db.Pelvis[f0] db.Pelvis[f1] db.Pelvis[f2] db.Pelvis[f3] (frame - float32 f1)
        * (float32 db.RateHz * rate)

    /// Output pose of a chain: database frame with the decaying inertialization offset layered in parent space.
    let poseInto (chain: Chain) (frame: float32) (time: float32) stature (local: RigLocalPose[]) =
        for node = 0 to rig.Bind.Length - 1 do
            local[node] <-
                { rig.Bind[node] with
                    Translation = rig.Bind[node].Translation * stature }

        let seconds = max 0.0f ((time - float32 chain.SwitchTick) * animation.TickSeconds)

        for joint = 0 to joints - 1 do
            let struct (offset, _) = decay chain.OffsetX[joint] chain.OffsetV[joint] seconds

            local[nodes[joint]] <-
                { local[nodes[joint]] with
                    Rotation = Quaternion.Normalize(Rotation.exp offset * sampleRotation frame joint) }

        let struct (pelvisOffset, _) = decay chain.PelvisX chain.PelvisV seconds

        local[rig.Pelvis] <-
            { local[rig.Pelvis] with
                Translation = (samplePelvis frame + pelvisOffset) * stature }

    let wearMood (layer: MoodLayer) (local: RigLocalPose[]) share =
        let struct (start, frames) = moods[layer.Clip]
        let weight = layer.Weight * share

        if weight > 0.0f && frames > 0 then
            let frame = float32 start + (layer.Seconds * float32 db.RateHz) % float32 frames

            for joint in gestured do
                let node = nodes[joint]

                local[node] <-
                    { local[node] with
                        Rotation = Quaternion.Slerp(local[node].Rotation, sampleRotation frame joint, weight) }

    let leg foot =
        if foot = 0 then rig.LeftLeg else rig.RightLeg

    let poseQuery (query: float32[]) (frame: float32) =
        let row = int (MathF.Round frame) * features.Dimensions

        for dim = 12 to 23 do
            query[dim] <- features.Values[row + dim]

    let trajectoryQuery (query: float32[]) source actor (chain: Chain) =
        let tick = chain.Tick

        match standsAt source actor chain (float32 tick) with
        | ValueNone -> false
        | ValueSome now ->
            let mutable complete = true

            for k = 0 to MotionFeatures.futureFrames.Length - 1 do
                let ahead = float32 MotionFeatures.futureFrames[k] / framesPerTick

                match standsAt source actor chain (float32 tick + ahead) with
                | ValueSome future ->
                    let offset =
                        MotionFeatures.toLocal
                            now.Yaw
                            (Vector3(future.Position.X - now.Position.X, 0.0f, future.Position.Z - now.Position.Z))

                    let turn = Rotation.wrap (future.Yaw - now.Yaw)

                    let put i value =
                        let dim = k * 4 + i
                        query[dim] <- (value - features.Mean[dim]) * features.Scale[dim]

                    put 0 offset.X
                    put 1 offset.Z
                    put 2 (MathF.Sin turn)
                    put 3 (MathF.Cos turn)
                | ValueNone -> complete <- false

            let velocity =
                MotionFeatures.toLocal now.Yaw (Vector3(now.Velocity.X, 0.0f, now.Velocity.Z))

            query[24] <- (velocity.X - features.Mean[24]) * features.Scale[24]
            query[25] <- (0.0f - features.Mean[25]) * features.Scale[25]
            query[26] <- (velocity.Z - features.Mean[26]) * features.Scale[26]
            let angle = 2.0f * MathF.PI * phaseAt source actor tick
            query[27] <- (MathF.Sin angle - features.Mean[27]) * features.Scale[27]
            query[28] <- (MathF.Cos angle - features.Mean[28]) * features.Scale[28]

            let has guard =
                if now.Guard = guard then 1.0f else 0.0f

            query[29] <- (has GuardStance.Goalkeeping - features.Mean[29]) * features.Scale[29]
            query[30] <- (has GuardStance.Defending - features.Mean[30]) * features.Scale[30]
            complete

    let cycling source actor tick =
        match rootAt source actor (float32 tick) with
        | ValueSome root -> Vector2(root.Velocity.X, root.Velocity.Z).Length() > config.CyclingSpeed
        | ValueNone -> false

    let playbackRate source actor (chain: Chain) frame =
        let tick = chain.Tick

        match standsAt source actor chain (float32 tick) with
        | ValueSome root ->
            let core = Vector2(root.Velocity.X, root.Velocity.Z).Length()
            let captured = features.Speed[frame]

            // Near standstill the ratio is noise; the stance lock absorbs the remaining slip.
            let speedRate =
                if core < 0.3f || captured < 0.3f then
                    1.0f
                else
                    core / captured

            // While Core's legs cycle, cadence rules: the capture plays at Core's stride rate plus a correction that
            // closes the phase gap, so the foot reaches the ball on the step Core touched it. Stride length then
            // differs from Core's by the speed mismatch, which the stance locks absorb.
            let captureCycles = features.PhaseRate[frame] * float32 db.RateHz

            let rate =
                if
                    cycling source actor tick
                    && captureCycles > 0.0f
                    && not (Single.IsNaN features.Phase[frame])
                then
                    let now = phaseAt source actor tick
                    let ahead = phaseAt source actor (tick + 1) - now
                    let coreCycles = (ahead - MathF.Floor ahead) / animation.TickSeconds
                    let gap = now - features.Phase[frame]
                    let gap = gap - MathF.Round gap
                    let correction = gap / config.PhaseLockSeconds / captureCycles

                    // Walking strides are long relative to cadence changes, so speed keeps the soles honest there
                    // and phase only nudges; running stance is short enough that cadence can lead.
                    if core >= config.RunningSpeed then
                        coreCycles / captureCycles + correction
                    else
                        speedRate + correction
                else
                    speedRate

            Math.Clamp(rate, config.MinPlaybackRate, config.MaxPlaybackRate)
        | ValueNone -> 1.0f

    let slew current target =
        let limit =
            config.RateSlewPerSecond
            * animation.TickSeconds
            * float32 config.SearchIntervalTicks

        Math.Clamp(target, current - limit, current + limit)

    /// Switches the chain to a new frame at its current tick, carrying the visible pose through an offset.
    let switchTo (chain: Chain) (target: int) =
        let tick = float32 chain.Tick
        let seconds = max 0.0f ((tick - float32 chain.SwitchTick) * animation.TickSeconds)
        let source = chain.Frame

        for joint = 0 to joints - 1 do
            let struct (x, v) = decay chain.OffsetX[joint] chain.OffsetV[joint] seconds
            let visible = Rotation.exp x * sampleRotation source joint
            let destination = db.Rotation(target, joint)
            chain.OffsetX[joint] <- Rotation.log (Quaternion.Normalize(visible * Quaternion.Conjugate destination))

            chain.OffsetV[joint] <-
                v + angularVelocity source chain.Rate joint
                - angularVelocity (float32 target) 1.0f joint

        let struct (px, pv) = decay chain.PelvisX chain.PelvisV seconds
        let sourceVelocity = pelvisVelocity source chain.Rate
        let targetVelocity = pelvisVelocity (float32 target) 1.0f
        chain.PelvisX <- px + samplePelvis source - db.Pelvis[target]
        chain.PelvisV <- pv + sourceVelocity - targetVelocity
        chain.SwitchTick <- chain.Tick
        chain.Frame <- float32 target

    let start (scratch: EvalScratch) source actor (chain: Chain) =
        if not (trajectoryQuery scratch.QueryPadded source actor chain) then
            false
        else
            Interlocked.Increment(&searches) |> ignore

            let mask =
                if cycling source actor chain.Tick then
                    MotionFeatures.trajectoryOnly
                else
                    MotionFeatures.trajectoryOnlyStill

            let struct (best, _) =
                MotionFeatures.search features scratch.QueryPadded mask Single.MaxValue

            if best < 0 then
                false
            else
                chain.Frame <- float32 best
                chain.SwitchTick <- chain.Tick

                chain.Rate <- slew chain.Rate (playbackRate source actor chain best)
                chain.Switched <- true
                true

    let strikeNotice = int (config.StrikeMinLeadSeconds / animation.TickSeconds)
    let strikeLead = int (config.StrikeLeadSeconds / animation.TickSeconds)
    let touchLead = int (config.TouchLeadSeconds / animation.TickSeconds)

    /// How far he turns from Core's facing to look along the line the ball leaves on.
    let kickTurn (root: RootState) (touch: BallTouch) =
        if touch.Outgoing.X * touch.Outgoing.X + touch.Outgoing.Z * touch.Outgoing.Z < 1.0f then
            0.0f
        else
            Math.Clamp(
                Rotation.wrap (MathF.Atan2(touch.Outgoing.X, touch.Outgoing.Z) - root.Yaw),
                -config.AddressMaxTurn,
                config.AddressMaxTurn
            )

    /// Where the boot meets the ball: Core's point, and for a kick the side of the ball away from where it goes.
    let contactPoint (touch: BallTouch) =
        let line = Vector3(touch.Outgoing.X, 0.0f, touch.Outgoing.Z)

        if touch.Family <> MotionFamily.FootStrike || line.LengthSquared() < 1.0f then
            touch.Point
        else
            let toCentre = touch.Centre - touch.Point
            let across = Vector2(toCentre.X, toCentre.Z).Length()
            let point = touch.Centre - Vector3.Normalize line * across
            Vector3(point.X, touch.Point.Y, point.Z)

    /// Core's root with the kick's turn and shift on it.
    let setRoot (offset: Vector4) (root: RootState) =
        { root with
            Position = root.Position + Vector3(offset.X, 0.0f, offset.Z)
            Yaw = root.Yaw + offset.Y }

    /// Where he has to be at the touch of the kick he is setting himself for.
    let addressAt (address: KickAddress) (root: RootState) =
        Vector4(address.Shift.X, address.Turn + Rotation.wrap (address.Facing - root.Yaw), address.Shift.Z, 1.0f)

    /// The clip's frame at a time: down onto the contact, on to where he lies still, and up when it is time.
    let actFrame (act: BodyAct) (time: float32) =
        if time <= act.Contact then
            let u = (time - act.From) / max 1.0f (act.Contact - act.From)
            act.Frame + (act.ContactFrame - act.Frame) * Math.Clamp(u, 0.0f, 1.0f)
        elif time <= act.Rise then
            min act.HeldFrame (act.ContactFrame + (time - act.Contact) * framesPerTick)
        else
            min act.LastFrame (act.HeldFrame + (time - act.Rise) * framesPerTick)

    /// Where an action has him at a time, given Core's root then.
    let actPlace (act: BodyAct) (root: RootState) stature (time: float32) =
        let frame = actFrame act time
        let origin = if act.Carried then root.Position else act.Origin

        let first = int act.Frame
        let before = int frame
        let after = min (before + 1) (clipLast before)

        let ground index =
            Vector3(db.GroundX[index], 0.0f, db.GroundZ[index])

        let path =
            Vector3.Lerp(ground before, ground after, frame - float32 before) - ground first

        let closed =
            eased (Math.Clamp((time - act.From) / max 1.0f (act.Contact - act.From), 0.0f, 1.0f))

        MotionFeatures.toWorld origin.X origin.Z act.Yaw (path * stature)
        + act.Miss * closed

    /// One tick of an action, or of the way back from one: he is where the clip takes him, whatever Core's root does.
    let settleAct (chain: Chain) (root: RootState) stature tick =
        let act = chain.Act
        let time = float32 tick
        chain.SetBefore <- chain.Set

        let struct (offset, velocity) =
            if time <= act.Until then
                let place = actPlace act root stature time
                let known = chain.Set.Offset.Y

                let turned =
                    eased (Math.Clamp((time - act.From) * animation.TickSeconds / config.DiveTurnSeconds, 0.0f, 1.0f))

                let yaw = known + Rotation.wrap (act.Yaw - root.Yaw - known) * turned

                let offset =
                    Vector4(place.X - root.Position.X, yaw, place.Z - root.Position.Z, 1.0f)

                struct (offset, (offset - chain.Set.Offset) / animation.TickSeconds)
            else
                homeward act time

        chain.Set <-
            { chain.Set with
                Offset = offset
                OffsetVelocity = velocity }

        if time >= act.Until && act.Home <= act.Until then
            let away = Vector4(offset.X, Rotation.wrap offset.Y, offset.Z, 0.0f)
            let distance = Vector2(away.X, away.Z).Length()

            let seconds =
                max
                    config.AddressReleaseSeconds
                    (max (distance / config.DiveReturnSpeed) (abs away.Y / config.AddressTurnRate * 2.0f))

            chain.Set <-
                { chain.Set with
                    Offset = away
                    OffsetVelocity = Vector4.Zero }

            chain.SetBefore <-
                { chain.SetBefore with
                    Offset = chain.SetBefore.Offset + Vector4(0.0f, away.Y - offset.Y, 0.0f, 0.0f) }

            chain.Act <-
                { act with
                    Until = time
                    Home = time + seconds / animation.TickSeconds
                    Away = away }

    /// One tick of setting himself for a kick: there a little before the touch, held through it, and back to Core's root.
    let settle (chain: Chain) (root: RootState) tick =
        let address = chain.Address
        let after = float32 (tick - address.Tick) * animation.TickSeconds
        chain.SetBefore <- chain.Set

        let struct (seconds, target) =
            if after <= config.AddressHoldSeconds then
                struct (-config.AddressSettleSeconds - after, addressAt address root)
            else
                struct (config.AddressHoldSeconds + config.AddressReleaseSeconds - after, Vector4.Zero)

        chain.Set <-
            FootReach.advance
                animation.TickSeconds
                (max animation.TickSeconds (seconds + animation.TickSeconds))
                target
                Vector4.Zero
                chain.Set

    /// The next strike or reception whose contact falls within the lead from this step.
    let strikeAhead (source: IMotionPlanSource) actor (chain: Chain) =
        let mutable found = ValueNone

        for foot = 0 to 1 do
            let mutable touch = BallTouch.None
            let mutable after = chain.Tick
            let until = chain.Tick + strikeLead

            while source.TryTouch(actor, (foot = 0), after, until, &touch) do
                after <- touch.Tick

                if
                    (touch.Family = MotionFamily.FootStrike
                     || touch.Family = MotionFamily.Trap
                     || touch.Family = MotionFamily.Reception)
                    && touch.TaskId <> chain.ActionTask
                    && touch.Tick - chain.Tick >= strikeNotice
                then
                    match found with
                    | ValueSome(struct (_, known: BallTouch)) when known.Tick <= touch.Tick -> ()
                    | _ -> found <- ValueSome(struct (foot, touch))

                    after <- until

        found

    /// The kick of this foot closest to the swing Core's ball speed asks for and to the way the player arrives at the
    /// ball, seen from the line it leaves on; ties keep the earlier one, so the choice is a pure function of the inputs.
    /// A reception is chosen by its approach alone, and only within ReceptionMaxSpeedMismatch of the receiver's speed.
    let chooseStrike source actor (chain: Chain) foot (touch: BallTouch) =
        let swing = touch.Outgoing.Length() / config.StrikeBallPerFootSpeed
        let kick = touch.Family = MotionFamily.FootStrike

        let family =
            if kick then
                MotionFamily.FootStrike
            else
                MotionFamily.Reception

        let speed =
            match rootAt source actor (float32 chain.Tick) with
            | ValueSome root -> Vector2(root.Velocity.X, root.Velocity.Z).Length()
            | ValueNone -> 0.0f

        let arriving =
            match rootAt source actor (float32 touch.Tick) with
            | ValueSome root when kick ->
                let line = root.Yaw + kickTurn root touch
                let local = MotionFeatures.toLocal line root.Velocity
                Vector2(local.X, local.Z)
            | _ -> Vector2.Zero

        let mutable best = -1
        let mutable bestCost = Single.MaxValue

        for index = 0 to features.Strikes.Length - 1 do
            let strike = features.Strikes[index]

            if strike.Foot = foot && strike.Family = family then
                let cost =
                    if kick then
                        max 0.0f (abs (strike.FootSpeed - swing) - config.StrikeSwingTolerance)
                        + config.StrikeApproachWeight * Vector2.Distance(strike.Approach, arriving)
                    else
                        let mismatch = abs (features.Speed[(strike.Entry + strike.Contact) / 2] - speed)

                        if mismatch <= config.ReceptionMaxSpeedMismatch then
                            mismatch
                        else
                            Single.MaxValue

                if cost < bestCost then
                    best <- index
                    bestCost <- cost

        best

    /// How he sets himself for a kick: turned to the line the ball leaves on, and moved so that it lies where the clip's
    /// boot meets it. The legs then keep the clip's shape instead of stretching after the ball.
    let addressFor source actor (chain: Chain) (scratch: EvalScratch) (strike: MotionStrike) (touch: BallTouch) =
        let mutable plan = template

        match rootAt source actor (float32 touch.Tick) with
        | ValueSome root when tryPlan source actor chain.Tick &plan ->
            let seconds =
                float32 (touch.Tick - chain.Tick) * animation.TickSeconds
                - config.AddressSettleSeconds

            let stature = plan.Root.Morphology.Height / 1.8f
            let most = max 0.0f seconds * config.AddressTurnRate
            let turn = Math.Clamp(kickTurn root touch, -most, most)
            let yaw = root.Yaw + turn
            MotionFeatures.framePose db rig nodes stature strike.Contact scratch.GoalLocal
            MotionFeatures.forward rig scratch.GoalLocal scratch.GoalWorld
            let leg = leg strike.Foot
            let ankle = scratch.GoalWorld[leg.End]

            let sole =
                FootReach.sole
                    config.BootLength
                    config.BootHalfWidth
                    config.BootContactHeight
                    stature
                    (yaw + FootContact.yaw leg ankle)
                    (contactPoint touch)
                    touch.Centre

            let played =
                MotionFeatures.toWorld root.Position.X root.Position.Z yaw (FootContact.place leg ankle stature)

            let away = Vector3(sole.X - played.X, 0.0f, sole.Z - played.Z)

            let furthest =
                min (config.AddressMaxShift * stature) (max 0.0f seconds * config.AddressShiftRate)

            let distance = away.Length()

            { Tick = touch.Tick
              Facing = root.Yaw
              Turn = turn
              Shift =
                if distance > furthest then
                    away * (furthest / distance)
                else
                    away }
        | _ -> KickAddress.None

    /// The dive or fall Core has told of that he has not gone into yet.
    let actAhead (source: IMotionPlanSource) actor (chain: Chain) (plan: byref<ActorPlan>) =
        tryPlan source actor chain.Tick &plan
        && plan.Body.Active
        && plan.Body.TaskId <> chain.Act.TaskId
        && (plan.Body.Kind = BodyKind.Fall
            || (plan.Body.Kind = BodyKind.Dive
                && plan.Hands.IsKeeper
                && plan.Hands.TaskId = plan.Body.TaskId))

    /// Which dive takes him nearest the ball from where he stands, and how he has to be turned and moved for it.
    let diveFor source actor (chain: Chain) (plan: ActorPlan) =
        let stature = plan.Root.Morphology.Height / 1.8f
        let contact = max plan.Body.Ground (plan.Body.Start + 1.0f)

        let longest =
            let mutable frames = 0

            for strike in features.Strikes do
                if strike.Family = MotionFamily.Goalkeeper then
                    frames <- max frames (strike.Contact - strike.Entry)

            float32 frames / framesPerTick

        let due = max plan.Body.Start (contact - longest)
        let now = float32 chain.Tick

        if now < due - 0.5f * float32 config.SearchIntervalTicks then
            struct (-1, BodyAct.None)
        else
            // Joined half way through, after a seek, the dive is the one he set off on.
            let late = now - due > 2.0f * float32 config.SearchIntervalTicks
            let from = if late then due else now

            let origin =
                match rootAt source actor from with
                | ValueSome root when late -> root
                | ValueSome root -> setRoot chain.Set.Offset root
                | ValueNone -> rootOf plan

            let lead = max 0.0f (contact - from) * framesPerTick
            let ball: Vector3 = plan.Hands.Ball - origin.Position
            let bearing (v: Vector3) = MathF.Atan2(v.X, v.Z)

            let gloves (strike: MotionStrike) =
                let first = max strike.Entry (strike.Contact - int (MathF.Round lead))

                stature
                * (strike.Gloves
                   + Vector3(
                       db.GroundX[strike.Contact] - db.GroundX[first],
                       0.0f,
                       db.GroundZ[strike.Contact] - db.GroundZ[first]
                   ))

            let mutable best = -1
            let mutable bestCost = Single.MaxValue

            for index = 0 to features.Strikes.Length - 1 do
                let strike = features.Strikes[index]

                if strike.Family = MotionFamily.Goalkeeper then
                    let reach = gloves strike
                    let turn = Rotation.wrap (bearing ball - bearing reach - origin.Yaw)

                    let cost =
                        abs (reach.Y - ball.Y)
                        + abs (Vector2(reach.X, reach.Z).Length() - Vector2(ball.X, ball.Z).Length())
                        + config.DiveTurnWeight * abs turn

                    if cost < bestCost then
                        best <- index
                        bestCost <- cost

            if best < 0 then
                struct (-1, BodyAct.None)
            else
                let strike = features.Strikes[best]
                let reach = gloves strike
                let yaw = bearing ball - bearing reach
                let played = Vector3.Transform(reach, Matrix4x4.CreateRotationY yaw)
                let miss = Vector3(ball.X - played.X, 0.0f, ball.Z - played.Z)
                let distance = miss.Length()
                let first = max strike.Entry (strike.Contact - int (MathF.Round lead))

                struct (best,
                        { BodyAct.None with
                            TaskId = plan.Body.TaskId
                            Frame = float32 first
                            From = from
                            Contact = contact
                            ContactFrame = float32 strike.Contact
                            HeldFrame = float32 strike.Exit
                            LastFrame = float32 strike.Exit
                            Rise = Single.MaxValue
                            // A whole tick, since the way back starts on the one he is up at.
                            Until = MathF.Ceiling(contact + float32 (strike.Exit - strike.Contact) / framesPerTick)
                            Origin = origin.Position
                            Yaw = yaw
                            Miss =
                                if distance > config.DiveMaxShift then
                                    miss * (config.DiveMaxShift / distance)
                                else
                                    miss })

    /// When a man who is down gets up: on his feet as Core has him free, and not before he has come to rest.
    let risingAt (plan: ActorPlan) (act: BodyAct) =
        let lands = act.Contact + (act.HeldFrame - act.ContactFrame) / framesPerTick
        let up = (act.LastFrame - act.HeldFrame) / framesPerTick
        let rise = max lands (plan.Body.Finish - up)
        struct (rise, MathF.Ceiling(rise + up))

    /// The fall whose way over is nearest the push, turned the rest of the way to it.
    let fallFor source actor (chain: Chain) (plan: ActorPlan) =
        let from = plan.Body.Start

        let yaw =
            match rootAt source actor (float32 chain.Tick) with
            | ValueSome root -> root.Yaw + chain.Set.Offset.Y
            | ValueNone -> (rootOf plan).Yaw

        let push = MathF.Atan2(plan.Body.Direction.X, plan.Body.Direction.Y)
        let mutable best = -1
        let mutable bestTurn = Single.MaxValue

        for index = 0 to features.Strikes.Length - 1 do
            let strike = features.Strikes[index]

            if strike.Family = MotionFamily.Fall then
                let over = MathF.Atan2(strike.Approach.X, strike.Approach.Y)
                let turn = Rotation.wrap (push - over - yaw)

                if abs turn < abs bestTurn then
                    best <- index
                    bestTurn <- turn

        if best < 0 then
            struct (-1, BodyAct.None)
        else
            let strike = features.Strikes[best]

            let act =
                { BodyAct.None with
                    TaskId = plan.Body.TaskId
                    Frame = float32 strike.Entry
                    From = from
                    Contact = max plan.Body.Ground (from + 1.0f)
                    ContactFrame = float32 strike.Contact
                    HeldFrame = float32 strike.Rise
                    LastFrame = float32 strike.Exit
                    Carried = true
                    Yaw = yaw + bestTurn }

            let struct (rise, until) = risingAt plan act
            struct (best, { act with Rise = rise; Until = until })

    /// Rate that brings `frame` to the strike's contact frame exactly at Core's commit.
    let strikeRate (chain: Chain) (strike: MotionStrike) =
        let remaining = (chain.ActionContact - float32 chain.Tick) * framesPerTick

        if remaining <= 0.0f then
            1.0f
        else
            Math.Clamp((float32 strike.Contact - chain.Frame) / remaining, config.StrikeMinRate, config.StrikeMaxRate)

    /// Plays a strike in place of the search: entered when one is ahead, warped onto its contact, and left
    /// after the follow-through, when the search takes over again through the usual inertialized switch.
    /// Returns whether the action owns this step, and whether it switched clips.
    let actionStep (scratch: EvalScratch) source actor (chain: Chain) =
        let follow () =
            chain.Rate <- strikeRate chain features.Strikes[chain.Action]
            struct (true, false)

        let mutable plan = template

        let struct (acting, act) =
            if actAhead source actor chain &plan then
                if plan.Body.Kind = BodyKind.Fall then
                    fallFor source actor chain plan
                else
                    diveFor source actor chain plan
            else
                struct (-1, BodyAct.None)

        let playing =
            chain.Action >= 0 && chain.Frame < float32 features.Strikes[chain.Action].Exit

        // The clip plays at whatever rate has it on the action's frame by the next step.
        let carry () =
            let ahead = float32 chain.Tick + float32 config.SearchIntervalTicks

            chain.Rate <-
                (actFrame chain.Act ahead - chain.Frame)
                / (framesPerTick * float32 config.SearchIntervalTicks)

        // Core may want him away before he has quite straightened up: once his feet are under him that becomes a step.
        let steps = float32 chain.Tick + config.DiveBlendSeconds / animation.TickSeconds

        if
            chain.Act.Carried
            && steps < chain.Act.Until
            && float32 chain.Tick
               >= chain.Act.Until - config.FallWalkOffSeconds / animation.TickSeconds
        then
            match rootAt source actor (float32 chain.Tick) with
            | ValueSome root when Vector2(root.Velocity.X, root.Velocity.Z).Length() > config.FallWalkOffSpeed ->
                chain.Act <-
                    { chain.Act with
                        Until = MathF.Ceiling steps }
            | _ -> ()

        if acting >= 0 && float32 chain.Tick < act.Until then
            switchTo chain (int (MathF.Round(actFrame act (float32 chain.Tick))))
            Interlocked.Increment(&strikes) |> ignore
            chain.Action <- acting
            chain.ActionContact <- act.Contact
            chain.ActionTask <- act.TaskId
            chain.Act <- act
            carry ()
            struct (true, true)
        // A man in the air or on the grass finishes that. Once he has played a ball with his feet the next one may cut its
        // follow-through short: a ball taken down is passed on.
        elif chain.Action >= 0 && float32 chain.Tick < chain.Act.Until then
            // Core may keep him down longer than it first said, for an injury.
            if
                chain.Act.Carried
                && float32 chain.Tick < chain.Act.Rise
                && tryPlan source actor chain.Tick &plan
                && plan.Body.TaskId = chain.Act.TaskId
            then
                let struct (rise, until) = risingAt plan chain.Act

                chain.Act <-
                    { chain.Act with
                        Rise = max rise (float32 chain.Tick)
                        Until = until }

            carry ()
            struct (true, false)
        elif
            playing
            && (float32 chain.Tick - chain.ActionContact) * animation.TickSeconds
               <= config.AddressHoldSeconds
        then
            follow ()
        else
            let next =
                match strikeAhead source actor chain with
                | ValueSome(struct (foot, touch)) -> struct (chooseStrike source actor chain foot touch, foot, touch)
                | ValueNone -> struct (-1, 0, chain.Balls[0])

            match next with
            | struct (index, _, touch) when index >= 0 ->
                let strike = features.Strikes[index]
                let need = float32 (touch.Tick - chain.Tick) * framesPerTick
                let lead = min need (float32 (strike.Contact - strike.Entry))
                switchTo chain (strike.Contact - int (MathF.Round lead))
                Interlocked.Increment(&strikes) |> ignore
                chain.Action <- index
                chain.ActionContact <- float32 touch.Tick
                chain.ActionTask <- touch.TaskId

                if touch.Family = MotionFamily.FootStrike then
                    chain.Address <- addressFor source actor chain scratch strike touch

                chain.Rate <- strikeRate chain strike
                struct (true, true)
            | _ when playing -> follow ()
            | _ ->
                chain.Action <- -1
                struct (false, false)

    let step (scratch: EvalScratch) source actor (chain: Chain) tick =
        let advanced =
            chain.Frame + framesPerTick * chain.Rate * float32 (tick - chain.Tick)

        chain.Tick <- tick
        let continuing = min (int (MathF.Round advanced)) (clipLast (int chain.Frame))

        let horizon =
            framesPerTick * config.MaxPlaybackRate * float32 config.SearchIntervalTicks

        let exhausted = float32 continuing + horizon >= float32 (clipLast (int chain.Frame))
        chain.Frame <- min advanced (float32 (clipLast (int chain.Frame)))

        let struct (acting, actionSwitched) = actionStep scratch source actor chain

        // A leg about to meet the ball finishes the swing it is on.
        let touching =
            let near foot =
                let away = chain.Balls[foot].Tick - chain.Tick
                away >= -config.SearchIntervalTicks / 2 && away <= config.SearchIntervalTicks

            near 0 || near 1

        let switched =
            if acting then
                actionSwitched
            elif trajectoryQuery scratch.QueryPadded source actor chain then
                poseQuery scratch.QueryPadded chain.Frame
                Interlocked.Increment(&searches) |> ignore

                let mask =
                    if cycling source actor chain.Tick then
                        MotionFeatures.full
                    else
                        MotionFeatures.fullStill

                let candidate = Array.BinarySearch(features.Candidates, continuing) >= 0

                let stay =
                    if exhausted || not candidate then
                        Single.MaxValue
                    else
                        MotionFeatures.cost features scratch.QueryPadded mask continuing

                // A gait just entered has to be allowed its step: re-deciding every tenth of a second between clips that
                // fit about as well played two walks at once and finished neither's stride.
                let settled =
                    float32 (chain.Tick - chain.SwitchTick) * animation.TickSeconds
                    / config.DwellSeconds

                // Out of step with Core it would play the ball with the wrong foot, whatever it has just entered.
                let inStep =
                    let gap = phaseAt source actor chain.Tick - features.Phase[continuing]

                    not (cycling source actor chain.Tick)
                    || abs (gap - MathF.Round gap) < config.DwellPhaseGap

                let margin =
                    if inStep then
                        config.SwitchMargin + config.DwellMargin * max 0.0f (1.0f - settled)
                    else
                        config.SwitchMargin

                // Only a candidate beating the margin can be taken, so the search may prune against it directly.
                let limit =
                    if stay = Single.MaxValue then
                        Single.MaxValue
                    else
                        stay - margin

                let struct (best, bestCost) =
                    MotionFeatures.search features scratch.QueryPadded mask limit

                lastStay <- stay
                lastBest <- bestCost
                lastForced <- exhausted || not candidate

                let nearby =
                    best >= 0
                    && features.ClipOf[best] = features.ClipOf[continuing]
                    && abs (best - continuing) < config.MinimumJumpFrames

                if
                    best >= 0
                    && (exhausted || (not nearby && not touching && bestCost < stay - margin))
                then
                    switchTo chain best
                    true
                else
                    false
            else
                false

        chain.Switched <- switched

        // An action's rate is its time-warp onto Core's commit; slewing it would land the contact late.
        if not acting then
            chain.Rate <- slew chain.Rate (playbackRate source actor chain (int chain.Frame))

    let xyz (v: Vector4) : Vector3 = Vector3(v.X, v.Y, v.Z)

    /// Where a pose has the sole and which way it points, in the actor's frame: the capture's own place when he
    /// travels, his stance when he stands.
    let soleOf (world: Matrix4x4[]) foot (stature: float32) standing (halfWidth: float32) (stagger: float32) =
        let leg = leg foot
        let ankle = world[leg.End]
        let pelvis = world[rig.Pelvis].Translation
        let side = if foot = 0 then 1.0f else -1.0f
        let stance = Vector3(pelvis.X + side * halfWidth, 0.0f, pelvis.Z + side * stagger)
        let toeOut = side * Rotation.wrap (FootContact.yaw leg ankle)
        let natural = Math.Clamp(toeOut, config.StandingToeOutMin, config.StandingToeOutMax)
        let toeOut = max toeOut -config.MovingToeInMax

        struct (Vector3.Lerp(FootContact.place leg ankle stature, stance, (standing: float32)),
                side * (toeOut + (natural - toeOut) * standing))

    /// One tick of a foot's way to the next ball it plays. The swing it is on is followed to the instant of the touch,
    /// and what its boot would miss the ball by there is closed over the time left; afterwards it is let go of.
    let reach
        (source: IMotionPlanSource)
        actor
        (chain: Chain)
        (scratch: EvalScratch)
        tick
        foot
        (stature: float32)
        standing
        halfWidth
        stagger
        =
        let mutable touch = BallTouch.None
        let known: BallTouch = chain.Balls[foot]
        let state = chain.Reach[foot]
        chain.ReachBefore[foot] <- state

        // A touch learned of as it happens is shown as the capture has it: there is no time left to go to the ball.
        if
            known.Tick < tick
            && source.TryTouch(actor, (foot = 0), tick, tick + touchLead, &touch)
            && touch.Tick - tick >= 3
        then
            chain.Balls[foot] <- touch

        let ball = chain.Balls[foot]
        let dt = animation.TickSeconds

        let struct (seconds, offset, lunge) =
            if ball.Tick >= tick then
                let standsAt =
                    rootAt source actor (float32 ball.Tick)
                    |> ValueOption.map (fun root ->
                        if ball.Tick = chain.Address.Tick then
                            setRoot (addressAt chain.Address root) root
                        else
                            root)

                match standsAt with
                | ValueNone -> struct (config.TouchRecoverSeconds, Vector4.Zero, Vector4.Zero)
                | ValueSome root ->
                    let seconds = float32 (ball.Tick - tick + 1) * dt
                    let time = float32 ball.Tick
                    poseInto chain (frameAt chain time) time stature scratch.GoalLocal
                    MotionFeatures.forward rig scratch.GoalLocal scratch.GoalWorld

                    let struct (local, yaw) =
                        soleOf scratch.GoalWorld foot stature standing halfWidth stagger

                    let toWorld = MotionFeatures.toWorld root.Position.X root.Position.Z root.Yaw

                    let gap =
                        let foot = chain.Feet[foot]

                        if foot.Planted then
                            Vector3.Zero
                        else
                            let struct (left, _) =
                                SpringDamper.decayVec3
                                    foot.Gap
                                    foot.GapVelocity
                                    (SpringDamper.halfLifeToDamping config.Footwork.SwingHalfLife)
                                    seconds

                            left

                    let surface = BallInteraction.resolveSurface ball root.Yaw
                    let touchDir = BallInteraction.touchDirection ball root.Yaw

                    let sole =
                        BallInteraction.bootSoleTarget
                            config.BallInteraction
                            surface
                            ball.LeftFoot
                            stature
                            config.BootLength
                            config.BootHalfWidth
                            config.BootContactHeight
                            root.Yaw
                            (root.Yaw + yaw)
                            (contactPoint ball)
                            ball.Centre
                            touchDir

                    let leg = leg foot
                    let hipLocal = scratch.GoalWorld[leg.Upper].Translation

                    let hip =
                        toWorld hipLocal + MotionBiomechanics.hips config.Posture stature chain.Posture

                    let length =
                        0.97f
                        * (Vector3.Distance(hipLocal, scratch.GoalWorld[leg.Lower].Translation)
                           + Vector3.Distance(
                               scratch.GoalWorld[leg.Lower].Translation,
                               scratch.GoalWorld[leg.End].Translation
                           ))

                    // What the leg spans over the grass with the hips as low as a reach takes them.
                    let height =
                        max 0.0f (hip.Y - animation.PelvisMaxDrop * stature - sole.Y - 0.085f * stature)

                    let span = MathF.Sqrt(max 0.0f (length * length - height * height))
                    let away = Vector3(sole.X - hip.X, 0.0f, sole.Z - hip.Z)
                    let distance = away.Length()

                    // Sliding, the whole body goes down after the leg.
                    let beyond =
                        if ball.Family = MotionFamily.SlidingTackle then
                            0.0f
                        else
                            max 0.0f (distance - span)

                    let lunge = min beyond (config.LungeReach * stature)

                    let direction = if distance > 1e-4f then away / distance else Vector3.Zero

                    let sole = sole - direction * (beyond - lunge)

                    let swing =
                        toWorld local + MotionBiomechanics.counter config.Posture stature chain.Posture

                    struct (seconds, Vector4(sole - swing - gap, 1.0f), Vector4(direction * lunge, 0.0f))
            else
                struct (max dt (float32 (ball.Tick - tick + 1) * dt + config.TouchRecoverSeconds),
                        Vector4.Zero,
                        Vector4.Zero)

        chain.Reach[foot] <- FootReach.advance dt seconds offset lunge state

    /// One tick of the body between the search and the solve: where the capture puts each foot on the pitch, what
    /// each foot does about it, and the weight and gaze the tick leaves the body with.
    let feet source actor (chain: Chain) (scratch: EvalScratch) tick (goals: FootGoal[]) =
        match rootAt source actor (float32 tick) with
        | ValueNone -> false
        | ValueSome core ->
            let mutable plan = template
            tryPlan source actor tick &plan |> ignore
            let stature = plan.Root.Morphology.Height / 1.8f

            if
                chain.Act.TaskId <> 0UL
                && (float32 tick <= chain.Act.Until || float32 tick < chain.Act.Home)
            then
                settleAct chain core stature tick
            else
                settle chain core tick

            let root =
                let struct (_, closing) = homeward chain.Act (float32 tick)
                let root = setRoot chain.Set.Offset core

                { root with
                    Velocity = root.Velocity + Vector3(closing.X, 0.0f, closing.Z) }

            let time = float32 tick
            let speed = Vector2(root.Velocity.X, root.Velocity.Z).Length()

            let still =
                1.0f
                - Math.Clamp((speed - 0.5f * config.CyclingSpeed) / config.CyclingSpeed, 0.0f, 1.0f)

            let rate = animation.TickSeconds / config.StandingBlendSeconds
            chain.StandingBefore <- chain.Standing

            chain.Standing <-
                if chain.FeetTick <= chain.Start then
                    still
                else
                    Math.Clamp(still, chain.Standing - rate, chain.Standing + rate)

            let standing = chain.Standing * chain.Standing * (3.0f - 2.0f * chain.Standing)

            // A straight leg under upright hips cannot reach out to a ball: he has bent his knees before he plays it.
            let striking =
                let near foot =
                    let away = float32 (chain.Balls[foot].Tick - tick) * animation.TickSeconds
                    away <= 1.5f * config.Carriage.ReleaseSeconds && away >= 0.0f

                near 0 || near 1

            let struct (hang, grip) =
                // A throw or a fall takes the body over by its own blend when it is posed. Letting go here as well, from
                // the tick it was planned, moved him before it began and after it was over.
                if plan.Root.Guard <> GuardStance.Relaxed then
                    struct (0.0f, config.Carriage.GuardGrip)
                elif striking then
                    struct (0.0f, config.Carriage.RunningGrip)
                else
                    struct (still, Single.Lerp(config.Carriage.RunningGrip, config.Carriage.RestingGrip, still))

            chain.HangBefore <- chain.Hang
            chain.GripBefore <- chain.Grip

            if chain.FeetTick <= chain.Start then
                chain.Hang <- hang
                chain.Grip <- grip
            else
                let rate = animation.TickSeconds / config.Carriage.BlendSeconds
                let release = animation.TickSeconds / config.Carriage.ReleaseSeconds
                chain.Hang <- Math.Clamp(hang, chain.Hang - (if striking then release else rate), chain.Hang + rate)
                chain.Grip <- Math.Clamp(grip, chain.Grip - rate, chain.Grip + rate)

            let character = Character.ofSeed plan.Seed
            let halfWidth = 0.5f * (config.AlertStanceWidth + character.StanceWidth) * stature
            let stagger = 0.5f * character.Bias * config.IdleStanceStagger * stature

            for foot = 0 to 1 do
                reach source actor chain scratch tick foot stature standing halfWidth stagger

            let frame = frameAt chain time
            poseInto chain frame time stature scratch.GoalLocal
            // The hips the feet answer to are the ones he stands on, not the captured crouch.
            carriage.Stand(
                scratch.GoalLocal,
                Repose.at config.Carriage plan.Seed (time * animation.TickSeconds),
                stature,
                eased chain.Hang,
                1.0f
            )

            MotionFeatures.forward rig scratch.GoalLocal scratch.GoalWorld
            let world = scratch.GoalWorld

            // Off the ground, or with the body thrown about, no foot stands; the ball task owns the foot it uses.
            let supported = root.Position.Y < 0.02f && actWeight chain.Act time < 0.5f

            for foot = 0 to 1 do
                let leg = leg foot
                let ankle = world[leg.End]
                let side = if foot = 0 then 1.0f else -1.0f

                let struct (local, yaw) = soleOf world foot stature standing halfWidth stagger

                // Off the grass in time to swing at the ball, and through the peak of its follow-through or cushion.
                let toBall = float32 (chain.Balls[foot].Tick - tick) * animation.TickSeconds

                let swinging =
                    toBall <= config.TouchSwingSeconds && toBall >= -3.0f * animation.TickSeconds

                let hip = world[leg.Upper].Translation
                let knee = world[leg.Lower].Translation

                // Feet pass each other a boot's width apart: the one in the air goes round the one that stands.
                let local =
                    let other = chain.Feet[1 - foot]

                    if chain.FeetTick <= chain.Start then
                        local
                    else
                        let near = MotionInput.localPoint root.Position root.Yaw other.Position

                        let window size (distance: float32) =
                            let u = Math.Clamp((abs distance / (size * stature) - 0.25f) / 0.75f, 0.0f, 1.0f)
                            1.0f - u * u * (3.0f - 2.0f * u)

                        let gap =
                            config.MinFootSeparation
                            * stature
                            * window config.FootSeparationWindowZ (local.Z - near.Z)
                            * window config.FootSeparationWindowY (local.Y - near.Y)
                            // The ball says where the foot that plays it passes.
                            * (1.0f - chain.Reach[foot].Offset.W)

                        Vector3(local.X + side * max 0.0f (gap - side * (local.X - near.X)), local.Y, local.Z)

                goals[foot] <-
                    { Position =
                        MotionFeatures.toWorld root.Position.X root.Position.Z root.Yaw local
                        + MotionBiomechanics.counter config.Posture stature chain.Posture
                        + xyz chain.Reach[foot].Offset
                      Yaw = root.Yaw + yaw
                      Hip =
                        MotionFeatures.toWorld root.Position.X root.Position.Z root.Yaw hip
                        + MotionBiomechanics.hips config.Posture stature chain.Posture
                        + xyz (chain.Reach[0].Lunge + chain.Reach[1].Lunge)
                      Reach =
                        Vector3.Distance(hip, knee)
                        + Vector3.Distance(knee, ankle.Translation)
                        + 0.085f * stature
                      Down =
                        supported
                        && (features.Down[int frame * 2 + foot] || standing > 0.5f)
                        && not swinging }

            // Only what the capture is not already leaning against: a captured cut leans into its own turn.
            let acceleration =
                match rootAt source actor (time - 1.0f), rootAt source actor (time + 1.0f) with
                | ValueSome before, ValueSome after ->
                    let captured = features.Acceleration[int frame] * (chain.Rate * chain.Rate)

                    (after.Velocity - before.Velocity) / (2.0f * animation.TickSeconds)
                    - Vector3.Transform(Vector3(captured.X, 0.0f, captured.Y), Matrix4x4.CreateRotationY root.Yaw)
                | _ -> Vector3.Zero

            // A tackle, a fall or a dive has a posture of its own: the lean and the look ease out of it and back.
            let struct (acceleration, gaze) =
                if plan.Body.Active && plan.Body.Kind <> BodyKind.Brace then
                    struct (Vector3.Zero, Vector2.Zero)
                else
                    // A man who kicks a ball looks at it, as his clip does.
                    struct (acceleration, plan.Gaze * (1.0f - Math.Clamp(chain.Set.Offset.W, 0.0f, 1.0f)))

            chain.PostureBefore <- chain.Posture

            chain.Posture <-
                MotionBiomechanics.advance config.Posture animation.TickSeconds acceleration gaze chain.Posture

            // The arm goes out as the other player arrives, a little before he is there.
            let contact =
                let mutable ahead = template

                if
                    tryPlan source actor (tick + int (config.BraceLeadSeconds / animation.TickSeconds)) &ahead
                    && ahead.Body.Active
                    && ahead.Body.Kind = BodyKind.Brace
                then
                    ValueSome(Vector3(ahead.Body.Direction.X, 0.0f, ahead.Body.Direction.Y))
                else
                    ValueNone

            chain.BraceBefore <- chain.Brace

            chain.Brace <- BodyFall.advanceBrace animation animation.TickSeconds root.Yaw contact chain.Brace

            // A man put somewhere else (a restart, a substitution) does not stride there.
            let moved = Vector3.Distance(root.Position, chain.Root.Position) > 1.0f
            chain.Root <- root

            for foot = 0 to 1 do
                chain.FeetBefore[foot] <- chain.Feet[foot]

            if moved || chain.FeetTick <= chain.Start then
                for foot = 0 to 1 do
                    chain.Feet[foot] <- Footwork.place goals[foot]

                    if moved then
                        chain.FeetBefore[foot] <- chain.Feet[foot]
            else
                for foot = 0 to 1 do
                    chain.Feet[foot] <-
                        Footwork.advance
                            config.Footwork
                            animation.TickSeconds
                            stature
                            standing
                            chain.Feet[1 - foot].Planted
                            chain.Goals[foot]
                            goals[foot]
                            chain.Feet[foot]

            // The hips give way to a planted foot over a spring, so no stance, however far its foot, shakes them.
            let mutable need = 0.0f

            for foot = 0 to 1 do
                let state = chain.Feet[foot]

                // A foot about to land counts as it comes down, so the hips are already low when it does.
                let landing =
                    1.0f
                    - Math.Clamp(state.Position.Y / (config.FreeFootHeight * stature), 0.0f, 1.0f)

                if landing > 0.0f then
                    let goal = goals[foot]
                    let toSole = state.Position - goal.Hip
                    let distance = toSole.Length()
                    let vertical = max 0.5f (-toSole.Y / max distance 1e-5f)

                    let slack =
                        Single.Lerp(config.StanceSlack, config.Carriage.KneeSlack, eased chain.Hang)

                    let limit = goal.Reach - slack * stature
                    need <- max need (landing * (distance - limit) / vertical)

            chain.SinkBefore <- chain.Sink
            chain.SinkVelocityBefore <- chain.SinkVelocity

            let struct (sink, sinkVelocity) =
                SpringDamper.trackScalar
                    chain.Sink
                    chain.SinkVelocity
                    (min need (config.StanceMaxDrop * stature))
                    (SpringDamper.halfLifeToDamping config.StanceDropHalfLife)
                    animation.TickSeconds

            chain.Sink <- sink
            chain.SinkVelocity <- sinkVelocity

            for foot = 0 to 1 do
                chain.Goals[foot] <- goals[foot]

            true

    /// Plays the chain until its feet stand at `tick`, searching on the way whenever the grid asks for it.
    let play (scratch: EvalScratch) source actor (chain: Chain) tick =
        let mutable playing = true
        let mutable plan = template

        // A knock is not known of before it lands, and nobody waits a tenth of a second to start falling.
        let knocked () =
            tryPlan source actor chain.FeetTick &plan
            && plan.Body.Active
            && plan.Body.Kind = BodyKind.Fall
            && plan.Body.TaskId <> chain.Act.TaskId
            && chain.FeetTick > chain.Tick

        while playing && chain.FeetTick < tick do
            let grid =
                chain.Tick + config.SearchIntervalTicks
                - chain.Tick % config.SearchIntervalTicks

            if chain.FeetTick >= grid || knocked () then
                step scratch source actor chain chain.FeetTick

            chain.FeetTick <- chain.FeetTick + 1
            playing <- feet source actor chain scratch chain.FeetTick scratch.NextGoals

        playing

    let chainFor (scratch: EvalScratch) source actor generation tick =
        let live =
            match caches.TryGetValue actor with
            | true, struct (known, chain) when
                known = generation
                && chain.FeetTick <= tick + 1
                && tick + 1 - chain.FeetTick <= config.CatchUpTicks
                ->
                ValueSome chain
            | _ -> ValueNone

        let onGrid at =
            max 0 (at / config.SearchIntervalTicks * config.SearchIntervalTicks)

        let begin' at =
            let chain = Chain(at, joints)

            if start scratch source actor chain then
                caches[actor] <- struct (generation, chain)
                ValueSome chain
            else
                ValueNone

        let chain =
            match live with
            | ValueSome chain -> ValueSome chain
            | ValueNone ->
                match begin' (onGrid (tick - config.WarmupTicks)) with
                | ValueSome chain -> ValueSome chain
                | ValueNone ->
                    // Plans that old are gone; start at the present rather than show nothing.
                    match begin' (onGrid tick) with
                    | ValueSome chain -> ValueSome chain
                    // A seek that ran out of match has this one tick and nothing before it.
                    | ValueNone -> begin' tick

        match chain with
        | ValueSome chain when play scratch source actor chain (tick + 1) -> ValueSome chain
        | _ -> ValueNone

    member _.Features = features
    /// Name of the clip a pose came from; the mirrored ones are numbered after the database's own.
    member _.ClipName(clip: int) = db.Clips[clip].Name
    member _.Searches = searches
    /// Kicks and receptions entered on Core's announcement, for the corpus meter.
    member _.Strikes = strikes
    /// Costs of the latest search step: continuing, best candidate, and whether continuing was impossible.
    member _.LastSearch = struct (lastStay, lastBest, lastForced)

    static member Create(db: MotionDatabase, rig: RigDefinition, animation: AnimationConfig, config: MatchingConfig) =
        MatchingConfig.validate config
        |> Result.bind (fun config ->
            MotionFeatures.withMirroredActions
                (MotionFeatures.steadied db config.MirrorFamilies)
                rig
                config.MirrorFamilies
            |> Result.bind (fun db -> MotionFeatures.grounded db rig config.GroundLiftSeconds)
            |> Result.bind (fun db ->
                MotionFeatures.build db rig config
                |> Result.map (fun features -> MotionMatcher(db, rig, animation, config, features))))

    /// Drops every cached chain; the next evaluation starts one as a seek does.
    member _.Reset() = caches.Clear()

    member _.Evaluate
        (
            source: IMotionPlanSource,
            plan: ActorPlan,
            time: MotionTime,
            rootPosition: Vector3,
            facing: float32,
            scratch: PoseScratch,
            palette: Matrix4x4[],
            offset: int,
            ?gesture: BodyGesture,
            ?body: RigBody,
            ?ballWorld: Vector3
        ) : MatchedPose voption =
        let actor = plan.Root.Actor
        let stature = plan.Root.Morphology.Height / 1.8f

        let now = MotionTime.value time
        let evalScratch = evalScratches.Value

        let main = chainFor evalScratch source actor plan.Root.Generation time.Tick

        match main with
        | ValueNone -> ValueNone
        | ValueSome main ->
            // Everything below is posed on the root the kick has turned and moved, and handed back on Core's.
            let set =
                FootReach.offsetBetween animation.TickSeconds main.SetBefore main.Set time.Fraction

            let coreFacing = facing
            let facing = facing + set.Y
            let rootPosition = rootPosition + Vector3(set.X, 0.0f, set.Z)
            let mainLocal = evalScratch.MainLocal
            let mainFrame = frameAt main now
            poseInto main mainFrame now stature mainLocal

            let mood =
                match defaultArg gesture BodyGesture.NoGesture with
                | BodyGesture.Feel mood -> mood
                | _ -> Mood.None

            let spPose =
                match defaultArg gesture BodyGesture.NoGesture with
                | BodyGesture.SetPiece pose -> pose
                | _ -> SetPiecePose.None

            let height = rootPosition.Y + mood.Lift

            let diving = actWeight main.Act now
            // In a dive as in a jump the legs are the clip's, and nothing that keeps a standing man upright applies.
            let airInit = max diving (BodyFall.airborneWeight height)

            let throwFade =
                (1.0f - PoseEvaluation.throwMix animation now plan.Hands) * (1.0f - diving)

            let spWeight = spPose.Weight * (1.0f - airInit) * (1.0f - diving)

            let rested =
                eased (Single.Lerp(main.HangBefore, main.Hang, time.Fraction))
                * (1.0f - airInit)
                * (1.0f - spWeight)

            // Before the lean and the gaze, which turn the upright trunk as they do the captured one.
            carriage.Stand(
                mainLocal,
                Repose.at config.Carriage plan.Seed (now * animation.TickSeconds),
                stature,
                rested,
                throwFade
            )

            let posture =
                let p =
                    MotionBiomechanics.between animation.TickSeconds main.PostureBefore main.Posture time.Fraction

                if spWeight > 0.001f then
                    { p with
                        Lean = p.Lean * (1.0f - spWeight) }
                else
                    p

            MotionBiomechanics.apply config.Posture rig plan.Root.Condition facing (1.0f - airInit) posture mainLocal

            if spWeight > 0.001f then
                setPieceRig.Apply(mainLocal, spPose, stature, spWeight, throwFade)

            // Whole-body synergy for dribbling, cuts, receptions and volleys when no authored full-body action owns the pose.
            let authoredAction = main.Action >= 0

            let touchInfo foot =
                let b = main.Balls[foot]
                let tau = (now - float32 b.Tick) * animation.TickSeconds
                let surface = BallInteraction.resolveSurface b facing
                let dir = BallInteraction.touchDirection b facing

                let struct (phaseWorld, phaseWeight) =
                    BallInteraction.phaseKinematics config.BallInteraction b surface tau stature dir

                struct (b, tau, surface, dir, phaseWorld, phaseWeight)

            let struct (leftBall, leftTau, leftSurface, leftTouchDir, leftPhaseWorld, leftPhaseW) =
                touchInfo 0

            let struct (rightBall, rightTau, rightSurface, rightTouchDir, rightPhaseWorld, rightPhaseW) =
                touchInfo 1

            if not authoredAction && airInit < 0.99f then
                let couplingShare = (1.0f - airInit) * (1.0f - rested)

                if leftPhaseW >= rightPhaseW && leftPhaseW > 1e-4f then
                    BallInteraction.applyBodyCoupling
                        config.BallInteraction
                        rig
                        leftBall
                        leftSurface
                        leftTau
                        rootPosition
                        facing
                        couplingShare
                        mainLocal
                elif rightPhaseW > 1e-4f then
                    BallInteraction.applyBodyCoupling
                        config.BallInteraction
                        rig
                        rightBall
                        rightSurface
                        rightTau
                        rootPosition
                        facing
                        couplingShare
                        mainLocal

            BodyFall.applyAirborne rig height mainLocal

            // Standing players breathe, shift their weight and hold a stance of their own, each at a tempo and phase fixed
            // by his seed, so a team waiting for a kick-off is not eleven copies of one man.
            let character = Character.ofSeed plan.Seed

            let stillness =
                let standing =
                    main.StandingBefore + (main.Standing - main.StandingBefore) * time.Fraction

                standing * standing * (3.0f - 2.0f * standing)

            // The sway and the lifted hands belong to the ready crouch; a man at rest shifts his weight instead.
            let idleAlert = stillness * (1.0f - airInit) * (1.0f - rested)

            // A hand that points, calls, claps or holds a ball stays naturally open.
            match defaultArg gesture BodyGesture.NoGesture with
            | BodyGesture.Feel _
            | BodyGesture.NoGesture ->
                carriage.Close(mainLocal, Single.Lerp(main.GripBefore, main.Grip, time.Fraction) * throwFade)
            | BodyGesture.SetPiece pose ->
                let openHand =
                    match pose.Routine with
                    | CallForBall
                    | DirectTraffic
                    | ThrowInHoldAndScan
                    | CornerSignalRaise
                    | ClapEncourage
                    | GoalkeeperSetReady -> true
                    | _ -> false

                if not openHand then
                    carriage.Close(
                        mainLocal,
                        Single.Lerp(main.GripBefore, main.Grip, time.Fraction)
                        * throwFade
                        * (1.0f - 0.5f * spWeight)
                    )
            | _ -> ()

            let twoPi = 6.2831853f
            let seconds = now * animation.TickSeconds

            if idleAlert > 0.0f then
                let swayWave = MathF.Sin(seconds * twoPi * character.SwayRate + character.SwayPhase)

                let breathWave =
                    MathF.Sin(seconds * twoPi * character.BreathRate + character.BreathPhase)

                // Lateral pelvis weight shift: leg IK keeps both soles planted, so the hips and knees naturally load
                // one leg and relax the other over a 4-6 s cycle.
                if config.IdleWeightSway > 0.0f then
                    let pelvis = mainLocal[rig.Pelvis]

                    let shiftX =
                        (character.Bias * 0.35f + swayWave * 0.65f)
                        * config.IdleWeightSway
                        * stature
                        * idleAlert

                    mainLocal[rig.Pelvis] <-
                        { pelvis with
                            Translation = pelvis.Translation + Vector3(shiftX, 0.0f, 0.0f) }

                // Personal open-body torso turn (pure yaw, so standing height stays unchanged).
                if config.IdleTorsoYaw > 0.0f then
                    let torso = mainLocal[rig.Torso]

                    let torsoYaw =
                        (character.Bias * 0.65f + swayWave * 0.35f) * config.IdleTorsoYaw * idleAlert

                    mainLocal[rig.Torso] <-
                        { torso with
                            Rotation =
                                Quaternion.Normalize(
                                    torso.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, torsoYaw)
                                ) }

                // Subtle asymmetric elbow readiness + breathing micro-motion (smooth local flexion, zero IK pop).
                if config.AlertArmLift > 0.0f && throwFade > 0.0f then
                    let armAlert = idleAlert * throwFade

                    let leftFlex =
                        config.AlertArmLift
                        * (2.1f + 0.55f * character.Bias + 0.25f * breathWave)
                        * armAlert

                    let rightFlex =
                        config.AlertArmLift
                        * (2.1f - 0.55f * character.Bias - 0.25f * breathWave)
                        * armAlert

                    let leftLower = mainLocal[rig.LeftArm.Lower]

                    mainLocal[rig.LeftArm.Lower] <-
                        { leftLower with
                            Rotation =
                                Quaternion.Normalize(
                                    leftLower.Rotation
                                    * Quaternion.CreateFromAxisAngle(rig.LeftArm.HingeAxis, leftFlex)
                                ) }

                    let rightLower = mainLocal[rig.RightArm.Lower]

                    mainLocal[rig.RightArm.Lower] <-
                        { rightLower with
                            Rotation =
                                Quaternion.Normalize(
                                    rightLower.Rotation
                                    * Quaternion.CreateFromAxisAngle(rig.RightArm.HingeAxis, rightFlex)
                                ) }

            let lunge =
                FootReach.lungeBetween animation.TickSeconds main.ReachBefore[0] main.Reach[0] time.Fraction
                + FootReach.lungeBetween animation.TickSeconds main.ReachBefore[1] main.Reach[1] time.Fraction

            if lunge.LengthSquared() > 1e-8f then
                let pelvis = mainLocal[rig.Pelvis]

                mainLocal[rig.Pelvis] <-
                    { pelvis with
                        Translation =
                            pelvis.Translation
                            + Vector3.Transform(lunge, Matrix4x4.CreateRotationY -facing) * (1.0f - airInit) }

            let brace =
                let state = BodyFall.braceBetween main.BraceBefore main.Brace time.Fraction

                { state with
                    Weight = state.Weight * (1.0f - airInit) }

            // The two layers share one weight between them, so the second is a mix over the first.
            let together = mood.Then.Weight + mood.First.Weight

            if together > 0.0f then
                wearMood { mood.Then with Weight = together } mainLocal (1.0f - diving)

                wearMood
                    { mood.First with
                        Weight = mood.First.Weight / together }
                    mainLocal
                    (1.0f - diving)

            // His own shoulders, neck and arms go in once the pose is decided: the limbs below are then solved on them,
            // so a hand still reaches the ball whatever the length of the arm.
            match body with
            | Some body ->
                for node = 0 to mainLocal.Length - 1 do
                    mainLocal[node] <-
                        { mainLocal[node] with
                            Translation = mainLocal[node].Translation + body.Offsets[node] * stature }
            | None -> ()

            let world = scratch.World
            MotionFeatures.forward rig mainLocal world

            let air = airInit

            // Where a foot is and which way it points at this instant, in the actor's frame.
            let placeOf foot =
                MotionInput.localPoint
                    rootPosition
                    facing
                    (Footwork.between animation.TickSeconds main.FeetBefore[foot] main.Feet[foot] time.Fraction)

            let headingOf foot =
                Footwork.yawBetween main.FeetBefore[foot] main.Feet[foot] time.Fraction - facing

            let weightOf foot =
                let before, after = main.FeetBefore[foot], main.Feet[foot]
                before.Weight + (after.Weight - before.Weight) * time.Fraction

            let slowWeightOf foot =
                let before, after = main.FeetBefore[foot], main.Feet[foot]
                let w = before.SlowWeight + (after.SlowWeight - before.SlowWeight) * time.Fraction
                w * w * (3.0f - 2.0f * w)

            let share foot =
                FootReach.shareBetween animation.TickSeconds main.ReachBefore[foot] main.Reach[foot] time.Fraction

            let leftTask = share 0
            let rightTask = share 1
            // Grounding is off while the body falls, lies and gets up, as foot IK is (BodyFall.footGoal): the fall
            // places the legs, and the get-up blends grounding back as he stands. A standing quad stretch releases
            // grounding smoothly on ONLY the lifted leg while keeping the planted leg locked to the grass.
            let struct (liftedLeg, rawLiftW) = setPieceRig.LiftedLeg(spPose)
            let leftLift = if liftedLeg = 0 then rawLiftW * spWeight else 0.0f
            let rightLift = if liftedLeg = 1 then rawLiftW * spWeight else 0.0f
            let leftGround = weightOf 0 * (1.0f - air) * (1.0f - leftLift)
            let rightGround = weightOf 1 * (1.0f - air) * (1.0f - rightLift)
            let leftFlatten = slowWeightOf 0 * (1.0f - air) * (1.0f - leftLift)
            let rightFlatten = slowWeightOf 1 * (1.0f - air) * (1.0f - rightLift)

            // Each foot first takes the orientation it ends with, so every reach below is measured with the right
            // socket offset: the heading it was planted with or swings with, level across its width as it nears the
            // grass, and flat along its length as it takes weight.
            let place foot ground flatten =
                let leg = leg foot
                let height = (placeOf foot).Y / stature

                let near =
                    1.0f
                    - Math.Clamp(
                        (height - config.FlatFootHeight)
                        / (config.FreeFootHeight - config.FlatFootHeight),
                        0.0f,
                        1.0f
                    )

                let struct (normal, forward) =
                    ConstraintSolve.levelFoot
                        (Vector3.Normalize(Vector3.TransformNormal(leg.SocketNormal, world[leg.End])))
                        (Vector3.Normalize(Vector3.TransformNormal(leg.SocketForward, world[leg.End])))
                        ((1.0f - air) * max ground (near * near * (3.0f - 2.0f * near)))
                        flatten
                        (config.StanceFlatPitch + stillness * MathF.PI)

                let turn =
                    Rotation.wrap (headingOf foot - FootContact.yaw leg world[leg.End])
                    * (1.0f - air)

                let yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn)
                let normal = Vector3.Transform(normal, yaw)
                let forward = Vector3.Transform(forward, yaw)
                ConstraintSolve.orient rig world leg normal forward
                struct (normal, forward)

            let struct (leftNormal, leftForward) = place 0 leftGround leftFlatten
            let struct (rightNormal, rightForward) = place 1 rightGround rightFlatten

            let target foot =
                FootContact.ankleAt (leg foot) world[(leg foot).End] stature (placeOf foot)
                + Vector3.TransformNormal((leg foot).Socket * stature, world[(leg foot).End])

            let solverLeg foot =
                let leg = leg foot
                let hip = world[leg.Upper].Translation
                let thigh = world[leg.Lower].Translation - hip
                let captured = world[leg.End].Translation - hip

                let line =
                    if captured.LengthSquared() > 1e-8f then
                        Vector3.Normalize captured
                    else
                        -Vector3.UnitY

                // The captured knee already points where this stride needs it; IK only corrects the reach. The bend
                // is measured against the captured leg's own hip-to-ankle line: measured against the task target, a
                // ball touch far from the captured foot read as a bend and swung the knee 20 to 45 cm in one frame.
                // A nearly straight leg has no bend, so the thigh's hinge says where the knee faces; it weighs as much
                // as a bend of a few degrees and never flips. The knee is never aimed behind the body (the actor-local
                // frame faces +Z).
                let bend = thigh - line * Vector3.Dot(thigh, line)

                let facing =
                    Vector3.Cross(thigh, Vector3.TransformNormal(leg.HingeAxis, world[leg.Upper]))

                let facing =
                    if facing.LengthSquared() > 1e-10f then
                        Vector3.Normalize facing
                    else
                        Vector3.UnitZ

                let kneeward = bend + facing * (config.KneeFacingWeight * stature)

                { leg with
                    Socket = leg.Socket * stature
                    Pole =
                        Vector3(kneeward.X, kneeward.Y, max 0.0f kneeward.Z)
                        + Vector3.UnitZ * (0.05f * stature) }

            let touchLocalOffset (ball: BallTouch) tau (phaseWorld: Vector3) (ground: float32) (task: float32) =
                let subTick =
                    BallInteraction.subTickBallDelta config.BallInteraction ball tau (Option.toValueOption ballWorld)
                    * task

                let swingWorld =
                    if authoredAction then
                        Vector3.Zero
                    else
                        let free = 1.0f - ground
                        Vector3(phaseWorld.X * free, phaseWorld.Y, phaseWorld.Z * free)

                Vector3.Transform(swingWorld + subTick, Matrix4x4.CreateRotationY -facing)

            let leftTarget =
                target 0 + touchLocalOffset leftBall leftTau leftPhaseWorld leftGround leftTask

            let rightTarget =
                target 1
                + touchLocalOffset rightBall rightTau rightPhaseWorld rightGround rightTask

            // The fall takes the feet off IK: each target is pulled to the foot's own pose before the solve.
            let fallenFoot foot =
                let leg = leg foot

                { leg with
                    Socket = leg.Socket * stature }

            let leftTarget =
                if air > 0.0f then
                    Vector3.Lerp(leftTarget, BodyFall.footPoint (fallenFoot 0) world, air)
                else
                    leftTarget

            let rightTarget =
                if air > 0.0f then
                    Vector3.Lerp(rightTarget, BodyFall.footPoint (fallenFoot 1) world, air)
                else
                    rightTarget

            let leftTarget =
                BodyFall.slideFoot animation now plan.Body facing rig world 0 leftTarget

            let rightTarget =
                BodyFall.slideFoot animation now plan.Body facing rig world 1 rightTarget

            // Standing quad stretch pulls the lifted heel/ankle smoothly behind the glute where the same-side hand clasps it.
            let leftTarget =
                if leftLift > 0.001f then
                    Vector3.Lerp(leftTarget, Vector3(0.13f * stature, 0.82f * stature, -0.28f * stature), leftLift)
                else
                    leftTarget

            let rightTarget =
                if rightLift > 0.001f then
                    Vector3.Lerp(rightTarget, Vector3(-0.13f * stature, 0.82f * stature, -0.28f * stature), rightLift)
                else
                    rightTarget

            let leftNormal, leftForward =
                if leftLift > 0.001f then
                    let up =
                        Vector3.Normalize(Vector3.Lerp(leftNormal, Vector3(0.0f, 0.28f, -0.96f), leftLift))

                    let fwd =
                        Vector3.Normalize(Vector3.Lerp(leftForward, Vector3(0.0f, -0.96f, -0.28f), leftLift))

                    up, Vector3.Normalize(fwd - up * Vector3.Dot(fwd, up))
                else
                    leftNormal, leftForward

            let rightNormal, rightForward =
                if rightLift > 0.001f then
                    let up =
                        Vector3.Normalize(Vector3.Lerp(rightNormal, Vector3(0.0f, 0.28f, -0.96f), rightLift))

                    let fwd =
                        Vector3.Normalize(Vector3.Lerp(rightForward, Vector3(0.0f, -0.96f, -0.28f), rightLift))

                    up, Vector3.Normalize(fwd - up * Vector3.Dot(fwd, up))
                else
                    rightNormal, rightForward

            let orientWeightFor (surface: TouchSurface) (phaseW: float32) (task: float32) =
                if authoredAction then
                    // Authored kick/receive clips already shape Inside/Instep ankles; only refine Outside/Sole/Heel.
                    match surface with
                    | TouchSurface.Outside
                    | TouchSurface.Sole
                    | TouchSurface.Heel -> 0.85f * max phaseW task
                    | _ -> 0.0f
                else
                    max phaseW task

            let leftOrientW = orientWeightFor leftSurface leftPhaseW leftTask * (1.0f - air)
            let rightOrientW = orientWeightFor rightSurface rightPhaseW rightTask * (1.0f - air)

            // Guard swinging boots against clipping inside the rendered ball sphere (zero effect on planted feet).
            let leftTarget, rightTarget =
                match ballWorld with
                | Some bw when air < 0.5f ->
                    let ballLocal = MotionInput.localPoint rootPosition facing bw

                    let finalBootAxis (surface: TouchSurface) left (touchDirWorld: Vector3) (w: float32) n f =
                        if w > 1e-4f then
                            let dirLocal = Vector3.Transform(touchDirWorld, Matrix4x4.CreateRotationY -facing)
                            BallInteraction.orientBoot config.BallInteraction surface left dirLocal n f w
                        else
                            struct (n, f)

                    let struct (ln, lf) =
                        finalBootAxis leftSurface true leftTouchDir leftOrientW leftNormal leftForward

                    let struct (rn, rf) =
                        finalBootAxis rightSurface false rightTouchDir rightOrientW rightNormal rightForward

                    BallInteraction.preventBallPenetration leftSurface stature leftGround leftTarget lf ln ballLocal,
                    BallInteraction.preventBallPenetration rightSurface stature rightGround rightTarget rf rn ballLocal
                | _ -> leftTarget, rightTarget

            let leftLeg =
                let leg = solverLeg 0
                let pole = BodyFall.slidePole animation now plan.Body rig world 0 leg.Pole

                { leg with
                    Pole = pole + BallInteraction.kneePoleOffset leftSurface true stature leftOrientW }

            let rightLeg =
                let leg = solverLeg 1
                let pole = BodyFall.slidePole animation now plan.Body rig world 1 leg.Pole

                { leg with
                    Pole = pole + BallInteraction.kneePoleOffset rightSurface false stature rightOrientW }

            let soft held =
                Single.Lerp(
                    config.SoftReach + (config.LockedSoftReach - config.SoftReach) * held,
                    config.Carriage.KneeSlack,
                    rested * held
                )
                * stature

            // Height of the socket that stands the foot's lowest point (midfoot, ball, or the sole under the
            // ankle) on the grass in its current orientation: a toe-off stands on the ball, a flat foot on all three.
            let standing (leg: RigLimb) =
                let ankle = world[leg.End]

                let height (offset: Vector3) =
                    Vector3.TransformNormal(offset, ankle).Y

                let socket = height leg.Socket

                let under =
                    height (leg.Socket - leg.SocketForward * Vector3.Dot(leg.Socket, leg.SocketForward))

                // The solver's leg carries the stature in its socket only.
                let ball =
                    height (
                        leg.BallSocket * stature
                        - leg.SocketNormal
                          * Vector3.Dot(leg.BallSocket * stature - leg.Socket, leg.SocketNormal)
                    )

                socket - min socket (min ball under)

            // No sole is ever sent below the grass, planted or not.
            let goal (leg: RigLimb) (target: Vector3) =
                Vector3(target.X, target.Y + max 0.0f (standing leg - target.Y) * (1.0f - air), target.Z)

            // A clip played slower than it was captured, or a turn between two of them, hangs in the air longer than
            // a walk has any flight: the whole body comes down until the lower sole brushes the grass. A run keeps its
            // captured flight, and a foot on the ball the height the ball asks for.
            let hover =
                let clearance leg (target: Vector3) = (goal leg target).Y - standing leg

                // A smooth minimum: the body would jolt where one sole takes over from the other as the lower.
                let lower =
                    let blend = config.FlightBlend * stature
                    let left = MathF.Exp(-(clearance leftLeg leftTarget) / blend)
                    let right = MathF.Exp(-(clearance rightLeg rightTarget) / blend)
                    max 0.0f (-blend * MathF.Log(left + right))

                let flight = lower * (1.0f - air) * (1.0f - max leftTask rightTask)

                match rootAt source plan.Root.Actor now with
                | ValueSome root when flight > 0.0f && root.Position.Y < 0.02f ->
                    let speed = Vector2(root.Velocity.X, root.Velocity.Z).Length()

                    let run =
                        Math.Clamp(
                            (speed - config.FlightFreeSpeed)
                            / (config.FlightRunSpeed - config.FlightFreeSpeed),
                            0.0f,
                            1.0f
                        )

                    let walking = 1.0f - run * run * (3.0f - 2.0f * run)
                    let allowed = config.FlightEase * stature
                    walking * (flight - allowed * (1.0f - MathF.Exp(-flight / allowed)))
                | _ -> 0.0f

            let leftTarget = leftTarget - Vector3.UnitY * hover
            let rightTarget = rightTarget - Vector3.UnitY * hover

            // The grounded capture already carries the right pelvis height for its gait. A ball task reaching below
            // the captured hip lowers it, as far as that task owns the foot; so does a planted foot out of reach (the
            // foot rolls for the rest, in the solve below).
            // A body contact or a standing tackle lowers the hips on purpose, beyond what a reach needs.
            let stanceDrop =
                let u = time.Fraction
                let u2 = u * u
                let u3 = u2 * u
                let dt = animation.TickSeconds

                (main.SinkBefore * (2.0f * u3 - 3.0f * u2 + 1.0f)
                 + main.SinkVelocityBefore * dt * (u3 - 2.0f * u2 + u)
                 + main.Sink * (3.0f * u2 - 2.0f * u3)
                 + main.SinkVelocity * dt * (u3 - u2))
                * (1.0f - air)

            let spDrop =
                if spWeight > 0.001f then
                    min (animation.PelvisMaxDrop * stature) (setPieceRig.PelvisDrop(spPose, stature) * spWeight)
                else
                    0.0f

            let drop =
                max
                    (max
                        spDrop
                        (min
                            (animation.PelvisMaxDrop * stature)
                            (max
                                stanceDrop
                                (max
                                    (leftTask * PoseEvaluation.requiredPelvisDrop world leftLeg leftTarget 0.0f)
                                    (rightTask * PoseEvaluation.requiredPelvisDrop world rightLeg rightTarget 0.0f)))))
                    (max
                        ((BodyFall.crouchDrop animation now plan.Body + brace.Weight * animation.BraceDrop)
                         * stature)
                        (BodyFall.slideDrop animation now plan.Body rig world leftTarget rightTarget stature))

            let drop = drop + hover

            if drop > 0.0f then
                let lowered = Matrix4x4.CreateTranslation(0.0f, -drop, 0.0f)

                for node = rig.Pelvis to rig.DescendantEnds[rig.Pelvis] do
                    world[node] <- world[node] * lowered

            // Near full extension a two-bone solve turns millimetres of reach into centimetres of knee travel; the
            // reach approaches the limit exponentially instead (soft IK), trading a few mm at the limit for a knee
            // that never snaps straight.
            let soften (leg: RigLimb) (target: Vector3) (held: float32) =
                let hip = world[leg.Upper].Translation
                let socket = Vector3.TransformNormal(leg.Socket, world[leg.End])
                let reach = target - socket - hip
                let distance = reach.Length()

                let limit =
                    Vector3.Distance(hip, world[leg.Lower].Translation)
                    + Vector3.Distance(world[leg.Lower].Translation, world[leg.End].Translation)

                let soft = soft held

                if distance > limit - soft && distance > 1e-5f then
                    let eased = limit - soft * MathF.Exp(-(distance - (limit - soft)) / soft)
                    hip + reach * (eased / distance) + socket
                else
                    target

            // The limb solve swings the foot with the shin, so the placed orientation is restored after it. The
            // ankle's range has the last word: when it turns the foot, the leg is solved again for the turned foot.
            // A planted foot, locked or standing in the capture, takes the planted easing of the reach. Returns the
            // goal the sole was solved for.
            let solve
                (leg: RigLimb)
                (ankle: AnkleFrame)
                toe
                toeRest
                effector
                (target: Vector3)
                ground
                flatten
                (task: float32)
                (surface: TouchSurface)
                (touchDirWorld: Vector3)
                (orientWeight: float32)
                (normal: Vector3)
                (forward: Vector3)
                =
                // A planted foot the leg cannot reach flat rolls instead of dropping the whole body: behind the hip
                // it rises on its ball, as a walker's does through push-off, and ahead of it it rests on its heel
                // with the toes up, as at heel strike. The pivot keeps its place on the grass and the foot turns by
                // what the reach lacks past the planted soft reach, eased in by a softplus and following the stance's
                // slow ramp (flatten), since a toe-off left at the lock's pace snapped the toes; under the hip, where
                // neither helps, it stays flat. Each pass estimates the turn from how far a radian carries the
                // ankle toward the hip, so three passes settle it.
                let roll (target: Vector3) (normal: Vector3) (forward: Vector3) (room: float32) =
                    let flat = goal leg target
                    let above = flat.Y - standing leg
                    let hip = world[leg.Upper].Translation
                    let ankleGoal = flat - Vector3.TransformNormal(leg.Socket, world[leg.End])

                    let limit =
                        Vector3.Distance(hip, world[leg.Lower].Translation)
                        + Vector3.Distance(world[leg.Lower].Translation, world[leg.End].Translation)
                        - soft ground

                    // The heel starts up a little before the leg is out of reach, or the last of it snaps the knee.
                    let ease =
                        0.35f
                        * Single.Lerp(config.SoftReach, config.Carriage.KneeSlack, rested * ground)
                        * stature

                    let over =
                        ease
                        * MathF.Log(1.0f + MathF.Exp(min 30.0f ((Vector3.Distance(ankleGoal, hip) - limit) / ease)))

                    let heading = Vector3(forward.X, 0.0f, forward.Z)

                    let ahead =
                        if heading.LengthSquared() > 1e-6f then
                            Math.Clamp(
                                Vector3.Dot(ankleGoal - hip, Vector3.Normalize heading) / (0.1f * stature),
                                -1.0f,
                                1.0f
                            )
                        else
                            0.0f

                    if not (Single.IsFinite over) || not (Single.IsFinite ahead) || abs ahead < 1e-4f then
                        struct (target, normal, forward, 0.0f)
                    else
                        let pivotOf () =
                            Vector3.Lerp(
                                Vector3.TransformNormal(FootContact.ball leg * stature, world[leg.End]),
                                Vector3.TransformNormal(
                                    leg.Socket - leg.SocketForward * Vector3.Dot(leg.Socket, leg.SocketForward),
                                    world[leg.End]
                                ),
                                0.5f * (ahead + 1.0f)
                            )

                        let pivot = pivotOf ()
                        // Positive turns about the foot's lateral axis lift the toes; the ankle swings about the pivot.
                        let cross = Vector3.Cross(forward, normal)
                        let crossSq = cross.LengthSquared()

                        if not (Single.IsFinite crossSq) || crossSq <= 1e-8f then
                            struct (target, normal, forward, 0.0f)
                        else
                            let lateral = cross / MathF.Sqrt crossSq
                            let swing = Vector3.Cross(lateral, -pivot) * float32 (MathF.Sign ahead)
                            let toHip = hip - ankleGoal
                            let toHipSq = toHip.LengthSquared()

                            let align =
                                if Single.IsFinite toHipSq && toHipSq > 1e-8f then
                                    Vector3.Dot(swing, toHip / MathF.Sqrt toHipSq)
                                else
                                    0.0f

                            let gain = max align (pivot.Length() / 3.0f)
                            let turn = flatten * min room (over / max gain 1e-3f) * ahead

                            if not (Single.IsFinite turn) || abs turn < 1e-4f then
                                struct (target, normal, forward, 0.0f)
                            else
                                let pitch = Quaternion.CreateFromAxisAngle(lateral, turn)
                                let normal = Vector3.Transform(normal, pitch)
                                let forward = Vector3.Transform(forward, pitch)
                                let pivotOnGrass = ankleGoal + pivot
                                ConstraintSolve.orient rig world leg normal forward

                                let moved =
                                    pivotOnGrass - pivotOf () + Vector3.TransformNormal(leg.Socket, world[leg.End])

                                // A foot resting on its heel comes down onto its ball as it rolls over it.
                                struct (Vector3(moved.X, standing leg + above, moved.Z), normal, forward, turn)

                let mutable target = target
                let mutable normal = normal
                let mutable forward = forward
                let mutable rolled = 0.0f

                if flatten > 0.0f then
                    for _ in 1..3 do
                        if abs rolled < config.HeelRiseMax then
                            let struct (t, n, f, turn) =
                                roll target normal forward (config.HeelRiseMax - abs rolled)

                            target <- t
                            normal <- n
                            forward <- f
                            rolled <- rolled + turn

                // Whatever turns a foot on the grass or on the ball from here on, the shin or the ankle's range, its sole
                // keeps its place.
                let boot =
                    if effector = MotionEffector.LeftFoot then
                        rig.LeftLeg
                    else
                        rig.RightLeg

                let asked = FootContact.socketAt boot world[leg.End] stature

                let first = goal leg target

                ConstraintSolve.limb (rig, world, actor, effector, leg, soften leg first ground)
                |> ignore

                // A foot on the ball goes where the shin takes it: held as the capture had it while the leg reaches
                // somewhere else, it bent the ankle past half a turn and came back out on the other side.
                let struct (normal, forward) =
                    if task <= 0.0f then
                        struct (normal, forward)
                    else
                        let blend (wanted: Vector3) (carried: Vector3) =
                            let mixed = Vector3.Lerp(wanted, Vector3.Normalize carried, task)

                            if mixed.LengthSquared() > 1e-4f then
                                Vector3.Normalize mixed
                            else
                                Vector3.Normalize carried

                        let up = blend normal (Vector3.TransformNormal(leg.SocketNormal, world[leg.End]))

                        let ahead =
                            blend forward (Vector3.TransformNormal(leg.SocketForward, world[leg.End]))

                        struct (up, Vector3.Normalize(ahead - up * Vector3.Dot(ahead, up)))

                // Present the exact anatomical boot surface (Inside, Instep, Outside, Sole, Volley) before limitAnkle clamps it.
                let struct (normal, forward) =
                    if orientWeight > 1e-4f then
                        let dirLocal = Vector3.Transform(touchDirWorld, Matrix4x4.CreateRotationY -facing)

                        BallInteraction.orientBoot
                            config.BallInteraction
                            surface
                            (effector = MotionEffector.LeftFoot)
                            dirLocal
                            normal
                            forward
                            orientWeight
                    else
                        struct (normal, forward)

                ConstraintSolve.orient rig world leg normal forward

                // Each round holds the foot the limit left in the world while the leg is solved for it, which lands
                // the sole exactly; the shin's small turn in that solve is all the ankle can pass its limit by, and
                // the second round takes most of that back. Both rounds always run: re-solving only when the limit
                // acted made the leg jump as a foot entered or left its soft band.
                let mutable settled = first

                for _ in 1..2 do
                    ConstraintSolve.limitAnkle rig world leg ankle animation |> ignore

                    let rawUp = Vector3.TransformNormal(leg.SocketNormal, world[leg.End])
                    let upSq = rawUp.LengthSquared()

                    let up =
                        if Single.IsFinite upSq && upSq > 1e-8f then
                            rawUp / MathF.Sqrt upSq
                        else
                            Vector3.UnitY

                    let rawAhead = Vector3.TransformNormal(leg.SocketForward, world[leg.End])
                    let aheadSq = rawAhead.LengthSquared()

                    let ahead =
                        if Single.IsFinite aheadSq && aheadSq > 1e-8f then
                            rawAhead / MathF.Sqrt aheadSq
                        else
                            Vector3.UnitZ

                    settled <-
                        goal
                            leg
                            (target
                             + (FootContact.socketAt boot world[leg.End] stature - asked) * max ground task)

                    ConstraintSolve.limb (rig, world, actor, effector, leg, soften leg settled ground)
                    |> ignore

                    ConstraintSolve.orient rig world leg up ahead

                ConstraintSolve.flattenToes rig world leg toe toeRest flatten
                settled

            // The limb solve only sees the softened target, which is always reachable; the residual is judged against
            // the real one, beyond the few millimetres the easing gives up by design.
            let residual (leg: RigLimb) effector (target: Vector3) =
                let reached =
                    world[leg.End].Translation + Vector3.TransformNormal(leg.Socket, world[leg.End])

                let gap = Vector3.Distance(reached, target)

                if gap > config.SoftReach * stature then
                    ValueSome(UnreachableContact(actor, effector, gap))
                else
                    ValueNone

            let leftGoal =
                solve
                    leftLeg
                    leftAnkle
                    leftToe
                    leftToeRest
                    MotionEffector.LeftFoot
                    leftTarget
                    leftGround
                    leftFlatten
                    leftTask
                    leftSurface
                    leftTouchDir
                    leftOrientW
                    leftNormal
                    leftForward

            let rightGoal =
                solve
                    rightLeg
                    rightAnkle
                    rightToe
                    rightToeRest
                    MotionEffector.RightFoot
                    rightTarget
                    rightGround
                    rightFlatten
                    rightTask
                    rightSurface
                    rightTouchDir
                    rightOrientW
                    rightNormal
                    rightForward

            let leftResidual = residual leftLeg MotionEffector.LeftFoot leftGoal
            let rightResidual = residual rightLeg MotionEffector.RightFoot rightGoal

            // Below the reach for the ball, so the gloves leave the catch for the chest as that reach lets go.
            match defaultArg gesture BodyGesture.NoGesture with
            | BodyGesture.KeepBall(weight, radius) when weight > 0.0f ->
                let ball = PoseEvaluation.keepPoint rig world radius

                let across =
                    Vector3.Normalize(world[rig.LeftArm.Upper].Translation - world[rig.RightArm.Upper].Translation)

                let weight = eased (min 1.0f weight)
                let left, right = ball + across * radius, ball - across * radius
                BodyFall.solveArmBlended rig world actor MotionEffector.LeftHand rig.LeftArm left weight
                BodyFall.solveArmBlended rig world actor MotionEffector.RightHand rig.RightArm right weight
            | _ -> ()

            // A throw-in overrides the captured arms rather than replacing the clip: the chest and hands start from
            // the pose the capture stands in, so the throw leaves and rejoins the clip without a jump.

            if PoseEvaluation.throwMix animation now plan.Hands > 0.0f then
                let pitch = PoseEvaluation.throwTorsoPitch animation now plan.Hands

                if pitch <> 0.0f then
                    PoseEvaluation.pitchChest rig world mainLocal pitch

                PoseEvaluation.solveHands
                    animation
                    now
                    plan.Hands
                    rig
                    world
                    actor
                    (MotionInput.localPoint rootPosition facing plan.Hands.Ball)
                    (PoseEvaluation.handPoint world rig.LeftArm)
                    (PoseEvaluation.handPoint world rig.RightArm)
                    (PoseEvaluation.palmNormal world rig.LeftArm)
                    (PoseEvaluation.palmNormal world rig.RightArm)
            elif
                match
                    BodyFall.keeperHands
                        animation
                        now
                        plan.Hands
                        rig
                        world
                        (MotionInput.localPoint rootPosition facing plan.Hands.Ball)
                with
                | ValueSome(struct (leftGoal, rightGoal, weight)) ->
                    let weight =
                        // The clip has the gloves near the ball only as he meets it; held to the point any longer his
                        // arms would stay behind in the air while he falls.
                        if diving > 0.0f || now <= main.Act.Until then
                            let away = abs (now - main.Act.Contact) * animation.TickSeconds
                            weight * (1.0f - eased (min 1.0f (away / config.DiveHandSeconds)))
                        else
                            weight

                    BodyFall.solveArmBlended rig world actor MotionEffector.LeftHand rig.LeftArm leftGoal weight
                    BodyFall.solveArmBlended rig world actor MotionEffector.RightHand rig.RightArm rightGoal weight
                    true
                | ValueNone -> false
            then
                ()
            elif brace.Weight > 0.0f then
                let struct (arm, effector, goal) =
                    BodyFall.braceArm animation facing rig world brace

                BodyFall.solveArmBlended rig world actor effector arm goal brace.Weight

            match defaultArg gesture BodyGesture.NoGesture with
            | BodyGesture.HoldBall(ball, radius) -> PoseEvaluation.holdBall rig world actor ball radius
            | BodyGesture.PointArm direction -> PoseEvaluation.pointArm rig world actor direction
            | BodyGesture.KeepBall _
            | BodyGesture.Feel _
            | BodyGesture.SetPiece _
            | BodyGesture.NoGesture -> ()

            ConstraintSolve.correctives rig world
            BodyFall.applyStagger animation rig plan.Body now facing world
            BodyFall.applyLean animation rig plan.Body now facing world
            BodyFall.applyBrace animation facing rig world brace

            match BodyFall.slideHand animation now plan.Body facing rig world with
            | ValueSome(struct (arm, effector, goal, weight)) ->
                BodyFall.solveArmBlended rig world actor effector arm goal weight
            | ValueNone -> ()

            let hands =
                0.5f
                * (PoseEvaluation.handPoint world rig.LeftArm
                   + PoseEvaluation.handPoint world rig.RightArm)

            if set <> Vector4.Zero || mood.Lift > 0.0f then
                let onCore =
                    Matrix4x4.CreateRotationY set.Y
                    * Matrix4x4.CreateTranslation(
                        Vector3.Transform(Vector3(set.X, mood.Lift, set.Z), Matrix4x4.CreateRotationY -coreFacing)
                    )

                for node = 0 to world.Length - 1 do
                    world[node] <- world[node] * onCore

            let inverseBind =
                match body with
                | Some body -> body.InverseBind
                | None -> rig.InverseBind

            for joint = 0 to rig.JointNodes.Length - 1 do
                palette[offset + joint] <-
                    inverseBind[joint]
                    * Matrix4x4.CreateScale(stature)
                    * world[rig.JointNodes[joint]]

            ValueSome
                { Clip = features.ClipOf[int mainFrame]
                  Frame = mainFrame
                  PlaybackRate = main.Rate
                  LeftGround = leftGround
                  RightGround = rightGround
                  Switched = main.Switched
                  LeftResidual = leftResidual
                  RightResidual = rightResidual
                  Place = rootPosition
                  Hands = rootPosition + Vector3.Transform(hands, Matrix4x4.CreateRotationY facing) }
