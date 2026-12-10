# Feature sheet: match ball

References: `~/Pictures/fe-refs/ball/board.png` (studied for construction, surface and how a ball reads at each
camera; never copied into the repository), and Laws of the Game, Law 2. The design is original to FootballEngine:
no maker's panel layout, graphic, logo or text.

## Runtime contract

| Item | Value |
|---|---|
| Mesh | `MatchBallMesh.create` (`ViewerMesh.fs`): a latitude and longitude sphere of radius 0.11 m, drawn by `ViewerSystems.ball` on root 22 with the ball's rotation; UVs are longitude and latitude |
| Surface | `StadiumSurface.MatchBall` (7), shaded entirely by `shadeMatchBall` in `MatchBallSurface.wgsl`: panels, seams, graphic and grain are analytic functions of the ball-space direction, so they turn with the ball and cost no texture |
| Relief | a height field (seam grooves, panel crown, grain) bent into the normal by screen-space surface gradients; each term fades out once it is finer than about a pixel, so the ball never sparkles at broadcast distance |
| Budget | one draw; the sphere's triangles are listed in the bench; no textures |

## Measurements

| Measure | Value | Source |
|---|---|---|
| Circumference, size 5 | 68 to 70 cm (radius 0.108 to 0.111 m; the mesh uses 0.11) | Law 2 |
| Seam groove width and depth on a thermally bonded ball | 2 to 3 mm wide, about 1 mm deep (ours: 2.2 mm at the floor, 0.9 mm deep) | refs 05, 06 (close views) |
| Panel count | modern match balls use few, large, curved panels; ours has 12 | refs 05, 06, 08 |

## Signature details

| # | Feature | Seen in refs | Visible at | Built as | Status |
|---|---|---|---|---|---|
| 1 | A truly round silhouette in close shots | 05, 06, 07 | close up and bench: the outline is the most visible edge | a finer sphere (32 by 64) | built |
| 2 | Few large, curved panels joined by recessed, thermally bonded seams | 05, 06 | close up: a 2.5 mm groove is under 1 px at 250 px/m and reads as a dark line; bench 3 px | 12 panels from a dodecahedral split with every seam bowed into an S; a narrow groove height field with rounded shoulders | built |
| 3 | A bold graphic in two or three colours over a white body that shows the spin | 06, 08, 10 | broadcast (about 9 px across): white body with two colour marks whose movement shows rotation | three tapered "orbit" strokes on tilted circles, navy and coral with a thin gold edge, broken a few millimetres short of each seam as a printed panel is | built |
| 4 | Satin polyurethane: a soft, broad sky highlight, neither mirror nor chalk | 05, 06 | every camera | roughness 0.38 on the white, 0.32 on the print, 0.62 in the grooves | built |
| 5 | Embossed micro grain on the skin | 05 | bench and replay close up only | a fine dimple height field, faded with pixel footprint | built |
| 6 | Seams shaded by their own depth | 05, 06 | close up | the groove darkens its albedo and roughens | built |
| 7 | The ball sits on the turf with a contact shadow | 04, 06 | every camera | the shared shadow pass | existing |

## Material zones

| Zone | Albedo (linear) | Roughness | Normal detail |
|---|---|---|---|
| White body | 0.74, 0.74, 0.72 | 0.38 | panel crown, grain |
| Navy stroke | 0.02, 0.04, 0.11 | 0.32 | grain |
| Coral stroke | 0.70, 0.13, 0.07 | 0.32 | grain |
| Gold edge | 0.80, 0.55, 0.10 | 0.32 | grain |
| Seam groove | body times 0.2 | 0.62 | groove |

## CG tells to avoid

- A ball that reads as a flat white disc at broadcast distance, or a graphic so fine it averages to grey.
- Perfectly straight seams on a great-circle grid, which read as a beach ball or a 3D primitive.
- Mirror highlights or sparkle along the seams when the ball spins at distance.
- Any recognisable real ball: classic black pentagons, a maker's propeller panels, wordmarks or logos.

## Known limits

- The graphic is fixed: competitions or seasons do not change the ball.
- There is no deformation at contact or motion blur on a fast shot; a struck ball stays a rigid sphere.
- The sphere has 32 by 64 segments (4,096 triangles, the pole rows degenerate) against 2,304 before; at broadcast distance most are under a pixel.
