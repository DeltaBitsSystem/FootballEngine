# A6, first step: authored jogging, running and sprinting

**Status: record.** The corpus meter used here was replaced by the motion audit in
[MATCH_VIEWER_LIFE.md](../MATCH_VIEWER_LIFE.md).

Core sprints at 8.5 m/s. The fastest running in the CMU capture is trial 143_01, at 6.4 m/s for under a second, and
the matcher may only play a clip up to 25 % faster. A player at full speed was therefore drawn at most at 8 m/s of
stride on a short capture, and his planted foot slid about half a metre per step (57 cm in the test below). A jog
played captured runs whose stride is not Core's.

## The authored clips

`Tools/MatchViewer3D/Mocap/author_run.py` authors six cycles in Blender, in batch on a factory scene, so the author's
own scene is never opened:

```
blender -b --factory-startup --python Tools/MatchViewer3D/Mocap/author_run.py -- \
    FootballEngine.Client/Assets/MatchViewer/player.glb Tools/MatchViewer3D/Mocap/authored [--render <dir>]
```

Two jogs, at 3 and 4 m/s, and four runs, at 5.5, 6.5, 7.5 and 8.5 m/s, with six cycles each. The motion is our own,
set from published running and sprint measurements rather than copied from any capture. Gait parameters are keyed at
3, 5.5 and 8.5 m/s and interpolated between.

- **Cadence and stride.** Each step lasts a whole number of frames, closest to Core's `Gait.cyclesPerSecond` for the
  standard morphology, and the stride keeps Core's length. Played at Core's cadence, the clip covers exactly the target
  speed. Whole frames matter because the matcher reads a clip's cadence from its touchdown frames: steps of 15.3
  frames, measured as 15 and 16, swung the playback rate by 3 % each step. At 8.5 m/s the cycle lasts 0.5 s.
- **Legs.** Blender's IK on each shin, aimed at an empty for the ankle with a knee pole, solves the leg. The pole angle
  is chosen by measuring the solved knee against the planned one.
  - In stance, the ball of the foot stays fixed on the pitch. The foot lands on the forefoot, rolls flat and rises
    over the ball for the push-off.
  - In swing, the ankle follows hip and knee angle curves:
      - heel recovery folds the knee while the thigh is still behind;
      - the thigh drives to 42 degrees at a jog and up to 75 at a sprint, with the shank hanging under the knee;
      - the thigh drops back before the knee opens.
  - From three quarters of the swing, the ball of the foot is steered onto its touchdown point by a Hermite curve. It
    starts from the swing's own position and speed, and ends with no speed over the ground and 0.3 m/s downward. The
    angle curves alone brought a jog's ball to the pitch four frames early, where it skated at 3 to 4 m/s, and every
    clip landed with the ball still moving 2 to 4 m/s over the ground.
  - Two passes of a binomial filter smooth the first half of the swing and fade out before touchdown. The swing met
    the stance with matching speed but not acceleration, and the knee jerked at every toe-off (460 m/s² at the knee,
    168 m/s² after). The filter never touches a stance frame, and it no longer smears the landing.
  - A swing foot never takes its ball below its standing height.
  - Feet and toes take their orientation from empties through Copy Rotation. The toes stay flat while the ball is
    planted and ease into following the foot over a fifth of the swing either side. Switching at once flicked them
    22 degrees in a frame. The foot's pitch speed is continuous through toe-off and touchdown.
- **Contact** lasts 0.20 s at 3 m/s, 0.13 s at 5.5 m/s and 0.10 s at 8.5 m/s. The hips run low enough that the planted
  leg stays under 91 % of its reach. The viewer's soft leg solve eases the last 4 % of stature before full reach: a
  jog planted at 93.5 % slid as the foot lock took over, and further out the knee snapped at push-off.
