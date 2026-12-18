"""Author goalkeeper ready, defensive jockeying, and aerial header clips on the player rig in Blender.

    blender -b --factory-startup --python author_actions.py -- <player.glb> <out-dir>
"""

import json
import math
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from mathutils import Vector  # noqa: E402
import author_run as run  # noqa: E402


def ease(x):
    x = min(1.0, max(0.0, x))
    return 3.0 * x * x - 2.0 * x * x * x


class KeeperReadyGait:
    """Athletic goalkeeper ready crouch: wide stance, bent knees, chest pitched forward, hands up in front."""

    def __init__(self, body):
        self.body = body
        self.speed = 0.0
        self.period = 2.0

    def phase(self, t, side="L"):
        return (t / self.period) % 1.0

    def sway(self, t):
        return math.sin(2.0 * math.pi * t / self.period)

    def pelvis_rotation(self, t):
        return run.rot_x(math.radians(10.0)) @ run.rot_y(math.radians(2.0) * self.sway(t))

    def pelvis_position(self, t):
        hip_offset = self.body.head["pelvis"].z - self.body.head["thigh.L"].z
        # Athletic ready crouch: ~10 cm lower than upright standing.
        return Vector((0.03 * self.sway(t), 0.0, 0.77 + hip_offset - 0.01 * abs(self.sway(t))))

    def hip(self, t, side):
        offset = self.body.head[f"thigh.{side}"] - self.body.head["pelvis"]
        return self.pelvis_position(t) + self.pelvis_rotation(t) @ offset

    def chest_rotation(self, t, share):
        return run.rot_x(math.radians(16.0) * share)

    def head_rotation(self, t):
        # Eyes level on the play despite forward chest lean.
        return run.rot_x(-math.radians(14.0))

    def arm_abduction(self, t, side):
        return math.radians(24.0)

    def arm_swing(self, t, side):
        # Hands up and forward ready to parry or catch.
        return math.radians(42.0), math.radians(78.0)

    def foot_pitch(self, side, p):
        return 0.0

    def foot_turn(self, t, side):
        return math.radians(10.0) if side == "R" else -math.radians(10.0)

    def toe_follow(self, t, side):
        return 0.0

    def planted(self, t, side):
        return True

    def swing_smoothing(self, t, side):
        return 0.0

    def clear(self, t, side, ankle):
        return ankle

    def ankle(self, t, side):
        base_ball = Vector((run.SIDES[side] * 0.21, -0.02, self.body.ball_height))
        return base_ball + self.body.ankle_from_ball[side], True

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
        return (hip + ankle) / 2.0 + Vector((run.SIDES[side] * 0.14, -0.8, 0.0))


class JockeyGait(run.Gait):
    """Low-CG side-on defensive jockeying shuffle."""

    def __init__(self, body, speed=2.0):
        super().__init__(body, speed)
        self.base_width = 0.16

    def pelvis_rotation(self, t):
        # Side-on defensive stance (~22 deg yaw) with athletic forward tilt.
        return super().pelvis_rotation(t) @ run.rot_z(math.radians(22.0)) @ run.rot_x(math.radians(6.0))

    def pelvis_position(self, t):
        p = super().pelvis_position(t)
        return Vector((p.x, p.y, p.z - 0.055))

    def chest_rotation(self, t, share):
        return super().chest_rotation(t, share) @ run.rot_x(math.radians(8.0) * share)

    def arm_abduction(self, t, side):
        return math.radians(22.0)


