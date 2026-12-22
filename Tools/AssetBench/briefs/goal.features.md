# Feature sheet: goal and dynamic goal_net

References: `~/Pictures/fe-refs/goal/stadium_01-user.jpg` and `stadium_02-user.webp` (two stadium goals; they decide the design), `board.png` (`real_01` through `real_08`, mostly portable goals, useful for wear and net sag only) and Laws of the Game, Law 1.

## Real dimensions and proportions

- Inside opening: **7.32 m wide × 2.44 m high** (`GOAL_W = 7.32`, `GOAL_H = 2.44`).
- Posts and crossbar: **120 mm round powder-coated white aluminium** (`GOAL_FACE = GOAL_DEPTH = 0.12`), as thick as the goal line is wide and standing exactly on it (`StadiumLayout.goalX`), mitred and welded at both top corners.
- Net box: **2.0 m deep with a vertical back** (`GOAL_NET_DEPTH`). The match engine stops the ball on exactly this box (`Pitch.GoalDepth`), so a net that slopes to the ground lets high shots fly through it.
- Net poles: two free-standing `76 mm` dark posts, `2.95 m` high, `1.35 m` behind the net and `0.8 m` outside the opening.
- Ground rail: a white `50 mm` tube, U-shaped, from post to post along the hem.
- Net mesh: **120 mm square knotted cord** (`5 mm` 3-ply twisted braid, `12.5 mm` knot domes at intersections).

## Signature details (scored in review)

1. **Mitred top corners with weld collar seam:** clean 45-degree mitre at both top corners (`(-3.72, 0, 2.50)` and `(3.72, 0, 2.50)`) with a subtle welded seam collar, never intersecting cylinders.
2. **Rear net clip channel and visible hooks:** dark recessed clip channel along the back face of both posts and crossbar, with periodic net hooks/clips (`~0.24 m` spacing at LOD0) where the net attaches.
3. **Nothing between bar and ground but net:** no roof bar, no stanchion, no brace. That tubing is what makes a goal read as a portable training goal.
4. **Rear corners pulled by cords:** one long cord from each pole's clamp to the net's top rear corner, and a cord between both corners that sags `7 cm` in the middle.
5. **White ground rail:** bent, not mitred, at its rear corners; the hem is held along all of it.
6. **Natural catenary sag and lower-back pool:** the roof sinks `8 cm` along its sides and `13 cm` in the middle, the rear corners bow `7 cm` towards the bar, and the back panel bellies outward above the rail.
7. **Cord braid and knot readability up close:** 3-ply twist shading, cylindrical strand normals, and knot domes visible at eye level (`1.7 m` from `2–5 m`), while mip-averaging cleanly to a soft translucent haze at Broadcast distance.
8. **Real-time wind and ball-impact physics:** continuous gentle stadium wind ripples across free net panels; ball impacts (goals, side-netting hits, crossbar bounces) bulge the net proportionally to impact velocity and propagate elastic waves across the cloth; pinned edges stay anchored to the clips.

## Material zones

- `painted_steel:white`: posts, crossbar, ground rail, cords (roughness `~0.35`, subtle powder-coat micro-variation).
- `painted_steel:charcoal`: recessed net clip channel, net hooks, ground sockets, net poles and their fittings (roughness `~0.48`, dark charcoal so hooks read cleanly against white posts).
- `net` (`net_mask`): off-white braided nylon (`roughness ~0.80`), alpha coverage in red channel, cylindrical strand normals, knot AO. Lit as round cord, not as a sheet, so no panel turns grey.

## Prohibited CG tells

- Roof bars, sloping stanchions or counterweights: a portable goal in a stadium.
- Intersecting cylinders at top corners or ground corners.
- Flat taut net panels that read as a rigid wire fence.
- Floating net detached from the posts/crossbar or clipping through the white aluminium face.
- Uniform plastic sheen on posts or hard binary alpha edges on the net.
