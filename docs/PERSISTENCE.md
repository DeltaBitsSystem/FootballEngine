# Career persistence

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
experiences, inbox and cached profiles, remain in the snapshot payload. The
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
re-encoding immutable entity records shared between successive `GameState`s;
all hashes are still validated against disk before overwriting a save. The
backup is made with SQLite's backup API rather than copying an open `.db3` file.
The first save of a slot makes a matching backup after committing, so even a
career saved only once has a recovery copy. On later ordinary saves the backup
contains the prior confirmed revision; replacements back up the new career.
A failed transaction leaves the previous confirmed snapshot intact. A corrupted
primary can be loaded from its previous full backup; replacing a slot also
replaces its backup, so an old career cannot reappear as a new career. No
Schema migrations are applied in memory. `SaveMigrations.steps` holds one step per
schema, each leaving the JSON in the next schema; the steps run in order from the
stored schema up to `CurrentSchema` (23) before typed decoding. Released schema
11 and development schemas 12 to 22 load. Schemas below 11 are incompatible because no
migration exists for them. A schema newer than `CurrentSchema` is incompatible
and is never migrated downwards. Stored bytes are hash-checked before any step
runs, so corruption detection is unchanged; migrated bytes get new chunk hashes,
written only by the next save. Loading never writes the file. The first ordinary
save after a migration copies the unmigrated primary to `.bak` before it writes,
so the recovery copy keeps the released or development bytes and migrates again
when restored. `LoadedCareer.Notices` reports `SchemaMigrated` and `ConfigChanged`;
the client shows one notification for them. Startup does not modify existing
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
The desktop window waits for already-started SQLite writes before closing. If
one fails, closing is cancelled and a notification remains visible so the
player can retry; forced process termination or power loss cannot run this
graceful-shutdown path. Each command captures its slot file path before the
background task starts, rather than depending on later ambient directory state.

## Schema history

| Schema | Source | What the step adds (or removes) |
| --- | --- | --- |
| 11 | Released | Baseline. |
| 12 | Development, c7e4926 | `11 -> 12`: `Club.Finance.Archive` (c5a8d77) defaults to `[]`; `GameState.FormerPlayers` (c7e4926) defaults to `{}`. |
| 13 | Current | `12 -> 13`: the payload clock loses `Current` and `PendingEvents` (ab45b72). `Club.Kind` defaults to `Professional` (a3f8338). `Club.Board` defaults to `{ Patience = 50; Ambition = 50 }`, `ObjectiveExpectedRank` and `PendingPointsDeduction` to `0`, `LastAdministration` to `null` (62fa860). `Club.AcademyQuality` defaults to `1.0` and `Club.AcademyRevealed` to `false` (23f9b33). `Player.History` gets one open spell per contracted or youth-prospect player at his club, dated from the save's current date, with `SkillAtJoin` set to his current skill; free agents and retired players get `[]` (f1d2eac). `GameState.Rivalries` (f1d2eac), `GameState.InternationalRecords` (a3f8338), `GameState.ManagerMilestones` (23f9b33) default to `{}`; `GameState.Situations` defaults to `[]` and `GameState.NextSituationId` to `1` (23f9b33). `PlayerKnowledge.Evidence` defaults to `[]` (60b2c8f). |
| 14 to 22 | Development | One step each in `SaveMigrations.fs`; each step's comment says what it changes. This table does not repeat them yet. |
| 23 | Current | `22 -> 23`: `Club.Philosophy` moves into a new `Club.Identity` (model `Balanced`, the board's neutral patience). `Club.Infrastructure` gets academy, training and scouting at `Reputation / ReputationPerLevel`, capped at `MaxLevel`. `Club.Finance` loses `Facilities` and gains `InfrastructureBudget = 0`, `Control = Clear` and `Sponsor = null`, so the next season roll signs a shirt deal. Every player contract gains empty `Clauses`; every negotiation gains `MaxFee` and `BidsClose` as `null`; the market gains an empty `PreContracts`; each completed transfer gains `Route`, `FreeAgent` when it had no seller and `Negotiated` otherwise. |

A migrated career has no national squads: `NationalTeamGen.ensureTeams` creates
them at the next season roll, as it does for any country that becomes eligible.
Balance changes (for example `WorldConfig` and `TrainingConfig` fields) are not
schema changes; they surface as `ConfigChanged`.

Schema 23 in this table is `CurrentSchema`; the fixture tests in
`FootballEngine.Client.Tests/SaveMigrationTests.fs` build schema 11 and 12 saves
by removing exactly these fields.

## Verification

```bash
dotnet run --project FootballEngine.Client.Tests -- --filter FootballEngine.Client.Persistence
dotnet run --project Tools/PersistenceBench/PersistenceBench.fsproj -c Release -- 10000
dotnet run --project Tools/PersistenceBench/PersistenceBench.fsproj -c Release -- 50000
```

The benchmark builds a real four-club world, then clones players to stress
serialization. It measures initial, unchanged and single-player-change saves,
full load, slot listing, and final database size. It leaves its isolated files
under a printed temporary path so results can be inspected. Treat its numbers
as a local baseline, not as evidence of superiority over any other game. On the
development machine with 10,000 players, a debug run measured ~827 ms first
save, ~98 ms unchanged save, ~102 ms one-player change, ~783 ms load, and a
10.1 MiB database. With 50,000 players: ~2.0 s, ~421 ms, ~455 ms, ~1.5 s,
50.1 MiB. After splitting out the resolved snapshot chunk, a Release run with
10,000 players measured ~814 ms initial, ~93 ms unchanged, ~94 ms one-player
change and ~793 ms load (10.1 MiB). This synthetic world does not contain a
large mod snapshot, so it cannot quantify that optimization. Measure Release
builds across representative worlds and multi-season
careers before setting budgets or changing format/compression.
With a backup on the very first save, a further local Release run with 10,000
players measured ~827 ms initial, ~101 ms unchanged and ~785 ms load; these
single-run differences are not statistically significant.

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
- Bump `CurrentSchema` when the stored shape or codec changes, and add one step
  to `SaveMigrations.steps` that adds each new field with the default a fresh
  career gets. A step needs a fixture test that loads the previous schema and a
  negative control that removes the step and expects the fixture to be refused.
  Changes to balance defaults need no step: they are configuration drift.
- Incremental writes use stable domain IDs and immutable records. Never mutate
  cached entity instances in place: doing so invalidates the identity cache.
- SQLite backup copies the whole database on each commit. For very large worlds
  this is a measurable cost; keep it until an alternate recovery scheme passes
  corruption, rollback, and replacement tests.
- Listing slots intentionally reads only SQL header columns. A slot can appear
  compatible by version but still fail integrity validation when opened.
