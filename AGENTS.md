# AGENTS.md

Rules for anyone changing FootballEngine: people, coding agents and implementation sessions alike. Humans start with [CONTRIBUTING.md](CONTRIBUTING.md); this file is the complete set of rules, and where the two disagree this one wins.

These rules describe how the project works, not its current state. Facts that go stale (test counts, timings, version numbers, plans in progress) do not belong here: read them from the code, `global.json`, the test runner or the docs that own them.

## What the project is

FootballEngine is an offline, deterministic football management game written in F# on .NET, with a desktop client and WebGPU match viewer built on Fenix, the project's own F# WebGPU toolkit (a git submodule in `external/Fenix`).

The aim is a match where collective behaviour emerges: players decide for themselves within a frame the team sets, the manager shapes that team with every decision, and the result is a consequence of what happened on the pitch, never an input to it. A 2 to 1 must have causes that can be traced, link by link.

Two goals pull against each other and both count. **Realism:** results have causes, and tactics, fatigue and decisions matter. **Fun:** drama, and surprises that make sense afterwards. When a change trades one for the other, say so.

## Getting started

```bash
dotnet build                                   # the SDK version is pinned in global.json
dotnet run --project FootballEngine.Client/FootballEngine.Client.fsproj -c Release
dotnet fsi scripts/dev.fsx check               # build everything and run the fast test tier
dotnet fsi scripts/test.fsx                    # the full gate
dotnet fantomas .                              # format; the pre-commit hook runs --check
```

`scripts/dev.fsx` and `scripts/test.fsx` are the entry points for everyday work. Their headers list every command; prefer them over hand-written command lines.

## Where things live

| Project | What it holds |
|---|---|
| `FootballEngine.Core` | Domain, game data, world progression and the match engine. No UI, and no I/O beyond explicit adapters. |
| `FootballEngine.Core.Tests` | Expecto suite for Core: domain, content, world, match laws and causal behaviour. |
| `FootballEngine.App` | Everything the desktop app does without drawing: MVU state, SQLite persistence, settings, localization, runtime workers and character animation. |
| `FootballEngine.Match3D` | The WebGPU match viewer. |
| `FootballEngine.Client` | The Fenix app: views, the program entry point, and the screenshot and smoke runs. |
| `external/Fenix` | The Fenix toolkit as a git submodule. Its pin moves only through `scripts/dev.fsx sync`. |
| `FootballEngine.Client.Tests` | Persistence, MVU, workers, presentation, animation and asset contracts. Built separately. |
| `FootballEngine.Benchmarks` | BenchmarkDotNet micro benchmarks. Built separately. |
| `FootballEngine.Lab` | Calibration and measurement CLI (`validate`, `sweep`, `profile`, `hash`, `laws`, `diagnose`). |
| `Tools/` | Probes and authoring tools: mod CLI, diagnostics, Blender pipelines, the asset bench. |
| `Content/Builtins` | The built in world as editable mod workspaces, one per country or confederation. |
| `Data/Builtins` | The packed `.femod` files built from `Content/Builtins` (`dotnet fsi scripts/dev.fsx builtins`); never edited by hand. |

Core never references Client. The match engine knows nothing about careers, and the career knows nothing about rendering.

### Fenix first (no parallel rendering or UI stacks)

`FootballEngine` and `external/Fenix` are developed together as one stack. Before writing any 2D/3D rendering, offscreen capture, PNG encoding, text rendering, GPU utility, layout, or UI control in `FootballEngine.Client`, `FootballEngine.Match3D`, `FootballEngine.Lab`, or `Tools/`, check what `external/Fenix` already provides (`Fenix.Core`, `Fenix.Gpu`, `Fenix.Render` `ICanvas`/`Png`, `Fenix.Render.WebGPU` `WebGpuUiRenderer`/`CanvasCapture`, `Fenix.Controls`, `Fenix.Dsl`, `Fenix.Elmish`).

