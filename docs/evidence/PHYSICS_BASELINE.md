# Physics baseline

Date: 2026-12-18. Machine: the development workstation, Release build, default `BalanceConfig`. This is the Stage 0 baseline of `docs/plans/PHYSICS_LONG_HORIZON.md`. Later stages compare against these numbers.

The reference ranges are provisional literature values for elite football. They will be replaced by ranges derived from open tracking data, so a HIGH or LOW line is a question to answer, not a verdict.

## How it was produced

```
dotnet build FootballEngine.Lab -c Release
dotnet FootballEngine.Lab/bin/Release/net11.0/FootballEngine.Lab.dll physics
dotnet FootballEngine.Lab/bin/Release/net11.0/FootballEngine.Lab.dll physics-stats 8
```

`physics` runs in under a second. `physics-stats 8` takes about ten seconds.

## Scripted scenarios

The ball scenarios step `BallDynamics.advance` at 40 Hz with no decisions. The body scenarios drive one player through `ContactDynamics.step` with every other player parked far away. The body's target speed is `Movement.SprintSpeed`, because the cap normally comes from steering, which these scenarios skip. Cuts and the stop start from a steady run. A cut ends when the velocity is within 10 degrees of the new heading. The ground pass is launched with rolling spin.

```
== physics lab (body target speed = Movement.SprintSpeed): scripted scenarios, real integrators, no decisions ==
ground-pass 18 m/s rolling: speed@10/20/30 15.52/12.88/9.94 m/s  t30 2.20 s
driven-cross 24 m/s el 0.30 sidespin 25: apex 2.60 m  carry 27.7 m  curl 2.72 m
chip 15 m/s el 0.75 backspin 40: apex 5.70 m  landing 18.9 m  bounces 6
long-ball 26 m/s el 0.60: bounces 6  heights 2.32/0.56/0.20 m  speeds 10.47/7.55/1.92 m/s
sprint-from-rest: t5/10/20/30 1.78/2.53/3.70/4.88 s  peak-accel 3.20 m/s2  top 8.50 m/s
cut-90 at 8.50 m/s: turn-time 3.53 s  radius 15.05 m  speed-loss 4.30 m/s
cut-180 at 8.50 m/s: turn-time 4.65 s  radius 6.92 m  speed-loss 7.06 m/s
hard-stop from sprint: distance 10.32 m  time 2.43 s  peak-decel 3.52 m/s2

against provisional reference ranges (to be replaced by open tracking data):
  sprint 10 m                      2.53 s    [1.6..1.9] HIGH
  sprint 30 m                      4.88 s    [3.9..4.4] HIGH
  top sprint speed                 8.50 m/s  [8.5..10.0] OK
  peak acceleration                3.20 m/s2 [3.0..6.0] OK
  peak deceleration                3.52 m/s2 [4.0..8.0] LOW
  ground pass 30 m time            2.20 s    [1.5..2.5] OK
```

## Distributions from live matches

Eight matches, sampled every fourth tick while play is live, outfield and keepers together. Acceleration and deceleration are changes in speed, not in velocity. A pass here is any kick that leaves the foot at 6 m/s or more and runs 3 m or more before a reception, so shots and crosses are included. Reception speed is the ball speed on the tick before it drops by more than a third.

```
== physics stats (8 matches, sampled every 4 ticks in live play) ==
  acceleration             n=3190591 p10   0.18  p50   2.46  p90   3.22  p99   3.24 m/s2
  deceleration             n=5180447 p10   0.07  p50   0.56  p90   3.49  p99   3.52 m/s2
  top speed per player     n=202     p10   7.92  p50   8.28  p90   8.49  p99   8.50 m/s
  ball speed at reception  n=2474    p10   6.90  p50  10.69  p90  15.44  p99  18.10 m/s
  pass speed by distance (any kick launched >= 6 m/s that ran >= 3 m to a reception):
  pass 0-10 m              n=900     p10  10.63  p50  11.96  p90  13.31  p99  25.59 m/s
  pass 10-20 m             n=578     p10  13.46  p50  14.93  p90  19.77  p99  27.38 m/s
  pass 20-35 m             n=718     p10  17.42  p50  19.39  p90  22.99  p99  27.28 m/s
  pass 35+ m               n=278     p10  21.60  p50  24.42  p90  27.05  p99  27.61 m/s

against provisional reference ranges (to be replaced by open tracking data):
  top sprint speed                 8.49 m/s  [8.5..10.0] LOW
  peak acceleration                3.24 m/s2 [3.0..6.0] OK
  peak deceleration                3.52 m/s2 [4.0..8.0] LOW
  pass speed 0-10 m (p50)         11.96 m/s  [6.0..14.0] OK
  pass speed 10-20 m (p50)        14.93 m/s  [9.0..18.0] OK
  pass speed 20-35 m (p50)        19.39 m/s  [12.0..24.0] OK
  pass speed 35+ m (p50)          24.42 m/s  [15.0..30.0] OK
```

