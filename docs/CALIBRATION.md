# Calibrating the match engine

How the match engine's numbers are set, how to change one without breaking the rest, and the commands that check the result. Every number named here lives in `BalanceConfig` (`FootballEngine.Core/Match/Contracts/BalanceConfig.fs`) and is validated in `Config/ConfigValidation.fs`.

## Three layers

The engine has three kinds of numbers, and they are set in different ways.

**Physics and skill.** How hard a shot is struck and how wide it can go, how a boot cushions a pass, how fast a player turns, how a keeper reaches a ball. These are the only numbers tuned by hand, and they are tuned toward real football: a shot from 20 m should beat the keeper about one time in twenty, a free receiver should control a pass played to his feet.

**Beliefs.** What a player expects before he acts: the chance a shot from here scores (`ShotChance*` and the `Shot*` shares, read by `MatchMath.xGFrom`), the chance a possession from here ends in a goal (`Threat*`, read by `DecisionValue.threat`), the chance a pass arrives (`PassCompletion*`, `PassMarginScale`, `PassSkillSteps`, read by `DecisionValue.passCompletion`), the chance a carry keeps the ball (`Carry*`), the chance a ball taken is lost at once (`LossNear`, `LossRange`, `SupportRelief`), the chance a cross meets a team-mate and a met cross scores (`CrossBaseSuccess`, `HeaderConversion`) and the chance a clearance concedes (`ClearConcession`). Players choose by comparing these expectations, so they decide how often a side shoots, passes or carries. Beliefs are never tuned by hand. They are fitted to what the engine's own physics produces, so a player's expectation of a shot is the rate at which this engine's shots actually go in.

**Statistics.** Goals, shots, pass accuracy, corners and the rest. They are not set anywhere; they follow from the two layers above. When a statistic is wrong, the fix is in physics or skill, followed by a refit of the beliefs, never a nudge to a belief.

Keeping beliefs separate is what makes a change local. Before this split, the threat curve was a hand-set guess that believed a ball 20 m out was worth a 38 % chance of a goal while the engine scored about 1 % of them, so carriers almost never shot. Every physics change moved outcomes away from those guesses, and fixing one statistic broke another.

## The loop

1. Change a physics or skill value (or the code that uses it).
2. Refit the beliefs to the new physics:

   ```bash
   dotnet build Training/Training.fsproj -c Release
   timeout 7200 dotnet Training/bin/Release/net10.0/Training.dll fit-beliefs 32 8
   ```

   It plays 32 matches with the current beliefs, fits every belief to what happened by maximum likelihood, moves the beliefs halfway toward the fit, and repeats for 8 rounds. Beliefs change the players' choices and the choices change the outcomes, so the fit has to settle rather than be computed once. The last line is the fitted values as `--set` overrides.
3. Try the overrides before writing them down. Every Training command accepts them:

   ```bash
   dotnet Training/bin/Release/net10.0/Training.dll validate 24 --heldout --set ExpectedValue.ThreatPeak=0.21 ...
   ```

4. Copy the fitted values into `defaultExpectedValue` in `BalanceConfig.fs`.
5. Check the beliefs and the statistics on seeds the fit never played:

   ```bash
   dotnet fsi scripts/test.fsx --project Core --filter "FootballEngine.Core.BeliefCalibration"
   dotnet Training/bin/Release/net10.0/Training.dll validate 24 --heldout
   ```

The fit plays the corpus from seed 42. The BeliefCalibration suite plays 24 matches from seed 4660 and fails when a populated band sits more than four standard errors from its belief. Carries and balls taken are judged differently: a carry keeps the ball at almost every decision step, so their beliefs are checked on the losses, and a band with at least 30 losses fails when the realised loss rate is more than 1.5 times off the believed one either way. The suite also proves it can fail: the same samples with a belief doubled or halved must be flagged.

## Reading the audit

`dotnet Training/bin/Release/net10.0/Training.dll beliefs 24` audits the current beliefs without fitting anything. Each table answers one question.

| Table | What it shows | What a bad row means |
|---|---|---|
| possession value | For each distance band, the believed chance a possession scores against how often it did | The threat belief is off; refit |
| shot chance | For each distance band, believed xG of the shots players chose against goals scored | The xG belief is off; refit |
| shot outcomes | Blocked, wide, saved and scored shares by distance | Shot physics or keeper physics; tune by hand |
| failed passes by cause | Intercepted, stopped short, lost on a team-mate's touch, lost on an opponent's touch | The physics stage where passes are lost |
| passes by race margin | Completion by how many steps the receiver wins the race to the ball by | If completion does not rise with the margin, the margin is measuring the wrong pass |
| safe passes by where they ended | How far along the planned line safe passes ended | Passes lost past the target are reception failures, not interceptions |
| safe passes by first touch | Whether the receiver touched the ball, with a prepared trap or not, and how fast it came | Untouched or untrapped receptions point to the reception code |
| trapped receptions by body part | Completion by the part of the body that met the ball | A part that never controls the ball is a gap in the contact model |
| pass completion | Believed completion against realised, in bands | The pass belief is off; refit |

