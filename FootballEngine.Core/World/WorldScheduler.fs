namespace FootballEngine.World

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World.Phases
open FootballEngine.World.Supervisors
open FootballEngine.World.Agents

module WorldScheduler =

    type DayExecution =
        { State: GameState
          Clock: WorldClock
          Events: WorldEvent list
          Phases: WorldPhaseTrace list
          PlayedMatches: (MatchId * MatchFixture) list
          PausedMatch: MatchId option }

    type DayFailure =
        { Phase: WorldPhaseTag
          Message: string
          State: GameState
          Clock: WorldClock }

    let private trace phase date clockBefore clockAfter =
        { Phase = phase
          Date = date
          RevisionBefore = clockBefore.Revision
          RevisionAfter = clockAfter.Revision }

    let private runPhase phase date clock state work =
        try
            let nextState, nextClock = work clock state

            let nextClock =
                { nextClock with
                    Revision = nextClock.Revision + 1UL }

            Ok(nextState, nextClock, trace phase date clock nextClock)
        with ex ->
            Error
                { Phase = phase
                  Message = ex.Message
                  State = state
                  Clock = clock }

    let private allFixturesOn (date: DateTime) (state: GameState) =
        state.Competitions
        |> Map.toList
        |> List.collect (fun (_, competition) ->
            competition.Fixtures
            |> Map.toList
            |> List.filter (fun (_, fixture) -> fixture.ScheduledDate.Date = date.Date && not fixture.Played))
        |> List.sortBy fst

    let private disjointBatches fixtures =
        let rec add (remaining: (MatchId * MatchFixture) list) batches =
            match remaining with
            | [] -> batches |> List.map (fun (_, items) -> items |> List.sortBy fst)
            | (matchId, fixture) :: tail ->
                let clubs = Set [ fixture.HomeClubId; fixture.AwayClubId ]

                match
                    batches
                    |> List.tryFindIndex (fun (used, _) -> Set.isEmpty (Set.intersect used clubs))
                with
                | Some index ->
                    let updated =
                        batches
                        |> List.mapi (fun i (used, items) ->
                            if i = index then
                                used + clubs, (matchId, fixture) :: items
                            else
                                used, items)

                    add tail updated
                | None -> add tail ((clubs, [ matchId, fixture ]) :: batches)

        add fixtures []

    // A window's close retires or removes the free agents who sat out the whole window, so the pool is judged at each
    // window, not only at the July roll; a player freed during the window is left for the next one.
    let private settleWindowClose (market: MarketConfig) (today: AgendaEvent list) (state: GameState) : GameState =
        if
            today
            |> List.exists (function
                | WindowCloses _ -> true
                | _ -> false)
        then
            Population.settleWindowFreeAgents WorldEngineConfig.defaultWorldEngine.Population market state
        else
            state

    // The transfer market runs inside ResolveDecisions, in the order a day's deals need: completed operations, the
    // daily advance of open talks, the AI approach pass (which opens new talks after the advance has moved the old
    // ones), squad upkeep, then money. Youth is not here: the academy's intake and life cycle run at the season roll.
    // Club finance settles the season's incoming bids once, on the preseason day the agenda announces.
    let private runAgents
        (balance: FootballEngine.Core.Match.BalanceConfig)
        (today: AgendaEvent list)
        (state: GameState)
        (clock: WorldClock)
        =
        let market = WorldEngineConfig.defaultWorldEngine.Market

        // National squads have no finances and no transfer market of their own: they are not agents of either.
        let professionalClubs =
            state.Clubs |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)

        let financeAgents =
            if WorldAgenda.contains PreseasonStarts today then
                professionalClubs |> Map.toList |> List.map (fst >> ClubAgent.makeFinance)
            else
                []

        let managerAgents =
            professionalClubs
            |> Map.keys
            |> List.ofSeq
            |> List.map (ManagerAgent.make balance market WorldEngineConfig.defaultWorldEngine.People)

        let finance = AgentTypes.mkPhase financeAgents FinanceSupervisor.resolve Finance

        let transfer = TransferPhase.makeWithBalance balance state

        let approaches =
            AgentTypes.mkPhase managerAgents (TransferSupervisor.resolve market) PhaseTag.Transfer


        state
        |> transfer.Run clock
        |> TransferSupervisor.advance market WorldEngineConfig.defaultWorldEngine.People balance
        |> approaches.Run clock
        // Scouting reads the day's market after the approaches, so a report never lands on a player already moved this day.
        |> ScoutingSupervisor.resolve WorldEngineConfig.defaultWorldEngine.Scouting
        |> SquadUpkeep.run market
        |> settleWindowClose market today
        |> finance.Run clock

    let executeDayWithBalance
        (balance: FootballEngine.Core.Match.BalanceConfig, policy: PausePolicy, clock: WorldClock, state: GameState)
        : Result<DayExecution, DayFailure> =
        let date: DateTime = state.CurrentDate.AddDays(1.0)
        let today = WorldAgenda.eventsOn WorldEngineConfig.defaultWorldEngine state date
        let candidate = { state with CurrentDate = date }
        let initial = { clock with PhaseHistory = [] }
        let run phase s c f = runPhase phase date c s f

        let result =
            run ExtractDueWork candidate initial (fun c s ->
                let due = WorldClockOps.dueWork date ExtractDueWork c
                s, WorldClockOps.consumeWork due c)
            |> Result.bind (fun (s, c, t1) ->
                run ApplyEffectiveRecords s c (fun c s ->
                    let due = WorldClockOps.dueWork date ApplyEffectiveRecords c
                    s, WorldClockOps.consumeWork due c)
                |> Result.map (fun (s2, c2, t2) -> s2, c2, [ t1; t2 ]))
            |> Result.bind (fun (s, c, traces) ->
                run PrepareDay s c (fun c s ->
                    // Call-ups come before the day's matches, so a squad called up today can play on it.
                    let s = NationalTeams.onAgenda WorldEngineConfig.defaultWorldEngine today s

                    if WorldAgenda.contains WeekStarts today then
                        TrainingPhase.makeWithBalance balance |> fun p -> p.Run c s, c
                    else
                        s, c)
                |> Result.map (fun (s2, c2, t) -> s2, c2, traces @ [ t ]))
            |> Result.bind (fun (s, c, traces) ->
                let fixtures = allFixturesOn date s

                let hasUserMatch =
                    fixtures |> List.exists (fun (_, f) -> GameState.isUserFixture s f)

                if policy = PauseBeforeUserMatch && hasUserMatch then
                    Ok(s, c, traces, fixtures)
                else
                    run ResolveFixtures s c (fun c s ->
                        disjointBatches fixtures
                        |> List.fold
                            (fun (state, clock: WorldClock) batch ->
                                let next, executions =
                                    MatchPhase.runFixtureExecutionsWithBalance balance batch state

                                let recorded =
                                    executions
                                    |> Array.fold
                                        (fun records (id, execution) -> Map.add id execution records)
                                        clock.MatchExecutions

                                next,
                                { clock with
                                    MatchExecutions = recorded })
                            (s, c))
                    |> Result.map (fun (s2, c2, t) -> s2, c2, traces @ [ t ], fixtures))
            |> Result.bind (fun (s, c, traces, fixtures) ->
                run ConfirmResults s c (fun c s ->
                    FootballEngine.World.Phases.CompetitionProgress.advance
                        WorldEngineConfig.defaultWorldEngine
                        date
                        s,
                    c)
                |> Result.bind (fun (s2, c2, t) ->
                    run SettleObligations s2 c2 (fun c s -> FinancePhase.make.Run c s, c)
                    |> Result.bind (fun (s3, c3, t2) ->
                        // Pulse runs after the agents so it sees the day's transfers; no config carrier exists
                        // for it yet, so the scheduler is the single place that supplies the defaults.
                        run ResolveDecisions s3 c3 (fun c s ->
                            runAgents balance today s c
                            |> FootballEngine.World.Pulse.WorldPulse.runOnAgenda
                                today
                                WorldPulseConfig.defaultWorldPulse
                                date,
                            c)
                        |> Result.bind (fun (s4, c4, t3) ->
                            run CloseDay s4 c4 (fun c s ->
                                let nextClock = WorldClockOps.endDay c
                                s, nextClock)
                            |> Result.map (fun (s5, c5, t4) -> s5, c5, traces @ [ t; t2; t3; t4 ], fixtures)))))

        result
        |> Result.map (fun (nextState, nextClock, traces, fixtures) ->
            let events =
                fixtures
                |> List.choose (fun (id, fixture) ->
                    if fixture.Played then
                        Some
                            { Id = WorldEventId(uint64 (MatchId.value id))
                              EffectiveDate = date
                              Sequence = uint64 (MatchId.value id)
                              Cause = None
                              Entities =
                                [ string (ClubId.value fixture.HomeClubId)
                                  string (ClubId.value fixture.AwayClubId) ]
                              Payload =
                                MatchConfirmed(
                                    id,
                                    fixture.HomeScore |> Option.defaultValue 0,
                                    fixture.AwayScore |> Option.defaultValue 0
                                ) }
                    else
                        None)

            let nextClock = { nextClock with PhaseHistory = traces }

            { State = nextState
              Clock = nextClock
              Events = events
              Phases = traces
              PlayedMatches =
                nextState.Competitions
                |> Map.toList
                |> List.collect (fun (_, comp) -> comp.Fixtures |> Map.toList)
                |> List.filter (fun (_, f) -> f.Played && f.ScheduledDate.Date = date.Date)
                |> List.sortBy fst
              PausedMatch =
                if policy = PauseBeforeUserMatch then
                    fixtures
                    |> List.tryFind (fun (_, fixture) ->
                        GameState.isUserFixture nextState fixture && not fixture.Played)
                    |> Option.map fst
                else
                    None })

    let tickWithBalance balance exclude clock state =
        let policy =
            if Set.contains Match exclude then
                PauseBeforeUserMatch
            else
                RunThroughMatches

        match executeDayWithBalance (balance, policy, clock, state) with
        | Ok day -> day.State, day.Clock
        | Error failure -> failure.State, failure.Clock

    let tickWith exclude clock state =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave None

        tickWithBalance balance exclude clock state

    let tick clock state = tickWith Set.empty clock state

    let tickWithSave saveOpt exclude clock state =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave saveOpt

        tickWithBalance balance exclude clock state

    let tickSave saveOpt clock state =
        tickWithSave saveOpt Set.empty clock state
