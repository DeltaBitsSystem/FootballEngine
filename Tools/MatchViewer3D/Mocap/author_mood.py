"""Author original gestures of joy and grief for after a goal: trunk, head and arms, worn over whatever the legs do.

    python3 author_mood.py <player.glb> <out-dir>

Each clip is a loop: every movement in it is a whole number of cycles, so its last frame runs into its first. The viewer
takes only the joints above the hips and turns it up and down over the captured run, walk or stand.
A hand that goes to a place (hips, head, face, another man's shoulder) is given as that place and solved for once.
"""

import math
import sys

import numpy as np

from posing import RATE, Poser, write

STAND = {"at": (0, 0.915, 0), "hips": (0, 0, 0), "chest": (0, 0, 0), "head": (0, 0, 0), "leg.L": (0, 4, 0, 0), "leg.R": (0, 4, 0, 0)}
TAU = 2.0 * math.pi


class Hands:
    """The arm angles that bring a wrist to a place with the elbow near another, on an upright man (metres, x to his left)."""

    def __init__(self, poser):
        self.poser = poser

    def at(self, wrist, elbow):
        i, best = self.poser.index, None
        wrist, elbow = np.array(wrist, float), np.array(elbow, float)

        def off(v):
            arm = (v[0], v[1], v[2], v[3])
            places = self.poser.places(self.poser.body({**STAND, "arm.L": arm, "arm.R": arm}), np.array(STAND["at"]))
            miss = np.linalg.norm(places[i["hand.L"]] - wrist) + 0.35 * np.linalg.norm(places[i["forearm.L"]] - elbow)
            return miss + 0.002 * max(0.0, -v[2]) + 0.002 * max(0.0, v[2] - 150)

        for start in ((30, 20, 90, 0), (100, 40, 100, 0), (-20, 40, 90, 60), (150, 20, 60, 0), (60, 60, 90, -60)):
            v, step = np.array(start, float), 24.0
            now = off(v)
            while step > 0.4:
                moved = False
                for k in range(4):
                    for d in (step, -step):
                        t = v.copy()
                        t[k] += d
                        if (o := off(t)) < now:
                            v, now, moved = t, o, True
                if not moved:
                    step *= 0.5
            if best is None or now < best[0]:
                best = (now, v)
        return best[1]