`attack 8` shows the carrier's choice near goal: how often a shot was an option, how often it was the best one and how often it was taken.

## Defending the ball

Whether a carrier keeps the ball is physics, and it sets what every possession belief is fitted to. The rules that decide it, each a named value in `BalanceConfig`:

* A body runs at full pace only the way it faces. Backward it is held to `Movement.BackpedalSpeed` and sideways to `Movement.SidestepSpeed`, so a defender facing a carrier gives ground slower than the carrier can take it.
* A carrier with an opponent near the ball slows toward `Movement.CloseControlSpeed`, reaching it with the opponent at his boot (`CloseControlDistance`).
* The defender nearest the ball and still goal-side of it, measured along the line from the ball to the goal, confronts the carrier. Alone, he jockeys `DefensiveTransition.ContainDistance` goal-side of the ball and faces it. With `EngageSupportCount` team-mates goal-side within `EngageSupportRadius`, he steps up to `ApproachOffset` instead, still as the man on the ball and not as a presser, so a side out of its press keeps its shape. A retreating side meets the carrier only in its own half or near its goal (`EngageGoalDistance`), and a man running back never takes a spot less than `RetreatBallGap` goal-side of the ball.
* He faces the carrier only once he is within `Movement.JockeyDistance` of his spot. Farther away he turns and sprints there first: giving ground at backpedal pace, he lost every race with a carrier running at the box.
* A defender behind the play or guarding depth runs back at `DefensiveTransition.RecoveryEffort` whether or not the team is still in transition, and the two deepest defenders stand inside a cone that narrows toward the posts as they near their goal line (`DepthConeSlope`). Measured across the pitch alone, a ball on the byline left them on the goal line outside the post.
* A defender going to the ball goes round the carrier's body (`Movement.CarrierBodyClearance`) rather than through it.
* A challenge is made when the ball is off the carrier's foot, at least `ContactAction.LooseTouchDistance` from his body, or already nearer the defender. Only a recovering defender goes in regardless, and only he goes in from behind a running carrier (`RunningCarrierSpeed`, `BehindCarrierCosine`).
* The boot is aimed where the ball is when the leg commits, not where it was when the defender decided.

Every challenge ends in an event: `Tackle` and a failed `Dribble` when the boot takes the ball from its holder, a successful `Dribble` when the leg comes back empty and the carrier still has the ball.

Shots and crosses are defended with the body too:

* A defender who has read a shot or a cross (`ContactAction.BlockReactionBase`, less `BlockReactionSkill` for Anticipation) throws a boot at it when its path, within `BlockLookahead`, passes lower than `BlockHeight` and within `BlockReach` of him. The boot goes to the ball's closest approach, with `BlockError` at full stretch, and emits `BlockLunge`. Contact decides the rest, so a block can stop the ball, send it wide or miss it. Standing still, a defender's body met a ground shot only through his feet, and about one shot in fifteen was blocked against about one in four in the top flight.
* A keeper who is not holding the ball turns his palm toward the side he reaches by up to `Keeper.ParryTurnAtStretch` at full stretch, so a stretching save is pushed round the post or over the bar. With square gloves every parry came back into play and no save gave a corner.

## Crosses and the air

A cross is a decision with its own geometry, each piece a named value in `Actions` and `Aerial`:

* It is offered only out wide and in the final third: wider than `CrossMinWidth` and within `CrossMaxDepth` of the goal line. The old rule read width alone and offered crosses from a player's own half.
* It is aimed into the delivery zone between `CrossZoneNear` and `CrossZoneFar` from the goal line, within `CrossZoneHalfWidth` of the centre, at the point of the zone nearest the chosen runner. The runner is the team-mate within `CrossTargetRadius` of the zone who is nearest it, with `CrossTargetSkillWeight` metres of credit for a strong header of the ball. The ball arrives at `CrossArrivalHeight`, head height, struck at a speed that grows with its length (`CrossSpeed*`).
* The delivery keeps its aim. A ground pass is re-led onto the receiver's run at the moment of contact; a cross is not, because the runner attacks the zone.
* Both sides read a cross as they read a long ball, and run to where it comes down through `CrossArrivalHeight`.
* A player is in the aerial contest only if he can reach the meeting point from where his present velocity carries him, so a man sprinting away from the flight is not taken for one who can stop and come back. The man who wins the contest runs at the pace that reaches the point exactly at contact, because he leaves the ground before it and flies on at his take-off velocity. Arriving early at a sprint carried 44 % of claimed headers a metre or more past the ball; 8 % miss now.
* A headed clearance has the error of a header, grown by `ClearanceTurnError` for every radian the ball is turned from its incoming line. A keeper's punch keeps its aim.

