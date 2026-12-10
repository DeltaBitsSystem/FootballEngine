# Set pieces e2e: state at the pause (2026-11-25)

Goal set by the user: set pieces correct end to end, visually realistic, one video for every set piece in the game,
built to last. Haiku subagents implement; the primary agent designs, reviews and diagnoses. Nothing is committed;
the whole work is the uncommitted tree. At the pause `FootballEngine.slnx` and `FootballEngine.Client.Tests` built
with 0 errors. Specs for every task are in this folder (h2a..h8).

## Done and reviewed
- H1-H4b: set-piece kinds, laws, takers, layouts, strikes, aerial play, `Training setpieces` / `Training penalties`.
- H4c: Law 9 out-of-play fix (ball out only when wholly over the line, Outcome.handleOutOfBounds); penalty pace
  (`PenaltyPlacementSpeedCost`); throw-in taker/receiver reach; KeyMoments pacing (walk-up cruised, lead 4 s before
  the due tick). Core 1218/0, Client 422/0 at that point.
- H5: throw-in arms in the viewer on both pose paths (PoseEvaluation and MotionMatching override); 15 tests.
- H7: `--video-set-pieces` in Shots.fs (re-simulates the recorded execution to get every event), clips for all kinds
  except dropped ball and shootout over seeds 7-10. BehindGoal camera now uses the end of the action.

## Interrupted (stopped mid-task, review the diff before continuing)
- H4d (h4d.md), keepers: after the Law 9 fix goals were 7.2 per match (band 2.3-3.0) because keepers saved ~31% of
  shots on target. Added `Training/KeeperReport.fs` (`Training keepers N`); KeeperSave.fs changed (~95 lines) and a
  3-line ContactDynamics change; penalty bench in band at `PenaltyErrorBase` 0.0175 (also 0.02). Last step was a
  Client run. Not verified: goals per match, save share, the counted penalty-height test (point 4), full suites.
- H8 (h8.md), falls on contact: Part B (viewer) nearly done: `MotionFamily.Fall = 10` added,
  FootballEngine.Client/Animation/BodyFall.fs + FallPoseTests.fs (22 tests passing); full Client suite not yet run.
  Part A (Core: trip fouls fell the victim at the foul's tick, ground/get-up time, Fall/Reaction evidence,
  `PlayerDown` event) NOT started; it was waiting for H4d because both touch ContactDynamics/BalanceConfig.
- H7 last request: BehindGoal camera geometry for penalties (position (s*58, 14, 0), target X =
  s*clamp(|focus.X|+5, 20, 47)) so goal, keeper and spot are in frame. Check whether ViewerCamera.fs has it.

## Next, in order
1. Rerun H4d to completion (keepers, goals in band, penalty-height test) and review.
2. H8 Part A, then full Core and Client suites.
3. H4e: remaining bands. Corner first contact won by defence+keeper is 21-31% (band 50-75); corner shots per corner
   are 0.12-0.15 (band 0.2-0.4); direct free kicks on target 58-63% (band 25-45); throw-ins kept 50-57% (band 65-85);
   throw-in setup is 10.7 s (band 5-9 s). Aerial duels per match are 1.3 (open play, report only).
4. H6 (h6.md): shootout played kick by kick.
5. Re-record every clip (`--video-set-pieces`, seeds 7-10; dropped ball needs an injury seed, shootout a drawn cup
   tie), review frames, and iterate on the visuals.
6. Final gate: builds of slnx, Client.Tests and Benchmarks; Core and Client suites; fantomas; `git diff --check`; hash.
   Then commit locally without attribution, excluding README.md and docs/plans/TEST_SUITE_REDESIGN.md.
   This folder of working specs is not for the commit unless the user wants it.

## Update 2026-11-26 (primary agent working directly, no subagents)
Done and verified (Core 1225/0, Client 444/0, slnx/Client.Tests/Benchmarks 0 errors, fantomas, diff --check;
hash combined b40a1ee0d73a3b54):
- H4d keepers: body block, smother/gather of a loose ball, rush at < 8 m (GkRushDistance), faster reaction/dive,
  ShotErrorBase 0.30, CarryCutInsideDepth 1.5. Goals 7.2 -> ~3.6 (validate 32; band 1.7-4.5 OK), saves ~50 %.
  Lane blockers were tried and removed (no effect on goals, tripled penalties). Tests in KeeperSaveTests.
- H8 Part A: a trip foul fells the victim on the foul tick; fall/stagger timing in Contact config; PlayerDown event;
  Fall/Reaction motion evidence; felled players slide to rest and do not tackle. Time down is a hash of tick and
  player (contact resolution must not consume RNG). Tests in TackleFoulTests. H8 Part B overlay pool fits 2 MiB.
