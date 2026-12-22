module FootballEngine.Client.Tests.SaveMigrationTests

open System
open System.IO
open System.IO.Compression
open System.Security.Cryptography
open System.Text
open System.Text.Json.Nodes
open Expecto
open FSharp.Reflection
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

/// Every object in a JSON tree, collected before any is edited.
let rec private objectsIn (node: JsonNode) : JsonObject list =
    match node with
    | :? JsonObject as owner ->
        owner
        :: [ for KeyValue(_, value) in owner do
                 if not (isNull value) then
                     yield! objectsIn value ]
    | :? JsonArray as items ->
        [ for item in items do
              if not (isNull item) then
                  yield! objectsIn item ]
    | _ -> []

/// Every club's name by id, read from the club chunks of a save file.
let private clubNamesIn (primary: string) : Map<int, string> =
    use db = new SQLiteConnection(primary, true)

    db.Table<CareerChunk>().ToList()
    |> List.ofSeq
    |> List.choose (fun chunk ->
        if chunk.Key.StartsWith("club:", StringComparison.Ordinal) then
            let club = (JsonNode.Parse(gunzip chunk.Payload)).AsObject()
            Some(club["Id"].GetValue<int>(), club["Name"].GetValue<string>())
        else
            None)
    |> Map.ofList

let private accountName (item: string) =
    match item with
    | "PlayerWages" -> "Player wage"
    | "StaffWages" -> "Staff wage"
    | "Facilities" -> "Facilities"
    | "Scouting" -> "Scouting assignment"
    | "TransferFee" -> "Transfer fee"
    | "SellOn" -> "Sell-on"
    | "Matchday" -> "Matchday"
    | "Broadcast" -> "Broadcast"
    | "Sponsorship" -> "Sponsorship"
    | "CompetitionPrize" -> "Competition prize"
    | "OwnerCapital" -> "Owner capital"
    | "Infrastructure" -> "Infrastructure"
    | other -> failtestf "unknown ledger item %s" other

/// What schema 23 stored: an inbox message as its sender, subject and body; a ledger line's cause, accounts, bills and
/// counterparties as the English names their writers used; finance events with a free-text reason. A typed message is
/// written with its case as the subject. Objects are found by shape, as the 23 -> 24 step finds them.
/// Schema 25 added the user's chronicle and marked a job offer that is a bigger club's approach.
let private asSchema24 (root: JsonNode) =
    for owner in objectsIn root do
        if owner.ContainsKey "Chronicle" && owner.ContainsKey "CurrentDate" then
            removeField owner "Chronicle"
        elif owner.ContainsKey "Approach" && owner.ContainsKey "ContractYears" then
            removeField owner "Approach"

