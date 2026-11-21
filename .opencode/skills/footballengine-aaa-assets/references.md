# References and the feature sheet

## Finding good references

- Search for the real object first: `<object> close up`, `<object> detail`, `<object> side view`, manufacturer
  product pages, match photography (corners, goalmouths, boot rooms, tunnels), regulations (Laws of the Game, Law 1
  and Law 4).
- Then the quality bar: frames and screenshots from top sports games at the same camera distances
  as ours (close up, broadcast, behind the goal). They show how much detail survives at each distance and how
  materials read under stadium light.
- Then technique: Blender write-ups and talks about the specific problem (garment draping, laces, hair cards,
  turf, nets, mocap retargeting). Only reuse tools and techniques whose licence lets us own the output.
- Prefer large (at least 1500 px), sharp, evenly lit images; several angles of the same object beat many
  different objects.

```bash
python3 Tools/AssetBench/refs.py add boots "https://..." --kind real --note "lateral view, eyelet spacing"
python3 Tools/AssetBench/refs.py add boots "https://..." --kind game --note "close-up quality bar"
python3 Tools/AssetBench/refs.py board boots
```

## Feature sheet template

Save as `Tools/AssetBench/briefs/<asset>.features.md`. It contains text only: no reference pixels.

```markdown
# <asset> feature sheet

## Measurements
| Measure | Value | Source |
|---|---|---|
| e.g. boot length, size 43 | 0.29 m | catalogue / ref 04 |

## Signature details (what makes it read as the real thing)
| # | Feature | Seen in refs | Visible at (camera, px/m) | Built as | Status |
|---|---|---|---|---|---|
| 1 | Laces crossing through 6 eyelet pairs | 01, 04, 07 | close up 250 px/m: 4 mm lace = 1 px, eyelets 3 px | curve + bevel, eyelet rings | missing |

## Material zones
| Zone | Albedo | Roughness | Normal detail | Notes |
|---|---|---|---|---|

## CG tells to avoid (seen in our current version or common in games)
- perfectly regular repetition; hard alpha or texture edges; uniform colour; plastic sheen; parts that float or
  intersect; symmetric wear

## Out of scope / later
```

Status values: `missing`, `weaker than refs`, `matches refs`. The reviewer re-scores the Status column. An asset
ships when no signature detail is `missing` and the eye-level compare holds up.
