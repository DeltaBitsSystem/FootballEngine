namespace FootballEngine.World

open FootballEngine


open FootballEngine.Core.Match
open FootballEngine.World.Phases
open MatchOutcome
open FootballEngine.Domain

module WorldRunner =

    type DayResult =
        { GameState: GameState
          WorldClock: WorldClock
          PlayedMatches: (MatchId * MatchFixture) list
          Logs: string list
          SeasonComplete: bool }

    type SeasonResult =
        { Summary: string list
          SeasonFinalGs: GameState
          NextSeasonGs: GameState
          NextSeasonClock: WorldClock }

    type SeasonError =
        | NoFixturesToPlay
        | SimulationErrors of string list

    type UserMatchResult =
        { DayResult: DayResult
          MatchReplay: Replay.ReplayData option }

    let private clubName (gs: GameState) (clubId: ClubId) : string =
        gs.Clubs |> Map.tryFind clubId |> Option.map _.Name |> Option.defaultValue ""

    let private isSeasonComplete (gs: GameState) =
        let relevant =
            gs.Competitions
            |> Map.values
            |> Seq.filter (fun comp -> comp.Season = gs.Season)
            |> Seq.toList

        not relevant.IsEmpty && relevant |> List.forall Competition.isComplete

    // Each season numbers its fixtures above the highest existing id, so the highest ids are the most recent seasons.
    let private keepNewestExecutions (executions: Map<MatchId, 'V>) : Map<MatchId, 'V> =
        executions
        |> Map.toList
        |> List.sortByDescending fst
        |> List.truncate WorldEngineConfig.defaultWorldEngine.MatchExecutionsKept
        |> Map.ofList

    // Pending actions are kept whatever their age: dropping one would silently remove a decision the user owes.
    let private keepNewestInbox (messages: InboxMessage list) : InboxMessage list =
        let config = WorldEngineConfig.defaultWorldEngine

        messages
        |> List.sortByDescending (fun (m: InboxMessage) -> m.Date, m.Id)
        |> List.indexed
        |> List.filter (fun (index, m) -> index < config.InboxKept || (m.RequiresAction && m.ActionTaken.IsNone))
        |> List.map snd

    let advanceDaysWithBalance
        (balance: FootballEngine.Core.Match.BalanceConfig)
        (days: int)
        (clock: WorldClock)
        (gs: GameState)
        : DayResult =

        let rec loop remaining clock gs accumulated =
            if remaining = 0 then
                { GameState = gs
                  WorldClock = clock
                  PlayedMatches = accumulated
                  Logs = []
                  SeasonComplete = isSeasonComplete gs }
            else
                let gs2, clock1 =
                    if remaining = 1 then
                        WorldScheduler.tickWithBalance balance (Set.singleton Match) clock gs
                    else
                        WorldScheduler.tickWithBalance balance Set.empty clock gs

                let todayPlayed =
                    gs2.Competitions
                    |> Map.toSeq
                    |> Seq.collect (fun (_, comp) ->
                        comp.Fixtures
                        |> Map.toSeq
                        |> Seq.filter (fun (_, f) -> f.Played && f.ScheduledDate.Date = gs2.CurrentDate.Date))
                    |> List.ofSeq

                if isSeasonComplete gs2 then
                    { GameState = gs2
                      WorldClock = clock1
                      PlayedMatches = accumulated @ todayPlayed
                      Logs = []
                      SeasonComplete = true }
                else
                    loop (remaining - 1) clock1 gs2 (accumulated @ todayPlayed)

        loop days clock gs []

    let advanceDays (days: int) (clock: WorldClock) (gs: GameState) : DayResult =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave None

        advanceDaysWithBalance balance days clock gs

    let advanceDaysWithSave
        (saveOpt: FootballEngine.Settings.SaveSettings option)
        (days: int)
        (clock: WorldClock)
        (gs: GameState)
        : DayResult =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave saveOpt

        advanceDaysWithBalance balance days clock gs

    /// Contract adapter used by callers that advance by a logical date range.
    /// It delegates to the established daily runner so all phases keep one
    /// ordering and one source of truth.
    let advanceWithBalance
        (balance: FootballEngine.Core.Match.BalanceConfig)
        (request: AdvanceRequest)
        (clock: WorldClock)
        (state: WorldState)
        : AdvanceResult =
        if request.ExpectedRevision <> clock.Revision then
            { State = state
              ConfirmedRevision = clock.Revision
              Events = []
              StoppedBecause = InvalidRequest "World revision is stale" }
        elif request.UntilDate < request.FromDate then
            { State = state
              ConfirmedRevision = clock.Revision
              Events = []
              StoppedBecause = InvalidRequest "AdvanceRequest.UntilDate must be >= FromDate" }
        elif request.CancellationRequested then
            { State = state
              ConfirmedRevision = clock.Revision
              Events = []
              StoppedBecause = Cancelled }
        else
            let rec loop
                (currentState: GameState)
                (currentClock: WorldClock)
                (events: WorldEvent list)
                (remaining: int)
                =
                if request.CancellationRequested then
                    { State = currentState
                      ConfirmedRevision = currentClock.Revision
                      Events = events
                      StoppedBecause = Cancelled }
                elif remaining <= 0 then
                    { State = currentState
                      ConfirmedRevision = currentClock.Revision
                      Events = events
                      StoppedBecause = ReachedLimit }
                else
                    match
                        WorldScheduler.executeDayWithBalance (balance, request.PausePolicy, currentClock, currentState)
                    with
                    | Error failure ->
                        { State = failure.State
                          ConfirmedRevision = failure.Clock.Revision
                          Events = events
                          StoppedBecause = Failed(string failure.Phase, failure.Message) }
                    | Ok day ->
                        let dayEvent =
                            { Id = WorldEventId(day.Clock.Revision)
                              EffectiveDate = day.State.CurrentDate
                              Sequence = day.Clock.Revision
                              Cause = None
                              Entities = []
                              Payload = WorldAdvanced(currentState.CurrentDate, day.State.CurrentDate) }

                        let allEvents = events @ day.Events @ [ dayEvent ]

                        match request.PausePolicy, day.PausedMatch with
                        | PauseBeforeUserMatch, Some matchId ->
                            { State = day.State
                              ConfirmedRevision = day.Clock.Revision
                              Events = allEvents
                              StoppedBecause = PausedForMatch matchId }
                        | _ -> loop day.State day.Clock allEvents (remaining - 1)

            let days = int (request.UntilDate - request.FromDate).TotalDays
            loop state clock [] days

    let applyCommand
        (balance: FootballEngine.Core.Match.BalanceConfig)
        (command: WorldCommand)
        (clock: WorldClock)
        (state: WorldState)
        : Result<AdvanceResult, string> =
        match WorldCommand.validate command with
        | Error error -> Error error
        | Ok() ->
            match command.Action with
            | AdvanceDays days ->
                let request =
                    { FromDate = state.CurrentDate
                      UntilDate = state.CurrentDate.AddDays(float days)
                      PausePolicy = RunThroughMatches
                      ExpectedRevision = command.ExpectedRevision
                      CancellationRequested = false }

                Ok(advanceWithBalance balance request clock state)
            | ConfirmMatch _
            | ChangeBalance _ -> Error "WorldCommand action requires its owning phase"

    let advanceToNextSeasonWithBalance
        (balance: FootballEngine.Core.Match.BalanceConfig)
        (clock: WorldClock)
        (gs: GameState)
        : SeasonResult =
        // Tournament caps and the champion are settled before the roll replaces the tournament's fixtures.
        let gs = FootballEngine.World.Phases.NationalTeams.settleTournament gs
        let summary = SeasonPhase.computeSeasonSummary gs

        // Free agents unsigned before the roll are the ones it judges for retirement or leaving; a player freed by this
        // roll's processContracts has not yet had a season on the market, so he is not in this set.
        let staleFreeAgents =
            gs.Players
            |> Map.filter (fun _ p -> p.Affiliation = FreeAgent)
            |> Map.keys
            |> Set.ofSeq

        // A new season issues new fixtures; carried-over ids could make the pulse skip a result.
        let rolled =
            { SeasonPhase.runEndOfSeason balance gs with
                PulseProcessed = Set.empty }

        // The ceremony reads the finished season, so it needs `gs`; it runs after the roll only to publish onto the
        // new state, whose retirements it must not displace. The population steps follow the retirements they archive.
        let retired =
            FootballEngine.World.Pulse.PlayerStories.seasonRoll WorldPulseConfig.defaultWorldPulse gs rolled

        let nextGs =
            SeasonPhase.runAfterRetirements staleFreeAgents rolled retired
            |> FootballEngine.World.Pulse.SeasonCeremony.apply WorldPulseConfig.defaultWorldPulse gs

        let nextClock =
            { WorldClockOps.init () with
                MatchExecutions = keepNewestExecutions clock.MatchExecutions }

        { Summary = summary
          SeasonFinalGs = gs
          NextSeasonGs =
            { nextGs with
                Inbox = keepNewestInbox nextGs.Inbox }
          NextSeasonClock = nextClock }

    let advanceToNextSeason (clock: WorldClock) (gs: GameState) : SeasonResult =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave None

        advanceToNextSeasonWithBalance balance clock gs

    let advanceToNextSeasonWithSave
        (saveOpt: FootballEngine.Settings.SaveSettings option)
        (clock: WorldClock)
        (gs: GameState)
        : SeasonResult =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave saveOpt

        advanceToNextSeasonWithBalance balance clock gs

    /// The one way to play out a season: every remaining day runs the full world loop, so training, wages, agents and
    /// the pulse happen exactly as when the player advances by hand. The loop stops at the last fixture, the point
    /// where the player's own day advance stops (SeasonComplete), so both paths roll over from the same day.
    let simulateRestOfSeasonWithBalance
        (balance: FootballEngine.Core.Match.BalanceConfig)
        (clock: WorldClock)
        (gs: GameState)
        : Result<SeasonResult, SeasonError> =
        let hasUnplayed =
            gs.Competitions
            |> Map.exists (fun _ comp -> comp.Fixtures |> Map.exists (fun _ f -> not f.Played))

        if not hasUnplayed then
            Error NoFixturesToPlay
        else
            let config = WorldEngineConfig.defaultWorldEngine

            let nextSeasonStart =
                System.DateTime(gs.Season + 1, config.SeasonStartMonth, config.SeasonStartDay)

            // The calendar bound is a guard against fixtures that can never be played; the season then rolls anyway.
            let rec play (clock: WorldClock) (state: GameState) : Result<WorldClock * GameState, SeasonError> =
                if isSeasonComplete state || state.CurrentDate.Date.AddDays 1.0 >= nextSeasonStart then
                    Ok(clock, state)
                else
                    match WorldScheduler.executeDayWithBalance (balance, RunThroughMatches, clock, state) with
                    | Error failure -> Error(SimulationErrors [ $"{string failure.Phase}: {failure.Message}" ])
                    | Ok day -> play day.Clock day.State

            match play clock gs with
            | Error error -> Error error
            | Ok(finalClock, finalState) -> Ok(advanceToNextSeasonWithBalance balance finalClock finalState)

    let simulateRestOfSeason (clock: WorldClock) (gs: GameState) : Result<SeasonResult, SeasonError> =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave None

        simulateRestOfSeasonWithBalance balance clock gs

    let simulateRestOfSeasonWithSave
        (saveOpt: FootballEngine.Settings.SaveSettings option)
        (clock: WorldClock)
        (gs: GameState)
        : Result<SeasonResult, SeasonError> =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave saveOpt

        simulateRestOfSeasonWithBalance balance clock gs

    let prepareUserMatchJobWithBalance
        (balance: FootballEngine.Core.Match.BalanceConfig)
        (clock: WorldClock)
        (gs: GameState)
        (matchId: MatchId)
        : Result<MatchJob, string> =
        let fixtureOpt =
            gs.Competitions
            |> Map.toSeq
            |> Seq.collect (fun (_, comp) -> comp.Fixtures |> Map.toSeq)
            |> Seq.tryFind (fun (fixtureId, fixture) ->
                fixtureId = matchId
                && fixture.ScheduledDate.Date = gs.CurrentDate.Date
                && MatchFixture.isPending fixture
                && GameState.isUserFixture gs fixture)

        match fixtureOpt with
        | None -> Error "No pending user match today"
        | Some(fixtureId, fixture) ->
            let gsReady =
                gs
                |> FootballEngine.World.Agents.GamePlanner.prepareForFixtures
                    balance.RivalManager
                    [ fixtureId, fixture ]
                |> LineupOps.ensureForClub fixture.HomeClubId
                |> LineupOps.ensureForClub fixture.AwayClubId

            match EffectiveConfig.fromBalance balance, MatchContextBuilder.build gsReady fixture balance with
            | Error error, _ -> Error(sprintf "Invalid match configuration: %A" error)
            | _, None -> Error "Match simulation failed: missing lineup"
            | Ok effective, Some context ->
                let input =
                    MatchInput.create
                        (uint64 (MatchId.value fixtureId))
                        (MatchContextBuilder.seedOf gs.ExecutionSeed fixtureId)
                        effective
                        context

                Ok(MatchJob.create fixtureId fixture.ScheduledDate clock.Revision input)

    let prepareReplayJob (clock: WorldClock) (gs: GameState) (matchId: MatchId) : Result<MatchJob, string> =
        match Map.tryFind matchId clock.MatchExecutions with
        | None -> Error "The requested match has no recorded execution"
        | Some(input, _) ->
            let fixtureOpt =
                gs.Competitions
                |> Map.toSeq
                |> Seq.collect (fun (_, comp) -> comp.Fixtures |> Map.toSeq)
                |> Seq.tryFind (fun (fixtureId, fixture) ->
                    fixtureId = matchId
                    && MatchFixture.isPlayed fixture
                    && MatchFixture.involves gs.UserClubId fixture)

            match fixtureOpt with
            | None -> Error "The requested replay fixture could not be found"
            | Some(_, fixture) -> Ok(MatchJob.create matchId fixture.ScheduledDate clock.Revision input)

    let matchJobResult (job: MatchJob) (commands: MatchCommand list) (outcome: MatchOutcome) : MatchJobResult =
        let homePlayerStats, awayPlayerStats =
            MatchOutcome.extractPlayerStatsFromWorld job.Input.Context outcome.Final outcome.Events

        { Input = job.Input
          Commands = commands
          MatchId = job.MatchId
          SourceRevision = job.SourceRevision
          InputHash = job.InputHash
          ResultHash = MatchJob.resultHash job outcome
          HomeScore = outcome.Final.State.HomeScore
          AwayScore = outcome.Final.State.AwayScore
          EventsHash = outcome.EventsHash
          Events = MatchEvent.record outcome.Events
          Review = MatchOutcome.review job.Input.Context outcome.Events
          InjuredPlayers = MatchContextBuilder.injuredOf outcome.Events |> Set.toList
          HomePlayerStats = homePlayerStats
          AwayPlayerStats = awayPlayerStats
          Metrics = outcome.Final.Home.Stats, outcome.Final.Away.Stats
          Replay = outcome.Replay }

    /// Applies a completed match job without re-running the match. The job
    /// result is deliberately World-free; every world-side consequence is
    /// committed once, after revision, fixture and input-hash validation.
    let commitUserMatchJobWithBalance
        (balance: FootballEngine.Core.Match.BalanceConfig)
        (clock: WorldClock)
        (gs: GameState)
        (result: MatchJobResult)
        : Result<UserMatchResult, string> =
        if clock.Revision <> result.SourceRevision then
            Error "Match result is stale for the current world revision"
        else
            let fixtureOpt =
                gs.Competitions
                |> Map.toSeq
                |> Seq.collect (fun (_, comp) -> comp.Fixtures |> Map.toSeq)
                |> Seq.tryFind (fun (fixtureId, fixture) -> fixtureId = result.MatchId)

            match fixtureOpt with
            | None -> Error "Match result references an unknown fixture"
            | Some(fixtureId, fixture) when MatchFixture.isPlayed fixture -> Error "Match result was already committed"
            | Some(fixtureId, fixture) ->
                // The plan is a pure function of the state and the fixture, so it comes out the same as when the job was
                // prepared and the input hash still matches.
                let gsReady =
                    gs
                    |> FootballEngine.World.Agents.GamePlanner.prepareForFixtures
                        balance.RivalManager
                        [ fixtureId, fixture ]
                    |> LineupOps.ensureForClub fixture.HomeClubId
                    |> LineupOps.ensureForClub fixture.AwayClubId

                match EffectiveConfig.fromBalance balance, MatchContextBuilder.build gsReady fixture balance with
                | Error error, _ -> Error(sprintf "Invalid match configuration: %A" error)
                | _, None -> Error "Match result cannot be committed because the lineup is unavailable"
                | Ok effective, Some ctx ->
                    let input =
                        MatchInput.create
                            (uint64 (MatchId.value fixtureId))
                            (MatchContextBuilder.seedOf gs.ExecutionSeed fixtureId)
                            effective
                            ctx

                    let job =
                        MatchJob.create fixtureId fixture.ScheduledDate result.SourceRevision input

                    let recordedJob =
                        MatchJob.create fixtureId fixture.ScheduledDate result.SourceRevision result.Input

                    if recordedJob.InputHash <> result.InputHash || job.InputHash <> result.InputHash then
                        Error "Match result input hash does not match the current fixture input"
                    elif
                        MatchJob.resultHashFromFacts job result.HomeScore result.AwayScore result.EventsHash
                        <> result.ResultHash
                    then
                        Error "Match result hash is invalid"
                    elif MatchOutcomeHash.eventsHash result.Events <> result.EventsHash then
                        Error "Match result event hash is invalid"
                    else
                        let playedFixture =
                            { fixture with
                                Played = true
                                HomeScore = Some result.HomeScore
                                AwayScore = Some result.AwayScore
                                Events = result.Events
                                Review = Some result.Review }

                        let outcome =
                            { FixtureId = fixtureId
                              Fixture = playedFixture
                              HomeScore = result.HomeScore
                              AwayScore = result.AwayScore
                              InjuredPlayers = result.InjuredPlayers |> Set.ofList
                              HomePlayerStats = result.HomePlayerStats
                              AwayPlayerStats = result.AwayPlayerStats }

                        let finalGs =
                            applyPostMatchLoad balance.Training [| outcome |] gsReady
                            |> applyOutcomes balance.CollectiveAttack (fixtureToCompMap gsReady) [| outcome |]

                        let clubOfPlayer =
                            fun pid -> gsReady.Players |> Map.tryFind pid |> Option.bind Player.clubOf

                        let metrics =
                            MatchMetrics.extract result.Events fixture.HomeClubId fixture.AwayClubId clubOfPlayer

                        let updateCoord (clubId: ClubId) (isHome: bool) (state: GameState) : GameState =
                            let passRate =
                                if isHome then
                                    metrics.PassAccuracyHome
                                else
                                    metrics.PassAccuracyAway

                            match state.Clubs |> Map.tryFind clubId with
                            | None -> state
                            | Some club ->
                                let injuredCount = result.InjuredPlayers |> Set.ofList |> Set.count
                                let decay = System.Math.Clamp(1.0 - 0.05 * float injuredCount, 0.5, 1.0)

                                let updatedCoordination =
                                    { club.CoordinationMemory with
                                        PressingCoordination =
                                            System.Math.Clamp(
                                                (club.CoordinationMemory.PressingCoordination + (passRate - 0.5) * 0.1)
                                                * decay,
                                                0.5,
                                                1.5
                                            ) }

                                { state with
                                    Clubs =
                                        state.Clubs
                                        |> Map.add
                                            clubId
                                            { club with
                                                CoordinationMemory = updatedCoordination } }

                        let clubOfEnginePlayer pid =
                            gsReady.Players |> Map.tryFind pid |> Option.bind Player.clubOf

                        let updateScouting (clubId: ClubId) (isHome: bool) (state: GameState) : GameState =
                            let rivalId = if isHome then fixture.AwayClubId else fixture.HomeClubId

                            let rivalSignature =
                                match GameState.getLineup rivalId gsReady with
                                | Some lu ->
                                    (string lu.Formation,
                                     lu.Instructions |> Option.defaultValue TacticalInstructions.defaultInstructions)
                                | None -> "", TacticalInstructions.defaultInstructions

                            match state.Clubs |> Map.tryFind clubId with
                            | None -> state
                            | Some club ->

                                let updatedMemory =
                                    MatchPhase.recordPattern
                                        ctx.Config.Scout
                                        gsReady.CurrentDate
                                        fixture.HomeClubId
                                        fixture.AwayClubId
                                        rivalId
                                        rivalSignature
                                        clubOfEnginePlayer
                                        result.Events
                                        club.ScoutingMemory
                                    |> ScoutingMemory.prune ctx.Config.Scout gsReady.CurrentDate

                                { state with
                                    Clubs =
                                        state.Clubs
                                        |> Map.add
                                            clubId
                                            { club with
                                                ScoutingMemory = updatedMemory } }

                        let withStudy (state: GameState) : GameState =
                            match
                                MatchPhase.userMatchRecord
                                    ctx.Config.Scout
                                    gsReady
                                    fixture
                                    result.HomeScore
                                    result.AwayScore
                                    result.Events
                            with
                            | Some record ->
                                FootballEngine.World.Agents.GamePlanner.recordUserMatch
                                    ctx.Config.RivalManager
                                    record
                                    state
                            | None -> state

                        let committedGs =
                            finalGs
                            |> updateCoord fixture.HomeClubId true
                            |> updateCoord fixture.AwayClubId false
                            |> updateScouting fixture.HomeClubId true
                            |> updateScouting fixture.AwayClubId false
                            |> withStudy
                            // The day's finance postings ran before a paused user match was played, so its gate is credited here.
                            |> Economy.creditMatchday
                                WorldEngineConfig.defaultWorldEngine.Economy
                                gsReady.CurrentDate
                                playedFixture

                        let clock1 =
                            { WorldClockOps.endDay clock with
                                MatchExecutions =
                                    clock.MatchExecutions
                                    |> Map.add fixtureId (MatchInput.snapshot result.Input, result.Commands) }

                        Ok
                            { DayResult =
                                { GameState = committedGs
                                  WorldClock = clock1
                                  PlayedMatches = [ fixtureId, playedFixture ]
                                  Logs =
                                    [ $"{clubName gsReady fixture.HomeClubId} {result.HomeScore}-{result.AwayScore} {clubName gsReady fixture.AwayClubId}" ]
                                  SeasonComplete = isSeasonComplete committedGs }
                              MatchReplay = result.Replay }

    let simulateUserMatchWithBalance
        (balance: FootballEngine.Core.Match.BalanceConfig)
        (clock: WorldClock)
        (gs: GameState)
        : Result<UserMatchResult, string> =
        let matchIdOpt =
            gs.Competitions
            |> Map.toSeq
            |> Seq.collect (fun (_, comp) -> comp.Fixtures |> Map.toSeq)
            |> Seq.tryPick (fun (fixtureId, fixture) ->
                if
                    fixture.ScheduledDate.Date = gs.CurrentDate.Date
                    && MatchFixture.isPending fixture
                    && GameState.isUserFixture gs fixture
                then
                    Some fixtureId
                else
                    None)

        match matchIdOpt with
        | None -> Error "No user match today"
        | Some matchId ->
            match prepareUserMatchJobWithBalance balance clock gs matchId with
            | Error error -> Error error
            | Ok job ->
                match MatchSession.create Scheduler.systems job.Input (MatchRunMode.Archive 20<tickDelta>) with
                | Error error -> Error(sprintf "%A" error)
                | Ok session ->
                    match MatchSession.finish session with
                    | Error error -> Error(sprintf "%A" error)
                    | Ok outcome ->
                        match
                            commitUserMatchJobWithBalance balance clock gs (matchJobResult job session.Commands outcome)
                        with
                        | Error error -> Error error
                        | Ok result -> Ok result

    let simulateUserMatch (clock: WorldClock) (gs: GameState) : Result<UserMatchResult, string> =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave None

        simulateUserMatchWithBalance balance clock gs

    let simulateUserMatchWithSave
        (saveOpt: FootballEngine.Settings.SaveSettings option)
        (clock: WorldClock)
        (gs: GameState)
        : Result<UserMatchResult, string> =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave saveOpt

        simulateUserMatchWithBalance balance clock gs

    let hasUserMatchToday (gs: GameState) : bool =
        gs.Competitions
        |> Map.exists (fun _ comp ->
            comp.Fixtures
            |> Map.exists (fun _ f ->
                f.ScheduledDate.Date = gs.CurrentDate.Date
                && MatchFixture.isPending f
                && GameState.isUserFixture gs f))

    let runAiFixturesWithBalance
        (balance: FootballEngine.Core.Match.BalanceConfig)
        (clock: WorldClock)
        (gs: GameState)
        : DayResult =
        let nextGs =
            match MatchPhase.getAiFixturesToday gs with
            | [] -> gs
            | fixtures -> MatchPhase.runFixturesWithBalance balance fixtures gs

        let todayPlayed =
            nextGs.Competitions
            |> Map.toSeq
            |> Seq.collect (fun (_, comp) ->
                comp.Fixtures
                |> Map.toSeq
                |> Seq.filter (fun (_, f) -> f.Played && f.ScheduledDate.Date = gs.CurrentDate.Date))
            |> List.ofSeq

        { GameState = nextGs
          WorldClock = WorldClockOps.endDay clock
          PlayedMatches = todayPlayed
          Logs = []
          SeasonComplete = isSeasonComplete nextGs }

    let runAiFixtures (clock: WorldClock) (gs: GameState) : DayResult =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave None

        runAiFixturesWithBalance balance clock gs

    let runAiFixturesWithSave
        (saveOpt: FootballEngine.Settings.SaveSettings option)
        (clock: WorldClock)
        (gs: GameState)
        : DayResult =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave saveOpt

        runAiFixturesWithBalance balance clock gs
