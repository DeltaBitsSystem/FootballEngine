namespace FootballEngine.Client.Animation

open System
open System.Numerics
open Fenix.Engine.Core

type FootworkConfig =
    {
        /// Seconds a foot takes to load once it lands, and to unload once it leaves.
        LoadSeconds: float32
        UnloadSeconds: float32
        /// Half life of the gap between where a foot left the grass and where its swing wants it.
        SwingHalfLife: float32
        /// Distance (m at standard stature) and turn (rad) a standing player drifts off a foot before he steps.
        StepDistance: float32
        StepTurn: float32
        /// Distance past which even a foot in mid-stride has to be put down again.
        StanceDistance: float32
        /// Duration of such a corrective step and the height it clears.
        StepSeconds: float32
        StepHeight: float32
        /// Shortest time both feet stand between two corrective steps.
        StepRestSeconds: float32
        /// Height (m at standard stature) a swinging foot keeps over the grass.
        SwingClearance: float32
        /// Time constant a sole that landed a little high settles onto the grass with.
        SettleSeconds: float32
        /// Height (m at standard stature) under which a foot coming down begins to carry weight.
        LoadHeight: float32
        /// Reach (m at standard stature) the rolling heel adds to a straight leg.
        HeelReach: float32
    }

module FootworkConfig =
    let defaultConfig =
        {
          // A runner's foot is loaded within 30 ms of touching down, and lets go a little slower.
          LoadSeconds = 0.05f
          UnloadSeconds = 0.075f
          // Gone by the first third of a walking swing, while the foot is still behind the body.
          SwingHalfLife = 0.05f
          // Half a boot: closer than that a man shifts his weight instead of his feet.
          StepDistance = 0.11f
          StepTurn = 0.5f
          StanceDistance = 0.32f
          // A small adjustment step; a walking swing takes 0.4 s.
          StepSeconds = 0.28f
          StepHeight = 0.045f
          StepRestSeconds = 0.05f
          // A walker's toe clears the ground by 1 to 2 cm at its lowest.
          SwingClearance = 0.015f
          SettleSeconds = 0.015f
          // Studs and grass meet about this far above the sole's rest.
          LoadHeight = 0.015f
          HeelReach = 0.06f }

    let validate (config: FootworkConfig) =
        let values =
            [| config.LoadSeconds
               config.UnloadSeconds
               config.SwingHalfLife
               config.StepDistance
               config.StepTurn
               config.StanceDistance
               config.StepSeconds
               config.StepHeight
               config.StepRestSeconds
               config.SwingClearance
               config.SettleSeconds
               config.LoadHeight
               config.HeelReach |]

        if
            values |> Array.forall (fun value -> Single.IsFinite value && value > 0.0f)
            && config.StanceDistance > config.StepDistance
        then
            Ok config
        else
            Error "footwork times and distances must be positive, with the stance distance past the step's"

/// Where the capture wants one foot at an instant, in the world.
[<Struct>]
type FootGoal =
    {
        Position: Vector3
        Yaw: float32
        Hip: Vector3
        /// Longest hip to sole distance the leg reaches with the foot flat.
        Reach: float32
        /// The capture has this foot on the grass.
        Down: bool
    }

/// One foot in the world at a tick. A planted foot does not move at all: position and heading are the ones it landed
/// with. In the air it follows the capture plus what is left of the gap it took off with, so it leaves and lands
/// without a jump whatever the capture does in between.
[<Struct>]
type FootState =
    {
        Position: Vector3
        Velocity: Vector3
        Yaw: float32
        Planted: bool
        /// Weight carried, 0 in the air to 1, over the loading ramp and over a slower one the pelvis follows.
        Weight: float32
        SlowWeight: float32
        Gap: Vector3
        GapVelocity: Vector3
        YawGap: float32
        YawGapVelocity: float32
        /// Seconds since it last landed or left.
        Since: float32
        /// Seconds left of a corrective step, during which the capture's own contact does not land it.
        Step: float32
    }

