"""Author original shots and passes with the right foot on the player rig in Blender, in batch.

    blender -b --factory-startup --python author_kick.py -- <player.glb> <out-dir> [--only <name>] [--render <dir>]

The capture corpus holds six kicks of a ball, all from a slow, crouched approach. Each clip here is planned around the
instant the boot meets the ball, from published kicking biomechanics:

- the standing foot lands beside the ball about a tenth of a second before it and carries a slightly bent knee;
- the hip of the kicking leg goes back with the knee folded behind it, the thigh comes through first and the shank
  whips after it, and the leg goes on up and across once the ball has gone;
- the hips open away from the ball and turn through it while the chest turns the other way;
- the body leans to the standing side, and the arm of that side goes out and back, then comes across;
- a pass is the same movement made small: the foot turned out, a short backswing, the chest over the ball.

The ball leaves along the clip's own heading (-Y here, +Z in the database), and the clips of one kind differ in how fast
and from which side the player arrives at it, so the viewer can choose by the way he is running. The frame of the touch
is marked and the matcher mirrors the clips for the left foot. The script opens no user file.
"""

import gzip
import json
import math
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

import bpy  # noqa: E402
from mathutils import Vector  # noqa: E402

import author_run as run  # noqa: E402

# Seconds of approach before the touch and of recovery after it.
BEFORE, AFTER = 1.0, 0.9
# The ball's centre and where the body stands to it at the touch, on the pitch in metres: right is -X, forward -Y.
PLANT_FROM_BALL = {"drive": Vector((0.30, 0.02, 0.0)), "pass": Vector((0.26, 0.06, 0.0))}
PELVIS_FROM_BALL = {"drive": Vector((0.27, 0.17, 0.0)), "pass": Vector((0.19, 0.20, 0.0))}
# The ankle at the touch, behind the ball's centre by what the boot needs, and its height.
ANKLE_FROM_BALL = {"drive": Vector((0.02, 0.17, 0.155)), "pass": Vector((0.03, 0.12, 0.125))}
# A run cannot stop over the standing foot, but it slows: the share of its pace kept through the strike.
PACE_KEPT = 0.7
# The longest a standing foot carries the body past itself.
STANCE_LENGTH = 0.70
# This rig's legs bend in their own plane with the shin's IK pole here (author_run measures the same).
POLE_ANGLE = -105