let private asSchema23 (clubNames: Map<int, string>) (root: JsonNode) =
    asSchema24 root
    let has (names: string list) (owner: JsonObject) = names |> List.forall owner.ContainsKey

    let caseText (node: JsonNode) =
        (node.AsObject()["Case"]).GetValue<string>()

    let partyName (node: JsonNode) : JsonNode =
        if isNull node then
            null
        else
            match caseText node with
            | "Club" ->
                let fields = (node.AsObject()["Fields"]).AsArray()
                JsonValue.Create(clubNames[fields[0].GetValue<int>()])
            | "Squad" -> JsonValue.Create "squad"
            | "Staff" -> JsonValue.Create "staff"
            | "Grounds" -> JsonValue.Create "facilities"
            | "ScoutingDepartment" -> JsonValue.Create "Scouting department"
            | "Contractors" -> JsonValue.Create "Contractors"
            | "Owners" -> null
            | other -> failtestf "unknown ledger party %s" other

    for owner in objectsIn root do
        if has [ "Content"; "Category"; "IsRead" ] owner then
            let content = owner["Content"].AsObject()

            let from, subject, body =
                match caseText content with
                | "Recorded" ->
                    let fields = content["Fields"].AsArray()
                    fields[0].GetValue<string>(), fields[1].GetValue<string>(), fields[2].GetValue<string>()
                | other -> "", other, ""

            removeField owner "Content"
            owner["From"] <- JsonValue.Create from
            owner["Subject"] <- JsonValue.Create subject
            owner["Body"] <- JsonValue.Create body
        elif has [ "OperationId"; "Cause"; "Debits"; "Credits" ] owner then
            owner["Cause"] <- JsonValue.Create "recorded"
            owner["Counterparty"] <- partyName owner["Counterparty"]
        elif has [ "Account"; "Amount" ] owner then
            match owner["Account"] with
            | :? JsonObject as account when account.ContainsKey "Fields" ->
                let item = caseText ((account["Fields"]).AsArray()[0])
                account["Fields"] <- JsonArray(JsonValue.Create(accountName item))
            | _ -> ()
        elif has [ "Counterparty"; "Item"; "DueDate"; "Condition" ] owner then
            owner["Description"] <- JsonValue.Create(accountName (caseText owner["Item"]))
            removeField owner "Item"
            owner["Counterparty"] <- partyName owner["Counterparty"]
        elif has [ "Case"; "Fields" ] owner then
            let fields = owner["Fields"].AsArray()
            let text (index: int) = fields[index].GetValue<string>()

            let rewritten =
                match caseText owner with
                | "BudgetApproved" -> Some [ text 0; "Season budget" ]
                | "ObligationCreated"
                | "PaymentSettled"
                | "PaymentOverdue" -> Some [ text 0; text 1; "recorded" ]
                | _ -> None

            match rewritten with
            | Some values -> owner["Fields"] <- JsonArray([| for v in values -> JsonValue.Create v :> JsonNode |])
            | None when caseText owner = "FacilityBuilt" ->
                let facility = (caseText fields[0]).ToLowerInvariant()
                let level = fields[1].GetValue<int>()
                let op = text 2

                owner["Fields"] <-
                    JsonArray(
                        [| JsonValue.Create facility :> JsonNode
                           JsonValue.Create level
                           JsonValue.Create op |]
                    )
            | None -> ()

/// The values the 23 -> 24 step reads back: a typed message becomes the text schema 23 stored, unless a situation
/// carries it, and the owners' injection had no counterparty.
let private representableIn23 (state: GameState) : GameState =
    let decisions = state.Situations |> List.map _.MessageId |> Set.ofList

    let recorded (message: InboxMessage) =
        match message.Content with
        | InboxContent.Recorded _ -> message
        | _ when decisions.Contains message.Id ->
            { message with
                Content = InboxContent.Decision }
        | content ->
            let case, _ = FSharpValue.GetUnionFields(content, typeof<InboxContent>)

            { message with
                Content = InboxContent.Recorded("", case.Name, "") }

    let owners (party: LedgerParty option) =
        match party with
        | Some LedgerParty.Owners -> None
        | other -> other

    { state with
        Chronicle = Chronicle.empty
        JobOffers = state.JobOffers |> List.map (fun offer -> { offer with Approach = false })
        Inbox = state.Inbox |> List.map recorded
        Clubs =
            state.Clubs
            |> Map.map (fun _ club ->
                { club with
                    Finance =
                        { club.Finance with
                            Ledger =
                                club.Finance.Ledger
                                |> List.map (fun entry ->
                                    { entry with
                                        Counterparty = owners entry.Counterparty }) } }) }

