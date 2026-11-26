# Set pieces end to end

Every restart football has, taken by the right player, from a legal and realistic setup, executed with a technique
that depends on the taker, shown by the viewer as that restart, and recorded as one clip per kind.

## Baseline (2026-11-25, 12 corpus matches, per match, both teams)

| Restart | Engine | Reference (top leagues) | Defect |
|---|---|---|---|
| Penalty | 1.83, 18% scored | about 0.3, about 76% scored | box contacts always awarded; shot flat at the goal centre |
| Corner | 10.2, 0.17 shots in 8 s | about 10, about 0.3 shots per corner | flat ball at a fixed point; nobody attacks it |
| Free kick | 29.4 (2 direct shots) | 22 to 26 plus 3 to 4 offsides | every defender is a "wall"; shot flat at the goal centre |
| Throw-in | 13.3 | 40 to 50 | thrown with the foot; receiver is the first slot in the list |
| Goal kick | 17.2 | 16 to 20 | receiver is the first slot in the list |
| Kick-off | 4.4 | 4 to 6 | kicking team not held in its own half |
| Award to kick | 2 to 5 s | 8 to 40 s by kind | play resumes before anyone is set |

Missing kinds: indirect free kick (offside restarts as a direct one), dropped ball (an injury stoppage restarts as a
free kick), a penalty shootout that is played (today one dice call resolves it in zero time).

Out of scope with evidence: the throw-in count. It follows from open play (180 passes per side, a real match has
about 450); it is an open-play tempo calibration, not set-piece execution.

## Design

### Kinds (`Contracts/EngineTypes.fs`)

`SetPieceKind` gains `IndirectFreeKick` and `DroppedBall`. Offside and an injury stoppage with no foul use them.
A goal scored straight from an indirect free kick, with no other player touching the ball, is not a goal: it is a
goal kick to the defenders (Law 13.1). Penalty appeals that the referee waves away emit
`PenaltyAppealDenied(fouler, fouled)` so the viewer and the commentary see the decision.

### Takers (`Restart/SetPieceTakers.fs`, pure)

Chosen from the players on the pitch at plan time, never by distance alone:

- penalty: best `Penalty * 0.6 + Composure * 0.3 + Finishing * 0.1`;
- direct free kick: best `FreeKick * 0.7 + LongShots * 0.3`;
- corner and crossed free kick: best `Crossing * 0.7 + FreeKick * 0.3`; a foot that matches the delivery wins ties;
- throw-in: the nearest outfielder of the wide pair on that flank (full back or wide player), else the nearest;
- goal kick: the goalkeeper;
- kick-off: the two most advanced outfielders; one plays it backward;
- dropped ball: the player of the receiving team nearest the spot.

### Layouts (`Restart/SetPieceLayout.fs`, pure)

A layout gives each player a role and a mark. Roles extend `RestartRole` with `Runner of zone`, `Marker of
PlayerId`, `ZonalDefender`, `RestDefence`, `ShortOption` and `PostGuard`. Each mark is clamped to the pitch and
stays legal under `RestartRules`.

- **Corner, attacking**: taker in the quadrant; four or five runners to near post, far post, penalty spot and
  six-yard centre, picked by aerial threat (`Heading * 0.5 + JumpingReach * 0.3 + Strength * 0.2`); two on the edge
  of the area; two or three as rest defence near the halfway line.
- **Corner, defending**: goalkeeper on the line, slightly towards the far post; three zonal defenders on the
  six-yard line; man markers on the best attacking headers; one near-post guard; one forward high for the counter;
  everyone 9.15 m from the ball.
- **Direct free kick**: the wall stands 9.15 m out on the line from the ball to the near post. It has
  `WallSizeByDistance` players (5 central inside 22 m, 4 within 25 m, 3 within 30 m, 2 wide; fewer as the angle
  closes). The goalkeeper covers the far half. Two attackers wait at the ball, one of them a decoy. The rest stand
  at the edge of the area or mark.
- **Indirect or deep free kick**: a crossed free kick. Defenders hold a line between 16 and 20 m from goal and
  attackers stand on it, as at a corner. Free kicks from the own half or wide are passed short.
- **Throw-in**: the thrower stands behind the touchline, at the spot. Three receivers show at 5 to 15 m: down the
  line, infield and back. Opponents mark them.
- **Goal kick**: the goalkeeper is at the ball on the six-yard line. The centre backs split to the corners of the
  penalty area, the full backs go high and wide, and opponents stay outside the area until the kick. The kick is
  short when the opposition does not press, otherwise long to the best aerial forward.
