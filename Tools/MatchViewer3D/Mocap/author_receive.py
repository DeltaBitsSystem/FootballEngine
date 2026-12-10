"""Author original receptions in stride on the player rig in Blender, in batch.

    blender -b --factory-startup --python author_receive.py -- <player.glb> <out-dir> [--render <dir>]

The capture corpus has no trap: a player receiving a pass was drawn as a run with the foot pulled to the ball by the
leg solve alone, so nothing else in the body took part. Each clip here is a run from author_run.py in which one swing
of the right foot becomes a reception with the inside of the foot, as coaching manuals describe it:

- the foot turns out and the knee opens with it, so the inside of the foot faces the ball;
- the foot meets the ball ahead of the body at the height of its centre, then gives with it, travelling back toward
  the body before it steps down where the stride lands;
- the head goes down to watch the ball onto the foot and comes back up after it;
- the arms open for balance and their swing shortens;
- the chest leans a little further over the ball.

The frame of the touch is marked, so the viewer can bring it onto Core's contact. The matcher mirrors the clips for
the left foot. The script opens no user file: it runs on a fresh factory scene.
"""

import json
import math
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

import bpy  # noqa: E402
from mathutils import Vector  # noqa: E402

import author_run as run  # noqa: E402

# A jog and a run: the paces a receiver arrives at when he meets the pass in stride.
SPEEDS = (3.0, 5.5)
# Low-speed walking pace bridging standing (0 m/s) and jogging (3 m/s) within ReceptionMaxSpeedMismatch (1 m/s).
WALK_SPEED = 1.5
CYCLES = 4
# The touch falls in the third cycle, so the clip has a whole cycle of approach and of carry on either side.
TOUCH_CYCLE = 2
# Standing reception clip length (s) and the instants the right foot lifts, meets the ball, finishes cushioning and sets down.
STAND_PERIOD = 2.0
STAND_TOUCH = 1.0
STAND_LIFT, STAND_CUSHION_END, STAND_SET = 0.65, 1.18, 1.40
STAND_WIDTH = 0.13
STAND_HIP_HEIGHT = 0.865
# Share of the receiving swing at which the foot meets the ball: forward of the hip, before it drops to land.
TOUCH_AT = 0.5
# The swing reaches for the ball from this share of the swing, and gives it back to the stride by RETURN_BY, before the
# landing takes over at author_run.LAND_FROM.
REACH_FROM, RETURN_BY = 0.1, 0.72
# Ball centre ahead of the hip at the touch (m), and where the foot has drawn it to when it lets go.
TOUCH_AHEAD, CUSHION_TO = 0.32, 0.16
# The inside of the foot faces the ball: turned out by this much, the ankle under its own hip (m from the midline).
# With the ankle at the midline the receiving leg crossed in front of the standing one.
FOOT_TURN = math.radians(55.0)
TOUCH_WIDTH = 0.12
# Ankle height at the touch above its standing height, so the inside of the foot is at the ball's centre, 11 cm up.
TOUCH_LIFT = 0.08
# The knee follows the turned-out foot: the pole moves this far out and loses this share of its forward offset.
KNEE_OUT, KNEE_FORWARD_LOST = 0.55, 0.5
# Head pitch onto the ball, the arms' extra abduction, the swing they keep and the chest's extra lean, at full weight.
HEAD_DOWN = math.radians(24.0)
ARMS_OUT = math.radians(16.0)
ARM_SWING_KEPT = 0.5
CHEST_OVER = math.radians(4.0)
# The eyes find the ball this long before the touch and stay on it briefly after (s).
LOOK_BEFORE, LOOK_AFTER, LOOK_RETURN = 0.4, 0.1, 0.35


def ease(x):
    x = min(1.0, max(0.0, x))
    return 3 * x * x - 2 * x * x * x


