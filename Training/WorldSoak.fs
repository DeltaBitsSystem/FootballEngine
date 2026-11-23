namespace Training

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

/// Runs the shipped world through the real daily loop and prints what the seasons did to it.
module WorldSoak =

    /// A season that has not finished by this many days is a stuck calendar, not a long one.
    let private maxDaysPerSeason = 400

    type private SeasonTiming =
        { Days: int
          Seconds: float
          DayMs: float list
          CoachChanges: int
          Transfers: int }

    type private SeasonPlay =
        { State: GameState
          Clock: WorldClock
          Timing: SeasonTiming
          Income: Dictionary<string, decimal>
          Seen: Dictionary<ClubId, uint64> }

    let private findBuiltins () : string =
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
        (FSharpValue.GetUnionFields(kind, typeof<NewsKind>) |> fst).Name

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
    let private tallyRevenue (income: Dictionary<string, decimal>) (seen: Dictionary<ClubId, uint64>) (gs: GameState) =
        for clubId, club in Map.toSeq gs.Clubs do
            let since =
                match seen.TryGetValue clubId with
                | true, id -> id
                | _ -> 0UL

            for entry in club.Finance.Ledger do
                if entry.Id >= since then
                    for posting in entry.Credits do
                        match posting.Account with
                        | RevenueAccount name ->
                            let total =
                                match income.TryGetValue name with
                                | true, value -> value
                                | _ -> 0m

                            income[name] <- total + posting.Amount
                        | _ -> ()

            seen[clubId] <- club.Finance.NextLedgerId

    let private playSeason
        (balance: BalanceConfig)
        (config: WorldEngineConfig)
        (start: GameState)
        (startClock: WorldClock)
        : Result<SeasonPlay, string> =
        let coachesBefore = headCoaches start
        let newsStart = start.NextNewsId
        let nextStart = WorldInvariants.seasonStart config (start.Season + 1)
        let dayMs = ResizeArray<float>()
        let income = Dictionary<string, decimal>()
        let seen = Dictionary<ClubId, uint64>()
        // Entries already posted before the season are not its income, so counting starts from the next ledger id.
        for clubId, club in Map.toSeq start.Clubs do
            seen[clubId] <- club.Finance.NextLedgerId

        let mutable gs = start
        let mutable clock = startClock
        let mutable failure: string option = None

        while failure.IsNone
              && not (seasonComplete gs)
              && dayMs.Count < maxDaysPerSeason
              && gs.CurrentDate.AddDays 1.0 < nextStart do
            let watch = Stopwatch.StartNew()

            match WorldScheduler.executeDayWithBalance (balance, RunThroughMatches, clock, gs) with
            | Ok day ->
                gs <- day.State
                clock <- day.Clock
            | Error f ->
                failure <- Some(sprintf "phase %A: %s" f.Phase f.Message)
                gs <- f.State
                clock <- f.Clock

            tallyRevenue income seen gs
            dayMs.Add watch.Elapsed.TotalMilliseconds

        match failure with
        | Some message -> Error message
        | None ->
            let coachChanges =
                headCoaches gs
                |> Map.filter (fun clubId coach -> coachesBefore.TryFind clubId |> Option.flatten <> coach)
                |> Map.count

            let transfers =
                gs.News
                |> List.filter (fun n -> n.Id >= newsStart)
                |> List.filter (fun n ->
                    match n.Kind with
                    | NewsKind.TransferDone _ -> true
                    | _ -> false)
                |> List.length

            let timing =
                { Days = dayMs.Count
                  Seconds = (dayMs |> Seq.sum) / 1000.0
                  DayMs = List.ofSeq dayMs
                  CoachChanges = coachChanges
                  Transfers = transfers }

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
        let squads = clubs |> List.map (fun c -> float c.PlayerIds.Length)
        let skills = contracted |> List.map (fun p -> float p.CurrentSkill)
        let ages = contracted |> List.map (fun p -> float (Player.age gs.CurrentDate p))
        let cash = clubs |> List.map (fun c -> float c.Finance.Cash / 1e6) |> List.sort

        let negativeCash =
            clubs |> List.filter (fun c -> c.Finance.Cash < 0m) |> List.length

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
                    gs.Market.Operations.Count
                    gs.PendingNegotiations.Count
                    clock.MatchExecutions.Count ]

        printfn "%s" (String.concat " | " parts)

    // Clubs outside every league are grouped as "none" so no club drops out of the economy report.
    let private reportEconomy (label: string) (gs: GameState) =
        let leagues = Economy.leagueIndex gs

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
                members |> List.map (fun (_, c) -> float c.Finance.Cash / 1e6) |> List.sort

            let negative = cash |> List.filter (fun c -> c < 0.0) |> List.length

            let room =
                members
                |> List.map (fun (_, c) -> float (c.Finance.WageBudget - c.Finance.WageCommitment) / 1e6)
                |> List.sort

            printfn
                "  %s level=%s clubs=%d medianCash=%.1fM negativeShare=%.0f%% medianWageRoom=%.1fM negativeRoom=%d"
                label
                level
                members.Length
                (median cash)
                (100.0 * float negative / float members.Length)
                (median room)
                (room |> List.filter (fun r -> r < 0.0) |> List.length))

    let private reportNews (gs: GameState) =
        let kinds =
            gs.News |> List.countBy (fun n -> caseName n.Kind) |> List.sortByDescending snd

        printfn "  news kinds: %s" (kinds |> List.map (fun (k, n) -> $"{k}={n}") |> String.concat ", ")

    let private reportViolations (config: WorldEngineConfig) (gs: GameState) =
        let violations = WorldInvariants.check config gs

        if violations.IsEmpty then
            printfn "  invariant violations: none"
        else
            printfn "  invariant violations: %d" violations.Length

            for code, group in violations |> List.groupBy (fun v -> v.Code) |> List.sortBy fst do
                printfn "    %s: %d" code group.Length

                for v in group |> List.truncate 3 do
                    printfn "      %s %s" v.Entity v.Detail

    let run (seasons: int) (seed: uint64) (withUser: bool) : int =
        let config = WorldEngineConfig.defaultWorldEngine
        let modsDir = Path.Combine(Path.GetTempPath(), "fe-soak-nomods")
        Directory.CreateDirectory modsDir |> ignore

        match ModPackageFile.loadInstalledPackages (findBuiltins ()) modsDir [] [] with
        | Error error ->
            eprintfn "could not load the shipped data: %A" error.Diagnostics
            1
        | Ok resolved ->
            match WorldGen.generateNewGame resolved seed (DateTime(2026, 7, 1)) "ARG" "Soak" [] with
            | Error error ->
                eprintfn "could not generate the world: %A" error.Diagnostics
                1
            | Ok generated ->
                // Without a user club every fixture uses the quick model, so the soak never waits on a manager.
                let initial =
                    if withUser then
                        generated
                    else
                        { generated with UserClubId = -1 }

                let balance = WeightMergeSettings.mergeWithOverridesSave None
                let mutable gs = initial
                let mutable clock = WorldClockOps.init gs.Season
                let mutable exitCode = 0

                printfn "world soak: seasons=%d seed=0x%X userClub=%b" seasons seed withUser
                report "start" gs clock None
                reportEconomy "start" gs

                let mutable season = 1

                while exitCode = 0 && season <= seasons do
                    match playSeason balance config gs clock with
                    | Error message ->
                        printfn "FAIL season %d %s" gs.Season message
                        exitCode <- 1
                    | Ok played ->
                        gs <- played.State
                        clock <- played.Clock
                        report $"end-s{season}" gs clock (Some played.Timing)
                        reportEconomy $"end-s{season}" gs
                        reportNews gs
                        reportViolations config gs

                        let rolled = WorldRunner.advanceToNextSeasonWithBalance balance clock gs

                        // The season's prize is paid by the roll, so the roll's own postings belong to the season.
                        tallyRevenue played.Income played.Seen rolled.NextSeasonGs

                        let incomeParts =
                            played.Income
                            |> Seq.sortBy _.Key
                            |> Seq.map (fun kv -> sprintf "%s=%.1fM" kv.Key (float kv.Value / 1e6))
                            |> List.ofSeq

                        printfn
                            "  income season=%d: %s"
                            gs.Season
                            (if incomeParts.IsEmpty then
                                 "none"
                             else
                                 String.concat " " incomeParts)

                        gs <- rolled.NextSeasonGs
                        clock <- rolled.NextSeasonClock
                        report $"roll-s{season}" gs clock None
                        reportEconomy $"roll-s{season}" gs
                        season <- season + 1

                exitCode
