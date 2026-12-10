# Test Suite Redesign

A plan to replace what the tests check, so that a green run means the game keeps its promises. The tests come first. Each new test that fails today points at a defect in the game, and fixing that defect is the work that follows.

This plan was written from the code at commit `c4c38e4` (2026-11-23), without changing any test. There is no backward compatibility: old tests are kept, rewritten or deleted on their merits.

---

## 1. Why

The suite is large, careful and green: 1,386 discovered cases (991 Core, 395 Client), a strict runner and reports that cannot be faked. The game still has these defects, all reproduced at `3a0cc03` or `c4c38e4`:

| Defect in the game | Why no test caught it |
|---|---|
| A formation change during a match has no effect: the event hash equals no change in 4 of 4 seeds. | Command tests check that tactics are validated, queued and stored, never that play changes. One is named "effective tactics expose applied fields without claiming unimplemented effects". |
| The user's order to attack is replaced at the next minute review, in 8 of 8 seeds. | `DecideTests` asserts that a team losing late switches to Attack by itself, which is the behavior that overwrites the user. |
| The user's team changes its own plan 2 to 5 times a match and can request its own substitutions. | `ManagerTests` asserts exactly that: "substitutes a very tired player", "losing late pushes attack". The tests protect a behavior the [vision](../ARCHITECTURE_VISION.md) rejects. |
| Touchline instructions are always rejected, and each tactical order discards the previous one. | No test plays a sequence of user commands through `MatchRuntime.coreCommand`. |
| AI clubs never start a signing, and user offers can wait unanswered for months. | No test advances a world through a transfer window and counts completed deals. `ManagerAgent` and `TransferSupervisor` had no test and no caller. |
| Tactical familiarity does not grow after a match played interactively. | The commit tests check `AttackLearning` field by field. No test compares the two commit paths as a whole. |
| In sampled matches with fresh squads, no starter became tired enough to raise the tired player signal. | Five tests mention condition or fatigue, and none plays a match and asserts how tired players get. |
| `ConditionCritical` exists as an event and is never emitted. | Nothing checks that every defined event can occur. |
| The user side reacts to a red card only on the tick a minute turns, which no sampled red card hit. | `ManagerTests` issues the red card at tick 0, which is a minute tick, so the timing problem is invisible. |

**The pattern behind all nine:** the suite proves that the code does what it does. It rarely proves that the game does what it promised.

---

## 2. What the suite tests today

This section is a snapshot of `c4c38e4`. Its numbers will age; the rules in sections 3 to 7 should not.

### Shape

| Measure | Value |
|---|---|
| Discovered cases | 1,386 (Core 991, Client 395) |
| Full gate, sum of case times | about 1,080 s on a Ryzen 5 5600X |
| Cases under 0.1 s | 911 of 989 in Core |
| Cases over 10 s | 40, which take most of the gate |
| Most used assertion | `Expect.equal`, 2,014 uses, then `Expect.isTrue` with 410 |
| Suites built on `TestBuilders.defaultCtx` or `makeLineup` | 44 files |
| Suites built on a generated world | 13 files |

The runner (`scripts/test.fsx`, `scripts/testing/TestRunner.fsx`) is sound and stays: discovery, strict reports, no empty or skipped green, a fast tier for editing.

### What is worth keeping

| Kind | Examples | Why it is worth it |
|---|---|---|
| Real integration through storage | `Persistence` round trips, autosave queue, slot safety | Protects irreversible damage: lost or duplicated careers. |
| Causal A/B checks | `QuickMatch`: "a stronger eleven outscores the same eleven unchanged"; rival coaches who read better win more | They test a cause, not a number, and survive refactoring. |
| Laws with an independent oracle | ball flight, goal detection, offside line, restart contracts, the race table checked against an exact scan | Physics and rules have answers that do not come from our code. |
| Small decision units | `KeyMoments` units: a goal stops exactly once, the user's own substitution does not stop | Short, exact and named after a behavior the player sees. |
| World invariants | `WorldInvariants`, cost bounds over a long career | They hold over any history, so they find what a scripted case misses. |
| Mod content contracts | resolution, package I/O, publish checks | Mods have absolute priority, and these protect them. |

### What is not

**1. Plumbing instead of effect.** Command tests prove a command was accepted and stored. None proves the match changed because of it. That is how a formation change can be a no-op for months.

**2. Tests that encode the current behavior instead of the decision.** `ManagerTests` and parts of `DecideTests` make the engine's autopilot a requirement. When a product decision changes, nothing in the suite says which tests now contradict it.

**3. A match no career plays.** `defaultCtx` and `makeLineup` give both teams identical players, crowd all base positions into a 30 by 20 metre box in one quadrant, set a defensive line of 0.5 metres where careers use 20 to 60, and name the formation "4-3-3" where careers use keys such as `F433`. `Training/SimulatorRunner.fs` already warns about this. A behavior measured on that fixture says little about the game.

