# Career persistence

## Where saves live

Everything belongs to one folder in the user's data directory (`AppPaths.fs`): `~/.local/share/FootballEngine` on Linux, `%LOCALAPPDATA%\FootballEngine` on Windows. The folder is created when missing. A career is `career-career-<n>.db3` and its recovery copy the same name plus `.bak`.

A new career takes the first slot nothing was ever saved in (`Db.nextFreeSlot`). A backup or an archived file counts as taken, because either can be all that is left of a career. Starting a career therefore never overwrites another one.

## When the game saves

Once when an advance stops, once right after the user's match, and after each decision. Saves of one slot run one at a time. A save still waiting is skipped when a later one that covers it is already queued, and is reported as done only when that later one is on disk.

When the window closes, `Program.fs` waits up to 20 seconds for writes in flight. The window is already gone by then, so a failure at that point is only printed to the error output.

## Contract

One SQLite database per slot. `GameState`, `WorldClock`, effective configuration,
and per-career `SaveSettings` are the canonical saved state. `CareerSnapshot` stores
the single confirmed metadata/payload row; `CareerChunk` stores players, clubs,
staff, competitions (including fixtures and match events), countries, and the
resolved mod `DataLock.Snapshot` as `datalock:snapshot`. The
snapshot's SHA-256 covers its compressed payload **and** the sorted keys/hashes
of every chunk. Every chunk's SHA-256 is checked before deserialization. These
checks detect accidental corruption; they are not an authentication scheme.
At load, the stored effective configuration must parse and match its own stored
hash; otherwise the save is `Corrupt`. Its content is then compared with the
balance derived from the saved `SaveSettings` under the running engine. When they
differ, the career loads on the running configuration, `LoadedCareer.Notices`
carries `ConfigChanged` with the changed dotted paths (at most 20), and the next
save writes the running configuration. A balance change therefore never fails a
load and never damages a career, but it is reported. The saved configuration is
not an independent runtime override.

The other `GameState` fields, including market, negotiations, histories,
experiences, the memories players keep of the manager, the manager's own abilities,
traits, standing and goals, situations, inbox and cached
profiles, remain in the snapshot payload. The
`DataLock` identity and package metadata stay there, while its immutable resolved
content is a separate chunk. The complete clock includes scheduled and consumed work,
pending events, phase history and world revision. No field is reconstructed with
the legacy mapper defaults. The exposed engine version comes from the saved
`DataLock`, not a hard-coded placeholder. `SaveEnvelope` exposes only state backed by the
snapshot; it does not claim that a world RNG or pending commands exist. The
canonical continuation state is `LoadedCareer.State` plus `LoadedCareer.WorldClock`.

SQLite updates changed chunks, deletes missing chunks, and replaces the snapshot
inside one transaction. A `SaveSequence` advances even when `WorldClock.Revision`
is unchanged (e.g. tactics or settings). Reference-identity caching avoids
re-encoding immutable entity records shared between successive `GameState`s.
The first save of a process checks every stored hash before overwriting; later ones
trust that check while the file's length, write time and sequence are unchanged. The
backup is a copy of the closed database file, renamed into place only when whole;
if SQLite left a journal or WAL file beside it, SQLite's backup API makes the copy.
The first save of a slot makes a matching backup after committing, so even a
career saved only once has a recovery copy. On later ordinary saves the backup
contains the prior confirmed revision; replacements back up the new career.
A failed transaction leaves the previous confirmed snapshot intact. A corrupted
primary can be loaded from its previous full backup; replacing a slot also
replaces its backup, so an old career cannot reappear as a new career.

