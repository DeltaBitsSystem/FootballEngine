# Navigation around the loop, and visible causes

Two of the demo's promises were not on screen: the sidebar did not follow the main loop
(prepare, play, see the causes, the market) and the post-match page showed a score and a count of events, with
no cause. This document fixes both designs. Backward compatibility is not kept: dead routes and the
`sameDestination` table are removed rather than wrapped.

## 1. One navigation table

**Problem.** The sidebar had 17 entries. Three of them (Staff, Youth, Competitions) opened an "unavailable"
page. Two (Shortlist, Negotiations) duplicated tabs the Transfers page already has. Calendar sat under Settings and
was cut off. Which sidebar entry lights up for a route lived in a separate hand-written table
(`sameDestination`) with a wildcard, so a new route lit up nothing and nobody noticed.

**Design.**

- `Navigation.Destination` is a closed DU, one case per sidebar entry, grouped in sections that follow the
  loop:

  | Section | Entries |
  |---|---|
  | Today | Today, Inbox, News |
  | Prepare | Squad, Tactics, Training |
  | Play | Fixtures, Last match |
  | Market | Transfers, Scouting |
  | Club | Finances, Board |
  | (footer) | Settings |

- `Navigation.destinationOf : Route -> Destination option` matches every `Route` case with **no wildcard**.
  Adding a route is therefore a compile error until someone decides where it lives (or that it lives nowhere,
  like Setup). Sidebar highlighting is `destinationOf current = Some entry`. Nothing else decides it.
- Each destination has one target. Most are a fixed `Route`. "Last match" is resolved from the game state (the
  user's latest played fixture, which opens its post-match page) and is hidden while there is none.
- Routes with no page are deleted: `Staff`, `StaffRoute`, `Youth`, `Competitions`, `Competition`, `Club`,
  `Fixture`, `MatchEvent`, `SeasonClose`. The page dispatcher in `Program.fs` then matches every route without
  a wildcard, so a route without a page cannot compile. A feature comes back with its page, its route and
  its `destinationOf` line in the same change.
- The Transfers page keeps its tabs bound to `TransferRoute`. Shortlist and Negotiations are tabs there, not sidebar
  entries: there is one way to reach them.

## 2. Causes of a result

**Problem.** The match record had every event, but nothing turned those events into reasons. The flagship
example, "your full-back was exhausted and you did not change him", could not even be computed:
`ConditionCritical` existed as an event case and no system emitted it, which is principle 7 in
practice (it did not exist for anyone).

**Design.**

- **The engine emits the fact.** Steering owns condition. It emits `ConditionCritical(side, player, percent)` on the
  tick a player's condition crosses below `Movement.FatigueSignalCondition`, not on every tick he stays below it.
  The cause analysis uses each player's first report. The same event can drive the manager signals later.
- **Core reads the record.** `FootballEngine.Core.Match.MatchCauses.analyse` is a pure function of the event
  list and a lookup of each player's side and role. It returns causes ranked by how many goals they explain,
  at most three. Each cause carries the tick of the moment that shows it, so the viewer can play it. Causes are
  facts the record proves, never guesses:

  | Cause | Proven by |
  |---|---|
  | `TiredAndKept` | `ConditionCritical` for a player who stayed on, then his side conceded |
  | `Finishing` | goals differ from the side's summed xG by at least one goal |
  | `Woodwork` | `Woodwork` events against the goal a side attacked |
  | `SetPieceGoals` | goals shortly after a corner, free kick or penalty the scoring side was awarded |
  | `ManDown` | a red card, then goals conceded by the side left with ten |
  | `RivalShift` | a manager shift, then goals by the side that changed its plan |
  | `SubstituteDecided` | a substitute scored or assisted |
  | `FlankCrosses` | goals following crosses from the same wing |

  The thresholds are readings of a finished match, not simulation balance. They live in the analysis module with
  a one-line reason each, like the viewer pacing in `KeyMoments`.
- **The client phrases it.** The post-match page shows a "Why it ended this way" panel. Each cause is one
  sentence from the user's point of view ("your", "the rival") through one translation key per case, in ES and
  EN, plus a "Watch" button that opens the replay a few seconds before the moment. If the match has no recording,
  the sentence is shown without the button. The old "the score alone does not explain the result" line is
  removed.

## 3. The match report

**Problem.** The post-match page had a score and causes, but no numbers: no comparison, passes, shot map or heat
map. The stored record cannot provide them. It leaves out every foot contact and the restart steps to keep saves
small, and the shot event records where the ball ended, not where it was struck.

**Design.**

- `MatchReport.build` is a pure function of the full event list and each player's side. It reads team totals
  (possession by live time, shots, xG, passes, crosses, tackles, saves, cards, corners, offsides), a 12x8 touch grid
  per side, every shot at the spot of the shooter's latest kick, a timeline of goals, cards and substitutions, and a
  line per player. Coordinates are each side's own: it always attacks +X.
- Minutes are the scoreboard's. The engine emits `PlayClockChanged` whenever the play clock stops or restarts, so the
  report converts any event tick to "63'" or "45+2'" without counting half-time or stoppages.
- `MatchReview = { Report; Causes }` is built once, at the final whistle, from every event and the lineups
  (`MatchOutcome.review`). It travels on `MatchJobResult.Review` and is stored on `MatchFixture.Review`. The client
  reads it and never rebuilds it. A match the background model resolved without ticks has no review, and nor does a
  match saved before schema 14.

## Maintenance rules

- New route: add it to `Route`, the page dispatcher and `destinationOf`. The compiler lists all three.
- New cause: add the case to `MatchCause`, its detector to `MatchCauses`, and its sentence to
  `CausePhrases`. The phrase match has no wildcard.
- A cause must be provable from events. If the fact it needs is not an event, the engine emits it first.
- New report figure: add it to `TeamReport` or `PlayerLine`, read it in `MatchReport.build`, and show it in
  `MatchReportView`. A figure the engine does not emit is not shown as zero: it is not shown.
