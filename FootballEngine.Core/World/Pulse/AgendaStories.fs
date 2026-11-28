namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World

/// The stories the calendar announces on its dates: a window opening, a window's summary once it has shut, a league's
/// preview on its first round and the state of its title before the last round. Every one follows the user's league,
/// or the top flight when the user runs no club.
module AgendaStories =

    let private leagues (gs: GameState) : (CompetitionId * LeagueLevel * Competition) list =
        gs.Competitions
        |> Map.toList
        |> List.choose (fun (id, comp) ->
            match comp.Type with
            | NationalLeague(level, _) when comp.Season = gs.Season -> Some(id, level, comp)
            | _ -> None)

    /// The league the user follows: the one holding the user's club, else the top flight.
    let followedLeague (gs: GameState) : CompetitionId option =
        let all = leagues gs

        all
        |> List.tryFind (fun (_, _, comp) -> List.contains gs.UserClubId comp.ClubIds)
        |> Option.orElse (all |> List.tryFind (fun (_, level, _) -> level = LeagueLevel 0))
        |> Option.map (fun (id, _, _) -> id)

    let private windowOpened (kind: WindowKind) : NewsCandidate =
        NewsKind.WindowOpened kind, NewsImportance.Notable, NewsScope.UserLeague, [], []

    /// The window's deals are the completed operations dated inside it, read from the market's own records because the
    /// pulse queues are drained the day they are reported.
    let private windowSummary
        (market: MarketConfig)
        (kind: WindowKind)
        (date: DateTime)
        (gs: GameState)
        : NewsCandidate list =
        // The day before the summary falls inside the window that has just shut, whichever year it is in.
        let opens, closes = MarketConfig.windowAround market (date.AddDays -1.0)

        let deals =
            gs.Market.Operations
            |> Map.values
            |> Seq.filter (fun op ->
                op.Status = TransferOperationStatus.Completed
                && op.Updated.Date >= opens.Date
                && op.Updated.Date <= closes.Date)
            |> List.ofSeq

        match deals |> List.sortBy (fun op -> -op.Fee, op.Buyer) with
        | [] -> []
        | biggest :: _ ->
            [ NewsKind.DeadlineSummary(kind, deals.Length, biggest.Fee, biggest.Buyer),
              NewsImportance.Notable,
              NewsScope.UserLeague,
              [ biggest.Buyer ],
              [ biggest.Player ] ]

    /// Mean skill of a club's best regulars: the strength a preview ranks clubs by, so squad depth does not count.
    let private strength (config: AgendaConfig) (clubId: ClubId) (gs: GameState) : float =
        let best =
            GameState.getSquad clubId gs
            |> List.filter (fun p -> (Player.contractOf p).IsSome)
            |> List.sortBy (fun p -> -p.CurrentSkill, p.Id)
            |> List.truncate config.StrengthSquadSize

        if best.IsEmpty then
            0.0
        else
            best |> List.averageBy (fun p -> float p.CurrentSkill)

    let private preview (engine: WorldEngineConfig) (competition: CompetitionId) (gs: GameState) : NewsCandidate list =
        match gs.Competitions |> Map.tryFind competition with
        | None -> []
        | Some comp ->
            let ranked =
                comp.ClubIds
                |> List.map (fun clubId -> clubId, strength engine.Agenda clubId gs)
                |> List.sortBy (fun (clubId, s) -> -s, clubId)
                |> List.map fst

            let favourites = ranked |> List.truncate engine.Agenda.PreviewFavourites

            let userRank =
                ranked
                |> List.tryFindIndex (fun clubId -> clubId = gs.UserClubId)
                |> Option.map (fun index -> index + 1)

            [ NewsKind.SeasonPreview(competition, favourites, userRank),
              NewsImportance.Major,
              NewsScope.UserLeague,
              favourites,
              [] ]

    /// The table as it stood before `date`: only results on earlier days count, so the last round is read as the race it was.
    let private tableBefore (rules: LeagueRules) (date: DateTime) (comp: Competition) : (ClubId * int) list =
        let award (table: Map<ClubId, int>) (clubId: ClubId) (points: int) =
            table |> Map.add clubId (defaultArg (Map.tryFind clubId table) 0 + points)

        let start = comp.ClubIds |> List.map (fun clubId -> clubId, 0) |> Map.ofList

        comp.Fixtures.Values
        |> Seq.filter (fun f -> f.Played && f.ScheduledDate.Date < date.Date)
        |> Seq.sortBy _.Id
        |> Seq.fold
            (fun table fixture ->
                match fixture.HomeScore, fixture.AwayScore with
                | Some home, Some away when home > away -> award table fixture.HomeClubId rules.PointsForWin
                | Some home, Some away when away > home -> award table fixture.AwayClubId rules.PointsForWin
                | Some _, Some _ ->
                    award (award table fixture.HomeClubId rules.PointsForDraw) fixture.AwayClubId rules.PointsForDraw
                | _ -> table)
            start
        |> Map.toList
        |> List.sortBy (fun (clubId, points) -> -points, clubId)

    let private finale
        (engine: WorldEngineConfig)
        (competition: CompetitionId)
        (date: DateTime)
        (gs: GameState)
        : NewsCandidate list =
        match gs.Competitions |> Map.tryFind competition with
        | Some({ Type = NationalLeague(_, rules) } as comp) ->
            match tableBefore rules date comp with
            | (leader, top) :: (runnerUp, second) :: _ ->
                let titleRace = top - second <= engine.Agenda.TitleRaceGapPoints

                [ NewsKind.LeagueFinale(competition, leader, runnerUp, titleRace),
                  NewsImportance.Headline,
                  NewsScope.UserLeague,
                  [ leader; runnerUp ],
                  [] ]
            | _ -> []
        | _ -> []

    let private reputation (gs: GameState) (clubId: ClubId) : int =
        gs.Clubs
        |> Map.tryFind clubId
        |> Option.map _.Reputation
        |> Option.defaultValue 0

    let private positionsOf (table: (ClubId * int) list) : Map<ClubId, int> =
        table |> List.mapi (fun index (clubId, _) -> clubId, index + 1) |> Map.ofList

    /// The round's headline is the fixture of the highest combined reputation; the earlier fixture id breaks ties.
    let private matchdayPreview
        (engine: WorldEngineConfig)
        (competition: CompetitionId)
        (round: DateTime)
        (gs: GameState)
        : NewsCandidate list =
        match gs.Competitions |> Map.tryFind competition with
        | Some({ Type = NationalLeague(_, rules) } as comp) ->
            let headline =
                comp.Fixtures.Values
                |> Seq.filter (fun f -> not f.Played && f.ScheduledDate.Date = round.Date)
                |> List.ofSeq
                |> List.sortBy (fun f -> -(reputation gs f.HomeClubId + reputation gs f.AwayClubId), f.Id)
                |> List.tryHead

            match headline with
            | None -> []
            | Some fixture ->
                let positions = tableBefore rules round comp |> positionsOf

                [ NewsKind.MatchdayPreview(
                      competition,
                      fixture.HomeClubId,
                      fixture.AwayClubId,
                      positions[fixture.HomeClubId],
                      positions[fixture.AwayClubId]
                  ),
                  NewsImportance.Notable,
                  NewsScope.UserLeague,
                  [ fixture.HomeClubId; fixture.AwayClubId ],
                  [] ]
        | _ -> []

    /// The club that moved furthest in the table on the round just played (ties to the lower club id), with the leader's lead.
    let private roundReview
        (engine: WorldEngineConfig)
        (competition: CompetitionId)
        (day: DateTime)
        (gs: GameState)
        : NewsCandidate list =
        match gs.Competitions |> Map.tryFind competition with
        | Some({ Type = NationalLeague(_, rules) } as comp) ->
            let round = day.AddDays -1.0
            let before = tableBefore rules round comp
            let after = tableBefore rules day comp
            let positionsBefore = positionsOf before
            let positionsAfter = positionsOf after

            let moves =
                comp.ClubIds
                |> List.map (fun clubId -> clubId, positionsBefore[clubId] - positionsAfter[clubId])

            match moves |> List.filter (fun (_, places) -> places <> 0) with
            | [] -> []
            | moved ->
                let mover, places =
                    moved
                    |> List.sortBy (fun (clubId, places) -> -(abs places), clubId)
                    |> List.head

                match after with
                | (leader, top) :: (_, second) :: _ ->
                    [ NewsKind.RoundReview(competition, mover, places, leader, top - second),
                      NewsImportance.Notable,
                      NewsScope.UserLeague,
                      [ mover; leader ],
                      [] ]
                | _ -> []
        | _ -> []

    /// The user's place on the midweek table, with the rival it is chasing: the club directly above it, or the club below
    /// when it leads. The gap is the rival's points minus its own, from results played before `date`, so the story reads
    /// the race the next round can still change rather than the whole table.
    let private tableWatch (competition: CompetitionId) (date: DateTime) (gs: GameState) : NewsCandidate list =
        match gs.Competitions |> Map.tryFind competition with
        | Some({ Type = NationalLeague(_, rules) } as comp) when List.contains gs.UserClubId comp.ClubIds ->
            let table = tableBefore rules date comp

            match table |> List.tryFindIndex (fun (clubId, _) -> clubId = gs.UserClubId) with
            | None -> []
            | Some index ->
                let userPoints = snd table[index]
                let rivalIndex = if index = 0 then 1 else index - 1

                match List.tryItem rivalIndex table with
                | None -> []
                | Some(rival, rivalPoints) ->
                    [ NewsKind.TableWatch(competition, gs.UserClubId, rival, index + 1, rivalPoints - userPoints),
                      NewsImportance.Notable,
                      NewsScope.UserLeague,
                      [ gs.UserClubId; rival ],
                      [] ]
        | _ -> []

    let private pointsIn (rules: LeagueRules) (clubId: ClubId) (fixture: MatchFixture) : int =
        match fixture.HomeScore, fixture.AwayScore with
        | Some home, Some away when home = away -> rules.PointsForDraw
        | Some home, Some away ->
            let winner =
                if home > away then
                    fixture.HomeClubId
                else
                    fixture.AwayClubId

            if winner = clubId then rules.PointsForWin else 0
        | _ -> 0

    /// The user's next opponent in the league round two days out (the round's fixture for the user's club), with its
    /// place before that round and its points over its last matches, the window set by OpponentFormMatches. The
    /// window is the last matches rather than the season so a preview reads the opponent's current form.
    let private opponentFocus
        (engine: WorldEngineConfig)
        (competition: CompetitionId)
        (date: DateTime)
        (gs: GameState)
        : NewsCandidate list =
        match gs.Competitions |> Map.tryFind competition with
        | Some({ Type = NationalLeague(_, rules) } as comp) when List.contains gs.UserClubId comp.ClubIds ->
            let round = date.AddDays(float engine.Agenda.OpponentFocusDaysBefore)

            let next =
                comp.Fixtures.Values
                |> Seq.filter (fun f ->
                    not f.Played
                    && f.ScheduledDate.Date = round.Date
                    && (f.HomeClubId = gs.UserClubId || f.AwayClubId = gs.UserClubId))
                |> List.ofSeq
                |> List.sortBy _.Id
                |> List.tryHead

            match next with
            | None -> []
            | Some fixture ->
                let opponent =
                    if fixture.HomeClubId = gs.UserClubId then
                        fixture.AwayClubId
                    else
                        fixture.HomeClubId

                let positions = tableBefore rules round comp |> positionsOf

                let form =
                    comp.Fixtures.Values
                    |> Seq.filter (fun f ->
                        f.Played
                        && f.ScheduledDate.Date < round.Date
                        && (f.HomeClubId = opponent || f.AwayClubId = opponent))
                    |> Seq.sortBy (fun f -> f.ScheduledDate, f.Id)
                    |> Seq.toList
                    |> List.rev
                    |> List.truncate engine.Agenda.OpponentFormMatches

                let formPoints = form |> List.sumBy (pointsIn rules opponent)

                [ NewsKind.OpponentFocus(gs.UserClubId, opponent, positions[opponent], formPoints, form.Length),
                  NewsImportance.Notable,
                  NewsScope.UserClub,
                  [ gs.UserClubId; opponent ],
                  [] ]
        | _ -> []

    /// The month that ended the day before `date` (`date` is its first day): the user's league's awards for it. The
    /// player with most goals plus assists is named, skill breaking ties; the club with most points is named with its
    /// head coach. A month with fewer rounds than MonthAwardsMinRounds is too short to judge, so it gets no awards.
    let private monthAwards
        (engine: WorldEngineConfig)
        (competition: CompetitionId)
        (date: DateTime)
        (gs: GameState)
        : NewsCandidate list =
        match gs.Competitions |> Map.tryFind competition with
        | Some({ Type = NationalLeague(_, rules) } as comp) ->
            let start = date.Date.AddMonths -1

            let fixtures =
                comp.Fixtures.Values
                |> Seq.filter (fun f -> f.Played && f.ScheduledDate.Date >= start && f.ScheduledDate.Date < date.Date)
                |> List.ofSeq

            let rounds =
                fixtures
                |> List.map (fun f -> f.ScheduledDate.Date)
                |> List.distinct
                |> List.length

            if rounds < engine.Agenda.MonthAwardsMinRounds then
                []
            else
                let contributions = fixtures |> List.collect MatchFacts.goalContributions

                let goalsOf =
                    contributions
                    |> List.countBy (fun (pid, club, _) -> pid, club)
                    |> List.map (fun ((pid, club), goals) -> pid, club, goals)

                let assistsOf =
                    contributions
                    |> List.choose (fun (_, _, assister) -> assister)
                    |> List.countBy id
                    |> Map.ofList

                let playerCandidates =
                    goalsOf
                    |> List.groupBy (fun (pid, _, _) -> pid)
                    |> List.choose (fun (pid, entries) ->
                        match gs.Players |> Map.tryFind pid, entries with
                        | Some p, (_, club, _) :: _ ->
                            let goals = entries |> List.sumBy (fun (_, _, g) -> g)
                            let assists = assistsOf |> Map.tryFind pid |> Option.defaultValue 0
                            Some(p, club, goals, assists)
                        | _ -> None)
                    |> List.sortBy (fun (p, _, goals, assists) -> -(goals + assists), -p.CurrentSkill, p.Id)

                let playerNews =
                    match playerCandidates with
                    | (p, club, goals, assists) :: _ ->
                        [ NewsKind.PlayerOfMonth(p.Id, club, goals, assists),
                          NewsImportance.Notable,
                          NewsDesk.classifyScope gs [ club ],
                          [ club ],
                          [ p.Id ] ]
                    | [] -> []

                let points =
                    fixtures
                    |> List.fold
                        (fun (table: Map<ClubId, int>) f ->
                            match f.HomeScore, f.AwayScore with
                            | Some home, Some away when home > away ->
                                table
                                |> Map.add
                                    f.HomeClubId
                                    (defaultArg (Map.tryFind f.HomeClubId table) 0 + rules.PointsForWin)
                            | Some home, Some away when away > home ->
                                table
                                |> Map.add
                                    f.AwayClubId
                                    (defaultArg (Map.tryFind f.AwayClubId table) 0 + rules.PointsForWin)
                            | Some _, Some _ ->
                                table
                                |> Map.add
                                    f.HomeClubId
                                    (defaultArg (Map.tryFind f.HomeClubId table) 0 + rules.PointsForDraw)
                                |> Map.add
                                    f.AwayClubId
                                    (defaultArg (Map.tryFind f.AwayClubId table) 0 + rules.PointsForDraw)
                            | _ -> table)
                        Map.empty

                let managerNews =
                    comp.ClubIds
                    |> List.choose (fun clubId ->
                        match Map.tryFind clubId points, GameState.headCoach clubId gs with
                        | Some pts, Some coach -> Some(clubId, coach.Id, pts)
                        | _ -> None)
                    |> List.sortBy (fun (clubId, _, pts) -> -pts, clubId)
                    |> List.tryHead
                    |> Option.map (fun (clubId, coachId, pts) ->
                        NewsKind.ManagerOfMonth(clubId, coachId, pts),
                        NewsImportance.Notable,
                        NewsDesk.classifyScope gs [ clubId ],
                        [ clubId ],
                        [])
                    |> Option.toList

                playerNews @ managerNews
        | _ -> []

    /// The calendar's stories for `date`, from that day's agenda. The league stories follow the user's league only.
    let detect
        (engine: WorldEngineConfig)
        (today: AgendaEvent list)
        (date: DateTime)
        (gs: GameState)
        : NewsCandidate list =
        let followed = followedLeague gs

        let fromAgenda (event: AgendaEvent) : NewsCandidate list =
            match event with
            | WindowOpens kind -> [ windowOpened kind ]
            | WindowCloses kind -> windowSummary engine.Market kind date gs
            | MonthStarts when followed.IsSome -> monthAwards engine followed.Value date gs
            | LeagueKickoff competition when Some competition = followed -> preview engine competition gs
            | LeagueFinale competition when Some competition = followed -> finale engine competition date gs
            | RoundEve competition when Some competition = followed ->
                matchdayPreview engine competition (date.AddDays 1.0) gs
            | RoundAfter competition when Some competition = followed -> roundReview engine competition date gs
            | TableWatchDay competition when Some competition = followed -> tableWatch competition date gs
            | OpponentFocusDay competition when Some competition = followed -> opponentFocus engine competition date gs
            | _ -> []

        today |> List.collect fromAgenda
