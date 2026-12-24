# hair feature sheet

References: photographs of footballers' haircuts viewed in a browser on 2026-12-24 (textured crop, low fade, slicked
back quiff, curls, afro, centre parting, ponytail, bun). None was saved; no reference pixels are here or in the pack.
Built by `Tools/MatchViewer3D/ProAthlete/build_hair_styles.py` and `hair_groom.py`, painted by `paint_atlas.py`,
described in `appearance.json` (`hair`).

| # | Feature (what the photographs show) | How it is built | Status |
|---|---|---|---|
| 1 | Hair breaks its own outline: locks end at different heights and leave gaps | 150 to 460 strips a cut, swept along a combed path, over an undercoat shell that hides the scalp | matched |
| 2 | A crop falls forward and ends in an uneven fringe | `fade`: locks combed forward past the hairline | matched |
| 3 | A fade clips the sides to the skin and keeps the front full | the density of the undercoat falls behind `fadeFromDeg` only | matched |
| 4 | Combed hair lies in direction: back for a quiff, to a knot for a bun, to both sides of a parting | `comb` per group: a vector, `tie` or `part` | matched |
| 5 | Curls are ringlets, not bumps on a cap | strands wound along the strip in the texture (`coil`), strips turned every way | matched at match distance |
| 6 | Long hair hangs straight once it leaves the head | `hangsBelow` | close: it follows the head and does not swing |
| 7 | A shaved head is an even shadow | `clippedRelief` drops the lock relief on cuts without locks | matched |
| 8 | Dyed hair does not dye the brows or the beard | `grownColour` in the athlete shader, for painted and shell beards | matched |
| 9 | A quiff rises at the hairline and lies back over the crown | locks lifted 50 degrees that settle within half their length | matched |
| 10 | Hair thins at its root and at the parting; no lock starts with a cut edge | strands taper at both ends, `nearPart` locks close the parting | matched |

## Known limits

- Locks are rigid to the head. A ponytail does not swing.
- Hair in shade picks up a blue cast from the sky, strongest on black hair.
- Colour is one per head: no bleached tips over dark roots.
