"""Author original jogging, running and sprinting cycles on the player rig in Blender, in batch.

    blender -b --factory-startup --python author_run.py -- <player.glb> <out-dir> [--render <dir>]

The capture corpus has no running faster than 6.4 m/s, while Core sprints at 8.5 m/s; the matcher can only stretch a
clip by 25 %. Captured jogs had their own stride, not Core's. These cycles are authored from published running and
sprint biomechanics, not from anyone's capture:

- the legs are solved by Blender's IK on the shins, aimed at foot empties with knee poles. A stance foot's ball stays
  fixed on the pitch while the heel rolls; a swing foot follows hip and knee angle curves through heel recovery and
  knee drive, then its ball is steered down onto the touchdown point with no speed left over the ground;
- the feet and toes take their world orientation from empties through Copy Rotation, so toes stay flat on the pitch
  while the heel rises;
- the pelvis rotates and drops, the chest counter-rotates and the arms swing against the legs with a bent elbow;
- the cadence is Core's (`Gait.cyclesPerSecond`), so a matched cycle puts its feet down when Core's stride clock does.

The result is baked with visual keying, and per frame every driven joint's world rotation since rest is written in glTF
axes with the pelvis position, for build_motion_db.py. The script opens no user file: it runs on a fresh factory scene.
"""

import json
import math
import pathlib
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector

RATE = 60
# Core's GaitConfig defaults and the standard morphology (thigh plus shin).
STEP_BASE, STEP_PER_SPEED, STEP_MAX, REFERENCE_LEG, CORE_LEG = 2.0, 0.22, 4.6, 0.9, 0.875
# A jog, then a run from the bottom of Core's sprint range up to its top speed.
SPEEDS = (3.0, 4.0, 5.5, 6.5, 7.5, 8.5)
# Parameters are keyed at a jog, a run and a sprint, and interpolated between.
JOG, RUN, SPRINT = 3.0, 5.5, 8.5
# Cycles per clip: long enough for the matcher to find any phase with future trajectory, short enough to stay small.
CYCLES = 6

DRIVEN = (
    "pelvis", "spine", "chest", "neck", "head",
    "clavicle.L", "upper_arm.L", "forearm.L", "hand.L",
    "clavicle.R", "upper_arm.R", "forearm.R", "hand.R",
    "thigh.L", "shin.L", "foot.L", "toe.L",
    "thigh.R", "shin.R", "foot.R", "toe.R",
)
SIDES = {"L": 1.0, "R": -1.0}
# Fractions of the stance: the foot is flat from FLAT_FROM, and the heel leaves the pitch at HEEL_RISE. The stance
# label ends at the heel rise, because from there the foot turns about the ball and no longer holds the midfoot.
FLAT_FROM = 0.25
# Two passes of a 5-tap binomial keep ~75 % of the 2 Hz stride and remove the toe-off kink.
SWING_SMOOTHING_PASSES = 2
# Fractions of the swing over which the smoothing fades out before touchdown. The landing already meets the stance
# with matching velocity; smoothing it mixed the fast mid-swing into the last frames, and the foot reached the pitch
# still moving 2 to 4 m/s over the ground and stopped dead.
LANDING_UNSMOOTHED_FROM, LANDING_UNSMOOTHED = 0.6, 0.85
# Fraction of the swing from which the ball is steered onto its touchdown point, and its downward speed at contact
# (m/s). From the angle curves alone a jog's ball reached the pitch four frames early and skated on it at 3 to 4 m/s.
LAND_FROM = 0.75
LANDING_DESCENT = 0.3
HEEL_RISE = 0.6
# Fraction of the swing over which the toes ease between flat on the pitch and following the foot.
TOE_FADE = 0.2


def lerp(a, b, t):
    return a + (b - a) * t


def cycles_per_second(speed):
    return 0.5 * min(STEP_MAX, STEP_BASE + STEP_PER_SPEED * speed) * math.sqrt(REFERENCE_LEG / CORE_LEG)


def rot_x(angle):
    return Matrix.Rotation(angle, 3, "X")


def rot_y(angle):
    return Matrix.Rotation(angle, 3, "Y")


def rot_z(angle):
    return Matrix.Rotation(angle, 3, "Z")