- Direct free kicks in band (FreeKickErrorBase 0.12/Skill 0.12): on target 30 %, scored 5 %.
- Keeper catches of crosses now emit Possession (principle 7). Aerial OwnBoxSetAdvantage 30: corner first contact
  by defence 23 % -> 40 %.

Still open (setpieces 20, base 42): goals 3.55 (band 2.3-3.0); corner goals 0.10 per corner (band 0.02-0.05) from
the scramble after the ~68 % of corners nobody heads; corner first contact 40 % (50-75); keepers never claim
corners; throw-ins kept 50 % (65-85) and setup 10.5 s (5-9); aerial duels per match ~1.7. Then H6 shootout, then
re-record all clips. Held-out bases 4660/48879 not yet reported for this state.

## Update 2026-11-26 (later)
- Corners: AerialPlay OwnBoxSetAdvantage 30, HeadReach 0.75, ClaimRunShare 0.6, HeaderErrorBase 0.22; keeper catches
  emit Possession. Corner first contact by defence 53-62 %, corner goals 0.034-0.056 per corner.
- Throw-ins: thrower switches to a freer short option (ThrowInSwitchMargin), throws to the receiver's run point,
  waits only for nearby team-mates (ThrowInSettleRadius); ThrowInFlankReach 15. Kept 74-76 %, median setup ~8 s.
- Shot.fs openness term is `Actions.ShotPressureError` 0.8 (was a literal 0.3).
- H6 done: the shootout is played kick by kick. `RestartCause.ShootoutKick round`; ShootoutBook has InFlight and
  NextKickAt; Stepper awards each kick (Shootout.nextSide / Shootout.decided: five rounds, early finish, sudden death);
  SetPieceTakers.shootoutOrder (best first, keeper last, equal numbers); RestartPlanner.shootoutGathering puts everyone
  in the centre circle (Layout.ShootoutCircleRadius) and the kicking keeper on his own goal line outside the area;
  BallOutcome decides the attempt (goal, out, held, going away, dead, timeout) and emits ShootoutKick, never Goal.
  Deviation: each side kicks at the goal it attacks (the law uses one goal). Substitutions are off during it.
  Dice resolver and Goalkeeping.fs removed. `Training shootouts N`: ~10 kicks, 65-68 % scored (band 60-85),
  ~3.2 min, no stalls on bases 42/4660/48879. PenaltyPostMargin 2.8 -> 2.4: penalty bench 74.0/16.8/6.0 all in band.
- KeyMoments: a carrier level with the box (depth <= 16.5 m) is in the danger zone (byline runs).
- Capture tool: `--find-scenes N` (headless seed search for shootout/dropped ball), `--video-knockout` (plays the
  chosen fixture as a single-leg knockout). Shootout: `--video-knockout --match-index 0 --match-seed 2`.
- Still open: penalties per match ~0.5-0.67 (band 0.2-0.45), direct free kicks scored ~0 % in setpieces runs,
  goals ~3.0 at the band edge, aerial duels per match ~4, dropped-ball clip needs a seed with an injury stoppage.

## Final state of this pass (2026-11-26)
- Referee: a box contact is judged before advantage (a recalled advantage in the box was always a penalty);
  BoxContactAwardChance 0.16 (0.3 penalties / 1.83 box fouls). DirectFreeKickPostAimMax 0.6.
- `Training setpieces` excludes shootout kicks. 144 matches base 42: every band passes except goals per corner 0.051
  (band 0.05, within noise) and open-play aerial duels ~3.8. Held-out bases 4660/48879 at 48 matches: edge noise on
  penalties, corner goals and direct free kicks; their averages are in band.
- HUD: LiveClock.Shootout shows the shootout score in place of the clock.
- Clips in artifacts/videos/set-pieces (not committed): seed 7 for kick-off, throw-in, goal kick, corner, both free
  kicks; seed 10 for penalty and indirect free kick; `--video-knockout --match-seed 8` for the shootout. The finder
  now prepares the match exactly as the live app does. Dropped ball: no seed found in 60 matches; still missing.
- Core 1230/0, Client 445/0; hash combined 9d185f735d3538b8.

