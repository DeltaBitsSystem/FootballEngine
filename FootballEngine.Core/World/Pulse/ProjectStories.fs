namespace FootballEngine.World.Pulse

open System
open FootballEngine
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Phases

/// The user's project at his club: what it was the day he arrived, what each season left, the moments, records and
/// legends it makes, and the bigger clubs that come for him when it goes well. Nothing here changes a result, a
/// budget or a chance: the project only remembers and tells.
module ProjectStories =

    let leagueOf (gs: GameState) (clubId: ClubId) : (Competition * int) option =
        gs.Competitions.Values
        |> Seq.tryPick (fun comp ->
            match comp.Type with
            | NationalLeague(LeagueLevel level, _) when comp.Season = gs.Season && List.contains clubId comp.ClubIds ->
                Some(comp, level)
            | _ -> None)

    /// Clubs in the levels above the league of the same country, plus the position in it.
    let private overallRank (gs: GameState) (comp: Competition) (level: int) (position: int) =
        let above =
            gs.Competitions.Values
            |> Seq.sumBy (fun other ->
                match other.Type with
                | NationalLeague(LeagueLevel l, _) when
                    l < level && other.Season = comp.Season && other.Country = comp.Country
                    ->
                    other.ClubIds.Length
                | _ -> 0)

        above + position

    let positionIn (comp: Competition) (clubId: ClubId) =
        Competition.rankedStandings comp
        |> List.tryFindIndex (fun (id, _) -> id = clubId)
        |> Option.map ((+) 1)

    /// The table position, or before a ball is kicked the place the club is expected to finish.
    let private standingIn (gs: GameState) (comp: Competition) (clubId: ClubId) =
        let started =
            comp.Standings
            |> Map.tryFind clubId
            |> Option.exists (fun standing -> standing.Played > 0)

        if started then
            positionIn comp clubId
        else
            Reputation.expectedOrder gs.Clubs comp.ClubIds
            |> List.tryFindIndex ((=) clubId)
            |> Option.map ((+) 1)

    /// The club as it stands in `gs`; `attendance` is the season's average crowd, or the expected one at the origin.
    let snapshot (gs: GameState) (clubId: ClubId) (attendance: int) : ClubSnapshot =
        let club = gs.Clubs[clubId]

        let squad =
            GameState.getSquad clubId gs
            |> List.filter (fun p -> Player.clubOf p = Some clubId)

        let league = leagueOf gs clubId
        let position = league |> Option.bind (fun (comp, _) -> standingIn gs comp clubId)
        let best = squad |> List.sortBy (fun p -> -p.CurrentSkill, p.Id) |> List.tryHead

        { Season = gs.Season
          Level = league |> Option.map snd
          League = league |> Option.map (fun (comp, _) -> comp.Name)
          Position = position
          LeagueSize =
            league
            |> Option.map (fun (comp, _) -> comp.ClubIds.Length)
            |> Option.defaultValue 0
          OverallRank =
            match league, position with
            | Some(comp, level), Some position -> Some(overallRank gs comp level position)
            | _ -> None
          Reputation = club.Reputation
          AverageAttendance = attendance
          SquadValue = squad |> List.sumBy (fun p -> Player.playerValue p.CurrentSkill)
          WageBill =
            squad
            |> List.sumBy (fun p ->
                Player.contractOf p
                |> Option.map (fun c -> Finance.annualWage c.Salary)
                |> Option.defaultValue Money.zero)
          BestPlayer = best |> Option.map _.Name
          BestSkill = best |> Option.map _.CurrentSkill |> Option.defaultValue 0 }

    let private expectedCrowd (economy: EconomyConfig) (rivalry: RivalryConfig) (club: Club) =
        Economy.attendance
            economy
            rivalry
            (Stadium.capacity club.Stadium)
            club.Reputation
            club.Reputation
            club.FansMood
            false
            false

    let moment (gs: GameState) (club: ClubId) (kind: MomentKind) : Moment =
        { Date = gs.CurrentDate
          Season = gs.Season
          Club = club
          Kind = kind }

    let private message (m: Moment) =
        Inbox.create m.Date (InboxContent.ProjectMoment m) InboxMessageCategory.BoardUpdate false

    let withProject (project: ClubProject option) (gs: GameState) =
        { gs with
            Chronicle = { gs.Chronicle with Project = project } }

    /// Opens a project the day the user takes a club and closes it into the legacy the day he leaves.
    let ensureProject (economy: EconomyConfig) (rivalry: RivalryConfig) (gs: GameState) : GameState =
        let managed =
            GameState.managedClub gs
            |> Option.filter (fun id ->
                gs.Clubs
                |> Map.tryFind id
                |> Option.exists (fun club -> club.Kind = ClubKind.Professional))

        let current = gs.Chronicle.Project

        match managed, current with
        | Some id, Some project when project.Club = id -> gs
        | None, None -> gs
        | _ ->
            let past =
                match current with
                | Some project -> Chronicle.summarize gs.Season project :: gs.Chronicle.Past
                | None -> gs.Chronicle.Past

            let opened =
                managed
                |> Option.map (fun id ->
                    let club = gs.Clubs[id]

                    { Club = id
                      ClubName = club.Name
                      Started = gs.CurrentDate
                      Origin = snapshot gs id (expectedCrowd economy rivalry club)
                      Chapters = []
                      Moments = [ moment gs id MomentKind.Arrived ]
                      Records =
                        { ClubRecords.empty with
                            HighestLevel = (leagueOf gs id |> Option.map snd) }
                      Legends = []
                      Baseline =
                        gs.Players.Values
                        |> Seq.choose (fun p ->
                            p.History
                            |> List.tryFind (fun spell -> spell.Club = id && spell.Until.IsNone)
                            |> Option.map (fun spell -> p.Id, (spell.Appearances, spell.Goals)))
                        |> Map.ofSeq
                      SeasonCrowd = 0L
                      SeasonHomeMatches = 0 })

            { gs with
                Chronicle = { Project = opened; Past = past } }

    let private hasMoment (predicate: MomentKind -> bool) (project: ClubProject) =
        project.Moments |> List.exists (fun m -> predicate m.Kind)

    /// The moments, records and crowds of the user's matches played today.
    let private recordMatches
        (engine: WorldEngineConfig)
        (config: WorldPulseConfig)
        (fresh: MatchFacts.PlayedMatch list)
        (gs: GameState)
        (project: ClubProject)
        : ClubProject * Moment list =
        let clubId = project.Club
        let own = gs.Clubs[clubId]
        let giants = lazy (Reputation.topGiants gs)

        fresh
        |> List.filter (fun m -> m.Fixture.HomeClubId = clubId || m.Fixture.AwayClubId = clubId)
        |> List.sortBy (fun m -> m.Fixture.ScheduledDate, m.Id)
        |> List.fold
            (fun (project: ClubProject, moments: Moment list) m ->
                let opponentId =
                    if m.Fixture.HomeClubId = clubId then
                        m.Fixture.AwayClubId
                    else
                        m.Fixture.HomeClubId

                let opponent = gs.Clubs |> Map.tryFind opponentId
                let goalsFor, goalsAgainst = MatchFacts.goalsOf m clubId
                let won = goalsFor > goalsAgainst

                let add kind (project: ClubProject, moments) =
                    let fresh = moment gs clubId kind

                    { project with
                        Moments = fresh :: project.Moments },
                    fresh :: moments

                let state = project, moments

                let state =
                    match m.Competition.Type with
                    | NationalLeague(LeagueLevel 0, _) when
                        project.Origin.Level <> Some 0
                        && not (fst state |> hasMoment ((=) MomentKind.FirstTopFlightMatch))
                        ->
                        add MomentKind.FirstTopFlightMatch state
                    | InternationalCup _ when
                        not (
                            fst state
                            |> hasMoment (function
                                | MomentKind.ContinentalDebut name -> name = m.Competition.Name
                                | _ -> false)
                        )
                        ->
                        add (MomentKind.ContinentalDebut m.Competition.Name) state
                    | _ -> state

                let state =
                    match opponent with
                    | Some rival when
                        won
                        && giants.Value.Contains rival.Id
                        && rival.Reputation - own.Reputation >= config.GiantReputationGap
                        && not (
                            fst state
                            |> hasMoment (function
                                | MomentKind.GiantSlain id -> id = rival.Id
                                | _ -> false)
                        )
                        ->
                        add (MomentKind.GiantSlain rival.Id) state
                    | _ -> state

                let project, moments = state
                let records = project.Records
                let unbeaten = if goalsFor < goalsAgainst then 0 else records.Unbeaten + 1

                let biggest =
                    match records.BiggestWin with
                    | Some(_, f, a, _) when f - a >= goalsFor - goalsAgainst -> records.BiggestWin
                    | _ when won -> Some(opponentId, goalsFor, goalsAgainst, m.Fixture.ScheduledDate)
                    | _ -> records.BiggestWin

                let records =
                    { records with
                        Unbeaten = unbeaten
                        LongestUnbeaten = max records.LongestUnbeaten unbeaten
                        BiggestWin = biggest }

                if m.Fixture.HomeClubId <> clubId then
                    { project with Records = records }, moments
                else
                    let crowd =
                        match opponent with
                        | Some away ->
                            Economy.attendance
                                engine.Economy
                                engine.Rivalry
                                (Stadium.capacity own.Stadium)
                                own.Reputation
                                away.Reputation
                                own.FansMood
                                (MatchFixture.isKnockout m.Fixture)
                                (GameState.isRivalry engine.Rivalry clubId away.Id gs)
                        | None -> 0

                    let project =
                        { project with
                            SeasonCrowd = project.SeasonCrowd + int64 crowd
                            SeasonHomeMatches = project.SeasonHomeMatches + 1 }

                    if crowd <= records.BestAttendance then
                        { project with Records = records }, moments
                    else
                        let records =
                            { records with
                                BestAttendance = crowd
                                BestAttendanceDate = Some m.Fixture.ScheduledDate }

                        // The first season sets every record by playing, so a record is a moment only from the second,
                        // and once a season: a later record that season replaces the earlier moment.
                        if project.Chapters.IsEmpty then
                            { project with Records = records }, moments
                        else
                            let record = moment gs clubId (MomentKind.AttendanceRecord crowd)

                            let isThisSeasons (x: Moment) =
                                x.Season = gs.Season
                                && match x.Kind with
                                   | MomentKind.AttendanceRecord _ -> true
                                   | _ -> false

                            { project with
                                Records = records
                                Moments = record :: (project.Moments |> List.filter (isThisSeasons >> not)) },
                            record :: (moments |> List.filter (isThisSeasons >> not)))
            (project, [])

    /// Daily: opens or closes the project with the user's job, then records the day's matches of his club.
    let daily
        (engine: WorldEngineConfig)
        (config: WorldPulseConfig)
        (fresh: MatchFacts.PlayedMatch list)
        (gs: GameState)
        : GameState =
        let gs = ensureProject engine.Economy engine.Rivalry gs

        match gs.Chronicle.Project with
        | None -> gs
        | Some project ->
            let project, moments = recordMatches engine config fresh gs project

            moments
            |> List.rev
            |> List.fold (fun state m -> GameState.addInboxMessage (message m) state) (withProject (Some project) gs)

    let private legendOf (project: ClubProject) (seasonsInSpell: int -> bool) (p: Player) (spell: PlayerSpell) =
        let inSpell (m: Moment) = seasonsInSpell m.Season

        let count predicate =
            project.Moments
            |> List.filter (fun m -> inSpell m && predicate m.Kind)
            |> List.length

        { Player = p.Id
          Name = p.Name
          Joined = (max spell.From project.Started).Year
          Seasons =
            project.Chapters
            |> List.filter (fun c -> seasonsInSpell c.Season)
            |> List.length
          Appearances =
            spell.Appearances
            - (project.Baseline |> Map.tryFind p.Id |> Option.map fst |> Option.defaultValue 0)
          Goals =
            spell.Goals
            - (project.Baseline |> Map.tryFind p.Id |> Option.map snd |> Option.defaultValue 0)
          Promotions =
            count (function
                | MomentKind.Promoted _ -> true
                | _ -> false)
          Trophies =
            count (function
                | MomentKind.Trophy _ -> true
                | _ -> false)
          Academy = spell.Youth }

    /// Players of the club whose spell spans the user's time: a legend once he crosses a threshold, and his numbers kept
    /// up to date while he is still there. A legend who has left keeps the numbers he left with.
    let private updateLegends (config: WorldPulseConfig) (gs: GameState) (project: ClubProject) =
        let candidates =
            gs.Players.Values
            |> Seq.choose (fun p ->
                p.History
                |> List.tryFind (fun spell -> spell.Club = project.Club && spell.Until.IsNone)
                |> Option.map (fun spell -> p, spell))
            |> List.ofSeq

        let legendFor (p: Player, spell: PlayerSpell) =
            let joinedSeason =
                if spell.From.Month >= 7 then
                    spell.From.Year
                else
                    spell.From.Year - 1

            legendOf project (fun season -> season >= joinedSeason) p spell

        let known = project.Legends |> List.map (fun l -> l.Player) |> Set.ofList

        let refreshed =
            candidates
            |> List.filter (fun (p, _) -> known.Contains p.Id)
            |> List.map legendFor
            |> List.map (fun l -> l.Player, l)
            |> Map.ofList

        // Years of service carry it, or promotions won together; trophies alone do not, or a giant's whole squad would
        // be named after one good season. One a season at most, the one who gave the most, so a long career names a
        // handful per club rather than a roll call.
        let newest =
            candidates
            |> List.filter (fun (p, _) -> not (known.Contains p.Id))
            |> List.map legendFor
            |> List.filter (fun l ->
                l.Seasons >= config.LegendSeasons
                && (l.Appearances >= config.LegendAppearances
                    || l.Promotions >= config.LegendPromotions))
            |> List.sortBy (fun l -> -l.Promotions, -l.Appearances, l.Player)
            |> List.tryHead

        let legends =
            project.Legends
            |> List.map (fun l -> refreshed |> Map.tryFind l.Player |> Option.defaultValue l)

        match newest with
        | Some legend ->
            let m = moment gs project.Club (MomentKind.LegendNamed(legend.Player, legend.Name))

            { project with
                Legends = legends @ [ legend ]
                Moments = m :: project.Moments },
            [ m ]
        | None -> { project with Legends = legends }, []

    /// The bigger club that sounds the user out after a season that beat what his club was expected to do, if any.
    let private suitorFor
        (character: ManagerCharacterConfig)
        (config: WorldPulseConfig)
        (finished: GameState)
        (rolled: GameState)
        (project: ClubProject)
        : (Club * ManagerTrait option) option =
        let club = finished.Clubs[project.Club]

        let promotedOrWon =
            project.Moments
            |> List.exists (fun m ->
                m.Season = finished.Season
                && match m.Kind with
                   | MomentKind.Promoted _
                   | MomentKind.Trophy _ -> true
                   | _ -> false)

        let beatExpectation =
            match leagueOf finished project.Club with
            | Some(comp, _) ->
                match positionIn comp project.Club with
                | Some position -> club.ObjectiveExpectedRank - position >= config.ApproachRankBeat
                | None -> false
            | None -> false

        // At home a season that beat the board's hopes speaks for the club too; abroad only his name travels.
        let standing (other: Club) =
            let his = ManagerStanding.at character rolled other

            if other.Nationality = club.Nationality then
                max his club.Reputation
            else
                his

        let wanted =
            (promotedOrWon || beatExpectation)
            && rolled.JobOffers |> List.forall (fun offer -> not offer.Approach)

        if not wanted then
            None
        else
            rolled.Clubs.Values
            |> Seq.filter (fun other ->
                other.Id <> project.Club
                && (other.Kind = ClubKind.Professional || NationalSquad.plays rolled other)
                // His own country is a step up from any club; another one, like a club, only when it is bigger.
                && (other.Reputation >= club.Reputation + config.ApproachReputationGap
                    || (Club.isNationalTeam other && other.Nationality = club.Nationality))
                && other.Reputation <= standing other + config.JobReputationReach
                && (GameState.headCoach other.Id rolled).IsSome)
            |> Seq.map (fun other -> other, JobMarket.draw character config rolled other)
            |> Seq.sortBy (fun (other, draw) -> -draw.Weight, other.BoardConfidence, -other.Reputation, other.Id)
            |> Seq.tryHead
            // A name that puts clubs off makes the call come less often, not from a worse club.
            |> Option.filter (fun (_, draw) ->
                PulseRandom.roll (PulseRandom.seedFor rolled.ExecutionSeed rolled.CurrentDate "approach" 0) < draw.Fame)
            |> Option.map (fun (other, draw) -> other, draw.Because)

    /// The season's close for the user's project: its chapter, its promotion, relegation and trophies, its legends, a
    /// message comparing it with the day he arrived, and the approach of a bigger club when it went well. `finished` is
    /// the state as the season ended, `rolled` the state after the roll that this publishes onto.
    let closeSeason
        (character: ManagerCharacterConfig)
        (config: WorldPulseConfig)
        (finished: GameState)
        (rolled: GameState)
        : GameState =
        match rolled.Chronicle.Project with
        | Some project when finished.Clubs.ContainsKey project.Club && rolled.Clubs.ContainsKey project.Club ->
            let crowd =
                if project.SeasonHomeMatches = 0 then
                    (Chronicle.latest project).AverageAttendance
                else
                    int (project.SeasonCrowd / int64 project.SeasonHomeMatches)

            let chapter = snapshot finished project.Club crowd

            let record =
                rolled.SeasonHistory
                |> List.tryHead
                |> Option.filter (fun r -> r.Season = finished.Season)

            let seasonMoment kind =
                { Date = finished.CurrentDate
                  Season = finished.Season
                  Club = project.Club
                  Kind = kind }

            let movement =
                match record with
                | Some r when List.contains project.Club r.Promoted ->
                    let level =
                        (leagueOf rolled project.Club |> Option.map snd |> Option.defaultValue 0)

                    [ seasonMoment (MomentKind.Promoted level) ]
                | Some r when List.contains project.Club r.Relegated ->
                    let level =
                        (leagueOf rolled project.Club |> Option.map snd |> Option.defaultValue 0)

                    [ seasonMoment (MomentKind.Relegated level) ]
                | _ -> []

            let trophies =
                record
                |> Option.map (fun r ->
                    r.Winners
                    |> List.filter (fun (_, winner) -> winner = project.Club)
                    |> List.choose (fun (cid, _) -> finished.Competitions |> Map.tryFind cid)
                    |> List.map (fun comp -> seasonMoment (MomentKind.Trophy comp.Name)))
                |> Option.defaultValue []

            let records =
                let r = project.Records

                { r with
                    HighestLevel =
                        match r.HighestLevel, chapter.Level with
                        | Some best, Some level -> Some(min best level)
                        | None, level -> level
                        | best, None -> best
                    BestFinish =
                        match r.BestFinish, chapter.OverallRank, chapter.Level, chapter.Position with
                        | Some(best, _, _, _), Some rank, Some level, Some position when rank < best ->
                            Some(rank, level, position, chapter.Season)
                        | None, Some rank, Some level, Some position -> Some(rank, level, position, chapter.Season)
                        | best, _, _, _ -> best }

            let project =
                { project with
                    Chapters = chapter :: project.Chapters
                    Moments = (List.rev (movement @ trophies)) @ project.Moments
                    Records = records
                    SeasonCrowd = 0L
                    SeasonHomeMatches = 0 }

            let project, legends = updateLegends config finished project

            let state =
                withProject (Some project) rolled
                |> GameState.addInboxMessage (
                    Inbox.create
                        rolled.CurrentDate
                        (InboxContent.SeasonChapter(project.Club, finished.Season))
                        InboxMessageCategory.BoardUpdate
                        false
                )

            let state =
                legends
                |> List.rev
                |> List.fold
                    (fun s m -> GameState.addInboxMessage (message { m with Date = rolled.CurrentDate }) s)
                    state

            match
                GameState.managedClub state
                |> Option.filter ((=) project.Club)
                |> Option.bind (fun _ -> suitorFor character config finished state project)
            with
            | Some(suitor, because) ->
                let offerId, state = GameState.nextJobOfferId state

                let salary =
                    GameState.headCoach suitor.Id state
                    |> Option.bind _.Contract
                    |> Option.map _.Salary
                    |> Option.defaultValue 50_000m<eur>

                let offer =
                    { Id = offerId
                      ClubId = suitor.Id
                      Offered = state.CurrentDate
                      Expires = state.CurrentDate.AddDays(float config.ApproachDays)
                      Salary = salary
                      ContractYears = config.JobContractYears
                      Approach = true
                      Because = because }

                { state with
                    JobOffers = state.JobOffers @ [ offer ] }
                |> GameState.addInboxMessage (
                    Inbox.create
                        state.CurrentDate
                        (InboxContent.JobOffer suitor.Id)
                        InboxMessageCategory.BoardUpdate
                        false
                )
            | None -> state
        | _ -> rolled