# Keys at seconds from the touch. Angles in degrees: thigh forward positive, knee folded positive.
CURVES = {
    "drive": {
        "thigh": [(-0.36, -8), (-0.25, -20), (-0.15, -30), (-0.07, -4), (0.0, None), (0.05, 46), (0.13, 74), (0.21, 78), (0.33, 48), (0.48, 22)],
        "knee": [(-0.36, 30), (-0.25, 74), (-0.15, 98), (-0.07, 96), (0.0, None), (0.05, 14), (0.13, 8), (0.21, 24), (0.33, 52), (0.48, 28)],
        "point": [(-0.30, 5), (-0.12, 24), (0.0, 28), (0.12, 30), (0.30, 6)],
        "turn_out": [(-0.30, 5), (0.0, 12), (0.2, 0)],
        "hips_yaw": [(-0.45, 0), (-0.16, -30), (0.0, 0), (0.14, 24), (0.30, 18), (0.60, 0)],
        "hips_lean": [(-0.40, 0), (-0.12, 6), (0.0, 11), (0.14, 8), (0.45, 0)],
        "hips_tilt": [(-0.45, 5), (-0.15, 15), (0.0, 2), (0.14, -9), (0.45, 5)],
        "chest_yaw": [(-0.45, 0), (-0.16, 24), (-0.04, 12), (0.12, -18), (0.30, -14), (0.60, 0)],
        "chest_lean": [(-0.40, 0), (-0.12, 10), (0.0, 17), (0.14, 10), (0.45, 0)],
        "chest_bend": [(-0.45, 6), (-0.16, -5), (0.0, 2), (0.13, 17), (0.30, 13), (0.60, 5)],
        "swing.L": [(-0.45, 5), (-0.16, -48), (0.0, -8), (0.13, 42), (0.30, 34), (0.60, 5)],
        "out.L": [(-0.45, 14), (-0.16, 66), (0.0, 58), (0.13, 34), (0.30, 26), (0.60, 10)],
        "elbow.L": [(-0.45, 60), (-0.16, 26), (0.0, 34), (0.13, 48), (0.60, 62)],
        "swing.R": [(-0.45, 0), (-0.16, 34), (0.0, -18), (0.13, -46), (0.30, -26), (0.60, 0)],
        "out.R": [(-0.45, 10), (-0.16, 22), (0.0, 34), (0.13, 38), (0.30, 26), (0.60, 10)],
        "elbow.R": [(-0.45, 60), (-0.16, 58), (0.0, 42), (0.13, 32), (0.60, 62)],
        "head": [(-0.60, 6), (-0.30, 24), (0.03, 30), (0.16, 18), (0.40, 0)],
        "sweep": [(-0.40, 10), (-0.15, 24), (0.0, 16), (0.15, 30), (0.35, 12)],
        "spread": [(-0.40, 0), (-0.15, 9), (0.0, 0), (0.2, -4), (0.4, 0)],
        "height": [(-0.60, 0.0), (-0.13, -0.022), (0.0, -0.010), (0.16, 0.030), (0.42, -0.010), (0.70, 0.0)],
        "lands": 0.46,
    },
    "pass": {
        "thigh": [(-0.36, -6), (-0.24, -13), (-0.13, -19), (-0.05, 0), (0.0, None), (0.06, 27), (0.14, 38), (0.24, 26), (0.40, 18)],
        "knee": [(-0.36, 26), (-0.24, 48), (-0.13, 58), (-0.05, 52), (0.0, None), (0.06, 22), (0.14, 20), (0.24, 36), (0.40, 20)],
        "point": [(-0.30, 5), (0.0, 0), (0.30, 4)],
        "turn_out": [(-0.34, 8), (-0.13, 50), (0.0, 74), (0.09, 66), (0.28, 10)],
        "hips_yaw": [(-0.45, 0), (-0.13, -22), (0.0, -10), (0.14, 8), (0.40, 0)],
        "hips_lean": [(-0.40, 0), (0.0, 5), (0.14, 4), (0.40, 0)],
        "hips_tilt": [(-0.45, 5), (-0.13, 9), (0.0, 5), (0.14, 1), (0.40, 5)],
        "chest_yaw": [(-0.45, 0), (-0.13, 10), (0.0, 4), (0.14, -8), (0.40, 0)],
        "chest_lean": [(-0.40, 0), (0.0, 7), (0.14, 5), (0.40, 0)],
        "chest_bend": [(-0.45, 6), (-0.13, 7), (0.0, 10), (0.14, 12), (0.40, 6)],
        "swing.L": [(-0.45, 5), (-0.13, -22), (0.0, -2), (0.14, 22), (0.45, 5)],
        "out.L": [(-0.45, 12), (-0.13, 34), (0.0, 34), (0.14, 22), (0.45, 10)],
        "elbow.L": [(-0.45, 55), (-0.13, 36), (0.0, 40), (0.45, 55)],
        "swing.R": [(-0.45, 0), (-0.13, 18), (0.0, -6), (0.14, -22), (0.45, 0)],
        "out.R": [(-0.45, 10), (-0.13, 16), (0.0, 22), (0.14, 22), (0.45, 10)],
        "elbow.R": [(-0.45, 55), (-0.13, 50), (0.0, 44), (0.45, 55)],
        "head": [(-0.60, 4), (-0.28, 24), (0.03, 28), (0.18, 10), (0.36, 0)],
        "sweep": [(-0.40, 0), (0.0, 4), (0.15, 8), (0.35, 0)],
        "spread": [(-0.40, 0), (-0.13, 4), (0.0, 0), (0.3, 0)],
        "height": [(-0.60, 0.0), (-0.10, -0.018), (0.0, -0.014), (0.16, 0.004), (0.60, 0.0)],
        "lands": 0.38,
    },
}


