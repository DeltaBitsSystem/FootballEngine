namespace FootballEngine.Lab

open FootballEngine

open System
open System.Collections.Generic
open FootballEngine.Core.Match
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World

/// What a player without a club is worth to a manager who only wants to make money. Two managers run the same club of the
/// same world: one signs the best free agent he can every week, sells him to the first club that pays, and sells his own
/// men too whenever a free one as good can take the place; the other signs and sells nobody. The pool they both draw from
/// is measured too: how good the free players are and how long the good ones stay free.
module FreeAgentSoak =

    open PeopleSoak

    // A top club takes in about a sixth of its income in transfer fees in an ordinary season (`market`). A trick that
    // brings less than half of that is a bargain now and then; more would be a living.
    let private gainShareMax = 0.08

    // The share of the clubs of a division whose best eleven rises less than that of its best tenth.
    let private riseQuantile = 0.9

    // The share of the runs that may lift the best eleven above the best tenth of the division. One in ten gets there with
    // no trick at all, so a single run says nothing; past two in ten free agents build teams no ordinary club gets.
    let private aboveShareMax = 0.2

    // A team and its cover: the players a club plays with.
    let private keptRank = 18

    let private elevenOf (squad: Player list) : float =
        squad
        |> List.map (fun p -> float p.CurrentSkill)
        |> List.sortDescending
        |> List.truncate 11
        |> function
            | [] -> 0.0
            | best -> List.average best

    let private contractedOf (gs: GameState) (club: ClubId) : Player list =
        GameState.getSquad club gs
        |> List.filter (fun p -> (Player.contractOf p).IsSome)

    let private quantileOf (share: float) (values: float list) : float =
        match List.sort values with
        | [] -> 0.0
        | sorted -> sorted[int (share * float (sorted.Length - 1))]

    let private medianOf (values: float list) : float = quantileOf 0.5 values

    /// The clubs of each division, strongest division first.
    let private divisions (gs: GameState) : (int * ClubId list) list =
        Economy.leagueIndex gs
        |> Map.toList
        |> List.map (fun (club, (level, _)) -> level, club)
        |> List.groupBy fst
        |> List.map (fun (level, clubs) -> level, clubs |> List.map snd)
        |> List.sortBy fst

    /// The skill it takes to be among the best `keptRank` of the median club of a division.
    let private squadBar (gs: GameState) (clubs: ClubId list) : int =
        clubs
        |> List.map (fun club ->
            contractedOf gs club
            |> List.map _.CurrentSkill
            |> List.sortDescending
            |> List.truncate keptRank
            |> List.tryLast
            |> Option.defaultValue 0
            |> float)
        |> medianOf
        |> int

    let private describePool (label: string) (gs: GameState) : string =
        let free =
            GameState.freeAgents gs
            |> Seq.map _.CurrentSkill
            |> Seq.sortDescending
            |> List.ofSeq

        let best count =
            match free |> List.truncate count with
            | [] -> 0.0
            | few -> few |> List.averageBy float

        let levels =
            divisions gs
            |> List.map (fun (level, clubs) ->
                let squads = clubs |> List.map (contractedOf gs)
                let bar = squadBar gs clubs
                let above = free |> List.filter (fun skill -> skill >= bar) |> List.length

                $"{level + 1}: XI {medianOf (squads |> List.map elevenOf):F0} median {medianOf (squads |> List.map (Club.medianSkill >> float)):F0} first 18 from {bar} ({above} free above)")
            |> String.concat " | "

        $"    {label}: {free.Length} free, best {best 1:F0}, best ten {best 10:F0}, best fifty {best 50:F0} || {levels}"

    type private Trick =
        | Flips
        | SignsNobody

    type private Run =
        {
            Pools: string list
            /// Days a free agent good enough for the first eighteen of a median top club waited, and how many still wait.
            Waits: int list
            Waiting: int
            Bought: int
            Sold: int
            SigningFees: float
            SaleFees: float
            /// Wages of the free signings less those of the men they replaced.
            Wages: float
            /// Plain value of the free signings still at the club, less that of the men it sold to make room for them.
            Assets: float
            Income: float
            ElevenStart: float
            ElevenEnd: float
            /// How far the best eleven of each other club of his division rose.
            PeerRises: float list
            Failure: string option
        }

    /// Everything the club takes in over a season except what it gets for players.
    let private ordinaryIncome (since: Dictionary<uint64, unit>) (club: Club) : float =
        club.Finance.Ledger
        |> List.sumBy (fun entry ->
            if since.TryAdd(entry.Id, ()) then
                entry.Credits
                |> List.sumBy (fun posting ->
                    match posting.Account with
                    | RevenueAccount LedgerItem.TransferFee
                    | RevenueAccount LedgerItem.SellOn
                    | RevenueAccount LedgerItem.OwnerCapital -> 0.0
                    | RevenueAccount _ -> Money.toFloat posting.Amount
                    | _ -> 0.0)
            else
                0.0)

    let private play (generated: GameState) (club: ClubId) (seasons: int) (trick: Trick) : Run =
        let balance = CareerBalance.forSave None

        let mutable gs =
            match ManagerCommands.startCareer club None generated with
            | Ok started -> started
            | Error error -> failwithf "could not start the career: %A" error

        let mutable clock = WorldClockOps.init ()
        let mutable failure = None
        let mutable season = 1
        let pools = ResizeArray<string>()
        let waits = ResizeArray<int>()
        let since = Dictionary<PlayerId, DateTime>()
        let flipped = HashSet<PlayerId>()
        let seen = Dictionary<uint64, unit>()
        let mutable bought = 0
        let mutable sold = 0
        let mutable signingFees = 0.0
        let mutable saleFees = 0.0
        let mutable wages = 0.0
        // The club's own men sold to be replaced, with the weekly wage each stopped costing it.
        let replaced = Dictionary<PlayerId, float>()
        let mutable soldValue = 0.0
        let mutable lastOwnSale = DateTime.MinValue
        let mutable income = 0.0
        let level = Economy.leagueIndex gs |> Map.find club |> fst

        let peers =
            divisions gs |> List.find (fst >> (=) level) |> snd |> List.filter ((<>) club)

        let elevens (state: GameState) =
            peers |> List.map (fun id -> elevenOf (contractedOf state id))

        let peersStart = elevens gs
        let elevenStart = elevenOf (contractedOf gs club)
        ordinaryIncome seen gs.Clubs[club] |> ignore

        let watch () =
            let _, top = (divisions gs).Head
            let bar = squadBar gs top

            for p in GameState.freeAgents gs do
                if p.CurrentSkill >= bar then
                    since.TryAdd(p.Id, gs.CurrentDate) |> ignore

            for id in since.Keys |> List.ofSeq do
                match gs.Players |> Map.tryFind id with
                | Some p when p.Affiliation = FreeAgent -> ()
                | Some p when (Player.contractOf p).IsSome ->
                    waits.Add(int (gs.CurrentDate - since[id]).TotalDays)
                    since.Remove id |> ignore
                | _ -> since.Remove id |> ignore

        /// Whether a free man at least as good could take the wage `player` leaves. One of his own men a week, since he may
        /// sign no more than that.
        let replaceable (state: GameState) (player: Player) : bool =
            (state.CurrentDate - lastOwnSale).TotalDays >= 7.0
            && GameState.freeAgents state
               |> Seq.exists (fun free ->
                   free.Status = Available
                   && free.CurrentSkill >= player.CurrentSkill
                   && (free.Position = GK) = (player.Position = GK))

        let sell (state: GameState) : GameState =
            state.PendingNegotiations.Values
            |> Seq.filter (fun n -> n.SellerClubId = club && Negotiation.isOfferMade n)
            |> List.ofSeq
            |> List.fold
                (fun state n ->
                    let own = not (flipped.Contains n.PlayerId)

                    let accept =
                        trick = Flips && (not own || replaceable state state.Players[n.PlayerId])

                    if accept && own then
                        lastOwnSale <- state.CurrentDate

                    command (ManagerCommand.Transfer(AnswerBid(n.Id, accept))) state)
                state

        let sign (state: GameState) : GameState =
            GameState.freeAgents state
            |> Seq.sortBy (fun p -> -p.CurrentSkill, p.Id)
            |> Seq.tryFind (fun p -> p.Status = Available && (FreeAgency.agree engine state club p).IsOk)
            |> Option.map (fun p ->
                let next = command (ManagerCommand.Transfer(SignFreeAgent(club, p.Id))) state

                if Player.clubOf next.Players[p.Id] = Some club then
                    flipped.Add p.Id |> ignore
                    bought <- bought + 1

                    signingFees <-
                        signingFees
                        + Money.toFloat (state.Clubs[club].Finance.Cash - next.Clubs[club].Finance.Cash)

                next)
            |> Option.defaultValue state

        let account (before: GameState) =
            let fresh =
                gs.Market.Completed
                |> List.takeWhile (fun t -> not (List.contains t (before.Market.Completed |> List.truncate 1)))

            for t in fresh do
                if t.From = Some club && t.Fee > 0m<eur> then
                    sold <- sold + 1
                    saleFees <- saleFees + Money.toFloat t.Fee

                    if not (flipped.Remove t.Player) then
                        match before.Players |> Map.tryFind t.Player with
                        | Some p ->
                            soldValue <- soldValue + Money.toFloat (Player.playerValue p.CurrentSkill)

                            replaced[p.Id] <-
                                Player.contractOf p
                                |> Option.map (fun c -> Money.toFloat c.Salary)
                                |> Option.defaultValue 0.0
                        | None -> ()

            if gs.CurrentDate.DayOfWeek = DayOfWeek.Monday then
                for id in flipped do
                    match gs.Players |> Map.tryFind id with
                    | Some p when Player.clubOf p = Some club ->
                        wages <-
                            wages
                            + (Player.contractOf p
                               |> Option.map (fun c -> Money.toFloat c.Salary)
                               |> Option.defaultValue 0.0)
                    | _ -> ()

                wages <- wages - Seq.sum replaced.Values

            income <- income + ordinaryIncome seen gs.Clubs[club]

        let manage () =
            gs <- gs |> sell |> (if trick = Flips then sign else id)

            if gs.CurrentDate.Day = 1 && gs.CurrentDate.Month <> 6 then
                gs <- renew gs

            gs <- steadyBoard gs

        pools.Add(describePool $"born {gs.CurrentDate:``yyyy-MM-dd``}" gs)
        watch ()
        manage ()

        while failure.IsNone && season <= seasons do
            let nextStart = WorldInvariants.seasonStart engine (gs.Season + 1)
            let mutable days = 0

            while failure.IsNone
                  && not (seasonComplete gs)
                  && days < maxDaysPerSeason
                  && gs.CurrentDate.AddDays 1.0 < nextStart do
                let before = gs

                match playDay id balance clock gs with
                | Error message -> failure <- Some message
                | Ok(played, nextClock) ->
                    gs <- played
                    clock <- nextClock
                    account before
                    watch ()
                    manage ()

                days <- days + 1

            if failure.IsNone then
                let before = gs
                let rolled = WorldRunner.advanceToNextSeasonWithBalance balance clock gs
                gs <- rolled.NextSeasonGs
                clock <- rolled.NextSeasonClock
                account before
                pools.Add(describePool $"season {season + 1} opens" gs)
                watch ()

            season <- season + 1

        let stock =
            flipped
            |> Seq.choose (fun id -> gs.Players |> Map.tryFind id)
            |> Seq.filter (fun p -> Player.clubOf p = Some club)
            |> Seq.sumBy (fun p -> Money.toFloat (Player.playerValue p.CurrentSkill))

        { Pools = List.ofSeq pools
          Waits = List.ofSeq waits
          Waiting = since.Count
          Bought = bought
          Sold = sold
          SigningFees = signingFees
          SaleFees = saleFees
          Wages = wages
          Assets = stock - soldValue
          Income = income
          ElevenStart = elevenStart
          ElevenEnd = elevenOf (contractedOf gs club)
          PeerRises = List.map2 (-) (elevens gs) peersStart
          Failure = failure }

    /// The biggest club of the country, an ordinary one of the same division and one of the lowest division, where a player
    /// the big clubs left out would be a star.
    let private startingClubs (gs: GameState) : (string * ClubId) list =
        let levels = divisions gs

        let ranked (clubs: ClubId list) =
            clubs |> List.sortBy (fun id -> -gs.Clubs[id].Reputation, id)

        let top = ranked (snd levels.Head)
        let bottom = ranked (snd (List.last levels))

        [ "biggest", top.Head
          "middle", top[top.Length / 2]
          "lowest division", bottom[bottom.Length / 2] ]

    let run (seasons: int) (seeds: int) (first: uint64) : int =
        withShippedData (fun resolved ->
            let mutable failed = 0
            let mutable judged = 0
            let mutable above = 0

            let fail seed (message: string) =
                failed <- failed + 1
                printfn "  FAIL seed 0x%X: %s" seed message

            for seed in seedsFrom first seeds do
                match WorldGen.generateNewGame resolved seed (DateTime(2026, 7, 1)) "ARG" "Flip" [] with
                | Error error -> fail seed $"%A{error.Diagnostics}"
                | Ok generated ->
                    printfn "seed 0x%X, %d seasons" seed seasons

                    let runs =
                        [| for name, club in startingClubs generated do
                               for trick in [ Flips; SignsNobody ] -> name, club, trick |]
                        |> Array.Parallel.map (fun (name, club, trick) ->
                            (name, trick), play generated club seasons trick)
                        |> Map.ofArray

                    let idle = runs[("middle", SignsNobody)]
                    idle.Pools |> List.iter (printfn "%s")
                    let waits = idle.Waits |> List.map float

                    let share =
                        100.0 * float (idle.Waits |> List.filter (fun days -> days <= 7) |> List.length)
                        / float (max 1 idle.Waits.Length)

                    printfn
                        "    good enough for the first eighteen of a median top club: %d signed after a median of %.0f days (%.0f%% within a week), %d still free"
                        idle.Waits.Length
                        (medianOf waits)
                        share
                        idle.Waiting

                    for name, club in startingClubs generated do
                        let flips = runs[(name, Flips)]
                        let still = runs[(name, SignsNobody)]
                        let gain = flips.SaleFees - flips.SigningFees - flips.Wages + flips.Assets
                        let perSeason = flips.Income / float seasons
                        let share = gain / flips.Income
                        let rise = flips.ElevenEnd - flips.ElevenStart
                        let most = quantileOf riseQuantile flips.PeerRises

                        printfn
                            "    %-15s %-24s signed %d sold %d | fees paid %.1fM, sales %.1fM, wages %.1fM, players gained less lost %+.1fM | gain %.1fM = %.1f%% of an income of %.1fM a season | XI %.1f -> %.1f = %+.1f (without the trick %+.1f, his division %+.1f, its best tenth from %+.1f)"
                            name
                            generated.Clubs[club].Name
                            flips.Bought
                            flips.Sold
                            (flips.SigningFees / 1e6)
                            (flips.SaleFees / 1e6)
                            (flips.Wages / 1e6)
                            (flips.Assets / 1e6)
                            (gain / 1e6)
                            (100.0 * share)
                            (perSeason / 1e6)
                            flips.ElevenStart
                            flips.ElevenEnd
                            rise
                            (still.ElevenEnd - still.ElevenStart)
                            (medianOf flips.PeerRises)
                            most

                        for r in [ flips; still ] do
                            r.Failure |> Option.iter (fail seed)

                        if share > gainShareMax then
                            fail
                                seed
                                $"{name}: selling free agents brings {100.0 * share:F1}%% of the club's income, over {100.0 * gainShareMax:F0}%%"

                        judged <- judged + 1

                        if rise > most then
                            above <- above + 1

            printfn "  %d of %d runs lifted the best eleven above the best tenth of the division" above judged

            // One run above is within chance however few were made.
            if above > max 1 (int (aboveShareMax * float judged)) then
                failed <- failed + 1
                printfn "  FAIL: that is more than %.0f%% of the runs" (100.0 * aboveShareMax)

            if failed = 0 then 0 else 1)
