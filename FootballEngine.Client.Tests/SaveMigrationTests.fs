module FootballEngine.Client.Tests.SaveMigrationTests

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

let private removeField (owner: JsonObject) (name: string) =
    if not (owner.Remove(name)) then
        failtestf "the fixture has no field '%s' to remove" name

/// Map<K, V> is an object for string keys and [key, value] pairs otherwise; the fixture must follow the codec.
let private mapValues (node: JsonNode) : JsonNode list =
    match node with
    | :? JsonObject as entries -> [ for entry in entries -> entry.Value ]
    | :? JsonArray as pairs -> [ for pair in pairs -> (pair.AsArray()).[1] ]
    | _ -> failtest "the fixture expected a map"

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

/// What schema 16 stored: the lineup sat on the club's head coach (the lowest staff id under contract there with the
/// HeadCoach role), so each club's team sheet is handed to that coach and every other coach carries none.
let private coachLineups (primary: string) : Map<int, JsonNode> =
    use db = new SQLiteConnection(primary, true)

    let nodes =
        db.Table<CareerChunk>().ToList()
        |> List.ofSeq
        |> List.map (fun chunk -> chunk.Key, JsonNode.Parse(gunzip chunk.Payload))

    let sheets =
        nodes
        |> List.choose (fun (key, node) ->
            if key.StartsWith("club:", StringComparison.Ordinal) then
                let club = node.AsObject()
                Some(club["Id"].GetValue<int>(), club["TeamSheet"])
            else
                None)
        |> Map.ofList

    nodes
    |> List.choose (fun (key, node) ->
        if key.StartsWith("staff:", StringComparison.Ordinal) then
            let staff = node.AsObject()

            let role = staff["Role"].AsObject()

            match staff["Contract"] with
            | :? JsonObject as contract when role["Case"].GetValue<string>() = "HeadCoach" ->
                Some(staff["Id"].GetValue<int>(), contract["ClubId"].GetValue<int>())
            | _ -> None
        else
            None)
    |> List.sortBy fst
    |> List.fold
        (fun (taken: Set<int>, found: Map<int, JsonNode>) (staffId, clubId) ->
            if taken.Contains clubId then
                taken, found
            else
                taken.Add clubId, found.Add(staffId, sheets[clubId]))
        (Set.empty, Map.empty)
    |> snd

