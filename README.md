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

There are 1,751 automated tests (Core and Client, November 2026). They are Expecto executables, so `dotnet test` is not the command; [docs/TESTING.md](docs/TESTING.md) has the details.

**Performance**

One full match on a Ryzen 5 5600X, measured November 2026:

| | |
|---|---|
| Simulating a match | 2.9 s on one core, 2.2 s with a second thread |
| Simulation steps | about 266,000 |
| Memory allocated | 106 MB |
| Jumping to any moment of a replay | 6 s at most |
| Calibration run of 48 matches | 35 s |

The game is written in F# on .NET 10, with Avalonia for the interface, WebGPU for the match viewer and SQLite for saves. It runs offline, with no accounts or servers.

## Contributing

Bug reports, ideas and pull requests are welcome. If a match does something strange, open an issue with the match seed: every match can be replayed exactly, so we can see what you saw.

[CONTRIBUTING.md](CONTRIBUTING.md) explains how the code is organised and where each kind of change belongs. Open an issue before starting anything large, since the design still moves fast.

## License

The code is released under the [GNU GPL 3.0](LICENSE). Most 3D assets are generated by our own Blender scripts. The player body is adapted from MakeHuman's CC0 assets, and player motion comes from the CMU Graphics Lab Motion Capture Database (mocap.cs.cmu.edu, created with funding from NSF EIA-0196217). Sources, licences and hashes for every asset are in [LICENSES.md](FootballEngine.Client/Assets/MatchViewer/LICENSES.md).
