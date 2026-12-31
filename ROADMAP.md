# Roadmap

What we are building and in what order, from `v0.1.0` to `v1.0.0`. Every release ships when its checks pass, not on a fixed calendar date.

## Versioning path to 1.0.0

FootballEngine follows [Semantic Versioning](https://semver.org/). Each `0.x.0` minor release closes a concrete set of gameplay, simulation, visual or usability gaps, while `0.x.y` patches address bugs and regressions.

### 0.1.0 (Shipped)

First playable, versioned milestone:

* Deterministic 40 Hz SIMD match engine with 22 independent players, ball physics, contacts, refereeing and cross-platform hash verification.
* Organic end-to-end set pieces (timing, run-ups, non-grid layouts, 14 procedural routines and smooth broadcast camera transitions).
* WebGPU 3D match viewer with five cameras, play-reading overlay, replays, goal celebrations, synthesised audio and Blender-authored PBR assets (athletes, turf, ball, flags, goals/nets, dugouts, LED boards, stadiums, crowds and day/dusk/night HDR skies).
* Full career loop: 30 countries, calendar, cups, national teams, squad, tactics, training, academy, scouting, transfers with deadline day, finances, stadium works, board, rival managers, player memory, news and inbox.
* OKLCH multi-theme desktop client in English and Spanish with command palette and keyboard-first navigation.
* Local mod editor and `.femod` packaging pipeline.
* Size-optimised self-contained single-file Windows x64 and Linux x64 releases with built-in SHA-256 verified self-updater.

### 0.2.0 (Next: Match balance and tactical depth)

* Bring corpus match statistics tighter to league bands: throw-in retention, corner conversion rate and resilient low/mid defensive blocks (`FootballEngine.Lab validate` and `setpieces` held-out seeds).
* Expand rival manager in-match tactical repertoire across game states.
* Add stronger dedicated man-press orders and richer set-piece routine customisation.
* Polish edge-case set-piece animations (short goal-kick centre-back facing, kickoff ball-placement touch).

### 0.3.0 (World depth and people)

* Incoming loans from other clubs to complete the transfer market loop.
* Club captaincy, staff who remember past decisions and deeper dressing-room relationships.
* Press conferences and multi-turn conversations with real consequences.
* Deeper regional and club identity across the 30-country world.

### 0.4.0 (Viewer polish and presentation)

* Slow-motion and frame-step controls in match replays.
* Procedural club badges across UI, kits and stadium boards.
* Richer facial expressions during celebrations, fouls and key moments.
* Fresh gameplay clips and UI screenshots captured from the current engine.

### 0.5.0 to 0.9.0 (Original world, UX polish and stability)

* Replace all temporary real-club test names with a complete, original 30-country world.
* Full pass over every screen in English and Spanish for clarity, accessibility and consistent workflows.
* Extended multi-season soak tests (10+ seasons) covering economy, aging ecology, schedules and save migration.
* Performance and startup-time tightening against `perf/budget.txt`.

### 1.0.0 (Stable release)

* Stable save schema with forward migration guarantees across `1.x` releases.
* Validated Windows and Linux packages with complete original world, calibrated match engine and mod ecosystem.

## Later (Post-1.0)

* Online mod sharing and deeper competition rule scripting.
* Additional platforms (macOS) once Windows and Linux are rock solid.
* Multiplayer / online leagues once single-player depth is complete.

## How we decide something is done

Each item closes with a test or a measurement, not by eye. Match engine changes are verified on held-out seeds in `FootballEngine.Lab`, long saves of ten or more seasons run as automated tests, and visual work is judged on native 2560x1440 captures.