/// The sole as the ground sees it. A foot turns about the part of the boot that is down, the ball when the heel is up and
/// the heel when the toes are, so its place on the grass is where the midfoot would lie if it were set flat about that
/// pivot: the one point that holds still from heel strike to toe-off.
module FootContact =
    // Pitch (sine) over which the pivot passes from heel to ball; flat, both are down and it makes no difference.
    let private pivotBand = 0.1f

    let private under (leg: RigLimb) =
        leg.Socket - leg.SocketForward * Vector3.Dot(leg.Socket, leg.SocketForward)

    /// The sole under the ball of the foot. The joint itself sits a couple of centimetres up inside the boot.
    let ball (leg: RigLimb) =
        leg.BallSocket
        - leg.SocketNormal * Vector3.Dot(leg.BallSocket - leg.Socket, leg.SocketNormal)

    let private pivot (leg: RigLimb) (ankle: Matrix4x4) =
        let forward = Vector3.TransformNormal(leg.SocketForward, ankle)
        let share = Math.Clamp((pivotBand - forward.Y) / (2.0f * pivotBand), 0.0f, 1.0f)
        Vector3.Lerp(under leg, ball leg, share)

    /// Heading of a foot, from its lateral axis: that stays level through the steepest toe-off, when the foot's own
    /// forward points at the grass.
    let yaw (leg: RigLimb) (ankle: Matrix4x4) =
        let normal = Vector3.TransformNormal(leg.SocketNormal, ankle)
        let forward = Vector3.TransformNormal(leg.SocketForward, ankle)
        let heading = Vector3.Cross(Vector3.UnitY, Vector3.Cross(forward, normal))
        MathF.Atan2(heading.X, heading.Z)

    let private flat (leg: RigLimb) (offset: Vector3) (yaw: float32) =
        let heading = Vector3(MathF.Sin yaw, 0.0f, MathF.Cos yaw)
        let side = Vector3.Cross(leg.SocketForward, leg.SocketNormal)

        heading * Vector3.Dot(offset, leg.SocketForward)
        + Vector3.UnitY * Vector3.Dot(offset, leg.SocketNormal)
        + Vector3.Cross(heading, Vector3.UnitY) * Vector3.Dot(offset, side)

    let place (leg: RigLimb) (ankle: Matrix4x4) (stature: float32) =
        let pivot = pivot leg ankle

        ankle.Translation
        + (Vector3.TransformNormal(pivot, ankle)
           - flat leg (pivot - leg.Socket) (yaw leg ankle))
          * stature

    /// Where the ankle has to be for a foot turned as `ankle` is to stand at `place`.
    let ankleAt (leg: RigLimb) (ankle: Matrix4x4) (stature: float32) (place: Vector3) =
        let pivot = pivot leg ankle

        place
        - (Vector3.TransformNormal(pivot, ankle)
           - flat leg (pivot - leg.Socket) (yaw leg ankle))
          * stature

    /// The midfoot socket of a foot turned as `ankle` is, from the place it stands on.
    let socketAt (leg: RigLimb) (ankle: Matrix4x4) (stature: float32) =
        ankleAt leg ankle stature Vector3.Zero
        + Vector3.TransformNormal(leg.Socket * stature, ankle)