class ReceiveGait(run.Gait):
    """A run whose right swing in TOUCH_CYCLE receives the ball with the inside of the foot."""

    def __init__(self, body, speed):
        super().__init__(body, speed)
        swing = (1.0 - self.contact) * self.period
        # The right foot's phase runs half a cycle behind the left: its swing share TOUCH_AT falls here.
        start = (TOUCH_CYCLE + self.contact - 0.5) * self.period
        self.swing_start = start
        self.swing_seconds = swing
        # On a whole frame, so the marked touch is the frame the foot meets the ball.
        self.touch = round((start + TOUCH_AT * swing) * run.RATE) / run.RATE

    def swing_share(self, t):
        return (t - self.swing_start) / self.swing_seconds

    def reach(self, t):
        """How far the right swing has left the stride for the ball, 0 to 1."""
        u = self.swing_share(t)
        if u <= REACH_FROM or u >= RETURN_BY:
            return 0.0
        touch = (self.touch - self.swing_start) / self.swing_seconds
        if u < touch:
            return ease((u - REACH_FROM) / (touch - REACH_FROM))
        return 1.0 - ease((u - touch) / (RETURN_BY - touch))

    def cushion(self, t):
        touch = (self.touch - self.swing_start) / self.swing_seconds
        return ease((self.swing_share(t) - touch) / (RETURN_BY - touch))

    def look(self, t):
        s = t - self.touch
        if s < 0.0:
            return ease((s + LOOK_BEFORE) / LOOK_BEFORE)
        return 1.0 - ease((s - LOOK_AFTER) / LOOK_RETURN)

    def swing_ankle(self, t, side, u):
        ankle = super().swing_ankle(t, side, u)
        w = self.reach(t) if side == "R" else 0.0
        if w <= 0.0:
            return ankle
        hip = self.hip(t, side)
        standing = self.body.ball_height + self.body.ankle_from_ball[side].z
        ahead = run.lerp(TOUCH_AHEAD, CUSHION_TO, self.cushion(t))
        # Forward is -Y and the right side is -X.
        target = Vector((run.SIDES[side] * TOUCH_WIDTH, hip.y - ahead, standing + TOUCH_LIFT))
        return self.clear(t, side, ankle.lerp(target, w))

    def foot_turn(self, t, side):
        return FOOT_TURN * self.reach(t) if side == "R" else 0.0

    def knee_pole(self, t, side, ankle):
        pole = super().knee_pole(t, side, ankle)
        w = self.reach(t) if side == "R" else 0.0
        return pole + Vector((run.SIDES[side] * KNEE_OUT * w, 0.8 * KNEE_FORWARD_LOST * w, 0.0))

    def head_rotation(self, t):
        return run.rot_x(HEAD_DOWN * self.look(t))

    def arm_abduction(self, t, side):
        return super().arm_abduction(t, side) + ARMS_OUT * self.look(t)

    def arm_swing(self, t, side):
        swing, elbow = super().arm_swing(t, side)
        middle = (self.arm_forward - self.arm_back) / 2.0
        return middle + (swing - middle) * run.lerp(1.0, ARM_SWING_KEPT, self.look(t)), elbow

    def chest_rotation(self, t, share):
        return super().chest_rotation(t, share) @ run.rot_x(CHEST_OVER * self.look(t) * share)


class WalkReceiveGait(ReceiveGait):
    """A walking stride at 1.5 m/s whose right swing receives the ball with the inside of the foot."""

    def __init__(self, body, speed=WALK_SPEED):
        super().__init__(body, speed)
        # Override running-extrapolated parameters with walking biomechanics so the stride stays soft and natural.
        self.stance_length = 0.58
        self.contact = min(0.49, self.stance_length / self.speed / self.period)
        self.touchdown_ahead = 0.24
        self.hip_height = 0.860
        self.bounce = 0.020
        self.trunk_lean = math.radians(2.0)
        self.pelvis_tilt = math.radians(3.0)
        self.pelvis_yaw = math.radians(5.0)
        self.pelvis_drop = math.radians(3.0)
        self.sway = 0.024
        self.arm_forward = math.radians(22.0)
        self.arm_back = math.radians(18.0)
        self.elbow_front = math.radians(40.0)
        self.elbow_back = math.radians(28.0)
        self.thigh_peak = math.radians(28.0)
        self.knee_peak = math.radians(58.0)
        self.base_width = 0.095
        self.swing = {}
        swing = (1.0 - self.contact) * self.period
        start = (TOUCH_CYCLE + self.contact - 0.5) * self.period
        self.swing_start = start
        self.swing_seconds = swing
        self.touch = round((start + TOUCH_AT * swing) * run.RATE) / run.RATE


