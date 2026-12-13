namespace FootballEngine.World.Phases

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World
open FootballEngine.World.Pulse

/// What happens to a free agent who is still unsigned at the roll.
type FreeAgentFate =
    | Stay
    | Retire
    | Leave

/// What the club makes of one of its expiring players at the roll. Only a Wanted player is offered new terms; the
/// others leave free, and the verdict is what the season's report counts.
type RenewalVerdict =
    | Wanted
    | NotWanted
    | TooOld
    | Refuses

/// What keeps the world's population in balance across seasons: clubs renew their own players, unsigned free agents
/// retire or leave football, retired players are archived and coaches retire, and the pool of coaches a club can hire
/// is refilled.
module Population =

    // Read per club by many phases on one day; each club's first league in map order is indexed once per
    // competitions map instead of scanning every competition's club list per question.
    let private leagueLevels =
        System.Runtime.CompilerServices.ConditionalWeakTable<
            Map<CompetitionId, Competition>,
            Lazy<System.Collections.Generic.Dictionary<ClubId, int>>
         >()

    let leagueLevelOf (gs: GameState) (club: ClubId) : int =
        let levels =
            leagueLevels
                .GetValue(
                    gs.Competitions,
                    fun competitions ->
                        lazy
                            (let levels = System.Collections.Generic.Dictionary<ClubId, int>()

                             for c in competitions.Values do
                                 match c.Type with
                                 | NationalLeague(LeagueLevel level, _) ->
                                     for id in c.ClubIds do
                                         levels.TryAdd(id, level) |> ignore
                                 | _ -> ()

                             levels)
                )
                .Value

        match levels.TryGetValue club with
        | true, level -> level
        | false, _ -> 1

    /// A head coach made by the generator the replacement and pool flows share. The detector and entity keep the
    /// seed of each draw apart, so two coaches made on one date do not come out identical.
    let generateHeadCoach
        (detector: string)
        (entityId: int)
        (date: DateTime)
        (clubId: ClubId)
        (gs: GameState)
        : Staff option =
        gs.Clubs
        |> Map.tryFind clubId
        |> Option.bind (fun club ->
            gs.Countries
            |> Map.tryFind club.Nationality
            |> Option.map (fun countryData -> club, countryData))
        |> Option.map (fun (club, countryData) ->
            let nextId =
                if gs.Staff.IsEmpty then
                    1
                else
                    (gs.Staff |> Map.toSeq |> Seq.map (fst >> int) |> Seq.max) + 1

            let seed = PulseRandom.seedFor gs.ExecutionSeed date detector entityId

            FootballEngine.RNG.withSeed seed (fun () ->
                StaffGen.create
                    (StaffId nextId)
                    HeadCoach
                    clubId
                    countryData
                    club.Identity.Philosophy
                    (leagueLevelOf gs clubId)
                    date.Year))

    /// Coaches a club could hire without taking one away from another club.
    let private hireableUnemployed (gs: GameState) : Staff list =
        gs.Staff.Values
        |> Seq.filter (fun s ->
            s.Status = StaffStatus.Unemployed
            && s.Id <> gs.UserStaffId
            && (s.Role = HeadCoach || Staff.canBecomeHeadCoach s))
        |> List.ofSeq

    let private contractedSquad (clubId: ClubId) (gs: GameState) : Player list =
        GameState.affiliatedPlayers clubId gs
        |> List.filter (fun p -> (Player.contractOf p).IsSome)

    let private renewalYears (config: PopulationConfig) (age: int) : int =
        config.RenewYearsByAge
        |> List.tryFind (fun (maxAge, _) -> age <= maxAge)
        |> Option.map snd
        |> Option.defaultValue 1

    /// The one place a club's contract with a player changes outside a transfer: the player's affiliation and any open
    /// market contract change together. The wage room is the caller's to check, since only the caller knows what the
    /// club has committed this season; the club's wage commitment is refreshed from the contracts after the renewals.
    let private applyContract
        (market: MarketConfig)
        (clubId: ClubId)
        (playerId: PlayerId)
        (salary: Money)
        (expiry: int)
        (gs: GameState)
        : GameState option =
        if not (gs.Players.ContainsKey playerId) || not (gs.Clubs.ContainsKey clubId) then
            None
        else
            // A contract record that the market holds is renewed through the market's own rules; a player without
            // one (most of the world, which starts without records) only has his affiliation changed.
            let record =
                gs.Market.Contracts
                |> Map.tryPick (fun cid c ->
                    if c.Employer = clubId && c.Player = playerId then
                        Some(cid, c)
                    else
                        None)

            let marketed =
                match record with
                | Some(cid, c) ->
                    match
                        TransferMarket.renewInGame
                            gs.CurrentDate
                            cid
                            (DateTime(expiry, 6, 30))
                            salary
                            c.MinutesPromised
                            gs
                    with
                    | Ok renewed -> renewed
                    | Error _ -> gs
                | None -> gs

            // A renewal reprices his release clause at what he is worth now; the sell-ons of his old sales still stand.
            let clauses =
                match gs.Players |> Map.tryFind playerId with
                | Some player ->
                    { (Player.contractOf player
                       |> Option.map _.Clauses
                       |> Option.defaultValue ContractClauses.none) with
                        ReleaseClause = ContractRules.releaseClauseFor market player }
                | None -> ContractClauses.none

            Some(
                Roster.renewContract
                    playerId
                    { Salary = salary
                      ExpiryYear = expiry
                      Clauses = clauses }
                    marketed
            )

    /// The verdict on every expiring player of an AI club, read from the state before the roll. Renewals and the
    /// season's report both take it from here, so the report counts the decisions the renewals made. `season` and
    /// `date` are the closing season's, since the roll has not yet moved the calendar on when the club decides.
    let renewalVerdicts
        (config: PopulationConfig)
        (season: int)
        (date: DateTime)
        (gs: GameState)
        : Map<PlayerId, RenewalVerdict> =
        let managed = GameState.managedClub gs

        gs.Clubs
        |> Map.keys
        |> Seq.filter (fun clubId -> managed <> Some clubId)
        |> Seq.collect (fun clubId ->
            let squad = contractedSquad clubId gs
            let ranks = TransferNegotiation.skillRanks squad
            let median = Club.medianSkill squad

            // A player who agreed a free move elsewhere is not offered terms: he has given his word.
            squad
            |> List.filter (fun p ->
                not (gs.Market.PreContracts.ContainsKey p.Id)
                && Player.contractOf p |> Option.exists (fun c -> c.ExpiryYear <= season))
            |> List.map (fun p ->
                let age = Player.age date p

                let rank = ranks |> Map.tryFind p.Id |> Option.defaultValue Int32.MaxValue

                // A club in crisis offers terms only to its best CrisisRenewRank, potential included: the money for the rest is not there.
                let wanted =
                    if
                        gs.Clubs
                        |> Map.tryFind clubId
                        |> Option.exists (fun club -> Finance.inCrisis club.Finance)
                    then
                        rank < config.CrisisRenewRank
                    else
                        rank < config.RenewSquadRank
                        || (age <= config.RenewPotentialMaxAge && p.PotentialSkill > median)

                // A stalled contract is the very thing a renewal resolves, and a transfer request that came from that stall
                // is resolved with it, so neither refuses. Any other unrest refuses, and so does a listing the club made
                // with no unrest behind it: those players want out, not new terms.
                let refusesTerms =
                    match p.Mood.Unrest with
                    | Some UnrestReason.ContractStalled -> false
                    | Some _ -> true
                    | None -> p.Mood.TransferListed

                let verdict =
                    if age > config.RenewMaxAge then TooOld
                    elif refusesTerms then Refuses
                    elif not wanted then NotWanted
                    else Wanted

                p.Id, verdict))
        |> Map.ofSeq

    /// A renewal is offered to each Wanted player of an AI club, best first, and fits only inside the club's room: the
    /// wage budget less the wages of the contracts that run on past this season. A contract ending now is not counted,
    /// since a player not renewed leaves at processContracts and his wage is no longer owed. Each renewal takes its
    /// annual wage out of the room, so the room is the real one at every step. The club the user runs is never renewed.
    let renewExpiring
        (market: MarketConfig)
        (identity: IdentityConfig)
        (config: PopulationConfig)
        (season: int)
        (date: DateTime)
        (gs: GameState)
        : GameState =
        let wanted =
            renewalVerdicts config season date gs
            |> Map.filter (fun _ verdict -> verdict = Wanted)
            |> Map.keys
            |> Set.ofSeq

        let endsNow (p: Player) =
            Player.contractOf p |> Option.exists (fun c -> c.ExpiryYear <= season)

        let renewed =
            gs.Clubs
            |> Map.keys
            |> List.ofSeq
            |> List.fold
                (fun (acc: GameState) clubId ->
                    let squad = contractedSquad clubId acc

                    let runningOn =
                        squad
                        |> List.filter (endsNow >> not)
                        |> List.sumBy (fun p ->
                            Player.contractOf p
                            |> Option.map (fun c -> Finance.annualWage c.Salary)
                            |> Option.defaultValue Money.zero)

                    let budget =
                        acc.Clubs
                        |> Map.tryFind clubId
                        |> Option.map (fun c -> c.Finance.WageBudget)
                        |> Option.defaultValue Money.zero

                    // The club offers first to the players it rates highest, as its coach rates them for a place.
                    let rate =
                        match acc.Clubs |> Map.tryFind clubId with
                        | Some club -> ClubPolicy.selectionScore identity date club
                        | None -> fun p -> float p.CurrentSkill

                    let offered =
                        squad
                        |> List.filter (fun p -> wanted.Contains p.Id)
                        |> List.sortBy (fun p -> -(rate p), p.Id)

                    // A renewal takes a squad place: players whose contracts run on, free signings agreed in the spring
                    // among them, hold theirs first, and the best of the rest are kept up to the target size. A keeper
                    // is kept regardless when none stays, since a club cannot field a team without one.
                    let staying = squad |> List.filter (endsNow >> not)
                    let places = market.TargetSquadMax - staying.Length
                    let keeperStays = staying |> List.exists (fun p -> p.Position = GK)

                    let state, _, _ =
                        offered
                        |> List.fold
                            (fun (state: GameState, room: Money, places: int) (p: Player) ->
                                let age = Player.age date p

                                let current =
                                    Player.contractOf p |> Option.map _.Salary |> Option.defaultValue Money.zero

                                let salary =
                                    max (decimal config.RenewRaise * current) (Player.playerSalary p.CurrentSkill)

                                let wage = Finance.annualWage salary

                                let needed = p.Position = GK && not keeperStays

                                if wage > room || (places <= 0 && not needed) then
                                    state, room, places
                                else
                                    match
                                        applyContract
                                            market
                                            clubId
                                            p.Id
                                            salary
                                            (season + renewalYears config age)
                                            state
                                    with
                                    | Some signed ->
                                        // The stall and any request it caused end with the new terms, so the player does not stay unsettled.
                                        let calm =
                                            { signed with
                                                Players =
                                                    signed.Players
                                                    |> Map.change
                                                        p.Id
                                                        (Option.map (fun q ->
                                                            { q with
                                                                Mood =
                                                                    { q.Mood with
                                                                        Unrest = None
                                                                        UnrestWeeks = 0
                                                                        TransferListed = false } })) }

                                        calm, room - wage, places - 1
                                    | None -> state, room, places)
                            (acc, budget - runningOn, places)

                    state)
                gs

        // The commitments follow the contracts that actually exist after the renewals, not the ones the offers assumed.
        Economy.refreshWageCommitments renewed

    /// What the world keeps of a player once his row leaves the player map: his name, his career totals and the club he
    /// last played for, so news and history still resolve him. `leftFootball` separates a leaver from a retiree.
    let private recordOf
        (gs: GameState)
        (date: DateTime)
        (lastClub: ClubId option)
        (leftFootball: bool)
        (p: Player)
        : FormerPlayer =
        let experience =
            gs.PlayerExperiences
            |> Map.tryFind p.Id
            |> Option.defaultValue PlayerExperience.empty

        { Id = p.Id
          Name = p.Name
          Nationality = p.Nationality
          Birthday = p.Birthday
          Position = p.Position
          RetiredOn = date
          LastClub = lastClub
          Appearances = experience.TotalMatchesPlayed
          Goals = experience.GoalsScored
          LeftFootball = leftFootball }

    /// Removes player rows that have left the world; their archive records are kept by the caller.
    let private withoutRows (leaving: Set<PlayerId>) (gs: GameState) : GameState =
        { gs with
            Players = gs.Players |> Map.filter (fun id _ -> not (leaving.Contains id))
            PlayerExperiences = gs.PlayerExperiences |> Map.filter (fun id _ -> not (leaving.Contains id)) }

    /// Every retiree gets a record when he retires, and his row leaves the player map once RetiredKeepSeasons have
    /// passed. The record keeps his name and career totals, so news and history still resolve him after that.
    let archiveRetired (config: PopulationConfig) (beforeRetirements: GameState) (gs: GameState) : GameState =
        let date = gs.CurrentDate

        let newRecords =
            gs.Players
            |> Map.values
            |> Seq.filter (fun p -> p.Affiliation = Retired && not (gs.FormerPlayers.ContainsKey p.Id))
            |> Seq.map (fun p ->
                let lastClub =
                    beforeRetirements.Players |> Map.tryFind p.Id |> Option.bind Player.clubOf

                p.Id, recordOf gs date lastClub false p)
            |> List.ofSeq

        let formerPlayers =
            newRecords
            |> List.fold (fun (m: Map<PlayerId, FormerPlayer>) (id, record) -> Map.add id record m) gs.FormerPlayers

        let isRetiredRow (id: PlayerId) =
            gs.Players |> Map.tryFind id |> Option.exists (fun p -> p.Affiliation = Retired)

        let leaving =
            formerPlayers
            |> Map.toList
            |> List.filter (fun (id, record) ->
                gs.Season - record.RetiredOn.Year > config.RetiredKeepSeasons && isRetiredRow id)
            |> List.map fst
            |> Set.ofList

        { gs with
            FormerPlayers = formerPlayers }
        |> withoutRows leaving

    /// A free agent the roll found still unsigned (`stale` holds the players already free before the roll) either retires
    /// or, if he is below the bottom league's median times LeaveWorldSkillShare, leaves football. Free agents who were
    /// released this roll are not in `stale`, so they get a full season on the market first. A leaver goes to football
    /// outside the simulated leagues, which is why no club here will ever sign him: he is archived straight away.
    let settleStaleFreeAgents (config: PopulationConfig) (stale: Set<PlayerId>) (gs: GameState) : GameState =
        let date = gs.CurrentDate

        // A national squad belongs to no league, so it must not set the bottom level the threshold is read from.
        let professionalClubs =
            gs.Clubs
            |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
            |> Map.keys

        let bottomLevel =
            professionalClubs
            |> Seq.fold (fun level club -> max level (leagueLevelOf gs club)) 0

        let bottomSquad =
            professionalClubs
            |> Seq.filter (fun club -> leagueLevelOf gs club = bottomLevel)
            |> Seq.collect (fun club -> contractedSquad club gs)
            |> List.ofSeq

        let threshold = float (Club.medianSkill bottomSquad) * config.LeaveWorldSkillShare

        let fate (p: Player) =
            if Player.age date p >= config.FreeAgentRetireAge then
                FreeAgentFate.Retire
            elif float p.CurrentSkill < threshold then
                FreeAgentFate.Leave
            // A senior player no simulated club signed through a whole window is not wanted here: he plays on outside the
            // simulated leagues. Only a young player who can still grow past the bottom division is worth waiting for.
            elif
                Player.age date p > config.StaleProspectMaxAge
                || float p.PotentialSkill < float (Club.medianSkill bottomSquad)
            then
                FreeAgentFate.Leave
            else
                FreeAgentFate.Stay

        let stalePlayers =
            stale
            |> Seq.choose (fun id -> gs.Players.TryFind id)
            |> Seq.filter (fun p -> p.Affiliation = FreeAgent)
            |> List.ofSeq

        let retirees = stalePlayers |> List.filter (fun p -> fate p = FreeAgentFate.Retire)

        let leavers = stalePlayers |> List.filter (fun p -> fate p = FreeAgentFate.Leave)

        let retiredIds = retirees |> List.map _.Id |> Set.ofList
        let leavingIds = leavers |> List.map _.Id |> Set.ofList

        let records =
            leavers
            |> List.map (fun p -> p.Id, recordOf gs date None true p)
            |> List.fold (fun (m: Map<PlayerId, FormerPlayer>) (id, record) -> Map.add id record m) gs.FormerPlayers

        let retired =
            (gs, retirees)
            ||> List.fold (fun state p ->
                let retiredState = Roster.retire p.Id state

                { retiredState with
                    Players =
                        retiredState.Players
                        |> Map.change
                            p.Id
                            (Option.map (fun row ->
                                { row with
                                    Mood =
                                        { row.Mood with
                                            Unrest = None
                                            UnrestWeeks = 0
                                            BenchWeeks = 0
                                            TransferListed = false } })) })

        { retired with
            FormerPlayers = records
            PendingNegotiations =
                gs.PendingNegotiations
                |> Map.filter (fun _ n -> not (retiredIds.Contains n.PlayerId || leavingIds.Contains n.PlayerId)) }
        |> withoutRows leavingIds

    /// Window closing: the free agents who have been on the market since before the window opened are judged by the same
    /// rules as the July roll, so the pool does not carry a player through a whole season unsettled. A player with no
    /// spell at all (generated free) counts as stale; one freed inside the window gets its full window first.
    let settleWindowFreeAgents (config: PopulationConfig) (market: MarketConfig) (gs: GameState) : GameState =
        let opens, _ = MarketConfig.windowAround market (gs.CurrentDate.AddDays -1.0)

        let freeSince (p: Player) =
            match p.History with
            | [] -> true
            | spell :: _ ->
                match spell.Until with
                | Some until -> until < opens
                | None -> false

        let stale =
            gs.Players
            |> Map.values
            |> Seq.filter (fun p -> p.Affiliation = FreeAgent && freeSince p)
            |> Seq.map _.Id
            |> Set.ofSeq

        if stale.IsEmpty then
            gs
        else
            settleStaleFreeAgents config stale gs

    /// A coach past the retirement age with no club retires; an employed head coach retires when his contract has run
    /// out. A club that loses its head coach this way hires a new one at once, since a club without a coach cannot pick a
    /// lineup. The user's own staff are never retired by the world.
    let retireStaff (config: PopulationConfig) (gs: GameState) : GameState =
        let date = gs.CurrentDate

        let retiring (s: Staff) =
            s.Id <> gs.UserStaffId && Staff.age date s >= config.StaffRetireAge

        let vacated =
            gs.Staff.Values
            |> Seq.filter retiring
            |> Seq.choose (fun s ->
                match s.Contract with
                | Some c when s.Role = HeadCoach && s.Status <> StaffRetired && c.ExpiryYear < gs.Season ->
                    Some c.ClubId
                | _ -> None)
            |> List.ofSeq

        let retired =
            gs.Staff
            |> Map.map (fun _ (s: Staff) ->
                if not (retiring s) then
                    s
                else
                    match s.Contract with
                    | None when s.Status = StaffStatus.Unemployed -> { s with Status = StaffRetired }
                    | Some c when s.Role = HeadCoach && c.ExpiryYear < gs.Season ->
                        { s with
                            Status = StaffRetired
                            Contract = None }
                    | _ -> s)

        vacated
        |> List.fold
            (fun (acc: GameState) clubId ->
                // The outgoing coach's sheet goes with him; his successor picks his own.
                let acc =
                    { acc with
                        Clubs =
                            acc.Clubs
                            |> Map.change clubId (Option.map (fun club -> { club with TeamSheet = None })) }

                match generateHeadCoach "succession-coach" (int clubId) date clubId acc with
                | Some coach -> GameState.updateStaff coach acc
                | None -> acc)
            { gs with Staff = retired }

    /// Keeps at least `StaffPoolMinPerClub` unemployed candidates per club, so a sacked or vacated club can always
    /// hire. Generated candidates are unemployed and bound to no club until one of them is hired.
    let refillCoachPool (config: PopulationConfig) (gs: GameState) : GameState =
        let clubs = gs.Clubs.Keys |> List.ofSeq
        let target = int (ceil (config.StaffPoolMinPerClub * float clubs.Length))
        let missing = target - (hireableUnemployed gs).Length

        if missing <= 0 || clubs.IsEmpty then
            gs
        else
            [ 0 .. missing - 1 ]
            |> List.fold
                (fun (acc: GameState) i ->
                    let clubId = clubs[i % clubs.Length]

                    match generateHeadCoach "pool-coach" i gs.CurrentDate clubId acc with
                    | Some coach ->
                        GameState.updateStaff
                            { coach with
                                Contract = None
                                Status = StaffStatus.Unemployed }
                            acc
                    | None -> acc)
                gs
