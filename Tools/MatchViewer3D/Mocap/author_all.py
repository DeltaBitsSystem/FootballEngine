"""Runs an authoring script that has a CLIPS table over all of it, several Blenders at a time, from the repository root.

    python3 Tools/MatchViewer3D/Mocap/author_all.py <script.py> <out-dir> <jobs> [name,name]

The clips named last are also rendered, from the side and from in front, into <out-dir>/sheet.jpg (needs ImageMagick).
Eight jobs author the 39 kicks in under 20 seconds.
"""

import json
import pathlib
import re
import subprocess
import sys

script, out, jobs = sys.argv[1], pathlib.Path(sys.argv[2]), int(sys.argv[3])
pictured = sys.argv[4] if len(sys.argv) > 4 else ""
glb = "FootballEngine.Client/Assets/MatchViewer/player.glb"
text = pathlib.Path(script).read_text()
start = text.index("CLIPS = [")
block = text[start:text.index("]\n", start)]
names = []
for kind, speed, angle in re.findall(r'\("(\w+)", ([\d.]+), (-?\d+)\)', block):
    a = int(angle)
    side = "" if a == 0 else f"{'open' if a > 0 else 'across'}{abs(a)}"
    names.append(f"{kind}{side}_{int(round(float(speed) * 10)):02d}")
out.mkdir(parents=True, exist_ok=True)
base = ["blender", "-b", "--factory-startup", "--python", script, "--", glb, str(out), "--only"]
runs = [subprocess.Popen(base + [",".join(names[i::jobs])], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        for i in range(jobs)]
found = []
for run in runs:
    log = run.communicate()[0]
    if "Traceback" in log:
        print(log[-1500:])
    found += [json.loads(l[9:]) for l in log.splitlines() if l.startswith("AUTHORED ")]
print(len(found), "of", len(names))
for d in sorted(found, key=lambda d: d["name"]):
    print(d["name"], d["bootSpeed"], d["maxPlantedLegExtension"], d["highestBoot"], d["hipHeightAtTouch"])
if pictured:
    done = subprocess.run(base + [pictured, "--render", str(out / "p")], capture_output=True, text=True)
    sheets = []
    for name in pictured.split(","):
        tiles = sorted((out / "p").glob(f"{name}.side.*.png")) + sorted((out / "p").glob(f"{name}.front.*.png"))
        sheet = out / f"{name}.jpg"
        subprocess.run(["montage", *map(str, tiles), "-tile", "14x2", "-geometry", "170x204+0+0", str(sheet)])
        sheets.append(str(sheet))
    subprocess.run(["magick", *sheets, "-append", str(out / "sheet.jpg")])
