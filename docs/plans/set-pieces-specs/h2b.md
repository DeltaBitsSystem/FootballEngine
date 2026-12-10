You implement a fully designed change in the F# repo /home/pablo/Projects/FootballEngine (football match engine, .NET 10). Read AGENTS.md first (no failwith in runtime code, no Unchecked.defaultof, every behaviour number in BalanceConfig/SetPieceConfig with a one-line WHY comment and validated in Match/Config/ConfigValidation.fs, systems read ctx.Config, comments explain why never what and never start with the word "why", 4-space indentation, never weaken tests). Design: docs/plans/SET_PIECES_PLAN.md, "Layouts" (corner and free kicks). Do NOT touch README.md or docs/plans/TEST_SUITE_REDESIGN.md. Do not commit. No Co-Authored-By/AI attribution. Wrap long commands in `timeout` (builds 400, tests 590). The uncommitted working tree (tasks H1 and H2a: new kinds, takers in Match/Restart/SetPieceTakers.fs, layouts in Match/Restart/SetPieceLayout.fs, RestartRole cases Runner/Marker/ZonalDefender/RestDefence/ShortOption/PostGuard/Decoy, RestartTarget.Run) is the baseline; build on it, never revert it. Read SetPieceLayout.fs and SetPieceTakers.fs first and follow their style.

## Task H2b: corner, direct free kick (wall) and crossed/short free kick layouts

Coordinates: g = MatchMath.goalX side (goal attacked), o = ownGoalX side, d = goalDirection side, corner flank sY = sign of spot.Y. All numbers become SetPieceConfig fields with why-comments (validated). Every mark is clamped to the pitch and must pass RestartRules.validate. Opponents of the kicking side at least WallDistance (9.15 m) + TargetTolerance from the ball, always.

Aerial threat of a player = Heading*0.5 + JumpingReach*0.3 + Strength*0.2.

### Corner, attacking side
- Taker (crossing taker from SetPieceTakers) Executor at the spot (existing CornerTakerOffset).
- Runners: the 4 highest aerial-threat outfielders (5 when the side is losing or drawing after minute 80 — read the score/tick from world.State; keep it simple). Zones (Run points): near post (g - 2.5d, sY*3.0), far post (g - 3.5d, -sY*4.0), penalty spot (g - 10.5d, 0), six-yard centre (g - 4.0d, sY*0.5) — the 5th, if any, goes to the far edge of the six-yard box (g - 6.0d, -sY*7.0). Assign the highest threat to the penalty spot and far post first, then near post, then centre (document why: the far post and spot are where most headed goals from corners come from). Each runner's static mark (Position) is a start point clustered around the penalty spot and the edge of the six-yard box: (g - 12.5d, y) with y spread -6..+6, so they attack their zone when the kick is struck. Role Runner, Run = zone.
- Two players on the edge of the area for second balls: (g - 19.0d, ±7) role Support.
- Optional short option (role ShortOption) at (g - 1.0d? no: along the goal line 10 m from the corner flag toward the box: (g - 1.5d, sY*(HalfWidth - 10))) only when SetPieceConfig.CornerShortChance (default 0.1) passes — this needs an RNG draw: the planner has none, so use a deterministic hash of (restart id, tick) mapped to [0,1); document that the planner is pure so the draw comes from the restart identity.
- Rest defence: the 2 lowest-threat Defenders/FullBacks (or the 2 deepest outfielders if not enough) at (o + 38d, ±10); everyone else not assigned: role Support at (g - 30d, current y clamped to ±25).
- Action: RestartCross aimed at the Run point of the chosen target runner = the highest-threat runner (or, with the short option active, RestartPass to the short option). Keep RestartCross's (x,y) = that Run point.

