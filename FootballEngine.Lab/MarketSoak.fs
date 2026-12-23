namespace FootballEngine.Lab

open FootballEngine

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open FootballEngine.Core.Match
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World
open FootballEngine.World.Agents

/// The transfer market of a world with no user, season by season: where the clubs' interest in a player stops, and what
/// money comes in, goes out and stays. The run fails when the market dies, cash piles up or a division sinks.
module MarketSoak =

    // Days a season may last before the run is called stuck.
    let private maxDaysPerSeason = 400

    // The market of a career has to be judged once it has settled: the first two seasons still spend what the generated
    // world was born with.
    let private settledFrom = 3

    // Bought for a fee per top-division club and season. Under one, most clubs go a year without buying anyone; over
    // four, a squad turns over faster than a manager can learn it.
    let private paidBand = 1.0, 4.0

    // The slope allowed to the paid deals per club, a season, over the settled seasons. A generated world starts with more
    // to trade than a grown one, so they do fall: by 0.06 to 0.14 a season with one country and up to 0.23 with three. A
    // market that settles at three deals and loses a quarter of one a season is under one by the tenth: that one is dying.
    let private paidSlopeMin = -0.25

    // The median top club's cash in years of its wages. Under a quarter a bad season ends in debt; over one the money
    // has stopped being a choice, since a year of wages in the bank covers any mistake the club could make.
    let private cashYearsBand = 0.25, 1.0

    // Between the median cash of the model that keeps most and of the one that keeps least, over the settled seasons.
    let private modelSpreadMin = 1.25

    // Third-division clubs that may carry a wage bill over their budget at the season's end.
    let private overBudgetMax = 4

    // The clubs the world started with keep their order of standing, more or less. Standing is earned on the pitch, so it
    // loosens with the years whatever the market does: with almost no transfers, six seeds ended ten seasons between
    // 0.861 and 0.916, and with this market between 0.817 and 0.909. Under 0.8 less than two thirds of a club's standing
    // (the square) comes from where it started, and a career no longer knows its big clubs.
    let private rankMin = 0.8

    type private LevelRow =
        {
            Clubs: int
            /// Moves for a fee into the clubs of the level.
            Paid: int
            Fees: float
            Loans: int
            Free: int
            PreContracts: int
            /// Medians at the season's end.
            Cash: float
            CashYears: float
            /// Tenth and ninetieth centile of the same figure.
            CashLow: float
            CashHigh: float
            WageRatio: float
            OverBudget: int
            OverBudgetAtRoll: int
            /// Clubs seen over the squad ceiling with the windows shut.
            Hoarders: int
            /// Money by account, every club of the level together: positive in, negative out.
            Flow: (string * float) list
        }

    type private SeasonRow =
        {
            Season: int
            Ms: float
            Levels: Map<int, LevelRow>
            /// Median cash years of the top division, by club model.
            Models: Map<string, float>
            /// Counts by window, level and step.
            Funnel: Map<string * int * string, int>
            FreeAgents: int
            /// What players cost against their value, and the approved transfer money over the wage money behind it.
            Heat: float
            MoneyShare: float
            /// Median wage level by division.
            Scales: float list
            Rank: float
            MeanSkill: float
        }

    type private Run =
        { Seed: uint64
          Rows: SeasonRow list
          Failure: string option }

    let private median (values: float list) =
        match List.sort values with
        | [] -> 0.0
        | sorted -> sorted[sorted.Length / 2]

    let private centile (share: float) (values: float list) =
        match List.sort values with
        | [] -> 0.0
        | sorted -> sorted[int (share * float (sorted.Length - 1))]

    let private bump (counts: Dictionary<'K, int>) (key: 'K) =
        counts[key] <-
            (match counts.TryGetValue key with
             | true, n -> n
             | _ -> 0)
            + 1

    let private professional (gs: GameState) =
        gs.Clubs.Values |> Seq.filter (fun c -> c.Kind = ClubKind.Professional)

    let private levelsOf (gs: GameState) =
        Economy.leagueIndex gs |> Map.map (fun _ (level, _) -> level)

    let private annualBills (gs: GameState) =
        Economy.weeklyPlayerBills gs
        |> Map.map (fun _ weekly -> Finance.annualWage weekly)

    let private cashYears (bills: Map<ClubId, Money>) (club: Club) =
        match bills.TryFind club.Id with
        | Some bill when bill > Money.zero -> Money.toFloat club.Finance.Cash / Money.toFloat bill
        | _ -> 0.0

    // The first team is who plays for the club now: a player out on loan fills a place somewhere else.
    let private contractedCount (gs: GameState) (clubId: ClubId) =
        GameState.getSquad clubId gs
        |> List.filter (fun p -> (Player.contractOf p).IsSome)
        |> List.length

    // Entries are counted the day they are posted: the monthly compaction folds the old ones away.
    let private tally
        (levels: Map<ClubId, int>)
        (seen: Dictionary<ClubId, uint64>)
        (flow: Dictionary<int * string, float>)
        (gs: GameState)
        =
        for KeyValue(clubId, club) in gs.Clubs do
            match levels.TryFind clubId with
            | None -> ()
            | Some level ->
                let since =
                    match seen.TryGetValue clubId with
                    | true, id -> id
                    | _ -> 0UL

                let add (sign: float) (posting: LedgerPosting) =
                    match posting.Account with
                    | RevenueAccount item
                    | ExpenseAccount item ->
                        let key = level, (if sign > 0.0 then $"+{item}" else $"-{item}")

                        flow[key] <-
                            (match flow.TryGetValue key with
                             | true, v -> v
                             | _ -> 0.0)
                            + sign * Money.toFloat posting.Amount
                    | _ -> ()

                for entry in club.Finance.Ledger do
                    if entry.Id >= since then
                        entry.Credits |> List.iter (add 1.0)
                        entry.Debits |> List.iter (add -1.0)

                seen[clubId] <- club.Finance.NextLedgerId

    let private stepName (stage: NegotiationStage) =
        match stage with
        | NegotiationStage.RejectedByClub(_, reason) -> $"x club: {reason}"
        | NegotiationStage.RejectedByPlayer _ -> "x player refused"
        | Collapsed reason -> $"x {reason}"
        | _ -> "x open at the end"

    let private play (resolved: ResolvedDataSet) (seasons: int) (countries: string list) (seed: uint64) : Run =
        let balance = CareerBalance.forSave None
        let config = balance.World.Engine
        let market = config.Market

        match WorldGen.generateNewGame resolved seed (DateTime(2026, 7, 1)) countries.Head "Market" countries.Tail with
        | Error error ->
            { Seed = seed
              Rows = []
              Failure = Some $"%A{error.Diagnostics}" }
        | Ok generated ->
            let start =
                { generated with
                    UserClubId = ClubId(-1) }

            let standing = start.Clubs |> Map.map (fun _ c -> float c.Reputation)
            let rows = ResizeArray<SeasonRow>()
            let mutable gs = start
            let mutable clock = WorldClockOps.init ()
            let mutable failure = None
            let mutable season = 1

            while failure.IsNone && season <= seasons do
                let opening = gs
                let levels = levelsOf opening
                let seen = Dictionary<ClubId, uint64>()

                for KeyValue(id, club) in opening.Clubs do
                    seen[id] <- club.Finance.NextLedgerId

                let flow = Dictionary<int * string, float>()
                let steps = Dictionary<string * int * string, int>()
                let reached = HashSet<string * int * string * ClubId>()
                let loans = HashSet<PlayerId * DateTime * ClubId>()
                let hoarders = HashSet<ClubId>()
                let mutable days = 0
                let mutable simulated = 0.0

                let windowOf (date: DateTime) =
                    if date.Month >= market.SummerOpenMonth then
                        "summer"
                    else
                        "winter"

                let clubStep (step: string) (club: ClubId) =
                    let window = windowOf gs.CurrentDate

                    match levels.TryFind club with
                    | Some level when reached.Add(window, level, step, club) -> bump steps (window, level, step)
                    | _ -> ()

                let talkStep (step: string) (n: Negotiation) =
                    match levels.TryFind n.BuyerClubId with
                    | Some level -> bump steps (windowOf gs.CurrentDate, level, step)
                    | None -> ()

                let finished () =
                    let current = gs.Competitions.Values |> Seq.filter (fun c -> c.Season = gs.Season)
                    not (Seq.isEmpty current) && current |> Seq.forall Competition.isComplete

                let nextStart = WorldInvariants.seasonStart config (gs.Season + 1)

                while failure.IsNone
                      && not (finished ())
                      && days < maxDaysPerSeason
                      && gs.CurrentDate.AddDays 1.0 < nextStart do
                    let before = gs.PendingNegotiations
                    let watch = Stopwatch.StartNew()

                    match WorldScheduler.executeDayWithBalance (balance, RunThroughMatches, clock, gs) with
                    | Ok day ->
                        gs <- day.State
                        clock <- day.Clock
                    | Error f -> failure <- Some $"phase %A{f.Phase}: {f.Message}"

                    simulated <- simulated + watch.Elapsed.TotalMilliseconds
                    days <- days + 1

                    if
                        gs.CurrentDate.DayOfWeek = DayOfWeek.Monday
                        && MarketConfig.windowOpen market gs.CurrentDate
                    then
                        for club in professional gs do
                            clubStep "1 clubs" club.Id

                            // The talks the club has just opened are closed for this question, or a club with every
                            // slot taken would read as one with no interest.
                            let asked =
                                ManagerAgent.approach
                                    market
                                    config.People
                                    balance
                                    club.Id
                                    { gs with
                                        PendingNegotiations = Map.empty }

                            if asked.Eligible then
                                clubStep "2 may buy" club.Id

                            if not asked.Needs.IsEmpty then
                                clubStep "3 need" club.Id

                            if not asked.Wanted.IsEmpty then
                                clubStep "4 candidate it can sign" club.Id


                    // Between windows, since a club may pass its ceiling inside one, and on the first of the month, since the
                    // loans come home on the last day of June.
                    if gs.CurrentDate.Day = 1 && not (MarketConfig.windowOpen market gs.CurrentDate) then
                        for club in professional gs do
                            if contractedCount gs club.Id > market.TargetSquadMax then
                                hoarders.Add club.Id |> ignore

                    for KeyValue(id, n) in gs.PendingNegotiations do
                        let old = before.TryFind id

                        if old.IsNone then
                            talkStep "7 talks" n

                        if old |> Option.map _.Stage <> Some n.Stage then
                            match n.Stage with
                            | OfferMade _ when not (old |> Option.exists Negotiation.isOfferMade) -> talkStep "8 bid" n
                            | CounterReceived _ -> talkStep "8b seller counters" n
                            | AwaitingPlayerResponse _ -> talkStep "9 seller agrees" n
                            | _ when Negotiation.isClosed n -> talkStep (stepName n.Stage) n
                            | _ -> ()

                    for KeyValue(id, n) in before do
                        if not (Negotiation.isClosed n) && not (gs.PendingNegotiations.ContainsKey id) then
                            talkStep "done" n

                    for KeyValue(player, loan) in gs.Market.Loans do
                        loans.Add(player, loan.Starts, loan.Destination) |> ignore

                    tally levels seen flow gs

                let closing = gs
                let bills = annualBills closing
                let watch = Stopwatch.StartNew()

                let rolled = WorldRunner.advanceToNextSeasonWithBalance balance clock closing

                simulated <- simulated + watch.Elapsed.TotalMilliseconds
                gs <- rolled.NextSeasonGs
                clock <- rolled.NextSeasonClock
                tally levels seen flow gs

                let opened = WorldInvariants.seasonStart config closing.Season

                let moves =
                    gs.Market.Completed
                    |> List.filter (fun t -> t.Date >= opened && t.Date < nextStart.AddDays 1.0)

                let over (state: GameState) (level: int) =
                    let levelsNow = levelsOf state

                    professional state
                    |> Seq.filter (fun c ->
                        levelsNow.TryFind c.Id = Some level
                        && c.Finance.WageCommitment > c.Finance.WageBudget)
                    |> Seq.length

                let row (level: int) =
                    let clubs =
                        professional closing
                        |> Seq.filter (fun c -> levels.TryFind c.Id = Some level)
                        |> List.ofSeq

                    let ids = clubs |> List.map _.Id |> Set.ofList
                    let into = moves |> List.filter (fun t -> ids.Contains t.To)
                    let years = clubs |> List.map (cashYears bills)

                    { Clubs = clubs.Length
                      Paid = into |> List.filter (fun t -> t.Fee > Money.zero) |> List.length
                      Fees = into |> List.sumBy (fun t -> Money.toFloat t.Fee)
                      Loans =
                        loans
                        |> Seq.filter (fun (_, starts, borrower) -> starts >= opened && ids.Contains borrower)
                        |> Seq.length
                      Free = into |> List.filter (fun t -> t.Route = TransferPath.FreeAgent) |> List.length
                      PreContracts = into |> List.filter (fun t -> t.Route = TransferPath.PreContract) |> List.length
                      Cash = clubs |> List.map (fun c -> Money.toFloat c.Finance.Cash) |> median
                      CashYears = median years
                      CashLow = centile 0.1 years
                      CashHigh = centile 0.9 years
                      WageRatio =
                        clubs
                        |> List.map (fun c ->
                            let expected =
                                Money.toFloat (Economy.expectedAnnualRevenue config.Economy closing c.Id)

                            match bills.TryFind c.Id with
                            | Some bill when expected > 0.0 -> Money.toFloat bill / expected
                            | _ -> 0.0)
                        |> median
                      OverBudget = over closing level
                      OverBudgetAtRoll = over gs level
                      Hoarders = clubs |> List.filter (fun c -> hoarders.Contains c.Id) |> List.length
                      Flow =
                        flow
                        |> Seq.filter (fun kv -> fst kv.Key = level)
                        |> Seq.map (fun kv -> snd kv.Key, kv.Value)
                        |> Seq.sortBy fst
                        |> List.ofSeq }

                let models =
                    professional closing
                    |> Seq.filter (fun c -> levels.TryFind c.Id = Some 0)
                    |> Seq.groupBy (fun c -> string c.Identity.Model)
                    |> Seq.map (fun (model, clubs) -> model, clubs |> Seq.map (cashYears bills) |> List.ofSeq |> median)
                    |> Map.ofSeq

                let pairs =
                    professional gs
                    |> Seq.choose (fun c ->
                        standing.TryFind c.Id |> Option.map (fun first -> first, float c.Reputation))
                    |> List.ofSeq

                rows.Add
                    { Season = season
                      Ms = simulated
                      Levels = [ 0; 1; 2 ] |> List.map (fun l -> l, row l) |> Map.ofList
                      Models = models
                      Funnel = steps |> Seq.map (fun kv -> kv.Key, kv.Value) |> Map.ofSeq
                      FreeAgents =
                        gs.Players.Values
                        |> Seq.filter (fun p -> p.Affiliation = FreeAgent)
                        |> Seq.length
                      Heat = ClubPolicy.heat market closing.Clubs
                      MoneyShare =
                        (professional closing
                         |> Seq.sumBy (fun c -> Money.toFloat c.Finance.BoardPolicy.TransferApprovalLimit))
                        / (professional closing
                           |> Seq.sumBy (fun c -> Money.toFloat c.Finance.BoardPolicy.WageApprovalLimit))
                      Scales =
                        [ 0; 1; 2 ]
                        |> List.map (fun level ->
                            professional closing
                            |> Seq.filter (fun c -> levels.TryFind c.Id = Some level)
                            |> Seq.map _.Finance.WageScale
                            |> List.ofSeq
                            |> median)
                      Rank = WorldSoak.spearman pairs
                      MeanSkill =
                        closing.Players.Values
                        |> Seq.filter (fun p -> (Player.contractOf p).IsSome)
                        |> Seq.averageBy (fun p -> float p.CurrentSkill) }

                season <- season + 1

            { Seed = seed
              Rows = List.ofSeq rows
              Failure = failure }

    let private printFunnel (row: SeasonRow) =
        for window in [ "summer"; "winter" ] do
            printfn "  season %d, %s window" row.Season window
            printfn "    %-34s %8s %8s %8s" "" "first" "second" "third"

            let names =
                row.Funnel
                |> Map.toList
                |> List.filter (fun ((w, _, _), _) -> w = window)
                |> List.map (fun ((_, _, step), _) -> step)
                |> List.distinct
                |> List.sort

            for step in names do
                let at level =
                    row.Funnel.TryFind(window, level, step) |> Option.defaultValue 0

                printfn "    %-34s %8d %8d %8d" step (at 0) (at 1) (at 2)

    let private printFlow (row: SeasonRow) =
        for KeyValue(level, l) in row.Levels do
            let perClub =
                l.Flow |> List.map (fun (name, v) -> name, v / 1e6 / float (max 1 l.Clubs))

            printfn
                "  season %d, level %d, money per club (M): %s, left %+.1f"
                row.Season
                level
                (perClub |> List.map (fun (name, v) -> $"{name} {abs v:F1}") |> String.concat " ")
                (perClub |> List.sumBy snd)

    let private printRows (run: Run) =
        for row in run.Rows do
            printfn
                "  season %2d  %5.0f ms  free %3d  rank %.3f  skill %.1f  heat %.2f (money %.2f)  wage scale %s"
                row.Season
                row.Ms
                row.FreeAgents
                row.Rank
                row.MeanSkill
                row.Heat
                row.MoneyShare
                (row.Scales |> List.map (sprintf "%.2f") |> String.concat "/")

            for KeyValue(level, l) in row.Levels do
                printfn
                    "    level %d: paid/club %.2f fees %6.1fM loans %2d free %2d pre %2d | cash %6.1fM = %.2f years of wages (%.2f..%.2f) wages/income %.2f | over budget %d (roll %d) of %d, hoarders %d"
                    level
                    (float l.Paid / float (max 1 l.Clubs))
                    (l.Fees / 1e6)
                    l.Loans
                    l.Free
                    l.PreContracts
                    (l.Cash / 1e6)
                    l.CashYears
                    l.CashLow
                    l.CashHigh
                    l.WageRatio
                    l.OverBudget
                    l.OverBudgetAtRoll
                    l.Clubs
                    l.Hoarders

            printfn
                "    cash years by model: %s"
                (row.Models
                 |> Map.toList
                 |> List.map (fun (model, years) -> $"{model} {years:F2}")
                 |> String.concat ", ")

    let private slope (values: float list) =
        let n = float values.Length

        if values.Length < 2 then
            0.0
        else
            let mx = (n - 1.0) / 2.0
            let my = List.average values

            (values |> List.mapi (fun i y -> (float i - mx) * (y - my)) |> List.sum)
            / (values |> List.mapi (fun i _ -> (float i - mx) ** 2.0) |> List.sum)

    let private problems (run: Run) =
        let settled = run.Rows |> List.filter (fun r -> r.Season >= settledFrom)
        let top (r: SeasonRow) = r.Levels[0]

        let paid =
            settled |> List.map (fun r -> float (top r).Paid / float (max 1 (top r).Clubs))

        [ match run.Failure with
          | Some message -> yield message
          | None -> ()

          for r in settled do
              let bought = float (top r).Paid / float (max 1 (top r).Clubs)

              if bought < fst paidBand || bought > snd paidBand then
                  yield
                      $"season {r.Season}: {bought:F2} paid deals per top club, outside {fst paidBand}..{snd paidBand}"

              if (top r).CashYears < fst cashYearsBand || (top r).CashYears > snd cashYearsBand then
                  yield
                      $"season {r.Season}: median top cash {(top r).CashYears:F2} years of wages, outside {fst cashYearsBand}..{snd cashYearsBand}"

              if r.Levels[2].OverBudget > overBudgetMax then
                  yield $"season {r.Season}: {r.Levels[2].OverBudget} third-division clubs over their wage budget"

              for KeyValue(level, l) in r.Levels do
                  if l.Hoarders > 0 then
                      yield $"season {r.Season}: {l.Hoarders} clubs of level {level} over the squad ceiling"

              if r.Levels.Values |> Seq.sumBy _.Free = 0 then
                  yield $"season {r.Season}: nobody signed a free agent"

              if r.Levels.Values |> Seq.sumBy _.Loans = 0 then
                  yield $"season {r.Season}: nobody lent a player"

          if slope paid < paidSlopeMin then
              yield $"paid deals per top club fall by {-(slope paid):F2} a season"

          let models =
              settled
              |> List.collect (fun r -> Map.toList r.Models)
              |> List.groupBy fst
              |> List.map (fun (_, years) -> years |> List.averageBy snd)

          if not models.IsEmpty && List.max models < modelSpreadMin * List.min models then
              yield "clubs of every model keep the same cash"

          match List.tryLast run.Rows with
          | Some last when last.Rank < rankMin ->
              yield $"standing after {last.Season} seasons correlates {last.Rank:F3} with the start, under {rankMin}"
          | _ -> () ]

    let run (seasons: int) (seeds: int) (first: uint64) (countries: string list) : int =
        PeopleSoak.withShippedData (fun resolved ->
            let mutable failed = 0

            for seed in PeopleSoak.seedsFrom first seeds do
                printfn "market: seed 0x%X, %d seasons, %s" seed seasons (String.concat "," countries)
                let run = play resolved seasons countries seed
                printRows run

                for row in
                    run.Rows
                    |> List.filter (fun r -> r.Season = 1 || r.Season = 5 || r.Season = seasons) do
                    printFunnel row
                    printFlow row

                let paid =
                    run.Rows
                    |> List.map (fun r -> float r.Levels[0].Paid / float (max 1 r.Levels[0].Clubs))

                printfn "  paid per top club: %s" (paid |> List.map (sprintf "%.2f") |> String.concat " ")

                printfn
                    "  cash years, top: %s"
                    (run.Rows
                     |> List.map (fun r -> sprintf "%.2f" r.Levels[0].CashYears)
                     |> String.concat " ")

                printfn
                    "  third over budget: %s"
                    (run.Rows
                     |> List.map (fun r -> string r.Levels[2].OverBudget)
                     |> String.concat " ")

                match problems run with
                | [] -> printfn "  PASS seed 0x%X" seed
                | found ->
                    failed <- failed + 1

                    for problem in found do
                        printfn "  FAIL seed 0x%X: %s" seed problem

            if failed = 0 then 0 else 1)