# A ball driven along the grass with the side of the foot: the pass, with more leg behind it and further through it.
FIRM = {
    "thigh": [(-0.36, -7), (-0.24, -19), (-0.14, -29), (-0.055, -3), (0.0, None), (0.055, 38), (0.13, 56), (0.22, 48), (0.36, 26), (0.48, 20)],
    "knee": [(-0.36, 28), (-0.24, 62), (-0.14, 84), (-0.055, 78), (0.0, None), (0.055, 14), (0.13, 11), (0.22, 28), (0.36, 42), (0.48, 24)],
    "chest_bend": [(-0.45, 6), (-0.14, 1), (0.0, 8), (0.14, 15), (0.30, 11), (0.55, 6)],
    "swing.L": [(-0.45, 5), (-0.14, -36), (0.0, -6), (0.14, 32), (0.50, 5)],
    "out.L": [(-0.45, 13), (-0.14, 50), (0.0, 46), (0.14, 28), (0.50, 10)],
    "lands": 0.42,
}
CURVES["firm"] = {**CURVES["pass"], **FIRM}
for place in (PLANT_FROM_BALL, PELVIS_FROM_BALL, ANKLE_FROM_BALL):
    place["firm"] = place["pass"]

# He has come round to the ball's line this long before the touch and holds it this long after; the viewer turns him
# over the same times (MotionMatchingConfig.fs).
TURN_BEGINS, TURN_SETTLES, TURN_HOLDS, TURN_ENDS = 0.60, 0.15, 0.10, 0.60


def ease(x):
    x = min(1.0, max(0.0, x))
    return 3 * x * x - 2 * x * x * x


def curve(keys):
    """A cubic through the keys that never overshoots one: a key that is a peak stays the peak."""
    times, values = [k[0] for k in keys], [k[1] for k in keys]
    slopes = [0.0]
    for i in range(1, len(keys) - 1):
        a = (values[i] - values[i - 1]) / (times[i] - times[i - 1])
        b = (values[i + 1] - values[i]) / (times[i + 1] - times[i])
        slopes.append(0.0 if a * b <= 0.0 else 2.0 * a * b / (a + b))
    slopes.append(0.0)
    return lambda t: run.hermite(times, values, slopes, t)


class Step:
    """One stance: which foot, when it lands and leaves, where its ball stands and which way it points."""

    def __init__(self, side, on, off, spot, heading):
        self.side, self.on, self.off, self.spot, self.heading = side, on, off, spot, heading


