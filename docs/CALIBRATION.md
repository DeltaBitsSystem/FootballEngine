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
   dotnet build FootballEngine.Lab/FootballEngine.Lab.fsproj -c Release
   timeout 7200 dotnet FootballEngine.Lab/bin/Release/net11.0/FootballEngine.Lab.dll fit-beliefs 32 8
   ```

   It plays 32 matches with the current beliefs, fits every belief to what happened by maximum likelihood, moves the beliefs halfway toward the fit, and repeats for 8 rounds. Beliefs change the players' choices and the choices change the outcomes, so the fit has to settle rather than be computed once. The last line is the fitted values as `--set` overrides.
3. Try the overrides before writing them down. Every FootballEngine.Lab command accepts them:

   ```bash
   dotnet FootballEngine.Lab/bin/Release/net11.0/FootballEngine.Lab.dll validate 24 --heldout --set ExpectedValue.ThreatPeak=0.21 ...
   ```

4. Copy the fitted values into `defaultExpectedValue` in `BalanceConfig.fs`.
5. If the change moves who beats whom or what tiredness costs, refit the background matches (`quick-styles 36`), copy the printed `ConditionSensitivity` and `StyleEdges` into `defaultQuickMatch`, and check them on other seeds (`quick-styles-check 24 --seed-base 840000`).
6. Check the beliefs and the statistics on seeds the fit never played:

   ```bash
   dotnet fsi scripts/test.fsx --project Core --filter "FootballEngine.Core.BeliefCalibration"
   dotnet FootballEngine.Lab/bin/Release/net11.0/FootballEngine.Lab.dll validate 24 --heldout
   ```

The fit plays the corpus from seed 42. The BeliefCalibration suite plays 24 matches from seed 4660 and fails when a populated band sits more than four standard errors from its belief. Carries and balls taken are judged differently: a carry keeps the ball at almost every decision step, so their beliefs are checked on the losses, and a band with at least 30 losses fails when the realised loss rate is more than 1.5 times off the believed one either way. The suite also proves it can fail: the same samples with a belief doubled or halved must be flagged.

## Reading the audit

`dotnet FootballEngine.Lab/bin/Release/net11.0/FootballEngine.Lab.dll beliefs 24` audits the current beliefs without fitting anything. Each table answers one question.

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
* The defender nearest the ball and still goal-side of it, measured along the line from the ball to the goal, confronts the carrier. Alone, he jockeys `DefensiveTransition.ContainDistance` goal-side of the ball and faces it. With `EngageSupportCount` team-mates goal-side within `EngageSupportRadius`, he engages: he steps up to `ApproachOffset`, follows the carrier across but no longer back toward goal, and closes on the ball as a presser does. He is still the man on the ball and not a presser, so a side out of its press keeps its shape. When every man on the ball gave ground at the carrier's pace, a carrier walked a deep block 30 m into the box with a defender a metre in front of him, and a side playing possession took about nine shots a match from inside 11 m against a deep block. A retreating side meets the carrier only in its own half or near its goal (`EngageGoalDistance`), and a man running back never takes a spot less than `RetreatBallGap` goal-side of the ball.
* He faces the carrier only once he is within `Movement.JockeyDistance` of his spot. Farther away he turns and sprints there first: giving ground at backpedal pace, he lost every race with a carrier running at the box.
* A defender behind the play or guarding depth runs back at `DefensiveTransition.RecoveryEffort` whether or not the team is still in transition, and the two deepest defenders stand inside a cone that narrows toward the posts as they near their goal line (`DepthConeSlope`). Measured across the pitch alone, a ball on the byline left them on the goal line outside the post.
* A defender going to the ball goes round the carrier's body (`Movement.CarrierBodyClearance`) rather than through it.
* A challenge is made when the ball is off the carrier's foot, at least `ContactAction.LooseTouchDistance` from his body, or already nearer the defender. Only a recovering defender goes in regardless, and only he goes in from behind a running carrier (`RunningCarrierSpeed`, `BehindCarrierCosine`).
* The boot is aimed where the ball is when the leg commits, not where it was when the defender decided.

Every challenge ends in an event: `Tackle` and a failed `Dribble` when the boot takes the ball from its holder, a successful `Dribble` when the leg comes back empty and the carrier still has the ball.

Shots and crosses are defended with the body too:

* A defender who has read a shot or a cross (`ContactAction.BlockReactionBase`, less `BlockReactionSkill` for Anticipation) throws a boot at it when its path, within `BlockLookahead`, passes lower than `BlockHeight` and within `BlockReach` of him. The boot goes to the ball's closest approach, with `BlockError` at full stretch, and emits `BlockLunge`. Contact decides the rest, so a block can stop the ball, send it wide or miss it. Standing still, a defender's body met a ground shot only through his feet, and about one shot in fifteen was blocked against about one in four in the top flight.
* A keeper who is not holding the ball turns his palm toward the side he reaches by up to `Keeper.ParryTurnAtStretch` at full stretch, so a stretching save is pushed round the post or over the bar. With square gloves every parry came back into play and no save gave a corner.
* An opponent's shot faster than `Contact.ShotCushionSpeed` cannot be cushioned into control by an outfielder; it comes off the braced limb with `Contact.ShotBlockRestitution`. Treated as a reception, nearly every blocked shot was killed dead at the blocker's feet. A keeper's body block stays with KeeperSave.
* Within `Contact.OwnGoalTrapRange` of his own goal a player who controls the ball leaves it no speed toward that goal. A fast ball cushioned off the side of a boot used to glance on into the net, and about one goal in ten was an own goal.
* A defender who meets an opponent's ball within `Actions.FirstTimeClearanceRange` of his goal, at most `Ball.VolleyContactHeight` off the ground, with an opponent within `FirstTimeClearancePressure` of the point, clears it first time instead of controlling it. The boot's error is `FirstTimeClearanceErrorBase` plus `FirstTimeClearanceErrorSkill` for the touch he lacks, grown by `FirstTimeClearanceTurnError` per radian the ball is turned, as a header's is.

## Running and fatigue

How far and how hard players run is set in `Movement`, and `dotnet run --project FootballEngine.Lab/FootballEngine.Lab.fsproj -c Release -- fatigue A B` measures it per philosophy: distance, high-speed running (over 5.5 m/s) and condition at full time.

* A man keeping his place in the shape walks toward a spot a few strides away and reaches his running pace only when it is `PaceEaseDistance` away. Running to every spot put each outfielder near 22 km a match, twice the real distance.
* A marker, a man regrouping and one taking his place while the ball is dead reach their full effort only `DutyEaseDistance` from where they have to be; nearer, the marker and the man at a dead ball ease toward a walk and the regrouping man toward a jog. Pressing, containing, a run and the carrier go at their effort whatever the distance. A marker a stride off his man ran at 8 m/s, and regrouping alone was over three minutes a match above 5.5 m/s per outfielder.
* Inside `ReactiveRadius` of his place a man steps into it at the pace he would ease from (a walk for the shape), not at his running pace: easing in from a run kept the shape jogging after spots that move with every pass. The keeper keeps his full pace, since his place is his angle on the ball.
* Condition falls with `ConditionDecayPerSecond` times the share of full effort (`ConditionEffortSpeed`) raised to `ConditionEffortExponent`, never less than `ConditionEffortFloor`. Squared, a sprint costs about three times a jog per metre. Linear, every side ended a match near 0.88 whatever it played; squared, with today's rate, regulars end near 0.74 (`fatigue Pressing Fortress 6`), so the last half hour is played by tired men and a substitution made in time shows.
* `fatigue` also reports the share of time the ball is in play, the metres run while it is and while it is not, metres and high-speed seconds by intent, and the dead time by cause with the number of restarts.

* Between matches, `PostMatchConditionCost` is what ninety minutes take from an average player and the weekly recovery is about the same, so one match a week is recovered and two wear a regular down. `world 1 --with-user` prints the legs of every club's best eleven by month.
* `MoraleEffect` moves composure, decisions, anticipation and teamwork with a player's morale, around `NeutralMorale`. Neutral is the middle of the world's median morale over a season (65 in August, 79 in May), printed by the same command. National squads start at 60, so a new world plays its first internationals slightly below neutral.

## Attacking the line

* While his side has the ball a striker stands `Positioning.StrikerLineShare` plus `StrikerLineDirectness` times the side's directness of the way from his formation place to the last defender's shoulder, `CollectiveAttack.OffsideMargin` onside. On formation places alone the most advanced attacker was over 10 m short of the line for four passes in five.
* A receiver ahead of the ball and within `Actions.ThroughBallBand` onside of the line is played into the space behind it, `ThroughBallDepth` past the line and short of the keeper's area (`ThroughBallKeeperGap`). The pass is valued where it is collected, keeps its aim at contact, and the receiver sets off on his run while the passer shapes it, so a run that beats the line too early is flagged. `offsides` reports where receivers stand as passes leave.

## Marking

* Zonal sides hold a zone each, mixed sides hold on to their men within `Positioning.MixedManRange` of goal, man-marking sides follow their men up to `ManToManRange` from their own goal, a little past halfway. Followed into the other half, eight men lost their shape at every pass back: over 80 matches a neutral side marking that way was outscored 165 to 113, and with the limit 114 to 107.
* A man-marking side keeps its deepest `ManToManSpareMen` outfielders free of a man to sweep behind the duels. With every man taken, one beaten duel was a free run at goal, and a neutral side marking man to man conceded twice what it scored against the same side marking mixed.

## Tempo, pressing and the coach on the bench

* Tempo sets how fast a side's ground passes arrive (`TacticalTradeoffs.TempoPassSpeed`, read through `MatchWorld.passArrivalSpeed` by the planner, the strike and the receivers alike) and how hard its men run to offer themselves (`TempoSupportEffort`). The neutral dial leaves both as they were.
* Pressing intensity sets how many men step onto the lanes round the ball (`DefensiveTransition.MaximumScreens`, plus or minus `PressExtraScreens`) and from how far a man may be sent (`PressArrivalExtension`). Before this, a match played at tempo 1 and at tempo 3 was the same match event for event, and so was one at pressing 3 and 4.
* A coach who reads the game (`RivalManager.DiagnosisReadingMin`) corrects what hurts his side, once per trouble and measured from his starting plan. His dials run from 0 to 1 but his line is in metres: an earlier version cut the line to between 0 and 1 metre, so any side with a good coach that conceded three shots defended on its own goal line.
* The same coach notices a change in the other side's plan of `OpponentChangeMin` or more and answers it after `AnswerMinutesSharp` to `AnswerMinutesBlunt` minutes. The worse he reads the game, the more often he answers something that did not change (`AnswerNoise`). Every such move is a `ManagerShift` event, so the viewer can say what he saw.

## Crosses and the air

A cross is a decision with its own geometry, each piece a named value in `Actions` and `Aerial`:

* It is offered only out wide and in the final third: wider than `CrossMinWidth` and within `CrossMaxDepth` of the goal line. The old rule read width alone and offered crosses from a player's own half.
* It is aimed into the delivery zone between `CrossZoneNear` and `CrossZoneFar` from the goal line, within `CrossZoneHalfWidth` of the centre, at the point of the zone nearest the chosen runner. The runner is the team-mate within `CrossTargetRadius` of the zone who is nearest it, with `CrossTargetSkillWeight` metres of credit for a strong header of the ball. The ball arrives at `CrossArrivalHeight`, head height, struck at a speed that grows with its length (`CrossSpeed*`).
* The delivery keeps its aim. A ground pass is re-led onto the receiver's run at the moment of contact; a cross is not, because the runner attacks the zone.
* Both sides read a cross as they read a long ball, and run to where it comes down through `CrossArrivalHeight`.
* While the ball is in a crossing position, `Positioning.BoxRunners` forwards, wingers or attacking midfielders take the near post, the far post and the far edge of the cross zone, held at the offside line until the cross starts their run (`crosses` reports who is in the box as a cross is struck). Holding their shape left 1.6 attackers against 7.7 outfield defenders and one cross in nine met. One runner raised open-play crosses from about 10 to 17 a match and met crosses to the believed rate; three doubled header shots and gave headers 37 % of goals.
* A player is in the aerial contest only if he can reach the meeting point from where his present velocity carries him, so a man sprinting away from the flight is not taken for one who can stop and come back. The man who wins the contest runs at the pace that reaches the point exactly at contact, because he leaves the ground before it and flies on at his take-off velocity. Arriving early at a sprint carried 44 % of claimed headers a metre or more past the ball; 8 % miss now.
* `HeadReach` is the forehead's reach plus the step into a challenge. At 0.75 m a marker at the runner's shoulder was out of the contest, and of 76 first headers by attackers from open-play crosses only 6 were contested, with five or six outfield defenders in the box (`crosses` reports both, and the nearest defender to each header).
* A header at goal has the error of a header grown by `HeaderTurnError` per radian the ball is turned toward goal and by `HeaderContestError` when a rival contests it. Without either, headers scored one in five and over half the goals once forwards attacked the box.
* A header is aimed at goal only within `HeaderShotRange` of the goal line. At 14 m nine in ten headed shots came from 10 to 14 m and headers were 45 % of all shots. Inside the attacking box a header that is not a shot is knocked down to the team-mate nearest `KnockDownDistance` away, or that far toward the penalty spot. Flicked on toward goal, it was a shot the keeper never read: with headers at goal held to 11 m, headed goals rose while headed shots fell by half. `headers` reports headed shots and goals by the strike that delivered the ball.
* A headed clearance has the error of a header, grown by `ClearanceTurnError` for every radian the ball is turned from its incoming line and by `HeaderContestError` when a rival contests it. A keeper's punch keeps its aim.
* An opponent's cross faster than `Contact.ShotCushionSpeed` that meets a leg not set to receive it is blocked like a shot, at `ShotBlockRestitution`, instead of cushioned.
* The cross value counts what a missed cross keeps for the attack: `ExpectedValue.CrossRetention` of the missed crosses leave the ball with the attacking side (a corner, a throw-in, a second ball it gathers), and are valued as a ball held where the cross was struck. BeliefCalibration checks the retained share against it. Counted as lost, a cross was worth less than keeping the ball out wide.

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

* The beliefs were not refitted after the man on the ball learned to engage, man-marking sides gained a spare man, running and fatigue were graded and missed crosses gained a retained value. Two refits (`fit-beliefs 32 8`) diverged: the first made the held-out statistics worse (total error 9.9 against 8.1) and removed crosses; the second, with cross retention, oscillated between 15 and 29 shots a match from round to round, drove `ThreatWidthPower` to 0.05 and removed crosses again. The earlier beliefs stay. After forwards attacked the box and played on the line, one damped round of the fit (`fit-beliefs 32 1`) was applied: it passed every BeliefCalibration check at 40 matches except the power of the halved shot belief, so the suite now plays 60. At 60 matches the possession value fails in the bands nearest goal and 32 to 40 m out; a second round moved `ThreatWidthPower` to zero again. The belief reads distance and angle only, so it cannot know that a ball 35 m out with a forward on a high line's shoulder is worth more than one against a deep block. Before that, the possession value did not pass either: from 6 to 40 m possessions score about 1.35 times as often as believed. Fitting peak, decay and floor to that with the width held at one (`ThreatPeak` 0.1765, `ThreatDecay` 14.6 m, `ThreatFloor` 0.0065) passed the whole suite, and on held-out seeds halved shots to 15.6 a match with 27 % scored: a carrier who values the ball that highly waits for a near-certain chance. Possessions are worth that much because chances near goal are converted too easily, and that is what to fix, not the belief.

* After attackers' headers were contested and headers beyond `HeaderShotRange` were knocked down, a damped fit round (`fit-beliefs 32 1`) took held-out shots to 41 a match and `ThreatWidthPower` to zero again, with or without the width held, so it was not applied. The cross and pass beliefs were set from the audit of the tuning corpus instead (`beliefs 32`, seed 42): met crosses 0.204 against 0.266 believed scaled `CrossBaseSuccess`, `HeaderConversion` is the share of met crosses scored, `CrossRetention` the share of missed crosses the attack kept (0.49), and passes completed about two points above the curve in both bands, so its floor and ceiling rose by 0.02. Every BeliefCalibration check passes on the held-out corpus except the possession value.
* The possession value was believed lower than it played because the planner's search overrated what it planned, not because defences failed to win the ball. The turnovers probe (`turnovers`, 12 held-out matches) counts about 229 changes of possession a match, spread over the pitch: loose balls 87, tackles 60, passes not completed 27, balls out 20, shots 14, fouls 14, first touches lost 7. The attack probe (`attack 12`, seed 42) showed the search turning shots down: under 11 m a shot was the best first action about 154 times a match but the best after the search only 15, because the continuations it planned were worth 0.29 against 0.07 for the same options at the first step. A planned carry ran at dribbling speed straight at goal for half a second, through opponents the projection does not move, so four planned steps took the carrier to the goal line and the shot there was worth more than any real shot. A planned carry now gains `CarryAdvance`, what a carry is believed to gain before the next decision; later passes in a chain count their completion and the threat conceded where one is cut out (`ChainPassing`); and outfield opponents close on a planned shot at `ChainClosingSpeed`. With the shot and pass beliefs refitted once (`fit-beliefs 32 1`, seed 42) every BeliefCalibration check passes, the possession value included, and held-out shots rose from about 20 to 24.4 a match. Goals fell to 1.8, because the shots now come from 11 to 25 m and the engine converts those badly: on the tuning corpus 2.8 % from 11 to 16.5 m, with 56 % wide and nine in ten of those on target saved. The shot outcomes probe (`shot-outcomes 16`, seed 42) now prints the speed a ball arrives at the first touch and leaves it. Nearly every keeper contact is with the hands at 12 to 20 m/s: below about 16 m/s he catches it, above it the square parry (`ParryRestitution` 0.25) drops the ball in front of him at under 8 m/s and he gathers it. Of about 17 open play shots a match about 4 end held by him and 0.3 go behind for a corner, against about a third of saves in real football. Treating a shot into his legs or chest as a braced block changed nothing measurable, because such contacts are rare, so it was not kept. A parry now keeps a little under half the shot's pace (`ParryRestitution` 0.45, from 0.25): on held-out seeds goals rose from 1.8 to 2.3 a match, conversion from 8.5 to 10.0 % and saves from 77 to 75 % of shots on target. Corners did not move (5.7). In the crosses probe (`crosses 16`, seed 42) a defender's header from a cross goes out over the touchline 4.7 times a match and behind for a corner 0.7 times, and a cross struck into a defender's leg is kept or goes out for a throw-in, almost never behind: that is where the missing corners are. With the faster parry, possessions again scored more often than believed, and the possession value check failed. One damped fit round (`fit-beliefs 32 1`, seed 42) raised the far threat (`ThreatDecay` 11.1 to 12.3 m, `ThreatWidthPower` 0.77 to 0.58) and passes every BeliefCalibration check, with held-out goals at 2.6 and conversion at 14 %, but shots fell to 20.1 a match and Fluid dominates the philosophy matrix again (1.81 points a match, unbeaten; Pressing 0.98). The belief and the balance still pull against each other: a carrier who values the ball more keeps it, and the side built on keeping it profits.
* After players began to tire and morale reached the pitch, the possession value was refitted alone (`fit-beliefs 96 1`, only the four `Threat` values kept). On 160 matches from seed 9000 the ball 11 to 20 m out had been believed worth about half as much again as it scored, before and after those changes; the 60 matches of the suite were too few to show it. Seven of the eight judged bands now agree and the 11 to 16.5 m one is still high (0.070 believed, 0.047 scored). Taking the whole fit raised shots and goals further, so it was not applied. The philosophy matrix did not change shape: Direct and Fluid lead with about 1.8 points a match and Pressing trails with 0.9.
* Outfielders cover about 16 km a match (`fatigue`). While the ball is in play they move at about 3.1 m/s, close to real football, but the ball is in play about 84 % of the playing time against about 57 % in top flights. Each restart is taken within the award-to-kick medians of the set-piece plan; what is missing is the time between the ball leaving play and the award (fetching the ball, a fouled man getting up), and about 25 throw-ins and 5 corners a match against about 40 and 10.

* The six philosophies are within reach of each other, and who beats whom is faint. On 30 corpus seeds from 820000, 60 matches a pair (`styles 30 --seed-base 820000`), Fluid takes 1.56 points a match, Direct 1.53, Possession 1.39, Counter 1.33, Pressing 1.23 and Fortress 1.20; before the fixes above the range was 0.86 to 1.79. One standard error of a pair is about 14 goals, and only Direct over Fortress and Fluid over Pressing, Counter and Fortress clear it. Fortress beats nobody clearly: about half the goals come from 16.5 to 25 m, scored at 6 to 10 %, well above real football, and a deep block invites exactly those shots. A tuning run needs at least 60 matches a pair or knob; at 16 the table reorders itself between seeds. `knobs 40 --only TEXT` measures one dial, and `style A` one philosophy against the rest.
* Fair falls are rare. With `FallInjuryChance` at 1, six seeds produced about one fair fall a match after the planner fix and about 2.8 before it, when carriers ran into defenders; real players go down from fair challenges far more often. The injury and dropped ball tests search a whole match of their seeds for one.

* Style terms (`Style*`) and `Temperature` are preferences, not beliefs: they shape how a player chooses between options of similar value, and nothing fits them.
* Clearances are offered only in the defending third under pressure, and a pass or a carry is nearly always worth more there, so `ClearConcession` rarely has samples and stays at its prior.
* From 11 to 16.5 m keepers save over nine in ten shots on target, against about three in four in real football. A keeper sees every strike clearly and stands where he should; nothing yet models a screened view or a late set.
* Crossing does not survive a refit. The engine now delivers crosses at realistic rates (about one in seven met, a few in a hundred of the met ones scored), but the carrier compares one action's expected value with another's at a temperature low enough to make the choice nearly the best one, and a cross valued at those rates is worth less than keeping the ball out wide. With beliefs fitted to the engine, crosses vanish after one round and the cross belief can no longer be judged; with the round-one beliefs they are played about seven times a match but believed to succeed more often than they do, which BeliefCalibration flags. The cross value counts a missed cross as the ball lost, and leaves out the corners, throw-ins and second balls a missed cross keeps for the attack; that is the next thing to measure and add.
* The possession belief drifts with every behaviour change and the fit does not settle: each round moves `ThreatWidthPower` between near zero and about one, and a near-zero width makes holding the ball wide as valuable as holding it central, which is what removes crosses.
* Corners are well under the real rate, about five a match on held-out seeds against a band from 7 to 14 (`validate`, `crosses`, `shot-outcomes`). Contested headers, blocked crosses and a header clearance that keeps part of the cross's momentum each added little or nothing; the last was not kept. Of the open-play crosses almost none ends in a corner: defenders head them up the pitch or out for a throw-in, or control them, since most reach a defender with no forward within a few metres. Of about 25 shots, half go wide for a goal kick and blocks rebound into play rather than behind. Saves give about one corner a match. Raising the header's turn error to 1.5 gave one more corner a match from crosses; the missing corners are spread across blocks, saves and clearances, and no single value restores them.
* Offsides are about 1.6 to 2.6 a match on held-out seeds against about 3.5. Forwards stand on the line less often than real ones, because a striker's duty in an attacking pattern can still pull him off it.
* The pass belief is a curve over the race margin, and the margin predicts little beyond its sign: most passes sit at a large margin, and the fitted curve is close to a step between the floor and the ceiling.
* The fixed point is noisy. Thousands of decisions sit on the boundary between shooting and keeping the ball, so a fit round can swing the threat curve by a third. Damping and 32 matches a round keep it settling; a smaller corpus does not.

## Collective intelligence and stat audits

`FootballEngine.Lab` also provides two diagnostic audits and a Sep-CMA-ES optimizer that separate collective football quality from player-attribute scaling:

1. **Collective intelligence audit (`collective-audit`)**: plays mirror matches where both sides share identical flat attributes (default `70`, or e.g. `--skill 62`) and identical tactics, measuring hold time, passes per possession, pass-to-dribble ratio, PPDA, line-breaking passes, packing, xT added, transition velocity, counter-press latency, inter-line spacing, rest defense, pass-network entropy, and shot accuracy.
2. **Philosophy fingerprint audit (`philosophy-audit`)**: compares each `Philosophy` (`Possession`, `Pressing`, `Counter`, `Direct`, `Fluid`, `Fortress`) on flat-70 mirror squads to verify tactical differentiation (PPDA, circulation, transition speed, compactness).
3. **Attribute scaling audit (`stat-audit`)**: plays two-legged matchups across strength gaps (`85 vs 70`, `70 vs 55`, `85 vs 55`), runs single-attribute `+15` ablations over flat `70` to compute the dominance ratio, and compares `flat-62` vs `flat-75` shooting.
4. **Evolutionary optimizer (`train-collective` / `train-stats`)**: runs Sep-CMA-ES with Common Random Numbers and strict train/validation/held-out seed splits against the collective scorecard and `validate` league bands, writing `best-overrides.txt`, `summary.txt`, and `history.csv` under `artifacts/lab/`.
5. **Visual play-clip feedback (`play-film` / `play-scenarios`)**: pure-F# 2D tactical renderer (`ClipRenderer.fs`) that captures 10 fps snapshots with Decision X-Ray pass vectors, defensive line spacing, and a readable legend footer, rendering both MP4s and 6-panel PNG storyboards for full matches (`play-film`) and 4 fixed 6s tactical micro-scenarios (`play-scenarios`).
