namespace FootballEngine.Database

open FootballEngine

open System
open System.Security.Cryptography
open System.Collections.Generic
open System.Text
open System.Text.Json.Nodes
open FsToolkit.ErrorHandling
open FootballEngine.Domain

/// One stored career before typed decoding: the snapshot payload and every chunk as JSON trees, keyed as CareerChunk.
/// Migrations edit these trees in place and return the same record.
type SavePayloadJson =
    { Snapshot: JsonNode
      Chunks: Map<string, JsonNode> }

/// A schema step: `fst` is the schema it reads and the step leaves the JSON in the schema `fst + 1`.
type SaveMigration = int * (SavePayloadJson -> Result<SavePayloadJson, string>)

/// Save format migrations. Field names are the PascalCase names the snapshot codec writes.
module SaveMigrations =

    /// The schema this build writes. 11 is the released format, 12+ the development formats.
    [<Literal>]
    let CurrentSchema = 25

    let private attempt (f: unit -> 'T) : Result<'T, string> =
        try
            Ok(f ())
        with error ->
            Error error.Message

    let private collect (items: Result<'T, string> list) : Result<'T list, string> =
        List.foldBack
            (fun item rest ->
                match item, rest with
                | Ok value, Ok values -> Ok(value :: values)
                | Error error, _ -> Error error
                | _, Error error -> Error error)
            items
            (Ok [])

    /// Values are written with the same codec a new career uses, so a migrated field is exactly a fresh one.
    let private toNode<'T> (value: 'T) : JsonNode =
        JsonNode.Parse(JsonCodec.serialize value)

    let private tryProperty (owner: JsonObject) (name: string) : JsonNode option =
        let mutable node: JsonNode = null

        if owner.TryGetPropertyValue(name, &node) then
            Some node
        else
            None

    let private objectOf (name: string) (node: JsonNode) : Result<JsonObject, string> =
        match node with
        | :? JsonObject as owner -> Ok owner
        | _ -> Error $"{name} is not a JSON object"

    let private child (owner: JsonObject) (name: string) : Result<JsonObject, string> =
        match tryProperty owner name with
        | Some node -> objectOf name node
        | None -> Error $"missing object '{name}'"

    let private field (owner: JsonObject) (name: string) : Result<JsonNode, string> =
        match tryProperty owner name with
        | Some node -> Ok node
        | None -> Error $"missing field '{name}'"

    // Refusing to overwrite is what keeps a migration from running twice over the same field.
    let private addField (owner: JsonObject) (name: string) (value: JsonNode) : Result<unit, string> =
        if owner.ContainsKey(name) then
            Error $"field '{name}' already exists, so the save is not in the schema its version claims"
        else
            owner.Add(name, value)
            Ok()

    let private removeField (owner: JsonObject) (name: string) : Result<unit, string> =
        if owner.Remove(name) then
            Ok()
        else
            Error $"missing field '{name}'"

    let private editChunks
        (prefix: string)
        (edit: string -> JsonObject -> Result<unit, string>)
        (save: SavePayloadJson)
        : Result<SavePayloadJson, string> =
        save.Chunks
        |> Map.toList
        |> List.filter (fun (key, _) -> key.StartsWith(prefix + ":", StringComparison.Ordinal))
        |> List.fold
            (fun outcome (key, node) -> outcome |> Result.bind (fun () -> objectOf key node |> Result.bind (edit key)))
            (Ok())
        |> Result.map (fun () -> save)

    /// A map is stored as a JSON object when its keys are strings and as [key, value] pairs otherwise.
    let private mapValues (name: string) (node: JsonNode) : Result<JsonNode list, string> =
        match node with
        | :? JsonObject as entries -> Ok [ for entry in entries -> entry.Value ]
        | :? JsonArray as pairs ->
            [ for pair in pairs ->
                  match pair with
                  | :? JsonArray as keyed when keyed.Count = 2 -> Ok(keyed[1])
                  | _ -> Error $"{name} has an entry that is not a [key, value] pair" ]
            |> collect
        | _ -> Error $"{name} is not a map"

    // Schema 11 -> 12: the population unit (c7e4926). Archived finance months (c5a8d77) and retired players (c7e4926).
    let private migrate11To12 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        result {
            let! root = objectOf "snapshot" save.Snapshot
            let! state = child root "State"
            do! addField state "FormerPlayers" (toNode (Map.empty<PlayerId, FormerPlayer>))

            return!
                save
                |> editChunks "club" (fun _ club ->
                    result {
                        let! finance = child club "Finance"
                        return! addField finance "Archive" (toNode (List.empty<FinanceMonth>))
                    })
        }

    let private addClubFields (club: JsonObject) : Result<unit, string> =
        result {
            // Ordinary clubs of a released save: the professional kind, neutral board, no pending administration,
            // and an ordinary academy the user already knows about (62fa860, a3f8338, 23f9b33).
            do! addField club "Kind" (toNode ClubKind.Professional)
            do! addField club "Board" (toNode ({ Patience = 50; Ambition = 50 }: BoardProfile))
            do! addField club "ObjectiveExpectedRank" (toNode 0)
            do! addField club "PendingPointsDeduction" (toNode 0)
            do! addField club "LastAdministration" (toNode (None: DateTime option))
            do! addField club "AcademyQuality" (toNode 1.0)
            do! addField club "AcademyRevealed" (toNode false)
        }

    // A player's history starts with the club he is at, as if his move had been recorded (f1d2eac). Free agents and
    // retired players have no club, so they start with no history.
    let private addPlayerHistory (date: DateTime) (player: JsonObject) : Result<unit, string> =
        result {
            // Read only the two fields the history needs: the typed Player no longer matches a schema 12 chunk.
            let! skill =
                field player "CurrentSkill"
                |> Result.bind (fun node -> attempt (fun () -> node.GetValue<int>()))

            let! affiliationNode = field player "Affiliation"

            let openSpell (club: ClubId) (youth: bool) : PlayerSpell =
                { Club = club
                  From = date
                  Until = None
                  Appearances = 0
                  Goals = 0
                  Youth = youth
                  SkillAtJoin = skill }

            // Only the case and the club are read: the contract inside a Contracted case is in this save's schema, which
            // the typed contract of the current schema no longer matches.
            let! spells =
                attempt (fun () ->
                    match affiliationNode with
                    | :? JsonObject as owner ->
                        let club () =
                            JsonCodec.deserialize<ClubId> ((owner["Fields"].AsArray()[0]).ToJsonString())

                        match owner["Case"].GetValue<string>() with
                        | "Contracted" -> [ openSpell (club ()) false ]
                        | "YouthProspect" -> [ openSpell (club ()) true ]
                        | _ -> []
                    | _ -> [])

            return! addField player "History" (toNode spells)
        }

    // Schema 12 -> 13: the agenda clock (ab45b72), board and expectations (62fa860), rivalries (f1d2eac),
    // national teams (a3f8338), situations and manager growth (23f9b33), and scouting evidence (60b2c8f).
    let private migrate12To13 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        result {
            let! root = objectOf "snapshot" save.Snapshot
            let! clock = child root "Clock"
            do! removeField clock "Current"
            do! removeField clock "PendingEvents"

            let! state = child root "State"
            let! dateNode = field state "CurrentDate"
            let! date = attempt (fun () -> JsonCodec.deserialize<DateTime> (dateNode.ToJsonString()))

            do! addField state "Rivalries" (toNode (Map.empty<int64, Rivalry>))
            do! addField state "InternationalRecords" (toNode (Map.empty<PlayerId, InternationalRecord>))
            do! addField state "Situations" (toNode (List.empty<Situation>))
            do! addField state "NextSituationId" (toNode 1)
            do! addField state "ManagerMilestones" (toNode (Map.empty<ManagerAbility, int>))

            let! market = child state "Market"
            let! knowledgeNode = field market "Knowledge"
            let! knowledge = mapValues "Knowledge" knowledgeNode

            do!
                knowledge
                |> List.map (fun entry ->
                    objectOf "PlayerKnowledge" entry
                    |> Result.bind (fun record -> addField record "Evidence" (toNode (List.empty<string>))))
                |> collect
                |> Result.map ignore

            let! withClubs = save |> editChunks "club" (fun _ club -> addClubFields club)

            return! withClubs |> editChunks "player" (fun _ player -> addPlayerHistory date player)
        }

    // Schema 13 -> 14: the post-match review. It is read from every event at the final whistle and the stored record
    // cannot rebuild it, so a match played before this schema keeps its score and record and shows no review.
    let private migrate13To14 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        save
        |> editChunks "competition" (fun _ competition ->
            result {
                let! fixturesNode = field competition "Fixtures"
                let! fixtures = mapValues "Fixtures" fixturesNode

                return!
                    fixtures
                    |> List.map (fun fixture ->
                        objectOf "MatchFixture" fixture
                        |> Result.bind (fun record ->
                            addField record "Review" (toNode (None: FootballEngine.Core.Match.MatchReview option))))
                    |> collect
                    |> Result.map ignore
            })

    // Schema 14 -> 15: negotiations are the one transfer model. The parallel operation pipeline is gone (nothing ever
    // fed it, so it holds nothing worth keeping) and the market records the transfers that completed. A transfer still
    // waiting in the pulse queue takes the save's date, the closest day the save knows for it.
    let private migrate14To15 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        result {
            let! root = objectOf "snapshot" save.Snapshot
            let! state = child root "State"
            let! dateNode = field state "CurrentDate"
            let! market = child state "Market"
            do! removeField market "Operations"
            do! removeField market "NextOperationId"
            do! addField market "Completed" (toNode (List.empty<CompletedTransfer>))

            let! queues = child state "PulseQueues"
            let! transfers = field queues "Transfers"

            do!
                match transfers with
                | :? JsonArray as entries ->
                    [ for entry in entries -> entry ]
                    |> List.map (fun entry ->
                        objectOf "CompletedTransfer" entry
                        |> Result.bind (fun record -> addField record "Date" (dateNode.DeepClone())))
                    |> collect
                    |> Result.map ignore
                | _ -> Error "PulseQueues.Transfers is not a list"

            return save
        }

    // Schema 15 -> 16: a club's list of players is its squad, written only by the Roster module. The values are the
    // same ids in the same order; only the field's name changes.
    let private migrate15To16 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        save
        |> editChunks "club" (fun _ club ->
            result {
                let! ids = field club "PlayerIds"
                do! removeField club "PlayerIds"
                return! addField club "Squad" (ids.DeepClone())
            })

    // Schema 16 -> 17: the five id counters are one `Ids` record (same values), the dead profile cache is gone, and
    // a club's lineup lives on the club as its team sheet instead of on its head coach. The head coach of a club is
    // the lowest staff id with the HeadCoach role under contract there, the same pick `GameState.headCoach` made.
    let private migrate16To17 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        result {
            let! root = objectOf "snapshot" save.Snapshot
            let! state = child root "State"

            let counter (name: string) : Result<int, string> =
                field state name
                |> Result.bind (fun node -> attempt (fun () -> node.GetValue<int>()))

            let! message = counter "NextInboxId"
            let! negotiation = counter "NextNegotiationId"
            let! news = counter "NextNewsId"
            let! jobOffer = counter "NextJobOfferId"
            let! situation = counter "NextSituationId"

            for name in
                [ "NextInboxId"
                  "NextNegotiationId"
                  "NextNewsId"
                  "NextJobOfferId"
                  "NextSituationId" ] do
                do! removeField state name

            do!
                addField
                    state
                    "Ids"
                    (toNode (
                        { Message = message
                          Negotiation = negotiation
                          News = news
                          JobOffer = jobOffer
                          Situation = situation }
                        : IdCounters
                    ))

            do! removeField state "ProfileCache"

            // (staff id, club, lineup node) for every head coach under contract; the lineup leaves every staff row.
            let heads = ResizeArray<int * int * JsonNode>()

            do!
                save
                |> editChunks "staff" (fun _ staff ->
                    result {
                        let! coaching = child staff "Attributes" |> Result.bind (fun a -> child a "Coaching")
                        let! lineup = field coaching "Lineup"
                        coaching.Remove("Lineup") |> ignore

                        // A union case without fields is written as {"Case": name}.
                        let! role = child staff "Role"
                        let! contract = field staff "Contract"

                        match contract with
                        | :? JsonObject as held when role["Case"].GetValue<string>() = "HeadCoach" ->
                            let! id = field staff "Id" |> Result.bind (fun n -> attempt (fun () -> n.GetValue<int>()))

                            let! club =
                                field held "ClubId"
                                |> Result.bind (fun n -> attempt (fun () -> n.GetValue<int>()))

                            heads.Add((id, club, lineup))
                        | _ -> ()
                    })
                |> Result.map ignore

            let sheets =
                heads
                |> Seq.sortBy (fun (id, _, _) -> id)
                |> Seq.fold
                    (fun (found: Map<int, JsonNode>) (_, club, lineup) ->
                        if found.ContainsKey club then
                            found
                        else
                            found.Add(club, lineup))
                    Map.empty

            return!
                save
                |> editChunks "club" (fun _ club ->
                    result {
                        let! id = field club "Id" |> Result.bind (fun n -> attempt (fun () -> n.GetValue<int>()))
                        return! addField club "TeamSheet" (sheets |> Map.tryFind id |> Option.toObj)
                    })
        }

    // Schema 17 -> 18: a player's body state and his mood are the records Fitness and Mood instead of nine flat fields.
    // The values are the same; only where they sit in the JSON changes.
    let private nestFields (owner: JsonObject) (name: string) (fields: string list) : Result<unit, string> =
        result {
            let nested = JsonObject()

            do!
                fields
                |> List.map (fun fieldName ->
                    field owner fieldName
                    |> Result.map (fun node -> nested.Add(fieldName, (if isNull node then null else node.DeepClone()))))
                |> collect
                |> Result.map ignore

            for fieldName in fields do
                do! removeField owner fieldName

            do! addField owner name (nested :> JsonNode)
        }

    let private migrate17To18 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        save
        |> editChunks "player" (fun _ player ->
            result {
                do! nestFields player "Fitness" [ "Condition"; "Fatigue"; "MatchFitness"; "RecentLoad" ]
                do! nestFields player "Mood" [ "Morale"; "Unrest"; "BenchWeeks"; "UnrestWeeks"; "TransferListed" ]
            })

    // Schema 18 -> 19: a country carries the flag its mod declares. Saved countries predate it and show none.
    let private migrate18To19 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        save
        |> editChunks "country" (fun _ country ->
            child country "Country"
            |> Result.bind (fun inner -> addField inner "Flag" (toNode (None: string option))))

    /// Every object in the tree, children before their owner, so an edit to an owner sees its children already edited.
    let rec private objectsBottomUp (node: JsonNode) : JsonObject list =
        match node with
        | :? JsonObject as owner ->
            let children =
                [ for KeyValue(_, value) in owner do
                      if not (isNull value) then
                          yield! objectsBottomUp value ]

            children @ [ owner ]
        | :? JsonArray as items ->
            [ for item in items do
                  if not (isNull item) then
                      yield! objectsBottomUp item ]
        | _ -> []

    /// A fieldless union case as the codec writes it, a bare string or an object naming its case.
    let private caseName (node: JsonNode) : string option =
        match node with
        | :? JsonValue as value ->
            match value.TryGetValue<string>() with
            | true, text -> Some text
            | _ -> None
        | :? JsonObject as owner -> tryProperty owner "Case" |> Option.bind (fun c -> Some(c.GetValue<string>()))
        | _ -> None

    // Schema 19 -> 20: the marking dial becomes a choice and a movement choice is added; a lineup names the philosophy
    // it plays instead of a label the match never read, and always states its instructions. A lineup that had none
    // played the neutral defaults, so it keeps them. Recorded matches gain the marking and movement they were played
    // with. Countries gain the neutral culture and clubs no identity, which is how their world was generated. Fixtures
    // gain the plans each side fielded, unknown for every match already played.
    let private migrate19To20 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        let editInstructions (owner: JsonObject) =
            result {
                let! shape = field owner "DefensiveShape"
                let level = shape.GetValue<int>()

                let marking =
                    if level <= 1 then Marking.Zonal
                    elif level >= 3 then Marking.ManToMan
                    else Marking.Mixed

                do! removeField owner "DefensiveShape"
                do! addField owner "Marking" (toNode marking)
                do! addField owner "Movement" (toNode Movement.Fixed)
            }

        let editLineup (owner: JsonObject) =
            result {
                let! tactics = field owner "Tactics"

                let philosophy =
                    match caseName tactics with
                    | Some "Pressing" -> Philosophy.Pressing
                    | Some "Counter" -> Philosophy.Counter
                    | Some "Defensive" -> Philosophy.Fortress
                    | _ -> Philosophy.Possession

                do! removeField owner "Tactics"
                do! addField owner "Philosophy" (toNode philosophy)

                match tryProperty owner "Instructions" with
                | Some instructions when not (isNull instructions) -> ()
                | _ ->
                    owner.Remove("Instructions") |> ignore
                    do! addField owner "Instructions" (toNode TacticalInstructions.defaultInstructions)
            }

        // A recorded match's plan in engine scales. The engine that played it only marked by zone and kept every
        // man to his formation place, so that is what it records.
        let editMatchTactics (owner: JsonObject) =
            result {
                do! addField owner "Marking" (toNode Marking.Zonal)
                do! addField owner "Movement" (toNode Movement.Fixed)
            }

        let editTree (root: JsonNode) =
            objectsBottomUp root
            |> List.map (fun owner ->
                if owner.ContainsKey "DefensiveShape" && owner.ContainsKey "PressTriggerZone" then
                    editInstructions owner
                elif owner.ContainsKey "PressIntensity" && owner.ContainsKey "PressTriggerZone" then
                    editMatchTactics owner
                elif
                    owner.ContainsKey "Tactics"
                    && owner.ContainsKey "Formation"
                    && owner.ContainsKey "Slots"
                then
                    editLineup owner
                // A match played before plans were recorded has none: its sides' plans were never kept.
                elif
                    owner.ContainsKey "ScheduledDate"
                    && owner.ContainsKey "HomeClubId"
                    && owner.ContainsKey "Review"
                then
                    addField owner "Plans" null
                else
                    Ok())
            |> collect
            |> Result.map ignore

        // The world was generated before countries had a culture or clubs an identity: it was neutral and had none.
        let editCountry (_: string) (country: JsonObject) =
            result {
                do! addField country "Culture" (toNode PlayingCulture.neutral)
                let! clubs = field country "Clubs"

                match clubs with
                | :? JsonArray as entries ->
                    for entry in entries do
                        match entry with
                        | :? JsonObject as club -> do! addField club "Identity" null
                        | _ -> ()
                | _ -> return! Error "country Clubs is not an array"
            }

        result {
            do! editTree save.Snapshot

            for KeyValue(_, chunk) in save.Chunks do
                do! editTree chunk

            let! withCountries = save |> editChunks "country" editCountry
            return! withCountries |> editChunks "club" (fun _ club -> addField club "Identity" null)
        }

    // Schema 20 -> 21: PlayerMood carries RecentEvents so every morale shift is traceable on the player's profile.
    let private migrate20To21 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        save
        |> editChunks "player" (fun _ player ->
            child player "Mood"
            |> Result.bind (fun mood -> addField mood "RecentEvents" (toNode (List.empty<MoraleEvent>))))

    // Schema 21 -> 22: every player gains the look the viewer draws, derived from his id and body exactly as a new
    // world derives it, so a migrated career shows the same faces a fresh one would. Kits gain the trim their colours
    // imply. Players and kits are found by shape wherever they are stored, chunks and snapshot alike.
    let private migrate21To22 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        let isPlayer (owner: JsonObject) =
            [ "Id"; "Height"; "Weight"; "Physical"; "Technical" ]
            |> List.forall owner.ContainsKey
            && not (owner.ContainsKey "Look")

        let isKit (owner: JsonObject) =
            [ "Primary"; "Secondary"; "Pattern" ] |> List.forall owner.ContainsKey
            && not (owner.ContainsKey "Trim")

        let editTree (node: JsonNode) =
            objectsBottomUp node
            |> List.map (fun owner ->
                if isPlayer owner then
                    attempt (fun () ->
                        let read (name: string) = owner[name].GetValue<int>()
                        PlayerLook.derive LookProfile.neutral (PlayerId(read "Id")) (read "Height") (read "Weight"))
                    |> Result.bind (fun look -> addField owner "Look" (toNode look))
                elif isKit owner then
                    attempt (fun () ->
                        let read (name: string) = owner[name].GetValue<string>()
                        ClubKit.defaultTrim (read "Primary") (read "Secondary"))
                    |> Result.bind (fun trim -> addField owner "Trim" (toNode trim))
                else
                    Ok())
            |> collect
            |> Result.map ignore

        result {
            do! editTree save.Snapshot

            for KeyValue(_, chunk) in save.Chunks do
                do! editTree chunk

            return save
        }

    // Schema 22 -> 23: the world engine rework. A club's identity, until now only its philosophy, becomes a record that
    // keeps that philosophy and reads the club as Balanced, since the facts a model is derived from are read at world
    // creation. A professional club gains facilities at the level its reputation gives a new club; a national team none. Its accounts drop the unused facility list and gain the infrastructure budget, a clear financial control
    // stage and no shirt deal (the next roll signs one). Contracts gain empty clauses, negotiations no ceiling and no
    // bidding window, the market an empty pre-contract book, and each completed transfer the path it took: a free
    // signing when it had no seller, a negotiated fee otherwise. A player's experience gains the minutes he has played,
    // none for the matches before. Objects are found by shape wherever they are stored.
    let private migrate22To23 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        let has (names: string list) (owner: JsonObject) = names |> List.forall owner.ContainsKey
        let infrastructure = FootballEngine.Domain.InfrastructureConfig.defaults
        let noClub = toNode (Option<ClubId>.None)

        let editClub (club: JsonObject) =
            result {
                let! philosophy = field club "Identity"
                let held = if isNull philosophy then null else philosophy.DeepClone()
                do! removeField club "Identity"

                let identity =
                    toNode (FootballEngine.World.ClubPolicy.neutral FootballEngine.Domain.IdentityConfig.defaults None)

                identity.AsObject()["Philosophy"] <- held
                do! addField club "Identity" identity

                let! kind = field club "Kind"
                let! reputation = field club "Reputation"
                let! level = attempt (fun () -> reputation.GetValue<int>() / infrastructure.ReputationPerLevel)

                let level =
                    if caseName kind = Some "Professional" then
                        Math.Clamp(level, 0, infrastructure.MaxLevel)
                    else
                        0

                return!
                    addField
                        club
                        "Infrastructure"
                        (toNode (
                            { Academy = level
                              Training = level
                              Scouting = level }
                            : Infrastructure
                        ))
            }

        let editFinance (finance: JsonObject) =
            result {
                do! removeField finance "Facilities"
                do! addField finance "InfrastructureBudget" (toNode Money.zero)
                do! addField finance "Control" (toNode FinancialControl.Clear)
                return! addField finance "Sponsor" (toNode (Option<SponsorDeal>.None))
            }

        let editTree (node: JsonNode) =
            objectsBottomUp node
            |> List.map (fun owner ->
                if
                    has [ "Squad"; "Finance"; "TeamSheet"; "Identity" ] owner
                    && not (owner.ContainsKey "Infrastructure")
                then
                    editClub owner
                elif has [ "Cash"; "Ledger"; "Facilities" ] owner then
                    editFinance owner
                // A staff contract has the same two fields and also names its club; a player's does not.
                elif
                    has [ "Salary"; "ExpiryYear" ] owner
                    && not (owner.ContainsKey "ClubId")
                    && not (owner.ContainsKey "Clauses")
                then
                    addField owner "Clauses" (toNode ContractClauses.none)
                elif has [ "BuyerClubId"; "SellerClubId"; "Stage"; "Deadline" ] owner then
                    result {
                        do! addField owner "MaxFee" (toNode (Option<Money>.None))
                        return! addField owner "BidsClose" (toNode (Option<DateTime>.None))
                    }
                // Minutes were never recorded before, so a career's past matches carry none.
                elif
                    has [ "TotalMatchesPlayed"; "RivalRecord" ] owner
                    && not (owner.ContainsKey "MinutesPlayed")
                then
                    addField owner "MinutesPlayed" (toNode 0)
                elif has [ "Loans"; "Assignments"; "Knowledge"; "Completed" ] owner then
                    addField owner "PreContracts" (toNode (Map.empty<PlayerId, PreContract>))
                elif
                    has [ "Player"; "From"; "To"; "Fee"; "Date" ] owner
                    && not (owner.ContainsKey "Route")
                then
                    let from = owner["From"]

                    let path =
                        if isNull from || JsonNode.DeepEquals(from, noClub) then
                            TransferPath.FreeAgent
                        else
                            TransferPath.Negotiated

                    addField owner "Route" (toNode path)
                else
                    Ok())
            |> collect
            |> Result.map ignore

        result {
            do! editTree save.Snapshot

            for KeyValue(_, chunk) in save.Chunks do
                do! editTree chunk

            return save
        }

    // Schema 23 -> 24: the world stops writing words. An inbox message stores what it says as typed content and the
    // client phrases it; a ledger line stores its cause, its accounts and its counterparty as types. A message that
    // carries a situation becomes a decision; any other stored text is kept as it was written. Ledger causes are read
    // back from the operation id each writer gave them, accounts and bills from the fixed names they were posted
    // under, and counterparties from those names or from the club of that name.
    let private migrate23To24 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        let trees = save.Snapshot :: (save.Chunks |> Map.toList |> List.map snd)
        let has (names: string list) (owner: JsonObject) = names |> List.forall owner.ContainsKey
        let owners = trees |> List.collect objectsBottomUp

        let text (node: JsonNode) =
            if isNull node then "" else node.GetValue<string>()

        let decisions =
            owners
            |> List.filter (has [ "MessageId"; "Kind"; "Options"; "Default" ])
            |> List.map (fun situation -> situation["MessageId"].ToJsonString())
            |> Set.ofList

        let clubsByName =
            owners
            |> List.filter (has [ "Squad"; "Finance"; "TeamSheet"; "Name"; "Id" ])
            |> List.map (fun club -> text club["Name"], club["Id"].GetValue<int>())
            |> List.distinctBy fst
            |> Map.ofList

        let item (name: string) : Result<LedgerItem, string> =
            match name with
            | "Player wage" -> Ok LedgerItem.PlayerWages
            | "Staff wage" -> Ok LedgerItem.StaffWages
            | "Facilities" -> Ok LedgerItem.Facilities
            | "Scouting assignment" -> Ok LedgerItem.Scouting
            | "Transfer fee" -> Ok LedgerItem.TransferFee
            | "Sell-on" -> Ok LedgerItem.SellOn
            | "Matchday" -> Ok LedgerItem.Matchday
            | "Broadcast" -> Ok LedgerItem.Broadcast
            | "Sponsorship" -> Ok LedgerItem.Sponsorship
            | "Competition prize" -> Ok LedgerItem.CompetitionPrize
            | "Owner capital" -> Ok LedgerItem.OwnerCapital
            | "Infrastructure" -> Ok LedgerItem.Infrastructure
            | other -> Error $"unknown ledger account '{other}'"

        let facility (name: string) : Result<Facility, string> =
            match name with
            | "academy" -> Ok Facility.Academy
            | "training" -> Ok Facility.Training
            | "scouting" -> Ok Facility.Scouting
            | other -> Error $"unknown facility '{other}'"

        let causeOf (operationId: string) : Result<LedgerCause, string> =
            let starts (prefix: string) =
                operationId.StartsWith(prefix, StringComparison.Ordinal)

            if starts "staff-wages-accrual:" then
                Ok(LedgerCause.Accrued LedgerItem.StaffWages)
            elif starts "staff-wages-payment:" then
                Ok(LedgerCause.Paid LedgerItem.StaffWages)
            elif starts "wages-accrual:" then
                Ok(LedgerCause.Accrued LedgerItem.PlayerWages)
            elif starts "wages-payment:" then
                Ok(LedgerCause.Paid LedgerItem.PlayerWages)
            elif starts "facilities-accrual:" then
                Ok(LedgerCause.Accrued LedgerItem.Facilities)
            elif starts "facilities-payment:" then
                Ok(LedgerCause.Paid LedgerItem.Facilities)
            elif starts "scouting-accrual:" then
                Ok(LedgerCause.Accrued LedgerItem.Scouting)
            elif starts "scouting-payment:" then
                Ok(LedgerCause.Paid LedgerItem.Scouting)
            elif starts "transfer-commit:" then
                Ok(LedgerCause.Accrued LedgerItem.TransferFee)
            elif starts "transfer-payment:" then
                Ok(LedgerCause.Paid LedgerItem.TransferFee)
            elif starts "transfer-receipt:" then
                Ok(LedgerCause.Received LedgerItem.TransferFee)
            elif starts "sell-on-paid:" then
                Ok(LedgerCause.Paid LedgerItem.SellOn)
            elif starts "sell-on-received:" then
                Ok(LedgerCause.Received LedgerItem.SellOn)
            elif starts "broadcast:" then
                Ok(LedgerCause.Received LedgerItem.Broadcast)
            elif starts "sponsor:" then
                Ok(LedgerCause.Received LedgerItem.Sponsorship)
            elif starts "matchday:" then
                Ok(LedgerCause.Received LedgerItem.Matchday)
            elif starts "league-revenue:" then
                Ok(LedgerCause.Received LedgerItem.CompetitionPrize)
            elif starts "takeover:" then
                Ok(LedgerCause.Received LedgerItem.OwnerCapital)
            elif starts "facility:" then
                match operationId.Split ':' with
                | [| _; _; name; level; _ |] ->
                    facility name
                    |> Result.bind (fun built -> attempt (fun () -> LedgerCause.Construction(built, int level)))
                | _ -> Error $"unreadable facility operation '{operationId}'"
            else
                Error $"unknown ledger operation '{operationId}'"

        let party (name: string) : Result<LedgerParty, string> =
            match name with
            | "squad" -> Ok LedgerParty.Squad
            | "staff" -> Ok LedgerParty.Staff
            | "facilities" -> Ok LedgerParty.Grounds
            | "Scouting department" -> Ok LedgerParty.ScoutingDepartment
            | "Contractors" -> Ok LedgerParty.Contractors
            | club ->
                match clubsByName.TryFind club with
                | Some id -> Ok(LedgerParty.Club(ClubId id))
                | None -> Error $"ledger counterparty '{club}' names no club"

        let editMessage (message: JsonObject) =
            result {
                let! from = field message "From"
                let! subject = field message "Subject"
                let! body = field message "Body"
                let! id = field message "Id"

                let content =
                    if decisions.Contains(id.ToJsonString()) then
                        InboxContent.Decision
                    else
                        InboxContent.Recorded(text from, text subject, text body)

                do! removeField message "From"
                do! removeField message "Subject"
                do! removeField message "Body"
                return! addField message "Content" (toNode content)
            }

        let editAccount (posting: JsonObject) =
            match posting["Account"] with
            | :? JsonObject as account when has [ "Case"; "Fields" ] account ->
                let case = account["Case"].GetValue<string>()
                let name = text (account["Fields"].AsArray()[0])

                item name
                |> Result.map (fun item ->
                    posting["Account"] <-
                        toNode (
                            if case = "ExpenseAccount" then
                                ExpenseAccount item
                            else
                                RevenueAccount item
                        ))
            | _ -> Ok()

        let editEntry (entry: JsonObject) =
            result {
                let! operation = field entry "OperationId"
                let! cause = causeOf (text operation)
                let! counterparty = field entry "Counterparty"

                let! party =
                    if isNull counterparty then
                        Ok None
                    else
                        party (text counterparty) |> Result.map Some

                entry["Cause"] <- toNode cause
                entry["Counterparty"] <- toNode party
            }

        let editObligation (obligation: JsonObject) =
            result {
                let! description = field obligation "Description"
                let! named = item (text description)
                let! counterparty = field obligation "Counterparty"
                let! party = party (text counterparty)
                do! removeField obligation "Description"
                do! addField obligation "Item" (toNode named)
                obligation["Counterparty"] <- toNode party
            }

        let editEvent (event: JsonObject) =
            let fields = event["Fields"].AsArray()
            let value (index: int) = text fields[index]

            match event["Case"].GetValue<string>() with
            | "BudgetApproved" -> Ok(toNode (BudgetApproved(value 0)))
            | "ObligationCreated" ->
                causeOf (value 1)
                |> Result.map (fun cause -> toNode (ObligationCreated(value 0, value 1, cause)))
            | "PaymentSettled" ->
                causeOf (value 1)
                |> Result.map (fun cause -> toNode (PaymentSettled(value 0, value 1, cause)))
            | "PaymentOverdue" -> Ok(toNode (PaymentOverdue(value 0, value 1)))
            | "FacilityBuilt" ->
                facility (value 0)
                |> Result.map (fun built -> toNode (FacilityBuilt(built, fields[1].GetValue<int>(), value 2)))
            | _ -> Ok(event :> JsonNode)

        let editFinance (finance: JsonObject) =
            result {
                let! events = field finance "Events"

                let! rewritten =
                    [ for event in events.AsArray() ->
                          match event with
                          | :? JsonObject as owner when has [ "Case"; "Fields" ] owner -> editEvent owner
                          | other -> Ok(other.DeepClone()) ]
                    |> collect

                let replaced = JsonArray()

                for event in rewritten do
                    replaced.Add(if isNull event.Parent then event else event.DeepClone())

                finance["Events"] <- replaced
            }

        let editTree (node: JsonNode) =
            objectsBottomUp node
            |> List.map (fun owner ->
                if has [ "From"; "Subject"; "Body"; "Category"; "IsRead" ] owner then
                    editMessage owner
                elif has [ "OperationId"; "Cause"; "Debits"; "Credits" ] owner then
                    editEntry owner
                elif has [ "Account"; "Amount" ] owner then
                    editAccount owner
                elif has [ "Counterparty"; "Description"; "DueDate"; "Condition" ] owner then
                    editObligation owner
                elif has [ "Cash"; "Ledger"; "Events"; "Obligations" ] owner then
                    editFinance owner
                else
                    Ok())
            |> collect
            |> Result.map ignore

        result {
            for tree in trees do
                do! editTree tree

            return save
        }

    /// Released saves are schema 11. Schemas 12 to 23 exist only in development builds; all of them load.
    // Schema 24 -> 25: the user's project is remembered. A career starts with an empty chronicle, opened the next day
    // at the club he runs, and every job offer it holds is an ordinary one, not a bigger club's approach.
    let private migrate24To25 (save: SavePayloadJson) : Result<SavePayloadJson, string> =
        result {
            let! root = objectOf "snapshot" save.Snapshot
            let! state = child root "State"
            do! addField state "Chronicle" (toNode Chronicle.empty)

            match tryProperty state "JobOffers" with
            | Some(:? JsonArray as offers) ->
                for offer in offers do
                    match offer with
                    | :? JsonObject as o when not (o.ContainsKey "Approach") ->
                        o.Add("Approach", JsonValue.Create false)
                    | _ -> ()
            | _ -> ()

            return save
        }

    let steps: SaveMigration list =
        [ 11, migrate11To12
          12, migrate12To13
          13, migrate13To14
          14, migrate14To15
          15, migrate15To16
          16, migrate16To17
          17, migrate17To18
          18, migrate18To19
          19, migrate19To20
          20, migrate20To21
          21, migrate21To22
          22, migrate22To23
          23, migrate23To24
          24, migrate24To25 ]

    /// True when the given steps bring a file of this schema to CurrentSchema. Newer files never qualify.
    let supports (migrations: SaveMigration list) (schema: int) : bool =
        let rec reachable version =
            version = CurrentSchema
            || (migrations |> List.exists (fun (from, _) -> from = version)
                && reachable (version + 1))

        reachable schema

    /// Applies the steps in order from `schema` up to CurrentSchema. A missing step is an error, never a guess.
    let migrate
        (migrations: SaveMigration list)
        (schema: int)
        (save: SavePayloadJson)
        : Result<SavePayloadJson, string> =
        let rec run version current =
            if version = CurrentSchema then
                Ok current
            else
                match migrations |> List.tryFind (fun (from, _) -> from = version) with
                | Some(_, step) -> step current |> Result.bind (run (version + 1))
                | None -> Error $"no migration from schema {version}"

        run schema save

    /// The effective configuration hash: the first eight SHA-256 bytes, little-endian. Same derivation as
    /// EffectiveConfig, so a stored hash can be checked without deriving the configuration.
    let configHash (content: string) : uint64 =
        let bytes = SHA256.HashData(Encoding.UTF8.GetBytes content)
        let mutable result = 0UL

        for i in 0..7 do
            result <- result ||| (uint64 bytes[i] <<< (i * 8))

        result

    /// Dotted paths of the leaves that differ, in key order. Arrays use [index]; a key present on one side only counts.
    /// Capped at 20 so a whole-file change stays readable.
    let changedPaths (saved: JsonNode) (current: JsonNode) : string list =
        let rec diff (path: string) (left: JsonNode) (right: JsonNode) : string list =
            match left, right with
            | (:? JsonObject as l), (:? JsonObject as r) ->
                let keysOf (node: JsonObject) =
                    node |> Seq.map (fun (entry: KeyValuePair<string, JsonNode>) -> entry.Key)

                let keys =
                    Seq.append (keysOf l) (keysOf r) |> Seq.distinct |> Seq.sort |> List.ofSeq

                [ for key in keys do
                      let childPath = if path = "" then key else path + "." + key

                      match tryProperty l key, tryProperty r key with
                      | Some a, Some b -> yield! diff childPath a b
                      | _ -> yield childPath ]
            | (:? JsonArray as l), (:? JsonArray as r) ->
                [ for i in 0 .. (max l.Count r.Count) - 1 do
                      if i >= l.Count || i >= r.Count then
                          yield $"{path}[{i}]"
                      else
                          yield! diff $"{path}[{i}]" (l[i]) (r[i]) ]
            | _ -> if JsonNode.DeepEquals(left, right) then [] else [ path ]

        diff "" saved current |> List.truncate 20
