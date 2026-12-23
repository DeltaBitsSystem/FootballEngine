"""Scores the tables `StadiumRendererProbe --motion-audit` writes: how often joints jump, how far planted feet slide,
how the body leans with its acceleration and how often a player looks away from the ball.

Usage: motion_audit_report.py <audit folder> [<audit folder> ...] [--worst N]
"""

import argparse
import collections
import csv
import pathlib

import numpy as np

RATE = 60.0
GRAVITY = 9.81
GAITS = ["standing", "walking", "jogging", "running", "sprinting"]
GAIT_EDGES = [0.3, 2.0, 4.0, 6.0]
# m/s2 left between one frame and the next beyond which a joint is seen to jump.
JUMP = 400.0
# m: a sole this close to the grass carries weight.
SOLE_ON_GRASS = 0.005
# m/s: a planted point slower than this looks still.
STILL = 0.25
# rad: this far off the ball the head is looking at something else.
GLANCE = 0.78


def actors(folder):
    rows = collections.defaultdict(list)
    with open(pathlib.Path(folder) / "poses.csv", newline="") as source:
        for row in csv.DictReader(source):
            rows[row["actor"]].append(row)
    return rows


class Score:
    def __init__(self):
        gaits = len(GAITS)
        self.poses = self.missing = self.jumps = 0
        self.jump_kinds = collections.Counter()
        self.jump_joints = collections.Counter()
        self.worst = []
        self.seconds = np.zeros(gaits)
        self.travel = np.zeros(gaits)
        self.slide = np.zeros(gaits)
        self.planted = np.zeros(gaits)
        self.still = np.zeros(gaits)
        self.lean = [[] for _ in range(gaits)]
        self.glances = 0
        self.watched = 0.0

    def add(self, folder, actor, rows):
        def column(name):
            return np.array([float(row[name] or 0) for row in rows])

        gait = np.searchsorted(GAIT_EDGES, column("speed"), side="right")
        body = column("body") >= 0
        busy = body | (column("taskL") >= 0) | (column("taskR") >= 0)
        free = ~busy
        lean_along, lean_across = column("leanAlong"), column("leanAcross")
        self.poses += len(rows)
        self.missing += int(np.isnan(lean_along).sum())

        jerk = np.nan_to_num(column("worst"))
        for index in np.where(jerk > JUMP)[0]:
            row = rows[index]
            kind = "body" if body[index] else "touch" if busy[index] else GAITS[gait[index]]
            self.jumps += 1
            self.jump_kinds[kind] += 1
            self.jump_joints[row["joint"]] += 1
            self.worst.append((float(jerk[index]), str(folder), actor, row["t"], kind, row["joint"], row["clip"]))

        steady = free[1:] & free[:-1]
        travelled = np.hypot(np.diff(column("px")), np.diff(column("pz")))
        for index in range(len(GAITS)):
            here = (gait == index) & free
            self.seconds[index] += here.sum() / RATE
            self.travel[index] += travelled[(gait[1:] == index) & steady].sum()
            sound = here & ~np.isnan(lean_along)
            self.lean[index].append(
                np.stack(
                    [column("along")[sound] / GRAVITY, lean_along[sound],
                     column("across")[sound] / GRAVITY, lean_across[sound]], 1))

        for side in "LR":
            for point, other in (("heel", "ball"), ("ball", "heel")):
                height = column(f"{point}{side}y")
                low = (height < SOLE_ON_GRASS) & (height <= column(f"{other}{side}y") + 1e-4)
                planted = low[1:] & low[:-1] & steady
                moved = np.nan_to_num(np.hypot(np.diff(column(f"{point}{side}x")), np.diff(column(f"{point}{side}z"))))
                for index in range(len(GAITS)):
                    chosen = moved[planted & (gait[1:] == index)]
                    self.slide[index] += chosen.sum()
                    self.planted[index] += len(chosen)
                    self.still[index] += (chosen * RATE < STILL).sum()

        ball = column("ballYaw")
        ahead = np.abs(ball) < 1.0
        apart = np.abs((np.nan_to_num(column("headYaw")) - ball + np.pi) % (2 * np.pi) - np.pi)
        away = (apart > GLANCE) & ahead
        self.glances += int((away[1:] & ~away[:-1]).sum())
        self.watched += ahead.sum() / RATE

    def show(self, worst):
        print(f"{self.poses} poses, {self.missing} without a number")
        print(f"joint jumps per thousand poses: {1000 * self.jumps / max(self.poses, 1):.2f}  {dict(self.jump_kinds)}")
        print(f"  most often: {self.jump_joints.most_common(5)}")
        print(f"looks away from the ball per minute: {60 * self.glances / max(self.watched, 1e-6):.1f}")
        print(f"{'':10}{'seconds':>8}{'still':>8}{'slide':>12}{'lean along':>14}{'lean across':>14}")
        for index, name in enumerate(GAITS):
            lean = np.concatenate(self.lean[index]) if self.lean[index] else np.zeros((0, 4))
            if len(lean) < 2:
                continue
            still = 100 * self.still[index] / max(self.planted[index], 1)
            slide = 100 * self.slide[index] / max(self.travel[index], 1e-6)
            along = np.polyfit(lean[:, 0], lean[:, 1], 1)[0]
            across = np.polyfit(lean[:, 2], lean[:, 3], 1)[0]
            print(f"{name:10}{self.seconds[index]:8.0f}{still:7.0f}%{slide:8.1f} cm/m{along:10.2f} rad/g{across:10.2f} rad/g")
        for entry in sorted(self.worst, reverse=True)[:worst]:
            print("  ", *entry)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folders", nargs="+")
    parser.add_argument("--worst", type=int, default=0, help="also list the N largest jumps")
    options = parser.parse_args()
    score = Score()
    for folder in options.folders:
        for actor, rows in actors(folder).items():
            score.add(folder, actor, rows)
    score.show(options.worst)


if __name__ == "__main__":
    main()
