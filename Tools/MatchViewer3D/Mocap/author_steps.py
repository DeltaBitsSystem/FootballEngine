"""Author the movements a footballer spends his match in: walking, backpedalling, moving sideways, setting off, braking,
cutting, turning round, and the low guard of a defender and of a goalkeeper.

    blender -b --factory-startup --python author_steps.py -- <player.glb> <out-dir> [--only <prefix>[,<prefix>...]] [--part <i>/<n>]
        [--render <dir>]

`author_run.py` authors one steady cycle in a straight line. Here a clip is a path, the body's velocity and facing over
time, and everything else follows from it:

- footsteps fall on Core's stride clock, each under the place the hips pass over halfway through its stance, moved
  against the acceleration: a man setting off pushes from behind himself, one braking plants ahead, one cutting plants
  outside the turn;
- a planted foot stays where it is. It lands on the heel walking forward and on the forefoot in every other direction,
  and rolls off its ball;
- travelling sideways the hips turn part of the way to the path while the chest stays on the play, which is how the legs
  pass without tangling;
- the hips ride at the height the gait asks for, lowered wherever a planted leg could not otherwise reach, and the trunk
  leans into the acceleration;
- arms swing against the legs, or are held out on guard.

Speeds, durations and angles come from published gait and change of direction measurements, not from anyone's capture.
A left version is the right one's plan reflected, not its frames copied.
"""

import gzip
import json
import math
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from mathutils import Matrix, Vector  # noqa: E402
import author_run as run  # noqa: E402

GRAVITY = 9.81
# Samples of the path per output frame: the footstep times are read off it.
FINE = 4
# The IK pole angle author_run.py measures on this rig.
POLE_ANGLE = -90
# Core holds its stride clock below its standing speed; the step rate comes in over this range of speeds.
CLOCK_FROM, CLOCK_FULL = 0.12, 0.4


def ease(x):
    x = min(1.0, max(0.0, x))
    return x * x * (3.0 - 2.0 * x)


def between(knots, values, x):
    if x <= knots[0]:
        return values[0]
    for i in range(1, len(knots)):
        if x <= knots[i]:
            return run.lerp(values[i - 1], values[i], (x - knots[i - 1]) / (knots[i] - knots[i - 1]))
    return values[-1]


def wrap(angle):
    return math.remainder(angle, 2.0 * math.pi)


def gaussian(values, sigma):
    reach = int(3 * sigma) + 1
    kernel = [math.exp(-0.5 * (k / sigma) ** 2) for k in range(-reach, reach + 1)]
    total = sum(kernel)
    last = len(values) - 1
    return [
        sum(w * values[min(last, max(0, i + k - reach))] for k, w in enumerate(kernel)) / total for i in range(last + 1)
    ]


class Manner:
    """How a body carries itself, apart from where it goes."""

    def __init__(self, height, base, lean, arms, abduction, elbow, hip_turn, extension, bounce=1.0, toe_out=8.0,
                 lift=1.0, swing=1.0, head=0.0):
        self.height = height
        self.base = base
        self.lean = lean
        self.arms = arms
        self.abduction = abduction
        self.elbow = elbow
        self.hip_turn = hip_turn
        self.extension = extension
        self.bounce = bounce
        self.toe_out = toe_out
        self.lift = lift
        self.swing = swing
        self.head = head


# Hip joint height (m), half the gap between the feet (m), trunk lean, arms forward, arms out, extra elbow (degrees),
# share of the way the hips turn to a sideways path, and the longest a planted leg gets (share of its length).
RELAXED = Manner(0.93, 0.075, 0.0, 0.0, 7.0, 0.0, 0.6, 0.955)
GUARD = Manner(0.80, 0.18, 13.0, 4.0, 22.0, 32.0, 0.4, 0.93, bounce=0.5, toe_out=14.0, lift=0.7, swing=0.45, head=4.0)
KEEPER = Manner(0.79, 0.19, 15.0, 14.0, 15.0, 62.0, 0.35, 0.93, bounce=0.4, toe_out=12.0, lift=0.6, swing=0.25, head=3.0)


