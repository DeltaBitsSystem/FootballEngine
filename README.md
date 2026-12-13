# FootballEngine

FootballEngine is a free, open source football management game. You run a club: pick the tactics, plan the training, buy and sell players and keep the board satisfied. Each match is simulated player by player, and you can watch it in 3D, adjust from the touchline and replay it afterwards to see where it was won or lost.

https://github.com/user-attachments/assets/ba45b7fa-f3ca-4d18-8782-dec6e37045c2

> **In development.** You can start a career and play a full season, though parts of the game are still missing or unfinished. The first public demo is planned for January 2027. See [Where it stands](#where-it-stands).

[The match](#the-match) · [How a goal is built](#how-a-goal-is-built) · [A week at the club](#a-week-at-the-club) · [Where it stands](#where-it-stands) · [Running it](#running-it) · [Measuring it](#measuring-it) · [Contributing](#contributing) · [License](#license)

## The match

Twenty two players perceive the pitch, choose what to do and move, 40 times a second, while the ball moves with spin, bounce and drag. Your tactics set the frame those choices are made in, so a change from the touchline or at half time shows up in where players stand and what they try.

Fatigue does more than slow a player down: a tired player sees less, decides worse and stops pressing. The full back you left on for 90 minutes is still there in the replay, a step behind.

Live matches default to key moments, fast forwarding through quiet stretches and slowing down for shots, saves, goals, cards and set pieces. You can switch between key moments, goals only and the full match at any time while playing.

A match is deterministic. The same inputs, seed and decisions on the same processor architecture produce the same match, which is how replays work: the game stores the inputs rather than a video and plays the match again up to the moment you ask for. It also means a strange match can be reported with its seed and reproduced.

The clips below are replays of seeded matches, rendered by the game in 4K and published in 1080p at 60 frames per second. The viewer only draws what the engine decided.

### An equaliser from the touchline

https://github.com/user-attachments/assets/ff243922-966c-4010-8c8a-e448f2554cfe

### A penalty, saved

https://github.com/user-attachments/assets/970319c8-81e4-4e0a-82c7-43baac3cf4bc

### How a goal is built

Each player reads the pitch and picks a pass, a run, a press or a cover position. The team adds a frame on top: when the ball is won it decides whether to counterpress or drop back, and in possession it starts a pattern, such as a third man run or drawing the press to one side and switching play, that players can join or ignore. Both layers emit events, and the viewer can draw them over the pitch while you watch: press **Read the play** in the match dock.

The clips below were picked by the game itself. `scripts/media.fsx` plays the same fixture with 48 seeds, reads every goal's events and ranks the moves by where the ball was won, how many players combined, which pattern connected and how far the shot came from. Each goal is recorded twice, once as it plays and once with the play reading on: numbered passes, the pattern and its stage, the defending line, and who presses and who covers.

**A switch of play and a shot from 32 metres.** The away side picks up a loose ball in midfield and starts to draw the press to one side and switch. The home side, by its manager's plan, drops back instead of pressing. Five away players combine in three passes, and the shot comes from 32 metres.

![Goal 5](docs/media/clips/goal-05.webp)

![Goal 5 with the play reading](docs/media/clips/goal-05-reading.webp)

**From a throw-in, two patterns in a row.** The home side restarts 61 metres from goal with a patient build-up. When that one breaks down, a second pattern starts, and the move ends with a finish from five metres after four passes between five players.

![Goal 2](docs/media/clips/goal-02.webp)

![Goal 2 with the play reading](docs/media/clips/goal-02-reading.webp)

**From the home side's own goal line.** A loose ball near its own goal becomes four passes between five players and a shot from 27 metres.

![Goal 1 with the play reading](docs/media/clips/goal-01-reading.webp)

The previews are eight seconds at a reduced size and frame rate. [docs/media/CATALOG.md](docs/media/CATALOG.md) lists all six recorded goals with their seeds and the command that records each one again. The same search shows a gap: across the 146 goals of those 48 matches, the median move lasts 32 seconds and the best ones use three or four passes in close to a minute. Players carry the ball far longer than real players do between passes, and the previews start late in the move for that reason.

### The ground

![The stadium from inside the bowl](docs/media/match/stadium.webp)

Each club's ground is generated from its size, reputation and colours. This one seats 93,456 under a roof.

![Players in the box, seen through the goal net](docs/media/match/detail.webp)

There are five cameras: broadcast, tactical, behind the goal, touchline and close up. After the match, a timeline marks goals, saves, set pieces, cards and substitutions so you can jump to any of them.

## A week at the club

These screens come from a career a few weeks into the season.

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

Choose the week's emphasis and a plan for each player: young players develop, tired ones rest and the first eleven sharpens. Before you commit, the page shows how fresh your eleven will be on match day and how much injury risk you are taking.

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

Start a world from scratch, or edit a copy of a built in country and leave the original alone. The built in world uses the same format, so the editor edits what the game plays.

![Club editor](docs/media/ui/mod-club.webp)

Set clubs, kits, reputation and squads. You can paste a squad from a spreadsheet; players you leave out are generated when a career starts.

![League editor](docs/media/ui/mod-leagues.webp)

Leagues stack into a pyramid, each with its own points rules.

![Publish](docs/media/ui/mod-publish.webp)

Publishing runs the same checks the game runs when it loads a mod.

## Where it stands

You can start a career, play a season, watch your matches in 3D and replay them. Here is what works today and what is still missing.

| Area | Works | Missing |
|---|---|---|
| Match | 40 Hz simulation with ball physics, contacts, refereeing, highlight modes and deterministic replays | Deeper perception, set piece routines, tighter calibration on corners and chance volume |
| Your control | Pre-match plan, live formation changes, tactical dials, marking, quick playbooks and substitutions | Set piece routines, opposition instructions |
| Rival managers | Personalities, memory of your recent matches, pre-match plans and live shifts and substitutions | Broader in-match tactical repertoire |
| World | Calendar, cups, training, youth, economy, board, news and jobs | Active transfer market between other clubs, loans, contract clauses |
| People | Morale, stories and memory of results | Press conferences, conversations, promises |
| Viewer | Five cameras, a play reading overlay, generated stadiums with instanced crowds, LED boards and animated players | Match audio, slow motion, weather, night games, club badges, Windows and macOS support |
| Mods | Create, edit, check and publish worlds locally | Online sharing, deeper competition editing |

The players, animations and stadium are built in Blender and still look unfinished up close. The built in world has 30 countries, five in each confederation, each with three or more divisions. England, Spain, Argentina and Brazil use real club names in their top two divisions for testing; every other club is invented and named after a real place. The released game will have a world of its own, and the mod editor is there for anyone who wants their own leagues.

The [roadmap](ROADMAP.md) lists what comes next. The [architecture vision](docs/ARCHITECTURE_VISION.md) goes through each area in detail, gaps included.

## Running it

There are no builds to download yet, so you run it from source.

**Requirements**

* The [.NET 11 SDK](https://dotnet.microsoft.com/download) (`global.json` pins the exact version).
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

Tests are Expecto executables, so `dotnet test` is not the command. Pass `--fast` to skip the suites that play full matches or seasons during an edit loop. [docs/TESTING.md](docs/TESTING.md) covers the runner.

The game is written in F# on .NET 11, with Avalonia for the interface, WebGPU for the match viewer and SQLite for saves. It runs offline, with no accounts or servers.

## Measuring it

Because the engine changes often during development, this README does not keep a fixed benchmark table. Run the commands below to measure the current code on your machine.

```bash
dotnet fsi scripts/dev.fsx profile                                      # time and allocation per system for one match
dotnet fsi scripts/dev.fsx perf                                         # check the match profile against perf/budget.txt
dotnet fsi scripts/dev.fsx hash                                         # event hash over the tuning seeds for determinism
dotnet run --project Training/Training.fsproj -c Release -- validate 24 --heldout   # match statistics against league targets
dotnet run --project Training/Training.fsproj -c Release -- world-bench 1 30        # one season across the 30 built in countries
```

Match calibration is tracked in [docs/CALIBRATION.md](docs/CALIBRATION.md) and the match performance budget lives in [perf/budget.txt](perf/budget.txt).

## Contributing

Bug reports, ideas and pull requests are welcome. If a match does something strange, open an issue with the match seed: every match can be replayed, so we can see what you saw.

[CONTRIBUTING.md](CONTRIBUTING.md) explains how the code is organised and where each kind of change belongs. Open an issue before starting anything large, since the design still moves fast.

## License

The code is released under the [GNU GPL 3.0](LICENSE). Most 3D assets are generated by our own Blender scripts. The player body is adapted from MakeHuman's CC0 assets, and player motion comes from the CMU Graphics Lab Motion Capture Database (mocap.cs.cmu.edu, created with funding from NSF EIA-0196217). Sources, licences and hashes for every asset are in [LICENSES.md](FootballEngine.Client/Assets/MatchViewer/LICENSES.md).
