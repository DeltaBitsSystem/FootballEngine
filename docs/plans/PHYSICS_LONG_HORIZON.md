# Match physics: long horizon plan

Status: proposal, written 2026-12-18. Nothing in it is implemented yet. It spans several years and is meant to be revised at the end of every stage.

This plan takes the match physics from "believable ball, capped bodies" to a model where the ball, the turf, the boot and the body all obey the same mechanics, and where the remaining dice rolls in contact are replaced by geometry and forces. It is written for whoever works on `FootballEngine.Core/Match`. The 3D viewer is a consumer of what it produces, not part of it.

## What we want to be able to say

Each stage closes when one of these is true and measured, not when the code exists.

* A wet, heavy pitch plays differently from a dry, fast one, and you can see it in pass speeds, bounces and how often players slip.
* A strike's speed, height and curl come from how the boot met the ball. A mishit is a mishit of the swing, not a random angle added afterwards.
* A first touch with the chest, the thigh or the sole behaves like that body part.
* A player's sprint, turn and stop come from the force his legs and his studs can put into the ground, and a tired player loses force, not just a speed cap.
* A shoulder charge, a shield and an aerial duel are won by the body that is better placed and stronger, without a roll.
* A keeper's dive is a body flying through the air; where the ball goes after a parry comes from the contact.
* The same seed gives the same match on every machine we ship to.

## Where we start

Read from the code on 2026-12-18. Numbers are from this machine, Release build, warm.

| Area | What exists | What is still abstract |
|---|---|---|
| Ball in the air | `Ball/Dynamics.fs`, `Ball/Physics.fs`: gravity, drag with a drag crisis (`DragSubcritical`, `DragSupercritical`, `DragCrisisSpeed`), Magnus lift (`LiftSlope`, `MaxLift`), spin decay. `Ball/Flight.fs` solves aimed deliveries with the same integrator. | No wind, no air density from weather or altitude. |
| Ball on the ground | Rolling resistance, slip friction, bounce restitution and friction, stop cutoff, all single constants in `BallConfig`. | The turf has no state. `EnvironmentConfig` (`WeatherEffect`, `PitchQuality`) is declared and validated but read by nothing. |
| Strike | `Ball/FootContact.fs`, `Ball/StrikeTechnique.fs`: the decision chooses a launch velocity; at contact the surface (instep, inside, outside) shapes spin and `StrikeTechnique.shape` adds a Gaussian direction error. | The swing does not produce the velocity: the velocity is chosen and then perturbed. |
| Ball against the body | `ContactDynamics.fs`: capsules per body, head, leg, foot and hand surfaces, continuous detection, impulse solver. First touch uses `TrapAbsorptionBase`, `TrapAbsorptionSkill`, `TrapPoorRestitution`. | Every body part shares one restitution model; control quality is a scalar blend. |
| Locomotion | `MovementConfig` speed caps, `gaitLimited` (backpedal, sidestep), and since this month `committedAcceleration`: along/across split, braking, lateral grip, wrong foot and motor windows (`AgencyConfig`). | Limits are tuned constants, not forces. The gait clock (`GaitConfig`) only times carry touches. |
| Balance and falls | A stability scalar with stagger and fall thresholds, timed falls and get-ups. | No centre of mass or support base. Injury from a fall is a roll (`FallInjuryChance`). |
| Aerial duels | `Players/AerialPlay.fs` finds who can meet the flight. | The winner is settled from jumping, heading, strength and timing, not from bodies meeting in the air. |
| Keeper | `Players/KeeperSave.fs` predicts the crossing with the real integrator and the gloves are surfaces in the solver. | Hand placement error is drawn with `Rng.normal`; going down at a carrier's feet is a rate per second. |
| Determinism | Bit-exact on one machine (`hash 4` gives the same value on repeated runs). | Never checked across CPUs or operating systems. |
| Cost | 2.22 s per match, 8.4 µs per tick, 81.6 MB allocated (`FootballEngine.Lab bench`). Budget: 2.5 s per warm match. | |

## Rules for the whole plan

* No backward compatibility. Configs, contracts, saves, replays and hashes break whenever a stage needs it. A stage ends with the new path working and the old one deleted, never with both.
* One model. Anything that changes how the ball or a body moves goes into the code the planners use to predict it (`BallAero`, `BallFlight`, `InterceptTable`, time-to-ball), in the same change. A player may misread the physics (that is `Agency.perceivedMeet`), but the predictor itself never disagrees with the integrator.
* Determinism by seed, no exceptions. New randomness only where a human genuinely varies (execution noise), drawn from the existing streams or keyed hashes, and only at the input of the physics, never as a verdict.
* Replace rolls with mechanics. Each stage names the roll it removes. We do not add a new roll to fix a calibration.
* The hot loop allocates nothing and the match stays within 2.5 s warm. A stage that cannot fit pays for itself with an optimisation in the same stage.
* Measure against football, not against taste. Every stage adds reference scenarios and, where open data exists, comparisons with real tracking data.
* No external physics engine, no muscle-level simulation in Core, no learned models standing in for mechanics. The body stays a reduced model: centre of mass, trunk, two legs, two feet, head and arms as contact surfaces.