- **Kick-off**: both teams in their own half in formation shape, opponents outside the circle, two players at the
  ball.
- **Penalty**: the taker starts the run-up 3 to 4 m back, at an angle. Everyone else is outside the area and the
  arc, and behind the ball. The goalkeeper is on the line between the posts.
- **Dropped ball**: the receiving player at the spot; everyone else at least 4 m away.

### Execution (`Systems/Players/Actions/SetPieceStrike.fs`)

This replaces `Actions.executeRestart`. Every delivery goes through `BallFlight.solve` with spin, and its error
comes from the taker's attribute, as in open play.

- **Corner, crossed free kick**: a lofted inswinger or outswinger aimed at the targeted runner's arrival point,
  arriving 1.6 to 2.4 m high at 20 to 26 m/s. Crossing sets the error, and the runner's run starts in time with the
  taker's approach. The aerial contest is the existing contact and header path.
- **Direct free kick**: the taker picks a corner. The flight must clear the wall's top plus its jump at 9.15 m and
  dip under the bar. FreeKick sets the error and the curl. At the strike the wall jumps, which emits a `Jump` motion
  for each wall player; a ball lower than the jumping wall at the wall line is blocked by the body contact path.
- **Penalty**: the taker picks a side and height (placement or power) and the error comes from `Penalty` and
  `Composure`. Before the kick the keeper commits to a side, `PenaltyKeeperGuess`, and that sets the dive the save
  path resolves. Rebounds are live.
- **Throw-in**: released by both hands from 2.0 m high, above and behind the head, at 9 to 15 m/s (a long throw
  reaches up to 30 m, from `Strength`). Motion evidence uses `MotionFamily.ThrowIn` with the `BothHands` effector.
- **Goal kick**: short, a ground pass to a centre back; long, a lofted kick to a target zone, its error from
  `Kicking`.
- **Kick-off, dropped ball**: a short ground pass.

### Timing

Authorization needs three things together: the kind's preparation time has passed since the award (a field of
`SetPieceConfig` with a why-comment, measured from broadcast footage), every participant is within tolerance of
their mark, and the executor is at the ball. The referee does not wait past `MaxSetupSeconds`. Targets for the
median award-to-kick time:

| Kind | Median |
|---|---|
| Throw-in | 5 to 9 s |
| Goal kick | 8 to 14 s |
| Corner | 15 to 25 s |
| Free kick | 8 to 15 s (20 to 35 s with a wall) |
| Penalty | 25 to 45 s |

### Shootout

A shootout is played: kick by kick, each one a real penalty. Takers follow the order rule and both teams stand in
the centre circle. The score is what the ball does. `ShootoutKick` is emitted after each kick resolves.

### Viewer

- **Throw-in**: both arms go up and back holding the ball, the release comes over the head and the follow-through
  goes forward; the feet stay planted. This is a hand overlay beside the foot overlays, driven by `ThrowIn`
  evidence.
- **Wall**: wall players face the ball shoulder to shoulder and jump at the strike (`Jump` evidence).
- **Penalty**: the goalkeeper's dive follows the guess side.

## Acceptance

Laws (`Core.Tests`, one case per rule, each with a negative control):

- kick-off: every player in his own half, opponents outside the circle;
- throw-in: thrower behind the line, at the spot;
- corner: ball in the quadrant, opponents at 9.15 m;
- free kick: the wall at 9.15 m or more;
- penalty: the others outside the area and the arc and behind the ball, the goalkeeper on the line;
- dropped ball: the others at 4 m or more;
- goal kick: opponents outside the area;
- indirect free kick: a goal straight from it is not given;
- the taker of each kind is the designated one.

Corpus (`Training setpieces 40`, held-out seeds 4660 and 48879):

| Measure | Band |
|---|---|
| Penalties per match | 0.20 to 0.45 |
| Penalties scored | 68 to 84% |
| Shots within 8 s of a corner | 0.20 to 0.40 per corner |
| Corners scored | 2 to 5% |
| Direct free kicks on target | 25 to 45% |
| Direct free kicks scored | 4 to 12% |
| Throw-ins kept by the throwing side | 65 to 85% |
| Short goal kicks kept | 60 to 85% |
| Award-to-kick medians | inside the timing table |
| Goals per match | 2.3 to 3.0 (unchanged band) |

Clips: `--video-set-pieces` records one clip per kind: kick-off, throw-in, goal kick, corner, direct free kick,
indirect free kick, penalty, dropped ball and shootout kick. Each is reviewed frame by frame against the layout
rules above.