/// What schema 22 stored: a club's identity was only its philosophy, with no facilities; its accounts held an empty
/// facility list and no infrastructure budget, control stage or shirt deal; contracts had no clauses, negotiations no
/// ceiling or bidding window, the market no pre-contracts and a completed transfer no route. Objects are found by
/// shape, as the 22 -> 23 step finds them.
let private asSchema22 (root: JsonNode) =
    let has (names: string list) (owner: JsonObject) = names |> List.forall owner.ContainsKey

    for owner in objectsIn root do
        if has [ "Squad"; "Finance"; "TeamSheet"; "Infrastructure" ] owner then
            let identity = owner["Identity"].AsObject()
            let philosophy = identity["Philosophy"]
            owner["Identity"] <- (if isNull philosophy then null else philosophy.DeepClone())
            removeField owner "Infrastructure"
        elif has [ "Cash"; "Ledger"; "Control" ] owner then
            for name in [ "InfrastructureBudget"; "Control"; "Sponsor" ] do
                removeField owner name

            owner["Facilities"] <- JsonNode.Parse "[]"
        elif has [ "Salary"; "ExpiryYear"; "Clauses" ] owner then
            removeField owner "Clauses"
        elif has [ "BuyerClubId"; "SellerClubId"; "MaxFee" ] owner then
            removeField owner "MaxFee"
            removeField owner "BidsClose"
        elif has [ "Completed"; "PreContracts" ] owner then
            removeField owner "PreContracts"
        elif has [ "Player"; "From"; "To"; "Route" ] owner then
            removeField owner "Route"
        elif has [ "TotalMatchesPlayed"; "MinutesPlayed" ] owner then
            removeField owner "MinutesPlayed"

/// The values the 22 -> 23 step writes for the fields schema 22 did not store: every fixture is downgraded from a
/// career in this form, so the round trip through an older schema can come back equal.
let private representableIn22 (state: GameState) : GameState =
    let infrastructure = InfrastructureConfig.defaults

    { state with
        Clubs =
            state.Clubs
            |> Map.map (fun _ club ->
                { club with
                    Identity = ClubPolicy.neutral IdentityConfig.defaults club.Identity.Philosophy
                    Infrastructure =
                        match club.Kind with
                        | ClubKind.Professional ->
                            let level =
                                Math.Clamp(
                                    club.Reputation / infrastructure.ReputationPerLevel,
                                    0,
                                    infrastructure.MaxLevel
                                )

                            { Academy = level
                              Training = level
                              Scouting = level }
                        | ClubKind.NationalTeam _ -> ClubInfrastructure.none
                    Finance =
                        { club.Finance with
                            InfrastructureBudget = Money.zero
                            Control = FinancialControl.Clear
                            Sponsor = None } })
        Players =
            state.Players
            |> Map.map (fun _ player ->
                match player.Affiliation with
                | Contracted(clubId, contract) ->
                    { player with
                        Affiliation =
                            Contracted(
                                clubId,
                                { contract with
                                    Clauses = ContractClauses.none }
                            ) }
                | _ -> player)
        PendingNegotiations =
            state.PendingNegotiations
            |> Map.map (fun _ negotiation ->
                { negotiation with
                    MaxFee = None
                    BidsClose = None })
        PlayerExperiences =
            state.PlayerExperiences
            |> Map.map (fun _ experience -> { experience with MinutesPlayed = 0 })
        Market =
            { state.Market with
                PreContracts = Map.empty } }

let private caseOf (node: JsonNode) =
    (node.AsObject()["Case"]).GetValue<string>()

/// The manager's dials; a recorded match plan has the same choices but names pressing in engine scale.
let private isInstructions (owner: JsonObject) =
    owner.ContainsKey "Movement" && owner.ContainsKey "PressingIntensity"

let private isLineup (owner: JsonObject) =
    owner.ContainsKey "Philosophy"
    && owner.ContainsKey "Formation"
    && owner.ContainsKey "Slots"

/// What schema 19 stored: a marking dial instead of a marking choice, no movement choice, a lineup labelled with one of
/// five tactics the match never read, and recorded match plans with neither choice. The dial levels are the ones the
/// migration reads back to each choice.
let private tacticsAsSchema19 (root: JsonNode) =
    for owner in objectsIn root do
        if isInstructions owner then
            let level =
                match caseOf owner["Marking"] with
                | "Zonal" -> 1
                | "ManToMan" -> 3
                | _ -> 2

            removeField owner "Marking"
            removeField owner "Movement"
            owner["DefensiveShape"] <- JsonValue.Create level

        if isLineup owner then
            let tactics =
                match caseOf (owner["Philosophy"]) with
                | "Pressing" -> "Pressing"
                | "Counter" -> "Counter"
                | "Fortress" -> "Defensive"
                | _ -> "Balanced"

            removeField owner "Philosophy"
            owner["Tactics"] <- JsonNode.Parse $"""{{"Case":"{tactics}"}}"""

        if owner.ContainsKey "PressIntensity" && owner.ContainsKey "PressTriggerZone" then
            removeField owner "Marking"
            removeField owner "Movement"

        if owner.ContainsKey "ScheduledDate" && owner.ContainsKey "Plans" then
            removeField owner "Plans"