/// The fixture of a released (11) or development (12, 13) save: every field added after that schema is removed. The
/// schema-11 fixture also loses the archive and retired players that schema 12 added.
let private downgradeTo (schema: int) (root: string) (slot: string) =
    let released = (schema = 11)
    let beforeAgenda = schema <= 12
    let lineups = coachLineups (Path.Combine(root, $"career-{slot}.db3"))

    rewriteSlot
        root
        slot
        schema
        (fun snapshot ->
            // Schema 17 folded the five id counters into one record and dropped the profile cache.
            if schema <= 16 then
                let snapshotObject = snapshot.AsObject()
                let current = snapshotObject["State"].AsObject()
                let ids = current["Ids"].AsObject()
                removeField current "Ids"

                for counter, name in
                    [ "Message", "NextInboxId"
                      "Negotiation", "NextNegotiationId"
                      "News", "NextNewsId"
                      "JobOffer", "NextJobOfferId"
                      "Situation", "NextSituationId" ] do
                    current[name] <- ids[counter].DeepClone()

                current["ProfileCache"] <- JsonNode.Parse "[]"

            // Schema 15 replaced the operation pipeline with the market's record of completed transfers.
            if schema <= 14 then
                let snapshotRoot = snapshot.AsObject()
                let gameState = snapshotRoot["State"].AsObject()
                let market = gameState["Market"].AsObject()
                let queues = gameState["PulseQueues"].AsObject()
                removeField market "Completed"
                market["Operations"] <- JsonNode.Parse("[]")
                market["NextOperationId"] <- JsonNode.Parse("1")

                for transfer in queues["Transfers"].AsArray() do
                    removeField (transfer.AsObject()) "Date"

            if beforeAgenda then
                let root = snapshot.AsObject()
                let clock = root["Clock"].AsObject()
                clock["Current"] <- JsonNode.Parse """{"Day":1,"Week":1,"Month":1,"Season":1}"""
                clock["PendingEvents"] <- JsonNode.Parse "[]"

                let state = root["State"].AsObject()

                for name in
                    [ "Rivalries"
                      "InternationalRecords"
                      "Situations"
                      "NextSituationId"
                      "ManagerMilestones" ] do
                    removeField state name

                if released then
                    removeField state "FormerPlayers"

                for knowledge in mapValues (state["Market"].AsObject()["Knowledge"]) do
                    removeField (knowledge.AsObject()) "Evidence")
        (fun key node ->
            // Schema 17 moved the lineup from the head coach to the club's team sheet.
            if schema <= 16 && key.StartsWith("club:", StringComparison.Ordinal) then
                removeField (node.AsObject()) "TeamSheet"

            if schema <= 16 && key.StartsWith("staff:", StringComparison.Ordinal) then
                let staff = node.AsObject()
                let attributes = staff["Attributes"].AsObject()
                let coaching = attributes["Coaching"].AsObject()

                coaching["Lineup"] <-
                    (match lineups |> Map.tryFind (staff["Id"].GetValue<int>()) with
                     | Some sheet when not (isNull sheet) -> sheet.DeepClone()
                     | _ -> null)

            // Schema 19 gave a country its flag.
            if schema <= 18 && key.StartsWith("country:", StringComparison.Ordinal) then
                let country = (node.AsObject()["Country"]).AsObject()
                removeField country "Flag"

            // Schema 18 nested a player's body state and mood; every older schema kept them flat.
            if schema <= 17 && key.StartsWith("player:", StringComparison.Ordinal) then
                let player = node.AsObject()
                let fitness = player["Fitness"].AsObject()
                let mood = player["Mood"].AsObject()

                let copyOf (value: JsonNode) =
                    if isNull value then null else value.DeepClone()

                for name in [ "Condition"; "Fatigue"; "MatchFitness"; "RecentLoad" ] do
                    player[name] <- copyOf fitness[name]

                for name in [ "Morale"; "Unrest"; "BenchWeeks"; "UnrestWeeks"; "TransferListed" ] do
                    player[name] <- copyOf mood[name]

                removeField player "Fitness"
                removeField player "Mood"

            // Schema 16 renamed a club's player list to its squad.
            if schema <= 15 && key.StartsWith("club:", StringComparison.Ordinal) then
                let club = node.AsObject()
                club["PlayerIds"] <- club["Squad"].DeepClone()
                removeField club "Squad"

            if key.StartsWith("competition:", StringComparison.Ordinal) then
                if schema <= 13 then
                    for fixture in mapValues (node.AsObject()["Fixtures"]) do
                        removeField (fixture.AsObject()) "Review"
            elif not beforeAgenda then
                ()
            elif key.StartsWith("club:", StringComparison.Ordinal) then
                let club = node.AsObject()

                for name in
                    [ "Kind"
                      "Board"
                      "ObjectiveExpectedRank"
                      "PendingPointsDeduction"
                      "LastAdministration"
                      "AcademyQuality"
                      "AcademyRevealed" ] do
                    removeField club name

                if released then
                    removeField (club["Finance"].AsObject()) "Archive"
            elif key.StartsWith("player:", StringComparison.Ordinal) then
                removeField (node.AsObject()) "History")

/// A career with non-default values in the fields that migrations must reset, so a missed reset is visible.
let private richCareer () : GameState =
    let gs = generatedWorld ()
    let clubIds = gs.Clubs.Keys |> List.ofSeq
    let first, second = clubIds[0], clubIds[1]
    let known = gs.Players |> Map.toList |> List.head |> snd

    { gs with
        Clubs =
            gs.Clubs
            |> Map.map (fun _ club ->
                { club with
                    Board = { Patience = 70; Ambition = 30 }
                    AcademyQuality = 1.2
                    AcademyRevealed = true
                    Finance =
                        { club.Finance with
                            Archive =
                                [ { Month = gs.CurrentDate
                                    Income = 100m<eur>
                                    Expenses = 40m<eur>
                                    Entries = 2 } ] } })
        Rivalries =
            Map.ofList
                [ GameState.rivalryKey first second,
                  { Clubs = (first, second)
                    Heat = 5.0
                    LastFlare = gs.CurrentDate } ]
        Market =
            { gs.Market with
                Knowledge =
                    Map.ofList
                        [ known.Id,
                          { Player = known.Id
                            CurrentSkillRange = (40, 50)
                            PotentialRange = (50, 60)
                            WageRange = (1000m<eur>, 2000m<eur>)
                            Confidence = 0.5
                            ObservedOn = gs.CurrentDate
                            Sources = []
                            ReportKey = "report-1"
                            Evidence = [ "form"; "age" ] } ] }
        Competitions =
            gs.Competitions
            |> Map.map (fun _ competition ->
                { competition with
                    Fixtures =
                        competition.Fixtures
                        |> Map.map (fun _ fixture ->
                            { fixture with
                                Review = Some(MatchReview.build (fun _ -> None) []) }) }) }