class HeaderGait(run.Gait):
    """Run in stride with an athletic aerial header jump, chest arch, forward snap, and cushioned landing."""

    def __init__(self, body, speed=3.5):
        super().__init__(body, speed)
        self.jump_start = 2.1 * self.period
        self.takeoff = 2.35 * self.period
        self.peak = 2.60 * self.period
        self.land = 2.85 * self.period
        self.settle = 3.15 * self.period

    def jump_arc(self, t):
        if t <= self.takeoff or t >= self.land:
            return 0.0
        u = (t - self.takeoff) / (self.land - self.takeoff)
        return 4.0 * u * (1.0 - u)

    def air_weight(self, t):
        if t <= self.jump_start or t >= self.settle:
            return 0.0
        if t < self.takeoff:
            return ease((t - self.jump_start) / (self.takeoff - self.jump_start))
        if t <= self.land:
            return 1.0
        return 1.0 - ease((t - self.land) / (self.settle - self.land))

    def snap(self, t):
        # Negative = arch back before peak; positive = snap chest forward into the ball at peak.
        if t < self.takeoff or t > self.settle:
            return 0.0
        if t < self.peak:
            return -ease((t - self.takeoff) / (self.peak - self.takeoff))
        if t < self.land:
            return -1.0 + 2.2 * ease((t - self.peak) / (self.land - self.peak))
        return 1.2 * (1.0 - ease((t - self.land) / (self.settle - self.land)))

    def pelvis_position(self, t):
        p = super().pelvis_position(t)
        dip = 0.0
        if self.jump_start < t < self.takeoff:
            dip = 0.06 * math.sin(math.pi * (t - self.jump_start) / (self.takeoff - self.jump_start))
        elif self.land < t < self.settle:
            dip = 0.05 * math.sin(math.pi * (t - self.land) / (self.settle - self.land))
        lift = 0.36 * self.jump_arc(t)
        return Vector((p.x, p.y, p.z + lift - dip))

    def chest_rotation(self, t, share):
        return super().chest_rotation(t, share) @ run.rot_x(math.radians(18.0) * self.snap(t) * share)

    def arm_abduction(self, t, side):
        return math.radians(10.0) + math.radians(28.0) * self.air_weight(t)

    def planted(self, t, side):
        if self.takeoff <= t <= self.land:
            return False
        return super().planted(t, side)

    def ankle(self, t, side):
        a, p = super().ankle(t, side)
        arc = self.jump_arc(t)
        if arc > 0.0:
            return Vector((a.x, a.y, a.z + 0.30 * arc)), False
        return a, p


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    glb, out_dir = pathlib.Path(argv[0]), pathlib.Path(argv[1])
    out_dir.mkdir(parents=True, exist_ok=True)
    specs = [
        ("keeper_00", 0.0, 1, "goalkeeper", lambda body: KeeperReadyGait(body),
         "FootballEngine authored: goalkeeper ready crouch at 0.0 m/s, Blender IK (author_actions.py)"),
        ("jockey_20", 2.0, 4, "footwork", lambda body: JockeyGait(body, 2.0),
         "FootballEngine authored: defensive jockeying at 2.0 m/s, Blender IK (author_actions.py)"),
        ("header_35", 3.5, 4, "locomotion", lambda body: HeaderGait(body, 3.5),
         "FootballEngine authored: aerial header approach and jump at 3.5 m/s, Blender IK (author_actions.py)"),
    ]
    summary = []
    for name, speed, cycles, family, make_gait, source in specs:
        _, gait, _, baked, quality = run.author_clip(glb, make_gait, cycles)
        stats = {"name": name, "family": family, "speed": speed, **quality}
        summary.append(stats)
        print("AUTHORED", json.dumps(stats))
        (out_dir / f"{name}.json").write_text(json.dumps({
            "name": name,
            "speed": speed,
            "rateHz": run.RATE,
            "family": family,
            "source": source,
            "frames": [
                {"rotations": f["rotations"], "pelvis": [round(v, 6) for v in f["positions"]["pelvis"]],
                 "contacts": [gait.planted(i / run.RATE, side) for side in run.SIDES],
                 "touches": [False, False]}
                for i, f in enumerate(baked)
            ],
        }))
    (out_dir / "actions-summary.json").write_text(json.dumps(summary, indent=1) + "\n")


if __name__ == "__main__":
    main()
