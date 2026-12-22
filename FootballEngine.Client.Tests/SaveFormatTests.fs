module FootballEngine.Client.Tests.SaveFormatTests

open System
open System.IO
open System.IO.Compression
open System.Security.Cryptography
open System.Text
open System.Text.Json.Nodes
open Expecto
open SQLite
open FootballEngine
open FootballEngine.Database
open FootballEngine.Domain
open FootballEngine.Settings
open FootballEngine.World
open FootballEngine.Core.Match
open FootballEngine.Client.Tests.PersistenceTests

let private gzip (text: string) =
    use output = new MemoryStream()

    do
        use zip = new GZipStream(output, CompressionLevel.Fastest, true)
        let bytes = Encoding.UTF8.GetBytes text
        zip.Write(bytes, 0, bytes.Length)

    output.ToArray()

let private gunzip (bytes: byte[]) =
    use input = new MemoryStream(bytes)
    use zip = new GZipStream(input, CompressionMode.Decompress)
    use reader = new StreamReader(zip)
    reader.ReadToEnd()

let private hashOf (bytes: byte[]) =
    Convert.ToHexString(SHA256.HashData bytes).ToLowerInvariant()

/// The snapshot digest exactly as the repository writes it: payload hash, then sorted chunk keys and hashes.
let private digestOf (payload: byte[]) (chunks: CareerChunk list) =
    chunks
    |> List.sortBy _.Key
    |> List.fold (fun current chunk -> current + "|" + chunk.Key + ":" + chunk.Hash) (hashOf payload)
    |> sha256

/// Rewrites one database file: `editSnapshot` sees the payload JSON, `editChunk` each chunk's JSON. Every hash is
/// recomputed, so the file is a valid save of `schema`, not a damaged one.
let private rewriteFile
    (schema: int)
    (editSnapshot: JsonNode -> unit)
    (editChunk: string -> JsonNode -> unit)
    (path: string)
    =
    use db = new SQLiteConnection(path, true)
    let entry = db.Find<CareerSnapshot>(1)
    let snapshot = JsonNode.Parse(gunzip entry.Payload)
    editSnapshot snapshot

    let chunks =
        db.Table<CareerChunk>().ToList()
        |> List.ofSeq
        |> List.map (fun chunk ->
            let node = JsonNode.Parse(gunzip chunk.Payload)
            editChunk chunk.Key node
            let bytes = gzip (node.ToJsonString())

            { chunk with
                Payload = bytes
                Hash = hashOf bytes })

    let payload = gzip (snapshot.ToJsonString())

    for chunk in chunks do
        db.Execute("UPDATE CareerChunk SET Payload = ?, Hash = ? WHERE Key = ?", chunk.Payload, chunk.Hash, chunk.Key)
        |> ignore

    db.Execute(
        "UPDATE CareerSnapshot SET SchemaVersion = ?, Payload = ?, Hash = ? WHERE Id = 1",
        schema,
        payload,
        digestOf payload chunks
    )
    |> ignore

/// The primary and its backup are rewritten alike, so the primary is the one that loads.
let private rewriteSlot root slot schema editSnapshot editChunk =
    let path = Path.Combine(root, $"career-{slot}.db3")

    for file in [ path; path + ".bak" ] do
        rewriteFile schema editSnapshot editChunk file

let private snapshotRow (path: string) =
    use db = new SQLiteConnection(path, true)
    db.Find<CareerSnapshot>(1)

let private loadFrom root slot =
    Db.configureStorageDirectoryForTests root
    Db.loadEnvelope slot |> Async.AwaitTask |> Async.RunSynchronously

let private saveLoaded root slot (loaded: Db.LoadedCareer) =
    Db.configureStorageDirectoryForTests root

    Db.saveGameInSlotAsync slot loaded.State loaded.WorldClock loaded.SaveSettings
    |> Async.AwaitTask
    |> Async.RunSynchronously

let private runningConfig (settings: SaveSettings) =
    EffectiveConfig.fromBalance (CareerBalance.forSave (Some settings))
    |> function
        | Ok config -> config
        | Error error -> failtestf "the running configuration is invalid: %A" error

/// Changes one leaf of the stored balance. With `rehash` the stored hash follows the new content, which is what an
/// engine that really derived that balance would have written; without it the hash is stale.
let private editTrainingLeaf (rehash: bool) (snapshot: JsonNode) =
    let root = snapshot.AsObject()
    let configText = root["ConfigContent"].GetValue<string>()
    let content = JsonNode.Parse configText
    let training = content.AsObject()["training"]
    let leaf = JsonValue.Create(0.987654)
    training.AsObject()["youngGapGrowth"] <- leaf
    let edited = content.ToJsonString()
    root["ConfigContent"] <- JsonValue.Create(edited)

    if rehash then
        root["ConfigHash"] <- JsonValue.Create(SaveFormat.configHash edited)