**4. Oracles that restate the implementation.** "gate receipts match the stated formula", "season budgets follow the formula": when the formula is wrong, the test agrees with it. Thirty `Stadium layout` golden vectors pin the output of the generator rather than what a stadium must satisfy.

**5. The same equivalence, proven many times.** At least seven slow cases prove that a match or a season comes out the same however it is run: different advance sizes, silent advance, the cognition thread, presentation policies, one-way versus day-by-day advance. Each takes 25 to 50 s. One harness that checks all of them together would cost far less and fail just as clearly.

**6. Thin coverage where the promises are.** Perception has 4 cases, fatigue across a match none, the user's live control none of effect, the AI transfer market none, and the manager's whole channel from decision to pitch none.

**7. Names that describe history, not behavior.** `Gate0Tests`, `Gate1ImpulseTests` and suites named after plan milestones tell a new reader when a test was written, not what it protects.

**8. Tests tied to internal shape.** Many `CollectiveAttack` and `DefensiveTransitions` cases assert internal bookkeeping such as attribution severing, saturation bounds or decoder overflow. Some are real contracts. Many will break on any redesign without telling us whether the football got better or worse.

---

## 3. What a test must be

Every test in the new suite answers four questions in its own code or name.

1. **Which promise does it protect?** A line of [the game definition](../design/GAME_DEFINITION.md), the [vision](../ARCHITECTURE_VISION.md), a law of football or a data guarantee.
2. **What is the real action?** Something a player, the world or the engine actually does: issue an order, advance a window, play a match, save and reload.
3. **What can be observed?** An outcome the player could notice, or an event the viewer would show. Not a private field, unless the field is the contract.
4. **Which defect does it catch?** Named, and demonstrated: a deliberately broken version must turn it red (section 6).

**Rules that follow from these questions:**

- **Test the decision, not the habit.** A test that asserts behavior the design rejects is deleted, not kept green.
- **Prefer causes to numbers.** Compare A with B, where only the cause differs, over many paired seeds. Absolute numbers belong to calibration, not to the gate.
- **The oracle must be independent.** Use a law, a simpler reference model, a property or a round trip. Never recompute the production formula in the test.
- **Use realistic inputs.** Matches come from a generated world or a scenario built on one, never from a fixture that no career can produce.
- **Prove each property once.** Determinism and equivalence are proven by one harness, not by every suite that happens to run a match.
- **Name behavior.** The name states the promise and the result: "an order to attack holds until the user changes it".

### Built to last

This suite has to keep working for years, through engine redesigns, new features and new contributors. Durability is a design goal, so it gets its own rules.

1. **Tests speak to the game through one small surface.** `Scenario`, `PairedRun`, `CareerLab` and a few observers (section 5) are the only test code that knows how the game is built inside. When the engine changes, that surface changes once, and the promise tests above it do not. Today a redesign can break hundreds of cases that each assemble worlds by hand.

2. **Observe what the game publishes.** Promise and journey tests read the match record, the final state, the saved career and the events the viewer receives. Private fields and `InternalsVisibleTo` are reserved for laws and system contracts, where the internal value is itself the contract.

3. **Every promise has a stable identifier.** A short registry, `FootballEngine.Core.Tests/Promises.fs`, lists each promise with an identifier such as `ORDERS-HOLD`, the sentence it protects and the document it comes from. Test names carry the identifier. When a design decision changes, the registry shows every test that depends on it, and they change in the same commit as the decision.

4. **No unexplained number.** A tolerance comes from its sample size, a threshold from the promise it checks and a game value from `ctx.Config`. A test never repeats a magic number from the code, because the number will change and the test should not have to.

5. **Corpora are versioned.** A corpus records its seeds and the version of the world generator that produced it. When the generator changes, the corpus is regenerated and the difference is reviewed. Expectations are never edited to match.

6. **Golden data only for formats.** An exact expected file is the right tool where a format must not drift by accident: saves, mod packages, replay records. Anywhere else, a golden pins today's output and breaks on every improvement, so an invariant replaces it.

7. **Time is controlled.** Tests drive clocks, workers and presentation with explicit signals. A wait such as the 150 and 300 ms sleeps in `LiveMatchTests` becomes slow on one machine and flaky on another over the years.

8. **Cost is a budget the runner enforces.** Each level has a time budget, and the runner reports the slowest cases and fails when a level exceeds its budget. Without that, a suite grows until nobody runs it.

9. **Few dependencies.** Expecto and the runner stay the only test infrastructure. Property and paired checks use the game's own deterministic random streams, so a seed in a failure report reproduces the case forever.

