namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain

type NewsCandidate = NewsKind * NewsImportance * NewsScope * ClubId list * PlayerId list

/// A detector reads confirmed facts and proposes stories; it never mutates state or decides visibility.
type PulseDetector = GameState -> DateTime -> NewsCandidate list

module NewsDesk =

    /// The league the user follows, picked as AgendaStories.followedLeague picks it: the one holding the user's club at any
    /// level, else the top flight. A user relegated below the top flight still has a league whose stories are its own.
    let private userLeagueClubs (gs: GameState) : Set<ClubId> =
        let leagues =
            gs.Competitions
            |> Map.toList
            |> List.choose (fun (_, competition) ->
                match competition.Type with
                | NationalLeague(level, _) when competition.Season = gs.Season -> Some(level, competition)
                | _ -> None)

        leagues
        |> List.tryFind (fun (_, competition) -> List.contains gs.UserClubId competition.ClubIds)
        |> Option.orElse (leagues |> List.tryFind (fun (level, _) -> level = LeagueLevel 0))
        |> Option.map (fun (_, competition) -> Set.ofList competition.ClubIds)
        |> Option.defaultValue Set.empty

    let classifyScope (gs: GameState) (clubs: ClubId list) : NewsScope =
        if clubs |> List.contains gs.UserClubId then
            NewsScope.UserClub
        else
            let league = userLeagueClubs gs

            if clubs |> List.exists league.Contains then
                NewsScope.UserLeague
            else
                NewsScope.World

    let private budgetFor (config: WorldPulseConfig) scope =
        match scope with
        | NewsScope.UserClub -> config.DailyBudgetUserClub
        | NewsScope.UserLeague -> config.DailyBudgetUserLeague
        | NewsScope.World -> config.DailyBudgetWorld

    // Read once: the tag reader is a compiled accessor, while GetUnionFields reflects on every call and made the duplicate
    // check the most expensive step of the daily pulse.
    let private tagReader =
        Reflection.FSharpValue.PreComputeUnionTagReader(typeof<NewsKind>)

    let private kindCase (kind: NewsKind) = tagReader (box kind)

    let private primary (clubs: ClubId list) (players: PlayerId list) =
        match players, clubs with
        | p :: _, _ -> Some(true, PlayerId.value p)
        | [], c :: _ -> Some(false, ClubId.value c)
        | [], [] -> None

    // The weekly build-up stories are raised once per round by the calendar and always open on the user's club, so the
    // case-and-club check would keep one a fortnight. They repeat only when nothing changed since the last one.
    let private weeklyStory (kind: NewsKind) =
        match kind with
        | NewsKind.TableWatch _
        | NewsKind.OpponentFocus _ -> true
        | _ -> false

    let private isDuplicate window (date: DateTime) (existing: NewsItem list) (kind, clubs, players) =
        let tag = kindCase kind
        let key = primary clubs players

        let sameStory (item: NewsItem) =
            if weeklyStory kind then
                item.Kind = kind
            else
                kindCase item.Kind = tag && primary item.Clubs item.Players = key

        // Stored news is newest first, so the scan stops at the first item older than the window.
        existing
        |> Seq.takeWhile (fun item -> (date.Date - item.Date.Date).TotalDays <= float window)
        |> Seq.exists sameStory

    let private publishWith
        (budgetOf: NewsScope -> int)
        (config: WorldPulseConfig)
        (date: DateTime)
        (candidates: NewsCandidate list)
        (gs: GameState)
        : GameState =
        // Duplicates are checked against stored news only, so one batch may legitimately hold two similar items
        // that the scope budget then arbitrates.
        let fresh =
            candidates
            |> List.indexed
            |> List.filter (fun (_, (kind, _, _, clubs, players)) ->
                not (isDuplicate config.DuplicateWindowDays date gs.News (kind, clubs, players)))

        let chosen =
            fresh
            |> List.groupBy (fun (_, (_, _, scope, _, _)) -> scope)
            |> List.collect (fun (scope, items) ->
                items
                // Candidate index breaks importance ties so the choice is deterministic.
                |> List.sortWith (fun (i1, (_, imp1, _, _, _)) (i2, (_, imp2, _, _, _)) ->
                    match compare imp2 imp1 with
                    | 0 -> compare i1 i2
                    | c -> c)
                |> List.truncate (budgetOf scope))
            |> List.sortBy fst

        let items, allocated =
            chosen
            |> List.fold
                (fun (acc, state) (_, (kind, importance, scope, clubs, players)) ->
                    let id, state = GameState.nextNewsId state

                    { Id = id
                      Date = date
                      Kind = kind
                      Importance = importance
                      Scope = scope
                      Clubs = clubs
                      Players = players }
                    :: acc,
                    state)
                ([], gs)

        { allocated with
            News = (items @ gs.News) |> List.truncate config.NewsRetention }

    let publish (config: WorldPulseConfig) (date: DateTime) (candidates: NewsCandidate list) (gs: GameState) =
        publishWith (budgetFor config) config date candidates gs

    /// The season roll is a one-off burst the daily cap was never meant for: every champion, award and retirement
    /// must reach the feed, so one season-sized budget per scope replaces the daily one (importance still orders).
    let publishSeason (config: WorldPulseConfig) (date: DateTime) (candidates: NewsCandidate list) (gs: GameState) =
        publishWith (fun _ -> config.SeasonDeskBudget) config date candidates gs
