namespace FootballEngine.Lab

open FootballEngine

open System
open System.Diagnostics
open System.Collections.Generic
open System.IO
open Microsoft.FSharp.Reflection
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.Core.Match
open FootballEngine.World
open FootballEngine.World.Phases
open FootballEngine.World.Agents
open FootballEngine.World.Supervisors
open FootballEngine.World.Pulse

/// Runs the shipped world through the real daily loop and prints what the seasons did to it.
module WorldSoak =

    /// A season that has not finished by this many days is a stuck calendar, not a long one.
    let private maxDaysPerSeason = 400

    type private SeasonTiming =
        {
            Days: int
            Seconds: float
            DayMs: float list
            CoachChanges: int
            Transfers: int
            FreeSignings: int
            InvolvingUser: int
            Releases: int
            Fees: Money
            ArrivalsPerClub: Map<ClubId, int>
            /// Days in the August-to-May window that carry a story about the user-league proxy.
            LeagueNewsDays: int
            WindowDays: int
            /// Series and tournament matches played this season.
            NationalMatches: int
            /// Call-ups: each window in which some national squad was named.
            CallUpWindows: int
            // Clubs in crisis at any month end of the season: a crisis that resolves before the last day still counts.
            CrisisClubs: int
            /// Distinct players named to a national squad this season.
            CalledUp: int
            /// Goals against the user's club this season, and how many were scored by a player with any spell there, or
            /// by one whose spell there makes it home (a youth spell or HomeSpellSeasons). ReturnsToHaunt reads the latter.
            HauntGoals: int
            HauntFormer: int
            HauntHome: int
            HauntStories: int
            /// Stories about the user-league proxy per kind over the window, to see what fills the days with news.
            NewsKinds: (string * int) list
            QuietByGap: (int * int) list
        }

    type private SeasonPlay =
        { State: GameState
          Clock: WorldClock
          Timing: SeasonTiming
          Income: Dictionary<string, Money>
          Seen: Dictionary<ClubId, uint64> }

    let findBuiltins () : string =
        let rec walk (dir: DirectoryInfo) =
            if isNull dir then
                None
            else
                let candidate = Path.Combine(dir.FullName, "Data", "Builtins")

                if Directory.Exists candidate then
                    Some candidate
                else
                    walk dir.Parent

        match walk (DirectoryInfo(AppContext.BaseDirectory)) with
        | Some path -> path
        | None -> ModPaths.builtinsDir

    let private caseName (kind: NewsKind) : string =
        match kind with
        | NewsKind.TransferRequest(_, _, reason) -> $"TransferRequest.{reason}"
        | _ -> (FSharpValue.GetUnionFields(kind, typeof<NewsKind>) |> fst).Name

    let private seasonComplete (gs: GameState) : bool =
        let relevant =
            gs.Competitions
            |> Map.values
            |> Seq.filter (fun comp -> comp.Season = gs.Season)
            |> List.ofSeq

        not relevant.IsEmpty && relevant |> List.forall Competition.isComplete

    let private headCoaches (gs: GameState) : Map<ClubId, StaffId option> =
        gs.Clubs
        |> Map.map (fun clubId _ -> GameState.headCoach clubId gs |> Option.map _.Id)

    let private average (xs: float list) =
        if xs.IsEmpty then 0.0 else List.average xs

    let private median (xs: float list) =
        let sorted = xs |> List.sort |> Array.ofList

        match sorted.Length with
        | 0 -> 0.0
        | n when n % 2 = 1 -> sorted[n / 2]
        | n -> (sorted[n / 2 - 1] + sorted[n / 2]) / 2.0

    // Ledger entries are counted once, on the day they are posted, because compaction folds old ones away.
    let private tallyRevenue (income: Dictionary<string, Money>) (seen: Dictionary<ClubId, uint64>) (gs: GameState) =
        for clubId, club in Map.toSeq gs.Clubs do
            let since =
                match seen.TryGetValue clubId with
                | true, id -> id
                | _ -> 0UL

            for entry in club.Finance.Ledger do
                if entry.Id >= since then
                    for posting in entry.Credits do
                        match posting.Account with
                        | RevenueAccount item when item <> LedgerItem.OwnerCapital ->
                            let name = string item

                            let total =
                                match income.TryGetValue name with
                                | true, value -> value
                                | _ -> Money.zero

                            income[name] <- total + posting.Amount
                        | _ -> ()

            seen[clubId] <- club.Finance.NextLedgerId

    /// Each international competition of the closing season: who entered, whether it finished and who won it.
    let private reportInternationals (gs: GameState) =
        for comp in gs.Competitions.Values |> Seq.sortBy _.Name do
            match comp.Type with
            | InternationalCup _ when comp.Season = gs.Season ->
                let winner =
                    comp.KnockoutTies.Values
                    |> Seq.tryFind (fun tie -> tie.Round = Final)
                    |> Option.bind _.WinnerId
                    |> Option.bind gs.Clubs.TryFind
                    |> Option.map _.Name
                    |> Option.defaultValue "-"

                let countries =
                    comp.ClubIds
                    |> List.choose (fun id -> gs.Clubs.TryFind id |> Option.map _.Nationality)
                    |> List.distinct
                    |> List.length

                printfn
                    "  international season=%d %s: clubs=%d countries=%d complete=%b winner=%s"
                    gs.Season
                    comp.Name
                    comp.ClubIds.Length
                    countries
                    (Competition.isComplete comp)
                    winner
            | _ -> ()

    /// The median club of each league level, account by account, over one season's ledger. Cash that drains at one
    /// level is traced to the account that drains it, instead of being guessed from the totals.
    let private reportLedgerByLevel (season: int) (levels: Map<ClubId, int>) (gs: GameState) =
        let median (values: float list) =
            match List.sort values with
            | [] -> 0.0
            | sorted -> sorted[sorted.Length / 2]

        let accountName account =
            match account with
            | RevenueAccount item -> Some($"+{item}")
            | ExpenseAccount item -> Some($"-{item}")
            | _ -> None

        for level, clubs in levels |> Map.toList |> List.groupBy snd |> List.sortBy fst do
            let perClub =
                clubs
                |> List.choose (fun (id, _) -> gs.Clubs |> Map.tryFind id)
                |> List.map (fun club ->
                    club.Finance.Ledger
                    |> List.filter (fun entry ->
                        entry.Date.Year = season && entry.Date.Month >= 7
                        || entry.Date.Year = season + 1 && entry.Date.Month < 7)
                    |> List.collect (fun entry -> entry.Debits @ entry.Credits)
                    |> List.choose (fun posting ->
                        accountName posting.Account
                        |> Option.map (fun name -> name, Money.toFloat posting.Amount))
                    |> List.groupBy fst
                    |> List.map (fun (name, amounts) -> name, List.sumBy snd amounts)
                    |> Map.ofList)

            let names =
                perClub |> List.collect (Map.keys >> List.ofSeq) |> List.distinct |> List.sort

            let parts =
                names
                |> List.map (fun name ->
                    let value =
                        perClub |> List.map (Map.tryFind name >> Option.defaultValue 0.0) |> median

                    sprintf "%s=%.2fM" name (value / 1e6))

            printfn
                "  ledger season=%d level=%d clubs=%d median: %s"
                season
                level
                perClub.Length
                (String.concat " " parts)

    // A player whose club changed during the day is an arrival for the new club; from a club it is a transfer, from
    // the free-agent pool it is a free signing. Retirements and youth promotions are not moves between clubs.
    let private movesOf
        (before: Map<FootballEngine.PlayerId, Player>)
        (after: Map<FootballEngine.PlayerId, Player>)
        : (ClubId option * ClubId option) list =
        after
        |> Map.toList
        |> List.choose (fun (pid, player) ->
            match before |> Map.tryFind pid with
            | Some old when Player.clubOf old <> Player.clubOf player -> Some(Player.clubOf old, Player.clubOf player)
            | _ -> None)

    let private bump (counts: Dictionary<ClubId, int>) (clubId: ClubId) =
        counts[clubId] <-
            (match counts.TryGetValue clubId with
             | true, n -> n
             | _ -> 0)
            + 1

    /// Holds the user's board at a floor every day, so a soak can follow one club for decades: the bot does not manage
    /// well enough to keep a job, and the chronicle needs a long stay to be measured.
    let mutable private keepUser = false

    let private steadyBoard (gs: GameState) =
        match GameState.managedClub gs with
        | Some id when keepUser && gs.Clubs[id].BoardConfidence < 70 ->
            { gs with
                Clubs =
                    gs.Clubs
                    |> Map.add
                        id
                        { gs.Clubs[id] with
                            BoardConfidence = 70 } }
        | _ -> gs

    let private playSeason
        (balance: BalanceConfig)
        (config: WorldEngineConfig)
        (start: GameState)
        (startClock: WorldClock)
        : Result<SeasonPlay, string> =
        let coachesBefore = headCoaches start
        let nextStart = WorldInvariants.seasonStart config (start.Season + 1)
        let dayMs = ResizeArray<float>()
        let twoClubsSeen = HashSet<PlayerId>()
        let income = Dictionary<string, Money>()
        let seen = Dictionary<ClubId, uint64>()
        // Entries already posted before the season are not its income, so counting starts from the next ledger id.
        for clubId, club in Map.toSeq start.Clubs do
            seen[clubId] <- club.Finance.NextLedgerId

        let mutable gs = start
        let mutable clock = startClock
        let mutable failure: string option = None
        let mutable transfers = 0
        let mutable freeSignings = 0
        let mutable involvingUser = 0
        let mutable releases = 0
        let arrivals = Dictionary<ClubId, int>()
        // Measured on the league the agenda's stories follow (the user's league, else the top division).
        let userLeague =
            FootballEngine.World.Pulse.AgendaStories.followedLeague start
            |> Option.bind start.Competitions.TryFind
            |> Option.map (fun comp -> Set.ofList comp.ClubIds)
            |> Option.defaultValue Set.empty

        // Days the followed league plays on, so a quiet day can be told apart by its distance from the nearest round.
        let leagueRoundDays =
            FootballEngine.World.Pulse.AgendaStories.followedLeague start
            |> Option.bind start.Competitions.TryFind
            |> Option.map (fun comp -> comp.Fixtures.Values |> Seq.map _.ScheduledDate.Date |> Set.ofSeq)
            |> Option.defaultValue Set.empty

        let quietByGap = Dictionary<int, int>()

        let inSeasonWindow (date: DateTime) = date.Month >= 8 || date.Month <= 5
        let mutable leagueNewsDays = 0
        let newsKinds = Dictionary<string, int>()
        let mutable windowDays = 0
        let mutable nationalMatches = 0
        let mutable hauntGoals = 0
        let mutable hauntFormer = 0
        let mutable hauntHome = 0
        let mutable hauntStories = 0
        let mutable callUpWindows = 0
        let crisisClubs = HashSet<ClubId>()
        let calledUp = HashSet<FootballEngine.PlayerId>()

        let nationalPlayed (state: GameState) =
            state.Competitions.Values
            |> Seq.filter (fun comp ->
                match comp.Type with
                | NationalTeamSeries _
                | NationsCup _ -> true
                | _ -> false)
            |> Seq.sumBy (fun comp -> comp.Fixtures.Values |> Seq.filter _.Played |> Seq.length)

        let squadsCalled (state: GameState) =
            state.Clubs.Values
            |> Seq.filter (fun club -> club.Kind <> ClubKind.Professional && not club.Squad.IsEmpty)
            |> Seq.length

        while failure.IsNone
              && not (seasonComplete gs)
              && dayMs.Count < maxDaysPerSeason
              && gs.CurrentDate.AddDays 1.0 < nextStart do
            let watch = Stopwatch.StartNew()
            let before = gs.Players
            let playedBefore = nationalPlayed gs
            let squadsBefore = squadsCalled gs

            match WorldScheduler.executeDayWithBalance (balance, RunThroughMatches, clock, gs) with
            | Ok day ->
                gs <- steadyBoard day.State
                clock <- day.Clock
            | Error f ->
                failure <- Some(sprintf "phase %A: %s" f.Phase f.Message)
                gs <- f.State
                clock <- f.Clock

            for from, toClub in movesOf before gs.Players do
                match from, toClub with
                | Some fromClub, Some newClub ->
                    transfers <- transfers + 1

                    if fromClub = start.UserClubId || newClub = start.UserClubId then
                        involvingUser <- involvingUser + 1

                    bump arrivals newClub
                | None, Some newClub ->
                    freeSignings <- freeSignings + 1
                    bump arrivals newClub
                | Some _fromClub, None -> releases <- releases + 1
                | None, None -> ()

            tallyRevenue income seen gs

            // Goals against the user's club are read from the day's played fixtures, after the day's spells have settled.
            let userClub = start.UserClubId
            let dayDate = gs.CurrentDate.Date

            for fixture in
                gs.Competitions.Values
                |> Seq.collect (fun c -> c.Fixtures.Values)
                |> Seq.filter (fun f -> f.Played && f.ScheduledDate.Date = dayDate)
                |> List.ofSeq do
                for e in fixture.Events do
                    match e.Data with
                    | EventData.Goal(side, Some(PlayerId pid), _, _) ->
                        let against =
                            match side with
                            | ClubSide.Home -> fixture.AwayClubId
                            | ClubSide.Away -> fixture.HomeClubId

                        if against = userClub then
                            hauntGoals <- hauntGoals + 1

                            match gs.Players.TryFind(PlayerId pid) with
                            | Some p ->
                                if p.History |> List.exists (fun s -> s.Club = userClub && s.Until.IsSome) then
                                    hauntFormer <- hauntFormer + 1

                                if PlayerSpells.isFormerHome WorldEngineConfig.defaults.People userClub p then
                                    hauntHome <- hauntHome + 1
                            | None -> ()
                    | _ -> ()

            hauntStories <-
                hauntStories
                + (gs.News
                   |> List.filter (fun n ->
                       n.Date.Date = dayDate
                       && (match n.Kind with
                           | NewsKind.ReturnsToHaunt _ -> true
                           | _ -> false))
                   |> List.length)

            dayMs.Add watch.Elapsed.TotalMilliseconds

            if gs.CurrentDate.Day = 1 && gs.Clubs.ContainsKey start.UserClubId then
                let club = gs.Clubs[start.UserClubId]
                let squad = club.Squad |> List.choose gs.Players.TryFind
                let available = squad |> List.filter (fun p -> p.Status = Available)
                let best = available |> List.sortByDescending _.CurrentSkill |> List.truncate 11

                printfn
                    "  user-month %s: squad=%d available=%d top11=%.1f cond=%.0f morale=%d board=%d managed=%b objective=%A expected=%d"
                    (gs.CurrentDate.ToString "yyyy-MM")
                    squad.Length
                    available.Length
                    (best |> List.averageBy (fun p -> float p.CurrentSkill))
                    (best |> List.averageBy (fun p -> float p.Fitness.Condition))
                    club.Morale
                    club.BoardConfidence
                    (GameState.managedClub gs |> Option.isSome)
                    club.BoardObjective
                    club.ObjectiveExpectedRank

                // Whether a season wears clubs down or everybody plays fresh to the end, read off each club's best eleven.
                let legs =
                    gs.Clubs.Values
                    |> Seq.choose (fun c ->
                        let best =
                            c.Squad
                            |> List.choose gs.Players.TryFind
                            |> List.filter (fun p -> p.Status = Available)
                            |> List.sortByDescending _.CurrentSkill
                            |> List.truncate 11

                        if best.IsEmpty then
                            None
                        else
                            Some(best |> List.averageBy (fun p -> float p.Fitness.Condition)))
                    |> Seq.sort
                    |> Array.ofSeq

                if legs.Length > 0 then
                    printfn
                        "  legs %s: median morale=%d worst tenth=%.0f median=%.0f best tenth=%.0f"
                        (gs.CurrentDate.ToString "yyyy-MM")
                        (gs.Players.Values
                         |> Seq.filter (fun p -> (Player.clubOf p).IsSome)
                         |> Seq.map _.Mood.Morale
                         |> Seq.sort
                         |> Array.ofSeq
                         |> fun morale -> morale[morale.Length / 2])
                        legs[legs.Length / 10]
                        legs[legs.Length / 2]
                        legs[legs.Length * 9 / 10]

            for pid, clubs in
                gs.Clubs
                |> Seq.collect (fun (KeyValue(cid, c)) -> c.Squad |> List.map (fun pid -> pid, cid))
                |> Seq.groupBy fst
                |> Seq.filter (fun (_, xs) -> Seq.length xs > 1) do
                if twoClubsSeen.Add pid then
                    let p = gs.Players.TryFind pid

                    printfn
                        "  two-clubs %s player:%d clubs=%A kinds=%A contract=%A spells=%A"
                        (gs.CurrentDate.ToString "yyyy-MM-dd")
                        (int pid)
                        (clubs |> Seq.map (snd >> int) |> List.ofSeq)
                        (clubs |> Seq.map (fun (_, c) -> gs.Clubs[c].Kind) |> List.ofSeq)
                        (p |> Option.map (fun p -> Player.clubOf p, p.Status))
                        (p |> Option.map (fun p -> p.Affiliation))

                    printfn
                        "    loan=%A pre=%A done=%A events=%A"
                        (gs.Market.Loans.TryFind pid)
                        (gs.Market.PreContracts.TryFind pid)
                        (gs.Market.Completed |> List.filter (fun t -> t.Player = pid) |> List.truncate 3)
                        (gs.Market.Events
                         |> List.filter (fun e -> (sprintf "%A" e).Contains(sprintf "PlayerId %d" (int pid)))
                         |> List.truncate 4)

            if watch.Elapsed.TotalMilliseconds > 1000.0 then
                printfn "  slow-day %s: %.0f ms" (gs.CurrentDate.ToString "yyyy-MM-dd") watch.Elapsed.TotalMilliseconds

            nationalMatches <- nationalMatches + (nationalPlayed gs - playedBefore)

            if squadsBefore = 0 && squadsCalled gs > 0 then
                callUpWindows <- callUpWindows + 1

            if gs.CurrentDate.Day = 1 then
                for KeyValue(id, club) in gs.Clubs do
                    if Finance.inCrisis club.Finance then
                        crisisClubs.Add id |> ignore

            for club in gs.Clubs.Values do
                if club.Kind <> ClubKind.Professional then
                    for pid in club.Squad do
                        calledUp.Add pid |> ignore

            if inSeasonWindow gs.CurrentDate then
                windowDays <- windowDays + 1

                let todays =
                    gs.News
                    |> List.filter (fun n ->
                        n.Date.Date = gs.CurrentDate.Date && n.Clubs |> List.exists userLeague.Contains)

                if not todays.IsEmpty then
                    leagueNewsDays <- leagueNewsDays + 1
                else
                    let gap =
                        if leagueRoundDays.IsEmpty then
                            7
                        else
                            leagueRoundDays
                            |> Seq.map (fun d -> abs (int (d - gs.CurrentDate.Date).TotalDays))
                            |> Seq.min
                            |> min 7

                    quietByGap[gap] <-
                        (match quietByGap.TryGetValue gap with
                         | true, count -> count + 1
                         | _ -> 1)

                for n in todays do
                    let tag = caseName n.Kind

                    newsKinds[tag] <-
                        (match newsKinds.TryGetValue tag with
                         | true, count -> count + 1
                         | _ -> 1)

        match failure with
        | Some message -> Error message
        | None ->
            let coachChanges =
                headCoaches gs
                |> Map.filter (fun clubId coach -> coachesBefore.TryFind clubId |> Option.flatten <> coach)
                |> Map.count

            let fees =
                match income.TryGetValue "Transfer fee" with
                | true, value -> value
                | _ -> Money.zero

            let timing =
                { Days = dayMs.Count
                  Seconds = (dayMs |> Seq.sum) / 1000.0
                  DayMs = List.ofSeq dayMs
                  CoachChanges = coachChanges
                  Transfers = transfers
                  FreeSignings = freeSignings
                  InvolvingUser = involvingUser
                  Releases = releases
                  Fees = fees
                  ArrivalsPerClub = arrivals |> Seq.map (fun kv -> kv.Key, kv.Value) |> Map.ofSeq
                  LeagueNewsDays = leagueNewsDays
                  WindowDays = windowDays
                  NationalMatches = nationalMatches
                  CallUpWindows = callUpWindows
                  CrisisClubs = crisisClubs.Count
                  CalledUp = calledUp.Count
                  HauntGoals = hauntGoals
                  HauntFormer = hauntFormer
                  HauntHome = hauntHome
                  HauntStories = hauntStories
                  NewsKinds = newsKinds |> Seq.map (fun kv -> kv.Key, kv.Value) |> List.ofSeq
                  QuietByGap = quietByGap |> Seq.map (fun kv -> kv.Key, kv.Value) |> List.ofSeq |> List.sort }

            Ok
                { State = gs
                  Clock = clock
                  Timing = timing
                  Income = income
                  Seen = seen }

    let private report (label: string) (gs: GameState) (clock: WorldClock) (timing: SeasonTiming option) =
        let players = gs.Players |> Map.values |> List.ofSeq

        let contracted =
            players
            |> List.filter (fun p ->
                match p.Affiliation with
                | Contracted _ -> true
                | _ -> false)

        let clubs = gs.Clubs |> Map.values |> List.ofSeq
        let squads = clubs |> List.map (fun c -> float c.Squad.Length)
        let skills = contracted |> List.map (fun p -> float p.CurrentSkill)
        let ages = contracted |> List.map (fun p -> float (Player.age gs.CurrentDate p))

        let cash =
            clubs |> List.map (fun c -> Money.toFloat c.Finance.Cash / 1e6) |> List.sort

        let negativeCash =
            clubs |> List.filter (fun c -> c.Finance.Cash < Money.zero) |> List.length

        let ledgerRows =
            clubs
            |> List.sumBy (fun c -> c.Finance.Ledger.Length + c.Finance.Obligations.Length + c.Finance.Events.Length)

        let count (affiliation: PlayerAffiliation -> bool) =
            players |> List.filter (fun p -> affiliation p.Affiliation) |> List.length

        let timingPart =
            timing
            |> Option.map (fun t ->
                let meanMs = average t.DayMs
                let maxMs = if t.DayMs.IsEmpty then 0.0 else List.max t.DayMs

                sprintf
                    "days=%d secs=%.1f ms/day[mean/max]=%.1f/%.1f coachChanges=%d transfersDone=%d"
                    t.Days
                    t.Seconds
                    meanMs
                    maxMs
                    t.CoachChanges
                    t.Transfers)
            |> Option.toList

        let parts =
            [ sprintf "%s season=%d date=%s" label gs.Season (gs.CurrentDate.ToString "yyyy-MM-dd") ]
            @ timingPart
            @ [ sprintf
                    "clubs=%d players=%d contracted=%d free=%d retired=%d"
                    clubs.Length
                    players.Length
                    (count (fun a ->
                        match a with
                        | Contracted _ -> true
                        | _ -> false))
                    (count (fun a -> a = FreeAgent))
                    (count (fun a -> a = Retired))
                sprintf
                    "squad[min/avg/max]=%.0f/%.1f/%.0f skill=%.1f age=%.1f"
                    (List.min squads)
                    (average squads)
                    (List.max squads)
                    (average skills)
                    (average ages)
                sprintf
                    "cash[min/median/max]=%.1fM/%.1fM/%.1fM negCash=%d"
                    (List.min cash)
                    (median cash)
                    (List.max cash)
                    negativeCash
                sprintf
                    "ledgerRows=%d news=%d inbox=%d marketOps=%d negotiations=%d matchExecutions=%d"
                    ledgerRows
                    gs.News.Length
                    gs.Inbox.Length
                    gs.Market.Completed.Length
                    gs.PendingNegotiations.Count
                    clock.MatchExecutions.Count ]

        printfn "%s" (String.concat " | " parts)

    // Clubs outside every league are grouped as "none" so no club drops out of the economy report.
    let private reportEconomy (config: EconomyConfig) (label: string) (gs: GameState) =
        let leagues = Economy.leagueIndex gs
        let bills = Economy.weeklyPlayerBills gs

        let levelOf (clubId: ClubId) =
            match Map.tryFind clubId leagues with
            | Some(level, _) -> string level
            | None -> "none"

        gs.Clubs
        |> Map.toList
        |> List.groupBy (fun (clubId, _) -> levelOf clubId)
        |> List.sortBy fst
        |> List.iter (fun (level, members) ->
            let cash =
                members
                |> List.map (fun (_, c) -> Money.toFloat c.Finance.Cash / 1e6)
                |> List.sort

            let negative = cash |> List.filter (fun c -> c < 0.0) |> List.length

            let room =
                members
                |> List.map (fun (_, c) -> Money.toFloat (c.Finance.WageBudget - c.Finance.WageCommitment) / 1e6)
                |> List.sort

            // Wage bill over expected revenue is the ratio WageRevenueRatio has to exceed for a club to have room.
            let wageRatio =
                members
                |> List.map (fun (clubId, _) ->
                    let bill =
                        Finance.annualWage (bills |> Map.tryFind clubId |> Option.defaultValue Money.zero)

                    let expected = Economy.expectedAnnualRevenue config gs clubId

                    if expected <= Money.zero then
                        0.0
                    else
                        float (bill / expected))
                |> List.sort

            printfn
                "  %s level=%s clubs=%d medianCash=%.1fM negativeShare=%.0f%% medianWageRatio=%.3f medianWageRoom=%.1fM negativeRoom=%d"
                label
                level
                members.Length
                (median cash)
                (100.0 * float negative / float members.Length)
                (median wageRatio)
                (median room)
                (room |> List.filter (fun r -> r < 0.0) |> List.length))

    // Each club in the red after the roll, with the level it played and the level it drops or rises to, so a debt
    // that follows relegation is told apart from one a club ran up at its own level.
    /// The user's project after each roll: its size stays a handful of entries per season however long the career.
    let private reportChronicle (season: int) (gs: GameState) =
        match gs.Chronicle.Project with
        | Some project ->
            let latest = Chronicle.latest project

            let kinds =
                project.Moments
                |> List.countBy (fun m ->
                    let text = sprintf "%A" m.Kind
                    text.Split(' ')[0])
                |> List.map (fun (k, n) -> $"{k}={n}")
                |> String.concat " "

            printfn
                "  project season=%d club=%s level=%A rank=%A->%A rep=%d->%d crowd=%d->%d chapters=%d moments=%d legends=%d past=%d approaches=%d [%s]"
                season
                project.ClubName
                latest.Level
                project.Origin.OverallRank
                latest.OverallRank
                project.Origin.Reputation
                latest.Reputation
                project.Origin.AverageAttendance
                latest.AverageAttendance
                project.Chapters.Length
                project.Moments.Length
                project.Legends.Length
                gs.Chronicle.Past.Length
                (gs.JobOffers |> List.filter _.Approach |> List.length)
                kinds
        | None -> printfn "  project season=%d none past=%d" season gs.Chronicle.Past.Length

    let private reportDebtors (config: EconomyConfig) (season: int) (before: GameState) (after: GameState) =
        let levelsBefore = Economy.leagueIndex before
        let levelsAfter = Economy.leagueIndex after
        let players = Economy.weeklyPlayerBills after
        let staff = Economy.weeklyStaffBills after

        let level (index: Map<ClubId, int * int>) clubId =
            index
            |> Map.tryFind clubId
            |> Option.map (fst >> string)
            |> Option.defaultValue "-"

        after.Clubs
        |> Map.toList
        |> List.filter (fun (_, club) -> club.Kind = ClubKind.Professional && club.Finance.Cash < Money.zero)
        |> List.sortBy (fun (_, club) -> club.Finance.Cash)
        |> List.iter (fun (clubId, club) ->
            let annual (bills: Map<ClubId, Money>) =
                Money.toFloat (Finance.annualWage (bills |> Map.tryFind clubId |> Option.defaultValue Money.zero))
                / 1e6

            printfn
                "  debtor season=%d %s level=%s->%s cash=%.1fM players=%.1fM staff=%.1fM expected=%.1fM"
                season
                club.Name
                (level levelsBefore clubId)
                (level levelsAfter clubId)
                (Money.toFloat club.Finance.Cash / 1e6)
                (annual players)
                (annual staff)
                (Money.toFloat (Economy.expectedAnnualRevenue config after clubId) / 1e6))

    // The population targets of the world soak: how many players are in the game, how old and how good the employed
    // ones are, and how much of the best of the world a generation after the start has produced.
    let private reportPopulation (startSeason: int) (gs: GameState) =
        let players = gs.Players.Values |> List.ofSeq

        let contracted = players |> List.filter (fun p -> (Player.contractOf p).IsSome)

        let free = players |> List.filter (fun p -> p.Affiliation = FreeAgent)

        let prospects =
            players
            |> List.filter (fun p ->
                match p.Affiliation with
                | YouthProspect _ -> true
                | _ -> false)

        let _retired = players |> List.filter (fun p -> p.Affiliation = Retired)

        let unemployedCoaches =
            gs.Staff.Values
            |> Seq.filter (fun s -> s.Status = StaffStatus.Unemployed && s.Role = HeadCoach)
            |> Seq.length

        let ages = contracted |> List.map (fun p -> Player.age gs.CurrentDate p)
        let skills = contracted |> List.map (fun p -> float p.CurrentSkill) |> List.sort

        let p90 =
            match skills with
            | [] -> 0.0
            | _ -> skills[min (skills.Length - 1) (int (ceil (0.9 * float skills.Length)) - 1)]

        let buckets =
            [ 16, 20; 21, 25; 26, 30; 31, 35; 36, 40; 41, 99 ]
            |> List.map (fun (lo, hi) ->
                let n = ages |> List.filter (fun a -> a >= lo && a <= hi) |> List.length
                sprintf "%d-%s=%d" lo (if hi = 99 then "+" else string hi) n)
            |> String.concat " "

        let best100 =
            players
            |> List.filter (fun p -> p.Affiliation <> Retired)
            |> List.sortByDescending (fun p -> p.CurrentSkill, p.Id)
            |> List.truncate 100

        let newBorn =
            best100
            |> List.filter (fun p -> p.Birthday.Year > startSeason - 16)
            |> List.length

        printfn
            "  population season=%d: contracted=%d free=%d freeShare=%.1f%% prospects=%d former=%d unemployedCoaches=%d"
            gs.Season
            contracted.Length
            free.Length
            (100.0 * float free.Length / float (max 1 contracted.Length))
            prospects.Length
            gs.FormerPlayers.Count
            unemployedCoaches

        printfn
            "  population season=%d: meanAge=%.2f ageHist[%s] skill[mean/p90]=%.1f/%.0f top100Generated=%d"
            gs.Season
            (average (ages |> List.map float))
            buckets
            (average skills)
            p90
            newBorn

    // Why the approach pass finds nobody: at the first Monday of a summer window, counts the AI clubs that clear each gate
    // the pass applies, in its order. Prospects are counted separately, since the squad ceiling is the gate in question.
    let private reportArrivalGates (balance: BalanceConfig) (gs: GameState) =
        let market = WorldEngineConfig.defaults.Market
        let start = DateTime(gs.Season, 7, 1)

        let monday =
            Seq.initInfinite (fun i -> start.AddDays(float i))
            |> Seq.find (fun d -> d.DayOfWeek = DayOfWeek.Monday)

        let state = { gs with CurrentDate = monday }

        let aiClubs =
            state.Clubs.Keys
            |> Seq.filter (fun c -> GameState.managedClub state <> Some c)
            |> List.ofSeq

        let contractedOf (clubId: ClubId) =
            GameState.getSquad clubId state
            |> List.filter (fun p -> (Player.contractOf p).IsSome)

        let inCrisis =
            aiClubs
            |> List.filter (fun c -> Finance.inCrisis state.Clubs[c].Finance)
            |> List.length

        let belowAll =
            aiClubs
            |> List.filter (fun c -> (GameState.getSquad c state).Length < market.TargetSquadMax)
            |> List.length

        let belowContracted =
            aiClubs
            |> List.filter (fun c -> (contractedOf c).Length < market.TargetSquadMax)
            |> List.length

        let withCoach =
            aiClubs
            |> List.filter (fun c -> (GameState.headCoach c state).IsSome)
            |> List.length

        let passing (clubId: ClubId) =
            let club = state.Clubs[clubId]

            ManagerAgent.targetsFor market WorldEngineConfig.defaults.People balance clubId state
            |> List.filter (fun target ->
                match state.Players.TryFind target.PlayerId with
                | Some player ->
                    match Player.clubOf player with
                    | Some seller when seller <> clubId ->
                        let sellerSquad = GameState.getSquad seller state

                        not (TransferNegotiation.sellWouldBreakSquad market sellerSquad player.Id)
                        && TransferNegotiation.canAfford
                            club
                            target.MaxFee
                            (TransferNegotiation.offerSalary market player)
                    | _ -> false
                | None -> false)
            |> List.length

        let withTargets =
            aiClubs
            |> List.filter (fun c ->
                not (ManagerAgent.targetsFor market WorldEngineConfig.defaults.People balance c state).IsEmpty)
            |> List.length

        let withPassing = aiClubs |> List.filter (fun c -> passing c > 0) |> List.length

        let needsAt (gap: int) =
            aiClubs
            |> List.filter (fun c ->
                let m = { market with QualityGapBelowXi = gap }
                not (SquadAnalysis.assessNeeds m (contractedOf c) |> List.isEmpty))
            |> List.length

        printfn
            "  arrivals-needs season=%d: clubsWithNeeds(gap %d)=%d clubsWithNeeds(gap 8)=%d"
            gs.Season
            market.QualityGapBelowXi
            (needsAt market.QualityGapBelowXi)
            (needsAt 8)

        // The free fill, gate by gate: the clubs in the fill band, those with a free agent above their floor and young
        // enough, and those that can also pay him.
        let fillBand =
            aiClubs
            |> List.filter (fun c ->
                state.Clubs[c].Kind = ClubKind.Professional
                && (let size = (contractedOf c).Length
                    size >= market.TargetSquadMin && size < market.FreeAgentFillSize))

        let free = GameState.freeAgents state |> List.ofSeq

        let candidatesFor (c: ClubId) =
            let floor = float (Club.medianSkill (contractedOf c)) * market.FillMinShareOfMedian

            free
            |> List.filter (fun p ->
                p.Status = Available
                && float p.CurrentSkill >= floor
                && Player.age monday p <= market.FreeAgentFillMaxAge)

        let room (c: ClubId) =
            state.Clubs[c].Finance.WageBudget - state.Clubs[c].Finance.WageCommitment

        let withCandidate = fillBand |> List.filter (fun c -> not (candidatesFor c).IsEmpty)

        let withAffordable =
            withCandidate
            |> List.filter (fun c ->
                candidatesFor c
                |> List.exists (fun p -> Finance.annualWage (Player.playerSalary p.CurrentSkill) <= room c))

        let sizes =
            aiClubs
            |> List.filter (fun c -> state.Clubs[c].Kind = ClubKind.Professional)
            |> List.map (fun c -> (contractedOf c).Length)

        printfn
            "  fill-gate season=%d: free=%d sizes[min/avg/max]=%d/%.1f/%d inFillBand=%d withCandidate=%d withAffordable=%d negativeRoom=%d"
            gs.Season
            free.Length
            (List.min sizes)
            (List.averageBy float sizes)
            (List.max sizes)
            fillBand.Length
            withCandidate.Length
            withAffordable.Length
            (aiClubs |> List.filter (fun c -> room c < Money.zero) |> List.length)

        printfn
            "  arrivals-gate season=%d (%s): aiClubs=%d withCoach=%d inCrisis=%d belowCeilingAll=%d belowCeilingContracted=%d withTargets=%d withPassingTargets=%d"
            gs.Season
            (monday.ToString("yyyy-MM-dd"))
            aiClubs.Length
            withCoach
            inCrisis
            belowAll
            belowContracted
            withTargets
            withPassing

    // One-off timing of the daily steps that run without fixtures. Each step runs on the same state three times, and
    // the median is kept; the weekly training step is divided by seven, since it runs once a week.
    let private median3 (work: unit -> unit) : float =
        let times =
            [ 1..3 ]
            |> List.map (fun _ ->
                let watch = Stopwatch.StartNew()
                work ()
                watch.Elapsed.TotalMilliseconds)
            |> List.sort

        times[1]

    let private timePhases (balance: BalanceConfig) (gs: GameState) (clock: WorldClock) =
        let date = gs.CurrentDate.AddDays(1.0)

        let ctx =
            WorldContext.create balance (WorldAgenda.eventsOn balance.World.Engine gs date) gs

        let financeAgents =
            gs.Clubs |> Map.toList |> List.map (fst >> ClubAgent.makeFinance ctx)

        let managerAgents =
            gs.Clubs |> Map.keys |> List.ofSeq |> List.map (ManagerAgent.make ctx)

        let finance =
            AgentTypes.mkPhase financeAgents (FinanceSupervisor.resolve ctx) Finance

        let approaches =
            AgentTypes.mkPhase managerAgents (TransferSupervisor.resolve ctx) PhaseTag.Transfer

        let steps: (string * (unit -> unit)) list =
            [ "training",
              (fun () ->
                  TrainingPhaseEngine.applyWeekly balance.Training balance.World.Engine.Infrastructure date gs
                  |> ignore)
              "confirm", (fun () -> CompetitionProgress.advance balance.World.Engine date gs |> ignore)
              "settle", (fun () -> FinancePhase.run ctx gs |> ignore)
              "transfer", (fun () -> TransferPhase.run ctx gs |> ignore)
              "advance", (fun () -> TransferSupervisor.advance ctx gs |> ignore)
              "approaches", (fun () -> approaches.Run clock gs |> ignore)
              "upkeep", (fun () -> SquadUpkeep.run ctx gs |> ignore)
              "finance", (fun () -> finance.Run clock gs |> ignore)
              "pulse", (fun () -> WorldPulse.run { ctx with DayEvents = [] } gs |> ignore) ]

        let timings =
            steps
            |> List.map (fun (name, work) ->
                let ms = median3 work
                name, (if name = "training" then ms / 7.0 else ms))

        printfn
            "  phases season=%d (ms per day, median of 3): %s total=%.2f"
            gs.Season
            (timings |> List.map (fun (n, t) -> sprintf "%s=%.2f" n t) |> String.concat " ")
            (timings |> List.sumBy snd)

    // One pass over the pulse's steps, in the order WorldPulse.runWithCadence runs them, with a stopwatch on each.
    let private timePulseSteps (gs: GameState) (date: DateTime) =
        let config = WorldPulseConfig.defaults
        let engine = WorldEngineConfig.defaults
        let econ = engine.Economy
        let times = ResizeArray<string * float>()
        let watch = Stopwatch.StartNew()

        let mark (name: string) =
            times.Add((name, watch.Elapsed.TotalMilliseconds))
            watch.Restart()

        let g1 = ResultsLedger.apply config date gs
        mark "ledger"
        let fresh = MatchFacts.newlyPlayed date g1
        let g2, pressureNews = Pressure.apply engine config date fresh g1
        mark "pressure"
        let g3, crisisNews = Pressure.financialCrisis econ date g2
        mark "crisis"
        let g4 = JobMarket.refresh config false date g3
        mark "jobmarket"
        let g5, milestoneNews = PlayerStories.milestones config date g4
        mark "milestones"
        let g6, marketNews = MarketStories.apply engine config date g5
        mark "market"

        // The shared reads every detector makes, timed alone, so a growing shared path shows apart from the detectors.
        let _ = MatchFacts.newlyPlayed date g6
        mark "newlyPlayedOnce"
        let _ = MatchFacts.topThree g6
        mark "topThreeOnce"

        let detectorNames =
            [ "scorelines"
              "streaks"
              "newLeader"
              "hatTricks"
              "scoringRuns"
              "clasicoPreviews"
              "returnsToHaunt" ]

        let detected =
            List.zip detectorNames (MatchStories.detectors engine config)
            |> List.collect (fun (name, detect) ->
                let found = detect g6 date
                mark name
                found)

        let candidates = pressureNews @ crisisNews @ detected @ milestoneNews @ marketNews

        NewsDesk.publish config date candidates g6
        |> MatchFacts.markProcessed fresh
        |> ignore

        mark "newsdesk"

        // The steps WorldPulse runs beside the match detectors, timed on the same state so growth shows by step.
        let _ = Rivalries.apply engine.Rivalry date fresh [] g6 |> fst

        mark "rivalriesApply"

        let _ = Situations.apply engine config [] fresh date g6 |> fst

        mark "situationsApply"
        let _ = PlayerStories.injuryReturns config date g6 |> fst
        mark "injuryReturns"
        let _ = AgendaStories.detect WorldEngineConfig.defaults [] date g6
        mark "agendaDetect"

        let fixtures = gs.Competitions.Values |> Seq.sumBy (fun c -> c.Fixtures.Count)

        let played =
            gs.Competitions.Values
            |> Seq.sumBy (fun c -> c.Fixtures.Values |> Seq.filter _.Played |> Seq.length)

        let spells = gs.Players.Values |> Seq.sumBy (fun p -> p.History.Length)

        printfn
            "  pulse-steps season=%d (ms, one pass): %s | comps=%d fixtures=%d played=%d news=%d processed=%d players=%d spells=%d ledgerRows=%d"
            gs.Season
            (times |> Seq.map (fun (n, t) -> sprintf "%s=%.2f" n t) |> String.concat " ")
            gs.Competitions.Count
            fixtures
            played
            gs.News.Length
            gs.PulseProcessed.Count
            gs.Players.Count
            spells
            (gs.Clubs.Values |> Seq.sumBy (fun c -> c.Finance.Ledger.Length))

    // Youth growth over one season, judged on the players the world generated after the start (not in the first state).
    // A prospect or free agent is trained only if his skill moved, so the gains of those two groups show whether
    // the training week reaches them at all.
    let private reportYouth
        (initialIds: Set<FootballEngine.PlayerId>)
        (start: GameState)
        (finish: GameState)
        (next: GameState)
        =
        let generated (id: PlayerId) = not (initialIds.Contains id)

        let pairs =
            start.Players
            |> Map.toList
            |> List.choose (fun (id, p0) ->
                match finish.Players.TryFind id with
                | Some p1 when generated id -> Some(p0, p1, Player.age start.CurrentDate p0)
                | _ -> None)

        let gapOf (p: Player) = p.PotentialSkill - p.CurrentSkill

        let gain (p0: Player, p1: Player, _: int) =
            float (p1.CurrentSkill - p0.CurrentSkill)

        let young =
            pairs
            |> List.filter (fun (p0, _, age) -> age >= 16 && age <= 21 && gapOf p0 >= 30)

        let belowSixth =
            young
            |> List.filter (fun (p0, p1, _) -> float (p1.CurrentSkill - p0.CurrentSkill) < float (gapOf p0) / 6.0)
            |> List.length

        let meanGain (xs: (Player * Player * int) list) =
            if xs.IsEmpty then 0.0 else xs |> List.averageBy gain

        let meanGapSixth (xs: (Player * Player * int) list) =
            if xs.IsEmpty then
                0.0
            else
                xs |> List.averageBy (fun (p0, _, _) -> float (gapOf p0) / 6.0)

        let prospects =
            pairs
            |> List.filter (fun (p0, _, _) ->
                match p0.Affiliation with
                | YouthProspect _ -> true
                | _ -> false)

        let free = pairs |> List.filter (fun (p0, _, _) -> p0.Affiliation = FreeAgent)

        let trained xs =
            xs |> List.filter (fun g -> gain g > 0.0) |> List.length

        printfn
            "  youth season=%d: gap>=30 aged16-21 n=%d belowGapSixth=%.1f%% meanGain=%.2f meanGapSixth=%.2f | prospects n=%d trained=%d meanGain=%.2f | free n=%d trained=%d meanGain=%.2f"
            start.Season
            young.Length
            (100.0 * float belowSixth / float (max 1 young.Length))
            (meanGain young)
            (meanGapSixth young)
            prospects.Length
            (trained prospects)
            (meanGain prospects)
            free.Length
            (trained free)
            (meanGain free)

        let ages =
            next.Players
            |> Map.values
            |> Seq.filter (fun p -> generated p.Id)
            |> Seq.map (fun p -> Player.age next.CurrentDate p, p)
            |> Seq.filter (fun (age, _) -> age >= 16 && age <= 24)
            |> List.ofSeq

        let byAge =
            [ 16..24 ]
            |> List.map (fun age ->
                let group = ages |> List.filter (fun (a, _) -> a = age) |> List.map snd

                if group.IsEmpty then
                    sprintf "%d:-" age
                else
                    sprintf
                        "%d:%.0f/%.0f(%d)"
                        age
                        (group |> List.averageBy (fun p -> float p.CurrentSkill))
                        (group |> List.averageBy (fun p -> float p.PotentialSkill))
                        group.Length)
            |> String.concat " "

        printfn "  youth-age season=%d: cur/pot by age %s" next.Season byAge

    // Clubs with no keeper under contract: how many keepers the free pool holds, and what became of the club's own
    // keepers (contracted elsewhere, retired, free, or still on the club's list).
    let private reportKeeperGaps (gs: GameState) =
        let freeKeepers =
            gs.Players.Values
            |> Seq.filter (fun p -> p.Position = GK && p.Affiliation = FreeAgent)
            |> Seq.length

        let freeStatus =
            gs.Players.Values
            |> Seq.filter (fun p -> p.Position = GK && p.Affiliation = FreeAgent)
            |> Seq.countBy (fun p -> sprintf "%A" p.Status)
            |> Seq.map (fun (k, n) -> sprintf "%s=%d" k n)
            |> String.concat ","

        for clubId in gs.Clubs.Keys do
            let contractedKeepers =
                GameState.getSquad clubId gs
                |> List.filter (fun p -> p.Position = GK && (Player.contractOf p).IsSome)
                |> List.length

            if contractedKeepers = 0 then
                let rows =
                    gs.Players.Values
                    |> Seq.filter (fun p -> p.Position = GK && Player.clubOf p = Some clubId)
                    |> Seq.map (fun p -> sprintf "%d:%A" (int p.Id) p.Affiliation)
                    |> List.ofSeq

                printfn
                    "  keeper-gap season=%d club=%d freeKeepers=%d freeStatus=[%s] clubKeeperRows=[%s]"
                    gs.Season
                    (int clubId)
                    freeKeepers
                    freeStatus
                    (String.concat "; " rows)

                let monday =
                    Seq.initInfinite (fun i -> gs.CurrentDate.AddDays(float i))
                    |> Seq.find (fun d -> d.DayOfWeek = DayOfWeek.Monday)

                let onMonday = { gs with CurrentDate = monday }

                let trial =
                    SquadUpkeep.run
                        (WorldContext.create (WeightMergeSettings.mergeWithOverridesSave None) [] onMonday)
                        onMonday

                let trialKeepers =
                    GameState.getSquad clubId trial
                    |> List.filter (fun p -> p.Position = GK && (Player.contractOf p).IsSome)
                    |> List.length


                printfn
                    "  keeper-gap-trial season=%d club=%d monday=%s contractedKeepersAfterUpkeep=%d"
                    gs.Season
                    (int clubId)
                    (monday.ToString("yyyy-MM-dd"))
                    trialKeepers

                let c = gs.Clubs[clubId]
                let squadNow = GameState.getSquad clubId gs
                let contractedNow = squadNow |> List.filter (fun p -> (Player.contractOf p).IsSome)

                printfn
                    "  keeper-gap-detail season=%d club=%d squad=%d contracted=%d budget=%M commit=%M cash=%M freeGkAvailable=%d"
                    gs.Season
                    (int clubId)
                    squadNow.Length
                    contractedNow.Length
                    c.Finance.WageBudget
                    c.Finance.WageCommitment
                    c.Finance.Cash
                    (gs.Players.Values
                     |> Seq.filter (fun p -> p.Position = GK && p.Affiliation = FreeAgent && p.Status = Available)
                     |> Seq.length)


    // Crisis and youth signings of one season: the clubs in crisis or strained at its end, the insolvency violations
    // the invariants report, and the free agents aged 21 or under who were contracted over the season (the development
    // signings, plus any other youngster a club signed).
    let private reportCrisis (config: WorldEngineConfig) (start: GameState) (finish: GameState) =
        let levels = finish.Clubs.Values |> Seq.map Economy.crisisLevel |> List.ofSeq
        let crisis = levels |> List.filter (fun l -> l = Economy.Crisis) |> List.length
        let strained = levels |> List.filter (fun l -> l = Economy.Strained) |> List.length

        let insolventCount (gs: GameState) =
            WorldInvariants.check config gs
            |> List.filter (fun v -> v.Code = "INSOLVENT")
            |> List.length

        // The season's closing accounts put the insolvent clubs into administration, so the season ends with them settled.
        let beforeClose = insolventCount finish

        let insolvent =
            insolventCount (Administration.closeAccounts config WorldPulseConfig.defaults finish)

        let youthSignings =
            start.Players
            |> Map.toList
            |> List.filter (fun (id, p0) ->
                p0.Affiliation = FreeAgent
                && Player.age start.CurrentDate p0 <= 21
                && (match finish.Players.TryFind id with
                    | Some p1 -> (Player.contractOf p1).IsSome
                    | None -> false))
            |> List.length

        printfn
            "  crisis season=%d: crisis=%d strained=%d insolvent=%d (before closing %d) youngFreeSignings=%d"
            start.Season
            crisis
            strained
            insolvent
            beforeClose
            youthSignings

    // The free-agent pool by age and by skill against the median contracted skill, plus the mean club cash: where the
    // unsigned players sit, and whether the clubs have the money to sign them.
    let private reportFreePool (gs: GameState) =
        let contracted =
            gs.Players.Values
            |> Seq.filter (fun p -> (Player.contractOf p).IsSome)
            |> List.ofSeq

        let free =
            gs.Players.Values
            |> Seq.filter (fun p -> p.Affiliation = FreeAgent)
            |> List.ofSeq

        let median =
            match contracted |> List.map _.CurrentSkill |> List.sort with
            | [] -> 1.0
            | sorted -> float sorted[sorted.Length / 2]

        let age (p: Player) = Player.age gs.CurrentDate p
        let relative (p: Player) = float p.CurrentSkill / median

        let ageBucket (p: Player) =
            let a = age p

            if a <= 21 then "<=21"
            elif a <= 27 then "22-27"
            elif a <= 31 then "28-31"
            else ">=32"

        let skillBucket (p: Player) =
            let r = relative p

            if r < 0.8 then "<0.8"
            elif r < 1.0 then "0.8-1.0"
            else ">=1.0"

        let count (key: Player -> string) (keys: string list) =
            keys
            |> List.map (fun k -> sprintf "%s=%d" k (free |> List.filter (fun p -> key p = k) |> List.length))
            |> String.concat " "

        let strongOldish =
            free |> List.filter (fun p -> relative p >= 0.8 && age p <= 31) |> List.length

        let meanCash =
            if gs.Clubs.IsEmpty then
                0.0
            else
                gs.Clubs.Values |> Seq.averageBy (fun c -> Money.toFloat c.Finance.Cash / 1e6)

        printfn
            "  free-pool season=%d: n=%d age[%s] skill[%s] median=%.0f strongAndUnder32=%d meanCashM=%.1f"
            gs.Season
            free.Length
            (count ageBucket [ "<=21"; "22-27"; "28-31"; ">=32" ])
            (count skillBucket [ "<0.8"; "0.8-1.0"; ">=1.0" ])
            median
            strongOldish
            meanCash

    // How the roll decided the population: the renewal verdicts are read from the state the roll started from, so the
    // report counts the decisions the renewals made; the other counts compare the two states the roll bridged.
    let private reportFlows (before: GameState) (after: GameState) =
        let config = WorldEngineConfig.defaults.Population

        let verdicts =
            Population.renewalVerdicts config before.Season before.CurrentDate before

        let count (verdict: RenewalVerdict) =
            verdicts |> Map.filter (fun _ v -> v = verdict) |> Map.count

        let renewed =
            verdicts
            |> Map.filter (fun _ v -> v = RenewalVerdict.Wanted)
            |> Map.keys
            |> Seq.filter (fun id ->
                match after.Players.TryFind id |> Option.bind (fun p -> Player.contractOf p) with
                | Some c -> c.ExpiryYear > before.Season
                | None -> false)
            |> Seq.length

        // Refusals counted by what actually refused them: the unrest kind, and whether the club's listing is on.
        let refusalCauses =
            verdicts
            |> Map.filter (fun _ v -> v = RenewalVerdict.Refuses)
            |> Map.keys
            |> Seq.choose (fun id -> before.Players.TryFind id)
            |> Seq.map (fun p ->
                let kind =
                    match p.Mood.Unrest with
                    | Some reason -> sprintf "%A" reason
                    | None -> "none"

                if p.Mood.TransferListed then kind + "+listed" else kind)
            |> Seq.countBy id
            |> Seq.sortBy fst
            |> Seq.map (fun (k, n) -> sprintf "%s=%d" k n)
            |> String.concat ","

        let prospects =
            before.Players.Values
            |> Seq.choose (fun p ->
                match p.Affiliation with
                | YouthProspect _ -> Some p.Id
                | _ -> None)
            |> List.ofSeq

        let afterAffiliation (id: PlayerId) =
            after.Players.TryFind id |> Option.map _.Affiliation

        let promoted =
            prospects
            |> List.filter (fun id ->
                match afterAffiliation id with
                | Some(Contracted _) -> true
                | _ -> false)
            |> List.length

        let released =
            prospects
            |> List.filter (fun id -> afterAffiliation id = Some FreeAgent)
            |> List.length

        let stale =
            before.Players
            |> Map.filter (fun _ p -> p.Affiliation = FreeAgent)
            |> Map.keys
            |> List.ofSeq

        let staleRetired =
            stale
            |> List.filter (fun id -> afterAffiliation id = Some Retired)
            |> List.length

        let leftWorld =
            stale
            |> List.filter (fun id -> after.FormerPlayers.TryFind id |> Option.exists _.LeftFootball)
            |> List.length

        printfn
            "  flows season=%d: expiring=%d renewed=%d notWanted=%d tooOld=%d refused=%d noWageRoom=%d promoted=%d released=%d staleRetired=%d leftWorld=%d"
            before.Season
            verdicts.Count
            renewed
            (count NotWanted)
            (count TooOld)
            (count Refuses)
            (count RenewalVerdict.Wanted - renewed)
            promoted
            released
            staleRetired
            leftWorld

        printfn "  flows season=%d: refusalCauses=[%s]" before.Season refusalCauses

    // Arrivals per club are the season's transfers in plus free signings; the target band is judged on that count.
    let private reportMarket (gs: GameState) (timing: SeasonTiming) =
        let clubs = gs.Clubs.Count

        let arrivalCounts =
            gs.Clubs.Keys
            |> Seq.map (fun id -> defaultArg (timing.ArrivalsPerClub.TryFind id) 0)
            |> List.ofSeq

        let perClub = float (timing.Transfers + timing.FreeSignings) / float (max 1 clubs)

        let contracted =
            gs.Players.Values
            |> Seq.filter (fun p -> (Player.contractOf p).IsSome)
            |> Seq.length

        let free =
            gs.Players.Values
            |> Seq.filter (fun p -> p.Affiliation = FreeAgent)
            |> Seq.length

        let keepers =
            gs.Clubs.Keys
            |> Seq.filter (fun id ->
                GameState.getSquad id gs
                |> List.filter (fun p -> p.Position = GK)
                |> List.length < 2)
            |> Seq.length

        printfn
            "  market season=%d: transfers=%d (aiToAi=%d involvingUser=%d) fees=%.1fM freeSignings=%d releases=%d arrivals/club=%.2f arrivals/club[min/max]=%d/%d"
            gs.Season
            timing.Transfers
            (timing.Transfers - timing.InvolvingUser)
            timing.InvolvingUser
            (Money.toFloat timing.Fees / 1e6)
            timing.FreeSignings
            timing.Releases
            perClub
            (if arrivalCounts.IsEmpty then 0 else List.min arrivalCounts)
            (if arrivalCounts.IsEmpty then 0 else List.max arrivalCounts)

        printfn
            "  market season=%d: openNegotiations=%d freeAgents=%d contracted=%d freeShare=%.1f%% clubsUnderTwoKeepers=%d"
            gs.Season
            (gs.PendingNegotiations.Values
             |> Seq.filter (fun n -> not (Negotiation.isClosed n))
             |> Seq.length)
            free
            contracted
            (100.0 * float free / float (max 1 contracted))
            keepers

    /// People and rivalries of one season: the rivalries above the clasico line per league and in all, and the news the
    /// season made of homecomings, revenge stories and poached coaches. Only news published since the season began counts.
    let private reportPeople (startGs: GameState) (gs: GameState) =
        let rivalry = WorldEngineConfig.defaults.Rivalry
        let fresh = gs.News |> List.filter (fun n -> NewsId.value n.Id >= startGs.Ids.News)

        let count (pick: NewsKind -> bool) =
            fresh |> List.filter (fun n -> pick n.Kind) |> List.length

        let hot =
            gs.Rivalries.Values
            |> Seq.filter (fun r -> r.Heat >= rivalry.ClasicoHeat)
            |> List.ofSeq

        let leagues =
            gs.Competitions.Values
            |> Seq.filter (fun c ->
                match c.Type with
                | NationalLeague _ -> true
                | _ -> false)
            |> Seq.sortBy _.Id
            |> List.ofSeq

        let perLeague =
            leagues
            |> List.map (fun c ->
                let members = Set.ofList c.ClubIds

                let rivals =
                    hot
                    |> List.filter (fun r -> members.Contains(fst r.Clubs) && members.Contains(snd r.Clubs))
                    |> List.length

                rivals, c.ClubIds.Length)

        let clubs = perLeague |> List.sumBy snd

        let homecomings =
            count (function
                | NewsKind.Homecoming _ -> true
                | _ -> false)

        let haunts =
            count (function
                | NewsKind.ReturnsToHaunt _ -> true
                | _ -> false)

        let poached =
            count (function
                | NewsKind.CoachPoached _ -> true
                | _ -> false)

        let leagueCounts =
            perLeague |> List.map (fun (r, _) -> string r) |> String.concat ","

        printfn
            "  people season=%d: rivalries>=%.0f=%d perLeague=[%s] clubs=%d homecomings=%d returnsToHaunt=%d coachPoached=%d"
            gs.Season
            rivalry.ClasicoHeat
            hot.Length
            leagueCounts
            clubs
            homecomings
            haunts
            poached

        // The hottest pairs inside each league, whether or not they crossed the clasico line: shows how close a league
        // comes to a rivalry when it has none.
        let topHeat =
            leagues
            |> List.map (fun c ->
                let members = Set.ofList c.ClubIds

                gs.Rivalries.Values
                |> Seq.filter (fun r -> members.Contains(fst r.Clubs) && members.Contains(snd r.Clubs))
                |> Seq.map _.Heat
                |> Seq.sortDescending
                |> Seq.truncate 3
                |> Seq.map (sprintf "%.1f")
                |> String.concat "/")
            |> String.concat " | "

        printfn "  rivalry-top-heat season=%d: %s" gs.Season topHeat

    let private reportNews (gs: GameState) =
        let kinds =
            gs.News |> List.countBy (fun n -> caseName n.Kind) |> List.sortByDescending snd

        printfn "  news kinds: %s" (kinds |> List.map (fun (k, n) -> $"{k}={n}") |> String.concat ", ")

    let private reportViolations
        (config: WorldEngineConfig)
        (startedWith: Map<FootballEngine.CompetitionId, int>)
        (gs: GameState)
        =
        // The roll closes the season's accounts before anything else, so a club made insolvent by a payment after the
        // last day's month-end close is in administration before the next season starts; the check reads that state.
        let closed = Administration.closeAccounts config WorldPulseConfig.defaults gs

        let violations =
            WorldInvariants.check config closed
            @ WorldInvariants.leagueSize startedWith closed

        if violations.IsEmpty then
            printfn "  invariant violations: none"
        else
            printfn "  invariant violations: %d" violations.Length

            for code, group in violations |> List.groupBy (fun v -> v.Code) |> List.sortBy fst do
                printfn "    %s: %d" code group.Length

                for v in group |> List.truncate 3 do
                    printfn "      %s %s" v.Entity v.Detail

    /// Average ranks for tied values, so a tie neither favours nor penalises either side.
    let private averageRanks (values: float list) : float list =
        let indexed = values |> List.indexed |> List.sortBy snd

        indexed
        |> List.groupBy snd
        |> List.collect (fun (value, group) ->
            let first = indexed |> List.findIndex (fun (_, v) -> v = value)
            let average = float (first + 1) + float (group.Length - 1) / 2.0
            group |> List.map (fun (i, _) -> i, average))
        |> List.sortBy fst
        |> List.map snd

    /// Spearman rank correlation: the Pearson correlation of the two rankings.
    let private spearman (pairs: (float * float) list) : float =
        let xs = pairs |> List.map fst |> averageRanks
        let ys = pairs |> List.map snd |> averageRanks
        let mx, my = average xs, average ys

        let cov = List.map2 (fun x y -> (x - mx) * (y - my)) xs ys |> List.sum
        let vx = xs |> List.sumBy (fun x -> (x - mx) ** 2.0)
        let vy = ys |> List.sumBy (fun y -> (y - my) ** 2.0)

        if vx = 0.0 || vy = 0.0 then nan else cov / sqrt (vx * vy)

    /// Reputation against the world start, the clubs that changed league level, the administrations of the season that
    /// just closed, and at the closing season's end, the start second-tier clubs that finished in the top half of the top flight.
    let private reportReputation
        (start: GameState)
        (startLevels: Map<ClubId, int>)
        (finish: GameState)
        (rolled: GameState)
        =
        let pairs =
            start.Clubs.Values
            |> Seq.choose (fun c ->
                rolled.Clubs
                |> Map.tryFind c.Id
                |> Option.map (fun now -> float c.Reputation, float now.Reputation))
            |> List.ofSeq

        let levelsNow = Economy.leagueIndex rolled |> Map.map (fun _ (level, _) -> level)

        let changed =
            startLevels
            |> Map.filter (fun id level ->
                match Map.tryFind id levelsNow with
                | Some now -> now <> level
                | None -> false)
            |> Map.count

        let closing = rolled.Season - 1

        let administeredClubs =
            rolled.Clubs.Values
            |> Seq.filter (fun c ->
                c.LastAdministration
                |> Option.exists (fun d -> d >= DateTime(closing, 7, 1) && d < DateTime(closing + 1, 7, 1)))
            |> Seq.map (fun c -> $"{c.Name}#{c.Id}")
            |> List.ofSeq

        printfn
            "  reputation season=%d: spearman=%.3f movedLevel=%d administrations=%d %s"
            closing
            (spearman pairs)
            changed
            administeredClubs.Length
            (if administeredClubs.IsEmpty then
                 ""
             else
                 String.concat ", " administeredClubs)

        // The second tier's start clubs in the top flight, judged on the closing table.
        let topTable =
            finish.Competitions
            |> Map.values
            |> Seq.tryFind (fun c ->
                match c.Type with
                | NationalLeague(LeagueLevel 0, _) -> true
                | _ -> false)

        match topTable with
        | Some table ->
            let ranked =
                Competition.rankedStandings table |> List.mapi (fun i (id, _) -> id, i + 1)

            let half = table.ClubIds.Length / 2

            let risers =
                ranked
                |> List.filter (fun (id, rank) -> rank <= half && startLevels |> Map.tryFind id = Some 1)

            printfn
                "  second-tier-top-half season=%d: %d of %d second-tier start clubs in the top half (%s)"
                closing
                risers.Length
                (startLevels |> Map.filter (fun _ l -> l = 1) |> Map.count)
                (risers
                 |> List.map (fun (id, rank) ->
                     let name =
                         finish.Clubs |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue "?"

                     $"{name}#{rank}")
                 |> String.concat ", ")
        | None -> ()

    /// The followed league's final table, the user's club marked, and the user's own season in every competition.
    let private reportLeagueTable (gs: GameState) =
        match
            FootballEngine.World.Pulse.AgendaStories.followedLeague gs
            |> Option.bind gs.Competitions.TryFind
        with
        | None -> ()
        | Some comp ->
            let name (id: ClubId) =
                gs.Clubs
                |> Map.tryFind id
                |> Option.map _.Name
                |> Option.defaultValue (string id)

            printfn "  table season=%d %s:" gs.Season comp.Name

            Competition.rankedStandings comp
            |> List.iteri (fun index (id, s) ->
                printfn
                    "    %2d %-26s %2d %2d-%2d-%2d %3d:%-3d %3d%s"
                    (index + 1)
                    (name id)
                    s.Played
                    s.Won
                    s.Drawn
                    s.Lost
                    s.GoalsFor
                    s.GoalsAgainst
                    s.Points
                    (if id = gs.UserClubId then "  <- user" else "")

                let xi =
                    gs.Clubs
                    |> Map.tryFind id
                    |> Option.map (fun c ->
                        c.Squad
                        |> List.choose gs.Players.TryFind
                        |> List.map _.CurrentSkill
                        |> List.sortDescending
                        |> List.truncate 11
                        |> List.map float
                        |> List.average)
                    |> Option.defaultValue 0.0

                let rep =
                    gs.Clubs
                    |> Map.tryFind id
                    |> Option.map (fun c -> c.Reputation)
                    |> Option.defaultValue 0

                printfn "       top11=%.1f rep=%d" xi rep)

            printfn "  career season=%d: %A" gs.Season (List.rev gs.CareerHistory)

            if gs.Clubs.ContainsKey gs.UserClubId then
                for c in gs.Competitions.Values do
                    let mine =
                        c.Fixtures.Values
                        |> Seq.filter (fun f ->
                            f.Played && (f.HomeClubId = gs.UserClubId || f.AwayClubId = gs.UserClubId))
                        |> Seq.sortBy _.ScheduledDate
                        |> List.ofSeq

                    if not mine.IsEmpty then
                        let line =
                            mine
                            |> List.map (fun f ->
                                let home = f.HomeClubId = gs.UserClubId

                                let us, them =
                                    match f.HomeScore, f.AwayScore with
                                    | Some h, Some a -> (if home then h, a else a, h)
                                    | _ -> 0, 0

                                let r =
                                    if us > them then "W"
                                    elif us = them then "D"
                                    else "L"

                                sprintf "%s%d-%d" r us them)
                            |> String.concat " "

                        printfn "  user season=%d %s: %s" gs.Season c.Name line

    let run
        (seasons: int)
        (seed: uint64)
        (withUser: bool)
        (userClub: string option)
        (countries: string list)
        (keep: bool)
        : int =
        keepUser <- keep

        let config = WorldEngineConfig.defaults
        let modsDir = Path.Combine(Path.GetTempPath(), "fe-soak-nomods")
        Directory.CreateDirectory modsDir |> ignore

        match ModPackageFile.loadInstalledPackages (findBuiltins ()) modsDir [] [] with
        | Error error ->
            eprintfn "could not load the shipped data: %A" error.Diagnostics
            1
        | Ok resolved ->
            let primary, secondary =
                match countries with
                | head :: tail -> head, tail
                | [] -> "ARG", []

            match WorldGen.generateNewGame resolved seed (DateTime(2026, 7, 1)) primary "Soak" secondary with
            | Error error ->
                eprintfn "could not generate the world: %A" error.Diagnostics
                1
            | Ok generated ->
                // Without a user club every fixture uses the quick model, so the soak never waits on a manager.
                let initial =
                    match userClub with
                    | Some name ->
                        let club =
                            generated.Clubs.Values
                            |> Seq.find (fun c ->
                                c.Kind = ClubKind.Professional
                                && c.Name.Contains(name, StringComparison.OrdinalIgnoreCase))

                        match ManagerCommands.startCareer club.Id None generated with
                        | Ok gs -> gs
                        | Error e -> failwithf "could not start a career at %s: %A" club.Name e
                    | None when withUser -> generated
                    | None ->
                        { generated with
                            UserClubId = ClubId(-1) }

                let balance = WeightMergeSettings.mergeWithOverridesSave None
                let startSeason = initial.Season
                let mutable gs = initial
                let mutable clock = WorldClockOps.init ()
                let mutable exitCode = 0

                printfn
                    "world soak: seasons=%d seed=0x%X userClub=%b countries=%s"
                    seasons
                    seed
                    (withUser || userClub.IsSome)
                    (String.concat "," countries)

                report "start" gs clock None
                reportPopulation startSeason gs
                reportEconomy config.Economy "start" gs

                let mutable season = 1
                let mutable newsDaysTotal = 0
                let mutable windowDaysTotal = 0
                let initialIds = initial.Players.Keys |> Set.ofSeq
                let startLevels = Economy.leagueIndex initial |> Map.map (fun _ (level, _) -> level)
                let leagueSizesAtStart = WorldInvariants.leagueSizes initial

                while exitCode = 0 && season <= seasons do
                    if season <= 6 then
                        reportArrivalGates balance gs

                    if season = 2 || season = seasons then
                        timePhases balance gs clock
                        timePulseSteps gs (gs.CurrentDate.AddDays(1.0))

                    let startGs = gs
                    FootballEngine.World.Pulse.Rivalries.resetHeatTally ()

                    match
                        FootballEngine.World.Pulse.AgendaStories.followedLeague gs
                        |> Option.bind gs.Competitions.TryFind
                    with
                    | Some comp ->
                        printfn
                            "  followed-league season=%d: %s clubs=%d fixtures=%d userClub=%d inLeague=%b"
                            gs.Season
                            comp.Name
                            comp.ClubIds.Length
                            (comp.Fixtures.Count)
                            (int gs.UserClubId)
                            (List.contains gs.UserClubId comp.ClubIds)
                    | None -> printfn "  followed-league season=%d: none" gs.Season

                    match playSeason balance config gs clock with
                    | Error message ->
                        printfn "FAIL season %d %s" gs.Season message
                        exitCode <- 1
                    | Ok played ->
                        gs <- played.State
                        clock <- played.Clock
                        report $"end-s{season}" gs clock (Some played.Timing)

                        let professional =
                            gs.Clubs.Values
                            |> Seq.filter (fun c -> c.Kind = ClubKind.Professional)
                            |> Seq.length

                        printfn
                            "  crisis-any season=%d: clubs=%d of %d (%.1f%%)"
                            gs.Season
                            played.Timing.CrisisClubs
                            professional
                            (100.0 * float played.Timing.CrisisClubs / float (max 1 professional))

                        printfn
                            "  league-news season=%d: %d/%d days (%.1f%%)"
                            gs.Season
                            played.Timing.LeagueNewsDays
                            played.Timing.WindowDays
                            (100.0 * float played.Timing.LeagueNewsDays
                             / float (max 1 played.Timing.WindowDays))

                        printfn
                            "  league-news-kinds season=%d: %s"
                            gs.Season
                            (played.Timing.NewsKinds
                             |> List.sortByDescending snd
                             |> List.map (fun (tag, count) -> sprintf "%s=%d" tag count)
                             |> String.concat " ")

                        printfn
                            "  league-news-quiet season=%d (days from the nearest round, 7 = a week or more): %s"
                            gs.Season
                            (played.Timing.QuietByGap
                             |> List.map (fun (gap, count) -> sprintf "%d=%d" gap count)
                             |> String.concat " ")

                        let heat = FootballEngine.World.Pulse.Rivalries.heatTally ()

                        printfn
                            "  rivalry-heat season=%d: %s"
                            gs.Season
                            (heat
                             |> List.sortByDescending snd
                             |> List.map (fun (source, amount) -> sprintf "%A=%.1f" source amount)
                             |> String.concat " ")

                        newsDaysTotal <- newsDaysTotal + played.Timing.LeagueNewsDays
                        windowDaysTotal <- windowDaysTotal + played.Timing.WindowDays
                        reportEconomy config.Economy $"end-s{season}" gs
                        reportNews gs
                        reportLeagueTable gs
                        reportViolations config leagueSizesAtStart gs

                        printfn
                            "  haunt season=%d: goalsAgainstUser=%d byAnySpell=%d byHomeRule=%d returnsToHauntStories=%d"
                            gs.Season
                            played.Timing.HauntGoals
                            played.Timing.HauntFormer
                            played.Timing.HauntHome
                            played.Timing.HauntStories

                        printfn
                            "  national season=%d: teams=%d matches=%d callUpWindows=%d calledUp=%d caps=%d goals=%d"
                            gs.Season
                            (gs.Clubs.Values
                             |> Seq.filter (fun club -> club.Kind <> ClubKind.Professional)
                             |> Seq.length)
                            played.Timing.NationalMatches
                            played.Timing.CallUpWindows
                            played.Timing.CalledUp
                            (gs.InternationalRecords.Values |> Seq.sumBy _.InternationalCaps)
                            (gs.InternationalRecords.Values |> Seq.sumBy _.InternationalGoals)

                        reportMarket gs played.Timing
                        reportPopulation startSeason gs

                        let rolled = WorldRunner.advanceToNextSeasonWithBalance balance clock gs

                        reportReputation initial startLevels gs rolled.NextSeasonGs

                        reportFlows gs rolled.NextSeasonGs
                        reportYouth initialIds startGs gs rolled.NextSeasonGs
                        reportCrisis config startGs gs
                        reportInternationals gs
                        reportLedgerByLevel gs.Season (Economy.leagueIndex gs |> Map.map (fun _ (level, _) -> level)) gs
                        reportPeople startGs rolled.NextSeasonGs

                        // The season's prize is paid by the roll, so the roll's own postings belong to the season.
                        tallyRevenue played.Income played.Seen rolled.NextSeasonGs

                        let incomeParts =
                            played.Income
                            |> Seq.sortBy _.Key
                            |> Seq.map (fun kv -> sprintf "%s=%.1fM" kv.Key (Money.toFloat kv.Value / 1e6))
                            |> List.ofSeq

                        printfn
                            "  income season=%d: %s"
                            gs.Season
                            (if incomeParts.IsEmpty then
                                 "none"
                             else
                                 String.concat " " incomeParts)

                        reportDebtors config.Economy gs.Season gs rolled.NextSeasonGs
                        reportChronicle gs.Season rolled.NextSeasonGs
                        gs <- rolled.NextSeasonGs
                        clock <- rolled.NextSeasonClock
                        report $"roll-s{season}" gs clock None
                        reportPopulation startSeason gs
                        reportFreePool gs
                        reportKeeperGaps gs
                        reportEconomy config.Economy $"roll-s{season}" gs
                        season <- season + 1

                printfn
                    "league-news total: %d/%d days (%.1f%%) over %d seasons"
                    newsDaysTotal
                    windowDaysTotal
                    (100.0 * float newsDaysTotal / float (max 1 windowDaysTotal))
                    (season - 1)

                exitCode
