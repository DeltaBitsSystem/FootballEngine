# A7: receptions in stride and a sliding tackle that stays down

**Status: record.** The corpus meter used here was replaced by the motion audit in
[MATCH_VIEWER_LIFE.md](../MATCH_VIEWER_LIFE.md).

A6 left two contacts unverified: a pass received in stride had no motion of its own, and the sliding tackle had never
been watched on video. This step authors receptions, wires them into the matcher, and fixes the slide that the video
showed.

## The sliding tackle on video

The video tools record a contact by its second (`--video-contacts` lists them, `--video-goal-at` records around
them). Sliding tackles are rare: one in 8 matches before this change, one in 16 after it. The shoulder challenge
never appears, because no player decision proposes it (`Actions.fs` prepares standing and sliding tackles only), so it
cannot be checked on video until Core uses it.

The seed 4 slide showed two defects, both in Core's timing rather than in the drawing:

- **Too quick to the ground.** A slide prepared for 0.15 s. The viewer builds a contact over at least
  `ContactRampSeconds` (0.2 s) from its start, so the hips fell some 60 cm in about four frames. A slide from the last
  plant to the boot on the ball takes about a quarter of a second, and `SlidingTacklePreparation` is now 10 subticks
  (0.25 s). The fall now spreads over about ten frames.
- **Up at once.** Core kept the slider on the ground only until the move's recovery ended, 0.4 s after the commit,
  and then he ran again. The viewer had to stand a seated body up in a quarter of a second. A slider now stays down
  for `SlideGroundDuration` (1.2 s after the move: about 0.3 s of glide to rest and the 0.9 s get-up of a fall). The
  move keeps that end through its recovery, so he cannot tackle again while he is down. The viewer holds the slide
  while Core holds him and rises over the last `SlideGetUpSeconds` (0.8 s). Before, the slide eased out over the
  whole remaining time, which slowly stood him up while he was still gliding.

The seed 10 slide, recorded after the change: the body drops into the slide over about ten frames, sits on the
trailing leg with the leading leg out for about half a second, leans forward over the legs and stands up.

Both are behaviour changes in Core, so `dotnet fsi scripts/dev.fsx hash` changes. A slide now costs the tackler more
than a second out of play; it makes slides, already rare, a little rarer.

## Authored receptions

`Tools/MatchViewer3D/Mocap/author_receive.py` authors two receptions in Blender, in batch on a factory scene:

```
blender -b --factory-startup --python Tools/MatchViewer3D/Mocap/author_receive.py -- \
    FootballEngine.Client/Assets/MatchViewer/player.glb <out-dir> [--render <dir>]
```

Each clip is a run from `author_run.py`, at 3 and at 5.5 m/s, in which one swing of the right foot becomes a reception
with the inside of the foot. The authoring loop of `author_run.py` is now a function (`author_clip`) that both scripts
call; the six running clips it writes are byte for byte what they were.

- The foot turns out by 55 degrees and the knee pole moves out with it, so the inside of the foot faces the ball.
- The ankle meets the ball 32 cm ahead of the hip, under its own hip and 8 cm above its standing height. At the
  midline, as first authored, the receiving leg crossed in front of the standing one.
- After the touch the foot gives with the ball, drawing back to 16 cm ahead of the hip, and returns to the stride
  before the landing takes over.
- The head pitches down by up to 24 degrees from 0.4 s before the touch, holds briefly and comes back up. The neck
  takes half of it.
- The arms open by 16 degrees and keep half their swing. The chest leans 4 degrees further over the ball.

The legs are solved and baked exactly as the runs are, and report the same checks: bake error under 1e-5, planted leg
extension 0.908, no slip of a planted ball, no ball below the pitch. The clips carry the frame of the touch, which
`build_motion_db.py` packs into the contact byte (bit 2 left, bit 3 right) in a `receive` family. The matcher mirrors
the family, so either foot receives.

## Wiring

- **Database.** `MotionDatabase` accepts the touch bits, and the mirror swaps them with the planted bits.
- **Matcher.** A marked touch is held like a captured strike, with its family. A reception task ahead is played the
  way an announced kick is: the matcher enters the clip so its touch frame lands on Core's contact. A reception is
  chosen by its approach speed only, and only within `ReceptionMaxSpeedMismatch` (1 m/s) of the receiver's speed. A
  walking receiver played at a jog's stride would slide his planted foot.
- **Receptions never reached the viewer.** Core publishes a reception at the touch: available on the next tick, which
  is also its contact tick. The planner kept a task only while its contact was still ahead, so no tick ever had it.
  The A5 note that the receiving touch comes from this evidence was wrong: no reception ever moved a foot. Now:
  - a reception first seen on its contact tick enters the plan as a marker, with no reach (weight 0), for that tick
    only;
  - the matcher looks ahead one tick at a time rather than one search interval, which stepped over the single tick
    three times in four;
  - the matcher checks that the task still stands in the plan of its contact tick too.

  As a first try, the marker reached for the contact point after the touch. It dragged the foot back to where the
  ball had been, and the corpus counted 21 pops.

The receiver's speed at the touch over the first half of seed 1 (426 receptions): 71 under 1 m/s, 131 from 1 to 2,
82 from 2 to 3, 105 from 3 to 4, 20 from 4 to 5 and 17 faster. The two clips cover the receptions from 2 to 6.5 m/s,
about half of them.

## Measurements

- Tests:
  - "a right-foot reception announced at 3 m/s", "a left-foot reception announced at 5.5 m/s" and "a right-foot
    reception announced at 0 m/s" publish the task for the contact tick only, as Core does. The first two play an
    authored reception whose touch frame lands within 1.5 frames of the contact, and the third plays none.
  - Restoring the search-interval stride, the stand check at the current tick only, the mirror without the touch
    swap or dropping the speed limit each fails at least one of them.
  - "a reception published at the touch reaches the plan of its contact tick" fails with the old planner condition.
- Corpus meter, first half of seed 1 (`motion-corpus/matched-a7.json`, against `matched-a6.json`), same windows:

  | | A6 | A7 |
  |---|---|---|
  | Pops, all windows | 3 | 2 |
  | Shot window | 2 pops, peak 799 m/s² | 1 pop, peak 416 m/s² |
  | Skate | 0 m | 0 m |
  | Strikes and receptions played | 21 | 357 |
  | Median boot error at carry touches | 7 mm | 6.5 mm |

  The meter read a pose's contact bits from the unmirrored database, and a touch played on a mirrored clip indexed
  past its end. It now reads the database the matcher plays.
- The engine hash changes with the slide timing; see the commit.

## What is missing

- Receptions under 2 m/s, about half of them, still have no authored motion: a standing or walking reception needs
  its own clip, not a running cycle.
- Receptions are only with the inside of the foot, from a ball arriving ahead. There is no sole trap, thigh or chest
  control, and no reception that turns the body.
- The touch frame lands on Core's contact, but Core publishes the touch with no lead. The matcher sees it only
  within its presentation delay, so a reception may enter its clip late and play part of the reach.
- The shoulder challenge is never chosen by Core.
- At a ball touch's contact the knee still reaches 400 to 660 m/s² in the dribble touch test.
