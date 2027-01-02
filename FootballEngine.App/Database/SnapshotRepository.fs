namespace FootballEngine

open System
open System.Buffers.Binary
open System.IO
open System.IO.Compression
open System.Security.Cryptography
open System.Text
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open System.Collections.Concurrent
open System.Collections.Generic
open System.Runtime.CompilerServices
open SQLite
open FootballEngine.Database
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.Data
open FootballEngine.World
open FootballEngine.Settings

type SaveSlotStatus =
    | CompatibleSlot
    | IncompatibleSlot of expectedSchema: int * actualSchema: int
    | CorruptSlot of message: string

type SaveSlotInfo =
    { SlotId: string
      ClubName: string option
      ManagerName: string option
      GameDate: DateTime option
      LastWrittenUtc: DateTime
      Status: SaveSlotStatus }

[<CLIMutable>]
type CareerSnapshot =
    { [<PrimaryKey>]
      Id: int
      SchemaVersion: int
      SlotId: string
      SaveSequence: int64
      WorldRevision: int64
      GameDate: DateTime
      ClubName: string
      ManagerName: string
      UpdatedAtUtc: DateTime
      Hash: string
      Payload: byte[] }

[<CLIMutable>]
type CareerChunk =
    { [<PrimaryKey>]
      Key: string
      Hash: string
      Payload: byte[] }

[<CLIMutable>]
type CareerSlotHeader =
    { SlotId: string
      SchemaVersion: int
      GameDate: DateTime
      ClubName: string
      ManagerName: string
      UpdatedAtUtc: DateTime }

[<CLIMutable>]
type private CareerPayload =
    { State: GameState
      Clock: WorldClock
      Settings: SaveSettings
      ConfigContent: string
      ConfigHash: uint64 }

