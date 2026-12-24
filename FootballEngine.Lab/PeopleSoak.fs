namespace FootballEngine.Lab

open FootballEngine

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.IO.Compression
open FSharp.Reflection
open FootballEngine.Core.Match
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Settings
open FootballEngine.Generation
open FootballEngine.World
open FootballEngine.World.Phases
open FootballEngine.World.Pulse

/// Careers run by an automatic manager who answers every decision, renews, buys and sells. It measures what the people
/// of a club put in front of him over the years and what they end up remembering.
module PeopleSoak =

    /// Days a season may last before the run is called stuck.
    let maxDaysPerSeason = 400

    /// The bot does not manage well enough to keep a job for a decade; this keeps him in it while leaving him under
    /// the confidence that earns the board's offers, so those still have to be won.
    let private boardFloor = 45

    /// Contracts the bot tries to renew each season: the ones a club needs, so the rest still leave for free.
    let private renewRank = 20

    /// The squad the bot buys back up to, and never sells below.
    let squadGoal = 25

    /// Skill a signing needs, as a share of the squad's median: cover as well as starters.
    let private squadBar = 0.9

    /// What the bot offers over a player's value, about what a regular costs.
    let private feeOverValue = 1.4m

    /// Players of one position after which the bot looks elsewhere.
    let private deepEnough = 3

    /// Years the bot gives a free agent or a promoted youngster.
    let contractYears = 3

    /// Asking more than one club at a time would spend the same money twice.
    let private openTalks = 2

    type private Raised =
        { Season: int
          Kind: string
          mutable Answer: string option }

    type private Career =
        {
            Seed: uint64
            Raised: Raised list
            Seasons: int
            SeasonMs: float list
            /// People who remember the manager and the memories they hold, at the end of each season.
            Memories: (int * int) list
            /// Players in the squad and their mean morale, at the end of each season.
            Squads: (int * int) list
            /// Weeks in which each kind could have been raised, whether or not it was the one drawn.
            Weeks: Map<string, int>
            SaveBytes: int64
            /// What the memories alone take, compressed the way the save compresses them.
            MemoryBytes: int64
            /// Messages that told him how an earlier answer turned out.
            Outcomes: int
            Failure: string option
        }

    let private caseName (value: 'T) : string =
        (FSharpValue.GetUnionFields(value, typeof<'T>) |> fst).Name

    let engine = WorldEngineConfig.defaults
    let pulse = WorldPulseConfig.defaults

    let squadOf = SituationTerms.userSquad

    let command (cmd: ManagerCommand) (gs: GameState) : GameState =
        match ManagerCommands.handle engine gs cmd with
        | Ok next -> next
        | Error _ -> gs

    /// Any answer that can be given today, all equally likely, so every option gets its share of the run. `told` hears
    /// each answer that went through.
    let answerOpen (told: SituationId -> SituationChoice -> unit) (gs: GameState) : GameState =
        gs.Situations
        |> List.filter SituationRules.isOpen
        |> List.fold
            (fun (state: GameState) situation ->
                let possible =
                    situation.Options
                    // Leaving at the end of his contract would end the career being measured.
                    |> List.filter (fun o -> o <> SituationChoice.SeeItOut)
                    |> List.filter (fun o -> (Situations.refusalOf engine pulse state situation o).IsNone)

                if possible.IsEmpty then
                    state
                else
                    let roll =
                        PulseRandom.roll (
                            PulseRandom.seedFor
                                state.ExecutionSeed
                                state.CurrentDate
                                "soak-answer"
                                (SituationId.value situation.Id)
                        )

                    let choice = possible[int (roll * float possible.Length)]

                    match Situations.answer engine pulse situation.Id choice state with
                    | Ok next ->
                        told situation.Id choice
                        next
                    | Error _ -> state)
            gs

    let private answerAll (seen: Dictionary<SituationId, Raised>) =
        answerOpen (fun id choice -> seen[id].Answer <- Some(caseName choice))

    let private noteRaised (seen: Dictionary<SituationId, Raised>) (gs: GameState) =
        for situation in gs.Situations do
            if not (seen.ContainsKey situation.Id) then
                seen[situation.Id] <-
                    { Season = situation.Season
                      Kind = caseName situation.Kind
                      Answer = None }

    let renew (gs: GameState) : GameState =
        squadOf gs
        |> List.sortBy (fun p -> -p.CurrentSkill, p.Id)
        |> List.truncate renewRank
        |> List.filter (fun p -> Player.contractOf p |> Option.exists (fun c -> c.ExpiryYear <= gs.Season))
        |> List.fold (fun state p -> command (RenewContract p.Id) state) gs

    let answerBids (gs: GameState) : GameState =
        gs.PendingNegotiations.Values
        |> Seq.filter (fun n -> n.SellerClubId = gs.UserClubId && Negotiation.isOfferMade n)
        |> List.ofSeq
        |> List.fold
            (fun state n ->
                let sell = (squadOf state).Length > squadGoal
                command (ManagerCommand.Transfer(AnswerBid(n.Id, sell))) state)
            gs

    /// Meets the price a seller came back with.
    let meetCounters (gs: GameState) : GameState =
        gs.PendingNegotiations.Values
        |> Seq.choose (fun n ->
            match n.Stage with
            | CounterReceived(_, asked) when n.BuyerClubId = gs.UserClubId -> Some(n.Id, asked)
            | _ -> None)
        |> List.ofSeq
        |> List.fold (fun state (id, asked) -> command (ManagerCommand.Transfer(Revise(id, asked, None))) state) gs

    let buy (gs: GameState) : GameState =
        let mine =
            gs.PendingNegotiations.Values
            |> Seq.filter (fun n -> n.BuyerClubId = gs.UserClubId && not (Negotiation.isClosed n))
            |> List.ofSeq

        let squad = squadOf gs

        if
            squad.Length + mine.Length >= squadGoal
            || mine.Length >= openTalks
            || not (MarketConfig.windowOpen engine.Market gs.CurrentDate)
        then
            gs
        else
            let club = gs.Clubs[gs.UserClubId]
            let median = Club.medianSkill squad
            let tried = gs.PendingNegotiations.Values |> Seq.map _.PlayerId |> Set.ofSeq

            let at position =
                squad |> List.filter (fun p -> p.Position = position) |> List.length

            gs.Players.Values
            |> Seq.filter (fun p ->
                // Ten years of buying the best at any position would end in a squad of forwards.
                at p.Position < deepEnough
                && not (tried.Contains p.Id)
                && float p.CurrentSkill >= squadBar * float median
                && Player.clubOf p
                   |> Option.exists (fun id -> id <> club.Id && gs.Clubs[id].Reputation <= club.Reputation)
                && TransferNegotiation.canAfford
                    club
                    (Player.playerValue p.CurrentSkill * feeOverValue)
                    (TransferNegotiation.offerSalaryFor engine.Market engine.People club p))
            |> Seq.sortBy (fun p -> -p.CurrentSkill, p.Id)
            |> Seq.tryHead
            |> Option.map (fun p ->
                command
                    (ManagerCommand.Transfer(
                        MakeOffer(club.Id, p.Id, TransferNegotiation.suggestedFee p * feeOverValue)
                    ))
                    gs)
            |> Option.defaultValue gs

    /// Signs the best free agent of at least `quality` of the squad's median that the wages allow, for a position that is
    /// not already deep; nobody once the squad is complete.
    let signFree (quality: float) (gs: GameState) : GameState =
        let squad = squadOf gs

        if squad.Length >= squadGoal then
            gs
        else
            let bar = quality * float (Club.medianSkill squad)

            let at position =
                squad |> List.filter (fun p -> p.Position = position) |> List.length

            GameState.freeAgents gs
            |> Seq.filter (fun p ->
                at p.Position < deepEnough
                && p.Status = Available
                && float p.CurrentSkill >= bar
                && (FreeAgency.agree engine gs gs.UserClubId p).IsOk)
            |> Seq.sortBy (fun p -> -p.CurrentSkill, p.Id)
            |> Seq.tryHead
            |> Option.map (fun p -> command (ManagerCommand.Transfer(SignFreeAgent(gs.UserClubId, p.Id))) gs)
            |> Option.defaultValue gs

    /// Brings the best of the academy into the first team.
    let promoteBest (youngest: int) (gs: GameState) : GameState =
        GameState.affiliatedPlayers gs.UserClubId gs
        |> List.filter (fun p ->
            p.Affiliation = YouthProspect gs.UserClubId
            && Player.age gs.CurrentDate p >= youngest)
        |> List.sortBy (fun p -> -p.CurrentSkill, p.Id)
        |> List.tryHead
        |> Option.map (fun p ->
            TransferMarket.promoteYouth
                gs.CurrentDate
                gs.UserClubId
                p.Id
                (Wages.at gs.Clubs[gs.UserClubId] p.CurrentSkill)
                contractYears
                ContractRole.Prospect
                0
                gs
            |> Result.defaultValue gs)
        |> Option.defaultValue gs

    /// What a manager does when no club will sell to him: a free agent good enough for the squad, or else the best of
    /// the academy. Without it the bot's squad fell to 15 players in ten years, and a squad that thin has no fringe to
    /// complain, nor the minutes a normal one shares out.
    let fill (gs: GameState) : GameState =
        let before = (squadOf gs).Length
        let signed = signFree squadBar gs

        if before >= squadGoal || (squadOf signed).Length > before then
            signed
        else
            promoteBest 0 signed

    let steadyBoard (gs: GameState) : GameState =
        let club = gs.Clubs[gs.UserClubId]

        if club.BoardConfidence >= boardFloor then
            gs
        else
            { gs with
                Clubs =
                    gs.Clubs
                    |> Map.add
                        club.Id
                        { club with
                            BoardConfidence = boardFloor } }

    let seasonComplete (gs: GameState) : bool =
        let relevant =
            gs.Competitions.Values
            |> Seq.filter (fun comp -> comp.Season = gs.Season)
            |> List.ofSeq

        not relevant.IsEmpty && relevant |> List.forall Competition.isComplete

    /// One day in the order the desktop plays it: the world stops before the user's match, he does `beforeMatch`, then
    /// the day's fixtures run.
    let playDay
        (beforeMatch: GameState -> GameState)
        (balance: BalanceConfig)
        (clock: WorldClock)
        (gs: GameState)
        : Result<GameState * WorldClock, string> =
        match WorldScheduler.executeDayWithBalance (balance, PauseBeforeUserMatch, clock, gs) with
        | Error failure -> Error $"phase {failure.Phase}: {failure.Message}"
        | Ok day ->
            match day.PausedMatch with
            | None -> Ok(day.State, day.Clock)
            | Some _ ->
                let fixtures =
                    day.State.Competitions.Values
                    |> Seq.collect (fun comp -> Map.toSeq comp.Fixtures)
                    |> Seq.filter (fun (_, f) ->
                        MatchFixture.isPending f && f.ScheduledDate.Date = day.State.CurrentDate.Date)
                    |> Seq.sortBy fst
                    |> List.ofSeq

                let played =
                    MatchPhase.runFixturesInBackground balance fixtures (beforeMatch day.State)
                    |> FinancePhase.creditGates balance.World.Engine.Economy balance.World.Engine.Rivalry (fun _ ->
                        true)

                Ok(played, day.Clock)

    let private saveSize (name: string) (gs: GameState) (clock: WorldClock) : int64 =
        let directory =
            Path.Combine(Path.GetTempPath(), $"fe-people-soak-{Environment.ProcessId}-{name}")

        Directory.CreateDirectory directory |> ignore

        try
            Db.configureStorageDirectoryForTests directory

            Db.saveGameInSlotAsync "soak" gs clock SaveSettings.defaults
            |> _.GetAwaiter().GetResult()
            |> ignore

            Directory.GetFiles(directory, "*.db3")
            |> Array.sumBy (fun path -> FileInfo(path).Length)
        finally
            Directory.Delete(directory, true)

    let private compressedSize (memories: Map<PlayerId, ManagerMemory list>) : int64 =
        use output = new MemoryStream()

        do
            use zip = new GZipStream(output, CompressionLevel.Fastest, true)
            zip.Write(Text.Encoding.UTF8.GetBytes(FootballEngine.Database.JsonCodec.serialize memories))

        output.Length

    /// The kinds that could be raised today, read the way the daily pass reads them.
    let private possibleKinds (gs: GameState) : string list =
        SituationDetectors.weighted
            { Engine = engine
              Pulse = pulse
              Today = WorldAgenda.eventsOn engine gs gs.CurrentDate
              Date = gs.CurrentDate
              State = gs
              Club = gs.Clubs[gs.UserClubId]
              Squad = squadOf gs }
        |> List.map (fst >> caseName)
        |> List.distinct

    /// A mid-table club of the top league: neither a giant that keeps everybody happy nor one that cannot pay.
    let midTableClub (gs: GameState) : ClubId =
        gs.Competitions.Values
        |> Seq.pick (fun comp ->
            match comp.Type with
            | NationalLeague(LeagueLevel 0, _) ->
                let ranked = comp.ClubIds |> List.sortBy (fun id -> -gs.Clubs[id].Reputation, id)
                Some ranked[ranked.Length / 2]
            | _ -> None)

    let private play (resolved: ResolvedDataSet) (seasons: int) (seed: uint64) : Career =
        // Two countries, so there are foreigners to sign and clubs abroad that come for the best.
        match WorldGen.generateNewGame resolved seed (DateTime(2026, 7, 1)) "ARG" "Soak" [ "BRA" ] with
        | Error error -> failwithf "could not generate the world: %A" error.Diagnostics
        | Ok generated ->
            let club = midTableClub generated
            let balance = CareerBalance.forSave None
            let seen = Dictionary<SituationId, Raised>()
            let countedMessages = HashSet<MessageId>()
            let seasonMs = ResizeArray<float>()
            let memories = ResizeArray<int * int>()
            let squads = ResizeArray<int * int>()
            let weeks = Dictionary<string, int>()
            let mutable failure = None
            let mutable clock = WorldClockOps.init ()

            let mutable gs =
                match ManagerCommands.startCareer club None generated with
                | Ok started -> started
                | Error error -> failwithf "could not start the career: %A" error

            let mutable season = 1

            while failure.IsNone && season <= seasons do
                let watch = Stopwatch.StartNew()
                let nextStart = WorldInvariants.seasonStart engine (gs.Season + 1)
                let mutable days = 0

                while failure.IsNone
                      && not (seasonComplete gs)
                      && days < maxDaysPerSeason
                      && gs.CurrentDate.AddDays 1.0 < nextStart do
                    match playDay id balance clock gs with
                    | Error message -> failure <- Some message
                    | Ok(state, nextClock) ->
                        clock <- nextClock
                        noteRaised seen state

                        if state.CurrentDate.DayOfWeek = DayOfWeek.Monday then
                            for kind in possibleKinds state do
                                weeks[kind] <- 1 + (weeks.TryGetValue kind |> snd)

                        for message in state.Inbox do
                            match message.Content with
                            | InboxContent.SituationOutcome _ -> countedMessages.Add message.Id |> ignore
                            | _ -> ()

                        let managed = state |> answerAll seen |> answerBids |> meetCounters

                        gs <-
                            (if managed.CurrentDate.DayOfWeek = DayOfWeek.Monday then
                                 managed |> buy |> fill
                             else
                                 managed)
                            |> fun s ->
                                // Every month of the season: a man free in June agrees with another club in January.
                                if s.CurrentDate.Day = 1 && s.CurrentDate.Month <> 6 then
                                    renew s
                                else
                                    s
                            |> steadyBoard

                    days <- days + 1

                let squad = squadOf gs
                squads.Add(squad.Length, squad |> List.averageBy (fun p -> float p.Mood.Morale) |> int)

                if failure.IsNone then
                    let rolled = WorldRunner.advanceToNextSeasonWithBalance balance clock gs
                    gs <- rolled.NextSeasonGs
                    clock <- rolled.NextSeasonClock
                    seasonMs.Add watch.Elapsed.TotalMilliseconds

                    memories.Add(gs.ManagerMemories.Count, gs.ManagerMemories.Values |> Seq.sumBy List.length)

                season <- season + 1

            { Seed = seed
              Raised = List.ofSeq seen.Values
              Seasons = seasonMs.Count
              SeasonMs = List.ofSeq seasonMs
              Memories = List.ofSeq memories
              Squads = List.ofSeq squads
              Weeks = weeks |> Seq.map (|KeyValue|) |> Map.ofSeq
              SaveBytes = saveSize (string seed) gs clock
              MemoryBytes = compressedSize gs.ManagerMemories
              Outcomes = countedMessages.Count
              Failure = failure }

    let private report (careers: Career list) =
        for career in careers do
            let perSeason = career.Raised |> List.countBy _.Season |> List.sortBy fst

            let kinds =
                career.Raised
                |> List.groupBy _.Season
                |> List.sortBy fst
                |> List.map (fun (_, found) -> found |> List.distinctBy _.Kind |> List.length)

            printfn "seed 0x%X: %d seasons" career.Seed career.Seasons
            printfn "  decisions per season: %s" (perSeason |> List.map (snd >> string) |> String.concat " ")
            printfn "  kinds per season:     %s" (kinds |> List.map string |> String.concat " ")

            printfn
                "  memories (people/entries): %s"
                (career.Memories |> List.map (fun (p, m) -> $"{p}/{m}") |> String.concat " ")

            printfn "  squad/morale: %s" (career.Squads |> List.map (fun (n, m) -> $"{n}/{m}") |> String.concat " ")

            printfn
                "  save: %.2f MB, %.1f KB of it memories; season %.1f s on average"
                (float career.SaveBytes / 1e6)
                (float career.MemoryBytes / 1e3)
                (List.average career.SeasonMs / 1000.0)

            printfn "  messages about earlier answers: %.1f a season" (float career.Outcomes / float career.Seasons)
            career.Failure |> Option.iter (printfn "  FAIL %s")

        let all =
            careers |> List.collect (fun c -> c.Raised |> List.map (fun r -> c.Seed, r))

        let seasons = careers |> List.sumBy _.Seasons
        let total = all.Length

        let weeksOf kind =
            careers
            |> List.sumBy (fun c -> c.Weeks |> Map.tryFind kind |> Option.defaultValue 0)

        printfn
            "all seeds: %.1f decisions a season, %.1f kinds a season"
            (float total / float seasons)
            (all
             |> List.groupBy (fun (seed, r) -> seed, r.Season)
             |> List.averageBy (fun (_, found) ->
                 found |> List.distinctBy (fun (_, r) -> r.Kind) |> List.length |> float))

        printfn "  %-20s %9s %7s %12s %14s  answers" "kind" "a season" "share" "again/season" "weeks possible"

        for kind, found in
            all
            |> List.groupBy (fun (_, r) -> r.Kind)
            |> List.sortByDescending (snd >> List.length) do
            // Times the same kind came back within the season it had already been raised in.
            let again =
                found
                |> List.countBy (fun (seed, r) -> seed, r.Season)
                |> List.sumBy (fun (_, count) -> count - 1)

            let answers =
                found
                |> List.countBy (fun (_, r) -> r.Answer |> Option.defaultValue "(lapsed)")
                |> List.sortByDescending snd
                |> List.map (fun (answer, count) -> $"{answer} {100 * count / found.Length}%%")
                |> String.concat ", "

            printfn
                "  %-20s %9.2f %6.1f%% %12.2f %14.1f  %s"
                kind
                (float found.Length / float seasons)
                (100.0 * float found.Length / float total)
                (float again / float seasons)
                (float (weeksOf kind) / float seasons)
                answers

        let unseen =
            careers
            |> List.collect (fun c -> c.Weeks |> Map.toList)
            |> List.map fst
            |> List.distinct
            |> List.filter (fun kind -> all |> List.exists (fun (_, r) -> r.Kind = kind) |> not)

        for kind in unseen do
            printfn "  %-20s never drawn, possible %.1f weeks a season" kind (float (weeksOf kind) / float seasons)

    /// Runs `work` on the data the game ships.
    let withShippedData (work: ResolvedDataSet -> int) : int =
        let modsDir = Path.Combine(Path.GetTempPath(), "fe-soak-nomods")
        Directory.CreateDirectory modsDir |> ignore

        match ModPackageFile.loadInstalledPackages (WorldSoak.findBuiltins ()) modsDir [] [] with
        | Error error ->
            eprintfn "could not load the shipped data: %A" error.Diagnostics
            1
        | Ok resolved -> work resolved

    let seedsFrom (first: uint64) (count: int) =
        [ for index in 0 .. count - 1 -> first + uint64 index ]

    let seedsOf (count: int) = seedsFrom 0x5EEDUL count

    let run (seasons: int) (seeds: int) : int =
        withShippedData (fun resolved ->
            let careers = seedsOf seeds |> List.map (play resolved seasons)
            report careers
            if careers |> List.exists _.Failure.IsSome then 1 else 0)
