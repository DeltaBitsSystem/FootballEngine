namespace FootballEngine.Client.Animation

open FootballEngine

open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.Numerics
open System.Threading
open Fenix.Engine.Core
open FootballEngine.Core.Match

/// A stance holds the foot at a world anchor. When it ends, or a switch replaces the clip under it, the pull it
/// exerted at that instant is kept as a local offset that fades, so the foot never chases an anchor it has left.
[<Struct>]
type private FootLock =
    {
        Active: bool
        Start: int
        End: int
        World: Vector3
        /// A new stance eases onto its anchor over the engage window: capture labels contact with the sole still
        /// a little above the grass, and the anchor sits on it. Only an anchor carried across a switch skips this.
        RampIn: bool
        EndOffset: Vector3
        /// Lock weights also soften the leg solve, so each fading offset keeps the weight it had when it was taken:
        /// a stance cut short before it fully engaged must not release from full strength.
        EndWeight: float32
        HasEndOffset: bool
        /// The stance this lock replaced, still releasing its end offset.
        ReleaseEnd: int
        ReleaseOffset: Vector3
        ReleaseWeight: float32
        /// Pull carried across a switch; clip frames reset there, so it fades with time instead.
        SwitchOffset: Vector3
        SwitchWeight: float32
        SwitchTick: float32
    }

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
    member val Locks = Array.zeroCreate<FootLock> 2
    /// Each foot's support and drop support as the last switch left them (left, right, then the drop's), which the
    /// new frame's own weights take over from, as the pose takes over from its offsets.
    member val EntrySupport = Array.zeroCreate<float32> 4
    /// The strike being played (index into the features' strikes), or -1 while the search drives the chain.
    member val Action = -1 with get, set
    /// Core's commit for that strike in subticks, where its contact frame has to land.
    member val ActionContact = 0.0f with get, set
    /// The task last played, so a strike's own recovery does not start it a second time.
    member val ActionTask = 0UL with get, set
    /// Per-actor critically damped biomechanics state (smoothed accel, banking, inertial gaze).
    member val Biomechanics = BiomechanicsState.Zero with get, set

[<Struct>]
type private RootState =
    { Position: Vector3
      Yaw: float32
      Velocity: Vector3 }

type private EvalScratch(joints: int) =
    member val MainLocal = Array.zeroCreate<RigLocalPose> joints
    member val NextLocal = Array.zeroCreate<RigLocalPose> joints
    member val LockLocal = Array.zeroCreate<RigLocalPose> joints
    member val LockWorld = Array.create joints Matrix4x4.Identity
    member val QueryPadded = Array.zeroCreate<float32> MotionFeatures.paddedDimensions
    member val StaleKeys = List<int>()


