# Pitfalls already paid for

Read once before starting, and append new entries when a session loses time to something.

## Method

- **Fixing defects is not raising quality.** A session spent hundreds of turns fixing cloth explosions and holes,
  and the boots still read as a crude shoe. Start from references and signature details (SKILL.md, steps 2 and 3).
- **Reviewers grade generously from far away.** A net that read as a fence passed at 18 of 21. Review eye-level
  views at 100 %, feature by feature against references.
- **The bench is not the game.** The bench light, alpha handling and filtering differ from the runtime. Always
  finish with a native capture.

## Blender

- **Cloth mass is per vertex.** Realistic garment mass made the solver explode, and 0.15 per vertex stretched the
  tube. These are stable: 0.002 per vertex, tension 15, shear 4, bending 0.5, quality 10, body-only collision with
  thickness .004 and distance .003. No self-collision unless needed.
- **Collide against one closed proxy.** Colliding against an open garment tangles hems.
- **Cloth needs a single thread to be deterministic.** Multi-threaded runs gave different results each time and
  tore the jersey at random.
- **The Solidify "even offset" option** can launch a single vertex 0.4 m. Keep it off on thin garments.
- **`recalc_face_normals` can flip a shell inward.** Check the orientation explicitly (normals against the body or
  centroid) before inflating or baking. Inner shells baked inside-out painted olive islands.
- **The glTF importer adds bone-shape meshes** (an icosphere). Drop meshes that are not children of the armature.
- **MPFB masks can be empty** (`fe_genitals`). Measure anatomy geometrically (for example, scan slices down the
  midline) instead of trusting a mask.
- **Fan caps** (one centre vertex at a heel or toe) get pushed alone into spikes by radial operations. Skip
  vertices with many links.
- **Look up shader nodes by `node.type`,** not by localised names, and check enum identifiers for Blender 5.2.

- **Lofts close their ends on a line.** A fan cap at a heel or toe ring shows as a crease or a beak. Weld the mirrored
  ring verts to one closing line and delete the fan; round width and height separately (the heel is an upright cup,
  the toe drops in height).
- **Laplacian smoothing shrink-wraps.** Smoothing an upper between pushes off the skin printed the Achilles tendon
  as a ridge down the heel. Use Taubin smoothing (+0.5, then -0.53), and build a firm part such as a heel counter as
  an explicit shape sized from the skin plus clearance.
- **Cut a loft through upright walls.** A collar cut just under the loft's closed top zigzags across nearly parallel
  faces. Loft well above the cut, then relax the cut edge along itself.
- **Clear the layer underneath, not only the skin.** The boot collar must clear the sock (ease plus thickness), or
  the sock pokes through it.

## Textures and shading

- **Normal maps:** the atlas stores +Y along glTF V (rows downward), while Blender's normal map reads +Y along its V
  (upward). Flip G when baking or previewing in Blender.
- **Thresholded masks give hard-edged flat ribbons.** The old net coverage was a binary threshold. Compute coverage
  analytically with an anti-aliased edge and a shape normal, so mips average to a soft haze.
- **Albedo is sampled as sRGB.** Coverage stored in the albedo must be sRGB-encoded, or the soft edges shrink.
- **New bmesh vertices take the slots of deleted ones.** After a delete, creation order is not mesh order: keep custom
  normals and other per-vertex data keyed by the vertex, or they land on strangers and light the mesh in triangles.
- **A hair shell alone reads as a helmet** whatever its texture. Locks that break the outline fixed it; the shell stays
  as the undercoat (`hair_groom.py`).
- **Reducing a mesh smears its texture across seams.** Weld glTF's split vertices before smoothing or decimating, then
  look every corner's coordinates up on the original surface, one island at a time (`Atlas` in `author_crowd.py`).
- **Atlas alpha is free to carry hair coverage,** but the runtime must turn it into alpha-to-coverage, which was a
  shader change. Check that the runtime actually reads a channel before authoring it.
- **Bounds:** albedo stays at or below 0.82 (powder white is 0.78); use roughness, not colour noise, for wear.

## Motion

- **CMU never captured the clavicles** (every frame is 0). Retargeting them to the CMU template shrugged every
  shoulder by 25 to 35 degrees. Before retargeting a joint, check that its channel actually varies.
- **Judge motion in the game's close-up video,** not in far bench strips. Use the motion corpus metrics: support
  foot planted, phase aligned, pops, skating.

## Runtime contracts that bite

- **Players:** all 22 are drawn by one instanced draw per material, with the root chosen per instance. Per-player
  LODs need a renderer change.
- **Crowd:** `crowd.bin` samples the player atlas. `promote.py` authors it again with every pack it installs, because a crowd
  left behind wears scraps of the wrong tiles. The note alone did not prevent it. Check with `shots/crowd.json`.
