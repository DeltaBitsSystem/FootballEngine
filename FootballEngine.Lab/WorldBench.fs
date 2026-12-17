namespace FootballEngine.Lab

open FootballEngine

open System
open System.Diagnostics
open System.IO
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.Core.Match
open FootballEngine.World

/// Times the bare world loop the game itself runs (WorldRunner.simulateRestOfSeasonWithBalance) and prints a digest of
/// the final state. The soak prints diagnostics every day; this measures only the engine, so its numbers are the cost a
/// player waits for, and an unchanged digest is the evidence that an optimisation kept the world's behaviour.
module WorldBench =

    /// FNV-1a over text: stable across processes, unlike String.GetHashCode, so two runs can be compared.
    type private Digest() =
        let mutable value = 0xcbf29ce484222325UL

        member _.Add(text: string) =
            for c in text do
                value <- (value ^^^ uint64 c) * 0x100000001b3UL

            value <- (value ^^^ 0x1FUL) * 0x100000001b3UL

        member this.Add(number: int) = this.Add(string number)
        member _.Value = value

    /// Results, money, careers, the calendar and the news: what a behaviour change moves first. Fields are written explicitly,
    /// since formatting whole records through reflection cost more than the days being measured.
    let digest (gs: GameState) : uint64 =
        let d = Digest()

        let money (amount: Money) =
            d.Add((Money.toDecimal amount).ToString(Globalization.CultureInfo.InvariantCulture))

        d.Add(gs.Season)
        d.Add(gs.CurrentDate.ToString "yyyy-MM-dd")

        for KeyValue(id, comp) in gs.Competitions do
            d.Add(int id)
            d.Add(comp.Name)

            for KeyValue(_, fixture) in comp.Fixtures do
                d.Add(int fixture.Id)
                d.Add(if fixture.Played then 1 else 0)
                d.Add(fixture.HomeScore |> Option.defaultValue -1)
                d.Add(fixture.AwayScore |> Option.defaultValue -1)

        for KeyValue(id, club) in gs.Clubs do
            d.Add(int id)
            money club.Finance.Cash
            money club.Finance.Debt
            money club.Finance.TransferBudget
            money club.Finance.WageBudget
            d.Add(club.Finance.Ledger.Length)
            d.Add(club.Reputation)
            d.Add(club.Squad.Length)

        for KeyValue(id, player) in gs.Players do
            d.Add(int id)
            d.Add(player.CurrentSkill)

            match player.Affiliation with
            | Contracted(club, contract) ->
                d.Add(int club)
                money contract.Salary
                d.Add(contract.ExpiryYear)
            | YouthProspect club -> d.Add(-int club)
            | FreeAgent -> d.Add("free")
            | Retired -> d.Add("retired")

        // The pulse's output: stories are built from the facts above, and a lost fact shows up only here.
        for item in gs.News do
            d.Add(item.Date.ToString "yyyy-MM-dd")
            // Ids print as bare numbers, whatever their representation, so the digest follows the facts, not the formatting.
            d.Add(
                Text.RegularExpressions.Regex.Replace(
                    sprintf "%A" item.Kind,
                    @"\b(PlayerId|ClubId|MatchId|CompetitionId|StaffId) |[()\s]",
                    ""
                )
            )

            item.Clubs |> List.iter (int >> d.Add)
            item.Players |> List.iter (int >> d.Add)

        d.Value

    /// Each international cup of the state's seasons: entrants, fixtures played, and its knockout ties round by round, so
    /// a cup that stalls shows where it stopped.
    let private reportCups (gs: GameState) =
        for comp in gs.Competitions.Values |> Seq.sortBy (fun c -> c.Season, c.Name) do
            match comp.Type with
            | InternationalCup _ ->
                let fixtures = comp.Fixtures.Values |> List.ofSeq
                let played = fixtures |> List.filter _.Played |> List.length

                printfn
                    "  cup %d %s: clubs=%d fixtures=%d/%d complete=%b"
                    comp.Season
                    comp.Name
                    comp.ClubIds.Length
                    played
                    fixtures.Length
                    (Competition.isComplete comp)

                let clubState (clubId: ClubId) =
                    let available =
                        GameState.affiliatedPlayers clubId gs
                        |> List.filter (fun p -> p.Status = Available && (Player.contractOf p).IsSome)
                        |> List.length

                    sprintf
                        "club %d coach=%b lineup=%b available=%d"
                        (int clubId)
                        (GameState.headCoach clubId gs).IsSome
                        (GameState.getLineup clubId gs).IsSome
                        available

                for fixture in fixtures |> List.filter (fun f -> not f.Played) do
                    printfn
                        "    unplayed %d on %s: %s | %s"
                        (int fixture.Id)
                        (fixture.ScheduledDate.ToString "yyyy-MM-dd")
                        (clubState fixture.HomeClubId)
                        (clubState fixture.AwayClubId)

                for tie in comp.KnockoutTies.Values |> Seq.sortBy _.TieId do
                    printfn
                        "    tie %d %A %d-%d legs=%A/%A winner=%A"
                        tie.TieId
                        tie.Round
                        (int tie.HomeClubId)
                        (int tie.AwayClubId)
                        (tie.Leg1FixtureId |> Option.map int)
                        (tie.Leg2FixtureId |> Option.map int)
                        (tie.WinnerId |> Option.map int)
            | _ -> ()

    /// With `days`, runs that many days of the daily loop instead of whole seasons: the opening weeks hold a transfer
    /// window, Mondays and matchdays, so the costs that grow with the world show up in a fraction of a season.
    let run (seasons: int) (days: int option) (cups: bool) (seed: uint64) (countries: string list) : int =
        let modsDir = Path.Combine(Path.GetTempPath(), "fe-bench-nomods")
        Directory.CreateDirectory modsDir |> ignore

        match ModPackageFile.loadInstalledPackages (WorldSoak.findBuiltins ()) modsDir [] [] with
        | Error error ->
            eprintfn "could not load the shipped data: %A" error.Diagnostics
            1
        | Ok resolved ->
            let primary, secondary =
                match countries with
                | head :: tail -> head, tail
                | [] -> "ARG", []

            let generationWatch = Stopwatch.StartNew()

            match WorldGen.generateNewGame resolved seed (DateTime(2026, 7, 1)) primary "Bench" secondary with
            | Error error ->
                eprintfn "could not generate the world: %A" error.Diagnostics
                1
            | Ok generated ->
                // Without a user club every fixture uses the quick model, so the run never waits on a manager.
                let mutable gs =
                    { generated with
                        UserClubId = ClubId(-1) }

                let balance = WeightMergeSettings.mergeWithOverridesSave None
                let mutable clock = WorldClockOps.init ()
                let mutable exitCode = 0
                let mutable season = 1

                printfn
                    "world bench: seasons=%d seed=0x%X countries=%d clubs=%d players=%d generation=%.1fs"
                    seasons
                    seed
                    countries.Length
                    gs.Clubs.Count
                    gs.Players.Count
                    generationWatch.Elapsed.TotalSeconds

                let total = Stopwatch.StartNew()

                match days with
                | Some days ->
                    let bytes = GC.GetTotalAllocatedBytes true
                    let paused = GC.GetTotalPauseDuration()
                    let mutable day = 0

                    while exitCode = 0 && day < days do
                        match WorldScheduler.executeDayWithBalance (balance, RunThroughMatches, clock, gs) with
                        | Error failure ->
                            printfn "FAIL day %d %A: %s" day failure.Phase failure.Message
                            exitCode <- 1
                        | Ok result ->
                            gs <- result.State
                            clock <- result.Clock

                        day <- day + 1

                    printfn
                        "  %d days: %.1fs allocated=%.1fGB gc-pause=%.1fs"
                        days
                        total.Elapsed.TotalSeconds
                        (float (GC.GetTotalAllocatedBytes true - bytes) / 1e9)
                        (GC.GetTotalPauseDuration() - paused).TotalSeconds

                    season <- seasons + 1
                | None -> ()

                while exitCode = 0 && season <= seasons do
                    let bytes = GC.GetTotalAllocatedBytes true
                    let watch = Stopwatch.StartNew()

                    match WorldRunner.simulateRestOfSeasonWithBalance balance clock gs with
                    | Error error ->
                        printfn "FAIL season %d %A" gs.Season error
                        exitCode <- 1
                    | Ok result ->
                        printfn
                            "  season %d: %.1fs allocated=%.1fGB players=%d"
                            gs.Season
                            watch.Elapsed.TotalSeconds
                            (float (GC.GetTotalAllocatedBytes true - bytes) / 1e9)
                            result.NextSeasonGs.Players.Count

                        gs <- result.NextSeasonGs
                        clock <- result.NextSeasonClock

                    season <- season + 1

                printfn "  total %.1fs digest %016x" total.Elapsed.TotalSeconds (digest gs)

                if cups then
                    reportCups gs

                exitCode
