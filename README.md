# FootballEngine

FootballEngine is a free, open source football management game. You run a club: pick the tactics, plan the training, buy and sell players, keep the board happy. Each match is simulated player by player, and you can watch it in 3D, step in from the touchline and replay it afterwards to see where it was won or lost.

https://github.com/user-attachments/assets/ba45b7fa-f3ca-4d18-8782-dec6e37045c2

> **In development.** You can start a career and play a full season, but plenty is missing and some of it is rough. The first public demo is planned for January 2027. See [Where it stands](#where-it-stands).

[The match](#the-match) · [A week at the club](#a-week-at-the-club) · [Where it stands](#where-it-stands) · [Running it](#running-it) · [Contributing](#contributing) · [License](#license)

## The match

There is no hidden dice roll for the score. Twenty two players perceive the pitch, choose what to do and move, 40 times a second, and the ball is a physical object with spin, bounce and drag. Your tactics set the frame those choices are made in, so a change at half time shows up in where the players stand and what they try.

Fatigue does more than slow a player down: a tired player sees less, decides worse and stops pressing. The full back you left on for 90 minutes is still there in the replay, a step behind.

A match is deterministic. The same inputs, seed and decisions on the same processor architecture produce the same match, which is how replays work: we keep the inputs, not a video, and play the match again up to the moment you ask for. It also means a strange match can be reported with its seed and reproduced exactly.

The clips below are replays of seeded matches, rendered by the game in 4K and published in 1080p at 60 frames per second. The viewer only draws what the engine decided.

### An equaliser from the touchline

https://github.com/user-attachments/assets/ff243922-966c-4010-8c8a-e448f2554cfe

### A penalty, saved

https://github.com/user-attachments/assets/970319c8-81e4-4e0a-82c7-43baac3cf4bc

### The ground

![The stadium from inside the bowl](docs/media/match/stadium.webp)

Each club's ground is generated from its size, reputation and colours. This one seats 93,456 under a roof.

![Players in the box, seen through the goal net](docs/media/match/detail.webp)

There are five cameras: broadcast, tactical, behind the goal, touchline and close up. After the match, a timeline marks goals, saves, set pieces, cards and substitutions, and you can jump to any of them.

## A week at the club

These screens come from a real career a few weeks into the season.

[Your desk](#your-desk) · [Tactics](#tactics) · [Squad](#squad) · [Training](#training) · [Scouting](#scouting) · [Transfers](#transfers) · [Finances](#finances) · [Board, news and inbox](#board-news-and-inbox) · [Calendar](#calendar) · [Mod editor](#mod-editor)

### Your desk

![Today](docs/media/ui/today.webp)

The week starts with the next opponent. Their manager has a personality, a record against you and notes on your last ten matches; keep winning the same way and they will prepare for it. The page also tells you whether your lineup is ready and which messages need an answer. Time moves a day at a time and stops for a decision, an unavailable player or your match. It never plays your match for you.

### Tactics

![Tactics](docs/media/ui/tactics.webp)

Pick a shape, place your eleven and name the bench. Each player shows how well they fit the role and how fresh they are. A familiarity bar shows how well the team knows the shape, so rebuilding everything the day before a match costs you.

### Squad

![Squad](docs/media/ui/squad.webp)

Group the squad by line, level, age or value, with condition and morale on every row.

### Training

![Training](docs/media/ui/training.webp)

Choose the week's emphasis and a plan for each player: young players develop, tired ones rest, the first eleven sharpens. Before you commit, the page shows how fresh your eleven will be on match day and how much injury risk you are taking.

### Scouting

![Scouting](docs/media/ui/scouting.webp)

You never see a player's true ability. Send a scout, pay for the trip and wait for the report: it gives a range and a confidence, and a better scout narrows both.

### Transfers

![Transfers](docs/media/ui/transfers.webp)

Search players, follow targets, make offers and track deals both ways. Other clubs do not buy yet, and some of your offers will go unanswered.

### Finances

![Finances](docs/media/ui/finances.webp)

Clubs earn from television, sponsors, gate receipts and end of season prize money. The board sets your wage and transfer budgets from what the club expects to earn. Every payment goes through the ledger, and money is reserved before a deal closes so it cannot be spent twice. Run up too much debt and the club falls into a crisis, and the press hears about it.

### Board, news and inbox

![Board](docs/media/ui/board.webp)

The board compares your results with the season objective. Supporter mood moves with every match.

![News](docs/media/ui/news.webp)

News covers your club, your league and the rest of the world, written from what actually happened.

![Inbox](docs/media/ui/inbox.webp)

Messages that need you are marked for review.

### Calendar

![Calendar](docs/media/ui/calendar.webp)

Fixtures and results from the first round to the last. Cup draws are made round by round among the clubs still in.

### Mod editor

![Mod library](docs/media/ui/mod-library.webp)

Start a world from scratch, or edit a copy of a built in country and leave the original alone. The built in world uses the same format, so the editor edits exactly what the game plays.

![Club editor](docs/media/ui/mod-club.webp)

Set clubs, kits, reputation and squads. You can paste a squad from a spreadsheet; players you leave out are generated when a career starts.

![League editor](docs/media/ui/mod-leagues.webp)

Leagues stack into a pyramid, each with its own points rules.

![Publish](docs/media/ui/mod-publish.webp)

Publishing runs the same checks the game runs when it loads a mod.

## Where it stands

You can start a career, play a season, watch your matches in 3D and replay them. Here is what is in and what is not.

| Area | Works | Missing |
|---|---|---|
| Match | Full simulation with ball physics, contacts, refereeing and replays | Deeper perception; fatigue that decides matches more often |
| Your control | The plan before kickoff, mentality and substitutions | Live formation changes, touchline instructions, set piece routines, opposition instructions |
| Rival managers | Personalities, a memory of you and a plan before each meeting | Reacting to your changes during the match |
| World | Calendar, cups, training, youth, economy, board, news and jobs | A transfer market where other clubs act, loans, contract clauses |
| People | Morale, stories and a memory of results | Press conferences, conversations, promises |
| Viewer | Five cameras, generated stadiums, animated players | Crowd, slow motion, weather, night games, club badges, Windows support |
| Mods | Create, edit, check and publish worlds locally | Sharing online, deeper competition editing |

The players, animations and stadium are built in Blender and still look unfinished up close. The built in world has 30 countries, five in each confederation, each with three or more divisions. England, Spain, Argentina and Brazil use real club names in their top two divisions for testing; every other club is invented and named after a real place. The released game will have a world of its own, and the mod editor is there for anyone who wants their own leagues.

The [roadmap](ROADMAP.md) lists what comes next. The [architecture vision](docs/ARCHITECTURE_VISION.md) goes through each area in detail, gaps included.

## Running it

There are no builds to download yet, so you run it from source.

**Requirements**

* The [.NET 10 SDK](https://dotnet.microsoft.com/download) (`global.json` pins the exact version).
* For the 3D match viewer: Linux with X11 or XWayland. Windows and macOS are not supported by the viewer yet.

**Build and play**

```bash
git clone https://github.com/DeltaBitsSystem/FootballEngine.git
cd FootballEngine
dotnet run --project FootballEngine.Client/FootballEngine.Client.fsproj -c Release
```

**Tests**

```bash
dotnet fsi scripts/test.fsx
```

There are 1,816 automated tests. They are Expecto executables, so `dotnet test` is not the command; [docs/TESTING.md](docs/TESTING.md) has the details. The numbers are under [Performance](#performance).

The game is written in F# on .NET 10, with Avalonia for the interface, WebGPU for the match viewer and SQLite for saves. It runs offline, with no accounts or servers.

## Performance

Every number below was measured on one desktop, December 2026, unless a row says otherwise. Run the command beside a section to measure it on your machine.

| Reference machine | |
|---|---|
| CPU | AMD Ryzen 5 5600X, 6 cores, 12 threads |
| Memory | 16 GB |
| Runtime | .NET 10, Release build |

### The match engine

`dotnet fsi scripts/dev.fsx profile` plays one full match without a viewer, after two warm-up matches.

| One match | |
|---|---|
| Time to simulate | **3.8 s** on one core |
| Simulation steps | 258,922, one every 1/40 of a second of play |
| Time per step | 14.6 µs |
| Systems that run each step | 26 |
| Memory allocated | 215 MB |
| Garbage collector pauses | 34 ms |
| Jumping to any moment of a replay | 6 s at most (measured November 2026) |

Where the 3.8 s go:

| System | What it does | Share of the match |
|---|---|---|
| ContactDynamics | Bodies colliding, shielding and tackling | ████████████▌ 25 % |
| AerialPlay | Long balls, headers and players reading the flight | ██████████ 21 % |
| TeamPosition | The team's shape around the ball | ████▌ 9 % |
| PlayerSteering | Turning intentions into running | ████▌ 9 % |
| PlayerDecision | What each player chooses to do | ███▌ 7 % |
| The other 21 systems | Ball, referee, restarts, keepers, manager | ██████████ 20 % |
| Stepper and events | Running the systems in order | ████▌ 9 % |

**Determinism.** The same seed gives the same match, event for event. `dotnet fsi scripts/dev.fsx hash` replays the tuning seeds and prints one hash. A pure refactor leaves it unchanged; a behaviour change moves it.

**Not yet where it should be.** `dotnet fsi scripts/dev.fsx perf` holds the profile to [perf/budget.txt](perf/budget.txt), and the match is over that budget: 3.8 s against 3.1 s, and 215 MB against about 100 MB. Most of the extra memory is in RestartController (77 MB) and AerialPlay (51 MB). AerialPlay also takes longer than it should: a long pass no rival can contest is left to the receiver, and the flight is read again every step until a rival can reach it.

### Is the football right?

`dotnet run --project Training/Training.fsproj -c Release -- validate 24 --heldout` plays 24 matches on seeds the calibration never used, in 21 s, and compares them with top league averages.

| Per match | Simulated | Real target | Accepted range | |
|---|---|---|---|---|
| Goals | 4.2 | 2.7 | 1.7 to 4.5 | ✅ |
| Shots | 35.9 | 28.0 | 20 to 36 | ✅ |
| Pass accuracy | 89 % | 81 % | 72 to 90 % | ✅ |
| Fouls | 20.7 | 23.0 | 14 to 32 | ✅ |
| Yellow cards | 3.9 | 5.0 | 2 to 8 | ✅ |
| Corners | 6.0 | 10.5 | 7 to 14 | ❌ |
| Offsides | 4.3 | 3.5 | 1 to 6 | ✅ |
| Possession | 48 % | 50 % | 30 to 70 % | ✅ |

Seven of eight statistics are in range, but goals, shots and pass accuracy sit at the top edge of theirs. Chances are too easy to create: passes are cut out too rarely, so a side keeps the ball and reaches the box too often. The shots players choose to take convert at close to real rates by distance: 34 % inside 6 m, 19 % from 6 to 11 m, 7 % from 11 to 16.5 m and 6 % from outside the box (24 held-out matches, `Training beliefs 24 --seed-base 4660`). [docs/CALIBRATION.md](docs/CALIBRATION.md) explains how the engine is calibrated and what is still open.

### The world engine

`dotnet Training/bin/Release/net10.0/Training.dll world-bench 1 <countries>` generates a world and runs the same daily loop the game runs: every league, cup, transfer window, training week, budget, board and news story, with every match simulated by the quick match model. Seed 7.

The built in world, 30 countries:

| | |
|---|---|
| Clubs | 1,424 |
| Players | 50,475 |
| Generating the world | 2.1 s |
| One full season | **92.5 s**, about a quarter of a second per day |
| The first 100 days | 16.5 s |

How the first 100 days grow with the world:

| Countries | Clubs | Players | 100 days | |
|---|---|---|---|---|
| 5 | 309 | 10,992 | 11.3 s | ███████████ |
| 10 | 568 | 20,158 | 12.0 s | ████████████ |
| 20 | 1,044 | 37,071 | 14.3 s | ██████████████ |
| 30 | 1,424 | 50,475 | 16.5 s | ████████████████▌ |

Six times the world costs one and a half times the time: most of a day is fixed work, and each new country adds about 0.2 s per 100 days. That is measured up to 30 countries; larger worlds have not been tried.

The world loop was rewritten for speed in December 2026. For 100 days of the 30 country world:

| | Time | Memory allocated | |
|---|---|---|---|
| Before | 558 s | 2,366 GB | ██████████████████████████████████████████████████ |
| After | 16.5 s | 16 GB | █▌ |

That is 34 times faster, with 148 times less memory allocated.

The largest single gain came from identifiers: `PlayerId`, `ClubId` and the rest became plain integers with a unit of measure, still distinct types to the compiler, which roughly halved the memory the world allocates. Each optimisation was checked by comparing a digest of the final world (results, money, careers and news) with the code before it; they matched.

**Not yet where it should be.** A full season allocates 133 GB in total, because the world state is made of immutable maps that are copied as they change. About a tenth of the run is garbage collection, and several daily phases still run on one thread.

### Tests

`dotnet fsi scripts/test.fsx` runs every suite.

| Suite | Tests | Time |
|---|---|---|
| Core: domain, world and match engine | 1,336 | 3 min 2 s |
| Client: saves, interface, live match and viewer contracts | 480 | 49 s |
| **Total** | **1,816** | about 4 min |

`--fast` leaves out the suites that play full matches or seasons, for the edit loop.

### Size of the code

| Project | F# files | Lines |
|---|---|---|
| Core: domain, world and match engine | 211 | 71,164 |
| Client: interface, saves and 3D viewer | 147 | 51,633 |
| Tests | 172 | 62,489 |

## Contributing

Bug reports, ideas and pull requests are welcome. If a match does something strange, open an issue with the match seed: every match can be replayed exactly, so we can see what you saw.

[CONTRIBUTING.md](CONTRIBUTING.md) explains how the code is organised and where each kind of change belongs. Open an issue before starting anything large, since the design still moves fast.

## License

The code is released under the [GNU GPL 3.0](LICENSE). Most 3D assets are generated by our own Blender scripts. The player body is adapted from MakeHuman's CC0 assets, and player motion comes from the CMU Graphics Lab Motion Capture Database (mocap.cs.cmu.edu, created with funding from NSF EIA-0196217). Sources, licences and hashes for every asset are in [LICENSES.md](FootballEngine.Client/Assets/MatchViewer/LICENSES.md).
