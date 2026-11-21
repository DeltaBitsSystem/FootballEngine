"""Asset bench: render an asset from the game's cameras and inspection angles, measure it, check it against its
brief and write one contact sheet and one report a reviewer can judge without opening Blender.

    python3 Tools/AssetBench/bench.py Tools/AssetBench/briefs/goal.json OUT_DIR [--draft]

Exit code 1 when a hard gate fails. See docs/art/ASSET_WORKFLOW.md.
"""

import json
import os
import subprocess
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
TILE_W = 960
CROP_ZOOM = 3


def font(size):
    for path in ("/usr/share/fonts/TTF/DejaVuSans.ttf", "/usr/share/fonts/dejavu/DejaVuSans.ttf",
                 "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"):
        if os.path.exists(path):
            return ImageFont.truetype(path, size)
    return ImageFont.load_default()


def labelled(img, text):
    pad = 30
    out = Image.new("RGB", (img.width, img.height + pad), (18, 20, 24))
    out.paste(img, (0, pad))
    ImageDraw.Draw(out).text((8, 6), text, fill=(235, 235, 235), font=font(16))
    return out


def fit(img, width):
    return img.resize((width, round(img.height * width / img.width)), Image.LANCZOS)


def crop_true_pixels(img, rect, scale):
    """The asset as the player sees it: its 1080p pixels, enlarged without smoothing so each pixel stays a pixel."""
    x0, y0, x1, y1 = [round(c * scale) for c in rect]
    margin = max(8, round((x1 - x0) * 0.15))
    box = (max(0, x0 - margin), max(0, y0 - margin), min(img.width, x1 + margin), min(img.height, y1 + margin))
    c = img.crop(box)
    zoom = CROP_ZOOM if scale == 1.0 else CROP_ZOOM * 2
    c = c.resize((c.width * zoom, c.height * zoom), Image.NEAREST)
    return fit(c, TILE_W) if c.width > TILE_W else c


def grid(tiles, columns):
    rows = [tiles[i:i + columns] for i in range(0, len(tiles), columns)]
    width = max(sum(t.width for t in r) + 10 * (len(r) - 1) for r in rows)
    height = sum(max(t.height for t in r) for r in rows) + 10 * (len(rows) - 1)
    sheet = Image.new("RGB", (width, height), (10, 11, 13))
    y = 0
    for r in rows:
        x = 0
        for t in r:
            sheet.paste(t, (x, y))
            x += t.width + 10
        y += max(t.height for t in r) + 10
    return sheet


def gates(brief, metrics):
    results = []

    def gate(name, ok, detail):
        results.append((name, ok, detail))

    budget = brief.get("budget", {})
    for i, lod in enumerate(metrics["lods"]):
        cap = budget.get(f"lod{i}")
        if cap is not None:
            gate(f"LOD{i} triangles", lod["triangles"] <= cap, f"{lod['triangles']} of {cap}")
    if len(metrics["lods"]) > 1:
        tris = [l["triangles"] for l in metrics["lods"]]
        gate("LODs decrease", all(a > b for a, b in zip(tris, tris[1:])), " > ".join(map(str, tris)))
    lod0 = metrics["lods"][0]
    # A skinned character is several closed garments sharing a skeleton; a brief can cap counts instead of
    # demanding zero where the construction legitimately has them (open skin under a collar, eyelid rims).
    limits = brief.get("healthLimits", {})
    gate("No degenerate faces", lod0["degenerateFaces"] <= limits.get("degenerateFaces", 0),
         f"{lod0['degenerateFaces']} (limit {limits.get('degenerateFaces', 0)})")
    gate("No loose vertices", lod0["looseVertices"] <= limits.get("looseVertices", 0), str(lod0["looseVertices"]))
    gate("No non-manifold edges", lod0["nonManifoldEdges"] <= limits.get("nonManifoldEdges", 0),
         f"{lod0['nonManifoldEdges']} (limit {limits.get('nonManifoldEdges', 0)})")
    allowed = brief.get("materials")
    if allowed is not None:
        extra = sorted(set(lod0["materials"]) - set(allowed))
        gate("Only brief materials", not extra, ", ".join(lod0["materials"]) + (f" (extra: {extra})" if extra else ""))
    dims = brief.get("dimensions")
    if dims:
        tol = dims.get("tolerance", 0.02)
        for key, measured in (("min", lod0["boundsMin"]), ("max", lod0["boundsMax"])):
            want = dims[key]
            ok = all(abs(a - b) <= tol for a, b in zip(measured, want))
            gate(f"Bounds {key}", ok, f"{measured} vs {want} ±{tol} m")
    for v in metrics["views"]:
        gate(f"Visible in {v['name']}", v["rect1080p"] is not None, str(v["rect1080p"]))
    return results


