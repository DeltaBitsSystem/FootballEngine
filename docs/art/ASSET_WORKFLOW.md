# Asset workflow

How a visual asset goes from an idea to the game without ending up generic or unfinished. The rule behind every step: **whoever makes
an asset never certifies it**. The bench measures it, a separate reviewer judges it, and the game's own renderer
shows it.

```
brief ──> build from components ──> bench ──> independent review ──> in-game capture ──> commit
              ^                                   │
              └──────────── fix list ─────────────┘
```

## 1. Brief

Write `Tools/AssetBench/briefs/<id>.json` before building anything:

* `summary` and `references`: what it is, with real dimensions and the facts the author checked (regulations,
  catalogue sizes). Words, not stored photos; see [ART_DIRECTION.md](ART_DIRECTION.md).
* `source`: where it is built (today `kit-piece`, a function in `Tools/MatchViewer3D/StadiumKit/kit_pieces.py`).
* `with`: context pieces it must line up with (the goal's net).
* `placement`: where the game puts it, in layout space (Z up), as `StadiumLayout.fs` does.
* `materials`, `dimensions`, `budget`: the hard limits the bench enforces.
* `gameViews`: the real cameras and ball positions that show it. Check that the camera actually faces the asset:
  the behind goal camera never sees the near goal, the close up camera always looks toward the left goal.
* `details`: points in piece space the close-up inspection must show (joints, fixings).

## 2. Build from components

Compose; do not freehand. Reuse what exists and add to it when something is missing:

| Need | Component |
|---|---|
| Tubes, frames, bent bars, rolled sections | `MeshBuilder.sweep` with `ellipse_profile` or `rounded_rect_profile` (`kit_geo.py`) |
| Boxes, plates, simple tubes, grids that move at runtime | `MeshBuilder.box`, `tube`, `grid` |
| Kit materials (painted steel, galvanised, concrete, glass, net...) | our own in `kit_materials.py`, baked into `StadiumKit/Textures`; photographs in `StadiumKit/Textures/recipe.json`. `dotnet fsi scripts/dev.fsx textures kit` makes `StadiumKit/Materials` from both, and `KitLayers.fs` gives each its size, colour and wear |
| Ball | `Tools/MatchViewer3D/Ball/build_ball.py` |
| Players, kits, motion | the player pipeline (`Tools/MatchViewer3D/ProAthlete`, `Mocap`) |

Every piece has LOD0, LOD1 and LOD2. Spend triangles on silhouette and joints; drop small parts at LOD2.

## 3. Bench

```bash
python3 Tools/AssetBench/bench.py Tools/AssetBench/briefs/goal.json /tmp/bench/goal --draft   # quick, half size
python3 Tools/AssetBench/bench.py Tools/AssetBench/briefs/goal.json /tmp/bench/goal           # for review
```

It builds the asset from source, renders it from the game cameras at the LOD the game would draw, crops the asset's
true pixels, renders inspection, detail and LOD views, measures mesh health and checks the brief's limits. Output:
`sheet.png`, `report.md`, `views/`, `metrics.json`. Exit code 1 means a hard gate failed; fix it before review.

## 4. Independent review

A reviewer that did not build the asset (a subagent with no access to the author's reasoning, or a person) reads
ART_DIRECTION, the [rubric](ASSET_RUBRIC.md), the brief, the report and every view, and returns scores and a fix
list. The author applies the fix list and reruns the bench. Repeat until accepted. Disagreements about taste that
the rubric cannot settle go to the user.

## 5. In-game capture

Export the asset (for the stadium kit: `blender -b --python Tools/MatchViewer3D/StadiumKit/build_kit.py --
--skip-bake`), then capture the fixed scenes with the game's renderer:

```bash
dotnet fsi scripts/dev.fsx viewer scenes <folder of the earlier run>
```

A change to a face, a haircut or a beard also gets `dotnet fsi scripts/dev.fsx faces`, a page of portraits drawn by
the code the squad list and the match card use.

Compare with a capture taken before the change. The bench lighting is not the game's lighting: an asset that only
looks right in Blender is not done.

## 6. Commit

Commit the source, the export, the brief and the updated provenance together, with the reviewer's verdict and the
before and after captures named in the commit body.