let private configDriftTests =
    testCase "a balance that differs from the running engine loads on the running values and names the change"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "drift"
        let path = Path.Combine(root, "career-drift.db3")
        save root slot (generatedWorld ()) (clock 1UL)
        rewriteSlot root slot Db.CurrentSchema (editTrainingLeaf true) (fun _ _ -> ())

        match loadFrom root slot with
        | Error error -> failtestf "a changed balance made the career unloadable: %A" error
        | Ok loaded ->
            let running = runningConfig loaded.SaveSettings

            match loaded.Notices with
            | [ Db.ConfigChanged(savedHash, currentHash, paths) ] ->
                Expect.notEqual savedHash currentHash "the saved and running balances differ"
                Expect.equal currentHash running.Hash "the notice carries the running hash"
                Expect.contains paths "training.youngGapGrowth" "the edited setting is named"
            | other -> failtestf "expected one config notice: %A" other

            Expect.equal loaded.Envelope.ConfigHash running.Hash "the career runs on the running configuration"
            Expect.equal loaded.Envelope.ConfigContent running.Content "the running content is kept in the envelope"

            saveLoaded root slot loaded

            match loadFrom root slot with
            | Ok again ->
                Expect.isEmpty again.Notices "the next save stores the running configuration"
                Expect.equal (snapshotRow path).SchemaVersion Db.CurrentSchema "the file is current"
            | other -> failtestf "the saved career did not load: %A" other

let private corruptConfigTests =
    testCase "a stored balance that does not match its own hash is corrupt"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "tampered"
        save root slot (generatedWorld ()) (clock 1UL)
        rewriteSlot root slot Db.CurrentSchema (editTrainingLeaf false) (fun _ _ -> ())

        match loadFrom root slot with
        | Error(Corrupt(_, message)) ->
            Expect.stringContains message "effective configuration" "the stored balance is reported"
        | other -> failtestf "a tampered balance was accepted: %A" other

let private refusedSchemaTests =
    testCase "any schema but this build's is refused and the file is not modified"
    <| fun _ ->
        for schema in [ 11; Db.CurrentSchema - 1; Db.CurrentSchema + 1 ] do
            let root = tempRoot ()
            let slot = $"refused-{schema}"
            let path = Path.Combine(root, $"career-{slot}.db3")
            save root slot (generatedWorld ()) (clock 1UL)

            for file in [ path; path + ".bak" ] do
                use db = new SQLiteConnection(file, true)

                db.Execute("UPDATE CareerSnapshot SET SchemaVersion = ? WHERE Id = 1", schema)
                |> ignore

            let before = File.ReadAllBytes path

            match loadFrom root slot with
            | Error(Incompatible(_, expected, actual)) ->
                Expect.equal (expected, actual) (Db.CurrentSchema, schema) $"schema {schema} is refused"
            | other -> failtestf "schema %d was not refused: %A" schema other

            Expect.equal (File.ReadAllBytes path) before $"schema {schema}: loading leaves the file as it was"

/// A save trusts the hashes it checked before, so a file changed by anything else must be checked again.
let private foreignChangeTests =
    testCase "a career damaged on disk between two saves is found by the next save, not written over"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "touched"
        let path = Path.Combine(root, $"career-{slot}.db3")
        let career = generatedWorld ()
        save root slot career (clock 1UL)
        save root slot career (clock 2UL)

        do
            use db = new SQLiteConnection(path, true)

            db.Execute("UPDATE CareerChunk SET Payload = X'00' WHERE Key = (SELECT MIN(Key) FROM CareerChunk)")
            |> ignore

        let damaged = File.ReadAllBytes path

        Expect.throws
            (fun () -> save root slot career (clock 3UL))
            "the save refuses to build on chunks that no longer match"

        Expect.equal (File.ReadAllBytes path) damaged "the damaged file is kept for diagnosis"

/// Skipping several days queues a save per day. Whatever is skipped, the last day must be on disk and every command
/// must report only once it is.
let private queuedSavesTests =
    testCase "saves queued faster than the disk writes end with the last one stored and every command finished"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "queued"
        let career = generatedWorld ()
        Db.configureStorageDirectoryForTests root

        let day index =
            { career with
                CurrentDate = career.CurrentDate.AddDays(float index) }

        [ for index in 1..12 -> Db.saveGameInSlotAsync slot (day index) (clock (uint64 index)) saveSettings ]
        |> List.map (fun pending -> pending :> Threading.Tasks.Task)
        |> Threading.Tasks.Task.WhenAll
        |> Async.AwaitTask
        |> Async.RunSynchronously

        match loadFrom root slot with
        | Ok loaded -> Expect.equal loaded.State (day 12) "the last queued day is the career"
        | Error error -> failtestf "the queued career did not load: %A" error

        let written = (snapshotRow (Path.Combine(root, $"career-{slot}.db3"))).SaveSequence
        Expect.isLessThan written 12L "days a later save already covers are not written one by one"

let tests =
    testList
        "SaveFormat"
        [ configDriftTests
          corruptConfigTests
          refusedSchemaTests
          foreignChangeTests
          queuedSavesTests ]
