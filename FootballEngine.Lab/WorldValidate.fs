namespace FootballEngine.Lab

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open FootballEngine
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Phases
open FootballEngine.Data
open FootballEngine.Generation
open FootballEngine.Core.Match

/// A headless multi-season run of the career world that judges its ecology: invariants, ages, youth, the market,
/// wages, money trouble and competitive balance, with the time and memory each season costs. A season passes when it
/// breaks no invariant and its figures sit inside the bands below; the run passes when every season does.
module WorldValidate =

    // Bands a healthy world stays inside. A tool's thresholds, each with its reason.
    // Professional squads average 25 to 27 in real leagues; outside 23..30 the population model has drifted.
    let private ageBand = 23.0, 30.0
    // More than a quarter of the clubs under a wage cap or worse means the economy pays out less than it costs.
    let private crisisMax = 0.25
    // Wages that move more than these shares in a season mean raises or renewals run away (or collapse).
    let private wageDriftBand = -0.10, 0.20
    // Normalised points entropy of a league table: 1 is every club level on points, 0 one club with all of them. Real
    // leagues sit near 0.97; under 0.90 one club takes everything.
    let private entropyMin = 0.90

    // Share of the minutes of a country's own players that its under-21 players take. The CIES Football Observatory gives
    // under-21 nationals as a share of every minute (Weekly Post 522, 2025: Serbia 15.8%, Ligue 1 7.8%, Premier League
    // 2.4%), but foreigners play much of those leagues and almost none of a world generated from one country, so the two
    // are only comparable without them. With the foreigners' minutes CIES published for the same leagues (15.0%, 36.3%
    // and 61.2%, from earlier seasons, the nearest found) the shares are 18.6%, 12.2% and 6.2%: the band is the range of
    // the leagues known, from one that buys its players to one that raises them.
    let private u21MinutesBand = 0.062, 0.186
    // CIES counts a player as under 21 by his age on the day of the match; the season's midpoint stands in for it.
    let private u21MaxAge = 20

    // A world where one idea holds more than two benches in five, or one has all but died, has found a winning recipe.
    let private styleShareBand = 0.05, 0.40

    // Seasons in a row outside the band. A twentieth of sixty-odd benches is three coaches, so one dismissal takes a style
    // under it and the next brings it back; a style that is dying stays there.
    let private styleSeasons = 3

    // How far the median player and the best hundred may drift before a long career is played in another world than the
    // one it started in. A new world settles in its first seasons, while a snapshot of contracts turns into squads
    // somebody planned, so the drift is counted from the average of those.
    let private settlingSeasons = 5
    let private talentDrift = 0.05

    /// The level of the players under contract: how good the ordinary and the best are, and who they are by age.
    type private Talent =
        {
            Median: float
            Top100: float
            Top11: float
            /// Age band, share of the players under contract, their mean skill, the ceiling they still have and the skill
            /// their attributes show on the pitch.
            Ages: (string * float * float * float * float) list
        }

    type private SeasonFigures =
        {
            Season: int
            Violations: string list
            MeanAge: float
            Promoted: int
            PromotedWithMinutes: int
            U21MinutesShare: float
            Paths: Map<string, int>
            Loans: int
            WageDrift: float
            CrisisShare: float
            EmbargoedClubs: int
            Entropy: float
            /// Players of the season who are the son or the brother of somebody the club knew, signed and not.
            Families: int * int
            Styles: Map<Philosophy, float>
            Talent: Talent
            MeanFacilityLevel: float
            Milliseconds: float
            Megabytes: float
        }

    let private professional (gs: GameState) =
        gs.Clubs.Values
        |> Seq.filter (fun c -> c.Kind = ClubKind.Professional)
        |> List.ofSeq

    let private styleShares (gs: GameState) =
        let coaches =
            professional gs |> List.choose (fun club -> GameState.headCoach club.Id gs)

        Philosophy.all
        |> List.map (fun p ->
            p,
            float (coaches |> List.filter (fun c -> c.Mind.Philosophy = p) |> List.length)
            / float (max 1 coaches.Length))
        |> Map.ofList

    let private contracted (gs: GameState) =
        gs.Players.Values
        |> Seq.filter (fun p -> (Player.contractOf p).IsSome)
        |> List.ofSeq

    let private ageBands =
        [ "under 19", 0, 18
          "19 to 20", 19, 20
          "21 to 23", 21, 23
          "24 to 28", 24, 28
          "29 to 32", 29, 32
          "33 up", 33, 99 ]

    /// Ten times the mean of the attributes an outfielder plays with, on the scale of the skill rating.
    let private shownSkill (p: Player) =
        let t, m, b = p.Technical, p.Mental, p.Physical

        [ t.Finishing
          t.Passing
          t.Dribbling
          t.BallControl
          t.Crossing
          t.Tackling
          t.Marking
          m.Vision
          m.Positioning
          m.Composure
          m.Concentration
          b.Pace
          b.Stamina
          b.Strength ]
        |> List.averageBy float
        |> (*) 10.0

    let private talentOf (gs: GameState) : Talent =
        let players = contracted gs |> Array.ofList

        let skills =
            players |> Array.map (fun p -> float p.CurrentSkill) |> Array.sortDescending

        let bestOf n =
            skills |> Array.truncate n |> Array.average

        { Median = skills[skills.Length / 2]
          Top100 = bestOf 100
          Top11 = bestOf 11
          Ages =
            ageBands
            |> List.map (fun (name, low, high) ->
                let band =
                    players
                    |> Array.filter (fun p ->
                        let age = Player.age gs.CurrentDate p
                        age >= low && age <= high)

                let mean f =
                    if band.Length = 0 then 0.0 else band |> Array.averageBy f

                name,
                float band.Length / float players.Length,
                mean (fun p -> float p.CurrentSkill),
                mean (fun p -> float p.PotentialSkill),
                mean shownSkill) }

    let private meanSalary (gs: GameState) =
        let salaries =
            contracted gs
            |> List.choose Player.contractOf
            |> List.map (fun c -> Money.toFloat c.Salary)

        if salaries.IsEmpty then 0.0 else List.average salaries

    let private pathName (path: TransferPath) =
        match path with
        | TransferPath.Negotiated -> "fee"
        | TransferPath.ReleaseClause -> "clause"
        | TransferPath.FreeAgent -> "free"
        | TransferPath.PreContract -> "pre-contract"

    /// Normalised Shannon entropy of the points of every finished national league of `season`, averaged.
    let private entropyOf (season: int) (gs: GameState) =
        let leagues =
            gs.Competitions.Values
            |> Seq.filter (fun c ->
                c.Season = season
                && c.ClubIds.Length > 1
                && (match c.Type with
                    | NationalLeague _ -> true
                    | _ -> false))
            |> List.ofSeq

        let entropy (comp: Competition) =
            let points =
                Competition.rankedStandings comp
                |> List.map (fun (_, standing) -> float standing.Points)

            let total = List.sum points

            if total <= 0.0 then
                1.0
            else
                let h =
                    points
                    |> List.filter (fun p -> p > 0.0)
                    |> List.sumBy (fun p ->
                        let share = p / total
                        -share * log share)

                h / log (float points.Length)

        if leagues.IsEmpty then
            1.0
        else
            leagues |> List.averageBy entropy

    let private contractedIds (gs: GameState) =
        gs.Players.Values
        |> Seq.filter (fun p -> (Player.contractOf p).IsSome)
        |> Seq.map _.Id
        |> Set.ofSeq

    /// Plays `start`'s season and rolls it. `contractedBefore` is who was under contract before the roll that opened
    /// the season, so a prospect promoted at that roll counts as this season's promotion, the season he can play in.
    let private playSeason
        (balance: BalanceConfig)
        (config: WorldEngineConfig)
        (contractedBefore: Set<PlayerId>)
        (start: GameState)
        (clock: WorldClock)
        =
        let season = start.Season

        let matchesAtStart (gs: GameState) (id: PlayerId) =
            gs.PlayerExperiences
            |> Map.tryFind id
            |> Option.map _.TotalMatchesPlayed
            |> Option.defaultValue 0

        let loans = HashSet<PlayerId * DateTime>()
        let embargoed = HashSet<ClubId>()
        let wagesBefore = meanSalary start
        let watch = Stopwatch.StartNew()
        let allocatedBefore = GC.GetTotalAllocatedBytes false
        let mutable gs = start
        let mutable clock = clock
        let mutable failure = None
        let nextStart = WorldInvariants.seasonStart config (season + 1)

        // The season's competitions being over ends the daily run; the next season's start bounds it should one never
        // finish. The roll that follows is the runner's, as in a career.
        let competitionsDone (state: GameState) =
            let current =
                state.Competitions.Values
                |> Seq.filter (fun comp -> comp.Season = season)
                |> List.ofSeq

            not current.IsEmpty && current |> List.forall Competition.isComplete

        while failure.IsNone
              && not (competitionsDone gs)
              && gs.CurrentDate.AddDays 1.0 < nextStart do
            match WorldScheduler.executeDayWithBalance (balance, RunThroughMatches, clock, gs) with
            | Ok day ->
                gs <- day.State
                clock <- day.Clock

                for KeyValue(player, loan) in gs.Market.Loans do
                    loans.Add((player, loan.Starts)) |> ignore

                for club in professional gs do
                    if FinanceControl.embargoed club.Finance then
                        embargoed.Add club.Id |> ignore
            | Error f -> failure <- Some(sprintf "phase %A: %s" f.Phase f.Message)

        match failure with
        | Some message -> Error message
        | None ->
            let rolled = WorldRunner.advanceToNextSeasonWithBalance balance clock gs
            let elapsed = watch.Elapsed.TotalMilliseconds

            let allocated =
                float (GC.GetTotalAllocatedBytes false - allocatedBefore) / (1024.0 * 1024.0)

            // A promotion is a first contract after a youth spell, signed at the roll that opened the season or
            // during it; prospects are recognised by their history, since intakes arrive after the roster was read.
            let promoted =
                gs.Players.Values
                |> Seq.filter (fun p ->
                    (Player.contractOf p).IsSome
                    && not (contractedBefore.Contains p.Id)
                    && p.History |> List.exists _.Youth)
                |> List.ofSeq

            // Minutes are the matches played this season: the count at the close less the count at the start.
            let seasonMatches (id: PlayerId) =
                matchesAtStart gs id - matchesAtStart start id

            let withMinutes = promoted |> List.filter (fun p -> seasonMatches p.Id > 0)

            // Only players of the country their club plays in; national teams' minutes are left out, as CIES reads only
            // league football.
            let u21MinutesShare =
                let minutesOf (state: GameState) (id: PlayerId) =
                    state.PlayerExperiences
                    |> Map.tryFind id
                    |> Option.map _.MinutesPlayed
                    |> Option.defaultValue 0

                let midpoint =
                    start.CurrentDate.AddDays((gs.CurrentDate - start.CurrentDate).TotalDays / 2.0)

                let played =
                    gs.Players.Values
                    |> Seq.choose (fun p ->
                        match Player.clubOf p |> Option.bind gs.Clubs.TryFind with
                        | Some club when club.Kind = ClubKind.Professional && p.Nationality = club.Nationality ->
                            let minutes = minutesOf gs p.Id - minutesOf start p.Id
                            if minutes > 0 then Some(p, minutes) else None
                        | _ -> None)
                    |> List.ofSeq

                let total = played |> List.sumBy snd

                let young =
                    played
                    |> List.filter (fun (p, _) -> Player.age midpoint p <= u21MaxAge)
                    |> List.sumBy snd

                if total = 0 then 0.0 else float young / float total

            let seasonStart = WorldInvariants.seasonStart config season
            let seasonEnd = WorldInvariants.seasonStart config (season + 1)

            let paths =
                gs.Market.Completed
                |> List.filter (fun t -> t.Date >= seasonStart && t.Date <= seasonEnd)
                |> List.countBy (fun t -> pathName t.Route)
                |> Map.ofList

            let clubs = professional gs

            let capped =
                clubs
                |> List.filter (fun c -> FinanceControl.wageCapped c.Finance)
                |> List.length

            let ages = contracted gs |> List.map (fun p -> float (Player.age gs.CurrentDate p))

            let levels =
                clubs
                |> List.map (fun c ->
                    float (c.Infrastructure.Academy + c.Infrastructure.Training + c.Infrastructure.Scouting)
                    / 3.0)

            let wagesAfter = meanSalary gs




            Ok(
                { Season = season
                  // Read at the season's close, as the soak reads it: the roll lets expiring contracts go and the
                  // squads are refilled in pre-season, so the roll's own result is judged at the next season's close. The
                  // closing accounts put a club that has just gone under into administration, so they come first.
                  Violations =
                    Administration.closeAccounts config WorldPulseConfig.defaults gs
                    |> WorldInvariants.check config
                    |> List.map (fun v -> $"{v.Code} {v.Entity} {v.Detail}")
                  MeanAge = if ages.IsEmpty then 0.0 else List.average ages
                  Promoted = promoted.Length
                  PromotedWithMinutes = withMinutes.Length
                  U21MinutesShare = u21MinutesShare
                  Paths = paths
                  Loans = loans.Count
                  WageDrift =
                    if wagesBefore > 0.0 then
                        wagesAfter / wagesBefore - 1.0
                    else
                        0.0
                  CrisisShare = float capped / float (max 1 clubs.Length)
                  EmbargoedClubs = embargoed.Count
                  Entropy = entropyOf season gs
                  Families =
                    gs.Players.Values
                    |> Seq.filter _.Kin.IsSome
                    |> Seq.toList
                    |> List.partition (fun p -> (Player.contractOf p).IsSome)
                    |> fun (signed, others) -> signed.Length, others.Length
                  Styles = styleShares gs
                  Talent = talentOf gs
                  MeanFacilityLevel = if levels.IsEmpty then 0.0 else List.average levels
                  Milliseconds = elapsed
                  Megabytes = allocated },
                rolled.NextSeasonGs,
                rolled.NextSeasonClock,
                contractedIds gs
            )

    let private problems (f: SeasonFigures) : string list =
        [ if not f.Violations.IsEmpty then
              yield $"{f.Violations.Length} invariant violations"
          if f.MeanAge < fst ageBand || f.MeanAge > snd ageBand then
              yield $"mean age {f.MeanAge:F1} outside {fst ageBand}..{snd ageBand}"
          // No academy has promoted anybody before the first roll, so the season a world is born in says nothing of youth.
          if
              f.Promoted > 0
              && (f.U21MinutesShare < fst u21MinutesBand || f.U21MinutesShare > snd u21MinutesBand)
          then
              yield
                  $"under-21 minutes {100.0 * f.U21MinutesShare:F1}%% outside {100.0 * fst u21MinutesBand:F1}..{100.0 * snd u21MinutesBand:F1}%%"
          if f.CrisisShare > crisisMax then
              yield $"{100.0 * f.CrisisShare:F1}%% of clubs under a wage cap or worse (max {100.0 * crisisMax}%%)"
          if f.WageDrift < fst wageDriftBand || f.WageDrift > snd wageDriftBand then
              yield $"wage drift {100.0 * f.WageDrift:F1}%% outside the band"
          if f.Entropy < entropyMin then
              yield $"points entropy {f.Entropy:F3} under {entropyMin}" ]

    let private styleProblems (figures: SeasonFigures list) : string list =
        [ for seasons in List.windowed styleSeasons figures do
              for style in Philosophy.all do
                  let shares = seasons |> List.map (fun f -> f.Styles[style])

                  if
                      shares |> List.forall (fun share -> share < fst styleShareBand)
                      || shares |> List.forall (fun share -> share > snd styleShareBand)
                  then
                      yield
                          sprintf
                              "season %d: %s is played by %.0f%% of the coaches, %d seasons outside %.0f..%.0f%%"
                              (List.last seasons).Season
                              (Philosophy.code style)
                              (100.0 * List.last shares)
                              styleSeasons
                              (100.0 * fst styleShareBand)
                              (100.0 * snd styleShareBand) ]

    let run (seasons: int) (seed: uint64) (countries: string list) : int =
        let config = WorldEngineConfig.defaults
        let modsDir = Path.Combine(Path.GetTempPath(), "fe-validate-nomods")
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

            match WorldGen.generateNewGame resolved seed (DateTime(2026, 7, 1)) primary "Validate" secondary with
            | Error error ->
                eprintfn "could not generate the world: %A" error.Diagnostics
                1
            | Ok generated ->
                // No user club: every club is run by the AI, so the world judges only itself.
                let initial =
                    { generated with
                        UserClubId = ClubId(-1) }

                let balance = CareerBalance.forSave None

                printfn
                    "world-validate: seasons=%d seed=0x%X countries=%s"
                    seasons
                    seed
                    (String.concat "," (primary :: secondary))

                let rec loop
                    (n: int)
                    (before: Set<PlayerId>)
                    (gs: GameState)
                    (clock: WorldClock)
                    (acc: SeasonFigures list)
                    =
                    if n > seasons then
                        Ok(List.rev acc)
                    else
                        match playSeason balance config before gs clock with
                        | Error message -> Error(sprintf "season %d failed: %s" gs.Season message)
                        | Ok(figures, next, nextClock, closing) ->
                            let paths =
                                figures.Paths
                                |> Map.toList
                                |> List.map (fun (k, v) -> $"{k}={v}")
                                |> String.concat " "

                            printfn
                                "  season %d: violations=%d age=%.2f youth=%d/%d u21min=%.1f%% moves[%s] loans=%d wages=%+.1f%% crisis=%.1f%% embargoed=%d entropy=%.3f families=%d/%d facilities=%.2f %.0f ms %.0f MB"
                                figures.Season
                                figures.Violations.Length
                                figures.MeanAge
                                figures.PromotedWithMinutes
                                figures.Promoted
                                (100.0 * figures.U21MinutesShare)
                                paths
                                figures.Loans
                                (100.0 * figures.WageDrift)
                                (100.0 * figures.CrisisShare)
                                figures.EmbargoedClubs
                                figures.Entropy
                                (fst figures.Families)
                                (fst figures.Families + snd figures.Families)
                                figures.MeanFacilityLevel
                                figures.Milliseconds
                                figures.Megabytes

                            figures.Styles
                            |> Map.toList
                            |> List.map (fun (style, share) -> $"{Philosophy.code style} {100.0 * share:F0}%%")
                            |> String.concat ", "
                            |> printfn "    styles: %s"

                            printfn
                                "    talent: median %.0f, best hundred %.1f, best eleven %.1f"
                                figures.Talent.Median
                                figures.Talent.Top100
                                figures.Talent.Top11

                            figures.Talent.Ages
                            |> List.map (fun (band, share, skill, potential, shown) ->
                                $"{band}: {100.0 * share:F0}%% {skill:F0}/{potential:F0}/{shown:F0}")
                            |> String.concat ", "
                            |> printfn "    squads by age (share, skill/potential/on the pitch): %s"

                            for v in figures.Violations |> List.truncate 10 do
                                printfn "    violation: %s" v

                            loop (n + 1) closing next nextClock (figures :: acc)

                match loop 1 (contractedIds initial) initial (WorldClockOps.init ()) [] with
                | Error message ->
                    printfn "FAIL %s" message
                    1
                | Ok figures ->
                    let settling = figures |> List.truncate settlingSeasons

                    let settledAt value =
                        settling |> List.averageBy (fun f -> value f.Talent)

                    let drift name value start =
                        let change = value / start - 1.0

                        if abs change > talentDrift then
                            [ sprintf
                                  "%s moved %+.1f%% since the first seasons (max %.0f%%)"
                                  name
                                  (100.0 * change)
                                  (100.0 * talentDrift) ]
                        else
                            []

                    let failures =
                        figures
                        |> List.collect (fun f ->
                            problems f
                            @ drift "the median player" f.Talent.Median (settledAt _.Median)
                            @ drift "the best hundred" f.Talent.Top100 (settledAt _.Top100)
                            |> List.map (sprintf "season %d: %s" f.Season))

                    let moved (key: string) =
                        figures
                        |> List.sumBy (fun f -> f.Paths |> Map.tryFind key |> Option.defaultValue 0)

                    let marketDead =
                        [ if moved "fee" + moved "clause" = 0 then
                              yield "no transfer for a fee in the whole run"
                          if figures |> List.sumBy _.Loans = 0 then
                              yield "no loan in the whole run" ]

                    printfn
                        "  per season: %.0f ms, %.0f MB allocated (mean of %d)"
                        (figures |> List.averageBy _.Milliseconds)
                        (figures |> List.averageBy _.Megabytes)
                        figures.Length

                    match failures @ styleProblems figures @ marketDead with
                    | [] ->
                        printfn "PASS world-validate"
                        0
                    | issues ->
                        for issue in issues do
                            printfn "  problem: %s" issue

                        printfn "FAIL world-validate (%d problems)" issues.Length
                        1
