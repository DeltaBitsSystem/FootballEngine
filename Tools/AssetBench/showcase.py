"""Stand appearance recipes side by side in the real WebGPU viewer and capture them.

python3 Tools/AssetBench/showcase.py RECIPE.json [RECIPE.json ...] --out DIR [--client DIR] [--size 2560x1440]

Each recipe is one athlete: stature, weight, look and kit, in the keys a mod uses (recipes/README.md documents them,
recipe.schema.json checks them). The client validates every recipe with the same rules as mod content, replaces the
first home outfield starters of the seeded demo match with the recipes (presentation only), stands them in a row and
captures the shots below. Captures and stats.json land in --out; a bad recipe stops the run with its JSON path.
"""

import argparse
import json
import math
import os
import shutil
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))

# A stretch of the home half the kickoff formation leaves empty, near the main-stand touchline: the broadcast camera
# looks straight at it and nobody walks through the row during the first seconds.
ROW_CENTRE = (-20.0, 24.0)
# Shoulder to shoulder with room for arms: the stances never touch.
ROW_SPACING = 1.1
# The frame's facing convention: pi/2 faces the main stand, where every lens below stands.
ROW_FACING = math.pi / 2
# The broadcast lens of the standard kickoff scene: its eye, and its field of view at its 50 m subject distance.
BROADCAST_EYE = (0.0, 16.0, -48.0)
BROADCAST_FOV = 18.0
BROADCAST_DISTANCE = 50.0
# Kickoff is held at tick 0; the first second gives the motion runtime a settled idle.
SECOND = 1
# The close lenses' vertical field of view, and twice the frame's visible right half over its height: the lens is
# centred on the full window while the HUD strip covers its right edge.
FACES_FOV = 32.0
VIEW_ASPECT = 1.3
# The whole-body lenses: field of view and the closest they come (near enough for two athletes to fill the frame).
BODY_FOV = 34.0
BODY_NEAREST = 3.6
# Where the visible frame's middle sits, in half-heights of the frame, left of the lens axis: the HUD strip covers
# the window's right 360 of 2560 pixels.
HUD_SHIFT = 0.26
# Each athlete's width beyond his row position (shoulders and hanging arms), and the closest the faces lens comes.
ATHLETE_HALF_WIDTH = 0.45
FACES_NEAREST = 2.0
# A single athlete's face lens: head and shoulders.
FACE_DISTANCE = 1.3
FACE_FOV = 26.0
# A turf-level lens on the boots: eye a hand above the grass, aimed at the ankles, so a floating sole, a sunk toe
# or a contact shadow that misses the stud plate reads at native resolution.
BOOTS_EYE = 0.12
BOOTS_AIM = 0.08
BOOTS_FOV = 20.0
# The face's centre as a share of stature: adult eyes sit at about 93 percent of standing height.
FACE_HEIGHT_SHARE = 0.92


def lens(name, along, height, aim, distance, fov, behind=False):
    """A lens on the row's axis, in front of the athletes or behind them, aimed so the subject lands in the middle of
    the frame's visible part: the HUD strip covers the right edge, so the lens slides toward its right."""
    side = 1 if behind else -1
    shift = side * distance * math.tan(math.radians(fov / 2)) * HUD_SHIFT
    z = -ROW_CENTRE[1]
    return {"name": name, "second": SECOND, "eye": [round(along + shift, 3), height, round(z + side * distance, 3)],
            "target": [round(along + shift, 3), aim, z], "fov": fov}


def fitting(fov, nearest, count):
    """The distance at which a lens of this vertical field of view holds the whole row across its visible frame."""
    half_row = (count - 1) * ROW_SPACING / 2 + ATHLETE_HALF_WIDTH
    return max(nearest, half_row / (math.tan(math.radians(fov / 2)) * VIEW_ASPECT))