def hermite(knots, values, slopes, u):
    for i in range(len(knots) - 1):
        if knots[i] <= u <= knots[i + 1]:
            h = knots[i + 1] - knots[i]
            t = (u - knots[i]) / h
            t2, t3 = t * t, t * t * t
            return (
                (2 * t3 - 3 * t2 + 1) * values[i]
                + (t3 - 2 * t2 + t) * h * slopes[i]
                + (-2 * t3 + 3 * t2) * values[i + 1]
                + (t3 - t2) * h * slopes[i + 1]
            )
    return values[-1] if u > knots[-1] else values[0]


def spline(knots, values, first_slope, last_slope):
    """Cubic Hermite through the keys; inner slopes are Catmull-Rom on the non-uniform knots."""
    slopes = [first_slope]
    for i in range(1, len(knots) - 1):
        slopes.append((values[i + 1] - values[i - 1]) / (knots[i + 1] - knots[i - 1]))
    slopes.append(last_slope)
    return lambda u: hermite(knots, values, slopes, u)


class Body:
    def __init__(self, armature):
        bones = armature.data.bones
        self.rest = {b.name: b.matrix_local.to_3x3() for b in bones}
        self.head = {b.name: b.head_local.copy() for b in bones}
        self.parent = {b.name: b.parent.name if b.parent else None for b in bones}
        self.thigh = (self.head["shin.L"] - self.head["thigh.L"]).length
        self.shin = (self.head["foot.L"] - self.head["shin.L"]).length
        # Ball of the foot relative to the ankle at the rig's standing rest.
        self.ankle_from_ball = {s: self.head[f"foot.{s}"] - self.head[f"toe.{s}"] for s in SIDES}
        self.ball_height = self.head["toe.L"].z


