---
name: footballengine-aaa-assets
description: Generate a FootballEngine visual asset (player body, kit, boots, hair, face, motion, stadium furniture, nets, props) at AAA sports-game quality. Reference-driven - collect professional references first, turn them into a measured feature checklist, build the signature details with the right Blender technique, and prove it side by side with the references, through an independent review and in the real game. Use for any request to create, rework or "make AAA" an in-game asset.
---

# FootballEngine AAA asset generator

Load `footballengine-blender` first; it holds the project policy (original output, provenance, preserve the live
scene). This skill is the method that turns that policy into assets that do not read as slop. The art direction,
rubric and bench live in `docs/art/` and `Tools/AssetBench/`.

## Why this skill exists

Two sessions taught the same lesson:

- **The goal.** A reviewer accepted a net that read as a welded fence. The user rejected it after one look at an
  eye-level close-up.
- **The players.** Hundreds of turns went into fixing defects: cloth explosions, torn jerseys, shrugged shoulders,
  holes under the shorts. Not one reference image was used. The boots came back as a crude shoe, and the user had to
  ask for laces and the correct shape.

Fixing defects makes an asset *not broken*; it never makes it *professional*. Quality comes from matching
professional references feature by feature. The work therefore starts from references, not from the current mesh.

## The loop

### 1. Contract first (10 minutes, before any art)

Read what the runtime needs from this asset and write it down in the brief:

- file, node and primitive names;
- material or atlas slots and UV tile conventions;
- rig joints and sockets (ball, ground, hand);
- texture formats, colour spaces and normal-map convention;
- triangle and texture budgets per LOD;
- what code draws it and whether it is instanced.

Every later idea is checked against this list, so nothing is designed that the renderer cannot show. See
[pitfalls.md](pitfalls.md) for the contracts that already bit us.

### 2. Reference board (always, before modelling)

Collect 8 to 20 references in `~/Pictures/fe-refs/<asset>/` with `Tools/AssetBench/refs.py add`:

- **real** (at least half): photos of the real object, close and at broadcast distance, several angles. These
  decide shape, construction and materials.
- **game**: frames from top sports games as the *quality bar*: how much detail survives at each
  camera, how materials read under stadium light. Never as a source of shapes, textures or motion to copy.
- **spec**: regulations, catalogue drawings and measurements.

Use web search for the images and for technique write-ups. Prefer large, sharp, evenly lit images. Then run
`refs.py board <asset>` and **look at the board**. References are inspiration and measurement only: they stay out
of the repository (the tool refuses to write them inside it) and are never traced, projected, sampled or used
as texture input.

### 3. Feature sheet: turn references into a checklist

Write `Tools/AssetBench/briefs/<asset>.features.md` with the template in [references.md](references.md):

- the real dimensions and proportions measured from specs and references;
- the **signature details**: the 5 to 12 features that make a viewer recognise the real thing. Boots: last shape,
  toe spring, heel counter, collar, tongue, laces through eyelets, stud plate, panel seams. Net: cord and knots,
  slack, belly, attachment to the frame;
- the visibility of each feature at each game camera (px per metre from `docs/art/ART_DIRECTION.md`), deciding
  whether it is geometry, a normal or roughness bake, or nothing;
- the material zones with values;
- what the references show that **must not** happen (the CG tells: perfect regular grids, hard texture edges,
  plastic sheen, floating parts, uniform colour).

The review in step 6 scores this checklist item by item.

### 4. Build with the technique that matches each feature

Pick from the playbook for the category in [playbooks.md](playbooks.md). General rules:

- **Real construction.** Model the way the object is built: swept members with mitres and bends, garments draped
  from patterns, laces as curves through real eyelets, studs on a plate, knots on cord. Never intersect primitives
  to fake a joint.
- **Bake the detail you cannot afford as geometry.** Use a high source (multires sculpt, displacement, Geometry
  Nodes) and bake normal, AO and curvature with Cycles to the low mesh. Check the normal convention.
- **Iterate on the part, not the pipeline.** Build a single-component target (only the boot, only the hem) that
  runs in seconds. Run the full pack only when the part is right. Make builds deterministic (single thread, fixed
  seeds) so two runs can be compared.
- **Measure, don't assume.** After every build, print the numbers that prove the change (edge lengths, bounds,
  contact points, coverage) and look at the eye-level render. A build that "should" have fixed it is not evidence.

### 5. Side by side with the references

Run the bench (`Tools/AssetBench/bench.py <brief> <out>`). Its eye-level views put a 1.7 m eye 2 to 6 m away at
2560x1440. Then run `refs.py compare <asset> <out>`, which puts the references above our views at the same tile
width. Go through the feature sheet and mark each item matched, weaker or missing. Fix the biggest gap first.
Repeat steps 4 and 5 until no signature detail is missing.

### 6. Independent review against the references

Spawn a reviewer that has no access to the author's reasoning. It reads the art direction, the rubric, the feature
sheet and the compare sheet, and every view at 100 % (native close-up renders, never enlarged crops). It returns:

- each feature-sheet item scored against the references, with the exact location and fix for anything below the
  reference;
- the rubric scores (criterion 8, "Believable up close", must be 3).

A verdict without per-feature comparison is not a review. Disagreements on taste go to the user, with the compare
sheet.

### 7. In the game

Promote into a scratch run folder if the live assets must stay untouched, and capture:

- the fixed scenes: `--viewer-scenes`;
- a close-up replay clip: `--video-goal-at <sec> --viewer-camera CloseUp --match-seed 7`;
- close-ups from a camera placed at the subject: `--viewer-inspect <shots.json>` (see `Tools/AssetBench/shots/`);
  `materials.json` holds the fixed lenses for before and after pairs, and `walk.json` walks the ground at eye height
  with a normal lens: stand next to things instead of zooming in on them;
- a before and after at the same moment and camera.

Render every capture, the fixed scenes included, natively at 2560x1440 (`--shots-size 2560x1440`, on headless
gamescope when the monitor is smaller) and check the PNG's size. Never enlarge a crop or a small window's capture.

The bench light is not the game light. An asset is done only when it holds up in the native capture.

### 8. Deliver

Send the user one before and after image (the compare sheet plus the in-game crop) with what changed, the reviewer's
scores, the provenance and the honest limits. Record any new lesson in [pitfalls.md](pitfalls.md).

## Token economy without losing quality

- Read the playbook and pitfalls once. Read only the code ranges you change.
- Run long builds in the background. Do something useful meanwhile (feature sheet, next component), then read only
  the lines of the log that matter.
- Look at the compare sheet and two or three 100 % crops rather than every image every iteration. The full view set
  is for the final review.
- One reviewer per milestone, not per tweak.
