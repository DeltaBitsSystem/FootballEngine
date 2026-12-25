"""Author original falls as keyed poses on a solid pitch (posing.py): tripped forward, knocked to the side, sat down.

    python3 author_fall.py <player.glb> <out-dir>

A clip starts at the knock. Two frames are marked: the one his body is down at (left), which the viewer brings onto
Core's, and the one he starts to get up at (right), where it holds him for as long as Core keeps him down.
The clips fall to his right where they fall to a side; the matcher mirrors them.
"""

import sys

from posing import RATE, Plant, Poser, write

DOWN, RISE, UP = 0.45, 0.95, 3.05
STAND = {"hips": (0, 0, 6), "chest": (0, 0, 4), "head": (0, 0, -6),
         "arm.L": (4, 12, 24, 0), "arm.R": (4, 12, 24, 0), "leg.L": (10, 5, 18, 0), "leg.R": (10, 5, 18, 0)}


def r(seconds):
    return RISE + seconds


def stood(x, z, front):
    """From one knee to his feet, tired: a hand on the front thigh, the hips up first, then the back, the head last.
    He ends as a man about to walk does, one foot ahead, knees and back still a little bent."""
    back = "L" if front == "R" else "R"
    lean = 1 if front == "R" else -1
    over = -0.03 * lean

    def pose(at, hips, chest, head, near, far, ahead, behind):
        return {"at": at, "hips": hips, "chest": chest, "head": head,
                f"arm.{front}": near, f"arm.{back}": far, f"leg.{front}": ahead, f"leg.{back}": behind}

    return [
        (r(1.16), pose((x + over, 0.47, z - 0.02), (4 * lean, 3 * lean, 46), (6 * lean, 0, 20), (0, 0, -22),
                       (44, 6, 40, 0), (62, 12, 10, 0), (106, 8, 108, 0), (42, 6, 74, 10))),
        (r(1.42), pose((x + over, 0.60, z + 0.06), (5 * lean, 4 * lean, 50), (5 * lean, 0, 22), (0, 0, -20),
                       (38, 4, 26, 0), (38, 16, 30, 0), (92, 7, 86, 0), (40, 6, 46, 5))),
        (r(1.66), pose((x + over, 0.765, z + 0.10), (4 * lean, 3 * lean, 40), (3 * lean, 0, 22), (0, 0, -10),
                       (30, 4, 14, 0), (18, 14, 34, 0), (60, 6, 52, 0), (22, 5, 34, 5))),
        (r(1.88), pose((x + over, 0.855, z + 0.10), (3 * lean, 2 * lean, 21), (1 * lean, 0, 17), (0, 0, -4),
                       (22, 10, 34, 0), (4, 12, 28, 0), (36, 5, 32, 0), (2, 5, 26, 8))),
        (UP, pose((x + over, 0.89, z + 0.09), (2 * lean, 1 * lean, 10), (0, 0, 9), (0, 0, -8),
                  (8, 11, 26, 0), (0, 12, 22, 0), (24, 5, 22, 0), (-2, 5, 18, 5))),
    ]