- **Trunk and arms.**
  - The pelvis turns 6 to 9 degrees and drops on the swing side.
  - The chest turns against the pelvis and leans forward 3 degrees at a jog and up to 9 at a sprint.
  - The body falls about 6 cm at midstance.
  - The arms swing against the legs, from 35 degrees forward and 28 back at a jog to 70 and 45 at a sprint. The elbow
    holds near a right angle at a jog and opens to 85 degrees in front and 115 behind at a sprint.
- **Bake and export.** The cycle is baked with visual keying and the constraints are removed. Each joint's world
  rotation since rest is written as a quaternion in glTF axes. Every clip reports its bake error (under 1e-5), the
  largest planted leg extension (0.91) and the ball's slip in stance (0). Two runs give identical output.

`build_motion_db.py` packs `authored/{jog,run}_*.json` after the CMU clips in the `locomotion` family. They go through
the same root, heading and local-rotation steps as the capture. No authored frame needs a spike repair. The CMU part of
the database is byte for byte what it was.

The stance labels come from the authored plan, not from foot heights. A planted label runs from touchdown until the
heel leaves the pitch. From there the foot turns about the ball and no longer holds the midfoot point that the
viewer's foot lock anchors.

### Defects the jogs exposed in the authoring

- **Phase at a cycle boundary.** A touchdown time built as a multiple of the period could land a hair below the cycle
  boundary and read as the end of the swing. The right leg's 4 m/s swing aimed at the wrong ankle, and its thigh turned
  51 degrees in one frame. The phase now snaps to 0 there. The database builder had repaired 36 frames of it as capture
  spikes; it now repairs none.
- **Landing.** See the swing above: the planted sole slid 24 cm with the phase defect, then 1.4 to 1.6 cm with the
  smoothed landing, and stays under 1 cm now.

## Fixes the clips exposed in the matcher

Short sprint stances and the new clips surfaced three defects in `MotionMatching.fs`. Two of them were already there
for the capture.

- **End of stance in float32.** The hold a stance has as it ends was measured at `End - 1e-3` frames. Past global frame
  16384, float32 cannot represent that offset, so the measurement fell on `End` itself and read as no hold. A planted
  foot then let go in one frame. It is now measured at the float just below `End`. This bug was present for every CMU
  clip after the first 16384 frames.
- **A landing foot across a switch.** A foot planted on both sides of a switch kept its anchor, but a foot still
  ramping into its lock received a fresh anchor and a fading offset. As the new lock took over, the target slid by 1
  to 2 cm. Now a landing foot keeps its anchor and its ramp.
- **Push-off.** A stance now ends where the capture lifts the foot beyond the leg's reach of its anchor, if that comes
  before the label ends. Holding the anchor there straightened the knee and the foot still fell short. The release then
  fades the foot out.

Each fix is caught by the tests on the final database:

- Undoing the reach end makes the planted sole at 4 m/s drift past 1 cm.
- Undoing the landing anchor does the same.
- Restoring the `1e-3` offset brings back a knee pop, and the sprinting foot slides.

## Knee swings under ball touches

A corrected corpus meter (below) showed the knee swinging 20 to 45 cm sideways in one frame during dribbles and shots,
up to 1509 m/s². The captured knee was smooth; the viewer's leg solve moved it.

- **Pole.** The IK pole of a leg with a ball task was the captured thigh's offset from the line to the task target.
  When the task pulled the foot away from where the capture had it, that offset measured the miss, not the knee, and
  swung with the target. The bend is now measured against the captured leg's own hip-to-ankle line.
- **Knee hinge.** A nearly straight leg has no bend, so the solve fell back to the smallest rotation and the knee went
  wherever the captured plane left it. Legs now have an anatomical hinge, as the arms already had, read from the
  thigh's bind. The pole adds the direction the thigh faces, weighted as a bend of about 10 degrees
  (`MatchingConfig.KneeFacingWeight`), so a straight leg keeps facing where its thigh faces.
- **Task ramp.** A ball task took the foot from the capture on a linear ramp, which steps the foot's speed on its first
  frame: 515 m/s² at the knee for a touch 40 cm from the captured foot. The ramp is now eased.

