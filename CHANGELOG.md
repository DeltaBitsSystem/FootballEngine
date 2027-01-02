# Changelog

All notable changes to FootballEngine are documented in this file. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.1.0] - 2027-01-02

First versioned public milestone on the road to `1.0.0`.

### Added

* **Deterministic 40 Hz match engine:** 22 players that perceive, decide and move at 40 Hz with SIMD kernels, ball flight, spin, bounce, drag, physical contacts, refereeing, VAR review handling and bit-for-bit reproducibility across Linux/Windows and x64/ARM64.
* **End-to-end organic set pieces:** variable preparation timing and run-ups across kickoffs, throw-ins, goal kicks, corners, free kicks and penalties; non-grid layouts, staggered box runs, FIFA referee diagonal positioning, 14 zero-allocation procedural skeletal routines (warm-up stretches, varied defensive walls, corner signals, chest throw-in holds, crouched goalkeeper stances) and smooth critically-damped broadcast camera event transitions.
* **WebGPU 3D match viewer and Blender asset pipelines:** five cameras (broadcast, tactical, behind goal, touchline, close up), GPU pitch-control and play-reading overlays, replay timeline (Replay format v19), goal celebrations, synthesised match audio, rain and day/dusk/night HDR skies with IBL prefiltering. Original Blender-authored PBR packs for athletes (faces, hair, beards, kits, boots), Cycles-baked turf, match ball, flags, cloth-welded goals and nets, dugouts, LED boards, architectural stadiums and instanced crowds.
* **Career mode and world engine:** 30 built-in countries, calendar, league pyramids, cups, national team management, squad, tactics, single-opponent orders and set-piece routines, training, youth academy, scouting ranges, transfer market with loans, release clauses, rival bids and deadline day rounds, club finances ledger, stadium works, board expectations, manager reputation and jobs, news, inbox situations and player memory.
* **Rival managers:** managers with personalities who study your recent matches before kickoff and react to match events (tired or beaten defenders, high line, deep block) with live adjustments and substitutions.
* **OKLCH desktop UI:** English and Spanish localisation, dark/light/club-adaptive OKLCH themes, command palette, keyboard-first shell, club scarves and calendar leaves.
* **Mod editor and CLI:** create, edit, validate, seal and publish `.femod` worlds locally in the same format used by the built-in world.
* **Calibration and diagnostics CLI (`FootballEngine.Lab`):** `validate`, `setpieces`, `profile`, `perf`, `hash`, `world-bench`, `people`, `market`, `collective-audit`, `philosophy-audit` and `stat-audit`.
* **Self-updater and release infrastructure:** root `VERSION` file integrated into `Directory.Build.props`, built-in GitHub Releases updater with SHA-256 integrity verification under **Settings -> Updates**, automated cross-platform CI (`ubuntu-latest`, `ubuntu-24.04-arm`, `windows-latest`, `windows-11-arm`) and size-optimised native single-file packaging (Windows x64 and Linux x64).
* **Photographed stadium and town:** brick, concrete, render, paving, asphalt, slate, clay tiles, gravel, bark, rubber and roof sheet come from CC0 photographs with their own relief and roughness, laid at their real size. Concrete ages in patches and rain stains walls.

### Changed

* Single-core match simulation cut from 5.0 s to under 3.0 s; calendar progression roughly twice as fast with saves batched per stop.
* Players tire across perception, decisions and legs; morale influences composure and decision-making.
* Incompatible saves from earlier pre-versioned builds are rejected with a clear message and left untouched on disk.
* The match viewer's textures are compressed for the graphics card (BC7) instead of raw pixels, and packages carry their animation, sky and model data packed without loss: a smaller game that takes less video memory.
* A match opens in well under half the time on Windows the first time: every kind of thing in the stadium has a short shader of its own instead of one that did it all. Frames also take the card less time.

### Fixed

* Starting a new career no longer overwrites an existing save slot, and the client waits for the last save before exiting.
* Careers always live in the user's application data folder rather than the launch working directory.
* Penalty goalkeeper stays balanced in a crouched set-ready stance during lateral goal-line movement instead of tilting sideways.
* The grass near the ball no longer shows as a darker disc: its blades follow the mowing stripes, are as bright as the turf around and thin out one by one.
* A goalkeeper who catches the ball holds it against his chest while he gets up, and stays where he went down. The ball and the ring used to wait in the air metres away from him.
* The pitch stays on screen with the final score after full time, until the result is confirmed. It used to turn black, or freeze on the picture before a skip.
* The commentary, the chance chart and the goals in the result message show the scoreboard's minute. They used to count half-time and every pause, so a goal in the 91st minute read 109'.
* Minutes played count the scoreboard's time too. A substitute who came on late was credited with none, and the man he replaced with too many.
* The highlights no longer freeze the picture after an order from the bench. The next moment is looked for apart from the match, which goes on meanwhile, and an order late in the match used to hold the screen for seconds.
* The stop for a goal comes with the goal on screen. The highlights could cut to another move one second before it.
* A goal taken back after a video review is part of the highlights. It used to leave the scoreboard unseen.
* Leaving a recording half way closes it. The career used to wait until the whole recording had been watched.
* In a small window the date in the header is always whole, and the cards over the pitch no longer hide behind the match controls.
* The broadcast camera no longer ends up over the main stand's roof in a narrow window when play, or a celebration, reaches the near touchline.
* A drop-down near the bottom of the window opens upwards, stays inside the window, scrolls when it is long, and closes with Escape or a click elsewhere.
* A fast turn of the mouse wheel scrolls as far as it should in every list.
* A match that is still being prepared says so instead of showing an empty pitch.
* The two totals of the chance chart are never written over each other.
* A save from an incompatible version shows its date in the list.
* The demo career keeps its files apart and never uses the player's save slots.
* The theme cards in the settings no longer run under the next column in a small window.

[Unreleased]: https://github.com/DeltaBitsSystem/FootballEngine/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/DeltaBitsSystem/FootballEngine/releases/tag/v0.1.0
