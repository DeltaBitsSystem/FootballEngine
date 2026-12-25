# A4, first step: captured kicks timed to Core's strike

> Superseded on 2026-12-24. The CMU kicks and the detection of strikes by foot speed described here are gone: the kicks
> are authored, their touch frame is marked in the clip, and the player turns to the ball's line before he strikes it.
> See `docs/MATCH_VIEWER_LIFE.md`. What follows records the first version.

Before this change a pass or a shot was drawn as locomotion plus an IK swing of one leg. The torso stayed upright,
the arms hung, and there was no plant foot or follow-through. Now, when Core announces a strike, the matcher plays a
captured kick from the CMU data, and the kick's contact frame lands on Core's commit.

## How it works

- **Strike detection** (`MotionFeatures.build`). In clips of the `kick` family, a strike is a local peak of sole speed
  of at least `StrikeMinFootSpeed`. The other foot must be planted at that frame. The striking sole must be below
  `StrikeMaxContactHeight` and never swing above `StrikeMaxSwingHeight`; this drops the martial arts front kicks of
  subject 144. Strikes closer than `StrikeSeparationSeconds` count once. Each strike keeps `StrikeLeadSeconds` of
  approach and `StrikeFollowSeconds` of follow-through.
- **Mirroring** (`MotionFeatures.withMirroredActions`). The capture kicks mostly with the right foot. Each kick clip is
  also appended reflected across the sagittal plane, so the left foot has the same repertoire. The reflection works on
  world transforms with a per-joint bind correction, and reflecting twice gives back the capture.
- **Selection** (`MotionMatcher.chooseStrike`). Core now publishes the intended ball velocity with the prepared
  strike (`FootContact`), so the overlay carries `Power` before contact. The matcher picks the strike of the same foot
  whose swing speed is closest to `Power / StrikeBallPerFootSpeed` and whose approach speed is closest to the player's.
- **Timing** (`MotionMatcher.actionStep`). The clip is entered so that its contact frame arrives at `CommitAt`. The
  playback rate is held within `StrikeMinRate` and `StrikeMaxRate`. A task cancelled before contact stops the kick.
  After the follow-through, the search takes over through the usual inertialized switch.

Detection finds 22 strikes, 11 per foot. The strongest come from CMU trials 10_01 to 10_06 and 11_01, with swings of
11.5 to 14.4 m/s. Softer ones come from 143_24, with swings of 5.7 to 12.5 m/s.

## Measurements

The corpus meter covers the first half of seed 1 (`matched-a4.json`). It is compared with the same tree measured just
before this change. The committed `matched-a3.json` (0.13 m of skate, 4 pops) predates later engine changes, so it is
not a like-for-like baseline.

- Skate and pops are unchanged from the tree before this change: 0.03 m of skate and 6 pops in total.
- Every strike Core announced inside a measured window played a captured kick: 14 strikes, for 9 pass contacts and
  5 shot contacts.
- The maximum contact error per window did not improve. Debug output from the meter shows the strikes themselves
  reach the ball within 0 to 13 cm. The large errors, 0.5 to 2.5 m, come from `PhysicalContact` targets, which ask for
  a body contact rather than a boot on the ball, and from one carry touch planned 2 m away.

The close-up capture of the first goal of the demo career shows the change. The shooter plants the standing foot,
opens the opposite arm for balance and turns the torso over the ball, and the kicking leg rises after contact.

## Tests

In `FootballEngine.Client.Tests`:

- `MotionMatching`: both feet have strikes, and each mirror strikes on the same frame with the other foot at the
  same speed. Removing the contact swap fails this test.
- `MotionMatching`: reflecting twice gives back yaw, pelvis, contacts and every joint rotation.
- `MotionMatching`: an announced strike plays a right-foot kick whose contact frame is within 1.5 frames of the
  commit. Disabling the entry fails this test. Holding the playback rate at 1 does not fail it, because in this
  scenario the entry frame already lands the contact on time.
- `ProceduralMotion`: the checkpoint round trip now carries a strike in preparation. Dropping either `Power` or
  `Family` in the codec fails it.

## What is missing

- The A4 target is a contact error below 3 cm, within one frame, for pass, shot, reception and tackle. It is not met.
  Receptions and tackles still use locomotion plus IK, and body contacts are not yet a separate kind of task.
- There are only 11 strikes per foot. No captured volley, chip or outside-of-the-foot pass exists, so those play the
  nearest instep kick.
- Holding the playback rate at 1 passes the timing test, so no test yet covers the case where the warp matters.

The engine hash is unchanged (`da8ff226409d5dac`). The intended velocity is published as motion evidence only, and
the hash does not include motion evidence.