def shots(heights):
    count = len(heights)
    x, z = ROW_CENTRE[0], -ROW_CENTRE[1]
    target = (x, 0.95, z)
    distance = math.dist(BROADCAST_EYE, target)
    # Same apparent size as a player in the broadcast kickoff shot: a nearer subject needs a proportionally wider lens.
    tv_fov = math.degrees(2 * math.atan(math.tan(math.radians(BROADCAST_FOV / 2)) * BROADCAST_DISTANCE / distance))
    tv = {"name": "row-tv", "second": SECOND, "eye": list(BROADCAST_EYE), "target": list(target), "fov": round(tv_fov, 2)}
    row = [
        lens("row-front", x, 1.2, 1.0, fitting(BODY_FOV, BODY_NEAREST, count), BODY_FOV),
        lens("row-faces", x, 1.78, 1.72, fitting(FACES_FOV, FACES_NEAREST, count), FACES_FOV),
        lens("row-back", x, 1.45, 1.15, fitting(BODY_FOV, BODY_NEAREST, count), BODY_FOV, behind=True),
        lens("row-boots", x, BOOTS_EYE, BOOTS_AIM, fitting(BOOTS_FOV, BODY_NEAREST, count), BOOTS_FOV),
    ]
    # One athlete per lens at the nearest distance, where skin, hair and beard read at native resolution.
    faces = []
    for index in range(count):
        along = x + (index - (count - 1) / 2) * ROW_SPACING
        face = round(heights[index] / 100 * FACE_HEIGHT_SHARE, 3)
        faces.append(lens(f"face-{index + 1}", along, face, face, FACE_DISTANCE, FACE_FOV))
    return [tv] + row + faces


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("recipes", nargs="+")
    parser.add_argument("--out", required=True)
    parser.add_argument("--client", default=os.path.join(ROOT, "FootballEngine.Client", "bin", "Release", "net11.0"))
    parser.add_argument("--size", default="2560x1440")
    parser.add_argument("--timeout", type=int, default=400)
    args = parser.parse_args()

    out = os.path.abspath(args.out)
    os.makedirs(out, exist_ok=True)
    showcase = {
        "recipes": [os.path.abspath(path) for path in args.recipes],
        "row": {"centre": list(ROW_CENTRE), "spacing": ROW_SPACING, "facing": ROW_FACING},
        "shots": shots([json.load(open(path))["Height"] for path in args.recipes]),
    }
    showcase_path = os.path.join(out, "showcase.json")
    with open(showcase_path, "w") as handle:
        json.dump(showcase, handle, indent=2)

    dll = os.path.join(args.client, "FootballEngine.Client.dll")
    client = os.path.join(args.client, "FootballEngine.Client")
    if os.name == "nt" and os.path.exists(dll):
        launcher = ["dotnet", dll]
    elif os.path.exists(client):
        launcher = [client]
    else:
        sys.exit(f"No client at {client}: build it with dotnet build FootballEngine.Client -c Release.")
    width, height = args.size.split("x")
    command = launcher + ["--viewer-scenes", out, "--shots-size", args.size, "--match-seed", "7",
                          "--viewer-frames", "30", "--viewer-showcase", showcase_path]
    if shutil.which("gamescope"):
        # A headless compositor keeps captures independent of the desktop and its scaling.
        command = ["gamescope", "--backend", "headless", "-W", width, "-H", height, "-w", width, "-h", height,
                   "--"] + command
    env = dict(os.environ, ENABLE_GAMESCOPE_WSI="0")
    with open(os.path.join(out, "log.txt"), "w") as log:
        try:
            subprocess.run(command, cwd=args.client, env=env, stdout=log, stderr=subprocess.STDOUT,
                           timeout=args.timeout)
        except subprocess.TimeoutExpired:
            pass
    with open(os.path.join(out, "log.txt")) as log:
        errors = [line.strip() for line in log if line.startswith("[showcase]")]
    if errors:
        sys.exit("\n".join(errors))
    captured = sorted(name for name in os.listdir(out) if name.endswith(".png"))
    if len(captured) < len(showcase["shots"]):
        sys.exit(f"Captured {len(captured)} of {len(showcase['shots'])} shots; see {os.path.join(out, 'log.txt')}.")
    print("SHOWCASE", out, " ".join(captured))


if __name__ == "__main__":
    main()