class Gait:
    """One running cycle at `speed`. Phase 0 is left touchdown; the right foot runs half a cycle behind."""

    def __init__(self, body, speed):
        self.body = body
        by = lambda jog, run, sprint: (
            lerp(jog, run, (speed - JOG) / (RUN - JOG)) if speed < RUN else lerp(run, sprint, (speed - RUN) / (SPRINT - RUN))
        )
        self.by = by
        # Each step lasts a whole number of frames, so every touchdown lands on a frame: the matcher reads a clip's
        # cadence from its touchdown frames, and 15.3-frame steps measured as 15 and 16 swung the playback rate by
        # 3 % each step. The stride keeps Core's length, so played at Core's cadence the clip covers `speed`.
        core_cycles = cycles_per_second(speed)
        step_frames = round(RATE / (2.0 * core_cycles))
        self.period = 2.0 * step_frames / RATE
        self.speed = speed / core_cycles / self.period
        # Distance the body travels over a planted ball, within this rig's reach at the lowered hip; contact gets
        # shorter as speed rises: 0.2 s at a 3 m/s jog, 0.13 s at 5.5 m/s, 0.10 s at 8.5, as published.
        self.stance_length = by(0.62, 0.72, 0.84)
        self.contact = self.stance_length / self.speed / self.period
        # Ball of the foot lands this far ahead of the hip: a sprinter lands close under the body, never reaching;
        # a jogger reaches a little further with a softer, flatter foot.
        self.touchdown_ahead = by(0.27, 0.34, 0.37)
        # Low enough that the planted leg stays under 91 % of its reach. The viewer's soft leg solve eases the last 4 %
        # of stature (about 8 % of the leg) before full reach: a foot planted inside that band slid 1.6 cm as the lock
        # took over at a jog, and further out the knee bent differently as the lock let go and snapped at push-off.
        self.hip_height = by(0.875, 0.87, 0.86)
        # Body drop at midstance, half peak to peak: 6 to 7 cm in total, the most at a jog's longer stance.
        self.bounce = by(0.034, 0.032, 0.028)
        self.trunk_lean = math.radians(by(3.0, 5.0, 9.0))
        self.pelvis_tilt = math.radians(by(5.0, 6.0, 9.0))
        self.pelvis_yaw = math.radians(by(6.0, 7.0, 9.0))
        self.pelvis_drop = math.radians(by(4.0, 4.0, 5.0))
        self.chest_counter = 1.5
        self.sway = by(0.02, 0.015, 0.012)
        # A jogger's arms swing short and low with the elbows held near a right angle.
        self.arm_forward = math.radians(by(35.0, 50.0, 70.0))
        self.arm_back = math.radians(by(28.0, 35.0, 45.0))
        self.elbow_front = math.radians(by(95.0, 88.0, 85.0))
        self.elbow_back = math.radians(by(100.0, 105.0, 115.0))
        self.thigh_peak = math.radians(by(42.0, 58.0, 75.0))
        self.knee_peak = math.radians(by(92.0, 112.0, 130.0))
        self.base_width = by(0.08, 0.075, 0.065)
        self.swing = {}

    # ---- trunk

    def phase(self, t, side="L"):
        p = t / self.period + (0.0 if side == "L" else 0.5)
        # A touchdown time built as a multiple of the period can land a hair below the cycle boundary; that instant is
        # phase 0, not the end of the swing. Without the snap the right leg's 4 m/s swing aimed at the wrong ankle.
        return max(0.0, p - math.floor(p + 1e-9))

    def pelvis_rotation(self, t):
        p = self.phase(t)
        mid = self.contact / 2.0
        yaw = -self.pelvis_yaw * math.cos(2 * math.pi * p)
        drop = -self.pelvis_drop * math.cos(2 * math.pi * (p - mid))
        return rot_z(yaw) @ rot_y(drop) @ rot_x(self.pelvis_tilt)

    def pelvis_position(self, t):
        p = self.phase(t)
        mid = self.contact / 2.0
        height = self.hip_height - self.bounce * math.cos(4 * math.pi * (p - mid))
        # The body shifts over the stance foot.
        lateral = self.sway * math.cos(2 * math.pi * (p - mid))
        hip_offset = self.body.head["pelvis"].z - self.body.head["thigh.L"].z
        return Vector((lateral, -self.speed * t, height + hip_offset))

    def hip(self, t, side):
        body = self.body
        offset = body.head[f"thigh.{side}"] - body.head["pelvis"]
        return self.pelvis_position(t) + self.pelvis_rotation(t) @ offset

    def chest_rotation(self, t, share):
        p = self.phase(t)
        yaw = self.chest_counter * self.pelvis_yaw * math.cos(2 * math.pi * p) * share
        roll = self.pelvis_drop * 0.5 * math.cos(2 * math.pi * (p - self.contact / 2.0)) * share
        return rot_z(yaw) @ rot_y(roll) @ rot_x(self.trunk_lean * share + self.pelvis_tilt * (1.0 - share))

    # ---- legs

    def foot_pitch(self, side, p):
        c = self.contact
        # Slopes are per unit of each curve's own span; scaling them by the spans keeps the pitch speed continuous at
        # toe-off and touchdown, where a kink jerked the ankle and, through the leg solve, the knee.
        landing, push = -30.0, 40.0
        to_swing = (1.0 - c) / c
        if p < c:
            u = p / c
            # Lands on the forefoot and rolls flat, so the midfoot the viewer's foot lock holds is still on the pitch;
            # the heel rises over the ball for the push-off only.
            return math.radians(hermite([0.0, FLAT_FROM, HEEL_RISE, 1.0], [10.0, 0.0, 0.0, 35.0], [landing, 0.0, 0.0, push], u))
        u = (p - c) / (1.0 - c)
        return math.radians(
            hermite([0.0, 0.3, 0.75, 1.0], [35.0, 15.0, -2.0, 10.0], [push * to_swing, -60.0, 0.0, landing * to_swing], u)
        )

    def pitch_at(self, t, side):
        return self.foot_pitch(side, self.phase(t, side))

    def stance_ball(self, t, side):
        p = self.phase(t, side)
        start = t - p * self.period
        hip_at_touchdown = self.hip(start, side)
        return Vector((SIDES[side] * self.base_width, hip_at_touchdown.y - self.touchdown_ahead, self.body.ball_height))

    def stance_ankle(self, t, side):
        p = self.phase(t, side)
        ball = self.stance_ball(t, side)
        return ball + rot_x(self.foot_pitch(side, p)) @ self.body.ankle_from_ball[side]

    def leg_angles(self, hip, ankle):
        """Sagittal hip flexion and knee flexion that put the ankle at `ankle` (forward is -Y)."""
        forward = -(ankle.y - hip.y)
        down = hip.z - ankle.z
        reach = math.hypot(forward, down)
        a, b = self.body.thigh, self.body.shin
        reach = min(reach, a + b - 1e-6)
        knee = math.pi - math.acos(max(-1.0, min(1.0, (a * a + b * b - reach * reach) / (2 * a * b))))
        theta = math.atan2(forward, down) + math.asin(max(-1.0, min(1.0, b * math.sin(knee) / reach)))
        return theta, knee

    def swing_curves(self, side):
        if side in self.swing:
            return self.swing[side]
        c = self.contact
        e = 1e-3
        times = lambda p: p * self.period
        angles = lambda p: self.leg_angles(self.hip(times(p), side), self.stance_ankle(times(p), side))
        side_shift = 0.0 if side == "L" else 0.5
        toe_off = angles(c - 1e-6 + side_shift)
        before = angles(c - e + side_shift)
        touchdown = angles(1.0 + side_shift)
        after = angles(1.0 + e + side_shift)
        span = (1.0 - c) / e
        tp, kp = self.thigh_peak, self.knee_peak
        # Heel recovery folds the knee while the thigh is still behind; the thigh drives to its peak with the shank
        # hanging under the knee, then drops back before the knee opens, so the foot lands under the body.
        knots = [0.0, 0.2, 0.38, 0.58, 0.72, 0.87, 1.0]
        by = self.by
        thigh = [toe_off[0], toe_off[0] + math.radians(8.0), math.radians(by(6.0, 10.0, 20.0)), 0.85 * tp, tp, 0.68 * tp, touchdown[0]]
        knee = [toe_off[1], math.radians(by(55.0, 70.0, 82.0)), kp, kp - math.radians(20.0), math.radians(by(62.0, 85.0, 85.0)),
                math.radians(by(25.0, 35.0, 35.0)), touchdown[1]]
        curves = (
            spline(knots, thigh, (toe_off[0] - before[0]) * span, (after[0] - touchdown[0]) * span),
            spline(knots, knee, (toe_off[1] - before[1]) * span, (after[1] - touchdown[1]) * span),
        )
        self.swing[side] = curves
        return curves

    def swing_smoothing(self, t, side):
        u = (self.phase(t, side) - self.contact) / (1.0 - self.contact)
        x = min(1.0, max(0.0, (u - LANDING_UNSMOOTHED_FROM) / (LANDING_UNSMOOTHED - LANDING_UNSMOOTHED_FROM)))
        return 1.0 - (3 * x * x - 2 * x * x * x)

    def toe_follow(self, t, side):
        u = (self.phase(t, side) - self.contact) / (1.0 - self.contact)
        ease = lambda x: 3 * x * x - 2 * x * x * x
        return ease(min(1.0, max(0.0, u / TOE_FADE))) * ease(min(1.0, max(0.0, (1.0 - u) / TOE_FADE)))

    def planted(self, t, side):
        return self.phase(t, side) < self.contact * HEEL_RISE

    def ankle(self, t, side):
        p = self.phase(t, side)
        if p < self.contact:
            return self.stance_ankle(t, side), True
        u = (p - self.contact) / (1.0 - self.contact)
        if u > LAND_FROM:
            return self.landing_ankle(t, side, u), False
        return self.swing_ankle(t, side, u), False

    def ball_of(self, t, side, ankle):
        return ankle - rot_x(self.foot_pitch(side, self.phase(t, side))) @ self.body.ankle_from_ball[side]

    def landing_ankle(self, t, side, u):
        """The ball comes down onto its touchdown point from the swing's own path and speed, with no speed over the
        ground left at contact and only LANDING_DESCENT downward, as a foot pawed back under the body lands."""
        swing_time = (1.0 - self.contact) * self.period
        start = t - (u - LAND_FROM) * swing_time
        step = 1e-3
        p0 = self.ball_of(start, side, self.swing_ankle(start, side, LAND_FROM))
        v0 = (p0 - self.ball_of(start - step, side, self.swing_ankle(start - step, side, LAND_FROM - step / swing_time))) / step
        touchdown = t + (1.0 - u) * swing_time
        end = self.stance_ball(touchdown, side)
        v1 = Vector((0.0, 0.0, -LANDING_DESCENT))
        span = (1.0 - LAND_FROM) * swing_time
        ball = Vector(
            hermite([0.0, 1.0], [p0[k], end[k]], [v0[k] * span, v1[k] * span], (u - LAND_FROM) / (1.0 - LAND_FROM))
            for k in range(3)
        )
        return self.clear(t, side, ball + rot_x(self.foot_pitch(side, self.phase(t, side))) @ self.body.ankle_from_ball[side])

    def swing_ankle(self, t, side, u):
        thigh, knee = (curve(u) for curve in self.swing_curves(side))
        hip = self.hip(t, side)
        knee_point = Vector((0.0, -self.body.thigh * math.sin(thigh), -self.body.thigh * math.cos(thigh)))
        shin = thigh - knee
        ankle = hip + knee_point + Vector((0.0, -self.body.shin * math.sin(shin), -self.body.shin * math.cos(shin)))
        ankle.x = SIDES[side] * (self.base_width + 0.025 * math.sin(math.pi * u))
        return self.clear(t, side, ankle)

    def clear(self, t, side, ankle):
        """Lift a swing ankle whose ball would sink below its standing height. The angle curves overshoot below the
        touchdown height late in a jog's swing, where the ball went 1.1 cm under the pitch."""
        ball = ankle - rot_x(self.foot_pitch(side, self.phase(t, side))) @ self.body.ankle_from_ball[side]
        sink = self.body.ball_height - ball.z
        return ankle + Vector((0.0, 0.0, sink)) if sink > 0.0 else ankle

    def head_rotation(self, t):
        # The head stays level and faces the run.
        return Matrix.Identity(3)

    def arm_abduction(self, t, side):
        return math.radians(6.0)

    def foot_turn(self, t, side):
        """Outward turn of a foot about the vertical, in radians."""
        return 0.0

    def knee_pole(self, t, side, ankle):
        hip = self.hip(t, side)
        return (hip + ankle) / 2.0 + Vector((SIDES[side] * 0.05, -0.8, 0.0))

    # ---- arms

    def arm_swing(self, t, side):
        # The arm opposite the leg: the right arm leads when the left leg reaches forward late in its swing.
        p = self.phase(t, "L" if side == "R" else "R")
        wave = math.cos(2 * math.pi * (p - 0.9))
        middle = (self.arm_forward - self.arm_back) / 2.0
        amplitude = (self.arm_forward + self.arm_back) / 2.0
        elbow = lerp(self.elbow_back, self.elbow_front, (wave + 1.0) / 2.0)
        return middle + amplitude * wave, elbow


