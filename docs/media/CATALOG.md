# Published match clips

Every clip is a replay of the demo career's first fixture, played with the execution seed in its row, so the same
build reproduces it. `dotnet fsi scripts/media.fsx goals` ranks the goals of many seeds with `GoalCatalog`, records
the best of them twice (as played, and with the play reading on) and writes this page. The move is described from
the match's events. The upload-ready MP4s are written to `artifacts/media/publish`, which is not committed.

| Goal | Seed | Match second | Previews | The move | Record it again |
|---|---|---|---|---|---|
| goal-01 | 22 | 3962 | [as played](clips/goal-01.webp), [reading](clips/goal-01-reading.webp) | Home, ball picked up loose 100 m from goal, 4 passes between 5 players, team pattern: draw and switch, finished by Mauricio Blanco from 27 m | `dotnet fsi scripts/media.fsx clip 22 3962 --lead 12 --reading` |
| goal-02 | 26 | 6098 | [as played](clips/goal-02.webp), [reading](clips/goal-02-reading.webp) | Home, ball from a throw-in 61 m from goal, 4 passes between 5 players, team pattern: patient build-up then draw and switch, finished by Gabriel Rodriguez from 5 m | `dotnet fsi scripts/media.fsx clip 26 6098 --lead 12 --reading` |
| goal-03 | 43 | 1522 | [as played](clips/goal-03.webp), [reading](clips/goal-03-reading.webp) | Home, ball from a goal kick 100 m from goal, 3 passes between 4 players, finished by Adrian Diaz from 4 m | `dotnet fsi scripts/media.fsx clip 43 1522 --lead 12 --reading` |
| goal-04 | 40 | 5599 | [as played](clips/goal-04.webp), [reading](clips/goal-04-reading.webp) | Home, ball picked up loose 95 m from goal, 3 passes between 4 players, finished by Gabriel Rodriguez from 8 m | `dotnet fsi scripts/media.fsx clip 40 5599 --lead 12 --reading` |
| goal-05 | 12 | 840 | [as played](clips/goal-05.webp), [reading](clips/goal-05-reading.webp) | Away, ball picked up loose 49 m from goal, 3 passes between 5 players, team pattern: draw and switch, finished by Benicio Gomez from 32 m | `dotnet fsi scripts/media.fsx clip 12 840 --lead 12 --reading` |
| goal-06 | 41 | 6010 | [as played](clips/goal-06.webp), [reading](clips/goal-06-reading.webp) | Away, ball from a goal kick 100 m from goal, 2 passes between 3 players, finished by Camilo Diaz from 4 m | `dotnet fsi scripts/media.fsx clip 41 6010 --lead 12 --reading` |