- Do not add parallel rendering or image stacks (Python/PIL, SkiaSharp, custom software framebuffers, or third-party UI toolkits) to work around Fenix.
- If a reusable graphics, capture, or UI capability is missing or buggy, implement or fix it in Fenix rather than duplicating it inside `FootballEngine`.
- Change Fenix in `external/Fenix`, on its `main`, where the game shows the result at once. Commit there and here, then run `dotnet fsi scripts/dev.fsx sync`, always, when the change is finished. It tests Fenix, moves the `main` of the Fenix folder beside this one, and takes it to every game, committing each pin only where that game's whole gate passes. This game's gate is the `check` line of `.gitmodules`.
- Never move the pin by hand, keep a branch of Fenix for this game, or push this repository before Fenix. What the sync reports as failed or skipped is explained in `external/Fenix/AGENTS.md`, "One Fenix for every game".

### The match engine, `FootballEngine.Core/Match/`

```
Contracts/   types only: World, frames, MatchState, MatchEvent/EventData, BalanceConfig, Rng, Observation
Config/      config validation, the effective config resolved before kickoff
Stepper/     Scheduler, SystemsTable (the one ordered list of systems), Stepper, EventApply
Systems/     Ball/, Players/, Team/, Referee/, Manager/: one module per system, each a SystemStep
Restart/     restart planning and the laws a restart must satisfy
Simulator/   MatchFactory, MatchSession, Simulator.runMatch (Result based), replay projection
Analysis/    derived reports read after the match; never feeds back into the simulation
```

One tick:

1. `EventApply` reduces the events buffered last tick into `MatchState`; their kinds become this tick's trigger flags.
2. The stepper walks `SystemsTable` in order and runs each system whose triggers fire (an event kind, a change in the flow of play, or a cadence as fallback).
3. A system is `SystemStep = SystemContext -> Rng -> World -> EventBuffer -> Rng`. It reads `World`, writes only the state it owns and appends `MatchEvent`s. Each system draws from its own deterministic RNG stream.

Systems never call each other. They talk through `World` and events: decision proposals go in `TeamWorld.PendingActions`, review snapshots in `World.Reviews`, evidence in `World.Observation`. The order of `SystemsTable` is part of the behaviour, since it decides what each system sees and how the RNG is consumed. `docs/evidence/MATCH_ENGINE_FOUNDATION.md` records the ownership, ordering and determinism contract.

`MatchSession.advanceTo` is the only way to move a match forward. Fast simulation, live play and replay run the same systems; only what gets published differs.

### The world, `FootballEngine.Core/World/`

`WorldRunner` and `WorldScheduler` advance the career one day at a time through fixed phases. `Phases/` holds the season steps, `Agents/` the clubs, boards and staff, and `Supervisors/` and `Pulse/` the stories, pressure, job market and season ceremony that are written from match results. One fixed order means one source of truth: a story can only describe something that already happened, and a result is never applied twice.

### The app, `FootballEngine.App/`, `FootballEngine.Match3D/` and `FootballEngine.Client/`

In `App`, `AppState/` holds the MVU state (`Types.fs`), messages (`Msg.fs`), slices and update modules, with `AppState/MatchRuntime.fs` as the worker that runs a live match; `Routing/Route.fs` has the routes, `Database/` persistence, `Settings/` preferences and file locations, `Animation/` the character poses. In `Client`, `Views/Pages` has the pages, `Views/Ui` the game kit over the Fenix DSL and `Views/Shell.fs` the frame around them. `Match3D` is the viewer. Rendering never decides a sporting outcome: it only draws what the engine published.

## Design principles