module Db =
    [<Literal>]
    let CurrentSchema = SaveFormat.CurrentSchema

    [<Literal>]
    let DefaultSlot = "career-1"

    /// What the player is told when a career loads. It never blocks the load.
    type LoadNotice =
        /// The saved balance differs from the running engine's; the career continues on the running values.
        | ConfigChanged of savedHash: uint64 * currentHash: uint64 * changedPaths: string list

    type LoadedCareer =
        { Envelope: SaveEnvelope
          State: GameState
          WorldClock: WorldClock
          SaveSettings: SaveSettings
          ResolvedData: ResolvedDataSet
          RecoveredFromBackup: bool
          Notices: LoadNotice list }

    let private databaseDirectory = new AsyncLocal<string>()
    let private commitFailure = new AsyncLocal<bool>()
    let private replacementBackupFailure = new AsyncLocal<bool>()
    exception private CommittedBackupFailure of exn

    let configureStorageDirectoryForTests directory = databaseDirectory.Value <- directory
    let injectCommitFailureForTests enabled = commitFailure.Value <- enabled

    let injectReplacementBackupFailureForTests enabled =
        replacementBackupFailure.Value <- enabled

    let private storageDirectory () =
        if String.IsNullOrWhiteSpace databaseDirectory.Value then
            AppPaths.gameDirectory ()
        else
            databaseDirectory.Value

    let private validSlot (slot: string) =
        not (String.IsNullOrWhiteSpace slot)
        && slot
           |> Seq.forall (fun c -> (c >= 'a' && c <= 'z') || Char.IsAsciiDigit c || c = '-' || c = '_')

    let private slotPath slot =
        if not (validSlot slot) then
            invalidArg (nameof slot) "Save slot IDs may contain only lowercase ASCII letters, numbers, '-' and '_'."

        Path.Combine(storageDirectory (), $"career-{slot}.db3")

    /// The slot a new career is written to: the first one nothing was ever saved in. A backup or an archived file
    /// also counts as taken, since any of them can be all that is left of somebody's career.
    let nextFreeSlot () : string =
        let directory = storageDirectory ()

        let isTaken slot =
            Directory.Exists directory
            && Directory.EnumerateFiles(directory, Path.GetFileName(slotPath slot) + "*")
               |> Seq.isEmpty
               |> not

        Seq.initInfinite (fun index -> $"career-{index + 1}")
        |> Seq.find (isTaken >> not)

    /// What this process last read or wrote in full at a path. While the file still looks the same, its chunks need no
    /// second read: rereading and rehashing a whole career on every save was most of what a save cost.
    type private VerifiedFile =
        {
            Length: int64
            WrittenUtc: DateTime
            /// SQLite's own count of the changes to the file: the clock is too coarse to tell two writes close together.
            Changes: uint32
            Sequence: int64
            Hashes: Dictionary<string, string>
        }

    type private SlotWriteGate() =
        let semaphore = new SemaphoreSlim(1, 1)
        let sync = obj ()
        let mutable issued = 0L
        let mutable committed = 0L
        let mutable replacementIssued = 0L
        let mutable newest: struct (int64 * uint64 * Task) voption = ValueNone

        member _.Semaphore = semaphore

        /// Read and written only while holding the semaphore.
        member val Verified: VerifiedFile option = None with get, set

        member _.Issue(replace) =
            lock sync (fun () ->
                issued <- issued + 1L

                if replace then
                    replacementIssued <- issued

                issued)

        member _.Superseded sequence =
            lock sync (fun () -> sequence <= committed)

        member _.Commit sequence =
            lock sync (fun () -> committed <- max committed sequence)

        member _.NeedsReplacement sequence =
            lock sync (fun () -> replacementIssued > committed && replacementIssued <= sequence)

        /// Records a save that has started and will run once the slot is free.
        member _.Queue(sequence, revision: uint64, completion: Task) =
            lock sync (fun () ->
                match newest with
                | ValueSome(struct (current, _, _)) when current > sequence -> ()
                | _ -> newest <- ValueSome(struct (sequence, revision, completion)))

        /// A later save already waiting that holds everything this one does. Advancing several days queues a save per
        /// day, and only the last of them is worth writing.
        member _.CoveredBy(sequence, revision: uint64) : Task voption =
            lock sync (fun () ->
                match newest with
                | ValueSome(struct (next, nextRevision, completion)) when
                    next > sequence && nextRevision >= revision && not completion.IsCompleted
                    ->
                    ValueSome completion
                | _ -> ValueNone)

    let private gates = ConcurrentDictionary<string, SlotWriteGate>()
    let private inFlightWrites = ConcurrentDictionary<int64, string * Task>()
    let mutable private nextWriteId = 0L

    let waitForInFlightWrites () : Task =
        inFlightWrites.Values |> Seq.map snd |> Seq.toArray |> Task.WhenAll

    let waitForSlotWrites slot : Task =
        let path = slotPath slot

        inFlightWrites.Values
        |> Seq.choose (fun (writePath, pending) -> if writePath = path then Some pending else None)
        |> Seq.toArray
        |> Task.WhenAll

    let private gateFor slot =
        gates.GetOrAdd(slotPath slot, fun _ -> SlotWriteGate())

    let private openDb (path: string) =
        let db = new SQLiteConnection(path, true)
        db.CreateTable<CareerSnapshot>() |> ignore
        db.CreateTable<CareerChunk>() |> ignore
        db

    let private openRead path =
        new SQLiteConnection(path, SQLiteOpenFlags.ReadOnly, true)

    let private legacySchema path =
        use db = openRead path

        if
            db.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='CareerSnapshot'") = 0
            && db.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='SaveEnvelopeEntity'"
            ) > 0
        then
            Some(db.ExecuteScalar<int>("SELECT COALESCE(MAX(SchemaVersion), 4) FROM SaveEnvelopeEntity"))
        else
            None

    let private incompatibleSchema path =
        match legacySchema path with
        | Some version -> Some version
        | None ->
            use db = openRead path

            if
                db.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='CareerSnapshot'") = 0
            then
                Some 0
            elif
                db.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='CareerChunk'") = 0
            then
                Some 0
            elif db.ExecuteScalar<int>("SELECT COUNT(*) FROM CareerSnapshot WHERE Id = 1") = 0 then
                if
                    db.ExecuteScalar<int>("SELECT COUNT(*) FROM CareerSnapshot") > 0
                    || db.ExecuteScalar<int>("SELECT COUNT(*) FROM CareerChunk") > 0
                then
                    Some 0
                else
                    None
            else
                let version =
                    db.ExecuteScalar<int>("SELECT SchemaVersion FROM CareerSnapshot WHERE Id = 1")

                if version = CurrentSchema then None else Some version

    let private hash (bytes: byte[]) =
        Convert.ToHexString(SHA256.HashData bytes).ToLowerInvariant()

    let private snapshotHash (payload: byte[]) (chunks: CareerChunk[]) =
        let digest = new StringBuilder(hash payload)

        let ordered = Array.copy chunks
        Array.sortInPlaceWith (fun (a: CareerChunk) b -> String.CompareOrdinal(a.Key, b.Key)) ordered

        for chunk in ordered do
            digest.Append('|').Append(chunk.Key).Append(':').Append(chunk.Hash) |> ignore

        hash (Encoding.UTF8.GetBytes(digest.ToString()))

    let private compressText (json: string) =
        use output = new MemoryStream()

        do
            use zip = new GZipStream(output, CompressionLevel.Fastest, true)
            let content = Encoding.UTF8.GetBytes json
            zip.Write(content, 0, content.Length)

        output.ToArray()

    let private decompressText (bytes: byte[]) =
        use input = new MemoryStream(bytes)
        use zip = new GZipStream(input, CompressionMode.Decompress)
        use output = new MemoryStream()
        zip.CopyTo output
        Encoding.UTF8.GetString(output.ToArray())

    /// Whether every stored payload still matches the hash stored beside it.
    let private intact (chunks: CareerChunk[]) =
        chunks
        |> Array.Parallel.forall (fun chunk -> not (isNull chunk.Payload) && hash chunk.Payload = chunk.Hash)

    let private encode payload =
        compressText (JsonCodec.serialize payload)

    let private decodeValue<'T> (bytes: byte[]) =
        JsonCodec.deserialize<'T> (decompressText bytes)

    let private chunkCache = ConditionalWeakTable<obj, CareerChunk>()

    let private chunkOf (key: string) (value: 'T) : unit -> CareerChunk =
        fun () ->
            chunkCache.GetValue(
                box value,
                fun _ ->
                    let bytes = encode value

                    { Key = key
                      Hash = hash bytes
                      Payload = bytes }
            )

    let private chunksFor (state: GameState) (clock: WorldClock) : CareerChunk[] =
        let work = ResizeArray<unit -> CareerChunk>()

        for KeyValue(id, player) in state.Players do
            if player.Id <> id then
                invalidOp "Player map key does not match its ID."

            work.Add(chunkOf $"player:{int id}" player)

        for KeyValue(id, club) in state.Clubs do
            if club.Id <> id then
                invalidOp "Club map key does not match its ID."

            work.Add(chunkOf $"club:{int id}" club)

        for KeyValue(id, staff) in state.Staff do
            if staff.Id <> id then
                invalidOp "Staff map key does not match its ID."

            work.Add(chunkOf $"staff:{int id}" staff)

        for KeyValue(id, competition) in state.Competitions do
            if competition.Id <> id then
                invalidOp "Competition map key does not match its ID."

            work.Add(chunkOf $"competition:{int id}" competition)

        for KeyValue(code, country) in state.Countries do
            if country.Country.Code <> code then
                invalidOp "Country map key does not match its code."

            work.Add(chunkOf $"country:{code}" country)

        work.Add(chunkOf "datalock:snapshot" state.DataLock.Snapshot)

        // Immutable recordings stay in independent chunks so decades do not inflate every daily root write.
        for KeyValue(id, execution) in clock.MatchExecutions do
            let input, _ = execution

            if input.MatchId <> uint64 (int id) then
                invalidOp "Match execution map key does not match its input ID."

            work.Add(chunkOf $"match-execution:{int id}" execution)

        // A training week changes every player at once; one core took a third of a second to encode a large world.
        work.ToArray() |> Array.Parallel.map (fun build -> build ())

    let private restoreChunks (state: GameState) (chunks: CareerChunk[]) =
        let snapshot =
            chunks
            |> Array.filter (fun entry -> entry.Key = "datalock:snapshot")
            |> function
                | [| entry |] -> decodeValue<DataSnapshot> entry.Payload
                | _ -> invalidOp "Expected exactly one resolved data snapshot chunk."

        let restore prefix (keyText: 'k -> string) decodeValue =
            chunks
            |> Array.Parallel.choose (fun entry ->
                if entry.Key.StartsWith(prefix + ":", StringComparison.Ordinal) then
                    let id, value = decodeValue entry.Payload

                    if entry.Key <> $"{prefix}:{keyText id}" then
                        invalidOp $"Snapshot chunk key '{entry.Key}' does not match its payload."

                    Some(id, value)
                else
                    None)
            |> Map.ofArray

        { state with
            DataLock =
                { state.DataLock with
                    Snapshot = snapshot }
            Players =
                restore "player" (int >> string) (fun payload ->
                    let player = decodeValue<Player> payload
                    player.Id, player)
            Clubs =
                restore "club" (int >> string) (fun payload ->
                    let club = decodeValue<Club> payload
                    club.Id, club)
            Staff =
                restore "staff" (int >> string) (fun payload ->
                    let staff = decodeValue<Staff> payload
                    staff.Id, staff)
            Competitions =
                restore "competition" (int >> string) (fun payload ->
                    let competition = decodeValue<Competition> payload
                    competition.Id, competition)
            Countries =
                restore "country" id (fun payload ->
                    let country = decodeValue<CountryData> payload
                    country.Country.Code, country) }

    let private restoreMatchExecutions (chunks: CareerChunk[]) =
        chunks
        |> Array.Parallel.choose (fun entry ->
            if entry.Key.StartsWith("match-execution:", StringComparison.Ordinal) then
                let input, commands = decodeValue<MatchInput * MatchCommand list> entry.Payload

                if
                    input.MatchId > uint64 Int32.MaxValue
                    || entry.Key <> $"match-execution:{input.MatchId}"
                then
                    invalidOp "Match execution chunk key does not match its input ID."

                Some(MatchId(int input.MatchId), (input, commands))
            else
                None)
        |> Map.ofArray

    let private stampOf (path: string) =
        let file = FileInfo path

        use stream =
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite ||| FileShare.Delete)

        // Bytes 24 to 27 of the database header.
        let header = Array.zeroCreate<byte> 28
        let read = stream.ReadAtLeast(header, header.Length, false)

        let changes =
            if read < header.Length then
                0u
            else
                BinaryPrimitives.ReadUInt32BigEndian(ReadOnlySpan(header, 24, 4))

        file.Length, file.LastWriteTimeUtc, changes

    /// The hashes already checked at `path`, if nobody has touched the file since.
    let private trustedHashes (gate: SlotWriteGate) (path: string) : VerifiedFile option =
        gate.Verified
        |> Option.filter (fun known ->
            File.Exists path
            && stampOf path = (known.Length, known.WrittenUtc, known.Changes))

    let private remember (gate: SlotWriteGate) (path: string) sequence hashes =
        let length, written, changes = stampOf path

        gate.Verified <-
            Some
                { Length = length
                  WrittenUtc = written
                  Changes = changes
                  Sequence = sequence
                  Hashes = hashes }

    /// Keeps the confirmed career beside the primary before it is overwritten. The slot's gate is held and no
    /// connection is open, so a primary without a sidecar is a complete database and can be copied as a file, which
    /// costs a fraction of SQLite's page-by-page backup.
    let private keepRecoveryCopy (path: string) =
        let backup = path + ".bak"

        if File.Exists(path + "-wal") || File.Exists(path + "-journal") then
            use db = openRead path
            db.Backup(backup, "main")
        else
            let partial = backup + ".partial"
            File.Copy(path, partial, true)
            // Renamed only when whole, so a crash while copying leaves the older recovery copy in place.
            File.Move(partial, backup, true)

    let private saveCore
        (gate: SlotWriteGate)
        (slot: string)
        (path: string)
        (state: GameState)
        (clock: WorldClock)
        (settings: SaveSettings)
        (replace: bool)
        =
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore

        if not replace && not (File.Exists path) && File.Exists(path + ".bak") then
            invalidOp "Cannot save over an orphaned backup; load the slot to recover it first."

        let trusted = trustedHashes gate path
        // Trust is given back only by a save that ends well.
        gate.Verified <- None

        if trusted.IsNone && File.Exists path then
            match incompatibleSchema path with
            | Some version ->
                invalidOp $"Save schema {version} is incompatible with schema {CurrentSchema} in '{path}'."
            | None -> ()

        DataLock.validate state.DataLock
        |> Result.mapError (fun error -> InvalidOperationException($"Invalid DataLock: {error}"))
        |> function
            | Error error -> raise error
            | Ok() -> ()

        if clock.Revision > uint64 Int64.MaxValue then
            invalidArg (nameof clock) "World revision exceeds the SQLite integer range."

        let config =
            EffectiveConfig.fromBalance (CareerBalance.forSave (Some settings))
            |> function
                | Ok value -> value
                | Error error -> invalidOp $"Invalid effective balance: {error}"

        let payload =
            { State =
                { state with
                    Players = Map.empty
                    Clubs = Map.empty
                    Staff = Map.empty
                    Competitions = Map.empty
                    Countries = Map.empty
                    DataLock =
                        { state.DataLock with
                            Snapshot =
                                { SportsContent = ""
                                  Translations = ""
                                  Assets = "" } } }
              Clock =
                { clock with
                    MatchExecutions = Map.empty }
              Settings = settings
              ConfigContent = config.Content
              ConfigHash = config.Hash }

        let bytes = encode payload
        let chunks = chunksFor state clock
        let checksum = snapshotHash bytes chunks

        let previous, stored =
            use db = openDb path
            let previous = db.Find<CareerSnapshot>(1)

            if not (isNull (box previous)) && previous.SlotId <> slot then
                invalidOp $"Snapshot belongs to slot '{previous.SlotId}', not '{slot}'."

            match trusted with
            | Some known when not (isNull (box previous)) && previous.SaveSequence = known.Sequence ->
                previous, known.Hashes
            | _ ->
                let chunks = db.Table<CareerChunk>().ToArray()

                if
                    not (isNull (box previous))
                    && (isNull previous.Payload
                        || not (intact chunks)
                        || snapshotHash previous.Payload chunks <> previous.Hash)
                then
                    invalidOp "Cannot overwrite a corrupt snapshot; load its recovery copy first."

                previous, Dictionary(chunks |> Seq.map (fun chunk -> KeyValuePair(chunk.Key, chunk.Hash)))

        if
            not replace
            && not (isNull (box previous))
            && previous.WorldRevision > int64 clock.Revision
        then
            invalidOp $"Save revision {clock.Revision} is older than stored revision {previous.WorldRevision}"

        if not replace && not (isNull (box previous)) then
            keepRecoveryCopy path

        let sequence =
            if isNull (box previous) then
                1L
            else
                previous.SaveSequence + 1L

        let nextHashes =
            Dictionary(chunks |> Seq.map (fun chunk -> KeyValuePair(chunk.Key, chunk.Hash)))

        let backup = path + ".bak"

        let archivedBackup =
            if replace && File.Exists backup then
                let archived = backup + ".previous-" + Guid.NewGuid().ToString("N")
                // A post-commit backup failure must never leave an older career at the active recovery path.
                File.Move(backup, archived)
                Some archived
            else
                None

        try
            use db = openDb path

            db.RunInTransaction(fun () ->
                for key in stored.Keys do
                    if not (nextHashes.ContainsKey key) then
                        db.Delete<CareerChunk>(key) |> ignore

                for chunk in chunks do
                    match stored.TryGetValue chunk.Key with
                    | true, current when current = chunk.Hash -> ()
                    | _ -> db.InsertOrReplace chunk |> ignore

                db.InsertOrReplace(
                    { Id = 1
                      SchemaVersion = CurrentSchema
                      SlotId = slot
                      SaveSequence = sequence
                      WorldRevision = int64 clock.Revision
                      GameDate = state.CurrentDate
                      ClubName =
                        state.Clubs
                        |> Map.tryFind state.UserClubId
                        |> Option.map _.Name
                        |> Option.defaultValue ""
                      ManagerName = GameState.userManagerName state
                      UpdatedAtUtc = DateTime.UtcNow
                      Hash = checksum
                      Payload = bytes }
                )
                |> ignore

                if commitFailure.Value then
                    invalidOp "Injected commit failure")
        with _ ->
            match archivedBackup with
            | Some archived -> File.Move(archived, backup)
            | None -> ()

            reraise ()

        if replace || isNull (box previous) then
            // An initial save also needs a recovery copy before it can be reported as fully protected.
            try
                if replace && replacementBackupFailure.Value then
                    invalidOp "Injected replacement backup failure"

                keepRecoveryCopy path
            with error ->
                raise (CommittedBackupFailure error)

        remember gate path sequence nextHashes

    let private replaceLegacy gate slot path state clock settings =

        let oldFormat =
            if File.Exists path then
                try
                    incompatibleSchema path
                with _ ->
                    // Explicit slot replacement may archive an unreadable database too.
                    Some -1
            else
                None

        match oldFormat with
        | None -> saveCore gate slot path state clock settings true
        | Some _ ->
            let archived = path + ".legacy-" + Guid.NewGuid().ToString("N")
            let backup = path + ".bak"
            let archivedBackup = archived + ".bak"
            let mutable movedPrimary = false

            try
                File.Move(path, archived)
                movedPrimary <- true

                if File.Exists backup then
                    File.Move(backup, archivedBackup)

                saveCore gate slot path state clock settings true
            with error ->
                if movedPrimary then
                    let failed = path + ".failed-" + Guid.NewGuid().ToString("N")

                    if File.Exists path then
                        File.Move(path, failed)

                    if File.Exists backup then
                        File.Move(backup, failed + ".bak")

                    File.Move(archived, path)

                    if File.Exists archivedBackup then
                        File.Move(archivedBackup, backup)

                match error with
                | CommittedBackupFailure cause -> raise cause
                | _ -> raise error

    /// Bound when the command is made, not when it runs, so commands keep the order they were issued in.
    let prepareSaveInSlot (slot: string) (state: GameState) (clock: WorldClock) (settings: SaveSettings) replace =
        let path = slotPath slot
        let writer = gates.GetOrAdd(path, fun _ -> SlotWriteGate())
        let sequence = writer.Issue(replace)

        fun () ->
            let finished =
                TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)

            writer.Queue(sequence, clock.Revision, finished.Task)

            let write () =
                // Later changes to a new career may run before its initial replacement command.
                if replace || writer.NeedsReplacement sequence then
                    replaceLegacy writer slot path state clock settings
                else
                    saveCore writer slot path state clock settings false

            let rec attempt mayWaitForLater : Task<unit> =
                task {
                    do! writer.Semaphore.WaitAsync().ConfigureAwait(false)
                    let mutable covered = ValueNone

                    try
                        if not (writer.Superseded sequence) then
                            if mayWaitForLater then
                                covered <- writer.CoveredBy(sequence, clock.Revision)

                            if covered.IsNone then
                                try
                                    do! Task.Run(write).ConfigureAwait(false)
                                    writer.Commit sequence
                                with CommittedBackupFailure cause ->
                                    writer.Commit sequence
                                    raise cause
                    finally
                        writer.Semaphore.Release() |> ignore

                    match covered with
                    | ValueSome completion ->
                        // Reported as saved only once the save that covers it is on disk; if that one fails, this
                        // state is still the newest that can be written.
                        do! completion.ContinueWith(Action<Task>(ignore), TaskScheduler.Default).ConfigureAwait(false)

                        if not completion.IsCompletedSuccessfully then
                            do! (attempt false).ConfigureAwait(false)
                    | ValueNone -> ()
                }

            let started = attempt true

            started.ContinueWith(
                Action<Task>(fun run ->
                    match run.Exception with
                    | null -> finished.TrySetResult() |> ignore
                    | error -> finished.TrySetException error.InnerExceptions |> ignore),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            )
            |> ignore

            let id = Interlocked.Increment(&nextWriteId)
            inFlightWrites[id] <- path, started

            started.ContinueWith(
                Action<Task>(fun _ ->
                    let mutable removed: string * Task = path, Task.CompletedTask
                    inFlightWrites.TryRemove(id, &removed) |> ignore),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            )
            |> ignore

            started

    let saveGameInSlotAsync slot state clock settings =
        (prepareSaveInSlot slot state clock settings false) ()

    let replaceGameInSlotAsync slot state clock settings =
        (prepareSaveInSlot slot state clock settings true) ()

    let saveGameAsync state clock settings =
        saveGameInSlotAsync DefaultSlot state clock settings

    let saveGameWithSettings state clock settings = saveGameAsync state clock settings

    let private manifest (dataLock: DataLock) =
        dataLock.Packages
        |> List.map (fun package ->
            { Id = package.ModId
              Version = package.Version
              SchemaVersion = package.SchemaVersion
              Dependencies = package.Dependencies |> List.map fst
              Precedence = package.Precedence
              ContentHash = package.PackageSha256 })

    exception private UnsupportedSave of int

    let private effectiveFor (settings: SaveSettings) : Result<EffectiveConfig, string> =
        CareerBalance.forSave (Some settings)
        |> EffectiveConfig.fromBalance
        |> Result.mapError (fun error -> $"Effective configuration cannot be derived from the career settings: {error}")

    /// A stored configuration must be intact (it parses and matches its own hash). Differing from the running engine is
    /// not damage: it becomes a notice, and the career continues on the running configuration.
    let private configCheck (saved: CareerPayload) (running: EffectiveConfig) : Result<LoadNotice option, string> =
        if SaveFormat.configHash saved.ConfigContent <> saved.ConfigHash then
            Error "Saved effective configuration does not match its stored hash"
        else
            let savedJson =
                try
                    Ok(JsonNode.Parse saved.ConfigContent)
                with _ ->
                    Error "Saved effective configuration is not valid JSON"

            savedJson
            |> Result.map (fun savedNode ->
                if running.Content = saved.ConfigContent && running.Hash = saved.ConfigHash then
                    None
                else
                    let currentNode = JsonNode.Parse running.Content

                    Some(ConfigChanged(saved.ConfigHash, running.Hash, SaveFormat.changedPaths savedNode currentNode)))

    /// Decodes a verified payload into a career. Runs under loadFile's error boundary.
    let private restoreCareer
        (slot: string)
        (gameDate: DateTime)
        (worldRevision: int64)
        (chunks: CareerChunk[])
        (payloadBytes: byte[])
        : Result<LoadedCareer, LoadError> =
        let payload = decodeValue<CareerPayload> payloadBytes

        if isNull (box payload) || isNull (box payload.State) || isNull (box payload.Clock) then
            Error(Corrupt(slot, "Snapshot is incomplete"))
        elif
            payload.Clock.Revision <> uint64 worldRevision
            || payload.State.CurrentDate <> gameDate
        then
            Error(Corrupt(slot, "Snapshot clock and metadata disagree"))
        else
            let checkedConfig =
                effectiveFor payload.Settings
                |> Result.bind (fun running ->
                    configCheck payload running |> Result.map (fun notice -> running, notice))

            match checkedConfig with
            | Error error -> Error(Corrupt(slot, error))
            | Ok(running, configNotice) ->
                let state = restoreChunks payload.State chunks
                let dataLock = state.DataLock

                let envelope: SaveEnvelope =
                    { SchemaVersion = CurrentSchema
                      EngineVersion = dataLock.EngineVersion
                      CareerId = slot
                      ConfirmedRevision = payload.Clock.Revision
                      ConfirmedState = state
                      ConfirmedDate = state.CurrentDate
                      ConfigContent = running.Content
                      ConfigHash = running.Hash
                      DataManifest = manifest dataLock
                      DataLock = dataLock
                      ResolvedDataHash = hash (Encoding.UTF8.GetBytes(JsonCodec.serialize dataLock.Snapshot))
                      ResolvedDataContent = JsonCodec.serialize dataLock.Snapshot }

                let notices = Option.toList configNotice

                match SaveEnvelope.validate envelope with
                | Error error -> Error(Corrupt(slot, error))
                | Ok() ->
                    match ModResolution.restoreDataSet dataLock with
                    | Error error -> Error(Corrupt(slot, error.Diagnostics |> List.map _.Message |> String.concat "; "))
                    | Ok resolved ->
                        match ResolvedWorldData.materialize resolved with
                        | Error error ->
                            Error(Corrupt(slot, error.Diagnostics |> List.map _.Message |> String.concat "; "))
                        | Ok _ ->
                            Ok
                                { Envelope = envelope
                                  State = state
                                  WorldClock =
                                    { payload.Clock with
                                        MatchExecutions = restoreMatchExecutions chunks }
                                  SaveSettings = payload.Settings
                                  ResolvedData = resolved
                                  RecoveredFromBackup = false
                                  Notices = notices }

    let private loadFile (onVerified: int64 -> CareerChunk[] -> unit) slot path : Result<LoadedCareer, LoadError> =
        try
            match incompatibleSchema path with
            | Some version -> raise (UnsupportedSave version)
            | None -> ()

            use db = openRead path
            let entry = db.Find<CareerSnapshot>(1)

            if isNull (box entry) then
                Error(Missing slot)
            elif entry.SchemaVersion <> CurrentSchema then
                Error(Incompatible(slot, CurrentSchema, entry.SchemaVersion))
            elif entry.SlotId <> slot || entry.SaveSequence < 1L || entry.WorldRevision < 0L then
                Error(Corrupt(slot, "Invalid snapshot identity or sequence"))
            else
                let chunks = db.Table<CareerChunk>().ToArray()

                if
                    isNull entry.Payload
                    || not (intact chunks)
                    || chunks
                       |> Array.exists (fun chunk ->
                           not (
                               [ "player:"; "club:"; "staff:"; "competition:"; "country:"; "match-execution:" ]
                               |> List.exists (fun prefix -> chunk.Key.StartsWith(prefix, StringComparison.Ordinal))
                               || chunk.Key = "datalock:snapshot"
                           ))
                    || snapshotHash entry.Payload chunks <> entry.Hash
                then
                    invalidOp "Snapshot checksum mismatch"

                onVerified entry.SaveSequence chunks
                restoreCareer slot entry.GameDate entry.WorldRevision chunks entry.Payload
        with
        | UnsupportedSave version -> Error(Incompatible(slot, CurrentSchema, version))
        | error -> Error(Corrupt(slot, error.Message))

    let private restorePrimary slot path =
        let backup = path + ".bak"
        let recovered = path + ".recovered-" + Guid.NewGuid().ToString("N")
        let sidecars = [ ""; "-wal"; "-shm"; "-journal" ]
        let moved = ResizeArray<string * string>()

        try
            do
                use db = openRead backup
                db.Backup(recovered, "main")

            // Preserve the damaged primary and its SQLite sidecars together so a stale WAL cannot
            // contaminate the restored primary.
            let damaged = path + ".corrupt-" + Guid.NewGuid().ToString("N")

            for suffix in sidecars do
                let source = path + suffix

                if File.Exists source then
                    let target = damaged + suffix
                    File.Move(source, target)
                    moved.Add(source, target)

            File.Move(recovered, path)
            Ok()
        with error ->
            if File.Exists recovered then
                try
                    File.Delete recovered
                with _ ->
                    ()

            for index = moved.Count - 1 downto 0 do
                let source, target = moved[index]

                if File.Exists target && not (File.Exists source) then
                    try
                        File.Move(target, source)
                    with _ ->
                        ()

            Error(Corrupt(slot, "Backup is valid but cannot restore the primary: " + error.Message))

    let loadEnvelope slot : Task<Result<LoadedCareer, LoadError>> =
        task {
            let path = slotPath slot

            if not (File.Exists path || File.Exists(path + ".bak")) then
                return Error(Missing slot)
            else
                let writer = gateFor slot
                let gate = writer.Semaphore
                do! gate.WaitAsync()

                try
                    let rememberPrimary sequence chunks =
                        remember
                            writer
                            path
                            sequence
                            (Dictionary(
                                chunks
                                |> Seq.map (fun (chunk: CareerChunk) -> KeyValuePair(chunk.Key, chunk.Hash))
                            ))

                    return!
                        Task.Run(fun () ->
                            let primary =
                                if File.Exists path then
                                    loadFile rememberPrimary slot path
                                else
                                    Error(Missing slot)

                            match primary with
                            | Ok result -> Ok result
                            | Error(Incompatible _ as error) -> Error error
                            | Error error ->
                                if File.Exists(path + ".bak") then
                                    match loadFile (fun _ _ -> ()) slot (path + ".bak") with
                                    | Ok result ->
                                        restorePrimary slot path
                                        |> Result.map (fun () ->
                                            { result with
                                                RecoveredFromBackup = true })
                                    | Error _ -> Error error
                                else
                                    Error error)
                finally
                    gate.Release() |> ignore
        }

    let loadEnvelopeWithManifest slot expectedManifest =
        task {
            let! result = loadEnvelope slot

            return
                match result with
                | Ok loaded when loaded.Envelope.DataManifest <> expectedManifest ->
                    Error(Corrupt(slot, "saved data manifest does not match the installed mod manifest"))
                | other -> other
        }

    let loadGameInSlot slot =
        task {
            let! result = loadEnvelope slot

            return
                result
                |> Result.map (fun career -> career.State, career.WorldClock, career.SaveSettings, career.ResolvedData)
        }

    let loadGame () = loadGameInSlot DefaultSlot

    let listSaveSlotsAsync () : Task<Result<SaveSlotInfo list, string>> =
        task {
            try
                if not (Directory.Exists(storageDirectory ())) then
                    return Ok []
                else
                    return!
                        Task.Run(fun () ->
                            Directory.EnumerateFiles(storageDirectory (), "career-*.db3*")
                            |> Seq.choose (fun path ->
                                let name = Path.GetFileName path

                                let suffix =
                                    if name.EndsWith(".db3.bak", StringComparison.Ordinal) then
                                        ".db3.bak"
                                    elif name.EndsWith(".db3", StringComparison.Ordinal) then
                                        ".db3"
                                    else
                                        ""

                                if suffix = "" then
                                    None
                                else
                                    let slot =
                                        name.Substring(
                                            "career-".Length,
                                            name.Length - "career-".Length - suffix.Length
                                        )

                                    if validSlot slot then Some slot else None)
                            |> Seq.distinct
                            |> Seq.map (fun slot ->
                                let path = slotPath slot

                                let readHeader source =
                                    match incompatibleSchema source with
                                    | Some version -> raise (UnsupportedSave version)
                                    | None -> ()

                                    use db = openRead source

                                    db.Query<CareerSlotHeader>(
                                        "SELECT SlotId, SchemaVersion, GameDate, ClubName, ManagerName, UpdatedAtUtc FROM CareerSnapshot WHERE Id = 1"
                                    )
                                    |> Seq.tryHead

                                try
                                    let entry =
                                        try
                                            readHeader path
                                        with
                                        | UnsupportedSave version -> raise (UnsupportedSave version)
                                        | _ when File.Exists(path + ".bak") -> readHeader (path + ".bak")

                                    if entry.IsNone then
                                        { SlotId = slot
                                          ClubName = None
                                          ManagerName = None
                                          GameDate = None
                                          LastWrittenUtc = File.GetLastWriteTimeUtc path
                                          Status = CorruptSlot "Snapshot metadata is missing" }
                                    else
                                        let entry = entry.Value

                                        { SlotId = slot
                                          ClubName = Some entry.ClubName
                                          ManagerName = Some entry.ManagerName
                                          GameDate = Some entry.GameDate
                                          LastWrittenUtc = entry.UpdatedAtUtc
                                          Status =
                                            if entry.SchemaVersion = CurrentSchema then
                                                CompatibleSlot
                                            else
                                                IncompatibleSlot(CurrentSchema, entry.SchemaVersion) }
                                with error ->
                                    { SlotId = slot
                                      ClubName = None
                                      ManagerName = None
                                      GameDate = None
                                      LastWrittenUtc = File.GetLastWriteTimeUtc path
                                      Status =
                                        match error with
                                        | UnsupportedSave version -> IncompatibleSlot(CurrentSchema, version)
                                        | _ -> CorruptSlot error.Message })
                            |> Seq.sortByDescending _.LastWrittenUtc
                            |> Seq.toList
                            |> Ok)
            with error ->
                return Error error.Message
        }