- **Reduced garments:** the kit's cloth has two walls a few millimetres apart. Reduced to a few hundred triangles they break
  through each other, and loosening the shirt along its normals pushes the lining into the neck. Take the lining out first.
- **Hair that hangs:** a lock group's `swing` in `appearance.json` lets it trail the head (`HairSwing.fs`). Check with
  `shots/hair.json`; a still taken right after a seek shows it at rest.
- **Players:** `player-hair.glb` is not loaded; hair comes from `FE Hair` in `player.glb`.
- **Rig:** thigh 0.4402556 and shin 0.4352585 are fixed by contract. Boots must keep the sole and toe-edge contacts.
- **Net:** the runtime simulates the goal net from `goal_net` LOD1 and returns it to its authored rest shape, so both
  matter. `GoalNetPhysics.isPinnedLocal` repeats the goal's dimensions: change them together, and keep the net's box
  equal to the match engine's (`Pitch.GoalDepth`) or the ball flies through what is drawn.
- **Cameras:** the behind-the-goal camera never sees the near goal, and the close-up camera always looks toward
  the left goal. Choose bench views the game can actually show.

## Process

- **Wikimedia answers 429 to scripted bursts** with a generic User-Agent. Use a User-Agent with the project URL,
  1280 px thumbnails (a listed thumbnail size; others give 400), and pause about 15 s between files.

- **Promotion checks manifest hashes,** so do not promote while a build is mid-pipeline. Chain build, then promote,
  then capture.
- **Captures of the demo match are not deterministic run to run** (scene 3 differs). Compare before and after on
  scene 1, or on a replay clip of seed 7.
- **Broad `rm -rf` on variables is blocked.** Write to a fresh output folder instead of deleting.
- **A fixed-height ray guard silently drops geometry.** A lace guard of "collar height minus 5 cm" threw away every
  lace over the low vamp, so the lacing sat far back. Test against the local floor under the sample.
- **Exponent switches leave lips.** A superellipse section with one power above the equator and another below shows a
  horizontal crease wherever sections are small (the toe). Blend the exponent across the equator.
