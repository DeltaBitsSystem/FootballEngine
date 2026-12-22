namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.Views.Ui
open Fenix.Icons

module CalendarView =

    let private tr key = Localization.resolve key []

    let private culture = Localization.culture

    /// Every fixture of the career that matches the team, date and competition filters, in the order the view lists them.
    let private fixtures (state: State) (gs: GameState) : (Competition * MatchFixture) list =
        let involvesTeam fixture =
            match state.Calendar.TeamFilter with
            | MyTeam -> MatchFixture.involves gs.UserClubId fixture
            | AllTeams -> true
            | SelectedTeam clubId -> MatchFixture.involves clubId fixture

        let dateAllowed fixture =
            match state.Calendar.DateFilter with
            | AllCalendarDates -> true
            | PastCalendarDates -> MatchFixture.isPlayed fixture
            | FutureCalendarDates -> MatchFixture.isPending fixture

        let competitionAllowed (competition: Competition) =
            match state.Calendar.CompetitionFilter with
            | None -> true
            | Some id -> competition.Id = id

        let listed =
            gs.Competitions
            |> Map.toList
            |> List.collect (fun (_, competition: Competition) ->
                competition.Fixtures
                |> Map.toList
                |> List.map (fun (_, fixture) -> competition, fixture))
            |> List.filter (fun (competition, fixture) ->
                involvesTeam fixture && dateAllowed fixture && competitionAllowed competition)

        match state.Calendar.DateFilter with
        | PastCalendarDates -> listed |> List.sortByDescending (fun (_, fixture) -> fixture.ScheduledDate)
        | _ -> listed |> List.sortBy (fun (_, fixture) -> fixture.ScheduledDate)

    /// Competitions the career's club plays in, so the filter lists only what the user can act on.
    let private userCompetitions (gs: GameState) : Competition list =
        gs.Competitions
        |> Map.toList
        |> List.map snd
        |> List.filter (fun competition -> competition.ClubIds |> List.contains gs.UserClubId)
        |> List.sortBy _.Name

    /// Clubs that share a competition with the user's club, the choices of the team filter.
    let private teamChoices (gs: GameState) : ClubId list =
        userCompetitions gs
        |> List.collect _.ClubIds
        |> List.distinct
        |> List.sortBy (fun clubId -> Formatters.clubName gs clubId)

    let private selectedTeamIndex (state: State) (teams: ClubId list) =
        match state.Calendar.TeamFilter with
        | MyTeam -> 0
        | AllTeams -> 1
        | SelectedTeam clubId ->
            match List.tryFindIndex ((=) clubId) teams with
            | Some index -> index + 2
            | None -> 0

    let private fixtureScore (fixture: MatchFixture) : string option =
        match fixture.HomeScore, fixture.AwayScore with
        | Some home, Some away -> Some $"{home} - {away}"
        | _ -> None

    /// The agenda row: the day, the two clubs, the competition and the venue, with the score or the next-match mark on the right.
    let private agendaRow
        (gs: GameState)
        (state: State)
        (nextDate: DateTime option)
        (competition: Competition, fixture: MatchFixture)
        (dispatch: Msg -> unit)
        : Element =
        let isHome = fixture.HomeClubId = gs.UserClubId
        let isNext = Some fixture.ScheduledDate = nextDate && MatchFixture.isPending fixture
        let selected = state.Calendar.SelectedFixtureId = Some fixture.Id

        let teamName (clubId: ClubId) =
            Ui.clubLink
                (Formatters.clubName gs clubId)
                clubId
                (Palette.bodyBold
                    15f
                    (if clubId = gs.UserClubId then
                         Palette.textMain
                     else
                         Palette.textSub))
                dispatch
                []

        let crest clubId =
            Ui.crest (ClubIdentity.kitOf gs clubId) 28f

        let outcome =
            match fixtureScore fixture with
            | Some score -> label (Palette.display 26f Palette.textMain) score []
            | None when isNext -> Badge.create Tone.Accent ((tr TranslationKey.FixtureNext).ToUpperInvariant()) []
            | None -> label (Palette.body 13f Palette.textMuted) (tr TranslationKey.FixturePending) []

        let venue =
            if isHome then
                TranslationKey.VenueHome
            else
                TranslationKey.VenueAway

        let venueColor = if isHome then Palette.accentAlt else Palette.warning

        hstack
            [ widthFill
              paddingVertical 10f
              paddingHorizontal 16f
              paddingLeft 18f
              gap 16f
              align Align.Center
              borderBottom (stroke Palette.border)
              background (
                  fill (
                      if isNext || selected then
                          Palette.bgCardHover
                      else
                          Color.Transparent
                  )
              )
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () ->
                  dispatch (CalendarMsg(CalendarMsg.SelectFixture(if selected then None else Some fixture.Id)))) ]
            [ hstack
                  [ width 4f
                    height 46f
                    cornerRadius 2f
                    background (fill (if isNext then Palette.accent else Color.Transparent)) ]
                  []
              vstack
                  [ width 56f; align Align.Center; gap 0f ]
                  [ label (Palette.display 26f Palette.textMain) (fixture.ScheduledDate.ToString("dd")) []
                    label (Palette.body 11.5f Palette.textMuted) (fixture.ScheduledDate.ToString("ddd", culture ())) [] ]
              // Home and away meet at a fixed centre, so a column of fixtures reads as a fixture list.
              hstack
                  [ flex 1f; gap 14f; align Align.Center ]
                  [ hstack
                        [ flex 1f; gap 12f; align Align.Center; justify Justify.End ]
                        [ teamName fixture.HomeClubId; crest fixture.HomeClubId ]
                    hstack [ width 90f; shrink 0f; justify Justify.Center; align Align.Center ] [ outcome ]
                    hstack
                        [ flex 1f; gap 12f; align Align.Center ]
                        [ crest fixture.AwayClubId; teamName fixture.AwayClubId ] ]
              vstack
                  [ gap 4f; align Align.End; width 190f; shrink 0f ]
                  [ Ui.competitionLink
                        competition.Name
                        competition.Id
                        (Palette.body 13f Palette.textSub)
                        dispatch
                        [ textAlign TextAlign.Right ]
                    label (Palette.bodyBold 12f venueColor) (tr venue) [ textAlign TextAlign.Right ] ] ]

    /// The month grid: six weeks from the first week that holds the first day, so every fixture of the month has a cell.
    let private monthCell
        (gs: GameState)
        (state: State)
        (month: int)
        (day: DateTime)
        (items: (Competition * MatchFixture) list)
        (dispatch: Msg -> unit)
        : Element =
        let inMonth = day.Month = month
        let shown = items |> List.truncate 2
        let hidden = items.Length - shown.Length

        vstack
            [ flex 1f
              height 104f
              padding 6f
              gap 3f
              overflow Overflow.Hidden
              background (fill (if inMonth then Palette.bgCard else Palette.bgSubtle))
              border (stroke Palette.border) ]
            [ label (Palette.bodyBold 11.5f (if inMonth then Palette.textMain else Palette.textDim)) (string day.Day) []
              for _, fixture in shown do
                  let selected = state.Calendar.SelectedFixtureId = Some fixture.Id
                  let userFixture = MatchFixture.involves gs.UserClubId fixture
                  let tint = if userFixture then Palette.accent else Palette.textSub

                  hstack
                      [ widthFill
                        height 18f
                        paddingHorizontal 5f
                        cornerRadius 4f
                        align Align.Center
                        background (
                            fill (
                                if selected then
                                    tint.WithOpacity 0.3f
                                else
                                    tint.WithOpacity 0.12f
                            )
                        )
                        cursor Fenix.Platform.Cursor.Hand
                        onClick (fun () ->
                            dispatch (
                                CalendarMsg(CalendarMsg.SelectFixture(if selected then None else Some fixture.Id))
                            )) ]
                      [ label
                            (Palette.bodyBold 10f tint)
                            $"{Formatters.clubName gs fixture.HomeClubId} - {Formatters.clubName gs fixture.AwayClubId}"
                            [ textMaxLines 1 ] ]
              if hidden > 0 then
                  label
                      (Palette.body 10f Palette.textDim)
                      (Localization.resolve TranslationKey.CalendarMore [ "count", string hidden ])
                      [] ]

    let private monthGrid
        (gs: GameState)
        (state: State)
        (fixtureList: (Competition * MatchFixture) list)
        (dispatch: Msg -> unit)
        : Element =
        let anchor = state.Calendar.AnchorMonth |> Option.defaultValue gs.CurrentDate
        let first = DateTime(anchor.Year, anchor.Month, 1)
        let culture = culture ()
        let firstWeekday = culture.DateTimeFormat.FirstDayOfWeek
        let offset = (int first.DayOfWeek - int firstWeekday + 7) % 7
        let start = first.AddDays(float -offset)

        let weekdays =
            [ for index in 0..6 -> culture.DateTimeFormat.AbbreviatedDayNames[(int firstWeekday + index) % 7] ]

        let byDay (day: DateTime) =
            fixtureList
            |> List.filter (fun (_, fixture) -> fixture.ScheduledDate.Date = day.Date)

        vstack
            [ widthFill; gap 0f ]
            [ hstack
                  [ widthFill; gap 0f ]
                  [ for name in weekdays ->
                        label
                            (Palette.bodyBold 10.5f Palette.textDim)
                            (name.ToUpperInvariant())
                            [ flex 1f; textAlign TextAlign.Center; paddingBottom 6f ] ]
              for week in 0..5 do
                  hstack
                      [ widthFill; gap 0f ]
                      [ for index in 0..6 do
                            let day = start.AddDays(float (week * 7 + index))
                            monthCell gs state anchor.Month day (byDay day) dispatch ] ]

    let private monthBar (anchor: DateTime) (dispatch: Msg -> unit) : Element =
        hstack
            [ widthFill; gap 10f; align Align.Center ]
            [ Button.icon
                  (tr TranslationKey.CalendarPreviousMonth)
                  (UiIcons.glyph IconKind.ChevronLeft)
                  [ width 32f
                    height 32f
                    foreground Palette.textSub
                    onClick (fun () -> dispatch (CalendarMsg(CalendarMsg.MoveMonth -1))) ]
              label
                  (Palette.display 22f Palette.textMain)
                  (anchor.ToString("MMMM yyyy", culture ()).ToUpperInvariant())
                  []
              Button.icon
                  (tr TranslationKey.CalendarNextMonth)
                  (UiIcons.glyph IconKind.ChevronRight)
                  [ width 32f
                    height 32f
                    foreground Palette.textSub
                    onClick (fun () -> dispatch (CalendarMsg(CalendarMsg.MoveMonth 1))) ] ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            let rows = fixtures state gs

            let userFixtures =
                gs.Competitions
                |> Map.toList
                |> List.collect (fun (_, competition: Competition) ->
                    competition.Fixtures |> Map.toList |> List.map snd)
                |> List.filter (MatchFixture.involves gs.UserClubId)

            let nextDate =
                userFixtures
                |> List.filter MatchFixture.isPending
                |> List.sortBy _.ScheduledDate
                |> List.tryHead
                |> Option.map _.ScheduledDate

            let teams = teamChoices gs
            let competitions = userCompetitions gs
            let anchor = state.Calendar.AnchorMonth |> Option.defaultValue gs.CurrentDate

            let teamItems =
                [ tr TranslationKey.CalendarMyTeam; tr TranslationKey.CalendarAllTeams ]
                @ (teams |> List.map (fun clubId -> Formatters.clubName gs clubId))

            let competitionItems =
                tr TranslationKey.CalendarAllCompetitions :: (competitions |> List.map _.Name)

            let competitionIndex =
                match state.Calendar.CompetitionFilter with
                | None -> 0
                | Some id ->
                    match competitions |> List.tryFindIndex (fun competition -> competition.Id = id) with
                    | Some index -> index + 1
                    | None -> 0

            let setView view =
                dispatch (CalendarMsg(CalendarMsg.SetView view))

            let setDate filter =
                dispatch (CalendarMsg(CalendarMsg.SetDateFilter filter))

            let body =
                match state.Calendar.View with
                | MonthView ->
                    vstack
                        [ widthFill; gap 12f ]
                        [ monthBar anchor dispatch
                          Card.create
                              [ widthFill; overflow Overflow.Hidden ]
                              [ vstack [ widthFill; padding 10f ] [ monthGrid gs state rows dispatch ] ] ]
                | AgendaView ->
                    if rows.IsEmpty then
                        Card.create
                            [ widthFill ]
                            [ EmptyState.create
                                  (UiIcons.glyph IconKind.CalendarMonth)
                                  (tr TranslationKey.CalendarNoFixtures)
                                  (tr TranslationKey.CalendarNoFixturesSub)
                                  [] ]
                    else
                        let months =
                            rows
                            |> List.groupBy (fun (_, fixture) ->
                                fixture.ScheduledDate.Year, fixture.ScheduledDate.Month)

                        vstack
                            [ widthFill; gap 14f ]
                            [ for (year, month), items in months ->
                                  Card.create
                                      [ widthFill; overflow Overflow.Hidden ]
                                      [ hstack
                                            [ widthFill
                                              paddingHorizontal 16f
                                              height 40f
                                              align Align.Center
                                              background (fill Palette.bgElevated)
                                              borderBottom (stroke Palette.border) ]
                                            [ Label.overline
                                                  (DateTime(year, month, 1).ToString("MMMM yyyy", culture ()))
                                                  [ textColor _.Dim ] ]
                                        vstack
                                            [ widthFill ]
                                            [ for item in items -> agendaRow gs state nextDate item dispatch ] ] ]

            Ui.scrollPage
                [ PageHeader.create
                      (tr TranslationKey.CalendarTitle)
                      (Some(
                          Localization.resolve
                              TranslationKey.CalendarSummary
                              [ "season", string gs.Season; "count", string userFixtures.Length ]
                      ))
                      []
                      []
                  hstack
                      [ widthFill; gap 12f; align Align.End ]
                      [ hstack
                            [ gap 12f; wrap Wrap; align Align.Center; flex 1f ]
                            [ Button.toggle
                                  (state.Calendar.View = MonthView)
                                  (tr TranslationKey.CalendarViewMonth)
                                  [ onClick (fun () -> setView MonthView) ]
                              Button.toggle
                                  (state.Calendar.View = AgendaView)
                                  (tr TranslationKey.CalendarViewAgenda)
                                  [ onClick (fun () -> setView AgendaView) ]
                              label (Palette.body 12f Palette.textDim) "|" []
                              Button.toggle
                                  (state.Calendar.DateFilter = FutureCalendarDates)
                                  (tr TranslationKey.CalendarDateFuture)
                                  [ onClick (fun () -> setDate FutureCalendarDates) ]
                              Button.toggle
                                  (state.Calendar.DateFilter = PastCalendarDates)
                                  (tr TranslationKey.CalendarDatePast)
                                  [ onClick (fun () -> setDate PastCalendarDates) ]
                              Button.toggle
                                  (state.Calendar.DateFilter = AllCalendarDates)
                                  (tr TranslationKey.CalendarDateAll)
                                  [ onClick (fun () -> setDate AllCalendarDates) ] ]
                        hstack
                            [ gap 12f; shrink 0f ]
                            [ vstack
                                  [ gap 4f; width 260f ]
                                  [ label
                                        (Palette.bodyBold 10.5f Palette.textMuted)
                                        ((tr TranslationKey.CalendarTeam).ToUpperInvariant())
                                        []
                                    ComboBox.create
                                        (ComboBox.indexed teamItems)
                                        (Some(selectedTeamIndex state teams))
                                        ""
                                        [ widthFill; height 38f ]
                                        (fun index ->
                                            let filter =
                                                match index with
                                                | 0 -> MyTeam
                                                | 1 -> AllTeams
                                                | _ -> SelectedTeam teams[index - 2]

                                            dispatch (CalendarMsg(CalendarMsg.SetTeamFilter filter))) ]
                              vstack
                                  [ gap 4f; width 260f ]
                                  [ label
                                        (Palette.bodyBold 10.5f Palette.textMuted)
                                        ((tr TranslationKey.CalendarCompetition).ToUpperInvariant())
                                        []
                                    ComboBox.create
                                        (ComboBox.indexed competitionItems)
                                        (Some competitionIndex)
                                        ""
                                        [ widthFill; height 38f ]
                                        (fun index ->
                                            let filter = if index = 0 then None else Some competitions[index - 1].Id

                                            dispatch (CalendarMsg(CalendarMsg.SetCompetitionFilter filter))) ] ] ]
                  body ]
        | _ -> label (Palette.body 13f Palette.textSub) (tr TranslationKey.NoCareerLoaded) []