def setup(glb):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(glb))
    armature = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    if armature.matrix_world != Matrix.Identity(4):
        raise SystemExit("the player armature is expected at the origin with no transform")
    return armature


def empty(name):
    obj = bpy.data.objects.new(name, None)
    obj.rotation_mode = "QUATERNION"
    bpy.context.scene.collection.objects.link(obj)
    return obj


def rig_controls(armature, body):
    controls = {}
    for side in SIDES:
        target, pole, foot, toe = (empty(f"{k}.{side}") for k in ("ik", "pole", "foot_aim", "toe_aim"))
        shin = armature.pose.bones[f"shin.{side}"]
        ik = shin.constraints.new("IK")
        ik.target, ik.pole_target, ik.chain_count = target, pole, 2
        for bone, aim in ((f"foot.{side}", foot), (f"toe.{side}", toe)):
            copy = armature.pose.bones[bone].constraints.new("COPY_ROTATION")
            copy.target, copy.target_space, copy.owner_space = aim, "WORLD", "WORLD"
        controls[side] = (target, pole, foot, toe, ik)
    return controls


def basis(body, name, world_since, parent_since):
    rest = body.rest[name]
    return rest.inverted() @ parent_since.inverted() @ world_since @ rest


def smoothed_swing(path, strength):
    """Binomial filter on the airborne ankle path, at each frame's `strength`. The swing curves meet the stance
    solution with matching speed but not acceleration, which jerked the knee at every toe-off; stance frames keep their
    exact planted target."""
    taps = (1.0, 4.0, 6.0, 4.0, 1.0)
    out = list(path)
    for _ in range(SWING_SMOOTHING_PASSES):
        current = list(out)
        for f, (ankle, planted) in enumerate(current):
            if planted:
                continue
            total, weight = Vector(), 0.0
            for k, tap in enumerate(taps):
                g = min(len(current) - 1, max(0, f + k - 2))
                total += current[g][0] * tap
                weight += tap
            out[f] = (ankle.lerp(total / weight, strength[f]), False)
    return out


