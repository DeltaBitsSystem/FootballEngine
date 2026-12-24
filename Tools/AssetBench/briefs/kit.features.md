# kit feature sheet (jersey and shorts)

References: `~/Pictures/fe-refs/kit/` (board.json records the source of each; 10 real photos from Wikimedia
Commons) and `~/Pictures/fe-refs/player/kit/` (79 web previews of shirts, shorts, collars, hems and match
action). Text only here; no reference pixels. Built by `Tools/MatchViewer3D/ProAthlete/build_kit.py` (shorts and jersey sections), painted by
`paint_atlas.py` (textile tiles), parameters in `athlete.json` (`kit`, `cloth`, `look`). Boots have their own sheet
(`boots.features.md`).

## Runtime contract

| Item | Value |
|---|---|
| Nodes | `FE Jersey` and `FE Shorts` in `player.glb`, one primitive each, skinned to the runtime rig |
| Colour | the atlas holds shade and the trim mask only; each player's shirt, second colour, trim, shorts, socks and number colours come from his club's `ClubKit` through the dress buffer (`AthleteDress.fs`, binding 19), and `StadiumScene.wgsl` draws the pattern in body space |
| Patterns | Plain, Sash, Stripes, Hoops, Band and Halves from `ClubKit.Pattern`, antialiased over the pixel footprint; layout lengths in `appearance.json` `runtime.shirt` |
| Clash | an away shirt within `clashDistance` of the home shirt swaps its colours, then takes the first alternate kit; keepers take a keeper kit apart from both shirts (`MatchDress.fs`) |
| Sleeves | short by default; `LongSleeves` draws the separate `FE Sleeve long` part (part 13), whose ribbed wrist cuff takes the club's trim colour; the short cuff above it then loses its trim (`shortCuffFromY`), so the two read as one sleeve |
| Layering | jersey hangs outside the shorts (untucked); the shorts waist sits under the jersey hem |
| No clipping | `build_pack.py` marks the skin under the shirt, shorts, socks and boots, and the shorts and long sleeves under the shirt (`_TUCK`). The vertex shader sinks what is marked 6 mm along its normal and draws it 30 mm farther from the camera (`AthleteMaterial.tuckSink`, `tuckDepth`), so the cloth over it wins the pixel even where a pose brings the body out. `AthleteShapeTests` measures the skin past its cloth over every clip and three bodies |
| Budget | whole player LOD0 within 46,500 triangles |

## Features

