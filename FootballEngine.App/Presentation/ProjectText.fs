namespace FootballEngine

open FootballEngine.Domain

/// The words of the user's project: where a club stood, how far it has come since he arrived, and its moments.
module ProjectText =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private clubName (gs: GameState) (id: ClubId) =
        gs.Clubs |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue "—"

    /// The project at `clubId`, if the user runs one there.
    let projectAt (gs: GameState) (clubId: ClubId) =
        gs.Chronicle.Project |> Option.filter (fun p -> p.Club = clubId)

    let levelName (level: int) =
        match level with
        | 0 -> es' "primera división" "the top flight"
        | n -> es' $"la división {n + 1}" $"division {n + 1}"

    /// "8.º en Primera B" / "8th in Second Division"; the league alone when there is no position.
    let standing (s: ClubSnapshot) =
        match s.League, s.Position with
        | Some league, Some position ->
            let suffix =
                match position % 100, position % 10 with
                | (11 | 12 | 13), _ -> "th"
                | _, 1 -> "st"
                | _, 2 -> "nd"
                | _, 3 -> "rd"
                | _ -> "th"

            es' $"{position}.º en {league}" $"{position}{suffix} in {league}"
        | Some league, None -> league
        | None, _ -> es' "sin liga" "no league"

    /// Seasons since the user arrived, as words.
    let private since (gs: GameState) (project: ClubProject) =
        match gs.Season - project.Origin.Season with
        | 0 -> es' "esta misma temporada" "this very season"
        | 1 -> es' "hace una temporada" "a season ago"
        | n -> es' $"hace {n} temporadas" $"{n} seasons ago"

    /// Whether the club stands clearly higher than the day the user arrived: a better league, or a much better rank.
    let hasRisen (project: ClubProject) =
        let now = Chronicle.latest project

        match project.Origin.Level, now.Level, project.Origin.OverallRank, now.OverallRank with
        | Some before, Some after, _, _ when after < before -> true
        | _, _, Some before, Some after -> before - after >= 5
        | _ -> false

    /// One sentence on how far the club has come, for news and messages about it; empty when it has not risen.
    let journey (gs: GameState) (clubId: ClubId) : string option =
        projectAt gs clubId
        |> Option.filter hasRisen
        |> Option.map (fun project ->
            let manager = GameState.userManagerName gs
            let origin = standing project.Origin

            let sentence =
                es'
                    $"{since gs project}, cuando llegó {manager}, {project.ClubName} estaba {origin}."
                    $"{since gs project}, when {manager} arrived, {project.ClubName} were {origin}."

            sentence.Substring(0, 1).ToUpper() + sentence.Substring 1)

    let private legendLine (legend: ClubLegend) =
        let academy =
            if legend.Academy then
                es' ", de la cantera" ", from the academy"
            else
                ""

        es'
            $"{legend.Name}{academy}: {legend.Seasons} temporadas, {legend.Appearances} partidos, {legend.Goals} goles, {legend.Promotions} ascensos, {legend.Trophies} títulos."
            $"{legend.Name}{academy}: {legend.Seasons} seasons, {legend.Appearances} matches, {legend.Goals} goals, {legend.Promotions} promotions, {legend.Trophies} trophies."

    let momentTitle (gs: GameState) (m: Moment) =
        let club = clubName gs m.Club

        match m.Kind with
        | MomentKind.Arrived -> es' $"Llegada a {club}" $"Arrival at {club}"
        | MomentKind.Promoted level -> es' $"Ascenso a {levelName level}" $"Promoted to {levelName level}"
        | MomentKind.Relegated level -> es' $"Descenso a {levelName level}" $"Relegated to {levelName level}"
        | MomentKind.FirstTopFlightMatch -> es' "Primer partido en primera división" "First top-flight match"
        | MomentKind.GiantSlain opponent -> es' $"Victoria ante {clubName gs opponent}" $"Beat {clubName gs opponent}"
        | MomentKind.ContinentalDebut name -> es' $"Debut en {name}" $"Debut in {name}"
        | MomentKind.Trophy name -> es' $"Campeón: {name}" $"Champions: {name}"
        | MomentKind.AttendanceRecord crowd ->
            es' $"Récord de público: {Formatters.thousands crowd}" $"Record crowd: {Formatters.thousands crowd}"
        | MomentKind.LegendNamed(_, name) -> es' $"{name}, leyenda del club" $"{name}, a club legend"
        | MomentKind.Stayed(_, suitor) -> es' $"Rechazaste a {suitor}" $"Turned down {suitor}"
        | MomentKind.GoalReached goal -> CharacterText.goalTitle gs goal

    /// A moment as an inbox message: sender, subject and body.
    let momentMessage (gs: GameState) (m: Moment) : struct (string * string * string) =
        let club = clubName gs m.Club
        let project = projectAt gs m.Club
        let sender = es' "Historia del club" "Club history"

        let origin =
            project
            |> Option.map (fun p ->
                es'
                    $"Cuando llegaste en {p.Origin.Season}, el club estaba {standing p.Origin}."
                    $"When you arrived in {p.Origin.Season}, the club were {standing p.Origin}.")
            |> Option.defaultValue ""

        let body =
            match m.Kind with
            | MomentKind.Arrived ->
                let start =
                    project |> Option.map (fun p -> standing p.Origin) |> Option.defaultValue ""

                es'
                    $"Este es el punto de partida de {club}: {start}. Todo lo que construyas desde acá queda en Club, Directiva."
                    $"This is where {club} start: {start}. Everything you build from here is kept in Club, Board."
            | MomentKind.FirstTopFlightMatch ->
                es'
                    $"{club} jugó su primer partido en primera división desde tu llegada. {origin}"
                    $"{club} played their first top-flight match since you arrived. {origin}"
            | MomentKind.GiantSlain opponent ->
                es'
                    $"{club} venció a {clubName gs opponent}, uno de los grandes. Un partido que la gente va a recordar. {origin}"
                    $"{club} beat {clubName gs opponent}, one of the giants. A match the fans will remember. {origin}"
            | MomentKind.ContinentalDebut name ->
                es'
                    $"{club} jugó por primera vez en {name}. {origin}"
                    $"{club} played in {name} for the first time. {origin}"
            | MomentKind.AttendanceRecord crowd ->
                es'
                    $"{Formatters.thousands crowd} personas vieron a {club} en casa: el mejor público desde tu llegada."
                    $"{Formatters.thousands crowd} watched {club} at home: the best crowd since you arrived."
            | MomentKind.LegendNamed(player, _) ->
                let line =
                    project
                    |> Option.bind (fun p -> p.Legends |> List.tryFind (fun l -> l.Player = player))
                    |> Option.map legendLine
                    |> Option.defaultValue ""

                es'
                    $"La gente de {club} ya lo cuenta entre los suyos. {line}"
                    $"The {club} fans already count him as one of their own. {line}"
            | MomentKind.Stayed(_, suitor) ->
                es'
                    $"Dijiste que no a {suitor} y seguís en {club}. El club lo sabe."
                    $"You said no to {suitor} and stay at {club}. The club knows it."
            | MomentKind.Promoted _
            | MomentKind.Relegated _
            | MomentKind.Trophy _
            | MomentKind.GoalReached _ -> origin

        struct (sender, momentTitle gs m, body.Trim())

    let private arrow (before: string) (after: string) = $"{before} → {after}"

    /// The season's chapter as an inbox message: the season against the day the user arrived.
    let chapterMessage (gs: GameState) (clubId: ClubId) (season: int) : struct (string * string * string) =
        let sender = es' "Historia del club" "Club history"
        let club = clubName gs clubId

        match projectAt gs clubId with
        | None ->
            struct (sender,
                    es' $"{club}: la temporada {season} en la historia" $"{club}: season {season} in the story",
                    es' "El recorrido del club está en Club, Directiva." "The club's journey is in Club, Board.")
        | Some project ->
            let now =
                project.Chapters
                |> List.tryFind (fun c -> c.Season = season)
                |> Option.defaultValue (Chronicle.latest project)

            let o = project.Origin

            let moments =
                project.Moments
                |> List.filter (fun m -> m.Season = season && m.Kind <> MomentKind.Arrived)
                |> List.rev
                |> List.map (fun m -> $"• {momentTitle gs m}")

            let lines =
                [ yield es' $"Llegada ({o.Season}): {standing o}" $"Arrival ({o.Season}): {standing o}"
                  yield es' $"Temporada {season}: {standing now}" $"Season {season}: {standing now}"
                  yield
                      es'
                          $"Reputación: {arrow (string o.Reputation) (string now.Reputation)}"
                          $"Reputation: {arrow (string o.Reputation) (string now.Reputation)}"
                  yield
                      es'
                          $"Público medio: {arrow (Formatters.thousands o.AverageAttendance) (Formatters.thousands now.AverageAttendance)}"
                          $"Average crowd: {arrow (Formatters.thousands o.AverageAttendance) (Formatters.thousands now.AverageAttendance)}"
                  yield
                      es'
                          $"Valor del plantel: {arrow (Formatters.money o.SquadValue) (Formatters.money now.SquadValue)}"
                          $"Squad value: {arrow (Formatters.money o.SquadValue) (Formatters.money now.SquadValue)}"
                  if not moments.IsEmpty then
                      yield ""
                      yield es' "Lo que dejó la temporada:" "What the season left:"
                      yield! moments
                  yield ""
                  yield es' "El recorrido completo está en Club, Directiva." "The whole journey is in Club, Board." ]

            struct (sender,
                    es' $"{club}: la temporada {season} en la historia" $"{club}: season {season} in the story",
                    String.concat "\n" lines)

    /// The achievements a bigger club cites when it sounds the user out.
    let approachReasons (gs: GameState) : string =
        match gs.Chronicle.Project with
        | None -> ""
        | Some project ->
            let now = Chronicle.latest project
            let promotions = Chronicle.promotions project
            let trophies = Chronicle.trophies project

            [ yield
                  es'
                      $"Tomaste {project.ClubName} {standing project.Origin} y hoy está {standing now}."
                      $"You took {project.ClubName} {standing project.Origin} and they now stand {standing now}."
              if promotions > 0 then
                  yield es' $"Ascensos: {promotions}." $"Promotions: {promotions}."
              if not trophies.IsEmpty then
                  let names = String.concat ", " trophies
                  yield es' $"Títulos: {names}." $"Trophies: {names}." ]
            |> String.concat " "