class Path:
    """Velocity and facing sampled at FINE steps a frame, with position, acceleration and Core's stride phase."""

    def __init__(self, seconds, speed, heading, facing, start_phase):
        self.dt = 1.0 / (run.RATE * FINE)
        count = int(round(seconds / self.dt)) + 1
        times = [i * self.dt for i in range(count)]
        self.seconds = (count - 1) * self.dt
        vx, vy, self.facing, self.heading = [], [], [], []
        for t in times:
            v, h = speed(t), heading(t)
            vx.append(v * math.sin(h))
            vy.append(-v * math.cos(h))
            self.facing.append(facing(t))
            self.heading.append(h)
        self.vx, self.vy = vx, vy
        self.speed = [math.hypot(a, b) for a, b in zip(vx, vy)]
        slope = lambda values: [
            (values[min(count - 1, i + 1)] - values[max(0, i - 1)]) / (self.dt * (min(count - 1, i + 1) - max(0, i - 1)))
            for i in range(count)
        ]
        # Muscle builds force over about a tenth of a second.
        sigma = 0.07 / self.dt
        self.ax, self.ay = gaussian(slope(vx), sigma), gaussian(slope(vy), sigma)
        self.x, self.y, self.phase = [0.0], [0.0], [start_phase]
        for i in range(1, count):
            self.x.append(self.x[-1] + 0.5 * (vx[i] + vx[i - 1]) * self.dt)
            self.y.append(self.y[-1] + 0.5 * (vy[i] + vy[i - 1]) * self.dt)
            v = self.speed[i]
            rate = run.cycles_per_second(v) * ease((v - CLOCK_FROM) / (CLOCK_FULL - CLOCK_FROM))
            self.phase.append(self.phase[-1] + rate * self.dt)
        self.count = count

    def at(self, values, t):
        x = min(self.count - 1.0, max(0.0, t / self.dt))
        i = min(self.count - 2, int(x))
        return run.lerp(values[i], values[i + 1], x - i)

    def when(self, phase):
        """Time the stride clock reaches `phase`: past either end it is carried on at that end's own rate."""
        values = self.phase
        if phase <= values[0]:
            rate = max(0.8, (values[1] - values[0]) / self.dt)
            return (phase - values[0]) / rate
        if phase >= values[-1]:
            rate = max(0.8, (values[-1] - values[-2]) / self.dt)
            return self.seconds + (phase - values[-1]) / rate
        low, high = 0, self.count - 1
        while high - low > 1:
            middle = (low + high) // 2
            if values[middle] < phase:
                low = middle
            else:
                high = middle
        span = values[high] - values[low]
        return (low + ((phase - values[low]) / span if span > 0 else 0.0)) * self.dt

    def place(self, t):
        """Where the body is, carried on in a straight line past the ends."""
        inside = min(self.seconds, max(0.0, t))
        over = t - inside
        return (
            self.at(self.x, inside) + self.at(self.vx, inside) * over,
            self.at(self.y, inside) + self.at(self.vy, inside) * over,
        )


class Step:
    __slots__ = ("land", "leave", "ball", "yaw", "heel_first", "speed")