def key_frame(armature, body, controls, gait, frame, ankles):
    t = frame / RATE
    pose = armature.pose.bones
    identity = Matrix.Identity(3)

    pelvis = gait.pelvis_rotation(t)
    pelvis_bone = pose["pelvis"]
    pelvis_bone.rotation_mode = "QUATERNION"
    pelvis_bone.rotation_quaternion = basis(body, "pelvis", pelvis, identity).to_quaternion()
    pelvis_bone.location = body.rest["pelvis"].inverted() @ (gait.pelvis_position(t) - body.head["pelvis"])
    pelvis_bone.keyframe_insert("rotation_quaternion", frame=frame)
    pelvis_bone.keyframe_insert("location", frame=frame)

    world = {"pelvis": pelvis}
    world["spine"] = gait.chest_rotation(t, 0.4)
    world["chest"] = gait.chest_rotation(t, 1.0)
    # The neck sits halfway between the chest and the head, so a head looking down at the ball bends the whole neck.
    world["head"] = gait.head_rotation(t)
    world["neck"] = world["chest"].to_quaternion().slerp(world["head"].to_quaternion(), 0.5).to_matrix()
    world["clavicle.L"] = world["chest"]
    world["clavicle.R"] = world["chest"]
    for side in SIDES:
        swing, elbow = gait.arm_swing(t, side)
        upper_rest = body.head[f"forearm.{side}"] - body.head[f"upper_arm.{side}"]
        fore_rest = body.head[f"hand.{side}"] - body.head[f"forearm.{side}"]
        hinge = upper_rest.cross(fore_rest).normalized()
        rest_bend = upper_rest.angle(fore_rest)
        # The forward swing carries the hand slightly in toward the midline, as a sprinter's arms do.
        axis = rot_z(SIDES[side] * math.radians(12.0)) @ Vector((1.0, 0.0, 0.0))
        upper = world["chest"] @ Matrix.Rotation(-swing, 3, axis) @ rot_y(-SIDES[side] * gait.arm_abduction(t, side))
        world[f"upper_arm.{side}"] = upper
        world[f"forearm.{side}"] = upper @ Matrix.Rotation(elbow - rest_bend, 3, hinge)
        world[f"hand.{side}"] = world[f"forearm.{side}"]

    for name in ("spine", "chest", "neck", "head", "clavicle.L", "clavicle.R", "upper_arm.L", "forearm.L", "hand.L",
                 "upper_arm.R", "forearm.R", "hand.R"):
        bone = pose[name]
        bone.rotation_mode = "QUATERNION"
        parent = body.parent[name]
        bone.rotation_quaternion = basis(body, name, world[name], world.get(parent, identity)).to_quaternion()
        bone.keyframe_insert("rotation_quaternion", frame=frame)

    stance = {}
    for side, (target, pole, foot, toe, ik) in controls.items():
        ankle, planted = ankles[side][frame]
        stance[side] = planted
        target.location = ankle
        pole.location = gait.knee_pole(t, side, ankle)
        pitch = gait.pitch_at(t, side)
        turn = rot_z(SIDES[side] * gait.foot_turn(t, side))
        foot.rotation_quaternion = (turn @ rot_x(pitch) @ body.rest[f"foot.{side}"]).to_quaternion()
        # A planted ball keeps the toes flat on the pitch; in the air they follow the foot, slightly extended. The
        # follow fades in after toe-off and out before touchdown, where switching at once flicked the toes 22 degrees.
        toe_pitch = 0.0 if planted else 0.6 * pitch * gait.toe_follow(t, side)
        toe.rotation_quaternion = (turn @ rot_x(toe_pitch) @ body.rest[f"toe.{side}"]).to_quaternion()
        for obj in (target, pole):
            obj.keyframe_insert("location", frame=frame)
        for obj in (foot, toe):
            obj.keyframe_insert("rotation_quaternion", frame=frame)
    return stance