The test "ball touches reaching away from the captured foot never swing the knee" plays twelve touches at every phase
of a 2 m/s stride. With the old pole the knee reached 1617 m/s²; with the fix it stays under 700.

## The corpus meter

Two defects in `Tools/MatchViewer3D/MotionCorpus.fs` hid or invented pops.

- **Joints.** It read world matrices by skin joint index, but they are stored per node. It measured the first 60 nodes,
  which left out the shins, feet and toes and counted helper nodes instead. It now maps each joint to its node.
- **Order.** In each tick it judged carry touches at Core's contact instant before the display frames earlier than
  that instant. The matcher plays forward, so an earlier frame after a later query rebuilt that actor's chain from its
  anchor with plans published since, and the next frame came from a different chain. That was the 1297 m/s² hand pop in
  a dribble. Touches are now judged after the frames before them.

## Measurements

- `MotionMatching` tests, with the old database and the new one:

  | Test | Old database | New database |
  |---|---|---|
  | A root running at 8.5 m/s plays an authored clip at a mean stride speed of 7.7 to 9.3 m/s | Plays CMU 143_01 | Passes |
  | A steady 4 m/s root plays an authored jog at 3.6 to 4.4 m/s | Plays CMU runs | Passes |
  | Planted sole slide at 8.5 m/s | 57 cm | Under 1 cm |
  | Planted sole slide at 4 m/s | Over 1 cm | Under 1 cm |

  The slides are measured while the clip labels the foot planted.
- Corpus meter, first half of seed 1 (`matched-a6.json`, against `matched-a5.json`). A5 was measured with the meter's
  joint defect, so its pop count is not comparable:

  | | A5 | A6 |
  |---|---|---|
  | Skate | 0.03 m | 0 m, in every window |
  | Pops, all windows | 3 (old meter) | 3 |
  | Sprint window | 0 pops, no skate | 0 pops, no skate, peak joint acceleration 255 m/s² |

  The dribble window, which held four pops before the knee and meter fixes, has none (peak 307 m/s²). The three left
  are the striking foot of a shot (two frames, up to 799 m/s²) and of a tackle (413 m/s²), moving about 6 m/s with
  no jump in position. The eased task ramp raised the shot's peak from 586 m/s², as a smoothstep runs 1.5 times
  faster than a linear ramp at its middle. Carry touches keep their median boot error of 7 mm.
- The engine hash is unchanged. Nothing in Core changed in this step.

The stadium probe now has a sprint pace (`MATCHVIEWER_PROBE_GAIT=sprint`, with `MATCHVIEWER_PROBE_CAMERA_SCENE=motion`
and `MATCHVIEWER_PROBE_VIEW=close-up`). Its native capture shows the player accelerating into the authored sprint:

- the trunk leans forward;
- the arms drive against the legs, with the front fist at chin height;
- the heel recovers high behind;
- each stride has a flight phase with both feet off the pitch.

A jog pace (`MATCHVIEWER_PROBE_GAIT=jog`, 4 m/s) shows the authored jog in the same camera:

- the arms swing against the legs with the elbows near a right angle;
- the heel recovers behind at knee height;
- the foot lands under the knee rather than reaching ahead of it;
- there is a short flight between steps.

## What is missing

- There is no authored acceleration, curve or deceleration. A sprint start blends from captured runs into the cycles.
- A sprint stance is shorter than the lock's 3-frame ramp, so the lock rarely reaches full weight at top speed. The
  clip itself holds the ball still and the playback rate matches the root, which is why the foot does not slide. The
  lock adds little there.
- At a ball touch's contact the knee still reaches 400 to 660 m/s² in the touch test, above the meter's pop, with or
  without the old pole. The cause is not found yet.
- Receptions still have no captured or authored trap. [MOTION_RECEPTION_A7.md](MOTION_RECEPTION_A7.md) adds them.
- The sliding tackle and the shoulder challenge are still not verified on video. A7 records the slide and fixes its
  timing; Core never chooses the shoulder challenge.