| # | Feature (what the references show) | How it is built | Status |
|---|---|---|---|
| 1 | Shirt hangs straight from the chest and shoulder blades to the hem; it does not trace the abdominals or the waist | membrane bridging and drape, then `hang_straight` and `hang_free`: from its widest ring down, cloth keeps that width instead of following the body in (`hangSpan`, `skirtFrom`) | matched |
| 2 | Clean, level hem that ends in a cut edge, never a padded roll | the shell is cut above the groin and clean rings carry it to the hem (`hemBand`, `hemRows`); rim edges are sharp, so the light does not round them like a tube; it moves with the bones of the shorts under it (`follow_below`), so a raised thigh lifts it instead of coming through | matched |
| 3 | Sleeve hangs from the widest point of the shoulder; no padded cap | `sleeve_tube` drops the cloth straight from the deltoid; the sleeve clears the arm and the rest clears the trunk, each against its own skin; standoff capped at `capGap` | close: the cap still follows a large deltoid |
| 4 | Short sleeve ending just above the elbow, open and flat at the end, with a thin trim edge | sleeve cut at `sleeveT` 0.74 and pinned in the drape; the edge trim is measured per texel from the recorded openings | matched |
| 5 | Crew collar as a flat strip of rib in trim colour, no thicker than the shirt | `collar_band` lays a Fourier-fit neckline on the skin and sews 16 mm of band to its own vertices, laid along the neck | matched |
| 6 | Cut-and-sewn construction: side panels from the underarm to the hem, sunken seams, twin-needle topstitching at hem and cuffs | painted tonal side panel bounded by seams about the torso axis, shoulder seam, stitch grooves measured per texel | close: seams read from the back and side, faint from the front |
| 7 | Fine polyester knit with a soft sheen, cloth under a millimetre thick | the shader draws the knit loops in cloth space and fades them out before they reach pixel size (`knit` in `AthleteSurface.wgsl`); `clothThickness` 0.8 mm; roughness floor 0.64 | matched |
| 8 | Folds that come from the pose: armpit, waist, hip crease | drape baked to `folds-normal.png` at a quarter of its depth, so no fixed print shows; the shader adds creases where the bones under the cloth turn against each other (`creases`) | close: creases shade the cloth and do not move its outline |
| 9 | Club crest on the left chest | `clubCrest` in `StadiumScene.wgsl`: a shield with one of four charges in the club's colours, drawn in body space and shaded as satin stitch; size and place in `appearance.json` `runtime.shirt.crest` | matched |
| 10 | Shorts end above the knee with a loose, straight leg opening | leg cut at `shortsT` 0.70, legs reshaped by `hang_free` with level hems and an open mouth (`legOpen`, `legFlare`) | matched |
| 11 | Shorts fall straight from the seat, no second skin over the glutes | seat straight drop, waistband pin in the drape | matched |
| 12 | Shorts side stripe, turned-up hem band and topstitching; shinier woven fabric than the shirt | accent stripe on the outer leg, darker hem band, stitch grooves, a woven diagonal twill with its own drift, roughness `shortsRoughness` 0.42 | matched |
| 13 | Shirt number on the back, a small one on the chest and one on the shorts | numerals 0 to 9 in atlas tile 15 (Barlow Condensed ExtraBold, outlined); the shader lays one or two digits in body space from the player's number, sampled with analytic gradients; unique per team (`MatchDress.numbers`) | matched: readable at the close and back lenses |
| 14 | Player name above the number | needs per-player text | out of scope |

## Known limits

- Patterns are drawn in the bind pose, so stripes follow the body but not the fold geometry exactly; a stripe edge can
  cross a deep fold slightly off its seam. The crest sits under a sash or a stripe rather than on a patch.

- The clipping guard has a limit: skin more than 30 mm past its cloth would show, and so would a silhouette pushed out
  by more than 6 mm. The arm under the optional long sleeves carries a mark of its own (`_SLEEVE`), which
  counts only for the players who wear them.
- With the hands on the hips the upper arm turns by up to a right angle and the rig has no twist bones, so the sleeve
  pinches into a small dark crease at the back of the armpit in close shots.
- The cloth solver is not bit-for-bit reproducible across runs even on one thread; rebuilds differ by millimetres to a
  few centimetres in the drape and are guarded by the torn-edge check.
- The fold normal map is baked in tangent space; a faint shading step can remain along a few UV island borders.
- The bench renders show a lighter patch on the upper chest. It persists with the fold map, the normal map, sun
  shadows and alpha each removed; the geometry is smooth in `kit.blend` and in the exported `player.glb`, and the
  atlas holds no such shape. It is an artefact of the bench's material path and does not appear in game captures.

## Review

| Round | Total | Verdict | Main findings |
|---|---|---|---|
| 1 | 12/24 | reject | padded shoulders and ballooned sleeve caps; blotchy baked folds and a knotted hem; seams invisible, trim bleeding in motion |
| 2 | 16/24 | reject | shirt shrink-wrapped to the torso; ragged cuff and hem trims; a blob of trim colour inside the cuff |
| 3 | 17/24 | reject | abdominal and nipple relief; a light chest rectangle; white trim crescent under the arm; skin specks at the sleeve |
| 4 | 18/24 | reject | a remaining nipple point and a crease under the pec; no knit grain, the shirt read as smooth rubber; saw-tooth inner edge on the back of the cuffs |
| 5 | 21/24 | reject | a pale stair-stepped block on the inner upper arm: skin beside the shirt was deleted as covered |
| 6 | 22/24 | accept | none blocking; LOD criterion at 1 is the known renderer limit (single LOD), waived as for the boots |