/// A schema 19 file cannot hold the long-ball or fluid philosophies or free movement, which did not exist yet; a
/// fixture saved through it keeps only what it could express, so the migrated state is compared against this.
let private representableIn19 (state: GameState) : GameState =
    let root = JsonNode.Parse(JsonCodec.serialize state)

    for owner in objectsIn root do
        if isInstructions owner then
            owner["Movement"] <- JsonNode.Parse(JsonCodec.serialize Movement.Fixed)

        // Nor the plans a match was played with.
        if owner.ContainsKey "ScheduledDate" && owner.ContainsKey "Plans" then
            owner["Plans"] <- null

        if isLineup owner then
            match caseOf (owner["Philosophy"]) with
            | "Direct"
            | "Fluid" -> owner["Philosophy"] <- JsonNode.Parse(JsonCodec.serialize Philosophy.Possession)
            | _ -> ()

    let state = JsonCodec.deserialize<GameState> (root.ToJsonString())

    // Nor a country's culture or a club's identity: the world it saved was neutral.
    { state with
        Countries =
            state.Countries
            |> Map.map (fun _ country ->
                { country with
                    Culture = PlayingCulture.neutral
                    Clubs = country.Clubs |> List.map (fun entry -> { entry with Identity = None }) })
        Clubs =
            state.Clubs
            |> Map.map (fun _ club ->
                { club with
                    Identity = { club.Identity with Philosophy = None } }) }