class KickGait:
    pole_angle = POLE_ANGLE

    def __init__(self, body, kind, speed, angle):
        self.body, self.kind, self.speed = body, kind, speed
        # The way he runs, turned from the ball's line; positive to his left.
        self.course = math.radians(angle)
        self.period = BEFORE + AFTER
        self.touch = BEFORE
        self.keys = CURVES[kind]
        self.along = run.rot_z(self.course) @ Vector((0.0, -1.0, 0.0))
        self.across = run.rot_z(self.course) @ Vector((1.0, 0.0, 0.0))
        self.curves = {n: curve(k) for n, k in self.keys.items() if isinstance(k, list) and n not in ("thigh", "knee")}
        self.steps = self.plan()
        self.swing_of_kick()

    # ---- the body's way

    def travel(self, s):
        """Metres along the course from where he is at the touch, `s` seconds after it."""
        def pace(at):
            slowed = ease((at + 0.22) / 0.20) * (1.0 - ease((at - 0.12) / 0.30))
            return self.speed * (1.0 - (1.0 - PACE_KEPT) * slowed)
        steps = max(1, int(abs(s) * 240))
        h = s / steps
        return sum(pace((i + 0.5) * h) for i in range(steps)) * h

    def height(self, s):
        by = min(1.0, self.speed / 5.5)
        return run.lerp(0.885, 0.872, by) + self.curves["height"](s)

    def pelvis_ground(self, s):
        spot = PELVIS_FROM_BALL[self.kind] + self.along * self.travel(s)
        # He arrives upright and falls to the standing side only for the kick itself.
        away = ease((abs(s) - 0.1) / 0.35)
        return spot - self.across * (0.05 * away)

    def pelvis_position(self, t):
        s = t - self.touch
        ground = self.pelvis_ground(s)
        offset = self.body.head["pelvis"].z - self.body.head["thigh.L"].z
        return Vector((ground.x, ground.y, self.height(s) + offset))

    def base_heading(self, s):
        """The trunk faces the way he runs and comes round to the ball's line for the kick."""
        return self.course * run.lerp(0.75, 0.35, ease((s + 0.5) / 0.45) * (1.0 - ease((s - 0.25) / 0.4)))

    def yaw(self, s):
        """Which way he is said to face: his course, the ball's line through the touch, and his course again."""
        there = ease((s + TURN_BEGINS) / (TURN_BEGINS - TURN_SETTLES))
        return self.course * (1.0 - there * (1.0 - ease((s - TURN_HOLDS) / (TURN_ENDS - TURN_HOLDS))))

    def stride(self, s):
        """The turn of the hips with the steps either side of the kick, which has its own."""
        near = 1.0 - ease((abs(s) - 0.3) / 0.25)
        phase = 0.0
        for step in self.steps:
            phase += (1.0 if step.side == "L" else -1.0) * math.exp(-(((s - step.on) / 0.16) ** 2))
        return -math.radians(6.0) * phase * (1.0 - near) * min(1.0, self.speed / 3.0)

    def pelvis_rotation(self, t):
        s = t - self.touch
        c = self.curves
        yaw = self.base_heading(s) + math.radians(c["hips_yaw"](s)) + self.stride(s)
        return run.rot_z(yaw) @ run.rot_y(math.radians(c["hips_lean"](s))) @ run.rot_x(math.radians(c["hips_tilt"](s)))

    def chest_rotation(self, t, share):
        s = t - self.touch
        c = self.curves
        turn = lambda chest, hips: math.radians(run.lerp(c[hips](s), c[chest](s), share))
        yaw = self.base_heading(s) + turn("chest_yaw", "hips_yaw") + self.stride(s) * (1.0 - 2.0 * share)
        return run.rot_z(yaw) @ run.rot_y(turn("chest_lean", "hips_lean")) @ run.rot_x(turn("chest_bend", "hips_tilt"))

    def head_rotation(self, t):
        s = t - self.touch
        look = ease((s + 0.6) / 0.3) * (1.0 - ease((s - 0.05) / 0.3))
        yaw = self.base_heading(s) * (1.0 - look) + math.radians(-14.0) * look
        return run.rot_z(yaw) @ run.rot_y(math.radians(0.4 * self.curves["chest_lean"](s))) @ run.rot_x(math.radians(self.curves["head"](s)))

    def hip(self, t, side):
        offset = self.body.head[f"thigh.{side}"] - self.body.head["pelvis"]
        return self.pelvis_position(t) + self.pelvis_rotation(t) @ offset

    # ---- the steps

    def plan(self):
        pace = max(self.speed, 0.6)
        between = 0.5 / run.cycles_per_second(pace)
        stance = lambda v: min(0.34, STANCE_LENGTH / v)
        kept = max(pace * PACE_KEPT, 0.4)
        plant = -min(0.13, 0.36 / kept)
        leave = min(0.26, plant + STANCE_LENGTH / kept)
        ball = Vector((0.0, 0.0, self.body.ball_height))
        steps = [Step("L", plant, leave, PLANT_FROM_BALL[self.kind] + ball, self.course * 0.35)]
        side, on = "R", plant - between
        while on > -BEFORE - 0.5:
            off = min(on + stance(pace), steps[0].on - 0.04 if side != steps[0].side else 9.0)
            if side == "R" and len(steps) == 1:
                # The kicking foot has to be gone in time to swing back.
                off = min(off, -0.30)
                on = min(on, off - 0.12)
            steps.insert(0, Step(side, on, off, self.under(0.5 * (on + off), side), self.course))
            on -= between
            side = "L" if side == "R" else "R"
        side, on = "R", self.keys["lands"]
        while on < AFTER + 0.5:
            off = on + stance(pace)
            steps.append(Step(side, on, off, self.under(0.5 * (on + off), side), self.course * run.lerp(0.6, 1.0, ease(on / 0.8))))
            on += between
            side = "L" if side == "R" else "R"
        return steps

    def under(self, s, side):
        ground = self.pelvis_ground(s)
        spot = ground + self.across * (run.SIDES[side] * 0.085)
        return Vector((spot.x, spot.y, self.body.ball_height))

    def around(self, s, side):
        """The stance this foot is in at `s`, or the two it is between."""
        before = after = None
        for step in self.steps:
            if step.side != side:
                continue
            if step.on <= s <= step.off:
                return step, None, None
            if step.off < s:
                before = step
            elif after is None:
                after = step
        return None, before, after

    def roll(self, step, s):
        """Heel up (radians) through a stance: down on the forefoot, flat, and up over the ball."""
        u = (s - step.on) / max(1e-4, step.off - step.on)
        quick = min(1.0, self.speed / 3.0)
        return math.radians(run.hermite([0.0, 0.25, 0.6, 1.0], [6.0 * quick, 0.0, 0.0, 34.0], [-20.0 * quick, 0.0, 0.0, 60.0], u))

    def is_kick(self, before, after):
        return before is not None and before.side == "R" and before.off <= 0.0 <= (after.on if after else 9.0)

    # ---- the kick

    def swing_plane(self, s):
        return math.radians(self.curves["sweep"](s))

    def leg_point(self, s, thigh, knee):
        shin = thigh - knee
        forward = self.body.thigh * math.sin(thigh) + self.body.shin * math.sin(shin)
        down = self.body.thigh * math.cos(thigh) + self.body.shin * math.cos(shin)
        out = math.radians(self.curves["spread"](s))
        local = run.rot_y(out) @ Vector((0.0, -forward, -down))
        return self.hip(s + self.touch, "R") + run.rot_z(self.swing_plane(s)) @ local

    def swing_of_kick(self):
        """Fits the leg's keys to the ball at the touch, and the ends of the swing to the steps either side."""
        target = ANKLE_FROM_BALL[self.kind]
        hip = self.hip(self.touch, "R")
        away = target - hip
        reach = min(away.length, 0.985 * (self.body.thigh + self.body.shin))
        a, b = self.body.thigh, self.body.shin
        knee = math.pi - math.acos((a * a + b * b - reach * reach) / (2 * a * b))
        flat = run.rot_z(-self.swing_plane(0.0)) @ away
        thigh = math.atan2(-flat.y, math.hypot(flat.z, flat.x)) + math.asin(b * math.sin(knee) / reach)
        fill = lambda name, value: curve([(s, math.radians(v) if v is not None else value) for s, v in self.keys[name]])
        self.thigh, self.knee = fill("thigh", thigh), fill("knee", knee)
        self.touch_gap = target - self.leg_point(0.0, thigh, knee)
        self.touch_angles = (round(math.degrees(thigh), 1), round(math.degrees(knee), 1))
        step = next(x for x in reversed(self.steps) if x.side == "R" and x.off <= 0.0)
        land = next(x for x in self.steps if x.side == "R" and x.on > 0.0)
        self.leaves, self.lands = step, land
        self.leave_gap = self.stance_ankle(step, step.off) - self.leg_point(step.off, self.thigh(step.off), self.knee(step.off))
        self.land_gap = self.stance_ankle(land, land.on) - self.leg_point(land.on, self.thigh(land.on), self.knee(land.on))

    def kick_ankle(self, s):
        point = self.leg_point(s, self.thigh(s), self.knee(s))
        point += self.leave_gap * (1.0 - ease((s - self.leaves.off) / max(0.10, -0.12 - self.leaves.off)))
        point += self.touch_gap * (1.0 - ease(abs(s) / 0.12))
        return point + self.land_gap * ease((s - self.lands.on + 0.24) / 0.24)

    # ---- the feet

    def pitch_of(self, s, side):
        step, before, after = self.around(s, side)
        if step is not None:
            return self.roll(step, s)
        start = self.roll(before, before.off) if before else 0.0
        end = self.roll(after, after.on) if after else 0.0
        a, b = (before.off if before else s - 0.2), (after.on if after else s + 0.2)
        u = (s - a) / (b - a)
        if side == "R" and self.is_kick(before, after):
            swung = self.knee(s) - self.thigh(s) + math.radians(self.curves["point"](s))
            turned = 1.0 - 0.85 * min(1.0, max(0.0, self.curves["turn_out"](s)) / 74.0)
            into, out = ease((s - a) / 0.12), 1.0 - ease((s - b + 0.2) / 0.2)
            return run.lerp(start if s < 0 else end, swung * turned, into * out)
        folded = math.radians(run.lerp(25.0, 62.0, min(1.0, self.speed / 6.0)))
        return run.hermite([0.0, 0.32, 0.8, 1.0], [start, folded, math.radians(-6.0), end], [0.0, 0.0, 0.0, 0.0], u)

    def stance_ankle(self, step, s):
        turn = run.rot_z(step.heading)
        return step.spot + turn @ (run.rot_x(self.roll(step, s)) @ self.body.ankle_from_ball[step.side])

    def heading(self, s, side):
        step, before, after = self.around(s, side)
        if step is not None:
            return step.heading
        a = before.heading if before else after.heading
        b = after.heading if after else a
        first, last = (before.off if before else s - 0.2), (after.on if after else s + 0.2)
        plain = run.lerp(a, b, ease((s - first) / (last - first)))
        if side == "R" and self.is_kick(before, after):
            kick = self.swing_plane(s) - math.radians(self.curves["turn_out"](s))
            return run.lerp(plain, kick, ease((s - first) / 0.15) * (1.0 - ease((s - last + 0.2) / 0.2)))
        return plain

    def ankle(self, t, side):
        s = t - self.touch
        step, before, after = self.around(s, side)
        if step is not None:
            return self.stance_ankle(step, s), True
        if side == "R" and self.is_kick(before, after):
            return self.kick_ankle(s), False
        a = self.stance_ankle(before, before.off) if before else None
        b = self.stance_ankle(after, after.on) if after else None
        if a is None or b is None:
            return (a or b), False
        u = (s - before.off) / (after.on - before.off)
        # Off with the body's push, down with no speed left over the grass.
        point = Vector(run.hermite([0.0, 1.0], [a[k], b[k]], [0.6 * (b[k] - a[k]), 0.0], u) for k in range(3))
        lift = run.lerp(0.07, 0.30, min(1.0, self.speed / 6.0))
        point.z += lift * 6.75 * u * (1.0 - u) ** 2
        return point, False

    def pitch_at(self, t, side):
        return self.pitch_of(t - self.touch, side)

    def foot_turn(self, t, side):
        return run.SIDES[side] * self.heading(t - self.touch, side)

    def toe_follow(self, t, side):
        s = t - self.touch
        step, before, after = self.around(s, side)
        if step is not None:
            return 0.0
        first, last = (before.off if before else s - 1.0), (after.on if after else s + 1.0)
        return ease((s - first) / 0.06) * ease((last - s) / 0.06)

    def planted(self, t, side):
        s = t - self.touch
        step, _, _ = self.around(s, side)
        return step is not None and s <= step.on + 0.65 * (step.off - step.on)

    def swing_smoothing(self, t, side):
        s = t - self.touch
        # The whip of the kick is as sharp as it is.
        return 0.0 if side == "R" and abs(s) < 0.2 else 0.6

    def clear(self, t, side, ankle):
        s = t - self.touch
        turn = run.rot_z(self.heading(s, side))
        ball = ankle - turn @ (run.rot_x(self.pitch_of(s, side)) @ self.body.ankle_from_ball[side])
        sink = self.body.ball_height - ball.z
        return ankle + Vector((0.0, 0.0, sink)) if sink > 0.0 else ankle

    def knee_pole(self, t, side, ankle):
        s = t - self.touch
        hip = self.hip(t, side)
        facing = self.heading(s, side)
        if side == "R":
            # A foot turned out for a pass takes the knee with it about half the way; the rest is the ankle and hip.
            facing += 0.5 * math.radians(self.curves["turn_out"](s))
        ahead = run.rot_z(facing) @ Vector((run.SIDES[side] * 0.05, -0.9, 0.0))
        return (hip + ankle) / 2.0 + ahead

    # ---- the arms

    def arm_abduction(self, t, side):
        return math.radians(self.curves[f"out.{side}"](t - self.touch))

    def arm_swing(self, t, side):
        s = t - self.touch
        near = 1.0 - ease((abs(s) - 0.35) / 0.3)
        wave = 0.0
        for step in self.steps:
            wave += (1.0 if step.side == side else -1.0) * math.exp(-(((s - step.on) / 0.17) ** 2))
        swing = -math.radians(26.0) * wave * min(1.0, self.speed / 3.0) * (1.0 - near)
        c = self.curves
        return swing + math.radians(c[f"swing.{side}"](s)), math.radians(c[f"elbow.{side}"](s))