10. **The rules outlive the plan.** When the phases are done, sections 3 and 5 to 7 move into `docs/TESTING.md` and the testing section of `AGENTS.md`, and this plan is retired. A plan that stays open for years stops being read.

---

## 4. The new structure

Five levels, each with a clear owner, cost and run frequency.

| Level | What it proves | Inputs | Budget | When |
|---|---|---|---|---|
| **Laws** | Physics, rules of football, money and data guarantees | Pure functions and small worlds | under 0.1 s each | every run |
| **System contracts** | Each system reads what it should, writes only what it owns and emits the events it promises | One system on a scenario world | under 1 s each | every run |
| **Promises** | What the game promises the player, as cause and effect | Scenarios from the generated world, paired seeds | under 30 s each | gate |
| **Journeys** | A career works end to end and survives saving | A real career in a temporary database | a few minutes in total | gate |
| **Corpus** | Football looks real across many matches and seasons | Documented corpora, held-out seeds | minutes to hours | before a release, and on calibration work |

Visual review, assets, GPU frames and benchmarks stay outside the gate, as `docs/TESTING.md` already says. They get their own evidence.

### 4.1 Laws

Kept from today and extended with property checks: the ball, contacts, goal and offside geometry, restart rules, the ledger (money is conserved, never spent twice), save integrity, mod resolution. Each law states its source: the laws of the game, physics, or a data guarantee.

### 4.2 System contracts

One contract per system in `SystemsTable.fs`, written once and run against every system:

- it writes only the state it owns;
- it is deterministic for the same world and stream;
- it emits each event kind it declares, and some scenario makes each one happen;
- it never reads `BalanceConfig.defaultConfig` and responds to a changed `ctx.Config`.

The third rule would have caught `ConditionCritical`. The fourth makes principle 4 of the vision testable.

### 4.3 Promises

The heart of the new suite. Each promise is a short list of causal tests. These are the first ones, taken from the game definition and the vision.

**Your orders**
- A formation change during a match changes the team's shape within a stated time.
- An order holds until the user changes it, and two orders accumulate instead of replacing each other.
- A human side with the assistant off never changes its plan or makes a substitution by itself.
- With the assistant on, its reaction to a red card happens whatever tick the card comes on.
- Every control the match screen offers has an effect in the engine, or is not offered.

**Fatigue and perception**
- Over a match with a high press, starters reach the tired signal at some point in the second half, across a corpus of real squads.
- A tired player perceives less, decides worse and intends more conservatively than the same player fresh, on paired scenarios.
- A player with better vision sees more passing options than the same player with worse vision, in the same position.

**Your club, your identity**
- Familiarity with a shape grows the same way whether the match was played live or in the background.
- A club that trains and plays one shape for weeks takes that shape more crisply than one that keeps changing it.

**Rivals that learn**
- A rival who has studied a winning recipe answers it more often than one who has not, on paired fixtures.
- A rival changes approach after the user's tactical change during a match. This test fails today, by design, until the rival reads live changes.

**A world that moves**
- Across a transfer window, AI clubs complete signings, and each one respects budget and squad needs.
- Every user offer gets an answer within a stated number of days.
- Over a season, managers are sacked and appointed, youth arrives and players retire.

**Causes you can see**
- Every key moment the viewer stops for comes from an event in the match record.
- A replay lands on the same state as the live match at every tick it stops on.

### 4.4 Journeys

Three journeys, each run on a temporary database:

1. **A season as a player plays it:** create a career, prepare a match, play it through the live runtime with a few real commands, commit it, save, reload, and continue to the end of the season.
2. **Change of job:** get sacked, receive an offer, accept it and continue at the new club.
3. **A modded world:** publish a mod in the editor, start a career on it and play a week.

Each journey checks the invariants of section 4.5 at every step, not only at the end.

### 4.5 One harness for determinism and equivalence

One table of equivalent ways to run the same match: fast, live, archived, silent seek, different advance sizes, cognition on its own thread, replay from the record. The harness runs each seed once per variant and compares state and events at shared ticks. It replaces the scattered full-match equivalence cases and states its limit: identical results on the same processor architecture.

### 4.6 Corpus

Calibration and statistical validation move out of the gate into an explicit corpus level run by the `Training` tool, with documented seeds, held-out sets and tolerances justified by sample size. A failure here blocks a release, not an edit.

---

## 5. Test inputs

**`Scenario`**, a single builder that replaces `defaultCtx` and `makeLineup`. It starts from a generated world, picks a real fixture and lets a test state only what it changes: a player's condition, a tactic, a manager's trait, a minute and a score. Every scenario is valid by construction, because it is made the way a career makes matches.

**`PairedRun`** runs the same scenario with and without one change over the same seeds, and reports the difference with its uncertainty. Every promise test is built on it.

