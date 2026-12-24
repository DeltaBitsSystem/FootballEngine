namespace FootballEngine.World.Phases

open FootballEngine

open System
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.Domain.LineupOps
open FootballEngine.Generation
open FootballEngine.World
open FootballEngine.World.Pulse

/// The international windows of the calendar. On a window's first day each national squad is called up, its series
/// matches are played by the ordinary match phase, and the day after the window the squad is released and its caps are
/// counted. The tournament's caps are counted when the season rolls, once its last match is played.
module NationalTeams =

    let private nationalTeams (gs: GameState) : Club list =
        gs.Clubs.Values
        |> Seq.filter (fun club ->
            match club.Kind with
            | ClubKind.NationalTeam _ -> true
            | ClubKind.Professional -> false)
        |> Seq.sortBy _.Id
        |> List.ofSeq

    let private nationOf (club: Club) : CountryCode option =
        match club.Kind with
        | ClubKind.NationalTeam code -> Some code
        | ClubKind.Professional -> None

    let private publish
        (world: WorldConfig)
        (date: DateTime)
        (candidates: NewsCandidate list)
        (gs: GameState)
        : GameState =
        match candidates with
        | [] -> gs
        | _ -> NewsDesk.publish world.Pulse date candidates gs

    let private dissolveCallUps (gs: GameState) : GameState =
        gs.Clubs
        |> Map.filter (fun _ club -> Club.isNationalTeam club)
        |> Map.keys
        |> List.ofSeq
        |> List.fold (fun state clubId -> Roster.dissolveCallUp clubId state) gs

    [<RequireQualifiedAccess>]
    type private Occasion =
        | Window
        | Tournament

    /// What a list of the user's leaves in the players: the first call of a career, and the tournament watched from home
    /// by somebody who had played his way to it.
    let private remembered
        (engine: WorldEngineConfig)
        (date: DateTime)
        (occasion: Occasion)
        (team: ClubId)
        (code: CountryCode)
        (squad: PlayerId list)
        (gs: GameState)
        : GameState =
        if GameState.managedClub gs <> Some team then
            gs
        else
            let caps pid =
                gs.InternationalRecords
                |> Map.tryFind pid
                |> Option.map _.InternationalCaps
                |> Option.defaultValue 0

            let toldBefore pid =
                ManagerTrust.memoriesOf gs pid
                |> List.exists (fun m -> m.Kind = ManagerMemoryKind.FirstCallUp)

            let first = squad |> List.filter (fun pid -> caps pid = 0 && not (toldBefore pid))

            let missed =
                match occasion with
                | Occasion.Window -> []
                | Occasion.Tournament ->
                    let named = Set.ofList squad

                    NationalSquad.candidates code gs
                    |> List.map _.Id
                    |> List.filter (fun pid ->
                        not (named.Contains pid) && caps pid >= engine.Memory.TogetherAppearances)

            // The list is closed: a notice nobody opened must not keep asking for it.
            let settled =
                { gs with
                    Inbox =
                        gs.Inbox
                        |> List.map (fun message ->
                            match message.Content with
                            | InboxContent.CallUpListCloses _ -> { message with ActionTaken = Some true }
                            | _ -> message) }

            settled
            |> ManagerTrust.rememberAll engine.Memory date ManagerMemoryKind.FirstCallUp first
            |> ManagerTrust.rememberAll engine.Memory date ManagerMemoryKind.MissedTournament missed

    /// One squad's call-up list. Players of the user's club are news; the squad's lineup is rebuilt for them.
    let private callUpClub
        (world: WorldConfig)
        (occasion: Occasion)
        (date: DateTime)
        (club: Club)
        (state: GameState)
        : GameState =
        match nationOf club with
        | None -> state
        | Some code ->
            let squad =
                NationalSquad.select world.Engine.NationalTeams (NationalSquad.wordFor club.Id state) code state

            let state =
                Roster.callUp club.Id squad state
                |> LineupOps.ensureForClub club.Id
                |> remembered world.Engine date occasion club.Id code squad

            let news: NewsCandidate list =
                squad
                |> List.choose (fun pid -> state.Players |> Map.tryFind pid)
                |> List.choose (fun player ->
                    match Player.clubOf player with
                    | Some playerClub when playerClub = state.UserClubId ->
                        Some(
                            NewsKind.CallUp(player.Id, club.Id),
                            NewsImportance.Notable,
                            NewsDesk.classifyScope state [ playerClub; club.Id ],
                            [ playerClub; club.Id ],
                            [ player.Id ]
                        )
                    | _ -> None)

            publish world date news state

    /// The squads with a series match in the window that opens on `date`; none when no window does.
    let private playingFrom (world: WorldConfig) (date: DateTime) (gs: GameState) : Set<ClubId> =
        SeasonCalendar.internationalWindows world.Engine gs.Season
        |> List.tryFind (fun (first, _) -> first = date)
        |> Option.map (fun (_, last) ->
            gs.Competitions.Values
            |> Seq.filter (fun comp ->
                match comp.Type with
                | NationalTeamSeries _ -> true
                | _ -> false)
            |> Seq.collect (fun comp -> comp.Fixtures.Values)
            |> Seq.filter (fun fixture -> fixture.ScheduledDate.Date >= date && fixture.ScheduledDate.Date <= last)
            |> Seq.collect (fun fixture -> [ fixture.HomeClubId; fixture.AwayClubId ])
            |> Set.ofSeq)
        |> Option.defaultValue Set.empty

    /// Tells the user, some days ahead, that his squad gathers. It asks for an action so that an advance stops while the
    /// list can still be changed.
    let private listNotice (world: WorldConfig) (date: DateTime) (gs: GameState) : GameState =
        match NationalSquad.managed gs with
        | Some(team, _) when team.Squad.IsEmpty ->
            let gathers = date.AddDays(float world.Engine.NationalTeams.ListNoticeDays)

            let tournamentStarts =
                gs.Competitions.Values
                |> Seq.filter (fun comp ->
                    match comp.Type with
                    | NationsCup _ -> comp.Season = gs.Season
                    | _ -> false)
                |> Seq.collect (fun comp -> comp.Fixtures.Values)
                |> Seq.filter (MatchFixture.involves team.Id)
                |> Seq.map _.ScheduledDate.Date
                |> Seq.sort
                |> Seq.tryHead

            if
                (playingFrom world gathers gs).Contains team.Id
                || tournamentStarts = Some gathers
            then
                GameState.addInboxMessage
                    (Inbox.create
                        date
                        (InboxContent.CallUpListCloses(team.Id, gathers))
                        InboxMessageCategory.BoardUpdate
                        true)
                    gs
            else
                gs
        | _ -> gs

    /// The first Monday of a month in which the user's squad does not play: who has grown most among those near the list,
    /// and which of the best are hurt.
    let private monthlyReport (world: WorldConfig) (today: AgendaEvent list) (date: DateTime) (gs: GameState) =
        let config = world.Engine.NationalTeams

        let playsThisMonth =
            SeasonCalendar.internationalWindows world.Engine gs.Season
            |> List.exists (fun (first, last) ->
                (first.Year = date.Year && first.Month = date.Month)
                || (last.Year = date.Year && last.Month = date.Month))

        match NationalSquad.managed gs with
        | Some(_, code) when WorldAgenda.contains WeekStarts today && date.Day <= 7 && not playsThisMonth ->
            let rising =
                NationalSquad.candidates code gs
                |> List.truncate (config.SquadSize * world.Engine.Situations.CallUpReach)
                |> List.map (fun p -> p.Id, p.CurrentSkill - p.SeasonStartSkill)
                |> List.filter (fun (_, gain) -> gain > 0)
                |> List.sortByDescending snd
                |> List.truncate config.ReportNames

            let injured =
                gs.Players.Values
                |> Seq.filter (fun p -> p.Nationality = code && p.Affiliation <> Retired)
                |> Seq.sortBy (fun p -> -p.CurrentSkill, p.Id)
                |> Seq.truncate config.SquadSize
                |> Seq.filter (fun p ->
                    match p.Status with
                    | PlayerStatus.Injured _ -> true
                    | _ -> false)
                |> Seq.truncate config.ReportNames
                |> Seq.map _.Id
                |> List.ofSeq

            if rising.IsEmpty && injured.IsEmpty then
                gs
            else
                GameState.addInboxMessage
                    (Inbox.create
                        date
                        (InboxContent.NationalReport(rising, injured))
                        InboxMessageCategory.Development
                        false)
                    gs
        | _ -> gs

    /// Every squad that plays a series match in the window that opens today gets its call-up list. A squad with no
    /// opponent in the series stays at home, so nobody is named for a match that will not be played.
    let callUp (world: WorldConfig) (date: DateTime) (gs: GameState) : GameState =
        let playing = playingFrom world date gs

        nationalTeams gs
        |> List.filter (fun club -> playing.Contains club.Id)
        |> List.fold (fun (state: GameState) club -> callUpClub world Occasion.Window date club state) gs

    /// The Nations Cup has no window: a squad is called up on the first day it has a tournament match, and it is
    /// released when the season rolls and the tournament's caps are counted.
    let private tournamentCallUps (world: WorldConfig) (date: DateTime) (gs: GameState) : GameState =
        let playingToday =
            gs.Competitions.Values
            |> Seq.filter (fun comp ->
                match comp.Type with
                | NationsCup _ -> comp.Season = gs.Season
                | _ -> false)
            |> Seq.collect (fun comp -> comp.Fixtures.Values)
            |> Seq.filter (fun fixture -> not fixture.Played && fixture.ScheduledDate.Date = date)
            |> Seq.collect (fun fixture -> [ fixture.HomeClubId; fixture.AwayClubId ])
            |> Set.ofSeq

        nationalTeams gs
        |> List.filter (fun club -> playingToday.Contains club.Id && club.Squad.IsEmpty)
        |> List.fold (fun (state: GameState) club -> callUpClub world Occasion.Tournament date club state) gs

    /// The window's matches are read from the fixtures the match phase settled. A cap goes to each player of a side's
    /// lineup, and each goal goes to the scorer the match recorded.
    let private creditFixture
        (pulse: WorldPulseConfig)
        (date: DateTime)
        (fixture: MatchFixture)
        (gs: GameState)
        : GameState =
        let scorers =
            fixture.Events
            |> List.choose (fun event ->
                match event.Data with
                | EventData.Goal(_, Some scorer, _, _) -> Some scorer
                | _ -> None)

        let starters clubId =
            GameState.getLineup clubId gs
            |> Option.map (fun lineup -> lineup.Slots |> List.choose _.PlayerId)
            |> Option.defaultValue []

        let appearing = starters fixture.HomeClubId @ starters fixture.AwayClubId

        appearing
        |> List.fold
            (fun (state: GameState) pid ->
                let previous =
                    state.InternationalRecords
                    |> Map.tryFind pid
                    |> Option.defaultValue
                        { InternationalCaps = 0
                          InternationalGoals = 0 }

                let goals = scorers |> List.filter ((=) pid) |> List.length

                let updated =
                    { previous with
                        InternationalCaps = previous.InternationalCaps + 1
                        InternationalGoals = previous.InternationalGoals + goals }

                let state =
                    { state with
                        InternationalRecords = state.InternationalRecords |> Map.add pid updated }

                if previous.InternationalCaps = 0 then
                    match Map.tryFind pid state.Players with
                    | None -> state
                    | Some player ->
                        let team =
                            if List.contains pid (starters fixture.HomeClubId) then
                                fixture.HomeClubId
                            else
                                fixture.AwayClubId

                        let playerClub = Player.clubOf player |> Option.toList

                        NewsDesk.publish
                            pulse
                            date
                            [ NewsKind.FirstCap(pid, team),
                              NewsImportance.Notable,
                              NewsDesk.classifyScope state (team :: playerClub),
                              team :: playerClub,
                              [ pid ] ]
                            state
                else
                    state)
            gs

    /// Closes a window: the series matches played inside it are counted, and each national squad is released.
    let release (world: WorldConfig) (date: DateTime) (gs: GameState) : GameState =
        let closed =
            SeasonCalendar.internationalWindows world.Engine gs.Season
            |> List.tryFind (fun (_, last) -> last.AddDays 1.0 = date)

        match closed with
        | None -> gs
        | Some(first, last) ->
            let played =
                gs.Competitions.Values
                |> Seq.filter (fun comp ->
                    match comp.Type with
                    | NationalTeamSeries _ -> true
                    | _ -> false)
                |> Seq.collect (fun comp -> comp.Fixtures.Values)
                |> Seq.filter (fun fixture ->
                    fixture.Played
                    && fixture.ScheduledDate.Date >= first
                    && fixture.ScheduledDate.Date <= last)
                |> Seq.sortBy (fun fixture -> fixture.ScheduledDate, fixture.Id)
                |> List.ofSeq

            let counted =
                played
                |> List.fold (fun state fixture -> creditFixture world.Pulse date fixture state) gs

            dissolveCallUps counted

    /// Runs on the day's agenda, before the day's matches: the window's first day calls the squads up, and a tournament
    /// match calls up the squads that play it.
    let onAgenda (world: WorldConfig) (today: AgendaEvent list) (gs: GameState) : GameState =
        let date = gs.CurrentDate.Date

        let released =
            if WorldAgenda.contains InternationalRelease today then
                release world date gs
            else
                gs

        let called =
            if WorldAgenda.contains InternationalCallUp today then
                callUp world date released
            else
                released

        called
        |> tournamentCallUps world date
        |> listNotice world date
        |> monthlyReport world today date

    /// Counts the tournament's matches of the season that just ended and publishes its champion. Runs before the roll
    /// replaces the tournament's fixtures.
    let settleTournament (pulse: WorldPulseConfig) (gs: GameState) : GameState =
        gs.Competitions.Values
        |> Seq.filter (fun comp ->
            comp.Season = gs.Season
            && (match comp.Type with
                | NationsCup _ -> true
                | _ -> false))
        |> List.ofSeq
        |> List.fold
            (fun (state: GameState) comp ->
                let played =
                    comp.Fixtures.Values
                    |> Seq.filter (fun fixture -> fixture.Played)
                    |> Seq.sortBy (fun fixture -> fixture.ScheduledDate, fixture.Id)
                    |> List.ofSeq

                let counted =
                    played
                    |> List.fold (fun acc fixture -> creditFixture pulse fixture.ScheduledDate fixture acc) state

                let champion =
                    comp.KnockoutTies.Values
                    |> Seq.tryFind (fun tie -> tie.Round = Final)
                    |> Option.bind _.WinnerId

                match champion with
                | None -> counted
                | Some club ->
                    NewsDesk.publish
                        pulse
                        counted.CurrentDate
                        [ NewsKind.Champion(club, comp.Id),
                          NewsImportance.Headline,
                          NewsDesk.classifyScope counted [ club ],
                          [ club ],
                          [] ]
                        counted)
            gs
        |> fun state ->
            // The tournament is the last thing a squad is called for: once its caps are counted, the squads are released.
            dissolveCallUps state