KINDS = {"drive": "instep drive", "firm": "driven side-foot pass", "pass": "side-foot pass"}
# Kind, pace on arrival (m/s) and the course he arrives on, in degrees left of the ball's line.
CLIPS = [
    ("drive", 0.6, -20), ("drive", 2.2, -25), ("drive", 2.2, 40), ("drive", 2.2, -80),
    ("drive", 4.2, -20), ("drive", 4.2, 35), ("drive", 4.2, -70), ("drive", 6.2, -10), ("drive", 6.2, 30),
    ("drive", 2.2, 95), ("drive", 4.2, 85), ("drive", 4.2, -120), ("drive", 4.2, 130),
    ("firm", 0.6, 0), ("firm", 2.0, 0), ("firm", 2.0, 70), ("firm", 2.0, -70), ("firm", 4.0, 0), ("firm", 4.0, 50),
    ("firm", 4.0, -50), ("firm", 4.0, 100), ("firm", 4.0, -100), ("firm", 5.8, 0), ("firm", 5.8, 40), ("firm", 5.8, -40),
    ("pass", 0.6, 0), ("pass", 1.8, 0), ("pass", 1.8, 55), ("pass", 1.8, -55), ("pass", 1.8, 110), ("pass", 1.8, -110),
    ("pass", 3.6, 0), ("pass", 3.6, 55), ("pass", 3.6, -55), ("pass", 3.6, 100), ("pass", 3.6, -100),
    ("pass", 5.5, 0), ("pass", 5.5, 50), ("pass", 5.5, -50),
]