class StandReceiveGait:
    """A stationary receiver who shifts weight onto the planted left foot and cushions the ball with the inside of the right."""

    def __init__(self, body):
        self.body = body
        self.speed = 0.0
        self.period = STAND_PERIOD
        self.touch = STAND_TOUCH

    def phase(self, t, side="L"):
        return (t / self.period) % 1.0

    def lift_weight(self, t):
        """How far the right foot is in its lift-touch-set arc, 0 when planted and 1 at the touch."""
        if t <= STAND_LIFT or t >= STAND_SET:
            return 0.0
        if t < self.touch:
            return ease((t - STAND_LIFT) / (self.touch - STAND_LIFT))
        return 1.0 - ease((t - self.touch) / (STAND_SET - self.touch))

    def cushion(self, t):
        if t <= self.touch:
            return 0.0
        return ease((t - self.touch) / (STAND_CUSHION_END - self.touch))

    def look(self, t):
        s = t - self.touch
        if s < 0.0:
            return ease((s + LOOK_BEFORE) / LOOK_BEFORE)
        return 1.0 - ease((s - LOOK_AFTER) / LOOK_RETURN)

    def pelvis_rotation(self, t):
        w = self.lift_weight(t)
        # Subtle hip opening toward the receiving foot and slight forward athletic tilt.
        return run.rot_z(-math.radians(6.0) * w) @ run.rot_y(-math.radians(2.5) * w) @ run.rot_x(math.radians(4.0))

    def pelvis_position(self, t):
        w = self.lift_weight(t)
        # Shift weight slightly over the planted left foot (+X) while the right foot leaves the pitch.
        lateral = 0.045 * w
        drop = 0.022 * w
        hip_offset = self.body.head["pelvis"].z - self.body.head["thigh.L"].z
        return Vector((lateral, 0.0, STAND_HIP_HEIGHT - drop + hip_offset))

    def hip(self, t, side):
        offset = self.body.head[f"thigh.{side}"] - self.body.head["pelvis"]
        return self.pelvis_position(t) + self.pelvis_rotation(t) @ offset

    def chest_rotation(self, t, share):
        return run.rot_x((math.radians(4.0) + CHEST_OVER * self.look(t)) * share)

    def head_rotation(self, t):
        return run.rot_x(HEAD_DOWN * self.look(t))

    def arm_abduction(self, t, side):
        return math.radians(10.0) + ARMS_OUT * self.look(t)

    def arm_swing(self, t, side):
        w = self.look(t)
        # Arms hang relaxed at the sides and rise slightly forward for balance during the touch.
        swing = math.radians(8.0) + math.radians(10.0) * w
        elbow = math.radians(32.0) + math.radians(18.0) * w
        return swing, elbow

    def foot_pitch(self, side, p):
        return 0.0

    def foot_turn(self, t, side):
        return FOOT_TURN * self.lift_weight(t) if side == "R" else 0.0

    def toe_follow(self, t, side):
        return self.lift_weight(t) if side == "R" else 0.0

    def planted(self, t, side):
        if side == "L":
            return True
        return t <= STAND_LIFT or t >= STAND_SET

    def swing_smoothing(self, t, side):
        return 0.0

    def clear(self, t, side, ankle):
        ball = ankle - self.body.ankle_from_ball[side]
        sink = self.body.ball_height - ball.z
        return ankle + Vector((0.0, 0.0, sink)) if sink > 0.0 else ankle

    def ankle(self, t, side):
        base_ball = Vector((run.SIDES[side] * STAND_WIDTH, -0.02 if side == "R" else 0.0, self.body.ball_height))
        base_ankle = base_ball + self.body.ankle_from_ball[side]
        if side == "L" or self.planted(t, side):
            return base_ankle, True
        w = self.lift_weight(t)
        hip = self.hip(t, side)
        standing = self.body.ball_height + self.body.ankle_from_ball[side].z
        ahead = run.lerp(TOUCH_AHEAD, CUSHION_TO, self.cushion(t))
        target = Vector((run.SIDES[side] * TOUCH_WIDTH, hip.y - ahead, standing + TOUCH_LIFT))
        return self.clear(t, side, base_ankle.lerp(target, w)), False

    def leg_angles(self, hip, ankle):
        forward = -(ankle.y - hip.y)
        down = hip.z - ankle.z
        reach = math.hypot(forward, down)
        a, b = self.body.thigh, self.body.shin
        reach = min(reach, a + b - 1e-6)
        knee = math.pi - math.acos(max(-1.0, min(1.0, (a * a + b * b - reach * reach) / (2 * a * b))))
        theta = math.atan2(forward, down) + math.asin(max(-1.0, min(1.0, b * math.sin(knee) / reach)))
        return theta, knee

    def knee_pole(self, t, side, ankle):
        hip = self.hip(t, side)
        pole = (hip + ankle) / 2.0 + Vector((run.SIDES[side] * 0.06, -0.8, 0.0))
        w = self.lift_weight(t) if side == "R" else 0.0
        return pole + Vector((run.SIDES[side] * KNEE_OUT * w, 0.8 * KNEE_FORWARD_LOST * w, 0.0))


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    glb, out_dir = pathlib.Path(argv[0]), pathlib.Path(argv[1])
    render_dir = pathlib.Path(argv[argv.index("--render") + 1]) if "--render" in argv else None
    out_dir.mkdir(parents=True, exist_ok=True)
    summary = []
    specs = [
        ("receive_00", 0.0, 1, lambda body: StandReceiveGait(body),
         "FootballEngine authored: standing reception at 0.0 m/s, inside of the right foot, Blender IK (author_receive.py)"),
        ("receive_15", WALK_SPEED, CYCLES, lambda body: WalkReceiveGait(body, WALK_SPEED),
         f"FootballEngine authored: walking reception at {WALK_SPEED} m/s, inside of the right foot, Blender IK (author_receive.py)"),
    ] + [
        (f"receive_{int(round(speed * 10)):02d}", speed, CYCLES, (lambda s: lambda body: ReceiveGait(body, s))(speed),
         f"FootballEngine authored: reception in stride at {speed} m/s, inside of the right foot, Blender IK (author_receive.py)")
        for speed in SPEEDS
    ]
    for name, speed, cycles, make_gait, source in specs:
        armature, gait, last, baked, quality = run.author_clip(glb, make_gait, cycles)
        touch = int(round(gait.touch * run.RATE))
        # Where the inside of the foot is at the touch, relative to the pelvis, as a check on the plan.
        foot = Vector(baked[touch]["positions"]["foot.R"]) - Vector(baked[touch]["positions"]["pelvis"])
        stats = {
            "name": name,
            "speed": speed,
            "authoredSpeed": round(gait.speed, 4),
            "period": round(gait.period, 4),
            "touchFrame": touch,
            "touchAnkleFromPelvis": [round(v, 3) for v in foot],
            **quality,
        }
        summary.append(stats)
        print("AUTHORED", json.dumps(stats))
        (out_dir / f"{name}.json").write_text(json.dumps({
            "name": name,
            "speed": speed,
            "rateHz": run.RATE,
            "family": "receive",
            "source": source,
            "frames": [
                {"rotations": f["rotations"], "pelvis": [round(v, 6) for v in f["positions"]["pelvis"]],
                 "contacts": [gait.planted(i / run.RATE, side) for side in run.SIDES],
                 "touches": [False, i == touch]}
                for i, f in enumerate(baked)
            ],
        }))
        if render_dir is not None:
            render_dir.mkdir(parents=True, exist_ok=True)
            frames = [touch + int(round(k * run.RATE * 0.05)) for k in range(-6, 6)]
            run.render_strip(armature, frames, render_dir / name)
            bpy.ops.wm.save_as_mainfile(filepath=str(render_dir / f"{name}.blend"))
    (out_dir / "receive-summary.json").write_text(json.dumps(summary, indent=1) + "\n")


if __name__ == "__main__":
    main()