/// The fixture of a released (11) or development (12, 13) save: every field added after that schema is removed. The
/// schema-11 fixture also loses the archive and retired players that schema 12 added.
let private downgradeTo (schema: int) (root: string) (slot: string) =
    let released = (schema = 11)
    let beforeAgenda = schema <= 12
    let lineups = coachLineups (Path.Combine(root, $"career-{slot}.db3"))
    let clubNames = clubNamesIn (Path.Combine(root, $"career-{slot}.db3"))

    rewriteSlot
        root
        slot
        schema
        (fun snapshot ->
            if schema <= 23 then
                asSchema23 clubNames snapshot

            if schema <= 22 then
                asSchema22 snapshot

            if schema <= 19 then
                tacticsAsSchema19 snapshot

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
            if schema <= 23 then
                asSchema23 clubNames node

            // Runs first: the steps below remove the schema 22 identity, not the record that replaced it.
            if schema <= 22 then
                asSchema22 node

            // Schema 21 added RecentEvents to PlayerMood for traceable morale history.
            if schema <= 20 && key.StartsWith("player:", StringComparison.Ordinal) then
                let playerObj = node.AsObject()
                let mood = playerObj["Mood"].AsObject()
                removeField mood "RecentEvents"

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

            // Schema 20 made marking a choice and named the lineup's philosophy; runs after the staff lineup above.
            if schema <= 19 then
                tacticsAsSchema19 node

                if key.StartsWith("country:", StringComparison.Ordinal) then
                    let country = node.AsObject()
                    removeField country "Culture"

                    for entry in country["Clubs"].AsArray() do
                        removeField (entry.AsObject()) "Identity"

                if key.StartsWith("club:", StringComparison.Ordinal) then
                    removeField (node.AsObject()) "Identity"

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
    let gs = representableIn23 (representableIn22 (generatedWorld ()))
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
                    Stadium = Stadium.forCapacity 1 12000
                    StadiumProject = None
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
        Chronicle = Chronicle.empty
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
                    Stadium = Stadium.forCapacity 1 12000
                    StadiumProject = None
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
        let original = representableIn19 (richCareer ())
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
        let original = representableIn19 (richCareer ())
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
        let original = representableIn19 (richCareer ())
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
        let original = representableIn19 (richCareer ())

        let queued: CompletedTransfer =
            { Player = PlayerId 3
              From = Some(ClubId 1)
              To = ClubId 2
              Fee = 100m<eur>
              Date = original.CurrentDate
              Route = TransferPath.Negotiated }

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
        for schema in [ 11; 12; 13; 14; 15; 16; 17; 18; 23 ] do
            let root = tempRoot ()
            let slot = $"step-{schema}"
            save root slot (representableIn19 (richCareer ())) (clock 1UL)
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
        let original = representableIn19 (richCareer ())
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
        let original = representableIn19 (richCareer ())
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
        let original = representableIn19 (richCareer ())
        save root slot original (clock 1UL)
        downgradeTo 17 root slot

        match loadWith SaveMigrations.steps root slot with
        | Error error -> failtestf "the schema 17 save did not load: %A" error
        | Ok loaded ->
            Expect.equal loaded.Notices [ Db.SchemaMigrated(17, Db.CurrentSchema) ] "the migration is reported"
            Expect.equal loaded.State original "every player keeps his fitness, mood and history"

let private schema19Tests =
    let withSheets (state: GameState) =
        let picks =
            [ Philosophy.Fortress, Marking.ManToMan
              Philosophy.Pressing, Marking.Zonal
              Philosophy.Counter, Marking.Mixed ]

        let sheeted =
            state.Clubs
            |> Map.toList
            |> List.filter (fun (_, club) -> club.TeamSheet.IsSome)
            |> List.truncate picks.Length

        if sheeted.Length < picks.Length then
            failtest "the fixture needs three clubs with a team sheet"

        List.zip sheeted picks
        |> List.fold
            (fun (gs: GameState) ((id, club), (philosophy, marking)) ->
                let sheet = club.TeamSheet.Value

                let edited =
                    { sheet with
                        Philosophy = philosophy
                        Instructions =
                            { Philosophy.instructions philosophy with
                                Marking = marking
                                Movement = Movement.Fixed } }

                { gs with
                    Clubs = gs.Clubs.Add(id, { club with TeamSheet = Some edited }) })
            state

    testList
        "schema 19"
        [ testCase "a schema 19 save loads with each lineup's tactic named as a philosophy and its marking as a choice"
          <| fun _ ->
              let root = tempRoot ()
              let slot = "before-philosophy"
              let original = representableIn19 (richCareer ()) |> withSheets
              save root slot original (clock 1UL)
              downgradeTo 19 root slot

              match loadWith SaveMigrations.steps root slot with
              | Error error -> failtestf "the schema 19 save did not load: %A" error
              | Ok loaded ->
                  Expect.equal loaded.Notices [ Db.SchemaMigrated(19, Db.CurrentSchema) ] "the migration is reported"
                  Expect.equal loaded.State original "each lineup keeps its philosophy, marking and instructions"

          testCase "a schema 19 lineup that stated no instructions loads playing the neutral defaults"
          <| fun _ ->
              let root = tempRoot ()
              let slot = "no-instructions"
              let original = representableIn19 (richCareer ()) |> withSheets

              let clubId, _ =
                  original.Clubs
                  |> Map.toList
                  |> List.find (fun (_, club) -> club.TeamSheet.IsSome)

              save root slot original (clock 1UL)
              downgradeTo 19 root slot

              rewriteSlot root slot 19 ignore (fun key node ->
                  let club = node.AsObject()

                  if
                      key.StartsWith("club:", StringComparison.Ordinal)
                      && club["Id"].GetValue<int>() = int clubId
                  then
                      club["TeamSheet"].AsObject()["Instructions"] <- null)

              match loadWith SaveMigrations.steps root slot with
              | Error error -> failtestf "the schema 19 save did not load: %A" error
              | Ok loaded ->
                  let sheet = loaded.State.Clubs[clubId].TeamSheet.Value

                  Expect.equal
                      sheet.Instructions
                      TacticalInstructions.defaultInstructions
                      "a lineup without instructions played the defaults"

          testCase "a schema 19 recorded match loads with the zonal marking and fixed places it was played with"
          <| fun _ ->
              let root = tempRoot ()
              let slot = "recorded-match"
              let state = representableIn19 (richCareer ())

              let matchId, fixture =
                  state.Competitions
                  |> Map.toSeq
                  |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
                  |> Seq.find (fun (_, fixture) -> MatchFixture.involves state.UserClubId fixture)

              let job =
                  WorldRunner.prepareUserMatchJobWithBalance
                      BalanceConfig.defaultConfig
                      (WorldClockOps.init ())
                      { state with
                          CurrentDate = fixture.ScheduledDate }
                      matchId
                  |> function
                      | Ok job -> job
                      | Error error -> failtest error

              let playedWith (club: ClubRef) =
                  { club with
                      BaseTactics =
                          { club.BaseTactics with
                              Marking = Marking.Zonal
                              Movement = Movement.Fixed } }

              let input =
                  { job.Input with
                      Context =
                          { job.Input.Context with
                              HomeClub = playedWith job.Input.Context.HomeClub
                              AwayClub = playedWith job.Input.Context.AwayClub } }

              let command =
                  { EffectiveTick = 80<subtick>
                    Sequence = 0UL
                    Revision = input.EffectiveConfig.Revision
                    Manager = input.Context.HomeClub.Id
                    Action =
                      ChangeTactics
                          { input.Context.HomeClub.BaseTactics with
                              Tempo = 0.8f } }

              let worldClock =
                  { WorldClockOps.init () with
                      MatchExecutions = Map.ofList [ matchId, (input, [ command ]) ] }

              save root slot state worldClock
              downgradeTo 19 root slot

              match loadWith SaveMigrations.steps root slot with
              | Error error -> failtestf "the schema 19 save did not load: %A" error
              | Ok loaded ->
                  Expect.equal loaded.WorldClock.MatchExecutions worldClock.MatchExecutions "the recording is intact" ]

let private schema18Tests =
    testCase "a schema 18 save loads with its countries flagless and nothing else changed"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "before-flags"
        let original = representableIn19 (richCareer ())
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
        save root slot (representableIn19 (richCareer ())) (clock 1UL)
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

/// Schema 22 gave every player a look and every kit a trim. A schema 21 save holds neither; loading it must derive the
/// same look a new world gives that player and the trim a kit without one wears, so nothing else changes.
let private lookSchemaTests =
    testCase "a schema 21 save loads with each player's look derived from his id and body and each kit trimmed"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "before-looks"
        let career = richCareer ()
        let clubId = career.Clubs.Keys |> Seq.head

        let kit =
            { Primary = "#FFFFFF"
              Secondary = "#E2353B"
              Trim = "#E2353B"
              Pattern = Sash }

        let original =
            { career with
                Clubs =
                    career.Clubs
                    |> Map.change clubId (Option.map (fun club -> { club with Kit = Some kit })) }

        save root slot original (clock 1UL)
        let clubNames = clubNamesIn (Path.Combine(root, $"career-{slot}.db3"))
        let mutable looks, trims = 0, 0

        let strip (node: JsonNode) =
            asSchema23 clubNames node
            asSchema22 node

            for owner in objectsIn node do
                if owner.ContainsKey "Look" && owner.ContainsKey "Physical" then
                    removeField owner "Look"
                    looks <- looks + 1

                if owner.ContainsKey "Trim" && owner.ContainsKey "Pattern" then
                    removeField owner "Trim"
                    trims <- trims + 1

        rewriteSlot root slot 21 strip (fun _ node -> strip node)
        Expect.isGreaterThan looks 0 "the fixture lost its players' looks"
        Expect.isGreaterThan trims 0 "the fixture lost its kit trim"

        match loadWith SaveMigrations.steps root slot with
        | Error error -> failtestf "the schema 21 save did not load: %A" error
        | Ok loaded ->
            Expect.equal loaded.Notices [ Db.SchemaMigrated(21, Db.CurrentSchema) ] "the migration is reported"
            Expect.equal loaded.State.Clubs[clubId].Kit (Some kit) "a white shirt takes its dark second colour as trim"

            Expect.equal loaded.State original "every generated player gets back exactly the look a new world gives him"

/// Schema 24 stopped storing words. A schema 23 save holds its messages and its books as English text; loading it must
/// keep every message (a situation's as a decision, any other as the text it was written with) and read each ledger
/// line's cause, accounts and counterparty back as the types a new career would post.
let private typedTextSchemaTests =
    testCase "a schema 23 save loads with its messages kept and its books read back as types"
    <| fun _ ->
        let root = tempRoot ()
        let slot = "before-typed-text"
        let career = richCareer ()
        let clubIds = career.Clubs.Keys |> List.ofSeq
        let home, rival = clubIds[0], clubIds[1]
        let date = career.CurrentDate
        let fee = 2_500_000m<eur>

        let bills =
            { Id = "wages:1"
              Counterparty = LedgerParty.Squad
              Item = LedgerItem.PlayerWages
              DueDate = date
              Amount = 40_000m<eur>
              Currency = EUR
              Condition = "Active player contract"
              State = ObligationCommitted
              AccruedAmount = Money.zero
              PaidAmount = Money.zero }

        let books =
            career.Clubs[home].Finance
            |> Finance.recordRevenue
                date
                "transfer-receipt:sale"
                (LedgerCause.Received LedgerItem.TransferFee)
                LedgerItem.TransferFee
                fee
                (Some(LedgerParty.Club rival))
            |> Result.bind (
                Finance.recordRevenue
                    date
                    "broadcast:1"
                    (LedgerCause.Received LedgerItem.Broadcast)
                    LedgerItem.Broadcast
                    90_000m<eur>
                    None
            )
            |> Result.bind (
                Finance.commitObligation date "wages-accrual:wages:1" (LedgerCause.Accrued LedgerItem.PlayerWages) bills
            )
            |> Result.bind (
                Finance.settleObligation
                    date
                    "wages-payment:wages:1"
                    (LedgerCause.Paid LedgerItem.PlayerWages)
                    "wages:1"
            )
            |> Result.map (fun finance ->
                { finance with
                    Events =
                        FacilityBuilt(Facility.Training, 3, "facility:1:training:3:20260801")
                        :: finance.Events })
            |> Result.defaultWith failtest

        let withBooks =
            { career with
                Clubs =
                    career.Clubs
                    |> Map.add
                        home
                        { career.Clubs[home] with
                            Finance = books } }

        let request =
            Inbox.create
                date
                (InboxContent.TransferRequest(withBooks.Players |> Map.toList |> List.head |> fst))
                InboxMessageCategory.Transfer
                false

        let _, withMail = GameState.postInboxMessage request withBooks
        let original = representableIn23 withMail
        save root slot withMail (clock 1UL)
        downgradeTo 23 root slot

        match loadWith SaveMigrations.steps root slot with
        | Error error -> failtestf "the schema 23 save did not load: %A" error
        | Ok loaded ->
            Expect.equal loaded.Notices [ Db.SchemaMigrated(23, Db.CurrentSchema) ] "the migration is reported"

            let ledger = loaded.State.Clubs[home].Finance.Ledger

            Expect.exists
                ledger
                (fun entry ->
                    entry.Cause = LedgerCause.Received LedgerItem.TransferFee
                    && entry.Counterparty = Some(LedgerParty.Club rival))
                "the sale names its cause and the buying club"

            Expect.exists
                ledger
                (fun entry ->
                    entry.Cause = LedgerCause.Paid LedgerItem.PlayerWages
                    && entry.Counterparty = Some LedgerParty.Squad)
                "the wage bill reads back from its operation"

            Expect.equal loaded.State original "only what schema 23 could not hold changed"

let tests =
    testList
        "SaveMigrations"
        [ lookSchemaTests
          typedTextSchemaTests
          releasedSchemaTests
          developmentSchemaTests
          reviewSchemaTests
          transferRecordSchemaTests
          schema15Tests
          schema16Tests
          schema17Tests
          schema18Tests
          schema19Tests
          migrationStepTests
          nationalTeamTests
          configDriftTests
          corruptConfigTests
          refusedSchemaTests ]