module Footwork =
    let private horizontal (v: Vector3) = Vector3(v.X, 0.0f, v.Z)

    let private wrap (angle: float32) =
        MathF.IEEERemainder(angle, 2.0f * MathF.PI)

    let place (goal: FootGoal) =
        { Position = goal.Position
          Velocity = Vector3.Zero
          Yaw = goal.Yaw
          Planted = goal.Down
          Weight = if goal.Down then 1.0f else 0.0f
          SlowWeight = if goal.Down then 1.0f else 0.0f
          Gap = Vector3.Zero
          GapVelocity = Vector3.Zero
          YawGap = 0.0f
          YawGapVelocity = 0.0f
          Since = 1.0f
          Step = 0.0f }

    let private ramp (current: float32) (target: float32) (seconds: float32) (dt: float32) =
        let step = dt / seconds
        Math.Clamp(target, current - step, current + step)

    /// One tick. `goal` is this tick's, `before` the previous one's: their difference is the swing's own speed, which a
    /// foot leaving the grass has to pick up from rest. `standing` is 1 for a man on the spot and 0 for one under way.
    let advance
        (config: FootworkConfig)
        (dt: float32)
        (stature: float32)
        (standing: float32)
        otherSupports
        (before: FootGoal)
        (goal: FootGoal)
        (state: FootState)
        =
        let weightTo target (state: FootState) =
            // A cut can call a foot down while it is still centimetres up: it carries nothing until it is on the grass.
            let height = state.Position.Y / stature

            let target =
                target
                * Math.Clamp((config.LoadHeight - height) / (0.85f * config.LoadHeight), 0.0f, 1.0f)

            { state with
                Weight =
                    ramp
                        state.Weight
                        target
                        (if target > 0.0f then
                             config.LoadSeconds
                         else
                             config.UnloadSeconds)
                        dt
                SlowWeight = ramp state.SlowWeight target 0.15f dt
                Since = state.Since + dt }

        let swing state =
            let damping = SpringDamper.halfLifeToDamping config.SwingHalfLife

            let struct (gap, gapVelocity) =
                SpringDamper.decayVec3 state.Gap state.GapVelocity damping dt

            let struct (yawGap, yawGapVelocity) =
                SpringDamper.decayVec3
                    (Vector3(state.YawGap, 0.0f, 0.0f))
                    (Vector3(state.YawGapVelocity, 0.0f, 0.0f))
                    damping
                    dt

            let left = max 0.0f (state.Step - dt)

            let lift =
                if state.Step > 0.0f then
                    config.StepHeight * stature * MathF.Sin(MathF.PI * left / config.StepSeconds)
                else
                    0.0f

            // A captured toe skims the grass under a body moving at the capture's speed, not Core's: carried over the
            // pitch at walking pace or faster it is held clear of it.
            let carried = (horizontal (goal.Position - before.Position)).Length() / dt
            let pace = Math.Clamp((carried - 0.4f) / 0.8f, 0.0f, 1.0f)

            let clear =
                config.SwingClearance
                * stature
                * pace
                * Math.Clamp(state.Since / 0.05f, 0.0f, 1.0f)

            let position =
                let free = goal.Position + gap
                Vector3(free.X, max clear free.Y + lift, free.Z)

            let yaw = goal.Yaw + yawGap.X

            if goal.Down && left <= 0.0f then
                { state with
                    Position = position
                    Velocity = Vector3.Zero
                    Yaw = yaw
                    Planted = true
                    Gap = Vector3.Zero
                    GapVelocity = Vector3.Zero
                    YawGap = 0.0f
                    YawGapVelocity = 0.0f
                    Since = 0.0f
                    Step = 0.0f }
                |> weightTo 1.0f
            else
                { state with
                    Position = position
                    Velocity = (position - state.Position) / dt
                    Yaw = yaw
                    Gap = gap
                    GapVelocity = gapVelocity
                    YawGap = yawGap.X
                    YawGapVelocity = yawGapVelocity.X
                    Step = left }
                |> weightTo 0.0f

        let leave step =
            // The gap is measured from the previous tick's goal, so this tick already moves off the grass.
            swing
                { state with
                    Planted = false
                    Gap = state.Position - before.Position
                    GapVelocity = -(goal.Position - before.Position) / dt
                    YawGap = wrap (state.Yaw - before.Yaw)
                    YawGapVelocity = -(wrap (goal.Yaw - before.Yaw)) / dt
                    Since = 0.0f
                    Step = step }

        if not state.Planted then
            swing state
        else
            let drift = (horizontal (goal.Position - state.Position)).Length() / stature
            let turned = abs (wrap (goal.Yaw - state.Yaw))
            let distance = Vector3.Distance(goal.Hip, state.Position)

            if not goal.Down then
                leave 0.0f
            elif
                distance > goal.Reach + config.HeelReach * stature
                || drift > config.StanceDistance
            then
                leave config.StepSeconds
            elif
                standing > 0.0f
                && otherSupports
                && state.Since > config.StepRestSeconds
                && (drift > config.StepDistance / standing || turned > config.StepTurn / standing)
            then
                leave config.StepSeconds
            else
                // The capture may still carry its sole a little above the grass at contact; the weight settles it.
                { state with
                    Position =
                        Vector3(
                            state.Position.X,
                            state.Position.Y * MathF.Exp(-dt / config.SettleSeconds),
                            state.Position.Z
                        )
                    Velocity = Vector3.Zero }
                |> weightTo 1.0f

    /// Position between two ticks. Each tick's velocity belongs to both spans it joins, so a swing has no corners, and a
    /// planted foot, at rest at both ends, does not move.
    let between (dt: float32) (a: FootState) (b: FootState) (u: float32) =
        if a.Planted && b.Planted then
            Vector3.Lerp(a.Position, b.Position, u)
        else
            let u2 = u * u
            let u3 = u2 * u

            a.Position * (2.0f * u3 - 3.0f * u2 + 1.0f)
            + a.Velocity * (dt * (u3 - 2.0f * u2 + u))
            + b.Position * (3.0f * u2 - 2.0f * u3)
            + b.Velocity * (dt * (u3 - u2))

    let yawBetween (a: FootState) (b: FootState) u = a.Yaw + wrap (b.Yaw - a.Yaw) * u

