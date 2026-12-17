# Published match clips

Every clip is a replay of the demo career's first fixture, played with the execution seed in its row, so the same
build reproduces it. `dotnet fsi scripts/media.fsx goals` ranks the goals of many seeds with `GoalCatalog`, records
the best of them twice (as played, and with the play reading on) and writes this page. The move is described from
the match's events. The upload-ready MP4s are written to `artifacts/media/publish`, which is not committed.

| Goal | Seed | Match second | Previews | The move | Record it again |
|---|---|---|---|---|---|
| goal-01 | 44 | 4829 | [as played](clips/goal-01.webp), [reading](clips/goal-01-reading.webp) | Home, ball picked up loose 67 m from goal, 4 passes between 5 players, team pattern: third man, finished by Mauricio Blanco from 7 m | `dotnet fsi scripts/media.fsx clip 44 4829 --lead 12 --reading` |
| goal-02 | 6 | 2557 | [as played](clips/goal-02.webp), [reading](clips/goal-02-reading.webp) | Away, ball from a goal kick 100 m from goal, 2 passes between 4 players, team pattern: draw and switch, finished by Benicio Gomez from 14 m | `dotnet fsi scripts/media.fsx clip 6 2557 --lead 12 --reading` |
| goal-03 | 8 | 6393 | [as played](clips/goal-03.webp), [reading](clips/goal-03-reading.webp) | Home, ball from a throw-in 84 m from goal, 2 passes between 4 players, finished by Gabriel Medina from 26 m | `dotnet fsi scripts/media.fsx clip 8 6393 --lead 12 --reading` |
