# Set pieces: realism and completeness review (2026-11-26)

This review checks the goal "every set piece in football, taken correctly, with a clip each, and nothing missing".

Commits:
- eb93eff: kick-off law gate
- 123c708: law gate for every distance law, aim floor, short free-kick clip, completeness tests
- 2f24d8e: dropped-ball clip cuts the treatment, minimap moved off the goal
- 9fe43f1: the injured player is framed and stays down through the stoppage

## 1. Completeness, checked by tests

All clips were recorded again on the b7eb4b3 build (event hash 2cdec5dd0d19c6c2), with the officials drawn and the
staged get-up.

| Law | Restart | Engine | Clip (artifacts/videos/set-pieces) | Source |
|---|---|---|---|---|
| 8.1 | Kick-off | `KickOff` | clip-setpiece-kick-off.mp4 | match 0, seed 26 |
| 15 | Throw-in | `ThrowIn` | clip-setpiece-throw-in.mp4, -closeup.mp4 | match 0, seed 26 |
| 16 | Goal kick | `GoalKick` | clip-setpiece-goal-kick.mp4, -closeup.mp4 | match 0, seed 26 |
| 17 | Corner kick | `Corner` | clip-setpiece-corner.mp4, -closeup.mp4 | match 0, seed 26 |
| 13 | Direct free kick, shot over the wall | `FreeKick` / `Direct` | clip-setpiece-free-kick-direct.mp4 | match 0, seed 26 |
| 13 | Direct free kick, crossed | `FreeKick` / `Crossed` | clip-setpiece-free-kick-crossed.mp4 | match 0, seed 26 |
| 13 | Free kick played short | `FreeKick` / `Short` | clip-setpiece-free-kick-short.mp4 | match 0, seed 26 |
| 13 | Indirect free kick | `IndirectFreeKick` | clip-setpiece-indirect-free-kick.mp4 | match 0, seed 28 (seed 26 no longer has one) |
| 14 | Penalty kick | `Penalty` | clip-setpiece-penalty.mp4 | knockout, match 0, seed 27 |
| 8.2 | Dropped ball | `DroppedBall` | clip-setpiece-dropped-ball.mp4 (close-up camera) | match 0, seed 26 |
| 10.3 | Kicks from the penalty mark | `ShootoutKick` cause | clip-setpiece-shootout.mp4 | knockout, match 0, seed 27 |

The wide camera shows the whole box but makes a throw or a corner kick small. The throw-in, goal kick and corner also
have a close-up clip of the same restart, which shows the taker, the hands or foot and the ball.

The table is enforced by tests, not just listed:

- Core, `SetPieceLawTests`, "the planner's layouts for every kind satisfy every rule". It reads the `SetPieceKind` union
  cases and fails unless every kind has a planned layout that passes every rule. It also fails unless every
  `FreeKickPlay` (Direct, Crossed, Short) is produced and checked.
- Client, `SetPieceClipCatalogueTests`. It reads the `SetPieceKind` and `FreeKickPlay` union cases and fails unless each
  one, plus the shootout, has a clip name in `Shots.setPieceKinds`.

A new restart kind or free-kick play therefore fails both suites until it has a layout and a clip. A VAR overturn
restarts with the kind of the original decision (Law 8), so it needs no kind of its own.

## 2. Taken correctly: real positions when each restart is struck

Run: `dotnet run --project Training/Training.fsproj -c Release -- laws 48 --seed-base B` (48 full matches per base).

At every restart contact the bench measures where the players actually stand, not where they were planned to stand,
against the law of that kind. It allows 0.5 m of tolerance. Each breach is classed by:

- whether the referee was still waiting ("settled"), past the setup cap ("past-setup"), or at the lawful wait bound
  ("at-bound");
- what the offender was doing (retreating, standing or approaching).

Lawful share at the kick, after a3d4dc9:

| Kind | Before 123c708 | 42 (n) | 4660 (n) | 48879 (n) |
|---|---|---|---|---|
| Corner | 100% | 100% (346) | 100% (304) | 100% (324) |
| Dropped ball | 100% | 100% (10) | 100% (6) | 100% (11) |
| Free kick | 97.0% | 100% (1092) | 100% (1115) | 100% (1036) |
| Goal kick | 100% | 100% (563) | 100% (572) | 100% (543) |
| Indirect free kick | 90.6% | 100% (127) | 100% (110) | 100% (111) |
| Kick-off | 69.6% | 100% (220) | 100% (244) | 100% (229) |
| Penalty | 100% | 100% (34) | 100% (24) | 100% (17) |
| Throw-in | 99.1% | 100% (1072) | 100% (1105) | 100% (1067) |

No breach remains in about 10,000 restarts. The worst distance at a kick is 0.17 m inside, at kick-offs, within the
0.5 m tolerance.

The last breaches each had a separate cause, all fixed in a3d4dc9:

