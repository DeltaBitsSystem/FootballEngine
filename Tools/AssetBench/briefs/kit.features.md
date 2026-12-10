# kit feature sheet (jersey and shorts)

References: `~/Pictures/fe-refs/kit/` (board.json records the source of each; 10 real photos from Wikimedia
Commons: shirts on display, a flat jersey, match action, standing and running players). Text only here; no
reference pixels. Built by `Tools/MatchViewer3D/ProAthlete/build_kit.py` (shorts and jersey sections), painted by
`paint_atlas.py` (textile tiles), parameters in `athlete.json` (`kit`, `cloth`, `look`). Boots have their own sheet
(`boots.features.md`).

## Runtime contract

| Item | Value |
|---|---|
| Nodes | `FE Jersey` and `FE Shorts` in `player.glb`, one primitive each, skinned to the runtime rig |
| Colour | the atlas holds shade and masks only (trim, crest); each player's shirt, second colour, trim, shorts, socks and number colours come from his club's `ClubKit` through the dress buffer (`AthleteDress.fs`, binding 19), and `StadiumScene.wgsl` draws the pattern in body space |
| Patterns | Plain, Sash, Stripes, Hoops, Band and Halves from `ClubKit.Pattern`, antialiased over the pixel footprint; layout lengths in `appearance.json` `runtime.shirt` |
| Clash | an away shirt within `clashDistance` of the home shirt swaps its colours, then takes the first alternate kit; keepers take a keeper kit apart from both shirts (`MatchDress.fs`) |
| Sleeves | short by default; `LongSleeves` draws the separate `FE Sleeve long` part (part 13), whose ribbed wrist cuff takes the club's trim colour |
| Layering | jersey hangs outside the shorts (untucked); the shorts waist sits under the jersey hem |
| Budget | whole player LOD0 within 45,000 triangles |

## Features

| # | Feature (what the references show) | How it is built | Status |
|---|---|---|---|
| 1 | Shirt hangs straight from the chest and shoulder blades; it does not trace the abdominals or the waist | membrane bridging, straight drop from the widest girth, cloth drape, a second bridging pass after the drape (`postMembrane`), then the upper hull of each vertical profile up to the pec apex (`bridge_front`); the nipples are refit to a smooth patch and the fold bake fades around them | matched |
| 2 | Clean, level hem with a few broad waves, never a rolled sausage | regenerated hem rings, lower band relaxed after the drape (`lowerRelax`), hem refit to a 6-harmonic curve (`level_hem`) | matched |
| 3 | Shoulder seam on the shoulder line, sleeve hangs from it; no padded cap | yoke pinned in the drape; after the drape the shoulder and sleeve standoff is capped at `capGap` (underarm excluded) | close: the line slopes, the cap still follows a large deltoid |
| 4 | Short sleeve ending mid upper arm, with a contrasting rib cuff about 1.5 cm deep | sleeve cut at `sleeveT`; cuff measured per texel from the recorded openings (`kit-openings.json`), outer wall only (`fe_inner`), narrowed under the arm | matched |
| 5 | Crew collar band in trim colour | `collar_band`: Fourier-fit neckline and a 12 mm band in the trim material | matched |
| 6 | Cut-and-sewn construction: side panels from the underarm to the hem, sunken seams, twin-needle topstitching at hem and cuffs | painted tonal side panel bounded by seams about the torso axis, shoulder seam, stitch grooves measured per texel | close: seams read from the back and side, faint from the front |
| 7 | Smooth polyester knit with a soft sheen (not matte cotton) | texel-space dot pique every 4 texels (the finest grain that survives filtering at 1.46 mm per texel), yarn noise and a millimetre-to-centimetre tension drift in normal and roughness; ventilation mesh on the side panels; roughness `jerseyRoughness` 0.58 | matched |
| 8 | Folds at the waist, armpits and over the shorts | high-resolution drape baked to `folds-normal.png`; post-drape corrections carried onto it (`carry_to_hi`), solver speckle removed by a masked blur, folds fade toward hems | matched |
| 9 | Club crest on the left chest | original embroidered shield; its ring takes the kit trim and its field the second colour, per club. It is painted on the front panel's outer face only, so it never shows through on the back | matched |
| 10 | Shorts end at mid thigh (an inseam of about 15 cm) with a loose, straight leg opening | leg cut at `shortsT` 0.62, A-line leg drop, inseam held off the midline (`inseamGap`) | matched |
| 11 | Shorts fall straight from the seat, no second skin over the glutes | seat straight drop, waistband pin in the drape | matched |
| 12 | Shorts side stripe, turned-up hem band and topstitching; shinier woven fabric than the shirt | accent stripe on the outer leg, darker hem band, stitch grooves, a woven diagonal twill with its own drift, roughness `shortsRoughness` 0.42 | matched |
| 13 | Shirt number on the back and a small one on the chest | numerals 0 to 9 in atlas tile 15 (Barlow Condensed ExtraBold, outlined); the shader lays one or two digits in body space from the player's number, sampled with analytic gradients; unique per team (`MatchDress.numbers`) | matched: readable at the close and back lenses |
| 14 | Player name above the number | needs per-player text | out of scope |

## Known limits

- Patterns are drawn in the bind pose, so stripes follow the body but not the fold geometry exactly; a stripe edge can
  cross a deep fold slightly off its seam. The crest sits under a sash or a stripe rather than on a patch.

- Skin can still show through a sleeve in a single frame of an extreme arm swing: the sleeve is skinned with the arm's
  weights and the shallow skin band kept inside each sleeve opening (`hideEdgeMarginSleeve`) is not covered.
- The cloth solver is not bit-for-bit reproducible across runs even on one thread; rebuilds differ by millimetres to a
  few centimetres in the drape and are guarded by the torn-edge check.
- The fold normal map is baked in tangent space; a faint shading step can remain along a few UV island borders.
- Up close the pique is strictly periodic; enlarged past 100 % it shows a regular grid. The shorts' front crotch
  crease still reads slightly like briefs. Neither is visible at the game cameras.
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
