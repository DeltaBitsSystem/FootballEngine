# Category playbooks

Each playbook lists the signature details references usually show, and the Blender technique that builds each one.
Confirm against your own reference board: these lists are the minimum, not the target.

## Footwear (boots)

| Signature detail | Technique |
|---|---|
| Last shape: narrow pointed toe, toe spring, low collar, firm heel counter | Sculpt or loft from 6 to 8 measured cross sections along a curved last; keep the sole and toe contacts of the rig |
| Stud plate: 6 to 13 studs, outsole edge, arch gap | Geometry Nodes instancing on the plate outline; bevelled cones or blades |
| Tongue and lacing: 5 to 7 eyelet pairs, criss-cross laces with thickness | Eyelet rings on the upper; lace as a curve with bevel, routed eyelet to eyelet with crossings over the tongue; bow optional |
| Panels and stitching | Seam curves projected onto the upper, baked to normal and AO; panel colour masks for the kit palette |
| Material | Synthetic upper roughness 0.35 to 0.55 with a subtle knit or texture normal; matte plate |

## Garments (jersey, shorts, socks)

| Signature detail | Technique |
|---|---|
| Cut-and-sewn fall from the shoulders, not shrink-wrap | Pattern pieces or membrane plus a straight drop, then a cloth drape with the stable parameters in pitfalls.md |
| Folds at elbows, waist and hem; slight flare over the shorts | Cloth sim plus a multires or sculpt pass, baked to normal and AO |
| Collar, cuffs and hems with real thickness | Rebuilt clean hem rings; solidify without even offset |
| Fabric | Knit micro-normal at the right scale (sub-pixel beyond close up), roughness of 0.74 or more, no sheen |
| Socks over shin guards, folded top band | Separate band geometry; shin-guard bulge in the sock |

## Body, face, skin

| Signature detail | Technique |
|---|---|
| Athletic proportions and readable musculature at broadcast distance | MPFB base plus measured targets; check the silhouette at 42 px/m |
| Joints that keep volume (shoulder, knee, elbow, hip) | Support bones, weight smoothing, corrective shape keys on the poses the game uses most |
| Face that reads as a person at 2 m | Sculpted forms baked to normal and AO; eyes with sclera, iris and wet highlight; no painted-on eyebrows reading as stickers |
| Skin | Subtle albedo variation (not uniform), roughness 0.4 to 0.6 with T-zone variation, no grey cast |

## Hair

| Signature detail | Technique |
|---|---|
| Broken hairline and soft silhouette | Coverage in alpha with soft edges, shells or cards; alpha-to-coverage at runtime |
| Strand direction and clumping | Groom with Blender hair curves, baked to cards or shells with a direction and normal map |
| No helmet or hard edge | Scalp fade under the hair, narrow at the front |

## Motion

| Signature detail | Technique |
|---|---|
| Planted feet, no skating | Foot locking plus IK on the existing procedural layer; corpus metrics for planted support and skating |
| Weight shift: pelvis drop, torso lean into acceleration and turns | Motion matching on the motion database; inertialisation for transitions |
| Arms that counter-swing with the legs | Check driven joints; never retarget joints that the source never captured (clavicles) |
| Starts, stops and cuts that read as effort | Clip selection by speed and turn rate; judge on the close-up replay video |

## Stadium furniture and nets

| Signature detail | Technique |
|---|---|
| Welded frames, mitres, bent tubes, flat rails | `MeshBuilder.sweep` with profiles; no intersecting primitives |
| Net cord, knots, slack and belly | Analytic coverage, normal and AO maps; an authored draped rest shape (static at runtime) with low ripples |
| Powder coat, galvanised steel, concrete | Values from ART_DIRECTION.md; wear in roughness, never in colour noise |
