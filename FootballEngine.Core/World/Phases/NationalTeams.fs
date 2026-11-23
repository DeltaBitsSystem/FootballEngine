namespace FootballEngine.World.Phases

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

    /// The squad a country picks from its players: the best fit ones by skill weighted by condition, so a tired star is
    /// not the first choice. Goalkeepers are taken first up to the minimum, so a squad always has keepers to spare.
    let selectSquad (config: NationalTeamConfig) (code: CountryCode) (gs: GameState) : PlayerId list =
        let ranked =
            gs.Players.Values
            |> Seq.filter (fun player ->
                player.Nationality = code
                && player.Affiliation <> Retired
                && (match player.Status with
                    | PlayerStatus.Injured _ -> false
                    | PlayerStatus.Available
                    | PlayerStatus.Suspended _ -> true))
            |> Seq.map (fun player -> player, float player.CurrentSkill * float player.Condition / 100.0)
            |> Seq.sortBy (fun (player, score) -> -score, player.Id)
            |> List.ofSeq

        let keepers =
            ranked
            |> List.filter (fun (player, _) -> player.Position = Position.GK)
            |> List.truncate config.MinGoalkeepers

        let keeperIds = keepers |> List.map (fun (player, _) -> player.Id) |> Set.ofList

        let outfield =
            ranked
            |> List.filter (fun (player, _) -> not (keeperIds.Contains player.Id))
            |> List.truncate (max 0 (config.SquadSize - keepers.Length))

        (keepers @ outfield)
        |> List.sortBy (fun (player, score) -> -score, player.Id)
        |> List.map (fun (player, _) -> player.Id)

    let private publish (date: DateTime) (candidates: NewsCandidate list) (gs: GameState) : GameState =
        match candidates with
        | [] -> gs
        | _ -> NewsDesk.publish WorldPulseConfig.defaultWorldPulse date candidates gs

    /// One squad's call-up list. Players of the user's club are news; the squad's lineup is rebuilt for them.
    let private callUpClub (date: DateTime) (club: Club) (state: GameState) : GameState =
        match nationOf club with
        | None -> state
        | Some code ->
            let squad =
                selectSquad WorldEngineConfig.defaultWorldEngine.NationalTeams code state

            let state =
                { state with
                    Clubs = state.Clubs |> Map.add club.Id { club with PlayerIds = squad } }
                |> LineupOps.ensureForClub club.Id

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

            publish date news state

    /// Every squad that plays a series match in the window that opens today gets its call-up list. A squad with no
    /// opponent in the series stays at home, so nobody is named for a match that will not be played.
    let callUp (date: DateTime) (gs: GameState) : GameState =
        let playing =
            SeasonCalendar.internationalWindows WorldEngineConfig.defaultWorldEngine gs.Season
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

        nationalTeams gs
        |> List.filter (fun club -> playing.Contains club.Id)
        |> List.fold (fun (state: GameState) club -> callUpClub date club state) gs

    /// The Nations Cup has no window: a squad is called up on the first day it has a tournament match, and it is
    /// released when the season rolls and the tournament's caps are counted.
    let private tournamentCallUps (date: DateTime) (gs: GameState) : GameState =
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
        |> List.filter (fun club -> playingToday.Contains club.Id && club.PlayerIds.IsEmpty)
        |> List.fold (fun (state: GameState) club -> callUpClub date club state) gs

    /// The window's matches are read from the fixtures the match phase settled. A cap goes to each player of a side's
    /// lineup, and each goal goes to the scorer the match recorded.
    let private creditFixture (date: DateTime) (fixture: MatchFixture) (gs: GameState) : GameState =
        let scorers =
            fixture.Events
            |> List.choose (fun event ->
                match event.Data with
                | EventData.Goal(_, Some(FootballEngine.Core.Match.PlayerId scorer), _, _) -> Some scorer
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

                        publish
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
    let release (config: WorldEngineConfig) (date: DateTime) (gs: GameState) : GameState =
        let closed =
            SeasonCalendar.internationalWindows config gs.Season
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
                played |> List.fold (fun state fixture -> creditFixture date fixture state) gs

            { counted with
                Clubs =
                    counted.Clubs
                    |> Map.map (fun _ club ->
                        match club.Kind with
                        | ClubKind.NationalTeam _ -> { club with PlayerIds = [] }
                        | ClubKind.Professional -> club) }

    /// Runs on the day's agenda, before the day's matches: the window's first day calls the squads up, and a tournament
    /// match calls up the squads that play it.
    let onAgenda (config: WorldEngineConfig) (today: AgendaEvent list) (gs: GameState) : GameState =
        let date = gs.CurrentDate.Date

        let released =
            if WorldAgenda.contains InternationalRelease today then
                release config date gs
            else
                gs

        let called =
            if WorldAgenda.contains InternationalCallUp today then
                callUp date released
            else
                released

        tournamentCallUps date called

    /// Counts the tournament's matches of the season that just ended and publishes its champion. Runs before the roll
    /// replaces the tournament's fixtures.
    let settleTournament (gs: GameState) : GameState =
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
                    |> List.fold (fun acc fixture -> creditFixture fixture.ScheduledDate fixture acc) state

                let champion =
                    comp.KnockoutTies.Values
                    |> Seq.tryFind (fun tie -> tie.Round = Final)
                    |> Option.bind _.WinnerId

                match champion with
                | None -> counted
                | Some club ->
                    publish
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
            { state with
                Clubs =
                    state.Clubs
                    |> Map.map (fun _ club ->
                        match club.Kind with
                        | ClubKind.NationalTeam _ -> { club with PlayerIds = [] }
                        | ClubKind.Professional -> club) }