1. **Individual and collective intelligence feed each other.** Team systems (`Systems/Team`) set the frame; player systems (`Systems/Players`) decide within it. What players do is what the team reads next.
2. **New intelligence has one obvious home.** If someone wants the team to press better in transition, exactly one place owns that. If the place is not obvious, fix the design before adding the behaviour.
3. **Systems never call each other.** A system reads, does its work, writes the state it owns or emits events. Logic two systems need becomes a shared pure function, not a call into the other system.
4. **No behaviour number lives outside `BalanceConfig`.** If a number changes how the game behaves, it has a name that says what it does, a one line reason, and validation.
5. **The compiler enforces the design.** Contracts are types. Change a signature and follow every error; that is how the system evolves.
6. **Fatigue that only affects speed is not fatigue.** An exhausted player perceives worse, decides worse and chooses safer actions, as well as running slower.
7. **If it emits no event, it does not exist** for the viewer, the replay or the tests. Before building a behaviour, decide what event it emits.
8. **Systems live in event time.** The triggers in `SystemsTable` name the events that wake a system. A cadence is a fallback for gradual change, never the main reason a system thinks.
9. **Determinism is a contract.** The same inputs, seed and commands produce the same match. Capture, UI and formatting never draw from the sporting RNG, and nothing reads files inside a tick. A pure refactor must not change `dotnet fsi scripts/dev.fsx hash`; a behaviour change will, and the commit says why.

## Code conventions