def ahead():
    """His feet are taken from behind him: he throws his hands out, lands on them and his chest, and slides."""
    return [
        (0.0, {"at": (0, 0.90, 0), **STAND}),
        (0.13, {"at": (0, 0.80, 0.20), "hips": (0, 2, 26), "chest": (6, 0, 8), "head": (0, 0, -24),
                "arm.L": (48, 30, 40, 0), "arm.R": (30, 34, 46, 0), "leg.L": (34, 6, 58, 15), "leg.R": (4, 5, 62, 35)}),
        (0.29, {"at": (0, 0.47, 0.46), "hips": (4, 3, 58), "chest": (4, 0, -4), "head": (0, 0, -36),
                "arm.L": (104, 24, 34, 0), "arm.R": (92, 28, 40, 0), "leg.L": (18, 8, 70, 30), "leg.R": (2, 8, 48, 40)}),
        (DOWN, {"at": (0, 0.17, 0.70), "hips": (4, 4, 86), "chest": (0, 0, -16), "head": (6, 0, -30),
                "arm.L": (128, 30, 62, 0), "arm.R": (120, 34, 70, 0), "leg.L": (-4, 9, 52, 40), "leg.R": (-8, 9, 30, 45)}),
        (0.66, {"at": (0, 0.13, 0.84), "hips": (2, 2, 91), "chest": (2, 0, -2), "head": (34, 0, -6),
                "arm.L": (160, 40, 34, 0), "arm.R": (156, 42, 40, 0), "leg.L": (-4, 9, 16, 78), "leg.R": (-4, 10, 8, 78)}),
        (RISE, {"at": (0, 0.13, 0.86), "hips": (0, 0, 91), "chest": (0, 0, -4), "head": (30, 0, -4),
                "arm.L": (156, 44, 26, 0), "arm.R": (152, 46, 32, 0), "leg.L": (-4, 9, 6, 80), "leg.R": (-4, 10, 6, 80)}),
        (r(0.30), {"at": (0, 0.30, 0.80), "hips": (0, 0, 74), "chest": (0, 0, -10), "head": (0, 0, -26),
                   "arm.L": (66, 16, 52, 0), "arm.R": (66, 16, 52, 0), "leg.L": (26, 7, 64, 45), "leg.R": (24, 7, 60, 45)}),
        (r(0.62), {"at": (0, 0.48, 0.66), "hips": (0, 0, 66), "chest": (0, 0, 8), "head": (0, 0, -34),
                   "arm.L": (76, 10, 14, 0), "arm.R": (76, 10, 14, 0), "leg.L": (62, 7, 92, 40), "leg.R": (66, 7, 98, 35)}),
        (r(0.92), {"at": (0, 0.46, 0.70), "hips": (0, 0, 58), "chest": (0, 0, 14), "head": (0, 0, -36),
                   "arm.L": (74, 12, 14, 0), "arm.R": (72, 12, 16, 0), "leg.L": (62, 8, 118, 25), "leg.R": (118, 8, 116, 0)}),
        *stood(0, 0.66, "R"),
    ], [Plant("R", r(0.90), 99, -0.12, 0.78, -6), Plant("L", r(1.24), 99, 0.12, 0.36, 12)]


def side():
    """Knocked to his right: he crosses his feet, folds over that leg and goes down hip, forearm, shoulder."""
    return [
        (0.0, {"at": (0, 0.90, 0), **STAND}),
        (0.13, {"at": (-0.16, 0.80, 0.02), "hips": (0, 20, 12), "chest": (0, -14, 8), "head": (0, -8, -8),
                "arm.L": (14, 58, 40, 0), "arm.R": (20, 34, 40, 0), "leg.L": (20, 2, 30, 10), "leg.R": (34, 4, 62, 5)}),
        (0.29, {"at": (-0.40, 0.46, 0.02), "hips": (4, 52, 14), "chest": (6, -10, 10), "head": (0, -18, -6),
                "arm.L": (34, 74, 46, 0), "arm.R": (44, 52, 50, 0), "leg.L": (32, 8, 48, 25), "leg.R": (44, 0, 82, 15)}),
        (DOWN, {"at": (-0.60, 0.15, 0.02), "hips": (0, 80, 10), "chest": (-4, 10, 8), "head": (0, -26, 0),
                "arm.L": (50, 52, 52, 0), "arm.R": (96, 4, 72, 0), "leg.L": (44, 18, 62, 25), "leg.R": (38, 0, 70, 20)}),
        (0.68, {"at": (-0.72, 0.13, 0.0), "hips": (-26, 88, 2), "chest": (-10, 2, 4), "head": (-6, -10, 8),
                "arm.L": (36, 46, 60, 0), "arm.R": (88, -2, 96, 0), "leg.L": (58, 22, 88, 15), "leg.R": (34, 0, 74, 20)}),
        (RISE, {"at": (-0.72, 0.13, 0.0), "hips": (-12, 88, 8), "chest": (-4, 0, 10), "head": (-4, -12, 6),
                "arm.L": (52, 30, 72, 0), "arm.R": (84, 0, 96, 0), "leg.L": (62, 14, 92, 15), "leg.R": (46, 0, 84, 15)}),
        (r(0.32), {"at": (-0.70, 0.19, 0.02), "hips": (14, 54, 28), "chest": (8, -20, 10), "head": (0, -14, -12),
                   "arm.L": (66, 6, 46, 0), "arm.R": (40, 40, 28, 0), "leg.L": (78, 8, 104, 5), "leg.R": (58, 2, 104, 25)}),
        (r(0.64), {"at": (-0.62, 0.42, 0.06), "hips": (10, 20, 56), "chest": (2, -8, 16), "head": (0, -4, -34),
                   "arm.L": (76, 10, 18, 0), "arm.R": (70, 18, 12, 0), "leg.L": (104, 8, 116, 0), "leg.R": (58, 6, 112, 35)}),
        (r(0.92), {"at": (-0.56, 0.48, 0.12), "hips": (2, 6, 54), "chest": (0, -2, 18), "head": (0, 0, -38),
                   "arm.L": (70, 12, 18, 0), "arm.R": (66, 14, 16, 0), "leg.L": (108, 8, 116, 0), "leg.R": (74, 7, 116, 20)}),
        *stood(-0.56, 0.06, "L"),
    ], [Plant("L", r(0.62), 99, -0.42, 0.20, 6), Plant("R", r(1.24), 99, -0.68, -0.20, -12)]