## Reading the baseline

* The body is slower off the mark than the ranges: 10 m in 2.53 s against 1.6 to 1.9 s, and 30 m in 4.88 s. Peak acceleration is 3.2 m/s2, at the bottom of the range.
* Deceleration peaks at 3.5 m/s2, below the 4 to 8 m/s2 range, so a hard stop from a sprint takes 10 m.
* A 90 degree cut at full speed takes 3.5 s to reach the new heading and a 180 degree cut takes 4.65 s, both with large speed losses. This is the along and across cap and the wrong-foot rule that Stage 4 replaces.
* Pass speeds by distance sit inside the provisional ranges.
* A long ball bounces six times and the first bounce is 2.3 m high.
* Match top speed per player reaches the 8.5 m/s sprint cap and never exceeds it.

## Stage 1: ball and turf

`EnvironmentConfig` is gone. A match now plays on a `MatchEnvironment` (grass length, moisture, firmness, wind, temperature, altitude); `MatchEnvironment.ballConfig` derives the ball every integrator and predictor reads, and `MatchContext.Environment` records it. Career matches draw it from the match seed and the fixture month; the lab and the tests use `neutral`, which reproduces the stage 0 numbers bit for bit (`hash 4` combined `cc913dae30c4abaf`). Wind enters drag and Magnus as velocity relative to the air; a rolling ball ignores it.

Output of `dotnet FootballEngine.Lab/bin/Release/net11.0/FootballEngine.Lab.dll physics`, turf and air section:

```
ground-pass 18 m/s on neutral: speed@10/20/30 15.52/12.88/9.94 m/s  t30 2.20 s
long-ball 26 m/s el 0.60 on neutral: bounces 6  landing 44.3 m  heights 2.32/0.56/0.20 m  speeds 10.47/7.55/1.92 m/s
ground-pass 18 m/s on dry-short-firm: speed@10/20/30 15.59/13.12/10.25 m/s  t30 2.18 s
long-ball 26 m/s el 0.60 on dry-short-firm: bounces 4  landing 44.3 m  heights 2.86/0.28/0.12 m  speeds 11.11/1.98/1.58 m/s
ground-pass 18 m/s on wet-long-soft: speed@10/20/30 15.39/12.81/9.83 m/s  t30 2.20 s
long-ball 26 m/s el 0.60 on wet-long-soft: bounces 4  landing 44.3 m  heights 1.66/0.39/0.09 m  speeds 9.67/7.17/1.51 m/s
lofted 25 m/s el 0.50 in no-wind: apex 6.45 m  landing 39.5 m  sideways 0.00 m
lofted 25 m/s el 0.50 in tail-wind-6: apex 6.63 m  landing 43.7 m  sideways 0.00 m
lofted 25 m/s el 0.50 in head-wind-6: apex 6.25 m  landing 34.2 m  sideways 0.00 m
lofted 25 m/s el 0.50 in altitude-2200m: apex 6.67 m  landing 42.1 m  sideways 0.00 m
```

League gates: `validate 16` total error 1.227, all five metrics in band (unchanged). `validate 16 --weather` (each match draws its environment) total error 1.692, all five in band. `bench` 2238 ms warm, 8.48 us/tick, 81.7 MB allocated.

* The speed at 30 m of an 18 m/s ground pass differs by 0.42 m/s between the dry short pitch and the wet long one (10.25 against 9.83). Air drag, not turf, dominates a pass this fast, so the gap is small; the stage's gate asks for it to match published turf measurements, which is still to be checked against a source.
* A 6 m/s tail wind carries a lofted ball 4.2 m further than still air and a head wind 5.3 m shorter. 2200 m of altitude adds 2.6 m.

## Stages 2 to 8: the body

These stages replace scalar shortcuts with models of the body. Every number below comes from `validate 32`, `physics` or the named tests on the default config. Each match draws the neutral environment unless `--weather` is passed.

### Stage 2: strikes from the foot

