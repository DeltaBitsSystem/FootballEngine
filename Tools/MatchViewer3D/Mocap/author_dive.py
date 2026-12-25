"""Author original goalkeeper dives to his right as keyed poses on a ballistic body (posing.py). No Blender needed.

    python3 author_dive.py <player.glb> <out-dir>

A dive is planned back from the instant the gloves are on the ball: from the pose at full stretch the hips' place
follows, from that the push-off a fifth of a second earlier and the fall after it. Then:

- a step out with the near foot loads that leg, and it drives him off the ground while the far knee comes through;
- he turns his chest to the field and lands along his side, forearm, ribs, hip and thigh in turn, never flat on his front;
- he slides a little, draws his knees in, props himself on the near arm, comes up through one knee and is ready again.

One clip for each distance and height of the ball; the matcher mirrors them for the other side.
"""

import sys

import numpy as np

from posing import RATE, Flight, Plant, Poser, write

SET_OFF = -0.6
# Where the gloves meet the ball: metres to his right of where he set off, and above the grass.
REACHES = {9: 0.9, 15: 1.5, 21: 2.1, 27: 2.7}
HEIGHTS = {"low": 0.22, "knee": 0.6, "mid": 1.0, "chest": 1.45, "high": 1.95, "top": 2.35}
# How far over (degrees) he is at full stretch, nearest ball first: he lies out for the far and the low ones.
OVER = {"low": (72, 82, 88, 91), "knee": (62, 74, 82, 87), "mid": (46, 60, 72, 81), "chest": (32, 48, 60, 71),
        "high": (18, 34, 48, 59), "top": (12, 26, 40, 50)}
# Height of the hips as the foot leaves the ground.
PUSH = {"low": 0.50, "knee": 0.60, "mid": 0.72, "chest": 0.80, "high": 0.86, "top": 0.88}
LYING = 0.17

READY = {"hips": (0, 0, 24), "chest": (0, 0, 14), "head": (0, 0, -24),
         "arm.L": (34, 24, 58, 0), "arm.R": (34, 24, 58, 0), "leg.L": (50, 12, 62, 0), "leg.R": (50, 12, 62, 0)}


def stretch(height, over):
    """At the ball: one long line from the push-off foot to the gloves, the far knee still up."""
    high = height in ("chest", "high", "top")
    return {"hips": (0, over, -4), "chest": (6, 10 if high else 4, -4), "head": (0, -16, 0),
            "arm.R": (172 if high else 160, 14, 8, 0), "arm.L": (176 if high else 150, -14, 14, 0),
            "leg.R": (-8, 4, 10, 45), "leg.L": (42 if high else 28, 8, 62 if high else 44, 25)}