**`CareerLab`** creates, advances, saves and reloads careers in temporary databases. It owns the clock and the seeds, so journeys never wait on time.

Test helpers get tests of their own. A helper that two tests trust is an oracle, and an oracle that is wrong makes both agree.

---

## 6. Proving that a test can fail

A test that cannot fail proves nothing. Each promise and contract comes with at least one **sabotage**: a small deliberate break in the game that must turn the test red.

| Promise | Sabotage that must fail it |
|---|---|
| Orders change play | Ignore the formation in `MatchSession.applyTactics`. |
| Orders hold | Let `TeamDecide` replace the directive of a human side. |
| Familiarity grows | Remove the familiarity update from one commit path. |
| AI signings happen | Remove the transfer agents from the daily run. |
| Events can occur | Remove the emitter of any declared event. |

Today several of these sabotages describe the code as it already is, which is exactly why those tests start red.

Sabotages run on demand through a small tool, not in every gate. They are rerun whenever the test they guard is changed.

---

## 7. What happens to the existing tests

| Group | Decision | Reason |
|---|---|---|
| `Persistence`, autosave, slots | Keep | Real boundaries and irreversible damage. |
| Physics, goal, offside, restarts, race table | Keep, move to laws | Independent oracles. |
| `QuickMatch` and rival A/B cases | Keep, port to `PairedRun` | Causal already. |
| `KeyMoments` units, routing, world invariants, mods | Keep | Behavioral and exact. |
| `ManagerTests`, user-side cases in `DecideTests` | Delete | They require the autopilot the design rejects. The orders promises replace them. |
| Command validation in `MatchSessionTests` | Keep the contract cases; add effect tests | Validation is a real contract; effect was missing. |
| Scattered full-match equivalence cases | Delete after the harness lands | One harness proves the same with less time. |
| Formula restatements in `Economy` | Rewrite as properties | Money flows, bounds and monotonic causes instead of the formula. |
| `Stadium layout` golden vectors | Rewrite as invariants, keep a few goldens in the asset level | A stadium must be enclosed, seat what it states and fit its lighting; exact numbers belong to asset review. |
| `Gate0Tests`, `Gate1ImpulseTests` | Rename and redistribute | Their content is real, their names are history. |
| Internal bookkeeping in `CollectiveAttack`, `DefensiveTransitions` | Review case by case | Keep what is a contract; delete what pins an implementation; add a promise test for the football it should produce. |
| Cases on `defaultCtx` or `makeLineup` | Port to `Scenario` or delete | The old fixture produces matches no career plays. |

The case count will fall and that is expected. Coverage is measured by promises and sabotages, not by the number of cases.

---

## 8. Order of work

Each phase ends with something that runs.

| Phase | Work | Done when |
|---|---|---|
| **0. Foundations** | `Scenario`, `PairedRun`, `CareerLab` and the observers, with tests of their own; the promise registry; level budgets in the runner. | A real fixture can be played in a test with one stated change, and the runner fails a level that exceeds its budget. |
| **1. Red promises** | Write the promise tests of section 4.3 and their sabotages. Do not fix the game yet. | Each test runs, and each failure has a recorded reason. |
| **2. Fix the game** | One change per red promise: user control, familiarity, transfers, fatigue and perception, events. | Each promise is green and its sabotage still turns it red. |
| **3. Contracts and harness** | System contracts for every system, the equivalence harness, the journeys. | The scattered equivalence cases can be deleted. |
| **4. Retire** | Apply the decisions of section 7. | No test asserts a rejected behavior or uses the old fixture. |
| **5. Corpus** | Move calibration and statistics into the corpus level with documented seeds. | The gate contains no statistical tolerance without a stated sample size. |

Budgets, checked at the end of every phase: the fast tier stays under one minute; the gate stays at or below today's 1,080 s of case time, and should fall once the equivalence cases go.

Work that is already running in other sessions, such as the transfer market, adopts the promise tests for its area when they exist instead of adding tests in the old style.

---

## 9. Decisions

### Taken (2026-11-23)

1. **Statistics in the gate.** A small paired corpus runs in the gate, so a change that flips a statistical promise fails before it lands. Every other statistical promise lives in the corpus level.
2. **Golden data.** Formats (saves, mod packages, replay records) keep exact goldens with an explicit version bump. A few stadium and motion goldens stay as asset regressions; every other golden is replaced by an invariant.
3. **The rival's live reading.** Its promise test is written now and stays red until the feature exists. It is registered as pending in `Promises.fs` and runs outside the gate, so the gate keeps meaning "everything promised works"; the test moves into the gate in the same commit as the feature.

### Still open

1. **The fatigue target.** How tired should a starter be at minute 75 of a demanding match, and how often should the tired signal fire? Phase 1 needs a number with a reason.