The impulse of a strike comes from the swing of the foot. A mis-hit scatters the aim: its mean `AimSigma` is more than twice that of a clean strike (`Gate1ImpulseTests`). A weak player's swing stays under 30 m/s (`SwingTests`).

### Stage 3: what the ball meets

Each body part has its own `BallSurfaceConfig` (restitution, friction, the most give a prepared surface can take). A trap's quality is `1 - TrapMiss * missing touch`, and the give it takes is that share of the ideal one. A blocked shot takes no give. `MaximumTrapSpeed`, the trap absorption terms and the scalar body restitutions are gone.

### Stage 4: legs

`Locomotion` is the single model for running. Pace sets the top speed and Agility sets the time constant `tau`. A runner closes on the speed he wants as `1 - exp(-t / tau)`, braking and turning close faster (`BrakeTauShare`), and the friction circle of the studs (`StudFriction * g * turf grip`) bounds everything. Two floors let a step arrive. A start never pushes less than `StepAcceleration` (1.5 m/s²). A brake or a turn never pushes less than `BrakeStepShare` of the grip, so a walking man turns back within half a second. The interception table, pitch control, defensive transition, aerial runs and the stoppage roam all read the same curve through `distanceFromRest`, `distanceFrom` and `timeToCover`.

```
sprint-from-rest: t5/10/20/30 1.33/2.02/3.25/4.42 s  peak-accel 7.85 m/s2  top 8.50 m/s
hard-stop from sprint: distance 5.87 m  time 1.60 s  peak-decel 7.85 m/s2
```

* The average player covers 10 m in 2.02 s, above the provisional elite band of 1.6 to 1.9 s. A shorter `tau` (0.85) brings him into it, but the league then fouls 32.7 times a match and scores 2.0 goals, so the default stays at 1.0 s until the reference data is settled.

### Stage 5: balance and duels

`Balance.ofBody` treats a player as an inverted pendulum his height. A push moves his centre of mass over his planted feet, and with its velocity the effective offset is `ComPushShare * push / omega`. He stands within his base (`SupportBase`, less at speed on one foot). Beyond his base he steps. He falls past what a step catches (`StepReach`, longer with agility). Pushes add up and the player's steps take them back at `StabilityRecoveryPerSecond`. A body going down spends its push in the fall. The scalar stagger and fall impulse thresholds are gone.

The aerial duel is now a race. The ball goes to the head that meets it first: the run to the meeting point, a jump timing error that heading closes, a head start for a defender set in his own area, and the time a higher reach and a stronger body buy. The attribute-weighted score and its noise are gone. A keeper's claim is still a handling roll.

A fall injures with a chance proportional to the energy the body takes into the ground (`FallInjuryPerEnergy * (v^2 + push^2)`). This replaces `FallInjuryChance`.

### Stage 6: the keeper's body

A keeper's push-off has an error proportional to the distance he needs, which positioning halves. A smother is a race between the keeper's dive, from `DiveSetup` and his dive speed, and the fastest outfield player. A carrier on the ball always wins it. `SmotherRate` and `LooseBallGatherShare` are gone.

### Stage 7: physiology

