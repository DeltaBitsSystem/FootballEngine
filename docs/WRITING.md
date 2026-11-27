# Writing the docs

How we write the README, the guides and the design notes. The code has AGENTS.md; this is the same idea for prose.

## Say what it is, then what you do

Open with a plain sentence: what the thing is, who it is for, what state it is in. Then describe it through what the player or the reader actually does.

> FootballEngine is a free, open source football management game.

> Pick a shape, place your eleven and name the bench.

Not:

> A revolutionary experience where every result has a soul.

## Show, then claim

A claim needs something behind it: a screenshot, a clip, a number, a test, a file. If there is nothing to point at, the claim waits until there is.

* Write "the engine steps 40 times a second", not "a deep simulation".
* Write "you can replay any match and jump to the 63rd minute", not "unmatched transparency".
* Numbers carry their date or their machine. A stale number is worse than none: update it or delete it.

## Be honest about the state

Say what works, what is missing and what is broken, in the same tone. "Not there yet" is a normal thing to write. Do not promise, apologise or praise our own honesty; just state it.

## Plain sentences

* No aphorisms or slogans ("Nobody rolls a dice", "Results are consequences"). If the idea matters, explain it in a normal sentence.
* No lists of bold sentences. A list is for parallel items; bold is for a term the reader will look for. A paragraph is usually better than five bullets.
* No hype words: revolutionary, unmatched, next level, best, seamless, authored, broadcast grade.
* Short words over long ones, active voice, present tense.
* No em dashes or en dashes. Use a comma, a colon or a new sentence.
* No other games by name. Describe what we do, not who we beat.

## Practical sections

A reader opening a README wants to know: what is this, can I run it, how do I build it, how do I help, under what licence. Keep those sections short and put the detail in a linked guide.

## Languages

Public docs (README, CONTRIBUTING, ROADMAP, this folder's guides) are in English. Design notes in `docs/design`, plans in `docs/plans` and evidence in `docs/evidence` may be in Spanish; they are written for the people working on the game, not for players.

## Plans and records

A plan describes work that has not happened yet. Once it is done or abandoned, it becomes a record: leave its text alone, and put its status at the top. Current behaviour is described in the guides listed in [docs/README.md](README.md), not in old plans.
