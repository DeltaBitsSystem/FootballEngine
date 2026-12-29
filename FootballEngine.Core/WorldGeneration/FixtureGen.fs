namespace FootballEngine.Generation

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World.Pulse

module FixtureGen =

    /// What a cup stage is drawn and dated against: the seed and reputations that decide the draw, and the
    /// fixtures the new matches must keep clear of.
    type CupContext =
        { Config: WorldEngineConfig
          Cup: CompetitionId
          Season: int
          Midweek: DayOfWeek
          ExecutionSeed: uint64
          Today: DateTime
          Reputation: ClubId -> int
          // (group, finishing place) of each knockout entrant; keeps group rivals and winners apart in the first round.
          GroupSlot: ClubId -> (int * int) option
          Busy: MatchFixture list }

    /// The matches a cup stage schedules, the ties it opens, and the next free match id.
    type CupStage =
        { Fixtures: MatchFixture list
          Ties: KnockoutTie list
          NextMatchId: int }

    let makeFixture
        (id: int)
        (compId: CompetitionId)
        (date: DateTime)
        (round: Round option)
        (homeId: ClubId)
        (awayId: ClubId)
        : MatchFixture =
        { Id = MatchId id
          CompetitionId = compId
          Round = round
          HomeClubId = homeId
          AwayClubId = awayId
          ScheduledDate = date
          Played = false
          HomeScore = None
          AwayScore = None
          Events = []
          Review = None
          Plans = None }

    // The circle moves every club one place a round, so giving the home side by place alternates home and away for it;
    // the club that never moves alternates by round. Without both, the first club of a league played its whole first leg
    // at home and its second away, and took half a season of gate money before anybody else.
    let private singleRoundRobinPairs (clubIds: ClubId list) : (int * ClubId * ClubId) list =
        let teams =
            if clubIds.Length % 2 = 0 then
                Array.ofList clubIds
            else
                // The bye takes the place that never moves: it is the only one that breaks the others' alternation.
                Array.append [| ClubId(-1) |] (Array.ofList clubIds)

        let n = teams.Length
        let mutable rotating = teams[1..]
        let mutable result = []

        for round in 0 .. n - 2 do
            let pool = Array.append [| teams[0] |] rotating

            let pairs =
                [ for i in 0 .. n / 2 - 1 do
                      let one, other = pool[i], pool[n - 1 - i]
                      let firstHosts = if i = 0 then round % 2 = 0 else i % 2 = 0
                      let h, a = if firstHosts then one, other else other, one

                      if h <> ClubId(-1) && a <> ClubId(-1) then
                          yield round, h, a ]

            result <- result @ pairs
            rotating <- Array.append [| rotating[rotating.Length - 1] |] rotating[.. rotating.Length - 2]

        result

    /// Every pairing of a double round robin, by round: each round lists the clubs that meet in it, rounds in order.
    let roundRobinPairs (clubIds: ClubId list) : (int * ClubId * ClubId) list =
        let firstLeg = singleRoundRobinPairs clubIds

        let rounds =
            (if clubIds.Length % 2 = 0 then
                 clubIds.Length
             else
                 clubIds.Length + 1)
            - 1

        [ for round, h, a in firstLeg do
              yield round, h, a
              yield round + rounds, a, h ]
        |> List.sortBy (fun (r, _, _) -> r)

    /// Rounds of a double round robin; an odd club count takes a bye in each round, which adds one round.
    let leagueRounds (clubCount: int) : int =
        if clubCount < 2 then
            0
        else
            let even = if clubCount % 2 = 0 then clubCount else clubCount + 1
            2 * (even - 1)

    /// `roundDates` holds one date per round, indexed by round number; the caller decides the calendar.
    let forLeague
        (compId: CompetitionId)
        (clubIds: ClubId list)
        (roundDates: DateTime list)
        (firstMatchId: int)
        : MatchFixture list * int =
        let dates = Array.ofList roundDates

        let fixtures =
            roundRobinPairs clubIds
            |> List.mapi (fun i (roundIdx, h, a) -> makeFixture (firstMatchId + i) compId dates[roundIdx] None h a)

        fixtures, firstMatchId + fixtures.Length

    let legsOf (format: CupFormat) : LegFormat =
        match format with
        | StraightKnockout legs -> legs
        | GroupThenKnockout(_, legs) -> legs

    let toTieMap (ties: KnockoutTie list) : Map<int, KnockoutTie> =
        ties |> List.map (fun tie -> tie.TieId, tie) |> Map.ofList

    // Days each of `clubs` already plays on. A new round keeps a day's distance from every one of them. Only the
    // round's own clubs are ever asked about, so only they are recorded: the busy list holds the whole world's
    // fixtures, and mapping every club in it for every round grew with cups times fixtures.
    let private busyDays (clubs: ClubId list) (fixtures: MatchFixture list) : Map<ClubId, Set<DateTime>> =
        let asked = Set.ofList clubs

        fixtures
        |> List.fold
            (fun (acc: Map<ClubId, Set<DateTime>>) (fixture: MatchFixture) ->
                let day = fixture.ScheduledDate.Date

                let mark club (acc: Map<ClubId, Set<DateTime>>) =
                    if asked.Contains club then
                        acc
                        |> Map.add club (acc |> Map.tryFind club |> Option.defaultValue Set.empty |> Set.add day)
                    else
                        acc

                acc |> mark fixture.HomeClubId |> mark fixture.AwayClubId)
            Map.empty

    // A club that plays the day before or after cannot also play this one: a round is never a back-to-back squeeze.
    let private isFree (busy: Map<ClubId, Set<DateTime>>) (clubs: ClubId list) (day: DateTime) =
        clubs
        |> List.forall (fun club ->
            match Map.tryFind club busy with
            | None -> true
            | Some days ->
                [ -1.0; 0.0; 1.0 ]
                |> List.forall (fun offset -> not (Set.contains (day.AddDays offset) days)))

    // Midweek slots are preferred so a cup never takes a Saturday from the league. When the window is full, any free
    // day of the season is used. Club rounds never fall inside an international window. If the season is full too, the
    // round keeps its first slot and the clash is left visible to WorldInvariants. A round is never dated past the
    // season: a slot after 30 June gives way to the season's last playable day, so the round stays inside its season.
    let private firstFreeDay
        (ctx: CupContext)
        (busy: Map<ClubId, Set<DateTime>>)
        (clubs: ClubId list)
        (notBefore: DateTime)
        : DateTime =
        let start = notBefore.Date
        let lead = (int ctx.Midweek - int start.DayOfWeek + 7) % 7
        let firstSlot = start.AddDays(float lead)
        let windowEnd = SeasonCalendar.leagueWindowEnd ctx.Config ctx.Season

        let seasonEnd =
            DateTime(ctx.Season + 1, ctx.Config.SeasonStartMonth, ctx.Config.SeasonStartDay)

        let lastDay = seasonEnd.AddDays -1.0

        let playable (day: DateTime) =
            not (SeasonCalendar.isInternationalDay ctx.Config ctx.Season day)

        let midweekSlots =
            Seq.unfold (fun (day: DateTime) -> Some(day, day.AddDays 7.0)) firstSlot
            |> Seq.takeWhile (fun day -> day <= windowEnd)
            |> Seq.filter playable

        let afterWindow =
            Seq.unfold (fun (day: DateTime) -> Some(day, day.AddDays 1.0)) (max start (windowEnd.AddDays 1.0))
            |> Seq.takeWhile (fun day -> day < seasonEnd)
            |> Seq.filter playable

        // Days between the round's own date and the season end, used once the calendar's preferred slots are full.
        let remaining =
            Seq.unfold (fun (day: DateTime) -> Some(day, day.AddDays 1.0)) start
            |> Seq.takeWhile (fun day -> day < seasonEnd)
            |> Seq.filter playable

        let sameDayFree (clubs: ClubId list) (day: DateTime) =
            clubs
            |> List.forall (fun club ->
                match Map.tryFind club busy with
                | None -> true
                | Some days -> not (Set.contains day days))

        let free = isFree busy clubs

        match Seq.tryFind free midweekSlots with
        | Some day -> day
        | None ->
            match Seq.tryFind free afterWindow with
            | Some day -> day
            | None ->
                match Seq.tryFind free remaining with
                | Some day -> day
                | None ->
                    // Before ever allowing a same-day fixture clash, relax only the +/- 1 day rest buffer
                    // and search playable days, then any day from lastDay backwards to tomorrow.
                    let earliestPossible =
                        max
                            (DateTime(ctx.Season, ctx.Config.SeasonStartMonth, ctx.Config.SeasonStartDay))
                            (ctx.Today.Date.AddDays 1.0)

                    let backwards =
                        Seq.unfold (fun (day: DateTime) -> Some(day, day.AddDays -1.0)) lastDay
                        |> Seq.takeWhile (fun day -> day >= earliestPossible)

                    match backwards |> Seq.filter playable |> Seq.tryFind free with
                    | Some day -> day
                    | None ->
                        match remaining |> Seq.tryFind (sameDayFree clubs) with
                        | Some day -> day
                        | None ->
                            match backwards |> Seq.filter playable |> Seq.tryFind (sameDayFree clubs) with
                            | Some day -> day
                            | None ->
                                match backwards |> Seq.tryFind (sameDayFree clubs) with
                                | Some day -> day
                                | None ->
                                    if firstSlot < seasonEnd && playable firstSlot then
                                        firstSlot
                                    else
                                        lastDay

    let private powerOfTwoAtMost (n: int) : int =
        let rec climb (p: int) = if p * 2 <= n then climb (p * 2) else p
        climb 1

    /// Clubs that skip the preliminary round. The bracket is the largest power of two that fits the entrants; the
    /// strongest entrants fill the remaining places, so the weakest 2 * (entrants - bracket) clubs play first.
    let byesOf (ctx: CupContext) (entrants: ClubId list) : ClubId list =
        let teams = entrants.Length
        let bracket = powerOfTwoAtMost teams

        if teams = bracket then
            []
        else
            entrants
            |> List.sortBy (fun club -> -(ctx.Reputation club), club)
            |> List.truncate (2 * bracket - teams)

    // Fisher-Yates over PulseRandom rolls: one seed gives one draw, so a replay cannot reorder a round.
    let private drawOrder (seed: uint64) (clubs: ClubId list) : ClubId list =
        let items = Array.ofList clubs

        for i in items.Length - 1 .. -1 .. 1 do
            let j = int (PulseRandom.roll (seed + uint64 i) * float (i + 1))
            let held = items[i]
            items[i] <- items[j]
            items[j] <- held

        List.ofArray items

    // Winners meet a runner-up of another group first, then any club of another group. The draw order alone
    // decides among equals, so a round is still random.
    let private pairUp (ctx: CupContext) (order: ClubId list) : (ClubId * ClubId) list =
        let affinity (a: ClubId) (b: ClubId) =
            match ctx.GroupSlot a, ctx.GroupSlot b with
            | Some(groupA, placeA), Some(groupB, placeB) when groupA <> groupB && placeA <> placeB -> 2
            | Some(groupA, _), Some(groupB, _) when groupA <> groupB -> 1
            | _ -> 0

        let rec pair (remaining: ClubId list) (acc: (ClubId * ClubId) list) =
            match remaining with
            | host :: (_ :: _ as rest) ->
                let guest =
                    rest
                    |> List.reduce (fun best candidate ->
                        if affinity host candidate > affinity host best then
                            candidate
                        else
                            best)

                pair (rest |> List.filter ((<>) guest)) ((host, guest) :: acc)
            | _ -> List.rev acc

        pair order []

    /// One knockout round: the entrants are drawn into ties and dated. A field that is not a power of two plays its
    /// preliminary round first, with the byes of `byesOf` joining the next round. Two-leg ties get a second leg
    /// TwoLegGapDays later, with the sides reversed.
    let knockoutRound
        (ctx: CupContext)
        (legs: LegFormat)
        (entrants: ClubId list)
        (notBefore: DateTime)
        (firstMatchId: int)
        (firstTieId: int)
        : CupStage =
        let teams = entrants.Length
        let round = if teams = 2 then Final else KnockoutRound teams
        let byes = byesOf ctx entrants
        let playing = entrants |> List.filter (fun club -> not (List.contains club byes))

        let seed = PulseRandom.seedFor ctx.ExecutionSeed ctx.Today "cup-draw" (int ctx.Cup)

        let pairs = pairUp ctx (drawOrder seed playing)
        let busy = busyDays playing ctx.Busy

        let addBusy (day: DateTime) (clubs: ClubId list) (acc: Map<ClubId, Set<DateTime>>) =
            clubs
            |> List.fold
                (fun m club ->
                    m
                    |> Map.add club (m |> Map.tryFind club |> Option.defaultValue Set.empty |> Set.add day))
                acc

        let sameDayFreeFor (acc: Map<ClubId, Set<DateTime>>) (clubs: ClubId list) (day: DateTime) =
            clubs
            |> List.forall (fun club ->
                match Map.tryFind club acc with
                | None -> true
                | Some days -> not (Set.contains day days))

        // Prefer one shared matchday for the whole round; if congested, split ties across nearby free days
        // (like real European Tuesday/Wednesday schedules) so two clubs never clash on the same day.
        let sharedFirst = firstFreeDay ctx busy playing notBefore
        let canShareFirst = sameDayFreeFor busy playing sharedFirst

        let fixtures, ties, nextId, _ =
            (([], [], firstMatchId, busy), List.indexed pairs)
            ||> List.fold (fun (fixtures, ties, id, busyAcc) (index, (home, away)) ->
                let tieClubs = [ home; away ]

                let firstPick =
                    if canShareFirst && sameDayFreeFor busyAcc tieClubs sharedFirst then
                        sharedFirst
                    else
                        firstFreeDay ctx busyAcc tieClubs notBefore

                let busyAfterFirst = addBusy firstPick tieClubs busyAcc

                let secondPick =
                    match legs with
                    | TwoLegs _ ->
                        Some(
                            firstFreeDay
                                ctx
                                busyAfterFirst
                                tieClubs
                                (firstPick.AddDays(float ctx.Config.TwoLegGapDays))
                        )
                    | SingleLeg _ -> None

                let date, secondLegDate =
                    match secondPick with
                    | Some second when not (sameDayFreeFor busyAfterFirst tieClubs second) -> firstPick, None
                    | Some second when second < firstPick -> second, Some firstPick
                    | other -> firstPick, other

                let busyNext =
                    match secondLegDate with
                    | Some second -> addBusy second tieClubs busyAfterFirst
                    | None -> busyAfterFirst

                let first = makeFixture id ctx.Cup date (Some round) home away

                let second =
                    secondLegDate
                    |> Option.map (fun day -> makeFixture (id + 1) ctx.Cup day (Some round) away home)

                let tie: KnockoutTie =
                    { TieId = firstTieId + index
                      Round = round
                      HomeClubId = home
                      AwayClubId = away
                      Leg1FixtureId = Some first.Id
                      Leg2FixtureId = second |> Option.map _.Id
                      AggregateScore = None
                      WinnerId = None }

                let created = first :: Option.toList second
                (List.rev created @ fixtures), tie :: ties, id + created.Length, busyNext)

        { Fixtures = List.rev fixtures
          Ties = List.rev ties
          NextMatchId = nextId }

    /// Group stage: clubs are dealt into groups by reputation, each group plays a round robin (doubled for two legs), and
    /// the matchdays are dated one after another. Every club of a matchday shares that matchday's free day.
    let private groupStage
        (ctx: CupContext)
        (clubIds: ClubId list)
        (rules: GroupRules)
        (legs: LegFormat)
        (notBefore: DateTime)
        (firstMatchId: int)
        : CupStage =
        let groupCount = max 1 (min rules.GroupCount (clubIds.Length / rules.TeamsPerGroup))

        // Dealing round-robin down the reputation order keeps the strongest clubs in different groups.
        let groups =
            clubIds
            |> List.sortBy (fun club -> -(ctx.Reputation club), club)
            |> List.indexed
            |> List.groupBy (fun (index, _) -> index % groupCount)
            |> List.sortBy fst
            |> List.map (fun (_, members) -> members |> List.map snd)

        let matches =
            groups
            |> List.indexed
            |> List.collect (fun (groupIndex, members) ->
                let pairs =
                    match legs with
                    | TwoLegs _ -> roundRobinPairs members
                    | SingleLeg _ -> singleRoundRobinPairs members

                pairs
                |> List.map (fun (matchday, home, away) -> matchday, groupIndex, home, away))

        let matchdays =
            matches
            |> List.map (fun (matchday, _, _, _) -> matchday)
            |> List.distinct
            |> List.sort

        let fixtures, nextId =
            (([], firstMatchId), matchdays)
            ||> List.fold (fun (fixtures: MatchFixture list, id) matchday ->
                let today = matches |> List.filter (fun (day, _, _, _) -> day = matchday)
                let clubs = today |> List.collect (fun (_, _, home, away) -> [ home; away ])

                let earliest =
                    if fixtures.IsEmpty then
                        notBefore
                    else
                        (fixtures |> List.map _.ScheduledDate |> List.max).AddDays(float ctx.Config.CupRoundGapDays)

                let day = firstFreeDay ctx (busyDays clubs (ctx.Busy @ fixtures)) clubs earliest

                let created =
                    today
                    |> List.mapi (fun offset (_, groupIndex, home, away) ->
                        makeFixture (id + offset) ctx.Cup day (Some(GroupStage groupIndex)) home away)

                fixtures @ created, id + created.Length)

        { Fixtures = fixtures
          Ties = []
          NextMatchId = nextId }

    /// The first stage of a cup. A group format opens with its matchdays; with fewer than four clubs, or with no
    /// groups at all, the knockout opens at once. Later knockout rounds are drawn when the round before is decided.
    let forCupFormat
        (ctx: CupContext)
        (clubIds: ClubId list)
        (format: CupFormat)
        (notBefore: DateTime)
        (firstMatchId: int)
        : CupStage =
        if clubIds.Length < 2 then
            { Fixtures = []
              Ties = []
              NextMatchId = firstMatchId }
        else
            match format with
            | StraightKnockout legs -> knockoutRound ctx legs clubIds notBefore firstMatchId 1
            | GroupThenKnockout(_, legs) when clubIds.Length < 4 ->
                knockoutRound ctx legs clubIds notBefore firstMatchId 1
            | GroupThenKnockout(rules, legs) -> groupStage ctx clubIds rules legs notBefore firstMatchId