def main():
    brief_path, out = sys.argv[1], os.path.abspath(sys.argv[2])
    draft = "--draft" in sys.argv
    brief = json.load(open(brief_path))
    os.makedirs(out, exist_ok=True)
    cmd = ["blender", "-b", "--factory-startup", "--python", os.path.join(HERE, "render_views.py"), "--",
           os.path.abspath(brief_path), out] + (["--draft"] if draft else [])
    log = os.path.join(out, "blender.log")
    with open(log, "w") as f:
        code = subprocess.run(cmd, stdout=f, stderr=subprocess.STDOUT).returncode
    metrics_path = os.path.join(out, "metrics.json")
    if code != 0 or not os.path.exists(metrics_path):
        print(f"bench: Blender failed (exit {code}); see {log}")
        return 2
    metrics = json.load(open(metrics_path))
    views = os.path.join(out, "views")

    game, crops = [], []
    for v in metrics["views"]:
        img = Image.open(os.path.join(views, v["name"] + ".png")).convert("RGB")
        caption = f"{v['camera']} · {v['distance']} m · LOD{v['lod']} · {v['pixelsPerMetre1080p']} px/m at 1080p"
        game.append(labelled(fit(img, TILE_W), caption))
        if v["rect1080p"]:
            crops.append(labelled(crop_true_pixels(img, v["rect1080p"], v["renderScale"]),
                                  f"{v['camera']}: the asset's real pixels, x{CROP_ZOOM}"))
    eyes = [labelled(fit(Image.open(os.path.join(views, f)).convert("RGB"), 2 * TILE_W + 10),
                     f[:-4] + " · standing on the pitch, eye height 1.7 m")
            for f in sorted(os.listdir(views)) if f.startswith("eye-")]
    inspect = [labelled(fit(Image.open(os.path.join(views, f)).convert("RGB"), TILE_W), f[:-4])
               for f in sorted(os.listdir(views)) if f.startswith(("inspect-", "detail-"))]
    lods = [labelled(Image.open(os.path.join(views, f"lod-{i}.png")).convert("RGB"),
                     f"LOD{i} · {metrics['lods'][i]['triangles']} triangles") for i in range(3)]
    motion = []
    for strip in metrics.get("motion", []):
        frames = [Image.open(os.path.join(views, t + ".png")).convert("RGB") for t in strip["tiles"]]
        row = grid([fit(f, (2 * TILE_W + 10 - 10 * (len(frames) - 1)) // len(frames)) for f in frames], len(frames))
        motion.append(labelled(row, f"motion {strip['name']} · clip {strip['clip']} · frames {strip['frames']}"))
    sheet = grid(eyes + motion, 1) if eyes or motion else None
    rest = grid(game + crops + inspect + lods, 2)
    if sheet is None:
        sheet = rest
    else:
        both = Image.new("RGB", (max(sheet.width, rest.width), sheet.height + rest.height + 10), (10, 11, 13))
        both.paste(sheet, (0, 0))
        both.paste(rest, (0, sheet.height + 10))
        sheet = both
    sheet_path = os.path.join(out, "sheet.png")
    sheet.save(sheet_path, optimize=True)

    results = gates(brief, metrics)
    failed = [r for r in results if not r[1]]
    lines = [f"# Bench report: {brief['id']}", "", brief.get("summary", ""), "",
             f"Sheet: `{sheet_path}`", "", "## Gates", "", "| Gate | Result | Detail |", "|---|---|---|"]
    lines += [f"| {n} | {'pass' if ok else '**FAIL**'} | {d} |" for n, ok, d in results]
    lines += ["", "## Levels of detail", "", "| LOD | Triangles | Vertices | Boundary edges | Materials |",
              "|---|---|---|---|---|"]
    lines += [f"| {i} | {l['triangles']} | {l['vertices']} | {l['boundaryEdges']} | {', '.join(l['materials'])} |"
              for i, l in enumerate(metrics["lods"])]
    lines += ["", "## Game views", "", "| View | Distance | LOD drawn | Pixels per metre | Rect at 1080p |",
              "|---|---|---|---|---|"]
    lines += [f"| {v['name']} | {v['distance']} m | {v['lod']} | {v['pixelsPerMetre1080p']} | {v['rect1080p']} |"
              for v in metrics["views"]]
    lines += ["", "Next: review the sheet with docs/art/ASSET_RUBRIC.md, then capture the asset in the game.", ""]
    open(os.path.join(out, "report.md"), "w").write("\n".join(lines))
    print("\n".join(lines))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