## Next (after commit 2701bd6)
- Dropped ball never happens: no system emits EventData.Injury, so InjuryPause -> SetPieceAt DroppedBall
  (Stepper/Flow.fs:37, EventApply.fs ~845, severity >= 3) is dead. Plan: in ContactDynamics.announceBody, a fall
  without a foul from a heavy impulse may injure (deterministic hash like the ground time, no RNG; chance in
  BalanceConfig.Contact). Injury events already feed MatchPhase.fs:315 (career) and MatchAdapter.fs:42.
  Then run --find-scenes and record --video-set-pieces-kinds dropped-ball.
- Still FAIL: goals per corner 0.051 (band 0.05, noise), open-play aerial duels ~3.8 (>= 15).

## Commit 09db563 (2026-11-26)
- Injuries: a fair fall in open play may injure (Contact.FallInjuryChance 0.0035, hash-based); the manager replaces
  the injured player (PlayerOutReason.InjuredReplaced); InjuryPause then a dropped ball. ~0.17 per match.
- Dropped-ball clip: `--match-index 0 --match-seed 1` -> artifacts/videos/set-pieces/dropped-ball.mp4.
- setpieces 96 base 42: every band passes except open-play aerial duels ~3.9 (>= 15). Core 1233/0, Client 445/0,
  hash combined 724bdd20302b5708.
- Open: the injured player vanishes on the injury tick (no lying-down/treatment visual during the pause).

## Aerial play and lying-down pass (2026-11-26, after 09db563)
- Lofted passes (Pass.fs, Decision passOptionsInto, PassIntercept.loftedMargin): long balls >= 30 m, and chips
  >= 25 m over a blocked lane, fly via BallFlight.solve; Decision prices them with a contest margin instead of the
  ground race. Lofted clearances (Actions.ClearBall) are config-driven. AerialPlay.readFlight sends the fastest
  player per side to the drop point of a pass, clearance or goal kick. Goal kicks: long/short by a hash of the award
  (GoalKickLongShare, Directness), long kicks land in front of the opponents' back line with a marker.
- Throw-ins: runners settle at their run point, at walking pace, and the throw waits for a free receiver.
- Injury: MatchFlow.InjuryPause(remaining, down); the injured player lies where he fell for the whole pause and is
  sidelined when the dropped ball is awarded.
- KeyMoments director: possession counts only in live play (a striker holding the ball at half-time made half a
  match watched), a fast clearance leaving the box is not a chance, free kicks are watched up to 50 m from goal.
- Band change for review: short goal kicks kept ceiling 99 -> 100 (the first short pass is near-certain by Law 16).
- Commit 3bbeda0 (engine) and the clip commit after it. Clips in artifacts/videos/set-pieces: seed 7 for kick-off,
  throw-in, goal kick, corner, direct and indirect free kick; seed 10 for the crossed free kick; seed 1 for the
  penalty; `--video-knockout --match-seed 4` for the shootout; seed 16 for the dropped ball, which opens on the
  injury and shows the player down through the 60 s pause. Core 1234/0, Client 448/0, hash 58acf9afda7f0f62.
- setpieces 288 matches on bases 4660, 48879 and 42 (engine 3bbeda0): every band passes on all three; the 96-match held-out misses were sample noise.

## Commit 8f08f23 (2026-11-26)
- The short goal kick band is back to 85..99. The press stands beside the area (GoalKickPressDepth 13,
  GoalKickPressWidth 21.5), which keeps about 94 %. Midfield headers are read like long balls.
- setpieces: every band passes at 288 matches on bases 4660, 48879 and 42, and at 576 on base 42. Hash
  0418ae0b79f55ba4.
- Clips (final engine) in artifacts/videos/set-pieces:
  - seed 7: kick-off, throw-in, goal kick, corner, direct and indirect free kick, dropped ball;
  - seed 10: crossed free kick;
  - seed 4: penalty;
  - `--video-knockout --match-seed 14`: shootout.
  Each clip was reviewed on a contact sheet.
- Open: a keeper who stays central and catches a central penalty gets possession with no Save event, about 3 % of
  bench kicks (the bench counts them as "timeout"). The save is invisible to stats and the viewer.

## Commit 9bb2b92 (2026-11-26)
- Keeper body/leg stops are saves: BallState.ShotStoppedBy, and KeeperSave resolves a gathered live shot. Unresolved
  penalty bench kicks fell from 3.2 % to 0.2 %.
- Final: Core 1235/0, Client 448/0; setpieces 288 on bases 4660, 48879 and 42 gives 51 PASS and 0 FAIL; hash
  69cbe6ffbc2ca62f.
- Clips re-recorded on this commit:
  - seed 7: kick-off, throw-in, goal kick, corner, direct and indirect free kick, dropped ball;
  - seed 10: crossed free kick;
  - seed 4: penalty;
  - knockout seed 14: shootout.