/// A match played before schema 14 keeps its record and has no review.
let private withoutReviews (state: GameState) : GameState =
    { state with
        Competitions =
            state.Competitions
            |> Map.map (fun _ competition ->
                { competition with
                    Fixtures =
                        competition.Fixtures
                        |> Map.map (fun _ fixture -> { fixture with Review = None }) }) }

let private expectedHistory (date: DateTime) (player: Player) : PlayerSpell list =
    let spell club youth =
        { Club = club
          From = date
          Until = None
          Appearances = 0
          Goals = 0
          Youth = youth
          SkillAtJoin = player.CurrentSkill }

    match player.Affiliation with
    | Contracted(club, _) -> [ spell club false ]
    | YouthProspect club -> [ spell club true ]
    | FreeAgent
    | Retired -> []

/// What a career saved at `original` must load as, written without the migration code: fields added since the
/// given schema hold their defaults and everything else is unchanged. `keepReleased` is true for schema 12.
let private expectedAfter (keepReleased: bool) (original: GameState) : GameState =
    let original = withoutReviews original

    { original with
        FormerPlayers = (if keepReleased then original.FormerPlayers else Map.empty)
        Rivalries = Map.empty
        InternationalRecords = Map.empty
        Situations = []
        ManagerMilestones = Map.empty
        Market =
            { original.Market with
                Knowledge =
                    original.Market.Knowledge
                    |> Map.map (fun _ knowledge -> { knowledge with Evidence = [] }) }
        Clubs =
            original.Clubs
            |> Map.map (fun _ club ->
                { club with
                    Kind = ClubKind.Professional
                    Board = { Patience = 50; Ambition = 50 }
                    ObjectiveExpectedRank = 0
                    PendingPointsDeduction = 0
                    LastAdministration = None
                    AcademyQuality = 1.0
                    AcademyRevealed = false
                    Finance =
                        { club.Finance with
                            Archive = (if keepReleased then club.Finance.Archive else []) } })
        Players =
            original.Players
            |> Map.map (fun _ player ->
                { player with
                    History = expectedHistory original.CurrentDate player }) }

let private loadWith (migrations: SaveMigration list) root slot =
    Db.configureStorageDirectoryForTests root

    Db.loadEnvelopeWithMigrations migrations slot
    |> Async.AwaitTask
    |> Async.RunSynchronously

let private saveLoaded root slot (loaded: Db.LoadedCareer) =
    Db.configureStorageDirectoryForTests root

    Db.saveGameInSlotAsync slot loaded.State loaded.WorldClock loaded.SaveSettings
    |> Async.AwaitTask
    |> Async.RunSynchronously

let private runningConfig (settings: SaveSettings) =
    EffectiveConfig.fromBalance (BalanceResolver.effectiveBalance (Some settings))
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
        root["ConfigHash"] <- JsonValue.Create(SaveMigrations.configHash edited)

let private releasedSchemaTests =
    testCase "a released schema 11 save loads with the later fields defaulted and saves back unchanged"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "released"
        let path = Path.Combine(root, "career-released.db3")
        let original = richCareer ()
        save root slot original (clock 1UL)
        downgradeTo 11 root slot

        let fixture = snapshotRow path
        Expect.equal fixture.SchemaVersion 11 "the fixture is a schema 11 save"
        let fixtureBytes = File.ReadAllBytes path

        match loadWith SaveMigrations.steps root slot with
        | Error error -> failtestf "the released save did not load: %A" error
        | Ok loaded ->
            Expect.equal loaded.Notices [ Db.SchemaMigrated(11, Db.CurrentSchema) ] "the migration is reported"
            Expect.equal loaded.State (expectedAfter false original) "only the new fields changed"
            Expect.equal loaded.WorldClock (clock 1UL) "the clock keeps its work and revision"
            Expect.equal loaded.Envelope.SchemaVersion Db.CurrentSchema "the career is in the current schema"
            Expect.equal (File.ReadAllBytes path) fixtureBytes "loading never writes the file"

            saveLoaded root slot loaded

            // The first save after a migration keeps the pre-migration file as its recovery copy.
            let backup = snapshotRow (path + ".bak")
            Expect.equal backup.Hash fixture.Hash "the backup holds the released bytes"
            Expect.equal backup.SchemaVersion 11 "the backup is still schema 11"

            match loadWith SaveMigrations.steps root slot with
            | Error error -> failtestf "the rewritten save did not load: %A" error
            | Ok again ->
                Expect.equal again.State loaded.State "save and load keep the migrated state"
                Expect.equal again.WorldClock loaded.WorldClock "save and load keep the clock"
                Expect.isEmpty again.Notices "the rewritten save needs no notice"
                Expect.equal (snapshotRow path).SchemaVersion Db.CurrentSchema "the primary is now current"

