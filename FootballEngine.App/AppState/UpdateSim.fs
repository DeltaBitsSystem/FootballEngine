namespace FootballEngine

open System.Threading.Tasks
open Fenix.Elmish
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.Icons
open FootballEngine.Routing
open AppTypes
open AppMsgs
open FootballEngine.World.WorldRunner
open FootballEngine.World.Phases
open FootballEngine.LiveMatch


module UpdateSim =

    let private pushNotification = AppTypes.pushNotification
    let private saveCmd = SimHelpers.saveCmdForState
    let private primaryLeagueId = SimHelpers.primaryLeagueId

    let private userFixture (gs: GameState) : (MatchId * MatchFixture) option =
        gs.Competitions
        |> Map.toSeq
        |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
        |> Seq.tryFind (fun (_, fixture) ->
            fixture.ScheduledDate.Date = gs.CurrentDate.Date
            && MatchFixture.isPending fixture
            && MatchFixture.involves gs.UserClubId fixture)

    /// What the result moved for the user, so a match never ends in silence: what the board, the stands and the
    /// dressing room thought before and after.
    let private consequences (before: GameState) (after: GameState) : string list =
        match before.Clubs |> Map.tryFind before.UserClubId, after.Clubs |> Map.tryFind after.UserClubId with
        | Some was, Some now ->
            [ TranslationKey.ConsequenceBoard, was.BoardConfidence, now.BoardConfidence
              TranslationKey.ConsequenceFans, was.FansMood, now.FansMood
              TranslationKey.ConsequenceMorale, was.Morale, now.Morale ]
            |> List.filter (fun (_, from, until) -> from <> until)
            |> List.map (fun (key, from, until) -> Localization.resolve key [ "from", string from; "to", string until ])
        | _ -> []

    let private userMatchNotif (before: GameState) (gs: GameState) (fixture: MatchFixture) (state: State) =
        match fixture.HomeScore, fixture.AwayScore with
        | Some h, Some a when MatchFixture.involves gs.UserClubId fixture ->
            let isHome = fixture.HomeClubId = gs.UserClubId
            let userScore, oppScore = if isHome then h, a else a, h

            let clubName id =
                gs.Clubs |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue "?"

            let outcome, icon =
                if userScore > oppScore then
                    TranslationKey.ResultWon, NotificationIcons.win
                elif userScore < oppScore then
                    TranslationKey.ResultLost, NotificationIcons.loss
                else
                    TranslationKey.ResultDrawn, NotificationIcons.draw

            let clock = MatchReport.clockOf fixture.Events

            let goals =
                fixture.Events
                |> List.choose (fun ev ->
                    match ev.Data with
                    | EventData.Goal(_, scorer, _, _) ->
                        let minute = MatchReport.minuteLabel clock ev.Tick

                        scorer
                        |> Option.bind (fun sid -> gs.Players |> Map.tryFind (sid))
                        |> Option.map (fun p -> $"{p.Name} {minute}")
                    | _ -> None)

            let title =
                Localization.resolve
                    outcome
                    [ "score", $"{clubName fixture.HomeClubId} {h}-{a} {clubName fixture.AwayClubId}" ]

            state
            |> pushNotification icon title (String.concat " · " (goals @ consequences before gs))
        | _ -> state

    let private applyMatchNotifs
        (before: GameState)
        (gs: GameState)
        (fixtures: (MatchId * MatchFixture) list)
        (state: State)
        =
        fixtures |> List.fold (fun acc (_, f) -> userMatchNotif before gs f acc) state

    let private userFinishingLine (gs: GameState) (leagueId: CompetitionId) (userClubId: ClubId) =
        gs.Competitions
        |> Map.tryFind leagueId
        |> Option.bind (fun comp ->
            let ranked = Competition.rankedStandings comp

            ranked
            |> List.tryFindIndex (fun (id, _) -> id = userClubId)
            |> Option.map (fun index ->
                Localization.resolve
                    TranslationKey.SeasonFinish
                    [ "place", string (index + 1)
                      "clubs", string ranked.Length
                      "league", comp.Name ]))
        |> Option.defaultValue ""

    let private leagueChangeNotif (prevGs: GameState) (newGs: GameState) (userClubId: ClubId) =
        let levelOf (gs: GameState) =
            gs.Competitions
            |> Map.toList
            |> List.tryPick (fun (_, comp) ->
                match comp.Type, comp.Country with
                | NationalLeague(LeagueLevel lvl, _), Some _ when List.contains userClubId comp.ClubIds ->
                    Some(lvl, comp.Name)
                | _ -> None)

        match levelOf prevGs, levelOf newGs with
        | Some(old, _), Some(nw, league) when nw < old ->
            Some(NotificationIcons.promotion, TranslationKey.SeasonPromoted, league)
        | Some(old, _), Some(nw, league) when nw > old ->
            Some(NotificationIcons.relegation, TranslationKey.SeasonRelegated, league)
        | _ -> None

    let private applyDayResult (result: DayResult) (state: State) =
        let before =
            match state.Mode with
            | InGame(gs, _) -> gs
            | _ -> result.GameState

        let nextState =
            { state with
                Mode = InGame(result.GameState, managerEmployment result.GameState)
                IsProcessing = false
                WorldClock = result.WorldClock
                SaveStatus = SaveIdle
                PersistenceRequestId = state.PersistenceRequestId + 1UL }
            |> applyMatchNotifs before result.GameState result.PlayedMatches

        match state.PrevUserClubSkills, state.PrevUserClubStatus with
        | Some prevSkills, Some prevStatus ->
            let userClubPlayers = GameState.getUserSquad result.GameState

            let inboxMsgs =
                InboxMessages.generateWeeklyDevelopmentMessages
                    result.GameState.CurrentDate
                    userClubPlayers
                    prevSkills
                    prevStatus

            let gs = ManagerCommands.deliver inboxMsgs result.GameState

            { nextState with
                Mode = InGame(gs, managerEmployment gs)
                PrevUserClubSkills = None
                PrevUserClubStatus = None }
        | _ -> nextState

    let private applySeasonResult (result: SeasonResult) (state: State) =
        let userLine =
            // The league he played in, not the one the home page happens to be showing.
            let club = result.SeasonFinalGs.UserClubId

            SimHelpers.leagueOf result.SeasonFinalGs club
            |> Option.map (fun league -> userFinishingLine result.SeasonFinalGs league club)
            |> Option.defaultValue ""

        let seasonStartMsg =
            InboxMessages.generateSeasonStartMessage result.NextSeasonGs.CurrentDate result.NextSeasonGs.Season

        let gsAfterSeasonStart =
            ManagerCommands.deliver [ seasonStartMsg ] result.NextSeasonGs

        let stateWithInbox =
            match state.PrevUserClubSkills with
            | Some prevSkills ->
                let userClubPlayers = GameState.getUserSquad result.NextSeasonGs

                let improved =
                    userClubPlayers
                    |> List.choose (fun p ->
                        match prevSkills.TryFind p.Id with
                        | Some prev when p.CurrentSkill > prev -> Some(p.Id, p.CurrentSkill - prev)
                        | _ -> None)

                let seasonSummaryMsg =
                    if not improved.IsEmpty then
                        Some(
                            Inbox.create
                                result.NextSeasonGs.CurrentDate
                                (InboxContent.SeasonDevelopment(result.NextSeasonGs.Season - 1, improved))
                                InboxMessageCategory.Development
                                false
                        )
                    else
                        None

                let gs =
                    match seasonSummaryMsg with
                    | Some msg -> ManagerCommands.deliver [ msg ] gsAfterSeasonStart
                    | None -> gsAfterSeasonStart

                { state with
                    Mode = InGame(gs, managerEmployment gs)
                    PrevUserClubSkills = None
                    PrevUserClubStatus = None }
            | None ->
                { state with
                    Mode = InGame(gsAfterSeasonStart, managerEmployment gsAfterSeasonStart)
                    PrevUserClubSkills = None
                    PrevUserClubStatus = None }

        let prevGs =
            match state.Mode with
            | InGame(gs, _) -> gs
            | _ -> result.NextSeasonGs

        let nextState =
            { stateWithInbox with
                IsProcessing = false
                SelectedLeagueId = primaryLeagueId result.NextSeasonGs
                WorldClock = result.NextSeasonClock }
            |> pushNotification
                NotificationIcons.seasonComplete
                (Localization.resolve
                    TranslationKey.SeasonComplete
                    [ "season", string (result.NextSeasonGs.Season - 1) ])
                userLine

        match leagueChangeNotif prevGs result.NextSeasonGs result.NextSeasonGs.UserClubId with
        | Some(icon, key, league) ->
            nextState
            |> pushNotification icon (Localization.resolve key [ "league", league ]) userLine
        | None -> nextState

    /// The career as it stands, messages included. An advance saves once, where it stops: the days in between can be
    /// played again from the last save with the same result.
    let private saveNow (state: State) : Cmd<Msg> =
        match state.Mode with
        | InGame(gs, _) -> saveCmd state gs state.WorldClock state.SaveSettings
        | _ -> Cmd.none

    let private balanceOf (state: State) =
        CareerBalance.forSave (Some state.SaveSettings)

    /// A market left on screen while a day passes is read again, so prices, moves and reports are today's.
    let private refreshMarket (state: State) : Cmd<Msg> =
        match state.Navigation.Current with
        | Route.Transfers _ -> Cmd.ofMsg (TransferMsg Load)
        | _ -> Cmd.none

    let rec handle (msg: SimMsg) (state: State) : State * Cmd<Msg> =
        let tryGetGs () =
            match state.Mode with
            | InGame(gs, _) -> Some gs
            | _ -> None

        match msg with
        | ContinueCareer ->
            match CareerFlow.continuation state with
            | CareerFlow.PrepareMatch id -> state, Cmd.ofMsg (Navigate(Route.Match(id, Prematch)))
            | CareerFlow.ReturnToMatch(id, phase) -> state, Cmd.ofMsg (Navigate(Route.Match(id, phase)))
            | CareerFlow.AdvanceDay _ -> handle (Advance 1) state
            | CareerFlow.Working
            | CareerFlow.Unavailable -> state, Cmd.none

        | CancelAdvance -> { state with AdvanceTarget = None }, Cmd.none

        | AdvanceFailed error ->
            let failed =
                { state with
                    IsProcessing = false
                    AdvanceTarget = None }
                |> pushNotification
                    NotificationIcons.error
                    (Localization.resolve TranslationKey.JourneyTitle [])
                    (Localization.resolve TranslationKey.AdvanceFailed [ "error", error ])

            failed, saveNow failed

        | AdvanceToNextEvent ->
            match state.Mode, CareerFlow.continuation state with
            | InGame(gs, _), CareerFlow.AdvanceDay _ ->
                // Each one is shown once. Going on from a message without an answer is an answer too: he lets it pass.
                let pending =
                    let calls = Agenda.lastCalls gs

                    match state.Navigation.Current with
                    | Route.Inbox(InboxRoute(Some seen)) when List.contains seen calls ->
                        calls |> List.skipWhile ((<>) seen) |> List.skip 1 |> List.tryHead
                    | _ -> List.tryHead calls

                match pending, GameState.getUserNextFixture gs with
                | Some message, _ ->
                    let next =
                        state
                        |> pushNotification
                            IconName.info
                            (Localization.resolve TranslationKey.JourneyTitle [])
                            (Localization.resolve TranslationKey.AdvanceLastCall [])

                    next, Cmd.ofMsg (InboxMsg(SelectMessage message))
                | None, Some(_, fixture) ->
                    handle
                        (Advance 1)
                        { state with
                            AdvanceTarget = Some fixture.ScheduledDate.Date }
                | None, None -> handle ContinueCareer state
            | _ -> handle ContinueCareer state

        | Advance days ->
            if
                days <= 0
                || state.IsProcessing
                || state.Match.RuntimeId.IsSome
                || state.Match.PendingResult.IsSome
            then
                state, Cmd.none
            else
                match tryGetGs () with
                | None -> state, Cmd.none
                | Some gs when (CareerFlow.todayFixture gs).IsSome ->
                    let matchId, _ = CareerFlow.todayFixture gs |> Option.get
                    { state with AdvanceTarget = None }, Cmd.ofMsg (Navigate(Route.Match(matchId, Prematch)))
                | Some gs ->

                    // A multi-day request must stop before the user's fixture, not simulate it as a background match.
                    let days =
                        GameState.getUserNextFixture gs
                        |> Option.map (fun (_, fixture) ->
                            max 1 (min days (int (fixture.ScheduledDate.Date - gs.CurrentDate.Date).TotalDays)))
                        |> Option.defaultValue days

                    let gs = ExecutionRandomness.beginAttempt gs

                    let prevSkills =
                        GameState.getUserSquad gs
                        |> List.map (fun p -> p.Id, p.CurrentSkill)
                        |> Map.ofList

                    let prevStatus =
                        GameState.getUserSquad gs |> List.map (fun p -> p.Id, p.Status) |> Map.ofList

                    { state with
                        Mode = InGame(gs, managerEmployment gs)
                        IsProcessing = true
                        PrevUserClubSkills = Some prevSkills
                        PrevUserClubStatus = Some prevStatus },
                    Cmd.OfTask.either
                        (fun () ->
                            Task.Run(fun () -> advanceDaysWithBalance (balanceOf state) days state.WorldClock gs))
                        ()
                        (SimMsg << AdvanceDone)
                        (fun ex -> SimMsg(AdvanceFailed ex.Message))

        | AdvanceDone result ->

            let nextState = applyDayResult result state

            let interrupted =
                match state.Mode with
                | InGame(before, _) ->
                    CareerFlow.newAttention before result.GameState
                    || not (Agenda.lastCalls result.GameState).IsEmpty
                | _ -> false

            let nextState =
                if
                    interrupted
                    || result.SeasonComplete
                    || (CareerFlow.todayFixture result.GameState).IsSome
                then
                    { nextState with AdvanceTarget = None }
                else
                    nextState

            let nextState =
                if interrupted && state.AdvanceTarget.IsSome then
                    nextState
                    |> pushNotification
                        IconName.info
                        (Localization.resolve TranslationKey.JourneyTitle [])
                        (Localization.resolve TranslationKey.AdvanceAttention [])
                else
                    nextState

            match userFixture result.GameState with
            | Some(matchId, _) ->
                nextState, Cmd.batch [ Cmd.ofMsg (Navigate(Route.Match(matchId, Prematch))); saveNow nextState ]
            | None ->
                nextState,
                Cmd.ofMsg (
                    SimMsg(
                        if result.SeasonComplete then
                            AdvanceSeason
                        else
                            SimulateAiFixtures
                    )
                )

        | SimulateUserFixture ->
            if state.Match.RuntimeId.IsSome || state.Match.PendingResult.IsSome then
                state, Cmd.none
            else
                state.Match.RuntimeId |> Option.iter MatchRuntime.close

                match tryGetGs () with
                | Some gs ->
                    match userFixture gs with
                    | Some(matchId, _) when
                        match state.Navigation.Current with
                        | Route.Match(requested, _) -> requested = matchId
                        | _ -> false
                        ->
                        let gs = ExecutionRandomness.beginAttempt gs

                        let runtimeId =
                            MatchRuntime.createUserMatch
                                matchId
                                gs
                                state.WorldClock
                                (Some state.SaveSettings)
                                state.Settings.MatchView.HighlightFilter

                        let matchState =
                            { state.Match with
                                RuntimeId = Some runtimeId
                                RequestedMatchId = Some matchId
                                PendingResult = None
                                Error = None
                                Live = None }

                        { state with
                            Mode = InGame(gs, managerEmployment gs)
                            IsProcessing = false
                            Match = matchState },
                        Cmd.ofEffect (fun dispatch -> MatchRuntime.start runtimeId dispatch)
                    | _ ->
                        { state with
                            Match =
                                { state.Match with
                                    Error = Some(Localization.resolve TranslationKey.MatchFixtureNotPendingToday []) } },
                        Cmd.none
                | None -> state, Cmd.none

        | UserMatchDone matchDay ->

            let nextState = applyDayResult matchDay.DayResult state

            let matchId, _, _ =
                match matchDay.DayResult.PlayedMatches with
                | (fixtureId, f) :: _ -> Some fixtureId, Some f.HomeClubId, Some f.AwayClubId
                | [] -> None, None, None

            let withMatch =
                { nextState with
                    Match =
                        { nextState.Match with
                            RuntimeId = None
                            Live = nextState.Match.Live |> Option.map (fun live -> { live with Status = Finished }) } }

            let openMatchCmd =
                match matchId with
                | Some fixtureId -> Cmd.ofMsg (Navigate(Route.Match(fixtureId, Postmatch)))
                | None -> Cmd.none

            // Saved before the rest of the day is played: a result the user lived through is never lost.
            withMatch,
            Cmd.batch
                [ saveNow withMatch
                  openMatchCmd
                  Cmd.ofMsg (
                      SimMsg(
                          if matchDay.DayResult.SeasonComplete then
                              AdvanceSeason
                          else
                              SimulateAiFixtures
                      )
                  ) ]

        | SimulateAiFixtures ->

            match tryGetGs () with
            | None -> state, Cmd.none
            | Some _ when
                state.IsProcessing
                || state.Match.RuntimeId.IsSome
                || state.Match.PendingResult.IsSome
                ->
                state, Cmd.none
            | Some gs ->
                { state with IsProcessing = true },
                Cmd.OfTask.either
                    (fun () -> Task.Run(fun () -> runAiFixturesWithBalance (balanceOf state) state.WorldClock gs))
                    ()
                    (SimMsg << AiMatchesDone)
                    (fun ex -> SimMsg(AdvanceFailed ex.Message))

        | AiMatchesDone result ->
            match state.Mode with
            | InGame(currentGs, employment) ->
                if
                    result.GameState.CurrentDate.Date = currentGs.CurrentDate.Date
                    && result.GameState.ExecutionSeed = currentGs.ExecutionSeed
                    && result.WorldClock.Revision = state.WorldClock.Revision
                then
                    let nextState =
                        { state with
                            Mode = InGame(result.GameState, employment)
                            IsProcessing = false
                            WorldClock = result.WorldClock }
                        |> applyMatchNotifs currentGs result.GameState result.PlayedMatches

                    let isTravelling =
                        nextState.AdvanceTarget
                        |> Option.exists (fun target -> result.GameState.CurrentDate.Date < target)

                    let nextState =
                        match nextState.AdvanceTarget with
                        | Some target when result.GameState.CurrentDate.Date >= target ->
                            { nextState with AdvanceTarget = None }
                        | _ -> nextState

                    nextState,
                    (if isTravelling then
                         Cmd.ofMsg (SimMsg(Advance 1))
                     else
                         Cmd.batch [ saveNow nextState; refreshMarket nextState ])
                else
                    state, Cmd.none
            | _ -> state, Cmd.none

        | SeasonAdvanceDone result ->
            let nextState = applySeasonResult result state
            nextState, saveNow nextState

        | AdvanceSeason ->


            if state.IsProcessing then

                state, Cmd.none
            else
                match tryGetGs () with
                | None -> state, Cmd.none
                | Some gs ->


                    let prevSkills =
                        GameState.getUserSquad gs
                        |> List.map (fun p -> p.Id, p.CurrentSkill)
                        |> Map.ofList

                    let prevStatus =
                        GameState.getUserSquad gs |> List.map (fun p -> p.Id, p.Status) |> Map.ofList

                    { state with
                        IsProcessing = true
                        PrevUserClubSkills = Some prevSkills
                        PrevUserClubStatus = Some prevStatus },
                    Cmd.OfTask.either
                        (fun () ->
                            Task.Run(fun () -> advanceToNextSeasonWithBalance (balanceOf state) state.WorldClock gs))
                        ()
                        (SimMsg << SeasonAdvanceDone)
                        (fun ex -> SimMsg(AdvanceFailed ex.Message))