## Stage 0: a physics lab

Before changing the physics we need to see it. This stage builds the measuring tools every later stage closes against.

* Scenario library in `FootballEngine.Lab`: scripted situations that run the real integrator with no decisions (a 30 m ground pass on dry and wet turf, a driven cross, a chip, a volley, a sprint from rest, a 90 degree cut at full speed, a shoulder-to-shoulder contest, a header duel, a dive to the top corner). Each prints a trace and the measurements below.
* Reference values from open data. Public tracking and event samples (for example the Metrica Sports sample games, SkillCorner open data and StatsBomb 360 freeze frames) give distributions for top speeds, accelerations and decelerations, pass speeds by distance, and time from a pass to its reception. We store the summary numbers we derive and the script that derives them, not the raw data.
* Physics metrics added to `validate` and `collective-audit`: distributions of player acceleration and deceleration, turn radius against speed, pass speed against distance, ball speed at reception, bounce counts per long ball, first touch distance, duel outcomes against the strength and position gap.
* A determinism check that runs `hash` on every CI runner OS we have, to learn where we stand before stage 8.

Gate: the lab runs every scenario in under a minute, and the current engine's numbers are recorded in `docs/evidence` as the baseline the next stages compare against.

## Stage 1: ball and turf

The pitch and the air become state the ball reads.

* Replace `EnvironmentConfig` with a match environment chosen before kick-off: grass length, firmness, moisture, wind (speed and direction, with slow deterministic gusts), temperature and altitude. Air density comes from temperature and altitude.
* Ground contact by regime. A ball skids before it rolls: sliding friction acts until the contact point stops slipping, then rolling resistance takes over. Grass length and moisture change both. Bounce restitution and friction depend on firmness and moisture, and backspin or topspin changes the bounce through the friction impulse the solver already models.
* Wind and density enter `BallAero`, so `BallFlight` and every intercept prediction fly the same ball.
* Players read the same turf: the stud grip used by stage 4 comes from it, so a wet pitch also changes turning.

Removes: the single global rolling and bounce constants. Gate: on the lab's ground pass, the speed at 30 m differs between a dry short pitch and a wet long one by an amount that matches published turf measurements; league `validate` stays in band on a neutral environment.

## Stage 2: the strike comes from the swing

A kick is a collision between a moving foot and the ball.

* The decision asks for an outcome (where and how fast), and an inverse solver chooses swing parameters to produce it: foot speed, the foot's path angle, the contact point on the ball and the surface. The ball's velocity and spin then come from the collision: the foot's effective mass, a coefficient of restitution that depends on the surface and on foot speed, and the offset between the contact point and the ball's centre.
* Technique and pressure perturb the swing (foot speed, contact point, ankle stiffness), not the result. A toe-poke, a sliced shot and a skied volley appear because the contact went off-centre, so they look right in the viewer too.
* Balance from stage 5 feeds the swing once it exists: off balance means a slower, less accurate foot.

Removes: the Gaussian direction error in `StrikeTechnique.shape` and the chosen launch velocity. Gate: shot speed against distance and pass speed against distance match the stage 0 reference distributions; the spread of shot direction by technique band stays close to today's, now as a consequence; `validate` in band.

## Stage 3: every body part touches the ball its own way

* Contact surfaces get their own properties: instep, inside, sole, thigh, chest, head, and the keeper's hands. Each has a stiffness, a damping that the player controls (a cushioned touch retracts the surface) and a friction.
* A first touch is the player moving that surface against the ball. A good touch matches the ball's speed by giving way; a poor one meets it stiff. The trap absorption scalars disappear.
* Headers become strikes with the head and neck's momentum, through the same path as stage 2.

Removes: `TrapAbsorptionBase`, `TrapAbsorptionSkill`, `TrapPoorRestitution` and the shared body restitution. Gate: first touch distance by technique band and by incoming speed matches the reference; heading distance from crosses is plausible against tracking data.

## Stage 4: locomotion from forces

The speed caps of today become the outcome of forces.

* Sprint follows a force-velocity relation: the force a player can push with falls as he goes faster, so acceleration from rest is high and fades toward his top speed. Pace, Acceleration and morphology set the curve instead of separate caps.
* A stride clock in Core (an extension of `GaitConfig`) places each foot on the ground. Turning and braking are limited by what the planted foot can take before it slips: a friction cone set by stud grip and the turf from stage 1. Cutting on the wrong foot is then a question of which foot is planted, not a separate rule.
* The constants added this month (`SplitSpeed`, `BrakeDeceleration`, `LateralGrip`, `WrongFootAngle` and its window) are replaced by these mechanics. The motor commitment windows for a strike and a control stay, now as the time the swinging leg is off the ground.
* The client stops guessing footplants: it receives them as motion evidence.