let private developmentSchemaTests =
    testCase "a development schema 12 save loads with only the later fields defaulted"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "development"
        let original = richCareer ()
        save root slot original (clock 1UL)
        downgradeTo 12 root slot

        match loadWith SaveMigrations.steps root slot with
        | Error error -> failtestf "the development save did not load: %A" error
        | Ok loaded ->
            Expect.equal loaded.Notices [ Db.SchemaMigrated(12, Db.CurrentSchema) ] "the migration is reported"
            Expect.equal loaded.State (expectedAfter true original) "archive and retired players are kept"

let private reviewSchemaTests =
    testCase "a schema 13 save loads with every match review empty and nothing else changed"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "before-review"
        let original = richCareer ()
        save root slot original (clock 1UL)
        downgradeTo 13 root slot

        match loadWith SaveMigrations.steps root slot with
        | Error error -> failtestf "the schema 13 save did not load: %A" error
        | Ok loaded ->
            Expect.equal loaded.Notices [ Db.SchemaMigrated(13, Db.CurrentSchema) ] "the migration is reported"
            Expect.equal loaded.State (withoutReviews original) "only the reviews are reset"

let private transferRecordSchemaTests =
    testCase "a schema 14 save loads without the operation pipeline and dates its queued transfers"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "before-completed"
        let original = richCareer ()

        let queued: CompletedTransfer =
            { Player = PlayerId 3
              From = Some(ClubId 1)
              To = ClubId 2
              Fee = 100m<eur>
              Date = original.CurrentDate }

        let withQueue =
            { original with
                PulseQueues =
                    { original.PulseQueues with
                        Transfers = [ queued ] } }

        save root slot withQueue (clock 1UL)
        downgradeTo 14 root slot

        match loadWith SaveMigrations.steps root slot with
        | Error error -> failtestf "the schema 14 save did not load: %A" error
        | Ok loaded ->
            Expect.equal loaded.Notices [ Db.SchemaMigrated(14, Db.CurrentSchema) ] "the migration is reported"
            Expect.equal loaded.State withQueue "the queued transfer takes the save's date"

let private migrationStepTests =
    testCase "each migration step is needed: without it the matching fixture is refused"
    <| fun _ ->
        for schema in [ 11; 12; 13; 14; 15; 16; 17; 18 ] do
            let root = tempRoot ()
            let slot = $"step-{schema}"
            save root slot (richCareer ()) (clock 1UL)
            downgradeTo schema root slot

            let withoutStep =
                SaveMigrations.steps |> List.filter (fun (from, _) -> from <> schema)

            match loadWith withoutStep root slot with
            | Error(Incompatible(_, expected, actual)) ->
                Expect.equal (expected, actual) (Db.CurrentSchema, schema) $"schema {schema} needs its own step"
            | other -> failtestf "schema %d loaded without its step: %A" schema other

            match loadWith SaveMigrations.steps root slot with
            | Ok _ -> ()
            | other -> failtestf "schema %d did not load with the real steps: %A" schema other

let private schema15Tests =
    testCase "a schema 15 save loads with each club's players in the squad, in the same order"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "before-squad"
        let original = richCareer ()
        save root slot original (clock 1UL)
        downgradeTo 15 root slot

        match loadWith SaveMigrations.steps root slot with
        | Error error -> failtestf "the schema 15 save did not load: %A" error
        | Ok loaded ->
            Expect.equal loaded.Notices [ Db.SchemaMigrated(15, Db.CurrentSchema) ] "the migration is reported"
            Expect.equal loaded.State original "every squad keeps its players and their order"

let private schema16Tests =
    testCase "a schema 16 save loads with each club's lineup moved from its head coach to the club"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "before-team-sheet"
        let original = richCareer ()
        save root slot original (clock 1UL)
        downgradeTo 16 root slot

        Expect.isTrue
            (original.Clubs.Values |> Seq.exists (fun club -> club.TeamSheet.IsSome))
            "the fixture holds lineups to move"

        match loadWith SaveMigrations.steps root slot with
        | Error error -> failtestf "the schema 16 save did not load: %A" error
        | Ok loaded ->
            Expect.equal loaded.Notices [ Db.SchemaMigrated(16, Db.CurrentSchema) ] "the migration is reported"
            Expect.equal loaded.State original "lineups and id counters land where the new schema keeps them"