def choose_pole_angle(armature, body, controls, gait):
    """The IK pole angle depends on the shin's roll; pick the one that bends the knee where the plan puts it. It is a
    property of the rig, so a gait whose legs leave the sagittal plane, where the plan cannot be read, names it."""
    known = getattr(gait, "pole_angle", None)
    if known is not None:
        for control in controls.values():
            control[4].pole_angle = math.radians(known)
        return known, 0.0
    scene = bpy.context.scene
    frame = int(gait.period * RATE * 0.6)
    t = frame / RATE
    scene.frame_set(frame)
    best = None
    for degrees in range(-180, 180, 15):
        for side, control in controls.items():
            control[4].pole_angle = math.radians(degrees)
        bpy.context.view_layer.update()
        error = 0.0
        for side in SIDES:
            hip = gait.hip(t, side)
            ankle, _ = gait.ankle(t, side)
            theta, knee = gait.leg_angles(hip, ankle)
            planned = hip + Vector((0.0, -body.thigh * math.sin(theta), -body.thigh * math.cos(theta)))
            planned.x = (hip.x + ankle.x) / 2.0
            actual = armature.pose.bones[f"shin.{side}"].head
            error += (Vector((planned.y, planned.z)) - Vector((actual.y, actual.z))).length
        if best is None or error < best[1]:
            best = (degrees, error)
    for control in controls.values():
        control[4].pole_angle = math.radians(best[0])
    return best


