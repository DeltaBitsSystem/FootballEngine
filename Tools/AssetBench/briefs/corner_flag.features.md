# Feature sheet: corner flag

References: `~/Pictures/fe-refs/corner_flag/board.png` (studied for proportions, construction and how the cloth
moves; never copied into the repository), and Laws of the Game, Law 1. The flag carries no printed design: its cloth
takes the home club's primary colour.

## Runtime contract

| Item | Value |
|---|---|
| Piece | `corner_flag` in the stadium kit (`Tools/MatchViewer3D/StadiumKit/kit_pieces.py`, exported to `stadium-kit.glb` and `kit.json`), placed at the four corners by `StadiumLayout.fs` with the `clubPrimary` tint |
| Materials | `flag_post` (white plastic), `flag_socket` and `flag_cap` (dark rubber), `flag_sleeve` and `flag_cloth` (the club colour). The cloth takes the club's strong colour, the one its seats take: a white club with a dark second colour flies the second colour, so the cloth never vanishes against the white post (`StadiumGeometry.fs`) |
| Motion | `kit.json` gives each moving material a `wind` role; the kit vertex shader (`StadiumScene.wgsl`) bends the post from its socket and runs travelling waves through the cloth from the post to the free edge, in the scene's time, so the shadow pass moves with it. Motion never touches the simulation |
| Budget | LOD0 under 700 triangles, LOD1 under 120, LOD2 under 30 |

## Measurements

| Measure | Value | Source |
|---|---|---|
| Height of the post above the turf | 1.5 m minimum, top not pointed | Law 1 |
| Post diameter | about 30 mm | refs 02, 03, 08 |
| Cloth | about 45 by 35 cm | refs 02, 08, 09 |
| Ground socket | a short collar a little wider than the post, flush with the turf | refs 03, 04 |

## Signature details

| # | Feature | Seen in refs | Visible at | Built as | Status |
|---|---|---|---|---|---|
| 1 | A slim white post, at least 1.5 m, round in section | 01 to 08 | broadcast: about 1 px wide and 65 px tall; close up 8 px wide | 12-sided tube at LOD0 | built |
| 2 | A blunt top cap, never a point | 02, 08 | close up | a short rubber cap a little wider than the post | built |
| 3 | A socket where the post enters the turf | 03, 04, 06 | close up | a short dark collar, 48 mm across, sunk 1 cm into the turf | built |
| 4 | A flexible post that leans with the wind and springs back | 03, 06 | close up and replays | the post is stacked in sections (6, 2 and 1 per LOD) and the vertex shader bends it about its socket, growing with the square of height | built |
| 5 | A cloth held along the top of the post by a sleeve | 02, 08 | close up | a sleeve in the cloth's colour wrapped round the post over the cloth's height | built |
| 6 | Cloth that ripples from the post to a fluttering free corner | 02, 08, 09 | every camera: the motion reads even where the folds do not | two travelling waves, amplitude growing from the sleeve to the free edge, plus a slow gust | built |
| 7 | Soft fabric folds and a sheen that changes as it moves | 08, 09 | close up | shading normals from the waves' own slope; fabric roughness 0.7 | built |
| 8 | Hemmed edges | 08 | bench only | not modelled: a 1 cm hem is under a pixel at close up | out of scope |

## Material zones

| Zone | Albedo (linear) | Roughness | Notes |
|---|---|---|---|
| Post | 0.82, 0.82, 0.80 | 0.35 | white plastic, satin |
| Socket and cap | 0.035, 0.035, 0.04 | 0.7 | rubber |
| Cloth | club primary | 0.7 | polyester, two-sided lighting |

## CG tells to avoid

- A rigid card frozen at right angles to the post.
- A cloth that moves as one block, or ripples that start at the free edge and run back to the post.
- A post that floats above the turf or ends in a point.
- Every flag in the stadium waving in lock step: each corner takes its own phase.

## Known limits

- The wind is a fixed direction and strength; it does not follow weather.
- The cloth never collides with the post or with a player taking a corner.
- The sleeve is a rigid tube that bends with the post; the cloth's edge against it does not wave.
- The built piece has 616, 114 and 28 triangles per LOD.