let private schema17Tests =
    testCase "a schema 17 save loads with each player's body state and mood in their own records"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "before-player-records"
        let original = richCareer ()
        save root slot original (clock 1UL)
        downgradeTo 17 root slot

        match loadWith SaveMigrations.steps root slot with
        | Error error -> failtestf "the schema 17 save did not load: %A" error
        | Ok loaded ->
            Expect.equal loaded.Notices [ Db.SchemaMigrated(17, Db.CurrentSchema) ] "the migration is reported"
            Expect.equal loaded.State original "every player keeps his fitness, mood and history"

let private schema18Tests =
    testCase "a schema 18 save loads with its countries flagless and nothing else changed"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "before-flags"
        let original = richCareer ()
        save root slot original (clock 1UL)
        downgradeTo 18 root slot

        Expect.isTrue
            (original.Countries.Values
             |> Seq.forall (fun country -> country.Country.Flag.IsNone))
            "the fixture's countries have no flag, so the migrated default must equal them"

        match loadWith SaveMigrations.steps root slot with
        | Error error -> failtestf "the schema 18 save did not load: %A" error
        | Ok loaded ->
            Expect.equal loaded.Notices [ Db.SchemaMigrated(18, Db.CurrentSchema) ] "the migration is reported"
            Expect.equal loaded.State original "only the flag field was added"

let private nationalTeamTests =
    testCase "a migrated career has no national squads until the season roll creates them"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "national"
        save root slot (richCareer ()) (clock 1UL)
        downgradeTo 11 root slot

        match loadWith SaveMigrations.steps root slot with
        | Ok loaded ->
            Expect.isFalse
                (loaded.State.Clubs.Values |> Seq.exists Club.isNationalTeam)
                "loading creates no national team; NationalTeamGen.ensureTeams runs at the season roll"
        | other -> failtestf "the released save did not load: %A" other

let private configDriftTests =
    testCase "a balance that differs from the running engine loads on the running values and names the change"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "drift"
        let path = Path.Combine(root, "career-drift.db3")
        save root slot (richCareer ()) (clock 1UL)
        rewriteSlot root slot Db.CurrentSchema (editTrainingLeaf true) (fun _ _ -> ())

        match loadWith SaveMigrations.steps root slot with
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

            match loadWith SaveMigrations.steps root slot with
            | Ok again ->
                Expect.isEmpty again.Notices "the next save stores the running configuration"
                Expect.equal (snapshotRow path).SchemaVersion Db.CurrentSchema "the file is current"
            | other -> failtestf "the saved career did not load: %A" other

let private corruptConfigTests =
    testCase "a stored balance that does not match its own hash is corrupt"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "tampered"
        save root slot (richCareer ()) (clock 1UL)
        rewriteSlot root slot Db.CurrentSchema (editTrainingLeaf false) (fun _ _ -> ())

        match loadWith SaveMigrations.steps root slot with
        | Error(Corrupt(_, message)) ->
            Expect.stringContains message "effective configuration" "the stored balance is reported"
        | other -> failtestf "a tampered balance was accepted: %A" other

let private refusedSchemaTests =
    testCase "schemas older than 11 and newer than this build are refused and the file is not modified"
    <| fun _ ->
        for schema in [ 10; Db.CurrentSchema + 1 ] do
            let root = tempRoot ()
            let slot = $"refused-{schema}"
            let path = Path.Combine(root, $"career-{slot}.db3")
            save root slot (richCareer ()) (clock 1UL)

            for file in [ path; path + ".bak" ] do
                use db = new SQLiteConnection(file, true)

                db.Execute("UPDATE CareerSnapshot SET SchemaVersion = ? WHERE Id = 1", schema)
                |> ignore

            let before = File.ReadAllBytes path

            match loadWith SaveMigrations.steps root slot with
            | Error(Incompatible(_, expected, actual)) ->
                Expect.equal (expected, actual) (Db.CurrentSchema, schema) $"schema {schema} is refused"
            | other -> failtestf "schema %d was not refused: %A" schema other

            Expect.equal (File.ReadAllBytes path) before $"schema {schema}: loading leaves the file as it was"

let tests =
    testList
        "SaveMigrations"
        [ releasedSchemaTests
          developmentSchemaTests
          reviewSchemaTests
          transferRecordSchemaTests
          schema15Tests
          schema16Tests
          schema17Tests
          schema18Tests
          migrationStepTests
          nationalTeamTests
          configDriftTests
          corruptConfigTests
          refusedSchemaTests ]