- A target cut back to stay within reach could land inside 9.15 m. Every opponent mark now goes through one law guard
  (`SetPieceLayout.opponentMark`) after the reach cut.
- After authorization a marker follows his runner. At a throw-in that pulled him inside 2 m. The followed point now
  goes through the same guard.
- Throw-in opponent marks sat on the touchline beside the thrower. They are now 1 m inside it
  (`ThrowInOpponentInset`).
- A sidestep round the thrower could bend off the pitch, and the boundary pinned the player there until the referee
  gave up waiting. A bend that leaves the pitch is no longer taken.
- The gate reads each opponent 0.5 s ahead at his current velocity (`RestartLawLookahead`). A player running in when
  the kick was authorized no longer ends up inside the distance at the strike.

Each fix has a regression test, and each test fails with its fix disabled (mutation-checked).

## 3. Visual criteria per set piece, with two independent reviews

Two separate reviewers (Haiku agents that had not made the clips) judged contact sheets and frames they extracted
themselves, against criteria taken from the Laws. They were told to give no benefit of the doubt. The second review ran
on the clips recorded on the a3d4dc9 engine, and was told how to tell a painted mark from the ball. I then checked
every concrete finding at full resolution against the moment of the kick, which the engine records (contact tick in
`setpieces.txt`).

Second review (a3d4dc9 clips), each finding checked:

| Clip | Reviewer | Check at full resolution, at the recorded kick | Result |
|---|---|---|---|
| Kick-off | Not met: a blue player in the circle at 70:10 | CEN had just scored, so RIV (red) kicks off. 70:10 is during the setup; at the kick (70:13.8) every blue player is outside the circle | Met |
| Throw-in, both | Not met: ball at the feet; an opponent within 2 m at 01:58 to 02:00 | At 01:59 (close-up) the ball is over the thrower's head in both hands, no opponent near him. The red player at 02:00 arrives after the throw | Met |
| Goal kick, both | Partly met: kick not captured | Ball on the goal-area line with the taker at it (close-up, 16:47 to 16:56); opponents outside the penalty area (wide, 16:54 and 16:57, the reviewer agrees) | Met |
| Corner, both | Partly met: distance and delivery not verifiable | Ball in the arc and the taker strikes it (close-up, 04:03 to 04:12); players gathered in the box (wide). The 9.15 m is measured by the law bench (100%), not read from the video | Met |
| Direct free kick | Partly met: no shot seen | A wall set in front of the kick and the defence in the box (44:31 to 44:47); the 9.15 m is from the law bench (100%) | Met |
| Crossed free kick | Partly met: delivery not visible | Kick at 09:13.8: the ball is delivered from deep into the area (09:14 to 09:15) and the red defence, holding a line at the edge of its area, wins it | Met |
| Short free kick | Not met: opponents 2 to 4 m from the kicker at 02:32 | The kick is at 02:31 with opponents far away. The player at 02:32 is Cano, who received the pass, in open play | Met |
| Indirect free kick | Partly met: first touch not visible | Kick at 99:05, a forward ball into the area, goal at 99:07. The engine voids a goal straight from an indirect free kick (Law 13.1, `isStraightFromIndirect`), so the goal standing shows a second touch came first | Met |
| Penalty | Partly met: first 13 s "a different restart" | 46:09 to 46:11 is the foul in the area that causes the penalty. Then: kicker at the mark, keeper on the line, everyone else outside the area and the arc; kick at 46:38 | Met |
| Dropped ball | Not met: a teammate within 4 m, overlapping, at 84:17 | The drop is at 84:15 (contact tick 202214), with every other player about 4 m or more away. At 84:17 the ball is in play and a teammate comes in for the pass. The injured player lies prone from 83:11 to 84:09, and no ball carrier is shown during the stoppage | Met, but no referee drops the ball, see section 5 |
| Shootout | Partly met: centre circle not in frame | One kicker at a time, keeper on the line, panel 0-0 then 1-0. The camera stays behind the goal, so the players in the centre circle are not in this clip; their layout is checked by the law tests, not by the video | Met for what is shown |

The first review's two remaining defects are fixed in 9fe43f1 and a3d4dc9: the injured player kneeling during the
stoppage, and the HUD naming him as the ball carrier.

Readability: the wide camera makes a throw or a corner kick small, which both reviewers noted. The throw-in, goal kick
and corner therefore also have a close-up clip of the same restart.

## 4. Taken well: corpus bands (`setpieces 288`, all bands unchanged)

| Measure | Band | 42 (calibration) | 4660 (held-out) | 48879 (held-out) |
|---|---|---|---|---|
| All 17 bands (a3d4dc9) | see Training | 17 PASS | 17 PASS | 17 PASS |
| Direct free kicks scored | 4–12% | 6.1% | 4.2% | 5.1% |
| Penalties scored | 68–84% | 68.3% | 78.7% | 69.5% |

