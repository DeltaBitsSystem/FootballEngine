namespace FootballEngine.World.Phases

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Pulse

/// Squad size outside negotiations: free agents fill an AI club below its floor, windows trim an AI club above its
/// ceiling, and a club in crisis lists the players it can least afford to keep.
module SquadUpkeep =

    let private contracted (clubId: ClubId) (state: GameState) : Player list =
        GameState.getSquad clubId state
        |> List.filter (fun p -> (Player.contractOf p).IsSome)

    let private setListed (ids: PlayerId list) (state: GameState) : GameState =
        { state with
            Players =
                ids
                |> List.fold
                    (fun players id ->
                        players
                        |> Map.change
                            id
                            (Option.map (fun p ->
                                { p with
                                    Mood = { p.Mood with TransferListed = true } })))
                    state.Players }

    /// The players of `squad` that are the club's own. A borrowed player is his owner's to sell or to release: a borrower
    /// that let one go left him free with his loan still running, and the loan sent him back past the owner's ceiling.
    let private owned (state: GameState) (squad: Player list) : Player list =
        squad |> List.filter (fun p -> not (state.Market.Loans.ContainsKey p.Id))

    /// The players a club gives up: lowest value first, oldest among equal value, and never the keepers it must hold.
    /// Releasing one of those made the club sign another the next Monday, past its ceiling.
    let private surplusOf (market: MarketConfig) (state: GameState) (count: int) (squad: Player list) : PlayerId list =
        let date = state.CurrentDate

        let sorted =
            owned state squad
            |> List.sortBy (fun p -> Player.playerValue p.CurrentSkill, -(Player.age date p), p.Id)

        let keepers = squad |> List.filter (fun p -> p.Position = GK) |> List.length

        let rec pick (remaining: Player list) (keepersLeft: int) (taken: PlayerId list) =
            if taken.Length >= count then
                List.rev taken
            else
                match remaining with
                | [] -> List.rev taken
                | p :: rest when p.Position = GK && keepersLeft <= FreeAgency.keeperFloor market ->
                    pick rest keepersLeft taken
                | p :: rest ->
                    let keepersAfter = if p.Position = GK then keepersLeft - 1 else keepersLeft
                    pick rest keepersAfter (p.Id :: taken)

        pick sorted keepers []

    /// Window opening: an AI club above the ceiling lists its surplus, the players it can most easily spare.
    let private listAtWindowOpen (market: MarketConfig) (managed: ClubId option) (state: GameState) : GameState =
        state.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.keys
        |> List.ofSeq
        |> List.fold
            (fun current clubId ->
                if managed = Some clubId then
                    current
                else
                    let squad = contracted clubId current

                    let surplus =
                        if squad.Length > market.TargetSquadMax then
                            surplusOf market current (squad.Length - market.TargetSquadMax) squad
                        else
                            []

                    setListed surplus current)
            state

    /// Inside a window an AI club above its ceiling lists the makeweights that carry it over: the players an approach
    /// named when it chased a quality target at the ceiling. A signing completes on any day of the window, so the
    /// listing is checked daily; the club's last-day release then covers any makeweight still unsold.
    let private listMakeweights (market: MarketConfig) (managed: ClubId option) (state: GameState) : GameState =
        state.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.keys
        |> List.ofSeq
        |> List.fold
            (fun current clubId ->
                let squad = contracted clubId current

                if managed = Some clubId || squad.Length <= market.TargetSquadMax then
                    current
                else
                    SquadAnalysis.makeweights market (squad.Length - market.TargetSquadMax) (owned current squad)
                    |> List.map _.Id
                    |> fun ids -> setListed ids current)
            state

    let private salaryOf (p: Player) : Money =
        Player.contractOf p |> Option.map _.Salary |> Option.defaultValue Money.zero

    /// Weekly on a Monday: a club in crisis lists for sale its highest earners above the club's median salary, until
    /// their wages reach CrisisListWageShare of its annual wage bill. A sale is the only lever a club in trouble has
    /// on that bill; the asking price is discounted by the seller-in-crisis rule in the market.
    let private listCrisisEarners (market: MarketConfig) (managed: ClubId option) (state: GameState) : GameState =
        state.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.keys
        |> List.ofSeq
        |> List.fold
            (fun current clubId ->
                match current.Clubs |> Map.tryFind clubId with
                | Some club when managed <> Some clubId && Finance.inCrisis club.Finance ->
                    let squad = contracted clubId current |> owned current

                    let median =
                        match squad |> List.map salaryOf |> List.sort with
                        | [] -> Money.zero
                        | sorted -> sorted[sorted.Length / 2]

                    let target =
                        decimal market.CrisisListWageShare
                        * (squad |> List.sumBy (fun p -> Finance.annualWage (salaryOf p)))

                    let picked =
                        squad
                        |> List.filter (fun p -> salaryOf p > median)
                        |> List.sortBy (fun p -> -(salaryOf p), p.Id)
                        |> List.fold
                            (fun (acc: PlayerId list, total: Money) p ->
                                if total >= target then
                                    acc, total
                                else
                                    p.Id :: acc, total + Finance.annualWage (salaryOf p))
                            ([], Money.zero)
                        |> fst

                    setListed picked current
                | _ -> current)
            state

    /// The first Monday of a transfer window: the one day in each window on which a development signing can be made, so
    /// a club takes at most DevelopmentSignsPerWindow youngsters a window.
    let private isWindowFirstMonday (market: MarketConfig) (date: DateTime) : bool =
        let opens (month: int) (day: int) =
            let start = DateTime(date.Year, month, day)
            date >= start && date < start.AddDays(7.0)

        date.DayOfWeek = DayOfWeek.Monday
        && (opens market.SummerOpenMonth market.SummerOpenDay
            || opens market.WinterOpenMonth market.WinterOpenDay)

    /// A free agent the club may have today, with what it pays him.
    type private Signing = Player * FreeAgentTerms

    let private onTerms
        (engine: WorldEngineConfig)
        (gs: GameState)
        (suitor: FreeAgentSuitor)
        (p: Player)
        : Signing option =
        if p.Status = Available then
            FreeAgency.answer engine gs suitor p
            |> Result.toOption
            |> Option.map (fun terms -> p, terms)
        else
            None

    /// A club cannot play without a keeper, so one below the keeper floor signs one before any other rule applies, even
    /// past the ceiling. The best keeper it can afford goes first; when none fits the wage room, the cheapest keeper
    /// signs anyway, since a lineup without a keeper is unplayable and that costs more than the wage overrun.
    let private keeperSigning (club: Club) (terms: Player -> Signing option) (pool: Player list) : Signing option =
        let keepers = pool |> List.filter (fun p -> p.Position = GK) |> List.choose terms

        keepers
        |> List.filter (fun (_, agreed) -> TransferNegotiation.hasWageRoom club agreed.Salary)
        |> List.sortBy (fun (p, _) -> -p.CurrentSkill, p.Id)
        |> List.tryHead
        |> Option.orElseWith (fun () ->
            keepers
            |> List.sortBy (fun (p, _) -> Player.playerSalary p.CurrentSkill, p.Id)
            |> List.tryHead)

    /// A club below the squad floor signs the cheapest free agent, wage room or not: a club cannot field a team below
    /// MinSquad, so the overrun is the price of a playable squad. Cheapest first keeps that overrun as small as the
    /// market allows.
    let private squadFloorSigning (terms: Player -> Signing option) (pool: Player list) : Signing option =
        pool
        |> Seq.sortBy (fun p -> Player.playerSalary p.CurrentSkill, p.Id)
        |> Seq.tryPick terms

    /// On the first Monday of a window a club below its ceiling takes the free youngster with the most potential, as long
    /// as his potential reaches the club's median skill and it can pay him. A youngster below the median is left
    /// to the market: the club would have to carry him at a level he would not play at.
    let private developmentSigning
        (market: MarketConfig)
        (date: DateTime)
        (squad: Player list)
        (terms: Player -> Signing option)
        (pool: Player list)
        : Signing option =
        if market.DevelopmentSignsPerWindow < 1 || not (isWindowFirstMonday market date) then
            None
        else
            let median = Club.medianSkill squad

            pool
            |> Seq.filter (fun p -> Player.age date p <= market.DevelopmentMaxAge && p.PotentialSkill >= median)
            |> Seq.sortBy (fun p -> -p.PotentialSkill, p.Id)
            |> Seq.tryPick terms

    /// Every day: the AI clubs go for the free agents who would play for them, one of the first eighteen and no worse than
    /// second in his position. The biggest club asks first, since he would choose it over the others, and each club signs
    /// by the week and the money every club has. Without this pass a good player waited for a Monday and a club with that
    /// one position to fill, and the user had his pick of them.
    let private courtFreeAgents (engine: WorldEngineConfig) (managed: ClubId option) (state: GameState) : GameState =
        let market = engine.Market

        let pool =
            GameState.freeAgents state
            |> List.ofSeq
            |> List.sortBy (fun p -> -p.CurrentSkill, p.Id)

        if pool.IsEmpty then
            state
        else
            state.Clubs.Values
            |> Seq.filter (fun club -> club.Kind = ClubKind.Professional && managed <> Some club.Id)
            |> Seq.sortBy (fun club -> -club.Reputation, club.Id)
            |> Seq.fold
                (fun (current: GameState, pool: Player list) club ->
                    let suitor = FreeAgency.suitor current club

                    if not (FreeAgency.mayRegister market suitor) then
                        current, pool
                    else
                        let bar =
                            suitor.Squad
                            |> List.map _.CurrentSkill
                            |> List.sortDescending
                            |> List.tryItem (market.RegularSellRank - 1)
                            |> Option.defaultValue 0

                        pool
                        |> Seq.takeWhile (fun p -> p.CurrentSkill > bar)
                        |> Seq.filter (fun p ->
                            TransferNegotiation.minutesShare market suitor.Squad p
                            >= market.RotationMinutesShare)
                        |> Seq.tryPick (onTerms engine current suitor)
                        |> function
                            | Some(p, terms) ->
                                FreeAgency.sign market club.Id terms p current,
                                pool |> List.filter (fun q -> q.Id <> p.Id)
                            | None -> current, pool)
                (state, pool)
            |> fst

    /// Weekly on a Monday: an AI club below the squad floor signs free agents for its most urgent position, one a week
    /// at most, only while it can pay them. A club above it fills up to FreeAgentFillSize with players near its level.
    let private signFreeAgents (engine: WorldEngineConfig) (managed: ClubId option) (state: GameState) : GameState =
        let date = state.CurrentDate
        let market = engine.Market
        let minSquad = engine.MinSquad

        // Clubs with the fewest keepers choose first. The free keepers are shared, and a club with none cannot play; a
        // club with two would otherwise take the last free keeper in id order and leave a keeperless club to wait a week.
        let keepersOf (clubId: ClubId) =
            contracted clubId state |> List.filter (fun p -> p.Position = GK) |> List.length

        // The free agents best first, the order every quality search takes. A signing changes only the player it
        // signs, so the pool stays valid for the whole pass once he leaves it; rebuilding and sorting it from the
        // world's players for each club and each search grew with clubs times players.
        let pool =
            GameState.freeAgents state
            |> List.ofSeq
            |> List.sortBy (fun p -> -p.CurrentSkill, p.Id)

        state.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.keys
        |> List.ofSeq
        |> List.sortBy (fun clubId -> keepersOf clubId, clubId)
        |> List.fold
            (fun (current, pool) clubId ->
                let signOne (gs: GameState) (pool: Player list) =
                    let club = gs.Clubs[clubId]
                    let suitor = FreeAgency.suitor gs club
                    let squad = suitor.Squad
                    let terms = onTerms engine gs suitor

                    if FreeAgency.shortOfKeepers market squad then
                        keeperSigning club terms pool
                    elif squad.Length < minSquad then
                        squadFloorSigning terms pool
                    // An embargoed club registers only what it needs to field a team: the floors above.
                    elif not (FreeAgency.mayRegister market suitor) then
                        None
                    else
                        let needs = SquadAnalysis.assessNeeds market squad

                        let belowFloor =
                            if squad.Length >= market.TargetSquadMin then
                                None
                            else
                                let wanted =
                                    needs
                                    |> List.tryPick (function
                                        | NeedsPosition p -> Some(Some p)
                                        | _ -> None)
                                    |> Option.orElseWith (fun () ->
                                        needs
                                        |> List.tryPick (function
                                            | NeedsDepth p -> Some(Some p)
                                            | _ -> None))
                                    |> Option.defaultValue None

                                pool
                                |> Seq.filter (fun p ->
                                    match wanted with
                                    | Some pos -> p.Position = pos
                                    | None -> true)
                                |> Seq.tryPick terms

                        // Between the floor and FreeAgentFillSize a club takes a free agent near its own median skill, so
                        // a thin squad grows without buying players. The median is the club's own, and the share
                        // lets a short club sign a depth player just below its level rather than only one above it.
                        let fill () =
                            if squad.Length < market.TargetSquadMin || squad.Length >= market.FreeAgentFillSize then
                                None
                            else
                                let fillFloor = float (Club.medianSkill squad) * market.FillMinShareOfMedian

                                pool
                                |> Seq.filter (fun p ->
                                    float p.CurrentSkill >= fillFloor
                                    && Player.age date p <= market.FreeAgentFillMaxAge)
                                |> Seq.tryPick terms

                        belowFloor
                        |> Option.orElseWith fill
                        |> Option.orElseWith (fun () -> developmentSigning market date squad terms pool)

                if managed = Some clubId then
                    current, pool
                else
                    // A club short of the floor signs as many as the deficit in one Monday: the weekly cap paces
                    // ordinary signings, but a squad below its floor cannot play a match while it waits.
                    let deficit = minSquad - (contracted clubId state |> List.length)

                    [ 1 .. max market.FreeAgentSigningsPerWeek deficit ]
                    |> List.fold
                        (fun (gs, pool) _ ->
                            match signOne gs pool with
                            | Some(p, terms) ->
                                let squad = contracted clubId gs

                                // Only a missing keeper is signed at the ceiling; the club lets its weakest man go for him.
                                let leaving =
                                    if squad.Length < market.TargetSquadMax then
                                        []
                                    else
                                        surplusOf market gs (squad.Length + 1 - market.TargetSquadMax) squad

                                leaving
                                |> List.fold
                                    (fun state id -> Transfer.release id state)
                                    (FreeAgency.sign market clubId terms p gs),
                                pool |> List.filter (fun q -> q.Id <> p.Id)
                            | None -> gs, pool)
                        (current, pool))
            (state, pool)
        |> fst

    /// An AI club still below the squad floor after the free-agent pass, because the pool has no one it can sign,
    /// promotes its most promising academy prospects to make up the numbers: a club short of players fields its youth
    /// before it fails to field a team. It runs the same day as the pass, so the floor holds whenever the pool is dry.
    let private promoteToFloor (minSquad: int) (market: MarketConfig) (managed: ClubId option) (state: GameState) =
        state.Clubs
        |> Map.filter (fun clubId club -> club.Kind = ClubKind.Professional && managed <> Some clubId)
        |> Map.keys
        |> List.ofSeq
        |> List.fold
            (fun (gs: GameState) clubId ->
                let deficit = minSquad - (contracted clubId gs |> List.length)

                if deficit <= 0 then
                    gs
                else
                    GameState.affiliatedPlayers clubId gs
                    |> List.filter (fun p -> p.Affiliation = YouthProspect clubId)
                    |> List.sortBy (fun p -> -p.PotentialSkill, p.Id)
                    |> List.truncate deficit
                    |> List.fold
                        (fun (acc: GameState) prospect ->
                            match
                                TransferMarket.promoteYouthToFloor
                                    acc.CurrentDate
                                    clubId
                                    prospect.Id
                                    (Wages.at acc.Clubs[clubId] prospect.CurrentSkill)
                                    (FreeAgency.contractYears market (Player.age acc.CurrentDate prospect))
                                    Prospect
                                    0
                                    acc
                            with
                            | Ok promoted -> promoted
                            | Error _ -> acc)
                        gs)
            state

    /// Window closing: an AI club still above the ceiling releases its surplus. The user's league hears about the
    /// release of a club's top players; a release of anyone else is not news.
    let private releaseAtWindowClose
        (pulse: WorldPulseConfig)
        (market: MarketConfig)
        (managed: ClubId option)
        (state: GameState)
        : GameState =
        let date = state.CurrentDate

        state.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.keys
        |> List.ofSeq
        |> List.fold
            (fun current clubId ->
                let squad = contracted clubId current

                if managed = Some clubId || squad.Length <= market.TargetSquadMax then
                    current
                else
                    let ranks = TransferNegotiation.skillRanks squad

                    let released =
                        surplusOf market current (squad.Length - market.TargetSquadMax) squad
                        |> List.choose (fun id -> current.Players |> Map.tryFind id)

                    released
                    |> List.fold
                        (fun gs player ->
                            let rank = ranks |> Map.tryFind player.Id |> Option.defaultValue Int32.MaxValue
                            let scope = NewsDesk.classifyScope gs [ clubId ]

                            let next = Transfer.release player.Id gs

                            if rank < market.ImportantSellRank && scope <> NewsScope.World then
                                NewsDesk.publish
                                    pulse
                                    date
                                    [ NewsKind.Released(player.Id, clubId),
                                      NewsImportance.Notable,
                                      scope,
                                      [ clubId ],
                                      [ player.Id ] ]
                                    next
                            else
                                next)
                        current)
            state

    /// Runs every day; each step checks its own calendar day, so the daily cadence costs nothing on quiet days.
    let run (ctx: WorldContext) (state: GameState) : GameState =
        let market = ctx.Engine.Market
        let date = state.CurrentDate
        let managed = ctx.ManagedClub

        let state =
            if MarketConfig.windowOpensOn market date then
                listAtWindowOpen market managed state
            else
                state

        let state =
            if MarketConfig.windowOpen market date then
                listMakeweights market managed state
            else
                state

        let state = courtFreeAgents ctx.Engine managed state

        let state =
            if date.DayOfWeek = DayOfWeek.Monday then
                listCrisisEarners market managed state
                |> signFreeAgents ctx.Engine managed
                |> promoteToFloor ctx.Engine.MinSquad market managed
            else
                state

        // The last day's late talks sign players after its upkeep, so the clubs are trimmed again on the first day shut.
        if
            MarketConfig.windowClosesOn market date
            || MarketConfig.windowClosesOn market (date.AddDays -1.0)
        then
            releaseAtWindowClose ctx.Pulse market managed state
        else
            state