The game reads one schema, `SaveFormat.CurrentSchema`. While the project is in
development there are no migrations: a save of any other schema is listed as
incompatible, loading it is refused with a message, and its file is left as it is.
`LoadedCareer.Notices` reports `ConfigChanged` and recovery from the backup, and the
client shows them. Startup does not modify existing
files. Explicitly replacing an incompatible or unreadable
slot archives its previous database as `*.db3.legacy-<id>` before creating the
new career; failed replacements attempt to restore the original path and never
delete the archived file.
Ordinary saves also reject a SQLite file lacking either required table, a
snapshot row in the wrong position, or a snapshot that identifies another
slot. Opening a damaged or foreign file for saving must not create missing
tables or overwrite its contents; only an explicit replacement may archive an
unrecognized format.
Slot IDs use lowercase ASCII letters, digits, `-` and `_` only. Rejecting
uppercase variants prevents two per-slot writer gates from addressing the
same file on case-insensitive filesystems.
When replacing a compatible career, an existing `.bak` is first preserved as
`.bak.previous-<id>`; a failed transaction restores it. If the primary commits
but making the new backup fails, the new primary remains loadable and the old
backup stays archived, not at the active recovery path. The save call reports
the backup failure; save again to establish a backup before relying on recovery.
The per-slot write sequence still records a committed primary in this case, so
an older queued save cannot overwrite it despite the reported backup failure.
Recovery is also exercised with an active SQLite WAL sidecar. If both the
primary and backup are unreadable, loading reports corruption and leaves both
files untouched rather than inventing a career. A sudden process or disk failure
in the narrow interval between moving the old backup aside and creating the new
one can leave no *active* backup; the archived old copy is kept for manual
inspection but is never loaded as the replacement career.

After recovery, the damaged primary is kept as `*.db3.corrupt-<id>` and a
consistent SQLite copy of the backup becomes the active primary. Subsequent
saves work normally and the client notifies the player about the recovery.
Save commands receive an in-process per-slot sequence when they are created:
an older command that runs after a newer confirmed command cannot overwrite it,
even if both represent the same world-clock revision or a slot replacement.
If an edit to a newly created career executes before its initial replacement
save, the edit carries the pending replacement intent; the older initial save
then becomes a no-op. A failed edit leaves the original replacement eligible.
Ordinary saves refuse to create a new primary when only an older `.bak` remains;
loading first restores that backup, while an explicit career replacement may
create a fresh primary and matching backup.
Forced process termination or power loss cannot run the wait at window close.
Each command captures its slot file path before the
background task starts, rather than depending on later ambient directory state.

## Verification

```bash
dotnet run --project FootballEngine.Client.Tests -- --filter FootballEngine.Client.Persistence
dotnet run --project Tools/PersistenceBench/PersistenceBench.fsproj -c Release -- 10000
dotnet run --project Tools/PersistenceBench/PersistenceBench.fsproj -c Release -- 50000
```

The benchmark builds a real four-club world, then clones players to stress
serialization. It measures initial, unchanged and single-player-change saves,
full load, slot listing, and final database size. It leaves its isolated files
under a printed temporary path so results can be inspected. Measure Release builds.

Integration tests also save a generated world after multiple simulated days,
load it, and compare both the next world state and clock against uninterrupted
simulation. The scheduler's week/month counters are one-based; zero values
would make early-career saves invalid at the load boundary.

## Evolution rules

- Keep persistence codecs and state reconstruction behind `Db`; update the
  round-trip and save-load-continuation tests whenever `GameState` changes.
- `SaveEnvelope` has no invented world RNG, command queue, IDs or phase: all
  active saved state comes from `GameState` and `WorldClock`. A future world
  feature must add real persisted fields before exposing them in this contract.
- Bump `SaveFormat.CurrentSchema` when the stored shape or codec changes; `SaveShapeTests`
  fails when the shape of `GameState` moves without it. Older saves
  are then refused, not converted. Changes to balance defaults need no bump: they are
  configuration drift, reported as `ConfigChanged`.
- Incremental writes use stable domain IDs and immutable records. Never mutate
  cached entity instances in place: doing so invalidates the identity cache.
- The recovery copy duplicates the whole database on each commit. For very large worlds
  this is a measurable cost; keep it until an alternate recovery scheme passes
  corruption, rollback, and replacement tests.
- Listing slots intentionally reads only SQL header columns. A slot can appear
  compatible by version but still fail integrity validation when opened.