### Corner, defending side
- Goalkeeper at (g + 0.0... on his goal line: x = g - 0.5d (half a metre off the line), y = -sY*0.8 (slightly to the far post)), role Goalkeeper.
- Zonal defenders: 3 highest aerial-threat defenders at the six-yard line (g - 5.5d) with y = -3, 0, +3 (sign by flank so the first is near post), role ZonalDefender.
- Post guard: one defender at (g - 0.8d, sY*3.4), role PostGuard.
- Man markers: each attacking Runner gets the best remaining defender by Marking (ties: aerial threat) as `Marker runnerId`, positioned 0.8 m goal-side of the runner's start mark (between the runner's mark and the goal centre).
- One player at the edge of the area (g - 17d, 0), Support. The most advanced defending forward stays high for the counter at (g - 52d? i.e. near halfway on the kicking side's half: x = 0 + ... use (o_def? ) — put him at x = g - 50d, y = 0 clamped), role RestDefence.
- Everyone at least 9.15 m from the ball (push radially if needed, then re-clamp).

### Free kick: decision (attacking side), used by the planner for FreeKick
Distance r = MatchMath.distanceToGoal side spot.X spot.Y; lateral |y| = abs spot.Y; depth = distance from the goal line along x.
- Direct shot when r <= DirectFreeKickRange (keep 32 → set to 30 m, why: beyond 30 m direct attempts are rare and mostly wasted) AND |y| <= 22 m AND the kind is FreeKick (never IndirectFreeKick). Taker = direct free-kick taker.
- Else crossed when depth <= 40 m and |y| >= 8 m (wide in the final third) or the kind is IndirectFreeKick within 30 m: layout like a corner but with an offside-aware line (below). Taker = crossing taker.
- Else short pass: today's pass branch with the nearest unmarked teammate 8..20 m away (use the throw-in receiver style: pick the least-pressed of the 3 nearest outfielders), everyone else Support.

### Direct free kick layout
- Wall size N from a table in SetPieceConfig: central (|y| < 10): r <= 22 → 5, <= 25 → 4, <= 30 → 3; half-wide (10 <= |y| < 18): 3 (<=25) else 2; wide (|y| >= 18): 2 (<=25) else 1. Defender count permitting (never more than active outfielders - 2).
- Wall line: let P = near post = (g, sign(spot.Y)*GoalHalfWidth) (if spot.Y = 0 use the post on the taker's foot side: right-footer → left post as seen... keep it: positive Y post). Direction u = unit(P - ball). The wall's first man stands at ball + u*9.15 (covering the near post); the others continue toward the goal centre, each 0.55 m apart along the perpendicular to u, pushed so each is >= 9.15 from the ball. Wall members: defending Strikers/AttackingMids/Wingers/CenterMids nearest the ball first (keep the Defenders for marking), role Wall.
- Goalkeeper: on the line, x = g - 0.4d, y = toward the far post: -sign(P.Y) * 0.35 * GoalHalfWidth, role Goalkeeper (Law: no position rule for a direct FK outside the area; keep it legal under the existing goal-line rule only if the rule applies — check RestartRules and keep consistent).
- Attacking side: taker Executor at the ball, a Decoy at ball - u*1.5 + perpendicular 1.0 (another set-piece-capable player: second best FreeKick), one attacker at the end of the wall (2 m beside the last wall man on the goal side, but >= 1 m from defenders; role Support), three in the box for rebounds at (g - 11d, -6/0/+6) role Runner with Run = (g - 7d, same y), rest defence 2 at (o + 38d, ±10), everyone else Support at their current position clamped to x within [g - 35d, g - 18d].
- Defenders not in the wall: man-mark the attackers in the box (Marker, goal side 0.8 m), the rest zonal on the edge of the area (g - 16.5d - 1, spread), all >= 9.15 m.
- If the spot is less than 9.15 m from the goal line between the posts (possible for IndirectFreeKick in the box): the wall stands on the goal line between the posts (Law 13.2), RestartRules must accept defenders on the goal line between the posts in that case.

### Crossed free kick layout (wide FK or deep indirect FK)
- Defensive line: x_line = clamp(spot.X advanced 1.5 m... simpler: x_line = g - max(11.0, min(20.0, depthOfSpot - 2)) * d — the defending side holds a line between 11 and 20 m from goal and at least 9.15 m from the ball; defenders spread y in [-14, 14] on that line (zonal) and man-mark the runners (Marker on the line beside them).
- A 2-man wall (wide FK) at 9.15 m on the line ball→near post (same wall code with N=2).
- Attacking runners (top 4-5 aerial threat) on the line (onside: their mark x not beyond the second-last defender's line mark), Run points: near post (g - 5d, sY*4), penalty spot (g - 11d, 0), far post (g - 6d, -sY*5), six-yard centre (g - 6d, 0). Action RestartCross to the best runner's Run point.
- Rest defence 2.

### Tests (next to the H2a layout tests)
- corner: 4-5 attacking runners with Run inside the penalty area, defending GK on line, 3 zonal on the six-yard line, every runner marked, everyone >= 9.15 from the ball, plan valid for all four corners and both sides;
- direct FK: wall size per the table at (central 20 m, central 26 m, central 29 m, wide 20 m, wide 28 m), wall first man on the ball→near-post line at 9.15 ± 0.3 m, all wall men >= 9.15, GK on the far half, action RestartShot only for FreeKick (never IndirectFreeKick);
- crossed FK: runners onside relative to the defending line marks, action RestartCross;
- short FK from the own half: RestartPass to a teammate 8..20 m away;
- indirect FK 7 m from goal centre: wall on the goal line between the posts and the plan valid;
- negative controls: a wall man moved to 8 m makes validate fail.

### Validation
Builds: FootballEngine.slnx, FootballEngine.Client.Tests, FootballEngine.Benchmarks (0 errors, no new FS0025); tests: `timeout 590 dotnet fsi scripts/test.fsx --project Core` and `--project Client`; fantomas on changed files; git diff --check. Never change an existing test's expected value without stating the contract reason in the report.

Report: files changed, each point done/not, test counts, failures with exact output, deviations and why.