* Follow the [F# style guide](https://learn.microsoft.com/en-us/dotnet/fsharp/style-guide/): `camelCase` for values and functions, `PascalCase` for types and union cases, four spaces per indent. Fantomas has the last word on layout.
* Domain identifiers are wrapper types (`PlayerId`, `ClubId`), not bare integers.
* A system is one module named for what it owns (`KeeperSave`, `ContactDynamics`) exposing `step: SystemStep`. Types go in `Match/Contracts/`, logic in the system's folder.
* Configuration records are named `{Name}Config` inside `BalanceConfig`. Systems read `ctx.Config`, never `BalanceConfig.defaultConfig`.
* F# compiles in file order: a new file goes in the `.fsproj` at the position its dependencies require.
* Failure is a value: `Result<'T, 'E>` (with FsToolkit.ErrorHandling) or `Option`. The simulator reports `SimulationError`.
* User facing text goes through `Localization` in every supported language, never as a literal string.

### Never in runtime code

| Do not | Because | Instead |
|---|---|---|
| `failwith`, `invalidOp`, unhandled exceptions | A crash breaks a deterministic simulation and loses a career | `Result` or `Option` |
| `Unchecked.defaultof` | Garbage values cause bugs far from their origin | `Option` or an explicit value |
| `printfn` for logging | Unstructured and unfilterable | `State.pushNotification` |
| A system calling another | Hides the update order | `World` and events |
| A magic number in a system | Cannot be tuned or validated | A named `BalanceConfig` field |
| Behaviour without an event | Invisible to viewer, replay and tests | Emit a `MatchEvent` |

Benchmarks, tools, tests and one-off setup code may use exceptions and `printfn`.

### Comments

Comments explain why, never what. The code says what it does; a comment earns its place by giving the reason a reader cannot see: why this branch exists, why this value, why this order, what failure it prevents. Every deliberate tuning constant, guard and ordering decision gets a one line reason. A comment that restates the code is deleted. Do not start a comment with the word "why"; the convention makes it implicit.

When a review flags a block as suspicious, first ask whether it is wrong or only missing its reason.

## How to add things

**A match event.** Add the case to `EventData` and its `EventKind` in `Match/Contracts/MatchEvent.fs` and let the compiler list every match that must handle it. Reduce it in `Stepper/EventApply.fs` if it changes state. Add its kind to the triggers of every system in `SystemsTable.fs` that must react.

**A match system.** Create the module in the right `Systems/` folder with `let step: SystemStep`. Register it in `SystemsTable.fs` at the position its inputs require, with its triggers. Keep the state it owns in `World` or in a frame it owns; nobody else writes it. Add the file to `FootballEngine.Core.fsproj` in order.

**A balance value.** Add the field and a default with its one line reason in `Contracts/BalanceConfig.fs`, validate it in `Config/ConfigValidation.fs`, and read it from `ctx.Config`.

**A UI page.** Add the route in `Routing/Route.fs` and handle it where routes are matched. Put the view in `Views/Pages`, and a slice in `AppState/Slices` if it needs its own state. Add the files to the `.fsproj`, then look at it with `dotnet fsi scripts/dev.fsx look <page>`, which captures it in every language at the smallest and the usual window.

**A test.** Add the file to its project's compile order and its suite to that project's `Program.fs`. A file on disk is not a registered test. Suites that play full matches or seasons belong in the full tier only.

## Tests

Tests are Expecto executables, not VSTest projects, so `dotnet test` is not the command. One runner works locally and in CI:

```bash
dotnet fsi scripts/test.fsx                             # every test project: the gate
dotnet fsi scripts/test.fsx --fast                      # edit loop; leaves out full-match and season suites
dotnet fsi scripts/test.fsx --project Core --list       # print the real full names
dotnet fsi scripts/test.fsx --project Core --filter "<full name from --list>"
```

The runner builds first, rejects focused tests and fails on zero executed cases, skips, errors or missing reports, so a typo in a filter cannot pass. Reports and logs go to `artifacts/tests/<run-id>/`. Full names repeat namespace segments: copy them from `--list` instead of guessing. [docs/TESTING.md](docs/TESTING.md) covers the runner.

Long runs (the full gate, calibration, soak) go inside `timeout` so a hang fails instead of waiting forever.

### What a test must prove

* **Acceptance comes first.** Before implementing, state the valid starting state, the action, the observable result, the effects that must not happen and the defect the test would catch. The test's name says what its assertions prove. Comparing a value with itself, or checking that a type exists, proves nothing.
* **Sensitivity.** Show once that a broken, inverted, duplicated or no-op implementation makes the test fail. Review helpers and oracles too: two implementations that share a faulty helper agree while both are wrong.
* **Smallest scenario.** Use the smallest world that exposes the defect. Full matches and seasons are for integration and corpus checks.
* **Real boundaries.** Persistence and career flow are tested against real temporary SQLite databases and real codecs. A mock can isolate a dependency; it cannot certify it.
* **Football validity is statistical.** Judge it on corpora of many matches with justified tolerances and held-out seeds, never by forcing one seeded match to follow a script. Determinism proves reproducibility, not realism or fun.
* **Reproducible inputs.** Fixed seeds, controlled clocks, explicit signals between threads instead of sleeps. A seed that once failed becomes a regression case; never reroll until green.
* **Priorities.** Irreversible damage first (lost careers, money or results counted twice), then blocked player journeys, then wrong simulation. Match engine volume must not hide untested world and UI boundaries.

### Never weaken acceptance to get green

Deleting or disabling cases, widening tolerances, changing expected values, shrinking seeds or workload, swapping real integration for mocks or regenerating golden files each needs a reason based on the contract, stated in the commit. Never special-case fixture names or seeds, and never detect test execution in production code. If the implementation and a test disagree, fix the implementation or show the evidence that the test is wrong.

A green build, a passing filtered subset or a runner self-test is not "all tests pass". Report what ran, what failed or was skipped, and what was not covered.

## High-performance engineering

FootballEngine is performance-critical software: a single match executes over two hundred thousand 40 Hz ticks, and the client renders a 3D WebGPU stadium alongside a reactive HUD. Treat hot paths like systems code, not scripting code.

* **Write for zero allocation in hot loops.** Inside per-tick match systems, contact integration and UI `view` functions, avoid `seq`, `List`, `Array.map`/`filter`/`init`/`concat`, `Option.filter`/`exists` closures, boxing (such as `known.Equals` on struct keys or tuples), and reflection-based `ToString()` on discriminated unions. Reuse per-match scratch buffers (`World.Contact`, `TeamWorld.PositionCache`, `World.AerialCache`) and prefer `uint64` bitmasks with `BitOperations.TrailingZeroCount`/`PopCount` over `bool[]` matrices or `HashSet<int>`.
* **Mind `[<Struct>]` and GC write barriers.** Reserve `[<Struct>]` for small, pure value types. Never mark large records or records holding GC reference fields (arrays, config objects, options of reference types) as `[<Struct>]`: passing or copying them triggers `Buffer.BulkMoveWithWriteBarrier`. Mutate hot per-tick state (`MatchState`, `BallState`, `InterceptState`, SoA arrays) in place and isolate threads at `CognitionView` via `copyInto`/`clone`.
* **Keep hot data `float32` SoA and SIMD-friendly.** Hoist array references out of inner loops. Put dense geometric scans over player arrays in `Match/SimdKernels.fs` (`Vector256<float32>` padded to multiples of 8 with a scalar fallback). Prune with squared distances before calling `sqrt`, and replace repeated `exp`/`pow` calls on smooth bounded curves with per-config lookup tables (`BallAero.dragTableFor`).
* **Use adaptive cadences and per-match cache isolation.** Skip unchanged periodic work (delta-gated `TeamPosition`, shift-cached `AerialPlay`, selective `CognitionThread` offloading for heavy cognition ticks only). Never store cross-tick cached state in `ThreadLocal` or static globals: live matches and lookahead forecasts share threads and ThreadPool workers, so cross-tick caches belong on `World` or `TeamWorld`. `ThreadLocal` is only for scratch cleared before every call.
* **Keep Client and WebGPU rendering off the CPU.** Keep MVU `view` functions free of per-frame reflection and allocations, cache `SKTypeface` and HUD surfaces behind dirty flags, and compute dense spatial overlays (such as pitch control) in WebGPU compute shaders rather than CPU loops.
* **Verify performance with numbers.** After changing any hot path, check both uninstrumented wall time (`bench` and `bench --own-thread`) and allocations (`profile`), and prove determinism across single-threaded and `--own-thread` runs (`hash`).

## Measuring the engine

```bash
dotnet fsi scripts/dev.fsx profile     # time and allocation per system for one match
dotnet fsi scripts/dev.fsx perf        # the same profile held to perf/budget.txt
dotnet fsi scripts/dev.fsx hash        # event hash over the tuning seeds
dotnet fsi scripts/dev.fsx versus <commit> 'market 10 6 7001'   # the same Lab command before and after a change
dotnet run --project FootballEngine.Lab/FootballEngine.Lab.fsproj -c Release -- bench                # uninstrumented warm 1-core match time
dotnet run --project FootballEngine.Lab/FootballEngine.Lab.fsproj -c Release -- bench --own-thread   # uninstrumented warm 2-thread match time
dotnet run --project FootballEngine.Lab/FootballEngine.Lab.fsproj -c Release -- validate             # calibration against league statistics
dotnet fsi scripts/dev.fsx collective-audit                                                          # mirror collective intelligence scorecard
dotnet fsi scripts/dev.fsx philosophy-audit                                                          # tactical KPI fingerprint per Philosophy
dotnet fsi scripts/dev.fsx stat-audit                                                                # strength gap and single-attribute ablation
dotnet fsi scripts/dev.fsx play-film                                                                 # render 10 fps MP4 and storyboard play clips (pure F#)
dotnet fsi scripts/dev.fsx play-scenarios                                                            # render 4 fixed 6s tactical micro-scenarios
dotnet run --project FootballEngine.Lab/FootballEngine.Lab.fsproj -c Release -- train-collective     # Sep-CMA-ES collective intelligence tuning
dotnet run --project FootballEngine.Lab/FootballEngine.Lab.fsproj -c Release -- train-stats          # Sep-CMA-ES attribute scaling tuning
```

Keep calibration and evaluation apart: tune on the documented corpus, judge on seeds the tuning never touched. A change that moves match statistics comes with a calibration run in its commit or PR. Single-threaded `hash` and `hash --own-thread` must always match bit-for-bit.

## Working on the code

These apply to people and agents. They protect work in progress and keep every change reviewable.

* **The working tree is shared.** Check `git status` before starting, preserve changes you did not make, and never revert, reformat or delete them. Untracked files belong to someone until proven otherwise.
* **Build after every edit**, starting with the smallest affected project, and run the relevant tests before the next change. Do not stack unverified edits.
* **The full build** covers `FootballEngine.slnx` plus the separately built `FootballEngine.Client.Tests` and `FootballEngine.Benchmarks` projects. Report warnings separately from errors.
* **Read before editing UI.** Read the whole file and match its layout. In Fenix DSL prop lists, align every prop with the first one after `[`.
* **Indentation errors get whitespace fixes.** In F#, indentation is structure. When the compiler rejects indentation, change only whitespace, copy the column from the neighbouring expression, and keep that fix out of functional changes. Run `git diff --check` afterwards.
* **Clubs dress the interface, not ornaments.** A club that is the subject of a screen appears as its scarf (`Ui.scarf`), and a date that matters as a calendar leaf (`Ui.calendarLeaf`). A selected row is marked by its background. Do not add coloured edges down the side of cards or rows: they say nothing and make every screen look like a template.
* **Check UI with real screenshots.** Use the screenshot workflow and look at the images. A successful build proves nothing about layout, language or interaction.
* **No compatibility layers while in development.** Replace obsolete contracts cleanly. Incompatible saves are rejected with a clear message; user data is never silently deleted or rewritten.
* **Do not trade scope for speed.** Being economical means reading only what is needed and keeping reports short, never delivering a smaller or cosmetic version of what was asked.

### Commits

* Commit only when asked, on the user's branch, in [Conventional Commits](https://www.conventionalcommits.org/) form. The subject and body describe the actual change; validation is reported separately.
* Commits and pull requests carry no AI co-author or attribution lines.
* Never force-push, rewrite published history or push without being asked.
* Before replacing existing work, preserve it in a checkpoint commit that stays reachable in history.
* A commit is a change for review, not a certificate of correctness.

### Delegating to implementation sessions

When the user authorises delegation, the primary agent owns the analysis, the design and the acceptance review; the implementer writes and validates a design already decided.

* **Specify before dispatching:** the objective and its reason, the chosen algorithms and contracts, state ownership and update order, affected files, edge cases, acceptance tests and any performance budget with its measurement. Say what to reuse and what is out of scope.
* **Exclusive file ownership:** each implementer gets a bounded set of files, project files and shared contracts included. Two sessions never edit the same file at once.
* **The implementer** may make ordinary local choices, but must not change the architecture, weaken tests, disable features to meet a benchmark or quietly cut scope. A genuine blocker comes back with evidence and a concrete question.
* **Done means reviewable:** the implementation, its tests, measurements where required, and honest limits. A plan, a green build or a confident report is not completion.
* **Review the real diff** and verify critical behaviour yourself before accepting. Repeated failures call for a diagnosis and a revised design, not another attempt at the same one.

## Documentation

Write docs the way [docs/WRITING.md](docs/WRITING.md) describes: plain sentences, claims backed by something checkable, no slogans, no other games by name, no em or en dashes, and an honest account of what is missing. A change that makes a guide wrong fixes the guide in the same commit. [docs/README.md](docs/README.md) lists which documents describe the current game.

Everything published in the repository is in English. The author keeps personal working notes in Spanish next to the code; they are listed in `.gitignore`, may be read for context, and must never be committed, linked from public docs or quoted in commit messages.

## Visual assets and Blender

* For any Blender work (player models, anatomy, clothing, equipment, stadiums, props, rigs, animation, materials, textures, skies, lighting), load the project skill `.opencode/skills/footballengine-blender/SKILL.md` first, then the relevant specialist skill. To create or rework an asset at the highest quality, follow `.opencode/skills/footballengine-aaa-assets/SKILL.md`: references first, a feature sheet, side by side comparison, independent review and an in-game capture.
* Final visual assets are original project content, down to texture pixels and animation. Reuse tools, algorithms and pipelines whose licences allow it, but imitate the quality of references through our own authoring, never by copying meshes, pixels, clips, logos or distinctive designs.
* Keep editable sources, parameters and seeds, and make every runtime export reproducible. Third party or derived assets keep honest provenance in `FootballEngine.Client/Assets/MatchViewer/LICENSES.md` until they are replaced; a CC0 licence is not a claim that we authored the asset.
* The author's live Blender scene is shared work in progress. Batch authoring runs in isolation and never resets it.
* Asset work is reviewed with a near in-game camera at native resolution, not with enlarged crops.
