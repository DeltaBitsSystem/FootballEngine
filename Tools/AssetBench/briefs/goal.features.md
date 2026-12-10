# Feature sheet: goal and dynamic goal_net

References: `~/Pictures/fe-refs/goal/board.png` (`real_01` through `real_08`) and Laws of the Game, Law 1.

## Real dimensions and proportions

- Inside opening: **7.32 m wide × 2.44 m high** (`GOAL_W = 7.32`, `GOAL_H = 2.44`).
- Posts and crossbar: **120 mm × 100 mm elliptical powder-coated white aluminium** (`GOAL_FACE = 0.12`, `GOAL_DEPTH = 0.10`), mitred and welded at both top corners.
- Depth frame: rear roof bar at `y = -0.85 m`, `z = 2.42 m`, sloping rear stanchions (`52 mm` diameter tube) down to `y = -2.00 m` on a flat-section ground rail (`60 × 30 mm`).
- Net mesh: **120 mm square knotted cord** (`4 mm` 3-ply twisted braid, `10.5 mm` knot domes at intersections), thicker `8 mm` border selvedge rope clipped along posts, crossbar, stanchions and ground frame.

## Signature details (scored in review)

1. **Mitred top corners with weld collar seam:** clean 45-degree elliptical mitre at both top corners (`(-3.72, 0, 2.50)` and `(3.72, 0, 2.50)`) with a subtle welded seam collar, never intersecting cylinders.
2. **Rear net clip channel and visible hooks:** dark recessed clip channel along the back face of both posts and crossbar, with periodic net hooks/clips (`~0.24 m` spacing at LOD0) where the net attaches.
3. **Rear stanchion bends and corner gussets:** factory-bent `52 mm` tubes from the post top to rear roof bar and down to the ground rail, with welded reinforcement gussets at the roof corners and foot plates bolted to the ground rail.
4. **Weighted ground rail and anchor brackets:** U-shaped welded ground frame (`60 × 30 mm` rounded rect) with rear counterweight / anchor brackets (`real_01`, `real_02`, `real_05`) and inner post base hinge plates.
5. **Heavier net selvedge border rope:** perimeter edge of the net reads slightly thicker where clipped to posts, crossbar and ground rail.
6. **Natural catenary sag and lower-back pool:** roof sags gently (`~8–10 cm`), back panel bellies outward and pools softly at the bottom rail rather than stretching like a welded fence.
7. **Cord braid and knot readability up close:** 3-ply twist shading, cylindrical strand normals, and knot domes visible at eye level (`1.7 m` from `2–5 m`), while mip-averaging cleanly to a soft translucent haze at Broadcast distance.
8. **Real-time wind and ball-impact physics:** continuous gentle stadium wind ripples across free net panels; ball impacts (goals, side-netting hits, crossbar bounces) bulge the net proportionally to impact velocity and propagate elastic waves across the cloth; pinned edges stay anchored to the clips.

## Material zones

- `painted_steel:white`: posts, crossbar, stanchions, ground rail (roughness `~0.35`, subtle powder-coat micro-variation).
- `painted_steel:charcoal`: recessed net clip channel, net hooks, anchor brackets (roughness `~0.48`, dark charcoal so hooks read cleanly against white posts).
- `galvanized`: foot-plate bolts / hinge hardware.
- `net` (`net_mask`): off-white braided nylon (`roughness ~0.80`), alpha coverage in red channel, cylindrical strand normals, knot AO.

## Prohibited CG tells

- Intersecting cylinders at top corners or ground corners.
- Flat taut net panels that read as a rigid wire fence.
- Floating net detached from the posts/crossbar or clipping through the white aluminium face.
- Uniform plastic sheen on posts or hard binary alpha edges on the net.