def back():
    """Bowled over backward: he sits down on his hands, rolls onto his shoulder blades and his feet come up."""
    return [
        (0.0, {"at": (0, 0.90, 0), **STAND}),
        (0.13, {"at": (0, 0.80, -0.16), "hips": (0, 0, 2), "chest": (0, 0, 16), "head": (0, 0, 8),
                "arm.L": (40, 34, 40, 0), "arm.R": (46, 34, 40, 0), "leg.L": (34, 7, 50, 0), "leg.R": (26, 7, 44, 0)}),
        (0.29, {"at": (0, 0.44, -0.40), "hips": (0, 0, -14), "chest": (0, 0, 26), "head": (0, 0, 14),
                "arm.L": (-10, 36, 30, 0), "arm.R": (-4, 36, 34, 0), "leg.L": (72, 8, 78, -5), "leg.R": (60, 8, 66, -5)}),
        (DOWN, {"at": (0, 0.13, -0.56), "hips": (0, 0, -52), "chest": (0, 0, 22), "head": (0, 0, 26),
                "arm.L": (-24, 40, 34, 0), "arm.R": (-20, 42, 36, 0), "leg.L": (74, 9, 60, 0), "leg.R": (62, 9, 48, 5)}),
        (0.66, {"at": (0, 0.13, -0.70), "hips": (0, 0, -92), "chest": (0, 0, 10), "head": (0, 0, 24),
                "arm.L": (10, 52, 26, 0), "arm.R": (12, 54, 28, 0), "leg.L": (72, 11, 70, 10), "leg.R": (56, 11, 52, 10)}),
        (RISE, {"at": (0, 0.12, -0.72), "hips": (0, 0, -88), "chest": (0, 0, 4), "head": (0, 0, 8),
                "arm.L": (4, 40, 30, 0), "arm.R": (6, 42, 32, 0), "leg.L": (52, 10, 92, 15), "leg.R": (30, 10, 56, 20)}),
        (r(0.30), {"at": (0, 0.12, -0.70), "hips": (0, 0, -34), "chest": (0, 0, 30), "head": (0, 0, 8),
                   "arm.L": (-34, 20, 18, 0), "arm.R": (-34, 20, 18, 0), "leg.L": (102, 9, 134, 0), "leg.R": (96, 9, 128, 0)}),
        (r(0.62), {"at": (0, 0.12, -0.62), "hips": (0, 0, 4), "chest": (0, 0, 44), "head": (0, 0, -8),
                   "arm.L": (30, 20, 6, 0), "arm.R": (30, 20, 6, 0), "leg.L": (138, 12, 148, 0), "leg.R": (136, 12, 146, 0)}),
        (r(0.74), {"at": (0, 0.20, -0.56), "hips": (0, 0, 24), "chest": (0, 0, 42), "head": (0, 0, -24),
                   "arm.L": (58, 20, 6, 0), "arm.R": (58, 20, 6, 0), "leg.L": (136, 11, 146, 0), "leg.R": (134, 11, 144, 0)}),
        (r(0.92), {"at": (0, 0.40, -0.44), "hips": (0, 0, 52), "chest": (0, 0, 22), "head": (0, 0, -34),
                   "arm.L": (72, 14, 6, 0), "arm.R": (74, 14, 6, 0), "leg.L": (108, 10, 122, 0), "leg.R": (106, 10, 120, 0)}),
        *stood(0, -0.38, "L"),
    ], [Plant("L", r(0.40), 99, 0.13, -0.24, 8), Plant("R", r(0.48), 99, -0.14, -0.46, -12)]


def main():
    poser, out = Poser(sys.argv[1]), sys.argv[2]
    for name, (keys, plants), source in (
        ("fallahead_01", ahead(), "tripped forward onto his hands"),
        ("fallside_01", side(), "knocked down to his right"),
        ("fallback_01", back(), "bowled over backward"),
    ):
        frames = poser.clip(keys, UP, (), plants, [(DOWN - 0.04, r(1.0))])
        touches = {round(DOWN * RATE): "L", round(RISE * RATE): "R"}
        write(out, name, "fall", f"a footballer {source}, down and up again (author_fall.py)", frames, touches)
        print(name, len(frames), "frames")


if __name__ == "__main__":
    main()