def dive(poser, height, reach):
    metres, over = REACHES[reach], OVER[height][list(REACHES).index(reach)]
    ball = np.array([-metres, HEIGHTS[height], 0.22])
    # A low ball near him is smothered: he goes over flatter until his gloves come down to it.
    while True:
        full = stretch(height, over)
        since = poser.body(full)
        at_rest = poser.places(since, np.zeros(3))
        gloves = 0.5 * (at_rest[poser.index["middle_01.L"]] + at_rest[poser.index["middle_01.R"]])
        hips = ball - gloves
        if over >= 91 or (hips[1] >= 0.2 and poser.depth(poser.places(since, hips)) >= 0.0):
            break
        over += 1
    hips[1] = max(hips[1], 0.2)

    leaves = -0.22 if metres > 1.5 else -0.16
    push = np.array([0.40 * hips[0], PUSH[height], 0.4 * hips[2]])
    speed = (hips[0] - push[0]) / -leaves

    def passes(lands):
        u = -leaves / (lands - leaves)
        return push[1] + (LYING - push[1]) * u + 0.5 * 9.81 * -leaves * lands

    # He is down when gravity says so; a ball too low to fly for finds him already landing.
    lands = 0.04
    while passes(lands) < hips[1] and lands < 0.6:
        lands += 0.002
    push[1] += (hips[1] - passes(lands)) * (lands - leaves) / lands if lands > 0.05 else 0.0
    down = hips[0] + speed * lands
    settled = down + 0.10 * speed
    foot = min(-0.20, push[0] + 0.30)
    up = settled + 0.38

    turned = max(over, 82)
    keys = [
        (SET_OFF, {"at": (0, 0.80, 0), **READY}),
        (-0.44, {"at": (0.18 * push[0], 0.74, 0.02), "hips": (0, 6, 30), "chest": (-4, 4, 16), "head": (0, 0, -26),
                 "arm.R": (20, 30, 52, 0), "arm.L": (10, 30, 48, 0), "leg.L": (54, 14, 72, 0), "leg.R": (46, 24, 52, 0)}),
        (leaves - 0.10, {"at": (0.72 * push[0], 0.5 * (push[1] + 0.68), 0.05), "hips": (0, 0.30 * over, 24),
                         "chest": (-4, 8, 10), "head": (-4, 0, -14), "arm.R": (52, 44, 44, 0), "arm.L": (58, 16, 40, 0),
                         "leg.L": (24, 4, 40, 20), "leg.R": (48, 10, 66, 0)}),
        (leaves, {"at": push, "hips": (0, 0.62 * over, 8), "chest": (0, 10, 2), "head": (-2, -6, -6),
                  "arm.R": (112, 34, 26, 0), "arm.L": (118, -2, 26, 0), "leg.L": (62, 6, 82, 25), "leg.R": (4, 4, 14, 35)}),
        (0.0, {"at": hips, **full}),
        (lands, {"at": (down, LYING, hips[2]), "hips": (4, turned, 2), "chest": (8, 6, 6), "head": (0, -20, 8),
                 "arm.R": (158, 10, 22, 0), "arm.L": (138, -14, 34, 0), "leg.R": (2, 2, 18, 40), "leg.L": (36, 6, 52, 30)}),
        (lands + 0.16, {"at": (down + 0.07 * speed, LYING, hips[2]), "hips": (8, 92, 10), "chest": (10, -4, 14),
                        "head": (-6, -16, 10), "arm.R": (120, 4, 62, 0), "arm.L": (96, -10, 70, 0),
                        "leg.R": (26, 2, 48, 30), "leg.L": (54, 4, 78, 20)}),
        (lands + 0.46, {"at": (settled, LYING, hips[2]), "hips": (6, 90, 14), "chest": (6, -10, 14), "head": (0, -24, 0),
                        "arm.R": (92, 6, 80, 0), "arm.L": (78, -6, 74, 0), "leg.R": (38, 2, 66, 25), "leg.L": (62, 6, 88, 15)}),
        (lands + 0.76, {"at": (settled + 0.06, 0.20, hips[2]), "hips": (4, 58, 20), "chest": (2, -26, 12), "head": (0, -18, -10),
                        "arm.R": (34, 34, 26, 0), "arm.L": (52, 6, 52, 0), "leg.R": (56, 4, 100, 30), "leg.L": (78, 14, 96, 5)}),
        (lands + 1.06, {"at": (settled + 0.26, 0.50, hips[2]), "hips": (2, 16, 26), "chest": (0, -8, 16), "head": (0, 0, -26),
                        "arm.R": (30, 26, 30, 0), "arm.L": (42, 16, 60, 0), "leg.R": (18, 4, 104, 40), "leg.L": (92, 14, 96, 0)}),
        (lands + 1.34, {"at": (up, 0.70, hips[2]), "hips": (0, 4, 34), "chest": (0, 0, 16), "head": (0, 0, -30),
                        "arm.R": (30, 22, 48, 0), "arm.L": (36, 20, 58, 0), "leg.R": (60, 12, 84, 0), "leg.L": (72, 12, 88, 0)}),
        (lands + 1.62, {"at": (up, 0.80, hips[2]), **READY}),
    ]
    plants = [
        Plant("L", SET_OFF - 1, -0.36, 0.24, 0.02, 8, 30),
        Plant("R", SET_OFF - 1, -0.52, -0.24, 0.02, -8, 15),
        Plant("R", -0.40, leaves, foot, 0.08, -28, 42),
        Plant("L", lands + 0.92, lands + 9, up + 0.24, hips[2] + 0.06, 8),
        Plant("R", lands + 1.26, lands + 9, up - 0.24, hips[2] + 0.02, -8),
    ]
    seconds = round((lands + 1.62 - SET_OFF) * RATE) / RATE
    frames = poser.clip(keys, seconds, [Flight(leaves, lands)], plants, [(lands, lands + 0.90)])
    return frames, lands


def main():
    poser, out = Poser(sys.argv[1]), sys.argv[2]
    touch = round(-SET_OFF * RATE)
    for height in HEIGHTS:
        for reach in REACHES:
            frames, lands = dive(poser, height, reach)
            since, hips, _ = frames[touch]
            places = poser.places(since, hips)
            gloves = 0.5 * (places[poser.index["middle_01.L"]] + places[poser.index["middle_01.R"]])
            print(f"dive{height}_{reach:02d}", "gloves", gloves.round(2), "down after", round(lands, 2), "s,", len(frames), "frames")
            write(out, f"dive{height}_{reach:02d}", "dive", f"goalkeeper's dive to a ball {REACHES[reach]} m to his right and "
                  f"{HEIGHTS[height]} m up (author_dive.py)", frames, (touch, "R"))


if __name__ == "__main__":
    main()