class StepGait:
    """The interface author_run.author_clip keys, driven by a Path and a Manner."""

    pole_angle = POLE_ANGLE

    def __init__(self, body, path, manner):
        self.body, self.path, self.manner = body, path, manner
        self.period = path.seconds
        self.speed = max(path.speed)
        frames = int(round(path.seconds * run.RATE)) + 1
        self.frames = frames
        self.steps = {side: self.plan(side) for side in run.SIDES}
        self.heights = self.hip_heights(frames)

    # ---- the path read in the body's own terms

    def course(self, t):
        """Angle from the facing to the path, -pi to pi, positive to the left, and the speed."""
        p = self.path
        return wrap(p.at(p.heading, t) - p.at(p.facing, t)), p.at(p.speed, t)

    def forward_share(self, t):
        angle, v = self.course(t)
        return math.cos(angle)

    def hip_yaw(self, t):
        """How far the hips turn from the facing toward the path; none straight ahead or straight back."""
        angle, v = self.course(t)
        a = abs(angle)
        turn = a if a < 0.5 * math.pi else math.pi - a
        return math.copysign(self.manner.hip_turn * turn, angle) * ease(v / 0.8)

    def duty(self, t):
        angle, v = self.course(t)
        ahead = between([0.0, 1.0, 1.6, 2.1, 2.6, 3.0, 4.0, 5.5], [0.66, 0.63, 0.59, 0.54, 0.40, 0.33, 0.27, 0.23], v)
        other = between([0.0, 1.0, 2.0, 3.0, 4.0], [0.66, 0.62, 0.52, 0.42, 0.34], v)
        return run.lerp(other, ahead, ease((math.cos(angle) - 0.3) / 0.5))

    # ---- footsteps

    def plan(self, side):
        path, manner, sign = self.path, self.manner, run.SIDES[side]
        shift = 0.0 if side == "L" else 0.48
        steps = []
        first = math.floor(path.phase[0] - shift) - 1
        last = math.ceil(path.phase[-1] - shift) + 1
        for n in range(first, last + 1):
            step = Step()
            step.land = path.when(n + shift)
            step.leave = path.when(n + shift + self.duty(min(path.seconds, max(0.0, step.land))))
            inside = lambda t: min(path.seconds, max(0.0, t))
            # The clock's middle of the stance is the step's: a foot put down at the end of a run stays under the man
            # who stops on it, and one he sets off from is under him as he stood.
            middle = path.when(0.5 * (path.phase_of(step.land) + path.phase_of(step.leave)))
            still = [i * path.dt for i in range(path.count)
                     if step.land <= i * path.dt <= step.leave and path.speed[i] < CLOCK_FROM]
            if still:
                middle = still[len(still) // 2]
            x, y = path.place(middle)
            yaw = path.at(path.facing, inside(middle)) + self.hip_yaw(inside(middle))
            ax, ay = path.at(path.ax, inside(middle)), path.at(path.ay, inside(middle))
            push = 0.6 * 0.9 / GRAVITY
            limit = min(1.0, 0.32 / max(1e-6, push * math.hypot(ax, ay)))
            # The weight passes over the middle of the foot walking, and nearer its ball the faster he runs.
            under = run.lerp(0.085, 0.03, ease((self.course(inside(middle))[1] - 1.8) / 1.5))
            offset = run.rot_z(yaw) @ Vector((sign * self.base(inside(middle)), -under, 0.0))
            step.ball = Vector((x - ax * push * limit + offset.x, y - ay * push * limit + offset.y, self.body.ball_height))
            self.within_reach(step, middle)
            step.yaw = yaw + sign * math.radians(manner.toe_out) * (1.0 - 0.7 * ease(self.course(inside(middle))[1] / 4.0))
            step.speed = self.course(inside(step.land))[1]
            step.heel_first = ease((self.forward_share(inside(step.land)) - 0.5) / 0.3) * (
                1.0 - ease((step.speed - 2.1) / 0.6)
            ) * ease(step.speed / 0.6) * (1.0 if manner is RELAXED else 0.3)
            steps.append(step)
        return steps

    def within_reach(self, step, middle):
        """A foot leaves, or waits to land, once the body is further from it than the leg spans: setting off hard he is
        past his standing foot long before the clock would lift it."""
        span = 0.49 if self.manner is RELAXED else 0.48
        far = lambda t: math.hypot(self.path.place(t)[0] - step.ball.x, self.path.place(t)[1] - step.ball.y) > span
        t = middle
        while t < step.leave and not far(t):
            t += self.path.dt
        step.leave = min(step.leave, t)
        t = middle
        while t > step.land and not far(t):
            t -= self.path.dt
        step.land = max(step.land, t)

    def base(self, t):
        return self.manner.base * run.lerp(1.0, 0.9, ease(self.course(t)[1] / 4.0)) + 0.035 * (1.0 - ease(self.course(t)[1] / 0.8))

    def locate(self, t, side):
        """The step the foot stands on, or the pair it swings between with how far along it is."""
        steps = self.steps[side]
        for i, step in enumerate(steps):
            if step.land - 1e-9 <= t < step.leave - 1e-9:
                return step, None, (t - step.land) / (step.leave - step.land)
            if i + 1 < len(steps) and step.leave - 1e-9 <= t < steps[i + 1].land - 1e-9:
                return step, steps[i + 1], (t - step.leave) / (steps[i + 1].land - step.leave)
        return steps[-1], None, 1.0

    def off_pitch(self, t):
        """Heel height as the foot leaves (degrees): the ball is what a man pushes off with, more the faster he goes."""
        angle, v = self.course(min(self.path.seconds, max(0.0, t)))
        ahead = between([0.0, 1.0, 2.5, 5.5], [6.0, 34.0, 38.0, 40.0], v)
        back = between([0.0, 1.0, 3.0], [4.0, 10.0, 16.0], v)
        share = run.lerp(0.5, ease(0.5 + 0.5 * math.cos(angle)), ease(v / 0.3))
        return run.lerp(back, ahead, share)

    def on_pitch(self, step):
        """Pitch of the foot as it lands: toes up on the heel ahead, heel up on the forefoot any other way."""
        forward = ease((self.forward_share(min(self.path.seconds, max(0.0, step.land))) - 0.3) / 0.5)
        fore = run.lerp(between([0.0, 1.0, 3.0], [4.0, 14.0, 22.0], step.speed), 8.0, forward)
        return run.lerp(fore, -between([0.6, 1.2, 2.0], [9.0, 17.0, 20.0], step.speed), step.heel_first)

    def pitch_at(self, t, side):
        step, after, u = self.locate(t, side)
        off = self.off_pitch(step.leave)
        if after is None:
            if step.leave > self.path.seconds + 1.0:
                off = 0.0
            on = self.on_pitch(step)
            flat = run.lerp(0.3, 0.16, step.heel_first)
            if u < flat:
                x = 1.0 - u / flat
                return math.radians(on * x * x)
            rise = between([1.0, 3.0], [0.52, 0.55], step.speed)
            if u > rise:
                x = (u - rise) / (1.0 - rise)
                return math.radians(off * x * x)
            return 0.0
        on = self.on_pitch(after)
        angle, v = self.course(min(self.path.seconds, 0.5 * (step.leave + after.land)))
        # In the air the foot hangs from the shank, which folds back most in a forward run.
        fold = between([0.0, 1.0, 2.0, 3.0, 5.5], [6.0, 46.0, 58.0, 74.0, 96.0], v)
        trailing = run.lerp(14.0, fold, ease(0.5 + 0.5 * math.cos(angle)))
        carry = between([0.0, 1.5, 4.0], [0.0, -10.0, 4.0], v)
        swing = (after.land - step.leave)
        stance = max(0.05, step.leave - step.land)
        rise = between([1.0, 3.0], [0.52, 0.55], step.speed)
        leaving = 2.0 * off / ((1.0 - rise) * stance) * swing
        next_stance = max(0.05, after.leave - after.land)
        landing = -2.0 * on / (run.lerp(0.3, 0.16, after.heel_first) * next_stance) * swing
        return math.radians(run.hermite([0.0, 0.25, 0.75, 1.0], [off, max(off, trailing), carry + 0.4 * on, on],
                                        [min(leaving, 5.0 * trailing), 0.0, 0.0, max(-160.0, min(160.0, landing))], u))

    def yaw_at(self, t, side):
        step, after, u = self.locate(t, side)
        if after is None:
            return step.yaw
        return step.yaw + (after.yaw - step.yaw) * ease(u)

    def foot_turn(self, t, side):
        # author_run turns a foot outward by this; here the foot has a heading of its own.
        return run.SIDES[side] * self.yaw_at(t, side)

    def rest_ankle(self, ball, yaw, pitch, side):
        """The ankle over a foot whose ball, or heel when the toes are up, rests at the height `ball` gives."""
        turn = run.rot_z(yaw)
        lever = self.body.ankle_from_ball[side]
        if pitch >= 0.0:
            return ball + turn @ run.rot_x(pitch) @ lever
        heel = Vector((lever.x, lever.y + 0.045, -self.body.ball_height))
        return ball + turn @ (heel + run.rot_x(pitch) @ (lever - heel))

    def ankle(self, t, side):
        step, after, u = self.locate(t, side)
        yaw, pitch = self.yaw_at(t, side), self.pitch_at(t, side)
        if after is None:
            return self.rest_ankle(step.ball, yaw, pitch, side), True
        angle, v = self.course(min(self.path.seconds, 0.5 * (step.leave + after.land)))
        distance = (after.ball - step.ball).length
        forward = ease(0.5 + 0.5 * math.cos(angle))
        # The foot leaves with the push and is over the pitch it lands on a little before it is put down.
        s = min(1.0, u / 0.94)
        walked = s ** 3 * (10.0 - 15.0 * s + 6.0 * s * s)
        # Running it trails, folded under him, and is still coming down to its place as he gets there.
        along = run.lerp(walked, ease(u), ease((v - 1.8) / 1.0) * forward)
        ball = step.ball.lerp(after.ball, along)
        high = run.lerp(between([0.0, 1.0, 3.0], [0.03, 0.05, 0.10], v),
                        between([0.0, 1.0, 1.7, 2.3, 3.0, 4.0, 5.5], [0.03, 0.035, 0.05, 0.10, 0.17, 0.25, 0.34], v), forward)
        high *= self.manner.lift * min(1.0, 0.35 + distance / 0.6)
        # Highest just before the thigh passes the standing leg, and down softly.
        peak = 0.42
        shape = ease(u / peak) if u < peak else 1.0 - ease((u - peak) / (1.0 - peak)) ** 0.85
        ball.z += high * shape
        return self.reachable(t, side, self.rest_ankle(ball, yaw, pitch, side), u), False

    def reachable(self, t, side, ankle, u):
        """A swinging leg never quite straightens: at full stretch the knee has nowhere to go and snaps. The limit comes
        in after the foot leaves and is off again as it lands, where the hips already ride within reach."""
        leg = self.body.thigh + self.body.shin
        hip = self.hip(t, side)
        away = ankle - hip
        soft, most = 0.07 * leg, 0.965 * leg
        over = away.length - (most - soft)
        if over <= 0.0:
            return ankle
        kept = most - soft * math.exp(-over / soft)
        weight = ease(u / 0.09) * ease((1.0 - u) / 0.12)
        return ankle.lerp(hip + away * (kept / away.length), weight)

    def planted(self, t, side):
        step, after, u = self.locate(t, side)
        # Down from the instant it lands, on whichever end, until the heel comes up to push off.
        return after is None and (u < 0.5 or self.pitch_at(t, side) < math.radians(4.0))

    def toe_follow(self, t, side):
        step, after, u = self.locate(t, side)
        return 0.0 if after is None else ease(u / run.TOE_FADE) * ease((1.0 - u) / run.TOE_FADE)

    def swing_smoothing(self, t, side):
        return 0.0

    def clear(self, t, side, ankle):
        return ankle

    def phase(self, t, side="L"):
        p = self.path.phase_of(t) + (0.0 if side == "L" else 0.5)
        return p - math.floor(p)

    # ---- trunk

    def stance_middle(self, t):
        return 0.5 * self.duty(t)

    def lean(self, t, share):
        """Forward and sideways lean into the acceleration, in the frame of the facing."""
        path = self.path
        yaw = path.at(path.facing, t)
        ax, ay = path.at(path.ax, t), path.at(path.ay, t)
        local = run.rot_z(-yaw) @ Vector((ax, ay, 0.0))
        cap = math.radians(24.0)
        ahead = max(-cap, min(cap, math.atan2(-local.y, GRAVITY))) * share
        left = max(-cap, min(cap, math.atan2(local.x, GRAVITY))) * share
        return ahead, left

    def pelvis_rotation(self, t):
        path = self.path
        angle, v = self.course(t)
        p = self.phase(t)
        moving = ease(v / 0.6)
        forward = math.cos(angle)
        swing = math.radians(between([0.0, 1.0, 3.0, 5.5], [0.0, 5.0, 6.0, 7.0], v)) * forward * self.manner.swing ** 0.5
        drop = math.radians(between([0.0, 1.0, 3.0], [0.0, 4.0, 4.0], v))
        yaw = -swing * math.cos(2 * math.pi * p)
        roll = -drop * moving * math.cos(2 * math.pi * (p - self.stance_middle(t)))
        tilt = math.radians(between([0.0, 1.5, 3.0, 5.5], [2.0, 3.0, 5.0, 7.0], v)) * max(0.2, forward) + 0.45 * math.radians(self.manner.lean)
        ahead, left = self.lean(t, 0.45)
        return (run.rot_z(path.at(path.facing, t)) @ run.rot_y(left) @ run.rot_x(ahead)
                @ run.rot_z(self.hip_yaw(t) + yaw) @ run.rot_y(roll) @ run.rot_x(tilt))

    def asked_height(self, t):
        angle, v = self.course(t)
        p = self.phase(t)
        height = self.manner.height
        if self.manner is RELAXED:
            other = between([0.0, 1.0, 2.0, 3.5], [0.93, 0.905, 0.885, 0.87], v)
            ahead = between([0.0, 1.0, 2.0, 3.0, 5.5], [0.93, 0.925, 0.905, 0.878, 0.872], v)
            height = run.lerp(other, ahead, ease((math.cos(angle) + 0.2) / 0.8))
        path = self.path
        push = math.hypot(path.at(path.ax, t), path.at(path.ay, t))
        height -= 0.012 * min(7.0, push)
        # Walking the body vaults over the standing leg; running it sinks onto it.
        size = between([0.0, 1.0, 2.0, 2.4, 3.0, 5.5], [0.0, 0.016, 0.016, 0.0, -0.03, -0.032], v) * self.manner.bounce
        return height + size * math.cos(4 * math.pi * (p - self.stance_middle(t)))

    def hip_heights(self, frames):
        """The asked height, brought down smoothly to where every planted leg reaches its foot."""
        leg = (self.body.thigh + self.body.shin) * self.manner.extension
        times = [f / run.RATE for f in range(frames)]
        asked = [self.asked_height(t) for t in times]
        excess = []
        for f, t in enumerate(times):
            most = asked[f]
            for side in run.SIDES:
                step, after, u = self.locate(t, side)
                if after is None:
                    ankle, _ = self.ankle(t, side)
                    hip = self.hip_at(t, side, 0.0)
                    flat = math.hypot(ankle.x - hip.x, ankle.y - hip.y)
                    most = min(most, ankle.z - hip.z + math.sqrt(max(0.05, leg * leg - flat * flat)))
            excess.append(asked[f] - most)
        # Widened before it is smoothed, so the smoothing never gives back what a leg needs.
        wide = [max(excess[max(0, f - 4):f + 5]) for f in range(frames)]
        return [a - e for a, e in zip(asked, gaussian(wide, 2.5))]

    def pelvis_position(self, t):
        x = min(len(self.heights) - 1.0, max(0.0, t * run.RATE))
        i = min(len(self.heights) - 2, int(x))
        return self.pelvis_at(t, run.lerp(self.heights[i], self.heights[i + 1], x - i))

    def pelvis_at(self, t, height):
        angle, v = self.course(t)
        x, y = self.path.place(t)
        sway = between([0.0, 1.0, 2.0, 4.0], [0.0, 0.026, 0.02, 0.014], v) * math.cos(2 * math.pi * (self.phase(t) - self.stance_middle(t)))
        if self.manner is not RELAXED:
            # Waiting on guard he shifts from foot to foot, never set on either.
            sway += 0.022 * math.sin(2 * math.pi * t / 1.5) * (1.0 - ease(v / 0.5))
        across = run.rot_z(self.path.at(self.path.facing, t) + self.hip_yaw(t)) @ Vector((sway, 0.0, 0.0))
        offset = self.body.head["pelvis"].z - self.body.head["thigh.L"].z
        return Vector((x + across.x, y + across.y, height + offset))

    def hip_at(self, t, side, height):
        offset = self.body.head[f"thigh.{side}"] - self.body.head["pelvis"]
        return self.pelvis_at(t, height) + self.pelvis_rotation(t) @ offset

    def hip(self, t, side):
        offset = self.body.head[f"thigh.{side}"] - self.body.head["pelvis"]
        return self.pelvis_position(t) + self.pelvis_rotation(t) @ offset

    def chest_rotation(self, t, share):
        path = self.path
        angle, v = self.course(t)
        p = self.phase(t)
        counter = math.radians(between([0.0, 1.0, 3.0, 5.5], [0.0, 6.0, 9.0, 11.0], v)) * math.cos(angle) * self.manner.swing ** 0.5
        yaw = self.hip_yaw(t) * (1.0 - share) + counter * math.cos(2 * math.pi * p) * share
        roll = math.radians(2.0) * ease(v / 0.6) * math.cos(2 * math.pi * (p - self.stance_middle(t))) * share
        upright = math.radians(between([0.0, 1.5, 3.0, 5.5], [1.0, 2.0, 4.0, 7.0], v)) * max(0.3, math.cos(angle)) + math.radians(6.0) * max(0.0, -math.cos(angle)) * ease(v / 1.5)
        ahead, left = self.lean(t, run.lerp(0.45, 0.75, share))
        return (run.rot_z(path.at(path.facing, t)) @ run.rot_y(left) @ run.rot_x(ahead) @ run.rot_z(yaw) @ run.rot_y(roll)
                @ run.rot_x(upright + math.radians(self.manner.lean)))

    def head_rotation(self, t):
        path = self.path
        return run.rot_z(path.at(path.facing, t)) @ run.rot_x(math.radians(self.manner.head))

    # ---- arms

    def arm_abduction(self, t, side):
        angle, v = self.course(t)
        path = self.path
        effort = min(1.0, math.hypot(path.at(path.ax, t), path.at(path.ay, t)) / 7.0)
        aside = (1.0 - abs(math.cos(angle))) * ease(v / 0.6)
        # Arms come out for balance under hard changes of pace and when the legs work sideways.
        return math.radians(self.manner.abduction + 16.0 * effort + 9.0 * aside)

    def arm_swing(self, t, side):
        angle, v = self.course(t)
        p = self.phase(t, "L" if side == "R" else "R")
        wave = math.cos(2 * math.pi * (p - 0.92)) * ease(v / 0.7)
        forward = ease(0.5 + 0.5 * math.cos(angle))
        size = run.lerp(between([0.0, 1.0, 3.0], [0.0, 9.0, 17.0], v), between([0.0, 1.0, 2.0, 3.0, 5.5], [0.0, 17.0, 24.0, 27.0, 34.0], v), forward)
        size *= self.manner.swing
        middle = run.lerp(6.0, between([0.0, 1.5, 3.0, 5.5], [2.0, 3.0, 2.0, 3.0], v), forward) + self.manner.arms
        bend = run.lerp(between([0.0, 1.0, 2.5], [22.0, 45.0, 78.0], v), between([0.0, 1.0, 1.8, 2.6, 5.5], [20.0, 27.0, 42.0, 88.0, 95.0], v), forward)
        path = self.path
        effort = min(1.0, math.hypot(path.at(path.ax, t), path.at(path.ay, t)) / 7.0)
        bend = max(bend, 80.0 * effort) if self.manner is RELAXED else min(100.0, bend * 0.4 + self.manner.elbow)
        # The elbow folds as the hand comes forward walking.
        return math.radians(middle + size * wave), math.radians(bend + run.lerp(0.35, 0.1, ease((v - 1.8) / 1.2)) * size * wave)

    # ---- legs

    def knee_pole(self, t, side, ankle):
        hip = self.hip(t, side)
        yaw = 0.5 * (self.path.at(self.path.facing, t) + self.hip_yaw(t)) + 0.5 * self.yaw_at(t, side)
        out = 0.05 + (0.09 if self.manner is not RELAXED else 0.0)
        return (hip + ankle) / 2.0 + run.rot_z(yaw) @ Vector((run.SIDES[side] * out, -0.8, 0.0))


def phase_of(self, t):
    if t < 0.0:
        return self.phase[0] + t * max(0.8, (self.phase[1] - self.phase[0]) / self.dt)
    if t > self.seconds:
        return self.phase[-1] + (t - self.seconds) * max(0.8, (self.phase[-1] - self.phase[-2]) / self.dt)
    return self.at(self.phase, t)


Path.phase_of = phase_of


# ---- the repertoire


def steady(speed, degrees):
    """Six strides at one speed, or six shifts of weight standing, `degrees` of the path off the facing (positive to the left)."""
    seconds = 6.0 / run.cycles_per_second(speed) if speed > 0.0 else 9.0
    return seconds, lambda t: speed, lambda t: math.radians(degrees), lambda t: 0.0


def ramp(t, start, seconds, first, last):
    return run.lerp(first, last, ease((t - start) / seconds))


def setting_off(top, seconds, turn=0.0):
    """From standing to `top`, the first steps already turning to where he goes. A man reaches a jog in about half a
    second and most of a sprint in two."""
    turn = math.radians(turn)
    first = 0.5
    # Pushing hardest from rest, some 5 m/s2, and less the faster he already goes.
    tau = seconds
    speed = lambda t: 0.0 if t < first else top * (1.0 - math.exp(-(t - first) / tau)) * ease((t - first) / 0.3)
    facing = lambda t: ramp(t, first - 0.1, 0.35 + 0.3 * abs(turn), 0.0, turn)
    return first + 2.6 * seconds, speed, lambda t: turn if abs(turn) < 2.0 else ramp(t, first - 0.1, 0.5, 0.8 * turn, turn), facing


def braking(top, seconds):
    lead = 1.1

    def speed(t):
        if t < lead:
            return top
        # Constant braking, let off over the last steps.
        x = min(1.0, (t - lead) / seconds)
        return top * (1.0 - x) * (1.0 - x * x * 0.5) / (1.0 + 0.2 * x)

    return lead + seconds + 0.7, speed, lambda t: 0.0, lambda t: 0.0


def cutting(pace, slowest, turn, seconds):
    """Into the cut, round it on two or three hard steps, and away. The hips lead the path a little."""
    turn = math.radians(turn)
    lead = 1.1
    middle = lead + 0.5 * seconds
    dip = lambda t: math.exp(-(((t - middle) / (0.55 * seconds)) ** 2))
    speed = lambda t: pace - (pace - slowest) * dip(t)
    return lead + seconds + 1.3, speed, lambda t: ramp(t, lead, seconds, 0.0, turn), lambda t: ramp(t, lead - 0.1, seconds, 0.0, turn)


def turning_back(pace, turn):
    """Run, stop on the outside foot, and go back the way he came."""
    turn = math.radians(turn)
    lead, stop, go = 1.0, 0.75, 0.8
    speed = lambda t: pace * (1.0 - ease((t - lead) / stop)) if t < lead + stop else pace * ease((t - lead - stop) / go)
    heading = lambda t: 0.0 if t < lead + stop else turn
    return lead + stop + go + 1.0, speed, heading, lambda t: ramp(t, lead + 0.35, 0.8, 0.0, turn)


def opening_up(back, away, turn):
    """A defender's backpedal opened into a run toward his own goal."""
    turn = math.radians(turn)
    lead = 1.1
    speed = lambda t: ramp(t, lead + 0.1, 1.0, back, away)
    return lead + 2.4, speed, lambda t: turn, lambda t: ramp(t, lead, 0.7, 0.0, turn)


def on_the_spot(turn):
    """Turning round standing, on small steps."""
    turn = math.radians(turn)
    seconds = 0.45 + 0.35 * abs(turn)
    speed = lambda t: 0.45 * ease((t - 0.5) / 0.15) * ease((0.5 + seconds + 0.1 - t) / 0.15)
    return 1.2 + seconds, speed, lambda t: turn, lambda t: ramp(t, 0.5, seconds, 0.0, turn)


def specs():
    sides = (("left", 1.0, 0.0), ("right", -1.0, 0.5))
    # name, speed the name carries, family, manner, plan, clock at the start, what it is
    out = []

    def add(name, speed, family, manner, plan, clock, what):
        out.append((f"{name}_{int(round(speed * 10)):02d}", speed, family, manner, plan, clock, what))

    for speed in (0.8, 1.2, 1.6, 2.0, 2.4):
        add("walk", speed, "walking", RELAXED, steady(speed, 0.0), 0.0, "footballer's walk")
    for speed in (1.0, 1.7, 2.4, 3.2):
        add("backpedal", speed, "footwork", RELAXED, steady(speed, 180.0), 0.0, "backpedal")
    for name, sign, clock in sides:
        for speed in (1.0, 1.7, 2.5, 3.4):
            add(f"side{name}", speed, "footwork", RELAXED, steady(speed, sign * 90.0), clock, f"sideways to the {name}")
        for speed in (1.4, 2.4):
            add(f"backside{name}", speed, "footwork", RELAXED, steady(speed, sign * 135.0), clock, f"back and to the {name}")
            add(f"diagonal{name}", speed, "footwork", RELAXED, steady(speed, sign * 45.0), clock, f"forward and to the {name}")
        # The clock starts with both feet down, so he stands until he goes.
        off = clock + 0.05
        add(f"start{name}", 5.5, "locomotion", RELAXED, setting_off(5.5, 1.0), off, f"standing start, {name} foot first")
        add(f"walkoff{name}", 1.6, "walking", RELAXED, setting_off(1.6, 0.4), off, f"walks off, {name} foot first")
        add(f"turnstart{name}", 4.5, "locomotion", RELAXED, setting_off(4.5, 0.95, sign * 90.0), off, f"turns {name} and goes")
        add(f"wheel{name}", 4.0, "locomotion", RELAXED, setting_off(4.0, 0.95, sign * 170.0), off, f"wheels round to the {name} and goes")
        add(f"brake{name}", 5.5, "locomotion", RELAXED, braking(5.5, 1.15), clock, f"brakes from a run, {name} foot")
        add(f"pullup{name}", 3.0, "locomotion", RELAXED, braking(3.0, 0.8), clock, f"pulls up from a jog, {name} foot")
        add(f"veer{name}", 5.0, "locomotion", RELAXED, cutting(5.0, 4.0, sign * 45.0, 0.6), clock, f"45 degree cut to the {name}")
        add(f"cut{name}", 4.2, "locomotion", RELAXED, cutting(4.2, 2.2, sign * 90.0, 0.8), clock, f"90 degree cut to the {name}")
        add(f"back{name}", 3.8, "locomotion", RELAXED, turning_back(3.8, sign * 180.0), clock, f"stops and turns back to the {name}")
        add(f"open{name}", 4.5, "locomotion", RELAXED, opening_up(2.2, 4.5, sign * 180.0), clock, f"backpedal opened to the {name}")
        for degrees in (90.0, 170.0):
            add(f"pivot{name}{int(degrees)}", 0.4, "walking", RELAXED, on_the_spot(sign * degrees), off, f"turns {name} on the spot")
        for speed in (1.0, 1.9, 2.8):
            add(f"guard{name}", speed, "guard", GUARD, steady(speed, sign * 90.0), clock, f"defender on guard to the {name}")
            add(f"keeper{name}", speed, "goalkeeper", KEEPER, steady(speed, sign * 90.0), clock, f"goalkeeper on guard to the {name}")
        add(f"guardback{name}", 2.4, "guard", GUARD, steady(2.4, sign * 140.0), clock, f"defender giving ground to the {name}")
    add("guardstand", 0.0, "guard", GUARD, steady(0.0, 0.0), 0.05, "defender set on guard")
    add("keeperstand", 0.0, "goalkeeper", KEEPER, steady(0.0, 0.0), 0.05, "goalkeeper set")
    for speed in (1.2, 2.4):
        add("guardback", speed, "guard", GUARD, steady(speed, 180.0), 0.0, "defender giving ground")
        add("guardup", speed, "guard", GUARD, steady(speed, 0.0), 0.0, "defender closing down")
    for speed in (0.9, 1.8):
        add("keeperback", speed, "goalkeeper", KEEPER, steady(speed, 180.0), 0.0, "goalkeeper retreating")
        add("keeperup", speed, "goalkeeper", KEEPER, steady(speed, 0.0), 0.0, "goalkeeper coming off his line")
    return out


def settle_clock(seconds, speed, heading, facing, clock):
    """A path that ends standing has to end with both feet down: its clock is started where it stops on a step."""
    path = Path(seconds, speed, heading, facing, clock)
    if path.speed[-1] > CLOCK_FROM or path.speed[0] < CLOCK_FROM:
        return path
    half = round((path.phase[-1] - 0.06) * 2.0) / 2.0 + 0.06
    return Path(seconds, speed, heading, facing, clock + half - path.phase[-1])


def render(baked, yaw, gait, out, tiles=12):
    """Stills over the clip from beside and ahead of him, for review."""
    import bpy

    out.mkdir(parents=True, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.render.resolution_x, scene.render.resolution_y = 260, 380
    scene.display.shading.light = "STUDIO"
    data = bpy.data.cameras.new("review")
    data.type, data.ortho_scale = "ORTHO", 2.3
    camera = bpy.data.objects.new("review", data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    bpy.ops.mesh.primitive_plane_add(size=200.0, location=(0.0, 0.0, 0.0))
    for k in range(tiles):
        frame = round(k * (len(baked) - 1) / (tiles - 1)) if gait.path.speed[0] != gait.path.speed[-1] else round(
            k * gait.period / 6.0 * run.RATE / (tiles - 1)) + int(gait.period / 3.0 * run.RATE)
        scene.frame_set(min(frame, len(baked) - 1))
        x, _, z = baked[min(frame, len(baked) - 1)]["positions"]["pelvis"]
        for view, angle in (("side", 0.5 * math.pi), ("front", 0.0)):
            away = Vector((4.0 * math.sin(angle), -4.0 * math.cos(angle), 0.0))
            camera.location = Vector((x, -z, 0.95)) + away
            camera.rotation_euler = (0.5 * math.pi, 0.0, angle)
            scene.render.filepath = str(out / f"{view}.{k:02d}.png")
            bpy.ops.render.render(write_still=True)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    glb, out_dir = pathlib.Path(argv[0]), pathlib.Path(argv[1])
    out_dir.mkdir(parents=True, exist_ok=True)
    chosen = specs()
    if "--only" in argv:
        prefixes = tuple(argv[argv.index("--only") + 1].split(","))
        chosen = [spec for spec in chosen if spec[0].startswith(prefixes)]
    part, parts = 0, 1
    if "--part" in argv:
        part, parts = (int(v) for v in argv[argv.index("--part") + 1].split("/"))
    for name, speed, family, manner, (seconds, pace, heading, facing), clock, what in chosen[part::parts]:
        path = settle_clock(seconds, pace, heading, facing, clock)
        _, gait, _, baked, quality = run.author_clip(glb, lambda body: StepGait(body, path, manner), 1)
        print("AUTHORED", json.dumps({"name": name, "family": family, "speed": speed, **quality}))
        yaw = [path.at(path.facing, i / run.RATE) for i in range(len(baked))]
        if "--render" in argv:
            render(baked, yaw, gait, pathlib.Path(argv[argv.index("--render") + 1]) / name)
        text = json.dumps({
            "name": name,
            "speed": speed,
            "rateHz": run.RATE,
            "family": family,
            "source": f"FootballEngine authored: {what} at {speed} m/s, Blender IK on planned steps (author_steps.py)",
            "frames": [
                {"rotations": f["rotations"], "pelvis": [round(v, 6) for v in f["positions"]["pelvis"]],
                 # The way he faces, which his hips leave when he moves across it.
                 "yaw": round(yaw[i], 6),
                 "contacts": [gait.planted(i / run.RATE, side) for side in run.SIDES]}
                for i, f in enumerate(baked)
            ],
        })
        # Stamped with no time, so the same movement is the same file.
        (out_dir / f"{name}.json.gz").write_bytes(gzip.compress(text.encode(), mtime=0))


if __name__ == "__main__":
    main()