Calibration change: `DirectFreeKickAimMin` goes from 1.0 m to 1.2 m. It was chosen on base 42 only, and the held-out
bases were run afterwards and pass.

Penalty conversion has about 88 kicks per 288 matches, so it moves about ±5 points between bases. Before 123c708,
base 48879 scored 64.8% at 288 matches and 71.0% at 576. In the current runs every base passes at 288 matches. Base 42 dropped from 76.3% to 68.3%, at the edge of its band. With
about 100 kicks the standard error is about 4.6 points, so the drop is about 1.7 standard errors, and the held-out
bases moved the other way (73.5% to 78.7%, and 69.0% to 69.5%). It is reported here, not tuned away, and the band
was not moved. If it falls below 68% in a later run, penalty conversion needs its own look.

## 5. Open items

- **The injured player's pose** (fixed in 9fe43f1). The engine kept him down for the whole pause, and so did the
  viewer's live fall pose. Two things hid it. The camera followed the dead ball, not him. The clip skipped the
  treatment with a seek, which rebuilds motion only from a recent window and so lost the fall. The replay now records
  who is down (format 16), the viewer frames him, and the clip plays through the cut without recording it. Tests: the
  fall pose stays flat for a 60 s stoppage on both animation paths, and the injured player's id survives the replay
  codec.
- **Officials in the viewer** (fixed after a3d4dc9). Before, the 3D viewer drew no officials, so nobody was seen
  dropping the ball and no restart signal was visible. Now:
  - Engine: the referee and both assistants run to their stands at a referee's pace (accelerate, top speed 6.5 m/s,
    brake onto the stand). Before, they jumped there every tick. Each assistant holds the offside line (second-last
    defender or ball) in his own half, on his touchline. The numbers live in `RefereeConfig` and are validated.
  - Dropped ball (Law 8.2): the ball lies where play stopped until the referee reaches his stand beside it, on the far
    side from the receiver. He then lifts it to 1 m and holds it. Only then is the restart authorized; he lets it fall
    under the ball physics, and the receiver may play it only after it has touched the ground.
  - Viewer: the officials are the same athlete model at three extra roots, animated by the same motion pipeline. The
    shader dresses them in a yellow shirt with black shorts and socks. The referee holds the ball in both hands, raises
    an arm for an indirect free kick, and points toward the attacked goal for a free kick, corner, goal kick, penalty
    or throw-in. Replay format 17 carries their facing and the pointing direction.
  - Tests: officials never move more than one tick of top speed, and the assistants stay in their half and on their
    line; the ball is held, lifted only by the referee at his stand, released at 1 m and played only after it lands;
    a slow referee delays the release until he arrives; each gesture puts the hands where it says. Each of the three
    engine gates was mutation-checked.
  - Not done: the assistants carry no flag and make no flag signal, gestures switch on without easing, and there is
    no whistle sound.
- **A fallen player levitated as he got up** (fixed in b7eb4b3). The body rose as a rigid plank, and it was set on
  the pitch from the armature root, which always sits at ground level. So folded legs left the feet in the air, and
  an elbow through the pitch lifted the whole body. The get-up now runs through held shapes. Prone, he pushes up on
  straight arms, then goes onto his hands and knees. Supine, he sits up on his hands and draws his feet in. Both stand
  out of a crouch. The body is set down from its skinned nodes only, and braced arms never lift it. Tests on both
  animation paths, prone and supine, check three things: the hands stay on the pitch through the push and the tuck,
  the hips stay low until the crouch, and the head never falls back. These tests failed on the previous get-up. Clip:
  get-up.mp4.
- **Open: a team-mate stands over the injured player** in the dropped-ball clip. Nothing keeps players clear of a
  body lying on the pitch, so his legs overlap the lying torso during the stoppage.
- **The residual law breaches**: fixed in a3d4dc9; none remain on the three bases (section 2).
- **Ball carrier shown during an injury stoppage** (found by the second review): fixed in a3d4dc9. Nobody is shown
  carrying the ball while play is stopped for an injury, with a test.

## 6. Durability ("que dure años")

What keeps this from regressing:

- The completeness tests fail when a restart kind or free-kick play is added without a lawful layout or a clip.
- 19 law tests, each with a negative control.
- The law gate tests are mutation-checked (they fail with the gate disabled).
- `laws 48` measures real positions at the kick for every kind.
- 17 corpus bands are checked on a calibration base and two held-out bases.
- The event hash (`dev.fsx hash`) was unchanged by the viewer fix 9fe43f1 (1e55bfc77eb1dc0e). It changed with the
  movement fixes in a3d4dc9 (2cdec5dd0d19c6c2), as it should, so every clip was recorded again on that engine.
- The officials and the get-up left the event hash unchanged (2cdec5dd0d19c6c2): the hash seeds have no dropped ball.
- Last full run (b7eb4b3): Core 1245/1245, Client 467/467. Client.Tests and Benchmarks build with 0 warnings.

None of these were loosened to pass.
