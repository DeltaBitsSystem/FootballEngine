"""Reference boards for asset work: collect professional references, look at them as one board, and put our
renders next to them.

    python3 Tools/AssetBench/refs.py add boots URL --kind real --note "laces, eyelets, heel counter"
    python3 Tools/AssetBench/refs.py add-file boots ~/Downloads/photo.jpg --kind game --note "quality bar, close up"
    python3 Tools/AssetBench/refs.py board boots
    python3 Tools/AssetBench/refs.py compare boots /tmp/bench/player [--match eye-]

References are inspiration and measurement only. They live outside the repository (FE_REFS, default
~/Pictures/fe-refs/<asset>/) with a board.json recording where each came from, and this tool refuses to write
reference pixels inside the repository, so they can never be committed or shipped.
"""

import datetime
import hashlib
import json
import os
import sys
import urllib.request

from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
REFS = os.path.expanduser(os.environ.get("FE_REFS", "~/Pictures/fe-refs"))
KINDS = ("real", "game", "art", "spec")


def font(size):
    for path in ("/usr/share/fonts/TTF/DejaVuSans.ttf", "/usr/share/fonts/dejavu/DejaVuSans.ttf",
                 "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"):
        if os.path.exists(path):
            return ImageFont.truetype(path, size)
    return ImageFont.load_default()


def outside_repo(path):
    p = os.path.realpath(path)
    if p == ROOT or p.startswith(ROOT + os.sep):
        raise SystemExit(f"refs: refusing to write reference pixels inside the repository: {p}")
    return p


def board_dir(asset):
    d = outside_repo(os.path.join(REFS, asset))
    os.makedirs(d, exist_ok=True)
    return d


def load_board(d):
    path = os.path.join(d, "board.json")
    return json.load(open(path)) if os.path.exists(path) else {"refs": []}


def save_board(d, board):
    json.dump(board, open(os.path.join(d, "board.json"), "w"), indent=1)


def store(asset, data, source, kind, note):
    if kind not in KINDS:
        raise SystemExit(f"refs: kind must be one of {KINDS}")
    d = board_dir(asset)
    board = load_board(d)
    sha = hashlib.sha256(data).hexdigest()
    if any(r["sha256"] == sha for r in board["refs"]):
        print("refs: already on the board", source)
        return
    tmp = os.path.join(d, ".incoming")
    open(tmp, "wb").write(data)
    try:
        img = Image.open(tmp)
        img.load()
    except Exception as error:  # noqa: BLE001  (any decode failure means it is not a usable image)
        os.remove(tmp)
        raise SystemExit(f"refs: not an image ({error}): {source}")
    name = f"{len(board['refs']) + 1:02d}-{kind}.{(img.format or 'png').lower()}"
    os.replace(tmp, os.path.join(d, name))
    board["refs"].append({"file": name, "source": source, "sha256": sha, "kind": kind, "note": note,
                          "size": list(img.size), "added": datetime.date.today().isoformat(),
                          "use": "inspiration and measurement only; never copied, never committed"})
    save_board(d, board)
    print(f"refs: {asset}/{name} {img.size[0]}x{img.size[1]} {kind}: {note}")


def labelled(img, text, width):
    img = img.convert("RGB")
    img = img.resize((width, max(1, round(img.height * width / img.width))), Image.LANCZOS)
    out = Image.new("RGB", (img.width, img.height + 28), (18, 20, 24))
    out.paste(img, (0, 28))
    ImageDraw.Draw(out).text((6, 5), text[:110], fill=(235, 235, 235), font=font(15))
    return out


def rows_sheet(rows, gap=8):
    width = max(sum(t.width for t in r) + gap * (len(r) - 1) for r in rows)
    height = sum(max(t.height for t in r) for r in rows) + gap * (len(rows) - 1)
    sheet = Image.new("RGB", (width, height), (10, 11, 13))
    y = 0
    for r in rows:
        x = 0
        for t in r:
            sheet.paste(t, (x, y))
            x += t.width + gap
        y += max(t.height for t in r) + gap
    return sheet


def ref_tiles(d, board, width):
    return [labelled(Image.open(os.path.join(d, r["file"])), f"REF {r['kind']}: {r['note']}", width)
            for r in board["refs"]]


def main():
    if len(sys.argv) < 3:
        raise SystemExit(__doc__)
    cmd, asset = sys.argv[1], sys.argv[2]
    args = sys.argv[3:]

    def opt(name, default=""):
        return args[args.index(name) + 1] if name in args else default

    if cmd == "add":
        url = args[0]
        # A plain client name: sites asking automated clients for contact details get none.
        req = urllib.request.Request(url, headers={"User-Agent": "FootballEngine-reference-board/1.0"})
        data = urllib.request.urlopen(req, timeout=30).read()
        store(asset, data, url, opt("--kind", "real"), opt("--note"))
    elif cmd == "add-file":
        path = os.path.expanduser(args[0])
        store(asset, open(path, "rb").read(), f"file:{os.path.basename(path)}", opt("--kind", "real"), opt("--note"))
    elif cmd == "board":
        d = board_dir(asset)
        board = load_board(d)
        if not board["refs"]:
            raise SystemExit(f"refs: no references for {asset} yet")
        tiles = ref_tiles(d, board, 640)
        out = os.path.join(d, "board.png")
        rows_sheet([tiles[i:i + 3] for i in range(0, len(tiles), 3)]).save(out)
        print("refs: board", out)
    elif cmd == "compare":
        bench = os.path.abspath(args[0])
        match = opt("--match", "eye-")
        d = board_dir(asset)
        board = load_board(d)
        views = os.path.join(bench, "views")
        ours = sorted(f for f in os.listdir(views) if f.startswith(match))
        if not board["refs"] or not ours:
            raise SystemExit("refs: compare needs references on the board and matching bench views")
        refs = ref_tiles(d, board, 640)
        mine = [labelled(Image.open(os.path.join(views, f)), f"OURS: {f[:-4]}", 640) for f in ours]
        # References above, ours below at the same tile width: the eye compares like with like.
        rows = [refs[i:i + 3] for i in range(0, len(refs), 3)] + [mine[i:i + 3] for i in range(0, len(mine), 3)]
        out = outside_repo(os.path.join(bench, f"compare-{asset}.png"))
        rows_sheet(rows).save(out)
        print("refs: compare", out)
    else:
        raise SystemExit(__doc__)


if __name__ == "__main__":
    main()