- **Two surfaces meeting must not share a place.** A bumper fitted onto the upper z-fights; one placed analytically
  cuts through it. Let one surface lead (the plate's smooth edge) and step the other inside it, fading over more than
  one row of the coarser mesh.
- **Rig snaps move every part.** The toe-tip snap for the ball socket also pulled the upper through the bumper; snap
  only the front-most part.
- **Free-standing tabs and tongue ends read as cards.** Anchor them: a tab is one folded strip over the collar, a
  tongue lies on the outermost of the upper and the sock line.

## Garments (jersey and shorts)

- **The fold bake must see the corrections.** Post-drape fixes on the base mesh (bridging, hem refit) are invisible if
  the normal map is baked from the raw high-resolution drape: it paints the buckles and body relief back as shading.
  Carry the base mesh's corrections onto the high-resolution copy before baking.
- **Solver jitter bakes as stains.** Blur the fold map, but only inside the UV islands: averaging empty texels in left
  rectangular light blocks along every seam.
- **Vertex attributes are too coarse for trims.** Cloth edges are 2-5 cm, so a 1.5 cm cuff interpolated from a vertex
  attribute comes out ragged. Measure the distance per texel from the recorded opening curves, and smooth those
  openings first so the band has a constant width.
- **Shrink-wrap is the CG tell, not looseness.** Capping the standoff over the shoulder removed the padded look but
  traced the deltoid; a sleeve reads right only as a round, slightly flared tube about the arm axis.
- **Hiding covered skin is a trade.** Keep a shallow skin band inside a short sleeve, or the deltoid pokes through
  on the arm swing; keep the full band at the neckline, or the shirt's inner wall shows through the neck.
- **Skinning stretches the sleeve front on the backswing.** A deep contrasting cuff becomes a white crescent there;
  use a narrow trim and fade it toward the torso.
- **Blender cloth is not reproducible run to run**, even with one thread. Guard every build with geometric checks
  (torn edges, drape movement) rather than expecting the same mesh twice.
- A knit finer than two atlas texels never reaches the screen: the bake averages it, and texture filtering removes a
  two-texel grain too. Measure millimetres per texel first; lay the grain out in texel space at four texels or more,
  and carry the cloth read with a millimetre-to-centimetre drift in normal and roughness (sheen breakup). Sampling a
  periodic function at texel centres can alias to a constant: check the texture's variance, not just the code.
- A windowed-max envelope only moves a crease down by the window; fabric hanging from a ridge is the upper hull of
  the vertical profile.
- A local relax on an irregular low-res mesh can leave a single dented vertex that reads as a point. Refit the area
  to a smooth patch through the surrounding ring instead, and fade the fold bake there too, since the high-res
  drape keeps the detail.
- "Near a garment" is not "under a garment": the inner upper arm lies within reach of the shirt's side panel, and
  hiding it opened stair-stepped holes below the sleeve. Look out along the skin normal; a covering garment shows
  its inner wall first.
- An upper-hull envelope is outlier-sensitive: one vertex the solver left far out lifts its whole column. Cap the
  push, and repair vertices left deep inside the body before pushing anything out.

## Motion retargeting (posture, neck, hands)

- A bone direction fixes a limb only up to its twist. Aligning a T-pose source to a rig whose elbows rest bent with
  the minimal rotation twists the arm; pin the twist with an anatomical axis (the elbow hinge) on both skeletons.
- Capture-lab subjects watch the floor. Copying their head reads as a stroke on a footballer: stabilise the head level
  around a neutral carriage and let the runtime gaze layer aim it.
- Never take the neck from a source that splits it differently (CMU lower/upper neck). Spread the chest-to-head turn
  over the neck instead, or all the flexion lands under the skull and the chin sinks into the throat.
- Fingers that only flex at the middle joints and keep the modelling spread read as a claw. A resting hand cascades
  (more flexion toward the little finger), holds the fingers together and lays the thumb along the index.
- Judge posture in close side and front views of the head, neck and hands; a full-body sheet hides all three.

## Stadium and renderer

- Coplanar-looking detail that hatches at distance is a depth problem before it is a texture problem. The viewer uses
  reversed float depth (`ReversedDepth`); every depth test, clear and sky check follows it.
- Anything fixed to swept concrete (fascias, mullions) must share the sweep's chords. Pieces on a different
  subdivision of the same arc sink into the wall and read as gaps.
- On a curve, count repeated parts (seats, railings, lamps) on the radius where they stand, never on the front line.
- A lookup table sampled with a wrapping sampler bleeds its opposite edge: the BRDF table drew a bright disc wherever
  a surface faced the lens. Clamp to the edge texel centres.
- Antialias analytic lines by the pixel's width across the stroke; its longest axis blurs every receding line.
- Judge speckle and banding in the PNG's own pixels. Inline previews are recompressed and invent both.
- Check which way a lean or tilt goes from the side, against the piece's facing. A board leaning at the players reads
  as fine from the front and is the first thing a side view shows.
- Screen content needs one aspect everywhere: derive the panel from the screen's height, then fit whole panels to
  the run. Mapping a fixed length stretches the fascia and cuts creatives at every end.
- Animation that is not part of the match (boards, flags, screens) runs on viewing seconds. On match seconds it
  strobes at cruise speed.
- Hang parts from measured geometry. A truss's two chords need not slope together, so read the builder before
  deriving a height, and test the clearance.
- Ambient occlusion is judged by numbers on a flat patch (mean and high-frequency deviation) against the capture
  without it. It must stay off emissive surfaces and add no grain to grass or concrete.
- A dark rail under a pixel beside an HDR screen resolves as dashes, whatever the depth buffer does. Draw it in the
  screen's shader, as dark as its projected width alone allows. Covered area is not enough: a band one or two pixels
  high still flips between black and grey with the pixel row it falls in. Measure every orientation (straight and
  curve), not the one that was reported. A narrow gap uses an untextured material and one unbroken quad ring.
- Run the bench on every piece whose geometry changed, not on the one under discussion.
- Every LOD keeps the silhouette parts (rails, guards). Look at each piece from both sides of its LOD distance.
- A shadow map is tested against the bounds of the largest generated ground, not the pitch. Outside it receivers
  glare and casters vanish, which reads as a torn shadow or a flat white stand.
- A lighting tweak meant for the stadium is a parameter of the shared function, never its new default. Diff the
  players, ball and turf against the previous capture: they must be unchanged to the pixel.
- Regular relief (ribs, slats) beats against pixels through every mip. Fade it by projected footprint and judge at
  native size: too late leaves arcs, too early leaves a blank sheet.
- Seat colour is judged as a mass: fifty thousand seats in a pale shirt colour read as untextured.
- A piece rebuilt from one LOD breaks the others: per-item tapers on merged strips, accents that exist only up close.

## Materials

- Do not enlarge a texture to fake variation at distance. Blades drawn six times their size read as an old console
  game. Take the variation from a blurred mip, and keep blades at their real size.
- Calibrate colour by ratios measured on several photographs (red to green, blue to green) and by luminance, not by
  eye. The turf had drifted to a dark blue green, then to lime, and both looked right alone.
- Shade is lit by the sky, so a blue sky turns black cloth navy and white paint cyan. Check a black kit and a white
  line in the shade after any lighting change.
- Cloth in the shade hides its folds: the sky lights it from everywhere. The folds need their own occlusion, taken
  from the normal map in the shader and never painted into the albedo.
- Judge sharpness on the window's own pixels. The UI's supersampling can soften the scene after it has been rendered,
  and no texture work recovers that.
- A lookup guarded by `if name in table` hides a wrong name: the redness of knees and elbows did nothing for a whole
  paint. Fail when the data is missing.
- **Feet that seem to float may be planted.** Check the sole heights with the motion audit before touching the animation:
  the culprit was a shadow map whose texels were as wide as a boot. Players and ball have a map fitted to the view, and
  `GroundContact` darkens the grass at their feet, which is all that holds them down in the shade.
- **A clipped scalp cannot be a plain mix.** Half hair and half skin, averaged in linear light, looks like pale skin with
  a tint, so black fades read as bald patches. The scalp between hairs lies in their shade: square its share.
- **Check the speed before calling a hovering man a bug.** Above about 3 m/s both boots really leave the grass for a few
  frames. The motion audit gives his speed and the height of both soles at that tick; a still picture does not.
- **An optional garment needs its own cover mark.** The skin under long sleeves was left unmarked because few players
  wear them, and it came through at the elbow with the hands on the hips. A second mark that counts only for the wearer
  costs nothing for the rest.
- **Judge a repeated wall from the pitch and from the roof.** Piers every two metres read as a barcode, and a band under
  the ceiling was hidden from both lenses. Four metres and one lit opening in two read as a concourse.
- **A shader that chooses its samples lights what nobody sees.** Writing a sample mask, or discarding, makes the card
  shade before the depth test. One soft hair edge in the shared shader doubled the cost of every stand. Cut edges go in
  `CutoutLayer`; the solid scene is drawn from what hides the most to what is hidden. Measure with
  `Tools/AssetBench/shots/cost.json`.
- **Long locks need short ones beside them.** Where the top's locks ended against clipped sides, the edge read as a bite
  out of the hair. A group of mid-length locks across the border makes it a fade.
- **A cover is one idea, not a screenshot.** A frame of the match with a gradient and the name over it was rejected at
  sight: small figures, flat light, boards competing with the title. What worked was a scene built for the picture: one
  large figure, two rim lights of opposite temperature, one glowing line that tells the story, everything else dark and
  out of focus, and a dark place left on purpose for the name. Block it out at half size and few samples (under a minute)
  until the thumbnail reads, and only then render it whole.
- **Game hair does not survive a close camera.** The cards of the player pack read as blocks two metres from the lens.
  The cover grows its own strands over the scalp, with an opaque fibre: the physical hair shader let the rims through and
  turned black hair pink.
- **The film camera sells the match, the broadcast one explains it.** From the gantry every goal looks the same. The same
  goal from knee height, with a lens that follows the ball a third of a second late, reads as filmed football, and a
  player crossing in front of it is a gift, not a fault. Film the shop's pictures with `follow` and `watch`.
- **Hair strips need a clear end.** A strip whose tip reaches the edge of its tile samples the tile below, and every lock
  ends in a dash that floats on the skin. `PAINTED` in `hair_groom.py` leaves a margin. Look at a fringe over a pale
  forehead, enlarged without smoothing: at normal size the dashes pass for stray hairs.
- **A bad pose may come from what is asked of it.** The kicks looked seated. The captured clips were crouched, but the
  larger fault was that half the balls left sideways or backwards from the chest, and the legs stretched to reach them.
  New clips alone would have been bent the same way. Measure the direction and place of the contact before animating.
- **Author the action around its one exact instant.** `author_kick.py` fits the leg to the ball at the touch and eases
  that fit out over a tenth of a second, so the keys describe a free swing and the contact is still exact.
- **A clip left out says nothing.** The packer takes `<name>_NN` only. Thirty-one of 39 kicks were skipped without a
  word, and the choice looked like a tuning fault. Count what went in; `strikes.csv` of the motion audit lists them.
- A clip that travels (a dive, a fall) has to end on a whole tick of the match. One that ended between two ticks never handed back, and the man snapped two metres to his place.
- A test that seeks to each instant cannot see how a motion ends. Play it through with one matcher (`watched` in `FallPoseTests.fs`).
- To film a fall, search with `--video-contacts` and read the `Down` lines of `contacts.txt`; `"subject": "#<id>"` in a lens file follows that player.
- A body that straightens evenly from both legs in a third of a second reads as a robot. Get-ups need one side ahead of the other, the hips up before the back and the head last, and an end pose that is about to walk, not at attention.
- Two arms held out to a man a metre away read as a sleepwalker, not an embrace. One hand to the shoulder and the other arm busy with something else reads as a greeting.
- Blend from one gesture to another by angles, not by solving a hand to two places and mixing: the two solutions can bend the elbow different ways and the hand leaves the head on its way.