Each player has a fast reserve on top of his match condition (critical speed and D'). The reserve drains above `CriticalSpeed` (5.5 m/s, 160 m of reserve) and refills below it over `ReserveRefillSeconds`. The resulting freshness scales top speed and stretches `tau`, so a tired player accelerates and turns worse as well as running slower. Stamina sets how much condition a run costs.

### Stage 8: deterministic math

`DetMath` computes every transcendental function the match uses from `+ - * /` and `sqrt`: exp and log through 64-entry tables, sin, cos, atan, atan2, asin, acos, tanh and pow. It shadows the `System.Math` names inside `FootballEngine.Core.Match`, so a match no longer depends on the platform's libm. `DetMathTests` holds it within 1e-13 of `System.Math`.

### Aerial duels against the bodies

The race uses the head's reach, stature and jump together, so a taller man and a better jumper both meet the ball sooner, in proportion to the centimetres each adds. The weights were later fitted to open event data; see "Aerial duels" under the league.

### Performance

Two changes paid for the new body models:

* Bodies leaning on each other in a crowd are resting contact. The solver still keeps them apart, but without a challenge, a fall or a stagger they produce no `ContactRecord` and no event. Most of what the solver allocated was these records.
* A push under 2 mm is dropped, and the unused angular perturbation is gone, so a player who took a contact is back on the fast path within seconds instead of two minutes.

The dead ball integrates in place, like the live one.

### League after stages 2 to 8

`validate 64 --heldout` on the final config, seeds the beliefs were never fitted on:

```
  goals          2.8 ±0.5   (target 2.7, band [1.7..4.5]) OK
  shots         28.4 ±1.6   (target 28.0, band [20.0..36.0]) OK
  fouls         29.8 ±1.7   (target 23.0, band [14.0..32.0]) OK
  yellows        4.5 ±0.5   (target 5.0, band [2.0..8.0]) OK
  corners       11.5 ±1.0   (target 10.5, band [7.0..14.0]) OK
  offsides       2.8 ±0.4   (target 3.5, band [1.0..6.0]) OK
  possession    49.8 ±0.9   (target 50.0, band [30.0..70.0]) OK
  total error: 2.231
  conversion (goals / shots)          10.4 %  (real ~11)
  saves / on target                   72.4 %  (real ~70)
  header goals 0.5 a match (share of goals 16.4 %)
  injuries 0.30 per match
```

The calibration rounds after stage 8 changed these values. Each one is recorded next to it in `BalanceConfig.fs`:

* `Keeper.PushOffError` 0.17 to 0.19: saves from 75 % to about 70 %.
* `Aerial.HeaderTurnError` 0.5 to 0.8, `HeaderContestError` 0.9 to 1.3, `HeaderSpeedBase` 9 to 7 m/s, `HeaderIncomingShare` 0.3 to 0.2. A header left the head at about 19 m/s and scored 18 % of its shots, against about 11 %.
* `Actions.ShotRangePlacementFloor` 0.6 to 0.45: shots from 18 to 25 m scored 14.5 % of those on target.
* `ExpectedValue.ShotChanceScale` 0.335 to 0.29: players shot 31 times a match. A `fit-beliefs` round pushes it back up, because a player who believes in the shot shoots more and sees more of them go in.
* `Aerial.JumpTimingError` 0.06 to 0.12 s, the share of it a good header removes 0.5 to 0.9, `ReachSecondsMax` 0.15 to 0.06 s, `StrengthSeconds` 0.12 to 0.05 s, `OwnBoxSetSeconds` 0.15 to 0.2 s: fitted to open data, see the aerial duels below.
* `ExpectedValue.CrossBaseSuccess` 0.143 to 0.115, because fewer crosses are won after that fit, and the crosser's belief has to follow.

### Aerial duels

The bands come from StatsBomb's open event data: about 80,000 duels with both players' heights known, published with its method at github.com/lipealiseda/header-quality (`results/stage3_summary.md`). That table gives the defender's win rate by the height gap. `aerial-stats` reads the simulation the same way: the taller man's share is the defender's rate when he is taller, averaged with the attacker's when the attacker is, so the defender's own edge cancels. The data's values are 55 % at 2-5 cm, 59 % at 5-10 cm, 68.5 % at 10 cm or more, and 59 % for a defender against a man his height. Each band is four points either side. A line fails only when its band is more than two standard errors away, about 3 points on a thousand duels.

```
default seeds (64)                         held-out seeds (64)
  taller by 2-5 cm       59.9 ±1.5 % OK      57.7 ±1.5 % OK
  taller by 5-10 cm      59.3 ±1.3 % OK      58.8 ±1.3 % OK
  taller by 10+ cm       65.3 ±1.8 % OK      64.0 ±2.0 % OK
  defender, equal height 59.6 ±1.6 % OK      56.3 ±1.6 % OK
  edge of 10+ points: jumping 58 %, heading 56 %, strength 53 %
```

Past height, the data ranks jumping first, heading second and strength last. The Spearman correlations with winning more duels than height predicts are 0.28, 0.18 and 0.12, with EA ratings as the only proxy. The simulation keeps that order. Before the fit:

* A gap of 2-5 cm won 63 %, nearly as much as 10 cm or more.
* The stronger man won 61 %.
* The better header won 51 %.

The simulation's curve is flatter than the data's: it starts higher at small gaps and ends lower at large ones. The race already meets the ball earlier for a higher head, so the reach term can only add to that.

### Determinism

`hash 32` combined `3ef5a99bcd3a64a1`. It is the same on every run, with cognition on its own thread, and with AVX2, AVX or every hardware intrinsic off.

Measuring on Linux and Windows (x64 and ARM64) found two causes, both fixed:

* **The platform's math library.** Fenix's `Rng.normal` (Box-Muller) and `Rng.beta` took `log`, `cos`, `exp` and powers from the C library. Windows rounds those differently from Linux in the last bit. The first header after that drew a different execution error, and the match drifted from there. `Match/Contracts/Rng.fs` now draws the same uniforms in the same order and computes with DetMath. Player generation and the world, which the corpus builds its matches from, moved to DetMath too. The compiled Core calls none of `System.Math`'s transcendental functions.
* **A race between cognition and the body.** The body lofted a pass over the lane its carrier perceived (`LaneClear`), read live. On one thread cognition ran first, so the body saw this tick's perception. Beside the body on its own thread, cognition usually wrote it after the body had read it, so the body saw last tick's. Corpus seed 23341 played a different match in the app than in the lab. The body now reads `SteerLaneClear`, which the latch copies at the start of the tick like every other field the body takes from cognition. `CorpusThreadTests` plays that seed both ways and fails without the fix.

`trace <seed>` prints the ball's state bit for bit every tick, every body's position and every event. A CI runner that disagrees prints the first line where it parts from Linux x64.

The stage 8 gate asks for identical hashes on every supported platform for 32 seeds. The supported platforms are Linux and Windows, x64 and ARM64. The CI job hashes 32 seeds on those four runners and fails on any difference. CI run 50484618221 passed: all four printed `combined 3ef5a99bcd3a64a1`, and the trace of seed 42 matched line for line.
### Performance

* `bench` single-threaded: 2.34 to 2.36 s (9.2 us/tick, about 50 MB allocated, down from 79.5 MB).
* `bench --own-thread`, the mode the app runs a match in (`MatchRuntime`): about 2.0 s.
* Aiming a lofted ball (`BallFlight.solve`, every pass, cross and clearance in the air) flew it 76 times. After the first heading pass, the elevation search now starts from a bracket of 0.02 rad around the last answer and stops at 1e-5 rad. The heading stops once the ball lands within 2 mm. This made a match 5 % faster per tick.
* The predicted flight of an aerial ball advances an offset each tick instead of shifting its whole sample array (hash unchanged).
* Bodies leaning on each other in a crowd are resting contact. The solver keeps them apart, but without a challenge, a fall or a stagger they produce no record and no event.
* A push under 2 mm is dropped and the unused angular perturbation is gone, so a player who took a contact is back on the fast path within seconds instead of two minutes.
* The dead ball integrates in place.
* `CurvedPathSegments` 1 was tried and rejected: each segment resolves touching pairs again, so one segment changes contact response, and aerial duels rose 10 %.

Allocations that ran on every call are gone:

* A list of four tuples in the goal-area clip every pass candidate runs (2.6 MB a match).
* Two closures in the reception scan (2.5 MB).
* Closures in the lane test of every pass plan and in the lofted-pass margin.

`profile --gate perf/budget.txt` passes. The limits were re-measured and set 10 % over the measurement:

* Lowered: ContactDynamics 19 to 9 MB, TeamPosition 6 to 5, PlayerDeliberation 6 to 3, RestartController 4 to 3, Actions 4 to 3, BallPossession 7 to 3.
* Raised: RestartPlanning 1 to 2 MB (1.4 measured). It allocates once per restart, about 100 times a match and never per tick.

### Checks

* **Sprint.** The references are timing-gate tests, where the runner starts 0.5 m behind the first gate. The lab now times the same way: 10 m in 1.73 s and 30 m in 4.10 s, both in band. From a true standstill the same run is 2.02 s and 4.42 s.
* **Injuries.** Between 0.22 and 0.53 per match from one seed set to another. That is seed noise, not a trend.
* **Stalls.** The restart controller had caps on settling and on the lawful distances, but none on `RestartRules.validate`. A rule that never held (a team-mate standing on the ball, a taker who never reaches his mark) held the restart until the match hit its tick limit. A restart is now authorized a whole lawful wait after the last cap, whatever the rules say (`RestartController.overdue`). The hash is unchanged, so it never decides a restart in ordinary play. A test places a team-mate on the ball of a free kick and checks it still waits past every ordinary wait, then is taken. Without the cap that test fails. No stalled restart in any validate run after stage 8, about 800 matches. A three-round `fit-beliefs 32 3` reproduced the conditions of the one stall (intermediate belief values, one with `ThreatWidthPower` near 0), 96 matches, with no stall.

### Still open

* `FootballEngine.Client` references the generated `Assets/MatchViewer/crowd.bin`, which is gitignored, so CI's build-and-test job fails before the tests. This predates the physics plan.
