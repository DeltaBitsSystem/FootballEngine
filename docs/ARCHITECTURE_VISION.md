# FootballEngine: Architecture Vision

FootballEngine is a football management game in which teams think, managers shape them and every result has a cause you can see. This document explains what we are building, why it is built this way and how far along it is.

**How to read it**

- **This document decides direction.** When the code points somewhere else, the code has to move.
- **The code decides what is true today.** Every "Today" section describes the code at commit `3a0cc03` (2026-11-21). When one of them stops being true, correct it.
- **This is not a roadmap.** It has no tasks or dates. Those live in [the roadmap](../ROADMAP.md).

Each area separates three things:

| Label | Meaning |
|---|---|
| **Works** | Implemented and connected to the game. It can still get deeper. |
| **Partial** | Some of it exists, with a known gap that matters to the goal. |
| **Goal** | Where we are going. Do not assume any of it exists. |

## Contents

1. [The goal](#1-the-goal)
2. [The shape of the game](#2-the-shape-of-the-game)
3. [The four horizons](#3-the-four-horizons)
4. [The world around the match](#4-the-world-around-the-match)
5. [The match engine](#5-the-match-engine)
6. [The match viewer](#6-the-match-viewer)
7. [The GPU](#7-the-gpu)
8. [Principles](#8-principles)
9. [Making decisions](#9-making-decisions)
10. [Where things live](#10-where-things-live)

---

## 1. The goal

A management game where the result of a match comes out of the football that was played, and where you can see how.

More menus, more attributes or closer imitation of real statistics do not get us there. What does is collective behaviour that emerges from the parts: players who read the game, teams that act as a unit, and managers who shape that unit with every decision. Drama, momentum and results come out of that system; nothing feeds them in from outside.

### One goal, explained

You lose 2 to 1. The winning goal came down your right side.

1. Their winger got past your full back.
2. Your full back was late because they were exhausted. They saw the run late, chose badly and could not recover.
3. They were exhausted because you left them on the pitch.
4. You left them on because the match looked under control: you had the ball, the territory and the better chances.
5. The rival manager saw that flank weakening before you did, and attacked it.

No system wrote that story. Each link came from a system doing its own job. You can also find it afterwards: the signs were visible while it happened, you had the chance to act, and afterwards you can follow the goal back to your decision.

We judge the project against this example. The engine has to be able to produce the chain, the manager has to be able to change it, and the viewer has to be able to show it. Today the chain does not hold; the sections below say where it breaks.

### Realism and fun

The goal has two sides, in permanent tension.

- **Realism.** Results have causes. Tactics, fatigue, skill and decisions matter. Football's own cruelty remains: a shot hits the post, a referee gets one wrong.
- **Fun.** You want to play the next match. There is drama, there are surprises that make sense, and you spend your time on moments where you matter.

No formula balances them. Realism that nobody can read or enjoy is not enough, and excitement that was scripted is not worth having. Judgment decides, and this document is where that judgment is written down.

---

## 2. The shape of the game

You are the builder of a project, with something of a strategist and something of an author. You give a club an identity, read matches to change them, and collect the memories that follow.

```text
      ┌─────────────────────────────────────────────────────┐
      │                                                     │
      ▼                                                     │
  Prepare ──────► Play key moments ──────► See the causes   │
  squad, plan,    read the match,          what happened    │
  training        intervene                and why          │
                                              │             │
                                              ▼             │
                                     World and rivals adapt ┘
```

The match is the center of that loop, and it does not stand alone.

| Part | Its job | What it gives the others |
|---|---|---|
| **World** | Careers, clubs, people, competitions and time. | Who plays, in what condition, with what history and under which manager. |
| **Match engine** | Turn that situation, plus the manager's decisions, into football. | Results with causes, and a record of what happened. |
| **Match viewer** | Make the match readable and worth watching. | The understanding the manager needs to decide. |
| **Mods** | Let anyone build and share a world. | The clubs, players and competitions everything else runs on. |

A good decision in one part must be felt in the others. Training appears on the pitch. A match changes a career. A rival remembers how you beat them.

---

## 3. The four horizons

These are the territories that can always get deeper. They are listed in priority order, because each one gives meaning to the next.

### 3.1 From manager to team to player

A manager does not move players. A manager communicates an idea, and a team turns it into behavior.

A change of plan is therefore a signal that travels. It has three properties that can be deepened without end:

- **Speed:** how soon each player takes it on.
- **Fidelity:** how well each player understands and executes it, given their attributes, familiarity and state.
- **Anticipation:** how well the manager learns to give an instruction before it is needed, knowing it takes time to arrive.

Your team belongs to you. It carries out your decisions and leaves the rest alone. Players still think for themselves within your plan, but nobody changes the plan for you. If you want help, an assistant can be switched on, and it is off by default.

**Today**

- **Works:** the pre-match plan reaches positioning and behavior. A mentality change or a substitution during a match takes effect. So do an order to mark one opponent tightly and a routine for corners and crossed free kicks, before the match or during it.
- **Partial:** familiarity. It affects how crisply a team takes its shape, but it does not grow when you play a match interactively.
- **Partial:** control during a match.
  - A formation change is accepted and has no effect on play.
  - Each tactical change starts from the pre-match plan, so it discards the previous one.
  - Touchline instructions appear in the interface and are rejected.
  - Only one substitution is taken from each request.
- **Partial:** ownership of your team.
  - The engine can replace your team's directive at its next minute review, even right after your order.
  - It can request substitutions for you and push the team forward or back late in a match.
  - The pre-match scouting counter-plan also adjusts your tactics.
- **Goal:** fine control over every team and player instruction, with one clear way to do each thing. Orders that stay until you change them. Delay and fidelity for each player. An optional assistant, off by default.

**The test:** can you point at something the team did and say, "that is the decision I made"?

### 3.2 Individual and collective intelligence

Individual and collective intelligence are one system at two scales. A player with great vision sees a pass that others do not. That pass only exists because the team moved someone into the space. Each needs the other.

```text
        the team sets a frame: shape, roles, intent
     ┌──────────────────────────────────────────────┐
     │                                              ▼
   Team                                          Players
     ▲                                              │
     └──────────────────────────────────────────────┘
        players' decisions change what the team reads
```

The depth is in that cycle: how the same instruction is read differently by each player, how many small decisions change what the team should do next, and how chemistry lets a player trust a run they have not seen.

Perception and fatigue come first within this horizon. A player who sees everything cannot have vision, and tiredness that does not change what you see and choose cannot explain a late mistake.

**Today**

- **Works:** each player perceives, forms an intent, moves, decides and acts. The player on the ball searches short chains of actions before choosing. Teams coordinate shape, pressing, transitions, defensive duties and attacking patterns. Attacking coordination keeps a bounded memory per club.
- **Partial:** perception.
  - Each player remembers where he last saw everyone else. Vision and Anticipation decide how far off he places a man and how often he looks round; what happens behind him stays unseen until he does. The player on the ball chooses in the pitch he believes in, and a pass played through a man he had misplaced is recorded as a misreading.
  - Off the ball, marking, pressing and covering still read exact positions.
- **Partial:** fatigue.
  - It affects movement, execution, decision quality and pressing. A tired player also looks round less often, misplaces others by more and takes fewer risks on the ball.
  - A defender who is late because he is tired is late in his legs only: his reading of a run off the ball does not get worse yet.
- **Partial:** collective learning. It runs, and its current evidence does not show that it produces better football ([evidence](evidence/COLLECTIVE_INTELLIGENCE.md)).
- **Goal:** limited, believable perception for all twenty two players, not only for the one on the ball. Chemistry that matters inside the match. Collective behavior that is measurably better, and visibly different from club to club.

**The test:** could you recognize a club by the way it plays, with the badges hidden?

### 3.3 The manager as a real agent

A manager watches from outside and changes the match. Every rival manager is an agent with their own model of the game, their own reading of it, their own virtues and their own mistakes. One is brave and cannot tell when the team is spent. Another is careful and reacts too late. A third understands the numbers and misses the moment.

Rival managers study you and answer according to their personality, in believable time and without cheating. They know only what a manager could know. No tactic wins forever, because someone eventually finds the answer.

**Today**

- **Works:** rival managers have traits and a memory of you. Before meeting you they study your recent matches and prepare a plan. During the match they read score, time, chances and red cards with errors that depend on their ability, then change approach and make substitutions. They also look at the other side: they go at a defender the match has reported exhausted or beaten, play behind a line that moved up and stretch a block that dropped. Each answer is an event.
- **Partial:** adaptation. They prepare this way only against you. During a match they answer what a change does on the pitch, never the instruction itself, and only from a short list of answers.
- **Goal:** managers who see patterns on the pitch, respond to your changes, copy what works, adapt against each other and can be wrong in ways that match who they are.

**The test:** can a manager lose a match through their own decisions, whatever the players did? If not, the agent is not intelligent enough yet.

### 3.4 Momentum and the states of a match

A match is not a list of independent events. It has states. A team that has just conceded is not the team that has just scored, and twenty minutes pinned in your own half change both teams before any goal arrives.

Momentum must not be a number called momentum that pushes the result. It is a state that **emerges** from what really happened (possession, chances, territory, pressure, unequal fatigue) and that changes how players and managers read the match.

**Today**

- **Partial:** momentum is a number that moves on a goal and fades. It feeds the estimate of who will win. Rival managers keep a separate reading based on recent chances.
- **Goal:** one emergent account of the match, visible on the pitch and to the manager, read by each agent with its own accuracy. It can create drama. It can never award a goal.

**The test:** could someone watching without a scoreboard tell you who is on top, and since when?

---

## 4. The world around the match

The world is what turns a match into a career. It keeps moving when you do nothing: managers are hired and sacked, clubs buy and sell, players grow and age, and rivalries form because of what happened.

### Every match has causes, at different levels of detail

Matches are simulated at two levels, on purpose.

- **Your matches** run in the full engine. They can afford to be slower, because you live them.
- **Matches in the background** are always fast. A world with many leagues must never make you wait.

Fast does not mean arbitrary. A background match has to respect the same causes in summarized form: quality, tactics, the matchup of styles, fatigue and the manager. The two levels must tell compatible stories about the same clubs.

### People, places and a career

The career has no final victory. Clubs create objectives from what their board and fans expect. People remember what you did to them. The world rewards curiosity like an open world role-playing game, through people with history, places with character, situations that ask for a decision, your own growth as a manager, and secrets worth finding.

In the current stage, conversations and promises stay behind preparation, training and the market in the weekly routine. They remain part of the fantasy.

### Mods come first

The mod editor comes first. The game ships its own world, and players must be able to build and share theirs. Systems are driven by content, so a league somebody made gets the same intelligence, stadiums and stories as the world we ship.

**Today**

- **Works:** a career calendar with competitions, training, finances, stadium works, youth intake, pressure from board and fans, a job market for managers, news and stories from what happened. The editor creates, validates and publishes mod packages locally.
- **Works:** the transfer market. AI clubs look for players their scouting network reaches, bid against each other within a short window, pay release clauses, agree sell-on shares, sign pre-contracts and loan out prospects who need minutes. Players choose a move on wages, minutes and the club's standing. Prices rise when clubs have money to spend, a rich buyer pays more and a seller over its wage budget takes less. What a club pays follows its income, its model decides how much cash it keeps and how much of a sale it reinvests, and the user's budget follows the same rule. A player without a club asks for a share of his value to sign, and the clubs he would play for go after him the same day. Clubs build academies, training centres and scouting networks, sign shirt deals that run for seasons, and pass through financial control (alert, wage cap, registration embargo) when their debt grows. No place is reserved for young players, but a patient club credits a young player's untapped potential when its coach picks the team each month, when it renews contracts and when it promotes from its academy, so its model decides how much youth it plays. `FootballEngine.Lab world-validate` runs several seasons headless and judges the result, and `market` prints where deals die in each division and season.
- **Works:** the academy. Every club starts with an intake of 16, 17 and 18 year olds and takes a new one each July. A player covers a share of the distance to his ceiling every year, faster when he plays, and his attributes move with his rating; from 32 the body goes first. A club's academy teaches one football, which changes what a boy is good at and not how good he is, and may recruit above all for one line; a change takes three intakes. Now and then a boy is the son of a man who played for the club, about one club in three each year, or the brother of one from the same academy; his debut is news. The user decides who gets a contract, who leaves and who goes on loan, and reads each ceiling as a range that is wide at 16 and closes with age. Over twenty seasons the median player and the hundred best stay within about 5% of where the world settled in its first five; `world-validate` reports the drift. From about the thirteenth season players under 21 take 15 to 17% of the minutes, one or two points above the band real leagues set.
- **Works:** coaching a national team. It is a job of its own: a federation calls, and taking it means leaving the club. The user names who travels and who stays at home, up to 23, until the squad gathers; the places he leaves open go to the players in the best shape, and three goalkeepers always travel. A message warns him four days before the list closes. A player remembers who called him first, and one with a history in the team remembers a tournament he was left out of. The federation judges by results alone. A national team without opponents in its confederation offers no post.
- **Works:** the user's talks. A refusal carries the reason the rules used: the club's, or the parts of the player's answer (wage, minutes, standing, trust in the manager) that weighed against the move. The other side hears a new offer until its third no. While a seller waits for bids the page names the rivals and what they put down. A club that pays the release clause of one of the user's players leaves him `ClauseAnswerDays` to raise the player's contract, up to `KeepRaiseMax`; the raise shown is the smallest that makes the player's own rule choose to stay. On a window's last day `TransferSupervisor.playRound` runs the talks `DeadlineRounds` more times, on the user's order or by themselves when he leaves the day.
- **Partial:** the market's screens. Bids between other clubs and pre-contracts still reach the user through news only.
- **Partial:** background matches use starter quality, the coach's reading and home advantage. They ignore tactics, fatigue and the matchup.
- **Works:** people who remember you. Every player keeps up to eight dated memories of the user's manager: a debut, a promise kept or broken, a sale against his will, a contract left to run out. They follow him from club to club, a bad one fades more slowly than a good one, and together they make his trust. Trust is read in three places only: whether he signs or renews with you and for how much, what a new promise is worth to him, and how hard your decisions land on his morale. The match engine never reads it.
- **Works:** decisions with consequences that return. Twenty-three kinds of situation come out of the state of the club, from a star a bigger club wants to a dressing room that has split. Each option shows its known cost, most leave something to settle on a later date, and the message that settles it refers to the answer you gave. `FootballEngine.Lab people` runs careers with an automatic manager and prints what he was asked, how often each kind came back and how much is remembered.
- **Works:** a manager's job that ends. A contract covers the seasons it names. In the spring of the last one a board that trusts the manager offers more time; one in doubt tells him, and offers later if he wins it back. With nothing signed he leaves in July as a free man.
- **Works:** a national coach's year. Between windows his staff report each month on who is growing and who is hurt, a club may ask him to spare a tired star, a player left out asks for his place, and the country asks for a youngster. What he promises is judged by the matches of the next window. `national 6` in the Lab plays such a career and prints its quiet stretches.
- **Works:** a manager with a character of his own. Five abilities grow from dated deeds, and each changes one thing: how wrong the report on the next rival is, how fast his young players improve, how much morale his decisions cost, how well he judges a player, and what he is asked in fees and wages. Eleven traits are read from the record of the career, never chosen, each with one help and one cost, and they are lost when the behaviour stops. His standing differs from country to country and decides which boards call. The career keeps three goals open, taken from where he stands. The "Your career" page shows all of it with its reasons. The match engine reads none of it. `FootballEngine.Lab careers` runs three managers of different manner in the same world and fails when they end up alike.
- **Partial:** people and memory beyond players. Coaches study the user's matches and rivalries keep their heat, but staff, presidents and journalists remember nothing, there is no captain, and there are no longer conversations.
- **Goal:** summarized causes in every background match. A living transfer market where managers compete. A world full of things to discover. An editor that covers everything the game models, and an easy way to share what it makes.

---

## 5. The match engine

### One match, however you play it

Simulated at full speed, watched live, archived or replayed, a match is played by the same systems in the same order. A system does not know whether anyone is watching. Watching can record more evidence, but it can never change what happens.

The same input, commands and seed produce the same match. This is what makes replays, tests and explanations trustworthy. Identical results across processor architectures are not promised today.

A replay is the engine playing the match again from its input and your decisions, so it is the match itself and not an approximation of it.

### Two kinds of time

| | Physical time | Football time |
|---|---|---|
| **What lives there** | Ball flight, spin, bounce, bodies, contacts. | Perception, decisions, team plans, refereeing, management. |
| **What moves it** | Every simulation step, 40 times a second. | Something relevant happened: a turnover, a pass, a foul, a goal. |
| **What it knows** | Physics. It has no opinion about football. | Football. It does not integrate motion. |

This separation keeps causes legible: a decision should be traceable to what provoked it. A periodic check is allowed as a fallback, for gradual change that no single event announces. It should never be the only reason an agent thinks.

### How one step works

```text
  1. Apply        what happened in the previous step becomes match state
  2. Govern       settle the flow of play: advantage, reviews, shootouts
  3. Hand over    finished decisions become available to the bodies
  4. Run          each system that has a reason runs, in one fixed order
                    thinking: teams, players, managers
                    acting:   bodies, ball, contacts, referee
  5. Advance      stoppages, period boundaries, clock
```

Thinking and acting are separate halves of the systems in that one ordered list, joined by the handover. They can share work between processor threads without changing the match.

### Football as sequences

A corner is something you watch develop, not a function that returns a result. It is awarded, players walk to their places, markers pick them up, the taker delivers, and the ball is then resolved like any other ball. The same holds for every restart. The preparation is part of the football, and often part of the cause.

**Today**

- **Works:** one ordered system table and one stepping boundary for full matches. A deterministic random stream for each system. Continuous ball physics and contacts, goalkeeper saves, refereeing with video review, and restarts with visible preparation. Fast and archived runs matched in sampled checks.
- **Partial:** several team and manager checks run on cadences alone. Some behavior numbers live outside configuration. More than one system writes the team directive.
- **Goal:** events as the main reason to think, one owner for each piece of state and the freedom to add intelligence without hunting for where it belongs.

---

## 6. The match viewer

The engine and the viewer are judged together. A simulation nobody can read does not meet the goal, and neither does a viewer that shows things the engine never decided.

### The contract

The engine publishes three records. The viewer reads them and never writes the match.

| Record | Answers | Used for |
|---|---|---|
| **Events** | What happened? | Moments, timeline, commentary, causes. |
| **Poses** | Where was everyone? | The picture at any instant. |
| **Motion evidence** | How did the bodies get there? | Animation that agrees with the simulation. |

When the manager acts through the interface, the decision goes back as a command to the engine, like any other cause. Presentation can add detail the engine does not model, such as a head turn, a celebration or a swaying net. It cannot contradict a touch, a position or an outcome.

A statistic needed only for display is derived outside the simulation. A measure that a manager uses to decide is part of the simulation, and must be something that manager could reasonably know.

### Key moments

You do not have to watch ninety minutes. The match moves quickly and slows or stops for what matters, which is of two kinds:

- **Plays:** chances, goals, penalties, sendings-off.
- **Signals:** a player running out of legs, a flank you keep losing, a change by the rival manager.

A key moment has done its job when you understand it and can do something about it. The full match stays as a discreet option.

### Seeing the cause

The viewer must answer three questions: **what is happening, why, and what can I do?** The first answer belongs on the pitch, in body language, spacing and movement. Overlays, replays and analysis help when the eye is not enough. An explanation always comes from recorded evidence, never from a plausible story written afterwards.

**Today**

- **Works:** a 3D viewer with five cameras, animated players, a stadium designed for each club that grows with the works it pays for, live play, replays with seeking and a timeline. Key moments are the default, with fast forward between them.
- **Partial:** key moments stop for goals, red cards, rival changes, your tiring players and half time. Chances and penalties slow to real time but do not stop. A defender beaten again and again stops the match too, with what you can do about it.
- **Partial:** causes. An evidence inspector can show recorded causal links, but it is a tool for inspection and not yet an explanation a player would understand at a glance.
- **Goal:** causes readable from the pitch, tactical overlays, slow motion, a match director that knows what matters, and every decision available at the moment it is needed.

---

## 7. The GPU

The viewer renders with WebGPU, which gives explicit control of the graphics hardware: programmable rendering, large numbers of instances and general purpose compute. We use it where it does something for the game.

If the GPU solves a problem better, it gets the work. If the CPU, a precomputed asset or a simpler technique solves it better, that wins. A feature is not adopted to show it off, and not avoided out of habit.

### What decides where work runs

1. **What problem does it solve?** A decision made readable, a match made believable, a world given character, a wait removed.
2. **Is the advantage real?** Better quality, more scale or less cost, measured in the game and including transfers between CPU and GPU.
3. **Does it keep what the game depends on?** Work that decides a sporting outcome must remain deterministic and identical with or without a viewer, on any supported graphics card. Work that only presents the match is free to use everything the hardware offers.
4. **Does it scale down?** Better hardware buys a better picture. Modest hardware still gets the same match and the same information.

### What it opens

These are opportunities, each to be judged by those four questions.

| Opportunity | What the game gains |
|---|---|
| Space, pressure, passing lanes and team shape drawn on the pitch | Collective intelligence you can see, and causes you can follow. |
| Analysis over every position of a match | Patterns, heatmaps and answers without waiting. |
| Detailed bodies, cloth and contact-aware animation | Fatigue, intent and skill readable in how a player moves. |
| Crowds of thousands that react to the match | Momentum and occasion you can feel. |
| A pitch that wears | Places with character and matches you remember. |
| A director with cameras, replays and depth of field | Key moments with the impact they deserve. |
| Culling, detail levels and GPU-driven drawing | All of the above at a steady frame rate. |

### Platforms

The game targets **Windows and Linux**. Platform-specific code stays at the edge, around windows and surfaces, so the match and the renderer stay the same on both.

**Today**

- **Works:** a frame plan with shadow, main, bloom and output passes. High dynamic range, antialiasing, quality tiers, instancing, skinning on the GPU and motion matching for animation.
- **Partial:** platform support. The 3D viewer runs on Linux through X11 or XWayland only. Pitch-side boards and scoreboards are in progress.
- **Goal:** Windows support, and the opportunities above. There is no compute work, indirect drawing yet.

---

## 8. Principles

These govern design decisions. They are the target even where the code does not meet them yet: the gap is work to do, and not a reason to lower the principle.

### 1. Individual and collective intelligence feed each other

The team sets the frame and players decide within it. What players do becomes what the team reads. The manager watches that cycle and shapes it.

### 2. New intelligence has an obvious home

If someone wants a team to press better in transition, exactly one place owns that. If the place is not obvious, the design is wrong. Clear ownership comes before premature optimization.

### 3. Systems never call each other

A system reads the match, does its job, writes the state it owns or emits an event. Logic that two systems need moves to a shared rule that both can use, so it exists once.

*Gap today: some systems use helpers owned by another, and some state has several writers.*

### 4. No behavior number lives outside configuration

A number that changes how the game behaves has a name that explains it and lives in the balance configuration, where it can be validated and tuned.

*Gap today: some team, perception and flow numbers are still written in code.*

### 5. The compiler enforces the design

Contracts are types. Changing one and following every error is the correct way to evolve the system. When the architecture improves, everything moves to it, with no artificial compatibility layer.

### 6. Fatigue that only affects speed is not real fatigue

An exhausted player perceives worse, decides worse and intends less, besides running slower. Condition travels through the whole chain from seeing to acting.

*Gap today: it reaches what the player on the ball sees and dares, not yet how a defender reads a run.*

### 7. If something does not emit an event, it does not exist for the viewer

Before building a behavior, ask what event it emits. Continuous movement travels as poses and motion evidence. Anything that happens, and anything that should be explained, needs an event.

*Gap today: some defined signals, such as critical condition, are never emitted.*

### 8. Systems live in event time, not clock time

Physics follows the clock. Intelligence wakes because something relevant happened. A cadence is a fallback.

*Gap today: some team and player systems depend on a cadence alone.*

---

## 9. Making decisions

Engineering follows the problem. We choose the tool, the algorithm and the level of detail that each situation needs, reuse proven solutions where they fit, and build our own where the game needs something that does not exist. "It works" means that it behaves correctly in the game and that we have evidence.

Before adding or changing anything significant, answer these questions:

1. **What does the player gain?** A clearer cause, a meaningful decision, a believable world or a better moment.
2. **What causes it, and what does it cause?** If it is an isolated effect, it does not yet belong to the system.
3. **Where does it live?** One owner, in an obvious place.
4. **How will it be seen?** An event, a pose, a visible change in the world.
5. **How do we know it works?** A test or measurement that would fail if it did nothing.
6. **What does it cost?** Time, memory and complexity, against what it returns.
7. **Is it true for a modded world too?**

---

## 10. Where things live

You do not need this section to understand the vision. It is the bridge from the ideas above to the code. Conventions, commands and testing rules are in [AGENTS.md](../AGENTS.md).

| To work on | Start in |
|---|---|
| Match state, events and configuration types | `FootballEngine.Core/Match/Contracts/` |
| System order and what wakes each system | `FootballEngine.Core/Match/Stepper/SystemsTable.fs` |
| The step, and turning events into state | `FootballEngine.Core/Match/Stepper/Stepper.fs`, `FootballEngine.Core/Match/Stepper/EventApply.fs` |
| Running, commanding and replaying a match | `FootballEngine.Core/Match/Simulator/MatchSession.fs`, `FootballEngine.Core/Match/Simulator/Replay.fs` |
| What a player sees | `FootballEngine.Core/Match/Systems/Players/Perception.fs` |
| What a player wants, chooses and executes | `FootballEngine.Core/Match/Systems/Players/` |
| Collective intelligence | `FootballEngine.Core/Match/Systems/Team/` |
| A manager during the match | `FootballEngine.Core/Match/Systems/Manager/` |
| A rival's preparation | `FootballEngine.Core/World/Agents/GamePlanner.fs` |
| Ball and contacts | `FootballEngine.Core/Match/Systems/Ball/` |
| Laws of the game | `FootballEngine.Core/Match/Systems/Referee/` |
| Restart planning | `FootballEngine.Core/Match/Restart/RestartPlanner.fs` |
| What the world gives to a match | `FootballEngine.Core/World/Phases/MatchContextBuilder.fs` |
| Background matches | `FootballEngine.Core/World/Phases/QuickMatch.fs` |
| The career calendar | `FootballEngine.Core/World/WorldScheduler.fs` |
| Stories, pressure and the job market | `FootballEngine.Core/World/Pulse/` |
| Mod content and packages | `FootballEngine.Core/GameData/` |
| The mod editor | `FootballEngine.Client/Views/Pages/ModEditor.fs`, `FootballEngine.App/AppState/UpdateModEditor.fs` |
| The live match and its commands | `FootballEngine.App/AppState/MatchRuntime.fs` |
| Key moments | `FootballEngine.App/AppState/KeyMoments.fs` |
| Rendering and shaders | `FootballEngine.Match3D/` |
| Animation | `FootballEngine.App/Animation/` |