def capture(armature, body, frames):
    """World rotation since rest of every driven joint, as a glTF-axes quaternion (x, y, z, w), with the pelvis."""
    scene = bpy.context.scene
    to_gltf = Matrix(((1, 0, 0), (0, 0, 1), (0, -1, 0)))
    out = []
    for frame in frames:
        scene.frame_set(frame)
        pose = armature.pose.bones
        rotations = {}
        for name in DRIVEN:
            since = pose[name].matrix.to_3x3() @ body.rest[name].inverted()
            q = (to_gltf @ since @ to_gltf.transposed()).to_quaternion()
            rotations[name] = [round(v, 6) for v in (q.x, q.y, q.z, q.w)]
        positions = {name: list(to_gltf @ pose[name].head) for name in ("pelvis", "toe.L", "toe.R", "foot.L", "foot.R", "shin.L", "shin.R", "thigh.L", "thigh.R")}
        out.append({"rotations": rotations, "positions": positions})
    return out


def render_strip(armature, frames, path):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.render.resolution_x, scene.render.resolution_y = 360, 540
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "MATERIAL"
    camera_data = bpy.data.cameras.new("side")
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = 2.3
    camera = bpy.data.objects.new("side", camera_data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    bpy.ops.mesh.primitive_plane_add(size=200.0, location=(0.0, 0.0, 0.0))
    tiles = []
    for frame in frames:
        scene.frame_set(frame)
        pelvis = armature.pose.bones["pelvis"].head
        camera.location = Vector((4.0, pelvis.y, 0.95))
        camera.rotation_euler = (math.pi / 2, 0.0, math.pi / 2)
        scene.render.filepath = str(path.with_suffix(f".{frame:04d}.png"))
        bpy.ops.render.render(write_still=True)
        tiles.append(scene.render.filepath)
    return tiles


def author_clip(glb, make_gait, cycles):
    """Key, solve and bake `cycles` cycles of the gait `make_gait(body)` builds on a fresh scene. Returns the armature,
    the gait, the last frame, the baked frames, the planted flags and the quality figures every clip reports."""
    armature = setup(glb)
    body = Body(armature)
    controls = rig_controls(armature, body)
    gait = make_gait(body)
    scene = bpy.context.scene
    scene.render.fps = RATE
    last = int(round(cycles * gait.period * RATE))
    scene.frame_start, scene.frame_end = 0, last
    ankles = {
        side: [
            (ankle if planted else gait.clear(f / RATE, side, ankle), planted)
            for f, (ankle, planted) in enumerate(
                smoothed_swing(
                    [gait.ankle(f / RATE, side) for f in range(last + 1)],
                    [gait.swing_smoothing(f / RATE, side) for f in range(last + 1)],
                )
            )
        ]
        for side in SIDES
    }
    stance = [key_frame(armature, body, controls, gait, f, ankles) for f in range(last + 1)]
    pole = choose_pole_angle(armature, body, controls, gait)

    planned = capture(armature, body, range(last + 1))
    bpy.context.view_layer.objects.active = armature
    armature.select_set(True)
    bpy.ops.object.mode_set(mode="POSE")
    bpy.ops.pose.select_all(action="SELECT")
    bpy.ops.nla.bake(frame_start=0, frame_end=last, only_selected=False, visual_keying=True,
                     clear_constraints=True, use_current_action=True, bake_types={"POSE"})
    bpy.ops.object.mode_set(mode="OBJECT")
    baked = capture(armature, body, range(last + 1))

    bake_error = max(
        abs(a - b)
        for p, q in zip(planned, baked)
        for name in DRIVEN
        for a, b in zip(p["rotations"][name], q["rotations"][name])
    )
    reach = max(
        (Vector(f["positions"][f"foot.{s}"]) - Vector(f["positions"][f"thigh.{s}"])).length / (body.thigh + body.shin)
        for i, f in enumerate(baked) for s in SIDES if gait.planted(i / RATE, s)
    )
    ball_slip = 0.0
    for side in SIDES:
        for f in range(1, last + 1):
            if stance[f][side] and stance[f - 1][side]:
                a, b = Vector(baked[f]["positions"][f"toe.{side}"]), Vector(baked[f - 1]["positions"][f"toe.{side}"])
                ball_slip = max(ball_slip, (a - b).length)
    lowest = min(min(f["positions"]["toe.L"][1], f["positions"]["toe.R"][1]) for f in baked)
    quality = {
        "frames": last + 1,
        "poleAngleDegrees": pole[0],
        "poleError": round(pole[1], 4),
        "maxBakeError": round(bake_error, 6),
        "maxPlantedLegExtension": round(reach, 4),
        "maxBallSlipPerFrame": round(ball_slip, 4),
        "lowestBall": round(lowest, 4),
    }
    return armature, gait, last, baked, quality


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    glb, out_dir = pathlib.Path(argv[0]), pathlib.Path(argv[1])
    render_dir = pathlib.Path(argv[argv.index("--render") + 1]) if "--render" in argv else None
    out_dir.mkdir(parents=True, exist_ok=True)
    summary = []
    for speed in SPEEDS:
        armature, gait, last, baked, quality = author_clip(glb, lambda body: Gait(body, speed), CYCLES)
        name = f"{'jog' if speed < RUN else 'run'}_{int(round(speed * 10)):02d}"
        stats = {
            "name": name,
            "speed": speed,
            "authoredSpeed": round(gait.speed, 4),
            "period": round(gait.period, 4),
            "contactSeconds": round(gait.contact * gait.period, 4),
            **quality,
        }
        summary.append(stats)
        print("AUTHORED", json.dumps(stats))
        (out_dir / f"{name}.json").write_text(json.dumps({
            "name": name,
            "speed": speed,
            "rateHz": RATE,
            "source": f"FootballEngine authored: {'jog' if speed < RUN else 'run'} at {speed} m/s, Blender IK cycle (author_run.py)",
            "frames": [
                {"rotations": f["rotations"], "pelvis": [round(v, 6) for v in f["positions"]["pelvis"]],
                 "contacts": [gait.planted(i / RATE, side) for side in SIDES]}
                for i, f in enumerate(baked)
            ],
        }))
        if render_dir is not None and speed in (JOG, SPEEDS[-1]):
            render_dir.mkdir(parents=True, exist_ok=True)
            step = gait.period * RATE / 8.0
            start = int(round(2 * gait.period * RATE))
            render_strip(armature, [start + int(round(i * step)) for i in range(8)], render_dir / name)
            bpy.ops.wm.save_as_mainfile(filepath=str(render_dir / f"{name}.blend"))
    (out_dir / "authored-summary.json").write_text(json.dumps(summary, indent=1) + "\n")


if __name__ == "__main__":
    main()