/// What carries a foot from where the capture swings it to the ball. Offset is a world vector with, in W, how much of
/// the foot the ball owns (0 to 1); Lunge is how far the hips go after a ball the leg alone cannot reach.
[<Struct>]
type FootReach =
    { Offset: Vector4
      OffsetVelocity: Vector4
      Lunge: Vector4
      LungeVelocity: Vector4 }

    static member None =
        { Offset = Vector4.Zero
          OffsetVelocity = Vector4.Zero
          Lunge = Vector4.Zero
          LungeVelocity = Vector4.Zero }

module FootReach =
    // One tick along the cubic that arrives at the target, at rest, when the time is up. Aimed again every tick it stays
    // smooth whatever moves the target, and it is exact at the end.
    let private toward dt seconds (target: Vector4) (position: Vector4) (velocity: Vector4) =
        if seconds <= dt * 1.01f then
            struct (target, Vector4.Zero)
        else
            let u = dt / seconds
            let u2 = u * u
            let u3 = u2 * u
            let gap = target - position

            struct (position
                    + gap * (3.0f * u2 - 2.0f * u3)
                    + velocity * (seconds * (u3 - 2.0f * u2 + u)),
                    gap * ((6.0f * u - 6.0f * u2) / seconds)
                    + velocity * (3.0f * u2 - 4.0f * u + 1.0f))

    let advance dt seconds offset lunge (state: FootReach) =
        let struct (o, ov) = toward dt seconds offset state.Offset state.OffsetVelocity
        let struct (l, lv) = toward dt seconds lunge state.Lunge state.LungeVelocity

        { Offset = o
          OffsetVelocity = ov
          Lunge = l
          LungeVelocity = lv }

    let private hermite (dt: float32) (a: Vector4) (va: Vector4) (b: Vector4) (vb: Vector4) (u: float32) =
        let u2 = u * u
        let u3 = u2 * u

        a * (2.0f * u3 - 3.0f * u2 + 1.0f)
        + va * (dt * (u3 - 2.0f * u2 + u))
        + b * (3.0f * u2 - 2.0f * u3)
        + vb * (dt * (u3 - u2))

    let offsetBetween dt (a: FootReach) (b: FootReach) u =
        hermite dt a.Offset a.OffsetVelocity b.Offset b.OffsetVelocity u

    let shareBetween dt (a: FootReach) (b: FootReach) u =
        Math.Clamp((hermite dt a.Offset a.OffsetVelocity b.Offset b.OffsetVelocity u).W, 0.0f, 1.0f)

    let lungeBetween dt (a: FootReach) (b: FootReach) u =
        let lunge = hermite dt a.Lunge a.LungeVelocity b.Lunge b.LungeVelocity u
        Vector3(lunge.X, 0.0f, lunge.Z)

    /// Where the sole has to be for the boot, pointing along `yaw`, to meet the ball at `point`. The boot meets it with
    /// whatever part of its outline faces the ball: the toe end straight on, the side of the foot across.
    let sole
        (length: float32)
        (width: float32)
        (height: float32)
        stature
        (yaw: float32)
        (point: Vector3)
        (centre: Vector3)
        =
        let push = Vector3(centre.X - point.X, 0.0f, centre.Z - point.Z)

        let direction =
            if push.LengthSquared() > 1e-8f then
                Vector3.Normalize push
            else
                Vector3(MathF.Sin yaw, 0.0f, MathF.Cos yaw)

        let along = direction.X * MathF.Sin yaw + direction.Z * MathF.Cos yaw
        let across = direction.X * MathF.Cos yaw - direction.Z * MathF.Sin yaw

        let extent =
            stature
            * MathF.Sqrt((along * length) * (along * length) + (across * width) * (across * width))

        let flat = point - direction * extent
        Vector3(flat.X, max 0.0f (point.Y - height * stature), flat.Z)
