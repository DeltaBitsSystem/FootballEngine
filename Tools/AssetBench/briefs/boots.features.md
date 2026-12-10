# boots feature sheet

References: `~/Pictures/fe-refs/boots/` (board.json records the source of each; 9 real photos from Wikimedia
Commons). Text only here; no reference pixels. Built by `Tools/MatchViewer3D/ProAthlete/boot_geo.py`, painted by
`paint_atlas.py` (boot tile), parameters in `athlete.json` (`kit.boot`).

## Runtime contract

| Item | Value |
|---|---|
| Node and primitive | `FE Boots` in `player.glb`, exactly one primitive `FE Boots Mesh`, skinned to the foot and toe bones |
| Ground socket | lowest vertices per side: at least 3 at exactly the same height with spread along x and forward. Stud tips at z = 0 |
| Ball socket | front-most vertices per side (Blender −y), at least 2 at exactly the same value. The toe closing line |
| Material | atlas tile 5 (boots), one material; parts told apart by the `fe_boot_part` vertex attribute at paint time. The tile holds shade, an accent zone and a neutral flag; each player's `BootColour` and `BootAccent` colour the upper and its accents per instance, while laces, lining and studs keep their painted grey |
| Rest pose | the bare foot floats `bootSoleM` 0.012 m above the ground; plate and studs fit inside that |
| Budget | about 10k triangles for both boots (whole player about 46k); no per-player LOD in the renderer |

## Measurements

| Measure | Value | Source |
|---|---|---|
| Boot length | 0.285 m (10 mm of room ahead of the toes) (foot plus ease; about EU 43 to 44) | foot skin + `heelEase`/`toeEase`; refs 02, 05, 06 proportions |
| Toe box | round in plan (superellipse from the ball, exponent 2.3), closing as a bumper over its last 30 mm | refs 02, 05, 06, 08 |
| Ball width | 0.103 m | foot slices + 3 mm ease |
| Heel cup radius in plan | about 30 to 40 mm | refs 04, 06, 09 (heel seen from behind) |
| Collar height | heel 0.086 m, under the ankle bones 0.084 m, rising to 0.116 m at the throat | refs 01, 05, 06 (low cut) |
| Eyelet pairs | 6, spaced about 17 mm, rows about 42 mm apart | refs 05, 06, 07 |
| Lace | 5 mm wide, 1.1 mm thick, flat | refs 04, 05, 06 |
| Outsole plate | 3 mm thick, flared 1.5 mm past the upper, lifted 2.5 mm under the arch, wrapping 6 mm up round the toe as a bumper | refs 02, 03, 05 |
| Studs | 10 conical, 7.5 mm tall, 6.5 mm base and 3.5 mm tip radius; 4 heel, 6 forefoot | refs 02, 03 (firm-ground pattern) |
| Toe spring | 12 mm at the tip | refs 02, 05, 06 |
| Tongue | stands 16 mm above the throat, leaning on the ankle front at the sock line | refs 01, 03, 04 |
| Heel tab | webbing strip 11 mm wide, folded 10 mm over the collar, stitched down the counter | refs 04, 09 |

## Signature details

Close up is about 250 px/m: the boot is about 70 px long, a lace about 1.3 px wide. Eye-level bench views (2 to 6 m,
2560x1440) are what the close-up review judges.

| # | Feature | Seen in refs | Visible at | Built as | Status |
|---|---|---|---|---|---|
| 1 | Slim lasted shape, low toe box, toe spring | 02, 05, 06, 08 | every camera (silhouette) | loft from 32 foot slices; from the ball forward a last-like superellipse plan and a bumper in elevation; toe spring lifts the whole toe | matched |
| 2 | Firm round heel counter | 04, 06, 09 | close up, behind the goal | plan-circle cup sized from the skin plus clearance, welded closing line, pull tab over the collar | matched |
| 3 | Collar: high at the heel, dips under the ankle bones, padded lining | 01, 05, 06 | close up | tilted cut, bearing-weighted dip, relaxed edge, rolled and padded lining | matched |
| 4 | Tongue under the lacing, standing out of the opening | 01, 03, 04 | close up | padded strip on the outermost of the upper and the sock line, so it rises out of the throat against the ankle | matched |
| 5 | Criss-cross laces through 6 eyelet pairs, tied bow | 04, 05, 06, 07 | close up (about 1 px), eye level | flat lace tape routed eyelet to eyelet and sunk into each eyelet, crossings layered; knot band, two flattened asymmetric loops and two tails all laid on the surface | matched |
| 6 | Eyelets with reinforcement | 05, 06 | eye level only | painted holes, rings and a glossier facing at the lace exit points | matched |
| 7 | Outsole plate with visible edge and arch gap | 02, 03, 05 | close up, eye level | plate fitted to the upper's bottom outline, flare tucked at toe and heel, lifted at the arch | matched |
| 8 | Firm-ground studs | 02, 03 | eye level, low close-up angles | flat-shaded cones, tips on the ground plane | blades absent (out of scope) |
| 9 | Panels and stitching: toe cap seam, heel counter panel, side accent band | 01, 05, 06, 09 | close up as colour masses, eye level as seams | painted toe cap, curved heel counter, lower-quarter overlay; double stitch rows in the normal map | matched (vamp flex creases barely visible at eye level) |
| 10 | Materials: satin synthetic upper, matte knit tongue, contrasting plate | 05, 06, 08 | every camera (colour masses) | per-part albedo and roughness in the boot tile; laces shaded at the eyelets | matched |

## Material zones

| Zone | Albedo (sRGB) | Roughness | Normal detail | Notes |
|---|---|---|---|---|
| Upper | `bootTone` 20,20,22; toe cap × 0.85 | 0.47 (toe cap 0.40) | fine weave, seam grooves, stitch rows | satin, not mirror |
| Lower-quarter overlay | upper × 1.5 | 0.34 | slight raise, stitched top edge | breaks the long bare side |
| Heel-counter wrap | `bootAccent` × 0.72 (a shade deeper than the plate) | 0.60 | slight raise | the accent follows the construction; a free side stripe was dropped because it could read as a maker's mark |
| Eyelet facing | upper × 1.35 | 0.32 | raised strip | 8.5 mm around each eyelet |
| Tongue | `tongueTone` 78,80,86 | 0.75 | horizontal knit ribs | stands about 15 mm above the throat, front end tucked under the vamp |
| Laces | `laceTone` 226,224,216, darkened to 55 % where they enter the eyelets | 0.72 | ribs and herringbone | |
| Lining | upper × 0.6 | 0.90 | fine noise | seen only inside the collar |
| Plate | `plateTone` 235,200,20 | 0.35 | flex ribs under the forefoot | |
| Studs | `studTone` 150,152,156 | 0.45 | none | lighter than the upper so they read in shadow |

## Review

Independent review (round 8 of 8): 22/24, criterion 8 = 3, all ten features matched. The LOD gate fails because
the renderer has no per-player LODs (LOD0 44,716 of 45,000 triangles passes).

## CG tells to avoid

- a bare foot shape showing through (toes, ankle bones, Achilles tendon); this is why the upper is lofted and the heel
  is a fitted cup;
- a flat level collar like a slipper; a jagged cut edge;
- laces as a regular ladder of round rods floating above the upper;
- studs as round rivets; a plate floating off or sticking past the upper;
- uniform colour with no panels; plastic sheen everywhere; any maker's mark.

## Out of scope / later

- Bladed studs and per-boot colourways.
- Creasing over the forefoot when the toe bends (needs a corrective shape on the toe bone).
