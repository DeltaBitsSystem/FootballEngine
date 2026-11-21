# Asset review rubric

An asset is accepted only by a reviewer who did not author it, looking at the bench sheet and the in-game capture,
with this page and [ART_DIRECTION.md](ART_DIRECTION.md) open. The author's opinion of their own work is not
evidence.

## Hard gates

Any failure rejects the asset, whatever the scores.

1. **Bench metrics pass**: the `report.md` from `Tools/AssetBench` shows no failed gate (budgets, mesh health,
   real dimensions).
2. **Seen in the game**: a native capture from the game's own renderer exists and shows the asset. A Blender render
   alone never accepts an asset.
3. **Provenance recorded**: the source script or `.blend` reproduces the exported file, and its provenance text is
   true.
4. **Runtime contract intact**: piece ids, material ids, origins, axes and anything the runtime attaches to (the net
   to the goal frame, the flag to the pole) still line up.

## Scored criteria

Score each 0 to 3. Accept only with **no score under 2, criterion 8 at 3**, and a total of at least 21 of 24. The
earlier threshold accepted a goal whose net still read as a welded fence; looking at shapes from afar is not enough.

| # | Criterion | 3 means | 0 means |
|---|---|---|---|
| 1 | **Silhouette and proportions** | Reads as the real object at every game camera; dimensions match the brief. | Wrong shape or scale. |
| 2 | **Construction** | Parts join the way they are really built: welds, mitres, brackets, fixings, thickness. | Primitives intersecting each other. |
| 3 | **Materials** | Values inside the art direction table, believable under the bench sun. | Blown out, plastic looking or flat. |
| 4 | **Detail at distance** | Detail matches the pixel density of each camera: no shimmering sub-pixel geometry, no empty close ups. | Noise far away or bare up close. |
| 5 | **LODs** | LOD1 and LOD2 keep the silhouette and colour masses at their switch distance. | Visible pop or missing parts. |
| 6 | **Consistency** | Looks like it belongs next to the existing assets in the same stadium. | A different game's style. |
| 7 | **Readability** | Supports the play: does not compete with players, ball or lines. | Distracts or hides play. |
| 8 | **Believable up close** | In the eye-level views, at 100 %, a person standing on the pitch would take it for the real object: no regular CG patterns, hard texture edges, floating parts or plastic sheen. | Reads as a 3D model at first glance. |

## How to review

1. Read the brief first, then every view at full resolution, starting with the `eye-*` views, then the in-game
   capture. Crop and enlarge where something looks off; judge pixels, not intentions. Write the scores **before**
   reading the author's notes.
2. For every score under 3, name the exact place and the change that would raise it. "Looks off" is not a review.
3. A rejection lists the changes; the author fixes them and reruns the bench. Repeat until accepted, or until a
   change needs a decision only the user can make.
