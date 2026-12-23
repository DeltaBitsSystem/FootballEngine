"""Author the aerial header clip on the player rig in Blender.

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