def moods(hands):
    s = lambda u, n=1, p=0.0: math.sin(TAU * (n * u + p))
    beat = lambda u, n=1, p=0.0: 0.5 - 0.5 * math.cos(TAU * (n * u + p))
    mix = lambda a, b, w: np.asarray(a) * (1 - w) + np.asarray(b) * w

    crown = hands.at((0.11, 1.75, 0.03), (0.38, 1.64, 0.10))
    face = hands.at((0.09, 1.56, 0.20), (0.22, 1.27, 0.26))
    hip = hands.at((0.21, 1.03, 0.02), (0.42, 1.17, -0.12))
    reach, pat = hands.at((0.17, 1.44, 0.50), (0.27, 1.32, 0.26)), hands.at((0.17, 1.51, 0.47), (0.29, 1.36, 0.24))
    fist_low = hands.at((0.24, 1.06, 0.26), (0.33, 1.13, 0.00))
    fist_up, fist_down = hands.at((0.24, 1.50, 0.30), (0.32, 1.24, 0.14)), hands.at((0.22, 1.16, 0.30), (0.33, 1.13, 0.02))
    clap, apart = hands.at((0.06, 1.86, 0.26), (0.26, 1.66, 0.22)), hands.at((0.26, 1.82, 0.22), (0.36, 1.60, 0.14))

    def wide(u):
        """Arms out like wings, banking from side to side."""
        return {"chest": (6 * s(u), 7 * s(u, 1, 0.1), -6), "head": (-4 * s(u), -3 * s(u), -10),
                "arm.L": (8, 82 + 9 * s(u), 12, 0), "arm.R": (8, 82 - 9 * s(u), 12, 0)}

    def point(u):
        """One arm up to the stand, shaken; the other swings."""
        return {"chest": (-8, 4 + 2 * s(u, 2), -5), "head": (8, -4, -14 + 3 * s(u, 2)),
                "arm.R": (150 + 9 * s(u, 2), 20 + 4 * s(u), 24 + 12 * beat(u, 2), 0), "arm.L": (6 + 24 * s(u, 2), 14, 74, 0)}

    def pump(u):
        """Both fists driven down from the shoulders, once hard and once less, with a shout."""
        w = beat(u, 2) * (0.75 + 0.25 * s(u, 1, 0.25))
        return {"chest": (3 * s(u), 0, 10 * w - 4), "head": (0, 0, -12 + 8 * w),
                "arm.L": mix(fist_up, fist_down, w), "arm.R": mix(fist_up, fist_down, min(1.0, 0.92 * w + 0.04))}

    def sky(u):
        """Both arms to the sky, head back, rocking."""
        return {"chest": (4 * s(u), 3 * s(u, 1, 0.2), -12), "head": (0, 2 * s(u), -20),
                "arm.L": (158 + 6 * s(u, 2), 28 + 5 * s(u), 16, 0), "arm.R": (160 + 6 * s(u, 2, 0.12), 26 - 5 * s(u), 20, 0)}

    def applaud(u):
        """Hands clapped above the head towards the stand, four to the loop."""
        w = beat(u, 4)
        return {"chest": (12 * s(u), 0, -5), "head": (14 * s(u), 0, -12), "arm.L": mix(clap, apart, w), "arm.R": mix(clap, apart, w)}

    def shoulder(u):
        """A hand on the scorer's shoulder, patting it, the other fist shaken low."""
        return {"chest": (-14 + 4 * s(u), 3 * s(u, 1, 0.25), 8), "head": (10 + 3 * s(u), 4, 2),
                "arm.L": mix(reach, pat, beat(u, 4)), "arm.R": mix(fist_low, fist_down, beat(u, 4, 0.3))}

    def hands_on_head(u):
        """Hands on the crown, elbows out, staring; the breath goes out of him."""
        return {"chest": (3 * s(u), 1.5 * s(u, 1, 0.3), -2 + 3 * s(u, 2)), "head": (8 * s(u, 1, 0.15), 0, 8 + 3 * s(u)),
                "arm.L": crown + np.array([0, 3 * s(u), 0, 0]), "arm.R": crown + np.array([0, 3 * s(u, 1, 0.1), 0, 0])}

    def hands_on_hips(u):
        """Hands on hips, looking at the grass, shaking his head now and then."""
        return {"chest": (2 * s(u), 2 * s(u, 1, 0.2), 9 + 2 * s(u, 2)), "head": (9 * s(u, 3) * beat(u), 0, 20 + 3 * s(u)),
                "arm.L": hip, "arm.R": hip + np.array([2, 0, 0, 0])}

    def slumped(u):
        """Shoulders gone, arms hanging, chin down."""
        return {"chest": (2 * s(u), 3 * s(u), 12 + 2 * s(u, 2)), "head": (6 * s(u, 1, 0.2), 0, 20),
                "arm.L": (12 + 2 * s(u), 5, 12, 10), "arm.R": (13 - 2 * s(u), 5, 16, 10)}

    def protest(u):
        """Palms out low and wide: how was he left alone?"""
        w = 0.6 + 0.4 * s(u, 2)
        return {"chest": (12 * s(u), 0, 4), "head": (16 * s(u, 1, 0.08), 0, -2 + 4 * s(u, 2)),
                "arm.L": (16 + 10 * w, 20 + 9 * w, 62 - 14 * w, -50), "arm.R": (14 + 9 * w, 18 + 10 * w, 66 - 14 * w, -50)}

    def hands_on_face(u):
        """Face in his hands, bent over."""
        return {"chest": (2 * s(u), 2 * s(u, 1, 0.3), 18 + 3 * s(u)), "head": (3 * s(u, 2), 0, 14), "arm.L": face, "arm.R": face + np.array([0, 0, 2, 0])}

    return (("cheer_01", 2.0, wide), ("cheer_02", 1.6, point), ("cheer_03", 1.6, pump), ("cheer_04", 2.4, sky),
            ("cheer_05", 2.0, applaud), ("cheer_06", 2.4, shoulder), ("lament_01", 5.0, hands_on_head), ("lament_02", 6.0, hands_on_hips),
            ("lament_03", 6.0, slumped), ("lament_04", 3.6, protest), ("lament_05", 5.0, hands_on_face))


def main():
    poser, out = Poser(sys.argv[1]), sys.argv[2]
    for name, seconds, gesture in moods(Hands(poser)):
        count = round(seconds * RATE)
        frames = [(poser.body({**STAND, **gesture(f / count)}), np.array(STAND["at"]), [True, True]) for f in range(count + 1)]
        write(out, name, "mood", f"{gesture.__doc__.strip()} (author_mood.py)", frames)
        print(name, len(frames), "frames")


if __name__ == "__main__":
    main()