## Fouls

Fouls come from three places, and the referee treats them all alike (advantage, box standard, cards):

* A challenge (a tackle or a shoulder charge) that meets the man rather than the ball, at the speeds in `ContactAction`.
* A charge into the back of a man shielding or receiving the ball, by an opponent running at `ChargeCarelessSpeed` or more. Behind is judged by `BehindCarrierCosine` against the victim's facing. Met from the front or the side, the contact is a contest for the ball. Counting every closing body sent markers into receivers in the box and gave over two penalties a match.
* A contested aerial duel: a beaten rival fouls the winner with chance `AerialFoulChance`, scaled by his Aggression, and `AerialFoulRecklessShare` of those are cautionable. The foul is whistled when the two meet, not when the contest is decided.

## Making one change safe

A change to a physics value moves outcomes. That is expected, and it changes the hash (`dotnet fsi scripts/dev.fsx hash`); the commit says why. Then the beliefs no longer match the physics, BeliefCalibration says which belief drifted, and `fit-beliefs` brings it back. The statistics are judged only after that refit, on held-out seeds, so a physics change is judged by what it does to the football and not by how far it pushed a guess.

A belief should never be edited by hand to fix a statistic. If shots are too many, the question is why chances are too easy to create or too easy to convert, and the answer is in physics, skill or tactics.

How a shot is struck depends on where it is struck from. Inside `Actions.ShotSideFootDistance` the finisher places it with the side of the foot, aims anywhere from `ShotPlacementFloor` of the way to the post outward and pays `ShotPlacementSpeedCost` in pace for placement. From `ShotInstepDistance` on he strikes through the ball with the instep at full pace and aims for the corner (`ShotRangePlacementFloor`), because a keeper with time to dive saves anything inside his reach. In between both blend.

The shot belief reads the goal angle the shooter sees, the angle between the posts from where he stands (`MatchMath.goalAngle`), raised to `ShotChanceAnglePower`. The angle carries distance and position together: read by distance alone, a shot from the byline 8 m out was believed as good as one 8 m out in front of goal, and carriers ran along the byline to take it.

The possession belief reads it too: the threat of a ball held at a spot decays with distance from goal and is scaled by the share of the goal mouth visible from there, raised to `ThreatWidthPower`, which the fit sets with the rest. A power of zero reads distance alone.

A belief fitted on fewer than 30 samples keeps its value. A rare option fitted on one or two outcomes lands on a bound, the bound makes the option worthless, nobody chooses it again and no data can correct it: one met cross that did not score once set the header belief to zero, and crosses and clearances vanished from the game.

## What is not settled yet

* Style terms (`Style*`) and `Temperature` are preferences, not beliefs: they shape how a player chooses between options of similar value, and nothing fits them.
* Clearances are offered only in the defending third under pressure, and a pass or a carry is nearly always worth more there, so `ClearConcession` rarely has samples and stays at its prior.
* From 11 to 16.5 m keepers save over nine in ten shots on target, against about three in four in real football. A keeper sees every strike clearly and stands where he should; nothing yet models a screened view or a late set.
* Crossing does not survive a refit. The engine now delivers crosses at realistic rates (about one in seven met, a few in a hundred of the met ones scored), but the carrier compares one action's expected value with another's at a temperature low enough to make the choice nearly the best one, and a cross valued at those rates is worth less than keeping the ball out wide. With beliefs fitted to the engine, crosses vanish after one round and the cross belief can no longer be judged; with the round-one beliefs they are played about seven times a match but believed to succeed more often than they do, which BeliefCalibration flags. The cross value counts a missed cross as the ball lost, and leaves out the corners, throw-ins and second balls a missed cross keeps for the attack; that is the next thing to measure and add.
* The possession belief drifts with every behaviour change and the fit does not settle: each round moves `ThreatWidthPower` between near zero and about one, and a near-zero width makes holding the ball wide as valuable as holding it central, which is what removes crosses.
* Corners are about half the real rate (5.7 a match on held-out seeds against a band from 7 to 14). Saves now give about one a match. Blocks are frequent, but most rebound into play, because a boot is a sphere met nearly head on. Few headed clearances go behind. The shape of a lunging leg, and where a header clears to, are the physics still to be measured.
* The pass belief is a curve over the race margin, and the margin predicts little beyond its sign: most passes sit at a large margin, and the fitted curve is close to a step between the floor and the ceiling.
* The fixed point is noisy. Thousands of decisions sit on the boundary between shooting and keeping the ball, so a fit round can swing the threat curve by a third. Damping and 32 matches a round keep it settling; a smaller corpus does not.