Removes: the along/across caps and the wrong-foot rule. Gate: the acceleration and deceleration distributions, top speed by position and turn radius against speed match the stage 0 reference; the viewer's foot sliding test passes on simulated runs, not only on synthetic input.

## Stage 5: balance and duels

* Each body gets a centre of mass and a support base from its planted feet. Stability is the distance from one to the edge of the other, plus how fast it is moving toward it. Pushes, tackles and landings move the centre of mass; a player falls when it leaves the base and he cannot step to catch it.
* Shoulder charges, shielding and holding become forces between bodies through the solver that already exists. A strong, low, well-planted shield wins without a strength roll.
* Aerial duels: the jump is an impulse from the ground, bodies meet in the air through their capsules, and the head that reaches the ball first plays it. Timing and position win, strength decides contact in the air.
* Injury from a fall depends on the impact the body took and how it landed.

Removes: the scalar stability thresholds, the attribute-weighted aerial winner and `FallInjuryChance`. Gate: duel outcomes follow the strength and position gap in the lab; aerial duel win rates by height and Jumping are plausible against event data; fouls and injuries per match stay in band.

## Stage 6: the keeper's body

* A dive is a ballistic flight of the keeper's body after a push-off whose force comes from his attributes and his set position. His hands reach along that path; his reaction time is the only delay.
* Hand placement error becomes a perturbation of the push-off and the arm's path, like the strike in stage 2.
* Going down at a carrier's feet becomes a body action contested in the solver, not a rate.
* A parry's direction is the contact's result: glove stiffness, wrist angle and where on the ball the hand met it.

Removes: the `Rng.normal` hand error and the smother rate in `KeeperSave.fs`. Gate: save percentage by shot location and speed matches published shot data; rebounds after saves land in plausible places.

## Stage 7: physiology

* Two energy reserves per player: a fast one that sprints drain and short rests refill, and a slow one that the whole match drains. Low reserves lower the force from stage 4, so a tired player accelerates and turns less, not just runs slower.
* Mechanical load is counted from the physics: hard decelerations, cuts, impacts and landings. Injury risk over days in the career reads that load instead of a flat chance.
* Heat and altitude from stage 1 change how fast reserves drain.

Removes: condition as a speed multiplier. Gate: high-intensity distance by period follows the drop seen in tracking data; the career's injury rate per season stays in its calibration band.

## Stage 8: the same match on every machine

Online play is on the roadmap after single player, and it needs this.

* Measure first: run the golden hashes on x64 and ARM64, on Linux and Windows. These are the two systems the game supports; another joins only once both agree.
* Where they differ, remove the cause: our own deterministic implementations of `sin`, `cos`, `atan2`, `exp` and `sqrt` where the runtime's differ between platforms, no fused multiply-add anywhere, and fixed evaluation order in reductions. Fixed point only if measurement shows floats cannot be made to agree.
* Golden hashes for several seeds in CI on every platform we ship to.

Gate: identical hashes on every supported platform for 32 seeds.

## Order and rough timeline

Stage 0 comes first and stage 8 can start whenever online play becomes real. In between, each stage needs the one before it: the strike (2) and the touch (3) need the turf (1); locomotion (4) needs turf grip; balance (5) needs footplants; the keeper (6) needs balance; physiology (7) needs forces.

As a rough guess, not a commitment: stages 0 to 3 in the first year, 4 to 6 in the second, 7 and 8 in the third, with calibration and viewer work running alongside. Each stage is several vertical cuts, each one compiling, tested and inside the time budget.

## Cost

Stage 1 adds little: one lookup per ball step. Stages 2 and 3 add a small inverse solve per strike, rare compared with ticks. Stage 4 adds per-foot state to every body and is the largest risk to the budget. Stage 5 adds the centre-of-mass update, about as cheap as the stability scalar it replaces. If a stage pushes the warm match past 2.5 s, it carries its own optimisation before it closes, following `docs/plans/PERFORMANCE_MASTER_PLAN.md`.

## Risks

* Prediction drift. A force that the integrator has and the predictors lack makes players misjudge the ball for reasons nobody chose. The rule of one model is checked by a test that flies every lab scenario through both.
* Calibration churn. Each stage moves goals, passes and fouls. We recalibrate on held-out seeds at the end of every stage, never midway.
* Inverse solvers. Stage 2 and stage 6 need fast, bounded, deterministic inverse solves. Fixed iteration counts, as `BallFlight` already uses.
* Reference data. Open tracking samples are small and from a few leagues. We use them for distributions and orders of magnitude, not to fit individual players.
* Scope. Each stage could grow without end. A stage closes at its gate; ideas past it go to the next revision of this plan.

## Not in this plan

* A full ragdoll or muscle model in Core.
* An external physics engine or a second simulator.
* Ball wear, kit friction or boot models per brand.
* Anything that changes what the viewer shows without the simulation having done it.