def name_of(kind, speed, angle):
    """A ball played across the body or opened out to the kicking foot's own side."""
    side = "" if angle == 0 else f"{'open' if angle > 0 else 'across'}{abs(angle)}"
    return f"{kind}{side}_{int(round(speed * 10)):02d}"


def render(armature, gait, frames, stem):
    """The clip from the kicking side and from in front, one picture a frame, with a ball where the boot meets it."""
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.render.resolution_x, scene.render.resolution_y = 300, 360
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "MATERIAL"
    data = bpy.data.cameras.new("eye")
    data.type, data.ortho_scale = "ORTHO", 2.2
    eye = bpy.data.objects.new("eye", data)
    scene.collection.objects.link(eye)
    scene.camera = eye
    bpy.ops.mesh.primitive_plane_add(size=200.0)
    bpy.ops.mesh.primitive_uv_sphere_add(radius=0.11, location=(0.0, 0.0, 0.11))
    for frame in frames:
        scene.frame_set(frame)
        pelvis = armature.pose.bones["pelvis"].head
        for view, offset, turn in (("side", Vector((-4.0, 0.0, 0.0)), -math.pi / 2), ("front", Vector((0.0, -4.0, 0.0)), 0.0)):
            eye.location = Vector((pelvis.x, pelvis.y, 0.95)) + offset
            eye.rotation_euler = (math.pi / 2, 0.0, turn)
            scene.render.filepath = f"{stem}.{view}.{frame:04d}.png"
            bpy.ops.render.render(write_still=True)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    glb, out_dir = pathlib.Path(argv[0]), pathlib.Path(argv[1])
    option = lambda flag: argv[argv.index(flag) + 1] if flag in argv else None
    only, pictures = option("--only"), option("--render")
    out_dir.mkdir(parents=True, exist_ok=True)
    summary = []
    for kind, speed, angle in CLIPS:
        name = name_of(kind, speed, angle)
        if only and name not in only.split(","):
            continue
        armature, gait, last, baked, quality = run.author_clip(glb, lambda body: KickGait(body, kind, speed, angle), 1)
        touch = int(round(gait.touch * run.RATE))
        at = lambda f, joint: Vector(baked[f]["positions"][joint])
        stats = {
            "name": name,
            "speed": speed,
            "course": angle,
            "touchFrame": touch,
            "bootSpeed": round((at(touch + 1, "toe.R") - at(touch - 1, "toe.R")).length * run.RATE / 2.0, 2),
            "touchThighKnee": gait.touch_angles,
            "hipHeightAtTouch": round(at(touch, "thigh.R").y, 3),
            "highestBoot": round(max(at(f, "foot.R").y for f in range(touch, last + 1)), 3),
            **quality,
        }
        summary.append(stats)
        print("AUTHORED", json.dumps(stats))
        text = json.dumps({
            "name": name,
            "speed": speed,
            "rateHz": run.RATE,
            "family": "kick",
            "source": f"FootballEngine authored: {KINDS[kind]} at {speed} m/s, "
                      f"arriving {angle} degrees off the ball's line, Blender IK (author_kick.py)",
            "frames": [
                {"rotations": f["rotations"], "pelvis": [round(v, 6) for v in f["positions"]["pelvis"]], "yaw": round(gait.yaw(i / run.RATE - gait.touch), 6),
                 "contacts": [gait.planted(i / run.RATE, side) for side in run.SIDES],
                 "touches": [False, i == touch]}
                for i, f in enumerate(baked)
            ],
        })
        # mtime 0, so the same motion always gives the same bytes.
        (out_dir / f"{name}.json.gz").write_bytes(gzip.compress(text.encode(), mtime=0))
        if pictures:
            stem = pathlib.Path(pictures) / name
            stem.parent.mkdir(parents=True, exist_ok=True)
            render(armature, gait, [touch + k for k in (-24, -18, -12, -9, -6, -3, 0, 3, 6, 10, 15, 21, 28, 36)], stem)
    if not only:
        (out_dir / "kick-summary.json").write_text(json.dumps(summary, indent=1) + "\n")


if __name__ == "__main__":
    main()