/// Motion matching evaluated as a pure function of the Core roots: a search chain restarts at every anchor tick and
/// advances on a fixed grid, so a cold evaluation (seek, recovered window) reproduces the palette of live playback.
/// Consecutive chains are crossfaded before the next anchor takes over, which removes the restart pop.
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

    let caches = ConcurrentDictionary<PlayerId, struct (int * Dictionary<int, Chain>)>()
    let biomechStates = ConcurrentDictionary<PlayerId, BiomechanicsState>()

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

    let mutable lastStay = 0.0f
    let mutable lastBest = 0.0f
    let mutable lastForced = false
    let mutable searches = 0L
    let mutable strikes = 0L

    let template =
        SupportPlanner.initialize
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
          Velocity = MotionInput.vector plan.Root.Velocity }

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
                          Velocity = Vector3.Lerp(first.Velocity, second.Velocity, fraction) }
                else
                    ValueSome
                        { first with
                            Position = first.Position + first.Velocity * (fraction * animation.TickSeconds) }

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

    let contact frame foot =
        db.Contacts[frame] &&& (1uy <<< foot) <> 0uy

    let stanceEnd frame foot =
        let last = clipLast frame
        let mutable cursor = frame

        while cursor <= last && contact cursor foot do
            cursor <- cursor + 1

        cursor

    let leg foot =
        if foot = 0 then rig.LeftLeg else rig.RightLeg

    /// How fully the capture plants a foot at `frame`: 1 inside a labelled stance, easing in over a lock's engage
    /// frames and out over its release frames, so a foot settles onto the grass as smoothly as a lock takes it. A
    /// stance that runs off either end of its clip holds to that end: an idle loop never lifts its feet.
    let supportOver (engage: float32) (release: float32) (frame: float32) foot =
        let at = int frame

        if not (contact at foot) then
            0.0f
        else
            let first = clipFirst at
            let last = clipLast at
            let reachIn = int (ceil engage) + 1
            let reachOut = int (ceil release) + 1
            let mutable start = at

            while start > first && at - start < reachIn && contact (start - 1) foot do
                start <- start - 1

            let mutable finish = at

            while finish < last && finish - at < reachOut && contact (finish + 1) foot do
                finish <- finish + 1

            let into =
                if start = first then
                    1.0f
                else
                    (frame - float32 start) / engage

            let until =
                if finish = last then
                    1.0f
                else
                    (float32 (finish + 1) - frame) / release

            let weight = Math.Clamp(min into until, 0.0f, 1.0f)
            weight * weight * (3.0f - 2.0f * weight)

    let support = supportOver config.LockEngageFrames config.LockReleaseFrames

    /// The same stance, eased over the pelvis drop's slower ramp.
    let dropSupport =
        let frames = max 1.0f (config.StanceDropRampSeconds * float32 db.RateHz)
        supportOver frames frames

    /// A chain's support weights at `frame`, carried from what they were at its last switch: a switch may land on a
    /// frame the clip already plants, and taking the new weight at once dropped the sole centimetres in one tick.
    /// Each weight takes over across its own ramp, the lock's engage frames or the drop's slower one.
    let supports (chain: Chain) (frame: float32) (time: float32) foot =
        let since = max 0.0f ((time - float32 chain.SwitchTick) * framesPerTick)

        let blend carried now ramp =
            let r = Math.Clamp(since / ramp, 0.0f, 1.0f)
            carried + (now - carried) * (r * r * (3.0f - 2.0f * r))

        struct (blend chain.EntrySupport[foot] (support frame foot) config.LockEngageFrames,
                blend
                    chain.EntrySupport[2 + foot]
                    (dropSupport frame foot)
                    (max 1.0f (config.StanceDropRampSeconds * float32 db.RateHz)))

    /// World sole of the chain's output at a stance start, placed on the grass under the root of that instant.
    let localSole (scratch: EvalScratch) (chain: Chain) (frame: float32) (time: float32) foot stature =
        let frame = min frame (float32 (clipLast (int chain.Frame)))
        poseInto chain frame time stature scratch.LockLocal
        MotionFeatures.forward rig scratch.LockLocal scratch.LockWorld
        MotionFeatures.sole scratch.LockWorld (leg foot) stature

    let anchorAt (scratch: EvalScratch) source actor (chain: Chain) (frame: float32) (time: float32) foot stature =
        match rootAt source actor time with
        | ValueNone -> ValueNone
        | ValueSome root ->
            let world =
                MotionFeatures.toWorld
                    root.Position.X
                    root.Position.Z
                    root.Yaw
                    (localSole scratch chain frame time foot stature)

            ValueSome(Vector3(world.X, 0.0f, world.Z))

    let poseQuery (query: float32[]) (frame: float32) =
        let row = int (MathF.Round frame) * features.Dimensions

        for dim = 12 to 23 do
            query[dim] <- features.Values[row + dim]

    let trajectoryQuery (query: float32[]) source actor (tick: int) =
        match rootAt source actor (float32 tick) with
        | ValueNone -> false
        | ValueSome now ->
            let mutable complete = true

            for k = 0 to MotionFeatures.futureFrames.Length - 1 do
                let ahead = float32 MotionFeatures.futureFrames[k] / framesPerTick

                match rootAt source actor (float32 tick + ahead) with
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
            complete

    let cycling source actor tick =
        match rootAt source actor (float32 tick) with
        | ValueSome root -> Vector2(root.Velocity.X, root.Velocity.Z).Length() > config.CyclingSpeed
        | ValueNone -> false

    let playbackRate source actor tick frame =
        match rootAt source actor (float32 tick) with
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
                    core > config.CyclingSpeed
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

    let release frame finish =
        max 0.0f (1.0f - (frame - float32 finish) / config.LockReleaseFrames)

    let fade (lock: FootLock) (time: float32) =
        max 0.0f (1.0f - (time - lock.SwitchTick) * framesPerTick / config.LockReleaseFrames)

    /// Where a lock puts a foot whose capture sole is `sole`, and how strongly it holds it. `local` maps a world
    /// anchor into the frame the sole is expressed in.
    let pull (lock: FootLock) (frame: float32) (time: float32) (sole: Vector3) (local: Vector3 -> Vector3) stature =
        let mutable target = sole
        let mutable weight = 0.0f

        if lock.Active && frame >= float32 lock.Start && frame < float32 lock.End then
            let anchor = local lock.World

            let engage =
                if lock.RampIn then
                    Math.Clamp((frame - float32 lock.Start) / config.LockEngageFrames, 0.0f, 1.0f)
                else
                    1.0f

            let slip = Vector3.Distance(anchor, sole) / stature

            let hold =
                Math.Clamp((config.LockSlipEnd - slip) / (config.LockSlipEnd - config.LockSlipStart), 0.0f, 1.0f)

            weight <- engage * hold * hold * (3.0f - 2.0f * hold)
            target <- Vector3.Lerp(sole, anchor, weight)
        elif lock.Active && frame >= float32 lock.End && lock.HasEndOffset then
            let fading = release frame lock.End
            weight <- lock.EndWeight * fading
            target <- sole + lock.EndOffset * fading
        elif lock.ReleaseEnd <> Int32.MinValue && frame >= float32 lock.ReleaseEnd then
            let fading = release frame lock.ReleaseEnd
            weight <- lock.ReleaseWeight * fading
            target <- sole + lock.ReleaseOffset * fading

        let switchWeight = fade lock time

        if
            switchWeight > 0.0f
            && (lock.SwitchOffset <> Vector3.Zero || lock.SwitchWeight > 0.0f)
        then
            target <- target + lock.SwitchOffset * switchWeight
            weight <- max weight (lock.SwitchWeight * switchWeight)

        struct (target, weight)

    let idle =
        { Active = false
          Start = 0
          End = 0
          World = Vector3.Zero
          RampIn = false
          EndOffset = Vector3.Zero
          EndWeight = 0.0f
          HasEndOffset = false
          ReleaseEnd = Int32.MinValue
          ReleaseOffset = Vector3.Zero
          ReleaseWeight = 0.0f
          SwitchOffset = Vector3.Zero
          SwitchWeight = 0.0f
          SwitchTick = 0.0f }

    let replace (current: FootLock) start finish world =
        { current with
            Active = true
            Start = start
            End = finish
            World = world
            RampIn = true
            EndOffset = Vector3.Zero
            EndWeight = 0.0f
            HasEndOffset = false
            ReleaseEnd =
                (if current.Active && current.HasEndOffset then
                     current.End
                 else
                     Int32.MinValue)
            ReleaseOffset = current.EndOffset
            ReleaseWeight = current.EndWeight }

    let toLocalAt source actor time =
        match rootAt source actor time with
        | ValueSome root -> ValueSome(fun (world: Vector3) -> MotionInput.localPoint root.Position root.Yaw world)
        | ValueNone -> ValueNone

    /// The stance ends where the capture lifts the foot beyond the leg's reach of its anchor, if that comes before
    /// the label ends. Labels run until the toes leave, while the push-off already raises the sole; held there, the
    /// knee locks straight and the foot still falls short. Ending the stance hands the foot to the release instead.
    let reachableEnd
        (scratch: EvalScratch)
        source
        actor
        (chain: Chain)
        (timeOf: float32 -> float32)
        start
        finish
        foot
        world
        stature
        =
        let leg = leg foot
        let mutable cursor = start + 1
        let mutable finishAt = finish

        while cursor < finishAt do
            let time = timeOf (float32 cursor)

            match toLocalAt source actor time with
            | ValueSome local ->
                let sole = localSole scratch chain (float32 cursor) time foot stature
                let hip = scratch.LockWorld[leg.Upper].Translation
                let knee = scratch.LockWorld[leg.Lower].Translation
                let ankle = scratch.LockWorld[leg.End].Translation
                let limit = Vector3.Distance(hip, knee) + Vector3.Distance(knee, ankle)
                let reach = (local world - (sole - ankle) - hip).Length()

                if reach > limit - config.LockedSoftReach * stature then
                    finishAt <- cursor
                else
                    cursor <- cursor + 1
            | ValueNone -> cursor <- cursor + 1

        finishAt

    /// Locks follow the capture's contact labels. `switchedFrom` is the frame shown just before a switch, if any.
    let planLocks
        (scratch: EvalScratch)
        source
        actor
        (chain: Chain)
        (previous: FootLock[])
        (switchedFrom: float32 voption)
        stature
        =
        let frame = chain.Frame
        let start = int frame
        let rate = framesPerTick * chain.Rate
        let horizon = frame + rate * float32 config.SearchIntervalTicks
        let last = clipLast start
        let tick = float32 chain.Tick
        let timeOf (at: float32) = tick + (at - frame) / rate

        let stanceUntil from foot world =
            reachableEnd scratch source actor chain timeOf from (stanceEnd from foot) foot world stature

        for foot = 0 to 1 do
            let current = previous[foot]
            chain.Locks[foot] <- current

            match switchedFrom, toLocalAt source actor tick with
            | ValueSome before, ValueSome local ->
                // The new chain's output equals the old one at the switch, so its sole is the visible capture sole.
                let sole = localSole scratch chain frame tick foot stature
                let struct (target, held) = pull current before tick sole local stature

                let standing =
                    current.Active
                    && before >= float32 current.Start
                    && before < float32 current.End

                let planted = standing && not current.RampIn

                let carried =
                    { idle with
                        SwitchOffset = target - sole
                        SwitchWeight = held
                        SwitchTick = tick }

                chain.Locks[foot] <-
                    if contact start foot && planted then
                        // A foot planted on both sides of a switch must not move: keep the old world anchor.
                        { idle with
                            Active = true
                            Start = start
                            End = stanceUntil start foot current.World
                            World = current.World }
                    elif contact start foot && standing then
                        // A foot still landing keeps its anchor too, and its ramp goes on where it was: a fresh anchor
                        // with the old pull carried as a fading offset slid the target a centimetre or two as the new
                        // lock took over.
                        { idle with
                            Active = true
                            Start = start - int (MathF.Round(before - float32 current.Start))
                            End = stanceUntil start foot current.World
                            World = current.World
                            RampIn = true
                            SwitchOffset = current.SwitchOffset
                            SwitchWeight = current.SwitchWeight
                            SwitchTick = current.SwitchTick }
                    elif contact start foot then
                        match anchorAt scratch source actor chain frame tick foot stature with
                        | ValueSome world ->
                            { carried with
                                Active = true
                                Start = start
                                End = stanceUntil start foot world
                                World = world
                                RampIn = true }
                        | ValueNone -> carried
                    else
                        carried
            | ValueSome _, ValueNone -> chain.Locks[foot] <- idle
            | ValueNone, _ -> ()

            // The pull the stance exerts as it ends becomes the offset its release fades out. It runs before a new
            // stance replaces this one (which inherits it) and again for a stance that also ends before next step.
            let settleEnd () =
                let lock = chain.Locks[foot]

                if lock.Active && not lock.HasEndOffset && float32 lock.End < horizon then
                    let time = tick + (float32 lock.End - frame) / rate

                    match toLocalAt source actor time with
                    | ValueSome local ->
                        let sole = localSole scratch chain (float32 lock.End) time foot stature
                        // The last instant of the stance, with no switch pull, is exactly what the release starts from.
                        let stance =
                            { lock with
                                SwitchOffset = Vector3.Zero
                                ReleaseEnd = Int32.MinValue }

                        // The float just below End: past frame 16384 a fixed 1e-3 rounds back onto End itself, which
                        // read as no hold and dropped a planted foot in one frame.
                        let struct (held, weight) =
                            pull stance (MathF.BitDecrement(float32 lock.End)) time sole local stature

                        chain.Locks[foot] <-
                            { lock with
                                EndOffset = held - sole
                                EndWeight = weight
                                HasEndOffset = true }
                    | ValueNone -> chain.Locks[foot] <- { lock with HasEndOffset = true }

            settleEnd ()
            let lock = chain.Locks[foot]

            if not lock.Active || frame >= float32 lock.End then
                // A stance beginning before the next grid step is anchored now, at its own instant.
                let mutable cursor =
                    if lock.Active then
                        max (start + 1) lock.End
                    else
                        max (start + 1) (int (ceil frame))

                let mutable found = false

                while not found && float32 cursor < horizon && cursor <= last do
                    if contact cursor foot && not (contact (cursor - 1) foot) then
                        found <- true
                    else
                        cursor <- cursor + 1

                if found then
                    let time = tick + (float32 cursor - frame) / rate

                    match anchorAt scratch source actor chain (float32 cursor) time foot stature with
                    | ValueSome world ->
                        chain.Locks[foot] <- replace lock cursor (stanceUntil cursor foot world) world
                        settleEnd ()
                    | ValueNone -> ()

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

        for foot in 0..1 do
            let struct (planted, dropPlanted) = supports chain source tick foot
            chain.EntrySupport[foot] <- planted
            chain.EntrySupport[2 + foot] <- dropPlanted

        let struct (px, pv) = decay chain.PelvisX chain.PelvisV seconds
        let sourceVelocity = pelvisVelocity source chain.Rate
        let targetVelocity = pelvisVelocity (float32 target) 1.0f
        chain.PelvisX <- px + samplePelvis source - db.Pelvis[target]
        chain.PelvisV <- pv + sourceVelocity - targetVelocity
        chain.SwitchTick <- chain.Tick
        chain.Frame <- float32 target

    let start (scratch: EvalScratch) source actor (chain: Chain) stature =
        if not (trajectoryQuery scratch.QueryPadded source actor chain.Tick) then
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

                for foot in 0..1 do
                    chain.EntrySupport[foot] <- support (float32 best) foot
                    chain.EntrySupport[2 + foot] <- dropSupport (float32 best) foot

                chain.Rate <- slew chain.Rate (playbackRate source actor chain.Tick best)
                chain.Switched <- true

                let initialLocks = [| idle; idle |]
                let rate = framesPerTick * chain.Rate
                let tick = float32 chain.Tick
                let timeOf (at: float32) = tick + (at - float32 best) / rate

                for foot in 0..1 do
                    if contact best foot then
                        match anchorAt scratch source actor chain (float32 best) tick foot stature with
                        | ValueSome world ->
                            initialLocks[foot] <-
                                { idle with
                                    Active = true
                                    Start = best
                                    End =
                                        reachableEnd
                                            scratch
                                            source
                                            actor
                                            chain
                                            timeOf
                                            best
                                            (stanceEnd best foot)
                                            foot
                                            world
                                            stature
                                    World = world
                                    RampIn = false }
                        | ValueNone -> ()

                planLocks scratch source actor chain initialLocks ValueNone stature
                true

    let strikeLead = config.StrikeLeadSeconds / animation.TickSeconds

    /// The earliest strike Core has published whose contact falls within the lead from this step. Plans up to the
    /// presentation delay ahead are already sealed, as for the trajectory query, so looking ahead is deterministic.
    let strikeAhead source actor (chain: Chain) =
        let mutable plan = template
        let mutable found = ValueNone
        let mutable ahead = 0

        while found.IsNone && float32 ahead <= strikeLead do
            if tryPlan source actor (chain.Tick + ahead) &plan then
                let consider foot (overlay: FootOverlay) =
                    let untilContact = overlay.Preparation.Finish - float32 chain.Tick

                    if
                        found.IsNone
                        && overlay.Active
                        && (overlay.Family = MotionFamily.FootStrike
                            || overlay.Family = MotionFamily.Reception)
                        && overlay.TaskId <> chain.ActionTask
                        && untilContact > 0.0f
                        && untilContact <= strikeLead
                    then
                        found <- ValueSome(struct (foot, overlay))

                consider 0 plan.LeftOverlay
                consider 1 plan.RightOverlay

            // Every tick: Core publishes a reception at the touch itself, so its task is in the plan of its contact tick
            // only, and a search-interval stride stepped over it three times in four.
            ahead <- ahead + 1

        found

    /// The captured strike of this foot closest to the swing Core's ball speed asks for and to the speed the
    /// player arrives at; ties keep the earlier strike, so the choice is a pure function of the inputs. A reception
    /// is chosen by its approach alone, and only within ReceptionMaxSpeedMismatch of the receiver's speed.
    let chooseStrike source actor (chain: Chain) foot (overlay: FootOverlay) =
        let swing = overlay.Power / config.StrikeBallPerFootSpeed

        let arriving =
            match rootAt source actor (float32 chain.Tick) with
            | ValueSome root -> Vector2(root.Velocity.X, root.Velocity.Z).Length()
            | ValueNone -> 0.0f

        let mutable best = -1
        let mutable bestCost = Single.MaxValue

        for index = 0 to features.Strikes.Length - 1 do
            let strike = features.Strikes[index]

            if strike.Foot = foot && strike.Family = overlay.Family then
                let approach = features.Speed[(strike.Entry + strike.Contact) / 2]
                let mismatch = abs (approach - arriving)

                let cost =
                    if strike.Family = MotionFamily.Reception then
                        if mismatch <= config.ReceptionMaxSpeedMismatch then
                            mismatch
                        else
                            Single.MaxValue
                    else
                        abs (strike.FootSpeed - swing) + config.StrikeApproachWeight * mismatch

                if cost < bestCost then
                    best <- index
                    bestCost <- cost

        best

    /// Rate that brings `frame` to the strike's contact frame exactly at Core's commit.
    let strikeRate (chain: Chain) (strike: MotionStrike) =
        let remaining = (chain.ActionContact - float32 chain.Tick) * framesPerTick

        if remaining <= 0.0f then
            1.0f
        else
            Math.Clamp((float32 strike.Contact - chain.Frame) / remaining, config.StrikeMinRate, config.StrikeMaxRate)

    /// Whether the strike being played is still Core's: a cancelled task stops the kick before it lands. An announced
    /// strike is in the plan of this step; a reception, published at the touch, only in that of its contact tick.
    let strikeStands source actor (chain: Chain) =
        let mutable plan = template

        let holds tick =
            tryPlan source actor tick &plan
            && ((plan.LeftOverlay.Active && plan.LeftOverlay.TaskId = chain.ActionTask)
                || (plan.RightOverlay.Active && plan.RightOverlay.TaskId = chain.ActionTask))

        float32 chain.Tick >= chain.ActionContact
        || holds chain.Tick
        || holds (int (MathF.Ceiling chain.ActionContact))

    /// Plays a strike in place of the search: entered when Core announces one, warped onto its commit, and left
    /// after the follow-through, when the search takes over again through the usual inertialized switch.
    /// Returns whether the action owns this step, and whether it switched clips.
    let actionStep source actor (chain: Chain) =
        if chain.Action >= 0 then
            let strike = features.Strikes[chain.Action]

            if chain.Frame < float32 strike.Exit && strikeStands source actor chain then
                chain.Rate <- strikeRate chain strike
                struct (true, false)
            else
                chain.Action <- -1
                struct (false, false)
        else
            match strikeAhead source actor chain with
            | ValueSome(struct (foot, overlay)) ->
                match chooseStrike source actor chain foot overlay with
                | index when index >= 0 ->
                    let strike = features.Strikes[index]
                    let need = (overlay.Preparation.Finish - float32 chain.Tick) * framesPerTick
                    let lead = min need (float32 (strike.Contact - strike.Entry))
                    switchTo chain (strike.Contact - int (MathF.Round lead))
                    Interlocked.Increment(&strikes) |> ignore
                    chain.Action <- index
                    chain.ActionContact <- overlay.Preparation.Finish
                    chain.ActionTask <- overlay.TaskId
                    chain.Rate <- strikeRate chain strike
                    struct (true, true)
                | _ -> struct (false, false)
            | ValueNone -> struct (false, false)

    let step (scratch: EvalScratch) source actor (chain: Chain) stature =
        let previous = Array.copy chain.Locks

        let advanced =
            chain.Frame + framesPerTick * chain.Rate * float32 config.SearchIntervalTicks

        chain.Tick <- chain.Tick + config.SearchIntervalTicks
        let continuing = min (int (MathF.Round advanced)) (clipLast (int chain.Frame))

        let horizon =
            framesPerTick * config.MaxPlaybackRate * float32 config.SearchIntervalTicks

        let exhausted = float32 continuing + horizon >= float32 (clipLast (int chain.Frame))
        chain.Frame <- min advanced (float32 (clipLast (int chain.Frame)))

        let before = chain.Frame
        let struct (acting, actionSwitched) = actionStep source actor chain

        let switched =
            if acting then
                actionSwitched
            elif trajectoryQuery scratch.QueryPadded source actor chain.Tick then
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

                // Only a candidate beating the margin can be taken, so the search may prune against it directly.
                let limit =
                    if stay = Single.MaxValue then
                        Single.MaxValue
                    else
                        stay - config.SwitchMargin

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
                    && (exhausted || (not nearby && bestCost < stay - config.SwitchMargin))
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
            chain.Rate <- slew chain.Rate (playbackRate source actor chain.Tick (int chain.Frame))

        planLocks scratch source actor chain previous (if switched then ValueSome before else ValueNone) stature

    let chainAt (scratch: EvalScratch) source actor (chains: Dictionary<int, Chain>) startTick grid stature =
        let fresh () =
            let chain = Chain(startTick, joints)

            if start scratch source actor chain stature then
                chains[startTick] <- chain
                ValueSome chain
            else
                ValueNone

        let chain =
            match chains.TryGetValue startTick with
            | true, chain when chain.Tick <= grid -> ValueSome chain
            | _ -> fresh ()

        match chain with
        | ValueSome chain ->
            while chain.Tick < grid do
                step scratch source actor chain stature

            ValueSome chain
        | ValueNone -> ValueNone

    let footTarget (chain: Chain) (frame: float32) (time: float32) foot (world: Matrix4x4[]) stature root yaw =
        let current = MotionFeatures.sole world (leg foot) stature

        let struct (target, weight) =
            pull chain.Locks[foot] frame time current (fun anchor -> MotionInput.localPoint root yaw anchor) stature

        let struct (planted, dropPlanted) = supports chain frame time foot
        struct (target, weight, planted, dropPlanted)

    let overlayWeight (time: MotionTime) (overlay: FootOverlay) =
        let now = MotionTime.value time

        if not overlay.Active || now > overlay.Recovery.Finish then
            0.0f
        else
            let ramp = config.OverlayBlendSeconds / animation.TickSeconds
            let rising = (now - overlay.Preparation.Start) / ramp
            let falling = (overlay.Recovery.Finish - now) / ramp
            // Eased, so the foot leaves the capture for the task with no step in speed: a linear ramp swung the leg
            // toward a touch half a metre away and the knee jerked at 515 m/s² on the first frame.
            let u = Math.Clamp(min rising falling, 0.0f, 1.0f)
            u * u * (3.0f - 2.0f * u)

    member _.Features = features
    member _.Searches = searches
    /// Captured strikes entered on Core's announcement, for the corpus meter.
    member _.Strikes = strikes
    /// Costs of the latest search step: continuing, best candidate, and whether continuing was impossible.
    member _.LastSearch = struct (lastStay, lastBest, lastForced)

    static member Create(db: MotionDatabase, rig: RigDefinition, animation: AnimationConfig, config: MatchingConfig) =
        MatchingConfig.validate config
        |> Result.bind (fun config ->
            MotionFeatures.withMirroredActions db rig config.MirrorFamilies
            |> Result.bind (fun db -> MotionFeatures.grounded db rig config.GroundLiftSeconds)
            |> Result.bind (fun db ->
                MotionFeatures.build db rig config
                |> Result.map (fun features -> MotionMatcher(db, rig, animation, config, features))))

    /// Drops every cached chain; the next evaluation rebuilds from its anchor exactly as a cold start would.
    member _.Reset() =
        caches.Clear()
        biomechStates.Clear()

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
            ?gesture: OfficialGesture
        ) : MatchedPose voption =
        let actor = plan.Root.Actor
        let stature = plan.Root.Morphology.Height / 1.8f

        let chains =
            match caches.TryGetValue actor with
            | true, struct (generation, chains) when generation = plan.Root.Generation -> chains
            | _ ->
                let chains = Dictionary<int, Chain>()
                caches[actor] <- struct (plan.Root.Generation, chains)
                chains

        let now = MotionTime.value time
        let anchor = (time.Tick / config.AnchorIntervalTicks) * config.AnchorIntervalTicks
        let grid = (time.Tick / config.SearchIntervalTicks) * config.SearchIntervalTicks
        let mainStart = max 0 (anchor - config.AnchorIntervalTicks)
        let fadeStart = anchor + config.AnchorIntervalTicks - config.CrossfadeTicks

        let evalScratch = evalScratches.Value
        let stale = evalScratch.StaleKeys
        stale.Clear()

        for key in chains.Keys do
            if key < mainStart || key > anchor then
                stale.Add key

        for key in stale do
            chains.Remove key |> ignore

        let main =
            match chainAt evalScratch source actor chains mainStart grid stature with
            | ValueSome chain -> ValueSome chain
            // Plans older than the live window are gone; restart at the present rather than show nothing.
            | ValueNone -> chainAt evalScratch source actor chains anchor grid stature

        match main with
        | ValueNone -> ValueNone
        | ValueSome main ->
            let mainLocal = evalScratch.MainLocal
            let nextLocal = evalScratch.NextLocal
            let lockWorld = evalScratch.LockWorld

            let blend =
                if main.Start <> anchor && time.Tick >= fadeStart then
                    let u =
                        Math.Clamp((now - float32 fadeStart) / float32 config.CrossfadeTicks, 0.0f, 1.0f)

                    u * u * (3.0f - 2.0f * u)
                else
                    0.0f

            let next =
                if blend > 0.0f then
                    chainAt evalScratch source actor chains anchor grid stature
                else
                    ValueNone

            let mainFrame = frameAt main now
            poseInto main mainFrame now stature mainLocal

            // Each chain locks its own soles; blending targets taken against the blended pose would let one
            // chain's anchor yank a foot the other chain still has in the air.
            let blendedTargets =
                match next with
                | ValueSome next ->
                    let nextFrame = frameAt next now
                    poseInto next nextFrame now stature nextLocal
                    MotionFeatures.forward rig mainLocal lockWorld

                    let struct (mainLeft, mainLeftWeight, mainLeftSupport, mainLeftDrop) =
                        footTarget main mainFrame now 0 lockWorld stature rootPosition facing

                    let struct (mainRight, mainRightWeight, mainRightSupport, mainRightDrop) =
                        footTarget main mainFrame now 1 lockWorld stature rootPosition facing

                    MotionFeatures.forward rig nextLocal lockWorld

                    let struct (nextLeft, nextLeftWeight, nextLeftSupport, nextLeftDrop) =
                        footTarget next nextFrame now 0 lockWorld stature rootPosition facing

                    let struct (nextRight, nextRightWeight, nextRightSupport, nextRightDrop) =
                        footTarget next nextFrame now 1 lockWorld stature rootPosition facing

                    for node = 0 to rig.Bind.Length - 1 do
                        let a = mainLocal[node]
                        let b = nextLocal[node]

                        mainLocal[node] <-
                            { a with
                                Rotation = Quaternion.Slerp(a.Rotation, b.Rotation, blend)
                                Translation = Vector3.Lerp(a.Translation, b.Translation, blend) }

                    ValueSome(
                        struct (Vector3.Lerp(mainLeft, nextLeft, blend),
                                mainLeftWeight + (nextLeftWeight - mainLeftWeight) * blend,
                                mainLeftSupport + (nextLeftSupport - mainLeftSupport) * blend,
                                mainLeftDrop + (nextLeftDrop - mainLeftDrop) * blend,
                                Vector3.Lerp(mainRight, nextRight, blend),
                                mainRightWeight + (nextRightWeight - mainRightWeight) * blend,
                                mainRightSupport + (nextRightSupport - mainRightSupport) * blend,
                                mainRightDrop + (nextRightDrop - mainRightDrop) * blend)
                    )
                | ValueNone -> ValueNone

            let uprightInit = 1.0f - BodyFall.fallWeight animation now plan.Body
            let airInit = BodyFall.airborneWeight rootPosition.Y

            let mutable biomech =
                match biomechStates.TryGetValue actor with
                | true, s -> s
                | false, _ -> BiomechanicsState.Zero

            MotionBiomechanics.apply animation rig plan now facing uprightInit airInit &biomech mainLocal

            biomechStates[actor] <- biomech
            BodyFall.applyAirborne rig rootPosition.Y mainLocal
            BodyFall.applyLocal animation rig plan.Body now stature mainLocal

            // Living idle ("free-roam" readiness): each player carries his own deterministic phase and tempo from
            // plan.Seed (never touching the sporting RNG), so 22 players at kickoff or off-ball breathe, shift weight
            // between feet, hold a slightly staggered athletic stance and scan the pitch instead of freezing as clones.
            let seedUnit (salt: uint64) =
                let mutable h = plan.Seed ^^^ (salt * 0x9E3779B97F4A7C15UL)
                h <- (h ^^^ (h >>> 30)) * 0xBF58476D1CE4E5B9UL
                h <- (h ^^^ (h >>> 27)) * 0x94D049BB133111EBUL
                h <- h ^^^ (h >>> 31)
                float32 (h &&& 0xFFFFFFUL) / 16777215.0f

            let idleAlert =
                let speed = plan.Root.Velocity.Length()
                let still = 1.0f - Math.Clamp(speed / config.CyclingSpeed, 0.0f, 1.0f)

                let steady =
                    1.0f
                    - Math.Clamp(abs plan.Root.AngularVelocity / config.StandingTurnRate, 0.0f, 1.0f)

                let uprightNow = 1.0f - BodyFall.fallWeight animation now plan.Body
                let airNow = BodyFall.airborneWeight rootPosition.Y

                still
                * still
                * (3.0f - 2.0f * still)
                * steady
                * steady
                * (3.0f - 2.0f * steady)
                * uprightNow
                * (1.0f - airNow)

            let throwFade = 1.0f - PoseEvaluation.throwMix animation now plan.Hands

            let twoPi = 6.2831853f
            let seconds = now * animation.TickSeconds
            let personalPhaseA = seedUnit 1UL * twoPi
            let personalPhaseB = seedUnit 2UL * twoPi
            let personalPhaseC = seedUnit 3UL * twoPi
            let personalStanceBias = seedUnit 4UL * 2.0f - 1.0f
            let personalWidthBonus = seedUnit 5UL * 0.06f

            if idleAlert > 0.0f then
                let weightFreq = 0.16f + seedUnit 6UL * 0.09f
                let scanFreq = 0.13f + seedUnit 7UL * 0.09f
                let breathFreq = 0.22f + seedUnit 8UL * 0.08f
                let swayWave = MathF.Sin(seconds * twoPi * weightFreq + personalPhaseA)
                let breathWave = MathF.Sin(seconds * twoPi * breathFreq + personalPhaseC)

                // Lateral pelvis weight shift: leg IK keeps both soles planted, so the hips and knees naturally load
                // one leg and relax the other over a 4-6 s cycle.
                if config.IdleWeightSway > 0.0f then
                    let pelvis = mainLocal[rig.Pelvis]

                    let shiftX =
                        (personalStanceBias * 0.35f + swayWave * 0.65f)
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
                        (personalStanceBias * 0.65f + swayWave * 0.35f)
                        * config.IdleTorsoYaw
                        * idleAlert

                    mainLocal[rig.Torso] <-
                        { torso with
                            Rotation =
                                Quaternion.Normalize(
                                    torso.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, torsoYaw)
                                ) }

                // Natural pitch scanning: neck and head smoothly look across teammates, marks and the ball.
                if config.IdleHeadScanYaw > 0.0f then
                    let scanWave =
                        MathF.Sin(seconds * twoPi * scanFreq + personalPhaseB) * 0.72f
                        + MathF.Sin(seconds * twoPi * scanFreq * 1.63f + personalPhaseC) * 0.28f

                    let scanYaw = scanWave * config.IdleHeadScanYaw * idleAlert
                    let neckYaw = scanYaw * animation.NeckShare
                    let headYaw = scanYaw - neckYaw
                    let neck = mainLocal[rig.Neck]

                    mainLocal[rig.Neck] <-
                        { neck with
                            Rotation =
                                Quaternion.Normalize(
                                    neck.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, neckYaw)
                                ) }

                    let head = mainLocal[rig.Head]

                    mainLocal[rig.Head] <-
                        { head with
                            Rotation =
                                Quaternion.Normalize(
                                    head.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, headYaw)
                                ) }

                // Subtle asymmetric elbow readiness + breathing micro-motion (smooth local flexion, zero IK pop).
                if config.AlertArmLift > 0.0f && throwFade > 0.0f then
                    let armAlert = idleAlert * throwFade

                    let leftFlex =
                        config.AlertArmLift
                        * (2.1f + 0.55f * personalStanceBias + 0.25f * breathWave)
                        * armAlert

                    let rightFlex =
                        config.AlertArmLift
                        * (2.1f - 0.55f * personalStanceBias - 0.25f * breathWave)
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

            let world = scratch.World
            MotionFeatures.forward rig mainLocal world

            let struct (leftCapture, leftCaptureLock, leftSupport, leftDropSupport, rightCapture, rightCaptureLock,
                        rightSupport, rightDropSupport) =
                match blendedTargets with
                | ValueSome targets -> targets
                | ValueNone ->
                    let struct (left, leftWeight, leftSupport, leftDrop) =
                        footTarget main mainFrame now 0 world stature rootPosition facing

                    let struct (right, rightWeight, rightSupport, rightDrop) =
                        footTarget main mainFrame now 1 world stature rootPosition facing

                    struct (left, leftWeight, leftSupport, leftDrop, right, rightWeight, rightSupport, rightDrop)

            let withTask foot (target: Vector3) weight =
                let overlay = if foot = 0 then plan.LeftOverlay else plan.RightOverlay
                let taskWeight = overlayWeight time overlay

                if taskWeight > 0.0f then
                    // Ball tasks own the foot while active; the capture only fills the ramps either side.
                    let support = if foot = 0 then plan.Left else plan.Right

                    let task =
                        MotionInput.localPoint
                            rootPosition
                            facing
                            (PoseEvaluation.footTaskTarget animation time support overlay)

                    let blended = Vector3.Lerp(target, task, taskWeight)

                    let warped =
                        MotionWarping.warpFootTarget
                            animation
                            now
                            overlay
                            rootPosition
                            facing
                            world
                            (leg foot)
                            stature
                            blended
                            taskWeight

                    struct (warped, weight * (1.0f - taskWeight), taskWeight)
                else
                    struct (target, weight, 0.0f)

            let solverLeg foot =
                let leg = leg foot
                let overlay = if foot = 0 then plan.LeftOverlay else plan.RightOverlay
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
                    Socket = PoseEvaluation.taskSocket animation time overlay leg stature
                    Pole =
                        Vector3(kneeward.X, kneeward.Y, max 0.0f kneeward.Z)
                        + Vector3.UnitZ * (0.05f * stature) }

            let struct (leftTarget, leftLock, leftTask) = withTask 0 leftCapture leftCaptureLock

            let struct (rightTarget, rightLock, rightTask) =
                withTask 1 rightCapture rightCaptureLock

            // The fall takes the feet off IK: each target is pulled to the foot's own pose before the solve.
            let fallenFoot foot =
                let leg = leg foot
                let overlay = if foot = 0 then plan.LeftOverlay else plan.RightOverlay

                { leg with
                    Socket = PoseEvaluation.taskSocket animation time overlay leg stature }

            let air = BodyFall.airborneWeight rootPosition.Y

            let leftTarget, leftLock =
                if air > 0.0f then
                    Vector3.Lerp(leftTarget, BodyFall.footPoint (fallenFoot 0) world, air), leftLock * (1.0f - air)
                else
                    leftTarget, leftLock

            let rightTarget, rightLock =
                if air > 0.0f then
                    Vector3.Lerp(rightTarget, BodyFall.footPoint (fallenFoot 1) world, air), rightLock * (1.0f - air)
                else
                    rightTarget, rightLock

            let leftTarget =
                BodyFall.footGoal animation now plan.Body (fallenFoot 0) world leftTarget

            let rightTarget =
                BodyFall.footGoal animation now plan.Body (fallenFoot 1) world rightTarget

            let leftTarget =
                BodyFall.slideFoot animation now plan.Body facing rig world 0 leftTarget

            let rightTarget =
                BodyFall.slideFoot animation now plan.Body facing rig world 1 rightTarget

            let leftLeg =
                let leg = solverLeg 0

                { leg with
                    Pole = BodyFall.slidePole animation now plan.Body rig world 0 leg.Pole }

            let rightLeg =
                let leg = solverLeg 1

                { leg with
                    Pole = BodyFall.slidePole animation now plan.Body rig world 1 leg.Pole }

            // How much of its weight each foot carries: a lock holds it, and a foot the capture plants carries
            // weight even where no lock was taken (standing still, a loop). A ball task or the air takes it away.
            // Grounding is off while the body falls, lies and gets up, as foot IK is (BodyFall.footGoal): the fall
            // places the legs, and the get-up blends grounding back as he stands.
            let upright = 1.0f - BodyFall.fallWeight animation now plan.Body

            let leftStand = upright * leftSupport * (1.0f - leftTask) * (1.0f - air)
            let rightStand = upright * rightSupport * (1.0f - rightTask) * (1.0f - air)
            let leftGround = max (upright * leftLock) leftStand
            let rightGround = max (upright * rightLock) rightStand

            // How much the player stands rather than walks or pivots, from Core's root.
            let stillness =
                let speed = plan.Root.Velocity.Length()
                let still = 1.0f - Math.Clamp(speed / config.CyclingSpeed, 0.0f, 1.0f)

                let steady =
                    1.0f
                    - Math.Clamp(abs plan.Root.AngularVelocity / config.StandingTurnRate, 0.0f, 1.0f)

                still * still * (3.0f - 2.0f * still) * steady * steady * (3.0f - 2.0f * steady)

            // Prevent boots and shins from crossing through each other during tight turns/jockeys, and widen the
            // stance to a balanced athletic base when standing still.
            let struct (leftTarget, rightTarget) =
                let active = upright * (1.0f - air)

                if active <= 0.0f then
                    struct (leftTarget, rightTarget)
                else
                    let smooth (edge0: float32) (edge1: float32) (x: float32) =
                        let u = Math.Clamp((x - edge0) / max 1e-5f (edge1 - edge0), 0.0f, 1.0f)
                        u * u * (3.0f - 2.0f * u)

                    let winZ = config.FootSeparationWindowZ * stature
                    let winY = config.FootSeparationWindowY * stature
                    let zProx = 1.0f - smooth (0.25f * winZ) winZ (abs (leftTarget.Z - rightTarget.Z))
                    let yProx = 1.0f - smooth (0.25f * winY) winY (abs (leftTarget.Y - rightTarget.Y))

                    let collisionGap = config.MinFootSeparation * stature * zProx * yProx
                    let idleShare = stillness * leftStand * rightStand
                    let idleGap = (config.AlertStanceWidth + personalWidthBonus) * stature * idleShare
                    let minGap = max collisionGap idleGap
                    let separation = leftTarget.X - rightTarget.X

                    // Natural staggered stance when standing still: one foot sits slightly ahead of the other so
                    // players at kickoff never look like identical tin soldiers with both toes on the same line.
                    let stagger =
                        personalStanceBias * config.IdleStanceStagger * stature * idleShare * active

                    let leftZ = leftTarget.Z + stagger * 0.5f
                    let rightZ = rightTarget.Z - stagger * 0.5f

                    if separation < minGap then
                        let push = (minGap - separation) * active
                        // Push the less-planted foot further so an anchored stance foot stays steady on the grass.
                        let leftGive = 1.0f - leftGround * 0.85f
                        let rightGive = 1.0f - rightGround * 0.85f
                        let totalGive = max 1e-4f (leftGive + rightGive)
                        let leftShift = push * (leftGive / totalGive)
                        let rightShift = push * (rightGive / totalGive)

                        struct (Vector3(leftTarget.X + leftShift, leftTarget.Y, leftZ),
                                Vector3(rightTarget.X - rightShift, rightTarget.Y, rightZ))
                    else
                        struct (Vector3(leftTarget.X, leftTarget.Y, leftZ),
                                Vector3(rightTarget.X, rightTarget.Y, rightZ))

            let soft held =
                (config.SoftReach + (config.LockedSoftReach - config.SoftReach) * held)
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

                socket - min socket (min (height (leg.BallSocket * stature)) under)

            // Each foot first takes the orientation it carries weight in, so every reach below is measured with the
            // socket offset it ends with. Its roll goes as it nears the grass (levelled by where it lands: a lock or
            // a stance carries a foot down from a capture that holds it in the air) and its pitch flattens as it is
            // planted. The goal stands the lowest point of the sole on the grass by how planted the foot is, and no
            // sole is sent below it, planted or not.

            // Pitch and toes level over the stance's slow ramp (flatten): a heel strike rolls flat over a tenth of a
            // second, and following the lock's three frames turned a toe-off into a jump of the ankle.
            let place (leg: RigLimb) (target: Vector3) ground flatten =
                let bound = target.Y + (standing leg - target.Y) * ground - standing leg

                let near =
                    1.0f
                    - Math.Clamp(
                        (bound - config.FlatFootHeight * stature)
                        / ((config.FreeFootHeight - config.FlatFootHeight) * stature),
                        0.0f,
                        1.0f
                    )

                let struct (normal, forward) =
                    ConstraintSolve.levelFoot
                        (Vector3.Normalize(Vector3.TransformNormal(leg.SocketNormal, world[leg.End])))
                        (Vector3.Normalize(Vector3.TransformNormal(leg.SocketForward, world[leg.End])))
                        (upright * max ground (near * near * (3.0f - 2.0f * near)))
                        flatten
                        config.StanceFlatPitch
                        config.StanceRollPitch

                // Standing, a planted foot turns out by the natural few degrees, whatever the capture's idle did;
                // walking or pivoting frees it. The actor-local frame faces +Z with the left side at +X.
                let outward =
                    if
                        Vector3.Dot(world[leg.Upper].Translation - world[rig.Pelvis].Translation, Vector3.UnitX)
                        >= 0.0f
                    then
                        1.0f
                    else
                        -1.0f

                let toeOut = outward * MathF.Atan2(forward.X, forward.Z)
                let held = Math.Clamp(toeOut, config.StandingToeOutMin, config.StandingToeOutMax)
                let turn = (held - toeOut) * outward * ground * stillness

                let struct (normal, forward) =
                    if abs turn < 1e-5f then
                        struct (normal, forward)
                    else
                        let yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn)
                        struct (Vector3.Transform(normal, yaw), Vector3.Transform(forward, yaw))

                ConstraintSolve.orient rig world leg normal forward
                struct (normal, forward)

            // The ground weight settles a sole onto the grass. A capture stance (stand) settles it from any height;
            // a lock's share only near the grass, since past the free height the lock lowers the foot itself, and
            // pulling it again held a releasing foot down and let it jump free.
            let goal (leg: RigLimb) (target: Vector3) ground stand =
                let floor = standing leg

                let near =
                    1.0f
                    - Math.Clamp(
                        (target.Y - floor - config.FlatFootHeight * stature)
                        / ((config.FreeFootHeight - config.FlatFootHeight) * stature),
                        0.0f,
                        1.0f
                    )

                let settle = max stand (ground * near * near * (3.0f - 2.0f * near))

                let grounded =
                    Vector3(target.X, max floor (target.Y + (floor - target.Y) * settle), target.Z)

                Vector3.Lerp(target, grounded, upright)

            // Where the capture itself has each sole, before a lock pulls it: the drop reads this, which moves as
            // smoothly as the capture, and not the lock's goal, which jumps centimetres as a lock engages.
            let captured (leg: RigLimb) =
                world[leg.End].Translation + Vector3.TransformNormal(leg.Socket, world[leg.End])

            let leftCaptured = captured leftLeg
            let rightCaptured = captured rightLeg
            let leftFlatten = upright * leftDropSupport * (1.0f - leftTask) * (1.0f - air)

            let rightFlatten = upright * rightDropSupport * (1.0f - rightTask) * (1.0f - air)

            let struct (leftNormal, leftForward) =
                place leftLeg leftTarget leftGround leftFlatten

            let struct (rightNormal, rightForward) =
                place rightLeg rightTarget rightGround rightFlatten

            // The grounded capture already carries the right pelvis height for its gait. A ball task reaching below
            // the captured hip lowers it, as far as that task owns the foot; so does a planted foot the leg cannot
            // put on the grass within its soft reach, by a little and over a slow ramp of the stance, so the body
            // never bobs to chase a long stride (the foot rolls for the rest, in the solve below).
            // A body contact or a standing tackle lowers the hips on purpose, beyond what a reach needs.
            // How far a planted foot's goal lies past the leg's planted reach, eased in by a softplus so the drop
            // grows smoothly from zero, and turned into pelvis travel by how vertical the leg is. The exact
            // two-bone answer grows like a square root at full extension and shook the pelvis by 20 to 30 g as a
            // walk's stance foot neared it; this one is smooth in the goal and in the planted weight.
            let stanceReach (leg: RigLimb) (target: Vector3) ground =
                if ground <= 0.0f then
                    0.0f
                else
                    let hip = world[leg.Upper].Translation
                    let toAnkle = target - Vector3.TransformNormal(leg.Socket, world[leg.End]) - hip
                    let distance = toAnkle.Length()

                    let limit =
                        Vector3.Distance(hip, world[leg.Lower].Translation)
                        + Vector3.Distance(world[leg.Lower].Translation, world[leg.End].Translation)
                        - soft ground

                    let ease = 0.5f * soft ground
                    let over = ease * MathF.Log(1.0f + MathF.Exp(min 30.0f ((distance - limit) / ease)))
                    let vertical = max 0.5f (-toAnkle.Y / max distance 1e-5f)
                    ground * over / vertical

            let stanceDrop =
                min
                    (config.StanceMaxDrop * stature)
                    (max
                        (stanceReach
                            leftLeg
                            (Vector3(leftCaptured.X, standing leftLeg, leftCaptured.Z))
                            (leftDropSupport * (1.0f - leftTask) * (1.0f - air)))
                        (stanceReach
                            rightLeg
                            (Vector3(rightCaptured.X, standing rightLeg, rightCaptured.Z))
                            (rightDropSupport * (1.0f - rightTask) * (1.0f - air))))

            let drop =
                max
                    (min
                        (animation.PelvisMaxDrop * stature)
                        (max
                            stanceDrop
                            (max
                                (leftTask * PoseEvaluation.requiredPelvisDrop world leftLeg leftTarget 0.0f)
                                (rightTask * PoseEvaluation.requiredPelvisDrop world rightLeg rightTarget 0.0f))))
                    (max
                        (BodyFall.crouchDrop animation now plan.Body * stature)
                        (BodyFall.slideDrop animation now plan.Body rig world leftTarget rightTarget stature))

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
                stand
                flatten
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
                    let flat = goal leg target ground stand
                    let hip = world[leg.Upper].Translation
                    let ankleGoal = flat - Vector3.TransformNormal(leg.Socket, world[leg.End])

                    let limit =
                        Vector3.Distance(hip, world[leg.Lower].Translation)
                        + Vector3.Distance(world[leg.Lower].Translation, world[leg.End].Translation)
                        - soft ground

                    let ease = 0.5f * soft ground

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
                                Vector3.TransformNormal(leg.BallSocket * stature, world[leg.End]),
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

                                struct (pivotOnGrass - pivotOf () + Vector3.TransformNormal(leg.Socket, world[leg.End]),
                                        normal,
                                        forward,
                                        turn)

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

                let first = goal leg target ground stand

                ConstraintSolve.limb (rig, world, actor, effector, leg, soften leg first ground)
                |> ignore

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

                    settled <- goal leg target ground stand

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
                    leftStand
                    leftFlatten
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
                    rightStand
                    rightFlatten
                    rightNormal
                    rightForward

            let leftResidual = residual leftLeg MotionEffector.LeftFoot leftGoal
            let rightResidual = residual rightLeg MotionEffector.RightFoot rightGoal

            // A throw-in overrides the captured arms rather than replacing the clip: the chest and hands start from
            // the pose the capture stands in, so the throw leaves and rejoins the clip without a jump.
            BodyFall.applyTopple animation rig plan.Body now facing world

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
                    BodyFall.solveArmBlended rig world actor MotionEffector.LeftHand rig.LeftArm leftGoal weight
                    BodyFall.solveArmBlended rig world actor MotionEffector.RightHand rig.RightArm rightGoal weight
                    true
                | ValueNone -> false
            then
                ()
            elif BodyFall.handWeight animation now plan.Body > 0.0f then
                let struct (leftTarget, rightTarget) =
                    BodyFall.armTargets
                        animation
                        now
                        plan.Body
                        facing
                        rig
                        world
                        (PoseEvaluation.handPoint world rig.LeftArm)
                        (PoseEvaluation.handPoint world rig.RightArm)

                let armWeight = BodyFall.handWeight animation now plan.Body
                BodyFall.solveArmBlended rig world actor MotionEffector.LeftHand rig.LeftArm leftTarget armWeight
                BodyFall.solveArmBlended rig world actor MotionEffector.RightHand rig.RightArm rightTarget armWeight
            else
                match BodyFall.braceArm animation now plan.Body facing rig world with
                | ValueSome(struct (arm, effector, goal, weight)) ->
                    BodyFall.solveArmBlended rig world actor effector arm goal weight
                | ValueNone -> ()

            match defaultArg gesture OfficialGesture.NoGesture with
            | OfficialGesture.HoldBall(ball, radius) -> PoseEvaluation.holdBall rig world actor ball radius
            | OfficialGesture.PointArm direction -> PoseEvaluation.pointArm rig world actor direction
            | OfficialGesture.NoGesture -> ()

            BodyFall.clampPitch animation rig plan.Body now world

            ConstraintSolve.correctives rig world
            BodyFall.applyStagger animation rig plan.Body now facing world
            BodyFall.applyLean animation rig plan.Body now facing world

            match BodyFall.slideHand animation now plan.Body facing rig world with
            | ValueSome(struct (arm, effector, goal, weight)) ->
                BodyFall.solveArmBlended rig world actor effector arm goal weight
            | ValueNone -> ()

            for joint = 0 to rig.JointNodes.Length - 1 do
                palette[offset + joint] <-
                    rig.InverseBind[joint]
                    * Matrix4x4.CreateScale(stature)
                    * world[rig.JointNodes[joint]]

            ValueSome
                { Clip = features.ClipOf[int mainFrame]
                  Frame = mainFrame
                  PlaybackRate = main.Rate
                  LeftLock = leftLock
                  RightLock = rightLock
                  LeftGround = leftGround
                  RightGround = rightGround
                  Switched = main.Switched
                  LeftResidual = leftResidual
                  RightResidual = rightResidual }
