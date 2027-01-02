# FootballEngine

[![CI](https://github.com/DeltaBitsSystem/FootballEngine/actions/workflows/ci.yml/badge.svg)](https://github.com/DeltaBitsSystem/FootballEngine/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/DeltaBitsSystem/FootballEngine?sort=semver)](https://github.com/DeltaBitsSystem/FootballEngine/releases)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)

FootballEngine is a free, open source football management game. You run a club: pick the tactics, plan the training, buy and sell players and keep the board satisfied. Each match is simulated player by player at 40 Hz, and you can watch it in 3D, adjust from the touchline and replay it afterwards to see where it was won or lost.

![A goal seen from the main stand camera](docs/media/clips/goal-02.webp)

> **Release `v0.1.0` (road to `1.0.0`).** This is the first versioned milestone: you can start a career, play multiple seasons, watch matches in 3D, edit worlds and replay every match. FootballEngine follows [Semantic Versioning](https://semver.org/): each `0.x` update improves the game towards `1.0.0`. See [Where it stands](#where-it-stands) and [ROADMAP.md](ROADMAP.md).

[The match](#the-match) · [How a goal is built](#how-a-goal-is-built) · [The ground](#the-ground) · [A week at the club](#a-week-at-the-club) · [Where it stands](#where-it-stands) · [Releases and versioning](#releases-and-versioning) · [Running it](#running-it) · [Measuring it](#measuring-it) · [Contributing](#contributing) · [License](#license)

## The match

Twenty two players perceive the pitch, choose what to do and move 40 times a second, while the ball moves with spin, bounce and drag. Your tactics set the frame those choices are made in, so a change from the touchline or at half time shows up in where players stand and what they try. Rain, wind, temperature and grass length change how the ball rolls, bounces and flies.

Fatigue does more than slow a player down: a tired player sees less, decides worse and stops pressing. The full back you left on for 90 minutes is still there in the replay, a step behind. Turning at a sprint costs speed too, so a player brakes before a sharp cut. Low morale affects a player's composure and decisions, never his legs.

Set pieces play out end to end instead of snapping into motion. Before kickoff and during stoppages, players stretch, bounce on their toes, adjust socks, call for the ball, form varied defensive walls, hold throw-ins while scanning options and take realistic run-ups on corners, free kicks and penalties while the broadcast camera glides smoothly between events.

Live matches default to key moments, fast forwarding through quiet stretches and slowing down for shots, saves, goals, cards and set pieces. You can switch between key moments, goals only and the full match at any time while playing.

A match is deterministic. The same inputs, seed and decisions produce the same match bit for bit on Linux and Windows, on x64 and ARM64, and CI checks it across all four runners on every push. Replays store inputs rather than video and play the match again up to the moment you ask for, which also means any strange match can be reported with its seed and reproduced.

The clips below are previews of replays of seeded matches, recorded by the game itself. The viewer only draws what the engine decided.

### How a goal is built

Each player reads the pitch and picks a pass, a run, a press or a cover position. The team adds a frame on top: when the ball is won it decides whether to counterpress or drop back, and in possession it starts a pattern, such as a third man run or drawing the press to one side and switching play, that players can join or ignore. Both layers emit events, and the viewer can draw them over the pitch while you watch: press **Read the play** in the match dock.

The clips below were picked by the game itself. `scripts/media.fsx` plays the same fixture with 48 seeds, reads every goal's events and ranks the moves by where the ball was won, how many players combined, which pattern connected and how far the shot came from. Each goal is recorded twice, once as it plays and once with the play reading on: numbered passes, the pattern and its stage, the defending line, and who presses and who covers.

**A loose ball, and the play switched.** The away side picks up a loose ball 60 metres from goal. Five players combine in three passes through a draw-and-switch pattern, and Emir Sosa finishes from 24 metres.

![The goal as played](docs/media/clips/goal-01.webp)

![The same goal with the play reading on](docs/media/clips/goal-01-reading.webp)

**Won in a tackle, finished by a run in behind.** The home side wins the ball 46 metres from goal and keeps it for seven passes between five players before Mauricio Blanco finishes from 5 metres.

![The goal as played](docs/media/clips/goal-02.webp)

![The same goal with the play reading on](docs/media/clips/goal-02-reading.webp)

**Patient, from the other end.** The home side starts from a loose ball 91 metres out. Four passes between five players end with Mauricio Blanco scoring from 10 metres.

![The goal as played](docs/media/clips/goal-03.webp)

![The same goal with the play reading on](docs/media/clips/goal-03-reading.webp)

[docs/media/CATALOG.md](docs/media/CATALOG.md) lists the three goals with their seeds and the command that records each one again. Across the 173 goals of those 48 seeds the median move lasted 15 seconds, and none had more than 7 passes.

### The ground

![The stadium from inside the bowl](docs/media/match/stadium.webp)

Each club has a ground of its own. A design seed fixes its front, roof structure, masonry and seats, and the stands follow building rules: every row sees the touchline and no stair is too steep. A town surrounds it, and the crowd fills it in the home side's colours. When the club pays for works, the new stands appear in the match.

![Players in the box, seen through the goal net](docs/media/match/detail.webp)

The 3D models are generated offline by this project's Blender pipelines and rendered on WebGPU with PBR materials and HDR sky lighting (daylight, dusk and floodlit night): players with sculpted faces, hair, beards, kits and boots; Cycles-baked turf with mow stripes and wear; match ball, flags, goals with cloth-welded nets, dugouts, LED boards and instanced crowds. The brick, concrete, paving and roofs of the stadium and its town come from CC0 photographs.

Players plant their feet, lean into turns, look at the ball or over a shoulder, celebrate goals and run set-piece routines. You hear touches, shots, the post, the whistle and a crowd that rises with danger. The game synthesises every sound itself, and the volume has its own settings. [docs/MATCH_VIEWER_LIFE.md](docs/MATCH_VIEWER_LIFE.md) explains how the viewer does it.

There are five cameras: broadcast, tactical, behind the goal, touchline and close up. After the match, a timeline marks goals, saves, set pieces, cards and substitutions so you can jump to any of them.

## A week at the club

These screens come from a career a few weeks into the season. The client ships with an OKLCH multi-theme system (dark, light and club-adaptive presets), a command palette and keyboard-first navigation.

[Your desk](#your-desk) · [Tactics](#tactics) · [Squad](#squad) · [Training](#training) · [Scouting](#scouting) · [Transfers](#transfers) · [Finances](#finances) · [Board, news and inbox](#board-news-and-inbox) · [Calendar](#calendar) · [Mod editor](#mod-editor)

### Your desk

![Today](docs/media/ui/today.webp)

The week starts with the next opponent. Their manager has a personality, a record against you and notes on your last ten matches; keep winning the same way and they will prepare for it. The page also lists what needs you today, with what happens if you do nothing: first what runs out within days, then the rest, the most costly to lose at the top. Time moves a day at a time. It stops when something new arrives, when something of yours runs out tomorrow, when you lose a player and on the day of your match. It never plays your match for you.

The first time a page asks for a decision, a few lines above it explain the idea. Each one goes away once read, and Settings turns them all off. The same place lists the keys: Ctrl+Enter continues, Ctrl+S saves, Ctrl+F searches, Alt+1 to Alt+9 open the main pages, and Space pauses a match.

### Tactics

![Tactics](docs/media/ui/tactics.webp)

Pick a shape, place your eleven and name the bench. Each player shows how well they fit the role and how fresh they are. A familiarity bar shows how well the team knows the shape, so rebuilding everything the day before a match costs you.

### Squad

![Squad](docs/media/ui/squad.webp)

Group the squad by line, level, age or value, with condition and morale on every row.

### Training

![Training](docs/media/ui/training.webp)

Choose the week's emphasis and a plan for each player: young players develop, tired ones rest and the first eleven sharpens. Before you commit, the page shows how fresh your eleven will be on match day and how much injury risk you are taking.

### Scouting

![Scouting](docs/media/ui/scouting.webp)

You never see a player's true ability. Level, potential and attributes appear as ranges that narrow while a scout watches the player. A scout follows one player at a time and is paid by the day. The market is ordered by what your staff believe, so it does not give the real number away.

### Transfers

![Transfers](docs/media/ui/transfers.webp)

Search players, follow targets, make offers and track deals both ways. Other clubs buy, sell and loan players among themselves, outbid each other and bid for yours, which you can accept or refuse. An offer that meets a release clause cannot be refused by the club, only by the player: when it is yours you have three days to offer him better terms, and the page says which would keep him, if any. A no always comes with its reason, and after three nobody listens to you any more. When a rival goes past your bid you are told who, how much and until when you can answer. The last day of a window is played by rounds, from noon to midnight, and everybody answers in each one. Prices follow the season: they rise when clubs have money, a rich buyer is asked for more and a club short of wage room sells for less. A player without a club can be signed at any time, by the rules every club follows: a place in the squad, wage room, one a week and a signing fee, half of his value, out of the transfer budget. Good ones do not wait for you: other clubs go for them every day, and one who has just left a bigger club holds out for another like it.

### Finances

![Finances](docs/media/ui/finances.webp)

Clubs earn from television, sponsors, gate receipts and end of season prize money. The board sets your wage budget from what the club expects to earn, and your transfer budget from the cash above a reserve, as every other club does. It looks again in January and gives back part of each sale, and the Finances page says how much. What a club pays a player follows its income too, so a poor club pays less for the same player. Every payment goes through the ledger, and money is reserved before a deal closes so it cannot be spent twice. A relegated club's wages fall, and owners take part of the cash above about four months of income as a dividend. Run up too much debt and the club falls into a crisis, and the press hears about it.

### Board, news and inbox

![Board](docs/media/ui/board.webp)

The board compares your results with the season objective. Supporter mood moves with every match. When you start a career you choose how patient your board is; that never touches the ball or the players.

The page also keeps the story of your time at the club, with promotions, records and legends, and shows the ground with the works on offer. You can extend or roof a stand, close the corners or move to a new stadium and choose between three designs. Each work shows its price, seats and time. The money leaves when you order it and the seats open months later.

![News](docs/media/ui/news.webp)

News covers your club, your league and the rest of the world, written from what actually happened.

![Inbox](docs/media/ui/inbox.webp)

Messages that need you are marked for review. Some ask for a decision: a star wants a bigger club, two regulars have fallen out, an old servant asks how it ends. Each option says what it costs before you choose, and many come back weeks or months later with a result. What you still owe is listed on the home page.

Players remember what you did to them, and take it with them when they change clubs. A good memory makes a player easier to sign and to renew; a bad one can make him refuse, or make the news when he scores against you. His profile shows what he remembers and since when.

### Calendar

![Calendar](docs/media/ui/calendar.webp)

Fixtures and results from the first round to the last. Cup draws are made round by round among the clubs still in.

### Mod editor

![Mod library](docs/media/ui/mod-library.webp)

Start a world from scratch, or edit a copy of a built in country and leave the original alone. The built in world uses the same format, so the editor edits what the game plays.

![Club editor](docs/media/ui/mod-club.webp)

Set clubs, kits, reputation and squads. You can paste a squad from a spreadsheet; players you leave out are generated when a career starts.

![League editor](docs/media/ui/mod-leagues.webp)

Leagues stack into a pyramid, each with its own points rules.

![Publish](docs/media/ui/mod-publish.webp)

Publishing runs the same checks the game runs when it loads a mod.

## Where it stands

You can start a career, play several seasons, watch your matches in 3D and replay them. Here is what works in `v0.1.0` and what is still missing on the road to `1.0.0`.

| Area | Works in `v0.1.0` | Still missing for `1.0.0` |
|---|---|---|
| Match | 40 Hz SIMD-accelerated simulation with ball physics, contacts, refereeing, highlight jump-cuts, organic set-piece timing and layouts, and deterministic replays | Fewer throw-in completions to closer match real rates, more goals from corners, tighter defensive blocks that hold their own over full corpora |
| Your control | Pre-match plan, live formation changes, tactical dials, marking, orders on single opponents, corner and free kick routines, quick playbooks and substitutions | Custom set-piece routines you draw yourself, a dedicated man-press order that changes opponent behaviour strongly |
| Rival managers | Personalities, memory of your recent matches, pre-match plans, live shifts and substitutions, and answers to a tired or beaten defender, a high line or a deep block | Broader in-match tactical repertoire across match states |
| World | Calendar, cups, national teams you can coach, training, youth academy (school, contracts, loans out), transfer market with loans, release clauses, rival bids and deadline day, economy, stadium works, board, news and jobs | Incoming loans from other clubs, richer regional club identity |
| People | Morale, stories, players who remember how you treated them, decisions whose consequences return, and promises | Press conferences, longer conversations, club captaincy, staff who remember |
| Viewer | Five cameras with smooth event transitions, GPU pitch-control and play-reading overlay, Blender-baked PBR players, turf, ball, flags, goals/nets, dugouts, LED boards, growing stadiums, instanced crowds, day/dusk/night HDR skies, rain, goal celebrations, 14 set-piece routines and synthesised audio | Slow-motion replay controls, procedural club badges, deeper facial expression range during celebrations |
| UI and platforms | English and Spanish UI, OKLCH multi-theme system (dark, light and club-adaptive), command palette, keyboard-first navigation, Linux x64 and Windows x64 builds | Full gamepad/accessibility pass, macOS support |
| Mods | Create, edit, check and publish `.femod` worlds locally | Online sharing, deeper competition rule editing |

During the `0.x` series, saves from older releases are refused with a clear message when the schema changes rather than silently rewritten. The built-in world has 30 countries, five in each confederation, each with three or more divisions. England, Spain, Argentina and Brazil currently use real club names in their top two divisions for testing; every other club is invented and named after a real place. The `1.0.0` release will ship with its own original world, and the mod editor lets anyone build their own leagues.

The [roadmap](ROADMAP.md) tracks each milestone towards `1.0.0`, and [docs/ARCHITECTURE_VISION.md](docs/ARCHITECTURE_VISION.md) covers each subsystem in detail.

## Releases and versioning

FootballEngine uses [Semantic Versioning](https://semver.org/) with a single repository `VERSION` file:

* `0.1.0` is the first playable public milestone.
* `0.x.0` releases add features, match engine calibration improvements, visual upgrades and career depth on the road to `1.0.0`.
* `0.x.y` patch releases fix crashes, bugs or regressions without changing save schemas when avoidable.
* `1.0.0` marks the stable release with save compatibility guarantees and a complete original world.

Pre-built self-contained single-file packages for **Windows (x64)** and **Linux (x64)** are published on the [GitHub Releases](https://github.com/DeltaBitsSystem/FootballEngine/releases) page (two archives, with SHA-256 checksums embedded in the release notes). Packaged installs can check, verify, download and apply future updates directly from **Settings -> Updates**. See [CHANGELOG.md](CHANGELOG.md) for what changed in each version and [docs/RELEASING.md](docs/RELEASING.md) for how releases are cut.

## Running it

### Download a release

Download `FootballEngine-v0.1.0-win-x64.zip` (Windows) or `FootballEngine-v0.1.0-linux-x64.tar.gz` (Linux) from [Releases](https://github.com/DeltaBitsSystem/FootballEngine/releases), extract it and run `FootballEngine.Client`. No .NET installation is required for packaged builds.

### Build from source

**Requirements**

* The [.NET 11 SDK](https://dotnet.microsoft.com/download) (`global.json` pins the exact version).
* Linux (x64 or ARM64) or Windows (x64 or ARM64) with a Vulkan-capable GPU (or Mesa software Vulkan for headless tests).

```bash
git clone --recurse-submodules https://github.com/DeltaBitsSystem/FootballEngine.git
cd FootballEngine
dotnet run --project FootballEngine.Client/FootballEngine.Client.fsproj -c Release
```

You can also run `./build.sh` (Linux) or `.\build.ps1` (Windows) to build the solution.

**Tests**

```bash
dotnet fsi scripts/test.fsx          # full gate
dotnet fsi scripts/test.fsx --fast   # edit loop, skips full-match and season suites
```

Tests are Expecto executables, so `dotnet test` is not the command. [docs/TESTING.md](docs/TESTING.md) covers the runner.

The game is written in F# on .NET 11 and split into modular libraries (`Core`, `App`, `Match3D`, `Client` and `Lab`), using [Fenix](https://github.com/DeltaBitsSystem/Fenix), our own F# WebGPU UI and 3D engine (pinned as a git submodule at `external/Fenix`), and SQLite for saves. It runs offline, with no accounts or servers.

## Measuring it

Because the engine changes between releases, this README does not keep a fixed benchmark table. Run the commands below to measure the current code on your machine.

```bash
dotnet fsi scripts/dev.fsx check                                        # build all projects and run the fast test tier
dotnet fsi scripts/dev.fsx profile                                      # time and allocation per system for one match
dotnet fsi scripts/dev.fsx perf                                         # check the match profile against perf/budget.txt
dotnet fsi scripts/dev.fsx hash                                         # event hash over the tuning seeds for determinism
dotnet run --project FootballEngine.Lab/FootballEngine.Lab.fsproj -c Release -- validate 24 --heldout   # match statistics against league targets
dotnet run --project FootballEngine.Lab/FootballEngine.Lab.fsproj -c Release -- setpieces 12            # set-piece timing and outcome bands
dotnet run --project FootballEngine.Lab/FootballEngine.Lab.fsproj -c Release -- world-bench 1 30        # one season across the 30 built-in countries
dotnet run --project FootballEngine.Lab/FootballEngine.Lab.fsproj -c Release -- people 10 3             # what a manager is asked over ten seasons
dotnet run --project FootballEngine.Lab/FootballEngine.Lab.fsproj -c Release -- market 10 3             # transfer activity, dead deals and club cash over ten seasons
```

Match calibration is tracked in [docs/CALIBRATION.md](docs/CALIBRATION.md) and the match performance budget lives in [perf/budget.txt](perf/budget.txt).

## Contributing

Bug reports, ideas and pull requests are welcome. If a match does something strange, open an issue with the release version and the match seed: every match can be replayed, so we can see what you saw.

[CONTRIBUTING.md](CONTRIBUTING.md) explains how the code is organised and where each kind of change belongs, and [SECURITY.md](SECURITY.md) covers private security reporting. Open an issue before starting anything large, since the design still moves fast towards `1.0.0`.

## License

The code is released under the [GNU GPL 3.0](LICENSE). Third-party runtime library notices are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Most 3D assets are generated by our own Blender scripts. The walls, roofs and ground of the stadium and its town use CC0 photographs by Poly Haven. The player body is adapted from MakeHuman's CC0 assets, and player motion mixes clips keyed for this project with the CMU Graphics Lab Motion Capture Database (mocap.cs.cmu.edu, created with funding from NSF EIA-0196217). Sources, licences and hashes for every asset are in [LICENSES.md](FootballEngine.Client/Assets/MatchViewer/LICENSES.md).
