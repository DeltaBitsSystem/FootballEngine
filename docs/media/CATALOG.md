# Published match clips

Every clip is a replay of the demo career's first fixture, played with the execution seed in its row, so the same
build reproduces it. `dotnet fsi scripts/media.fsx goals` ranks the goals of many seeds with `GoalCatalog`, records
the best of them twice (as played, and with the play reading on) and writes this page. The move is described from
the match's events. The upload-ready MP4s are written to `artifacts/media/publish`, which is not committed.

| Goal | Seed | Match second | Previews | The move | Record it again |
|---|---|---|---|---|---|
| goal-01 | 47 | 4424 | [as played](clips/goal-01.webp), [reading](clips/goal-01-reading.webp) | Away, ball picked up loose 60 m from goal, 3 passes between 5 players, team pattern: draw and switch, finished by Emir Sosa from 24 m | `dotnet fsi scripts/media.fsx clip 47 4424 --lead 12 --reading` |
| goal-02 | 23 | 1408 | [as played](clips/goal-02.webp), [reading](clips/goal-02-reading.webp) | Home, ball won in a tackle 46 m from goal, 7 passes between 5 players, team pattern: run in behind, finished by Mauricio Blanco from 5 m | `dotnet fsi scripts/media.fsx clip 23 1408 --lead 12 --reading` |
| goal-03 | 1 | 3987 | [as played](clips/goal-03.webp), [reading](clips/goal-03-reading.webp) | Home, ball picked up loose 91 m from goal, 4 passes between 5 players, team pattern: patient build-up, finished by Mauricio Blanco from 10 m | `dotnet fsi scripts/media.fsx clip 1 3987 --lead 12 --reading` |
