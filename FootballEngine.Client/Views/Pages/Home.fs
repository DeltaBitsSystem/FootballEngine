namespace FootballEngine.Views

open System
open System.Globalization
open Fenix.Core
open Fenix.Controls
open Fenix.Dsl
open Fenix.Dsl.Props
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.Routing
open FootballEngine.Views.Ui
open Fenix.Icons

module Home =

    let private tr key = Localization.resolve key []

    /// Day names follow the language, so the career line reads like the rest of the page in either tongue.
    let private longDate = Formatters.dayDate

    let private signed (value: int) =
        if value >= 0 then $"+{value}" else $"{value}"

    let private rivalOf (gs: GameState) (fixture: MatchFixture) =
        if fixture.HomeClubId = gs.UserClubId then
            fixture.AwayClubId
        else
            fixture.HomeClubId

    let private teamLine (gs: GameState) (clubId: ClubId) =
        Ui.scarf (ClubIdentity.kitOf gs clubId) (Formatters.clubName gs clubId) 54f 32f []

    /// Link-style action in a panel header or footer; the label is uppercase like the other controls.
    let private linkLabel (text: string) (action: unit -> unit) : Element =
        Ui.label
            (Palette.bodyBold 11.5f Palette.accent)
            (text.ToUpperInvariant())
            [ cursor Fenix.Platform.Cursor.Hand; onClick action ]

    let private emptyLine (text: string) : Element =
        Ui.body 12.5f Palette.textMuted text [ paddingVertical 12f; paddingHorizontal 16f ]

    let private actionButton (labelText: string) (enabled: bool) (action: unit -> unit) : Element =
        if enabled then
            Button.secondary labelText [ onClick action ]
        else
            Button.secondary labelText [ disabledBecause (tr TranslationKey.DisabledTitle) ]

    let private esText (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private competitionOfFixture (gs: GameState) (fixtureId: MatchId) =
        gs.Competitions.Values
        |> Seq.tryFind (fun comp -> comp.Fixtures.ContainsKey fixtureId)

    /// Dynamic matchday stakes badges (rivalry/derby, title clash, six-pointer, knockout, continental night).
    let private matchStakesBadges (gs: GameState) (fixtureId: MatchId) (fixture: MatchFixture) : Element list =
        let rival = rivalOf gs fixture
        let rivalry = WorldEngineConfig.defaults.Rivalry
        let heat = GameState.rivalryHeat gs.UserClubId rival gs

        [ if heat >= rivalry.ClasicoHeat then
              yield Badge.color Palette.danger (esText "CLÁSICO" "DERBY") []
          elif heat >= rivalry.ClasicoHeat * 0.5 then
              yield Badge.color Palette.warning (esText "RIVALIDAD CALIENTE" "FIERCE RIVALRY") []
          match competitionOfFixture gs fixtureId with
          | Some comp ->
              match comp.Type with
              | InternationalCup _ ->
                  yield Badge.color Palette.accent (esText "NOCHE CONTINENTAL" "CONTINENTAL NIGHT") []
              | NationalCup _
              | NationsCup _ ->
                  match fixture.Round with
                  | Some Final -> yield Badge.color Palette.accent (esText "FINAL" "FINAL") []
                  | Some(KnockoutRound _) ->
                      yield Badge.color Palette.accentAlt (esText "ELIMINACIÓN DIRECTA" "KNOCKOUT TIE") []
                  | _ -> ()
              | NationalLeague(_, rules) ->
                  let ranked =
                      Competition.rankedStandings comp
                      |> List.mapi (fun idx (cid, _) -> cid, idx + 1)
                      |> Map.ofList

                  match Map.tryFind gs.UserClubId ranked, Map.tryFind rival ranked with
                  | Some myRank, Some rivalRank ->
                      let total = comp.ClubIds.Length

                      let relegationSlots =
                          rules.Relegation
                          |> List.sumBy (function
                              | AutomaticRelegation n
                              | PlayoffRelegation n -> n)

                      if myRank <= 4 && rivalRank <= 4 then
                          yield Badge.color Palette.accent (esText "DUELO POR LA PUNTA" "TITLE CLASH") []
                      elif
                          relegationSlots > 0
                          && myRank > total - relegationSlots - 3
                          && rivalRank > total - relegationSlots - 3
                      then
                          yield Badge.color Palette.danger (esText "DUELO POR EL DESCENSO" "SIX-POINTER") []
                  | _ -> ()
              | _ -> ()
          | None -> () ]

    /// Top goalscorer of `clubId` across this season's played matches, to spotlight the rival's main threat.
    let private topScorerOf (gs: GameState) (clubId: ClubId) : (PlayerId * string * int) option =
        let squadIds =
            gs.Clubs
            |> Map.tryFind clubId
            |> Option.map (fun c -> Set.ofList c.Squad)
            |> Option.defaultValue Set.empty

        if squadIds.IsEmpty then
            None
        else
            gs.Competitions.Values
            |> Seq.filter (fun comp -> comp.Season = gs.Season)
            |> Seq.collect (fun comp -> comp.Fixtures.Values)
            |> Seq.filter (fun f -> f.Played && MatchFixture.involves clubId f)
            |> Seq.collect _.Events
            |> Seq.choose (fun ev ->
                match ev.Data with
                | EventData.Goal(_, Some scorer, _, _) when squadIds.Contains scorer -> Some scorer
                | _ -> None)
            |> Seq.countBy id
            |> Seq.sortByDescending snd
            |> Seq.tryHead
            |> Option.bind (fun (pid, goals) ->
                gs.Players |> Map.tryFind pid |> Option.map (fun p -> pid, p.Name, goals))

    /// The match-day hero: the next fixture as a scoreboard line, the lineup status, the actions the day allows and
    /// the rival's read of the user beside them.
    let private careerJourney (state: State) (gs: GameState) (dispatch: Msg -> unit) : Element =
        let next = GameState.getUserNextFixture gs

        let headline: Element list =
            match next with
            | Some(fixtureId, fixture) ->
                let isToday = fixture.ScheduledDate.Date = gs.CurrentDate.Date
                let isHome = fixture.HomeClubId = gs.UserClubId
                let rival = rivalOf gs fixture
                let stakes = matchStakesBadges gs fixtureId fixture
                let compName = competitionOfFixture gs fixtureId |> Option.map _.Name

                let myForm =
                    gs.Clubs
                    |> Map.tryFind gs.UserClubId
                    |> Option.map (fun c -> c.RecentResults |> List.truncate 5)
                    |> Option.defaultValue []

                let rivalForm =
                    gs.Clubs
                    |> Map.tryFind rival
                    |> Option.map (fun c -> c.RecentResults |> List.truncate 5)
                    |> Option.defaultValue []

                [ hstack
                      [ gap 8f; wrap Wrap; align Align.Center ]
                      [ if isToday then
                            Badge.create Tone.Accent ((tr TranslationKey.MatchdayBadge).ToUpperInvariant()) []
                        else
                            Badge.create
                                Tone.Neutral
                                ((Localization.resolve
                                    TranslationKey.NextMatchBadge
                                    [ "date", longDate fixture.ScheduledDate ])
                                    .ToUpperInvariant())
                                []
                        yield! stakes ]
                  // One club under the other: side by side, two long names never fit beside the rival coach.
                  vstack [ gap 10f; widthFill ] [ teamLine gs fixture.HomeClubId; teamLine gs fixture.AwayClubId ]
                  Ui.body
                      14f
                      Palette.textMuted
                      ($"{longDate fixture.ScheduledDate} · "
                       + tr (
                           if isHome then
                               TranslationKey.VenueHome
                           else
                               TranslationKey.VenueAway
                       )
                       + (compName |> Option.map (fun n -> $" · {n}") |> Option.defaultValue ""))
                      []
                  if not myForm.IsEmpty || not rivalForm.IsEmpty then
                      hstack
                          [ gap 16f; wrap Wrap; align Align.Center ]
                          [ if not myForm.IsEmpty then
                                yield
                                    hstack
                                        [ gap 5f; align Align.Center ]
                                        [ yield
                                              Ui.label
                                                  (Palette.bodyBold 11f Palette.textMuted)
                                                  (esText "TU RACHA" "YOUR FORM")
                                                  []
                                          for outcome in myForm do
                                              yield Ui.resultChip outcome 20f ]
                            if not rivalForm.IsEmpty then
                                yield
                                    hstack
                                        [ gap 5f; align Align.Center ]
                                        [ yield
                                              Ui.label
                                                  (Palette.bodyBold 11f Palette.textMuted)
                                                  (esText "RIVAL" "RIVAL")
                                                  []
                                          for outcome in rivalForm do
                                              yield Ui.resultChip outcome 20f ]
                            match topScorerOf gs rival with
                            | Some(pid, name, goals) when goals >= 2 ->
                                yield
                                    hstack
                                        [ gap 6f; align Align.Center ]
                                        [ Ui.label
                                              (Palette.bodyBold 11f Palette.warning)
                                              (esText "PELIGRO:" "THREAT:")
                                              []
                                          Ui.playerLink
                                              $"{name} ({goals}G)"
                                              pid
                                              (Palette.bodyBold 12f Palette.textMain)
                                              dispatch
                                              [] ]
                            | _ -> () ] ]
            | None -> [ Ui.body 18f Palette.textMain (tr TranslationKey.NoScheduledFixture) [] ]

        let lineup = LineupStatus.lines gs

        let actions: Element =
            hstack
                [ gap 10f; wrap Wrap ]
                [ match NationalSquad.managed gs with
                  | Some(team, _) when team.Squad.IsEmpty ->
                      actionButton (tr TranslationKey.NationalSquad) true (fun () ->
                          dispatch (Navigate Route.NationalSquad))
                  | _ ->
                      actionButton (tr TranslationKey.ReviewLineup) (not state.IsProcessing) (fun () ->
                          dispatch (Navigate(Route.Tactics TacticsRoute.Overview)))
                  if state.AdvanceTarget.IsSome then
                      actionButton (tr TranslationKey.StopAfterDay) true (fun () -> dispatch (SimMsg CancelAdvance))
                  match CareerFlow.lastResult gs with
                  | Some(id, _) ->
                      actionButton (tr TranslationKey.OpenLastResult) true (fun () ->
                          dispatch (Navigate(Route.Match(id, MatchPhase.Postmatch))))
                  | None -> () ]

        let hint =
            tr (
                if state.Match.PendingResult.IsSome then
                    TranslationKey.ResultAwaitingConfirmation
                elif state.Match.RuntimeId.IsSome then
                    TranslationKey.MatchSessionHint
                elif (CareerFlow.todayFixture gs).IsSome then
                    TranslationKey.PreparationHint
                else
                    TranslationKey.AdvanceNextEventHint
            )

        hstack
            [ widthFill
              background (fill Palette.bgCard)
              border (stroke Palette.borderLight)
              cornerRadius 10f
              overflow Overflow.Hidden ]
            [ hstack
                  [ widthFill; padding 22f; gap 24f; align Align.Start ]
                  [ vstack
                        [ flex 1f; gap 14f ]
                        [ yield! headline
                          yield! lineup
                          actions
                          Ui.body 12.5f Palette.textDim hint [] ]
                    match RivalCard.forNextMatch state gs dispatch with
                    | Some card -> vstack [ flex 1f ] [ card ]
                    | None -> () ] ]

    // Three matters are what a glance holds; the rest are one click away in the inbox.
    let private mattersShown = 3

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private stakesColor (stakes: Stakes) =
        match stakes with
        | Stakes.Everything -> Palette.danger
        | Stakes.APlayer -> Palette.hot
        | Stakes.HisWord -> Palette.warning
        | Stakes.AChance -> Palette.accentAlt

    let private dueText (today: DateTime) (due: DateTime) =
        match (due.Date - today.Date).Days with
        | days when days <= 0 -> es' "Hoy" "Today"
        | 1 -> es' "Hasta mañana" "Until tomorrow"
        | days when days <= 60 -> es' $"En {days} días" $"In {days} days"
        | days -> es' $"En {days / 30} meses" $"In {days / 30} months"

    /// What needs the manager today, worst to leave first, each with its last day, what happens if he leaves it and the
    /// one click that deals with it. What only informs him is counted below.
    let private todayPanel (gs: GameState) (dispatch: Msg -> unit) : Element =
        let matters = Agenda.today gs (CareerFlow.lineupReadiness gs).IsReady
        let shown = matters |> List.truncate mattersShown

        let row (matter: Matter) : Element =
            let color = stakesColor matter.Stakes

            hstack
                [ widthFill
                  gap 14f
                  paddingVertical 10f
                  align Align.Center
                  borderBottom (stroke Palette.border) ]
                [ match matter.Due with
                  | Some due -> Ui.calendarLeaf (due.ToString("MMM", Localization.culture ())) (string due.Day) color
                  | None ->
                      hstack
                          [ width 46f
                            height 46f
                            shrink 0f
                            cornerRadius 6f
                            align Align.Center
                            justify Justify.Center
                            background (fill Palette.bgElevated) ]
                          [ UiIcons.draw IconKind.Mail 20f color ]
                  vstack
                      [ gap 3f; flex 1f; minWidth 0f ]
                      [ Ui.bold 15f Palette.textMain matter.Title [ widthFill; textMaxLines 1 ]
                        Ui.body 12.5f Palette.textMuted matter.Otherwise [ widthFill; textWrap true ] ]
                  match matter.Due with
                  | Some due -> Badge.color color (dueText gs.CurrentDate due) [ shrink 0f ]
                  | None -> ()
                  Button.secondary
                      matter.Act
                      [ width 150f
                        shrink 0f
                        onClick (fun () ->
                            matter.Message |> Option.iter (fun id -> dispatch (InboxMsg(SelectMessage id)))

                            dispatch (Navigate matter.Page)) ] ]

        let unsettled =
            GameState.getUserSquad gs
            |> List.filter (fun player -> player.Mood.Unrest.IsSome || player.Mood.TransferListed)

        let unread =
            gs.Inbox
            |> List.filter (fun m -> not m.IsRead && not m.RequiresAction)
            |> List.length

        let aside: Element list =
            [ if matters.Length > shown.Length then
                  let more = matters.Length - shown.Length

                  linkLabel (es' $"Ver {more} más" $"See {more} more") (fun () ->
                      dispatch (InboxMsg(SetRequiresActionOnly true))
                      dispatch (Navigate(Route.Inbox(InboxRoute None))))
              if unread > 0 then
                  linkLabel (es' $"Mensajes nuevos: {unread}" $"New messages: {unread}") (fun () ->
                      dispatch (InboxMsg(SetRequiresActionOnly false))
                      dispatch (Navigate(Route.Inbox(InboxRoute None))))
              match unsettled with
              | first :: _ ->
                  linkLabel
                      (es' $"Jugadores descontentos: {unsettled.Length}" $"Unhappy players: {unsettled.Length}")
                      (fun () -> dispatch (Navigate(Route.Squad(SquadRoute.Detail first.Id))))
              | [] -> () ]

        Panel.withHeader
            (Panel.header (Some(UiIcons.glyph IconKind.Mail)) (es' "Lo que te necesita hoy" "What needs you today") [])
            []
            [ (vstack
                  [ widthFill; paddingHorizontal 18f; paddingBottom 12f ]
                  [ if shown.IsEmpty then
                        Ui.body
                            14f
                            Palette.textSub
                            (es'
                                "Hoy nadie espera nada de vos. Podés avanzar tranquilo: el juego frena si aparece algo."
                                "Nobody is waiting for you today. You can move on: the game stops if something comes up.")
                            [ paddingVertical 12f; textWrap true; widthFill ]
                    yield! shown |> List.map row
                    if not aside.IsEmpty then
                        hstack [ widthFill; gap 22f; paddingTop 12f; wrap Wrap ] aside ]) ]

    /// The day's headlines from the wider world, so a quiet inbox never means a quiet game.
    let private worldPanel (gs: GameState) (dispatch: Msg -> unit) : Element =
        let goNews () = dispatch (Navigate Route.News)
        let top = FootballEngine.Pages.News.topItems 3 gs.News

        let row (item: NewsItem) : Element =
            let headline, _ = NewsText.render gs item

            let clubId =
                match item.Clubs with
                | clubId :: _ -> clubId
                | [] -> gs.UserClubId

            let style =
                if item.Importance >= NewsImportance.Major then
                    Palette.bodyBold 15f Palette.textMain
                else
                    Palette.body 15f Palette.textMain

            hstack
                [ widthFill
                  gap 12f
                  paddingVertical 6f
                  align Align.Center
                  cursor Fenix.Platform.Cursor.Hand
                  onClick goNews ]
                [ Ui.crest (ClubIdentity.kitOf gs clubId) 28f
                  Ui.label style headline [ flex 1f; textWrap true ] ]

        let seeAll = linkLabel (tr TranslationKey.WorldAroundSeeAll) goNews

        Panel.withHeader
            (Panel.header (Some(UiIcons.glyph IconKind.Speakerphone)) (tr TranslationKey.WorldAroundTitle) [ seeAll ])
            []
            [ (vstack
                  [ widthFill; gap 4f; paddingHorizontal 18f; paddingBottom 12f ]
                  [ if top.IsEmpty then
                        Ui.body 13f Palette.textMuted (tr TranslationKey.WorldAroundQuiet) [ paddingVertical 8f ]
                    yield! top |> List.map row ]) ]

    /// The four figures a manager checks first: cash, league place, recent form and the mood of the dressing room.
    let private summaryBar (gs: GameState) (pos: int option) (total: int option) (standing: LeagueStanding option) =
        let userTeam = gs.Clubs[gs.UserClubId]

        let position =
            match pos, total with
            | Some p, Some t -> $"{p} / {t}"
            | _ -> "—"

        let positionSub =
            match standing with
            | Some s ->
                Localization.resolve
                    TranslationKey.HomeStatPositionSub
                    [ "points", string s.Points; "gd", signed (s.GoalsFor - s.GoalsAgainst) ]
            | None -> ""

        let form =
            match standing with
            | Some s ->
                Localization.resolve
                    TranslationKey.HomeStatFormRecord
                    [ "won", string s.Won; "drawn", string s.Drawn; "lost", string s.Lost ]
            | None -> "—"

        let formSub =
            match standing with
            | Some s -> Localization.resolve TranslationKey.HomeStatPlayed [ "played", string s.Played ]
            | None -> ""

        let moraleSub =
            if userTeam.Morale > 70 then tr TranslationKey.MoraleHigh
            elif userTeam.Morale > 45 then tr TranslationKey.MoraleOkay
            else tr TranslationKey.MoraleLow

        Ui.cards
            180f
            [ Stat.tile
                  { Stat.spec (tr TranslationKey.StatCash) $"€{int (userTeam.Finance.Cash / 1_000_000m<eur>)}M" with
                      Icon = Some(UiIcons.glyph IconKind.BuildingBank)
                      Detail =
                          (if (tr TranslationKey.StatCashSub) <> "" then
                               Some(tr TranslationKey.StatCashSub)
                           else
                               None)
                      ValueSize = Some 26f }
                  []
              Stat.tile
                  { Stat.spec (tr TranslationKey.StatPosition) position with
                      Icon = Some(UiIcons.glyph IconKind.Trophy)
                      Detail = (if positionSub <> "" then Some positionSub else None)
                      ValueSize = Some 26f }
                  []
              Stat.tile
                  { Stat.spec (tr TranslationKey.StatForm) form with
                      Icon = Some(UiIcons.glyph IconKind.BallFootball)
                      Detail = (if formSub <> "" then Some formSub else None)
                      ValueSize = Some 26f }
                  []
              Stat.tile
                  { Stat.spec (tr TranslationKey.StatMorale) $"{userTeam.Morale}%%" with
                      Icon = Some(UiIcons.glyph IconKind.MoodSmile)
                      Detail = (if moraleSub <> "" then Some moraleSub else None)
                      ValueSize = Some 26f }
                  [] ]

    /// What a national coach checks first: he has no money and no league, but a federation, a run and a people behind him.
    let private nationalBar (team: Club) =
        let count outcome =
            team.RecentResults |> List.filter ((=) outcome) |> List.length |> string

        let form =
            if team.RecentResults.IsEmpty then
                "—"
            else
                Localization.resolve
                    TranslationKey.HomeStatFormRecord
                    [ "won", count MatchOutcomeTag.Won
                      "drawn", count MatchOutcomeTag.Drawn
                      "lost", count MatchOutcomeTag.Lost ]

        let tile title value icon =
            Stat.tile
                { Stat.spec title value with
                    Icon = Some(UiIcons.glyph icon)
                    ValueSize = Some 26f }
                []

        Ui.cards
            180f
            [ tile (tr TranslationKey.BoardConfidenceTitle) $"{team.BoardConfidence}%%" IconKind.Briefcase
              tile (tr TranslationKey.StatForm) form IconKind.BallFootball
              tile (tr TranslationKey.BoardFansTitle) $"{team.FansMood}%%" IconKind.MoodSmile ]

    /// The league's standings, with the user's row marked and the position badges coloured by what they mean.
    type private TableRow =
        { RowPlace: int
          RowClubId: ClubId
          RowClub: string
          RowPoints: int
          RowRecord: string
          RowGoalDiff: int
          RowZone: TableZone
          RowIsUser: bool }

    let private tableRows (gs: GameState) (leagueId: CompetitionId) : TableRow list =
        match gs.Competitions.TryFind leagueId with
        | None -> []
        | Some league ->
            Competition.rankedStandings league
            |> List.indexed
            |> List.map (fun (index, (clubId, standing)) ->
                let club = gs.Clubs[clubId]

                { RowPlace = index + 1
                  RowClubId = clubId
                  RowClub = club.Name
                  RowPoints = standing.Points
                  RowRecord = $"{standing.Won}-{standing.Drawn}-{standing.Lost}"
                  RowGoalDiff = standing.GoalsFor - standing.GoalsAgainst
                  RowZone = Competition.zoneAt league (index + 1)
                  RowIsUser = club.Id = gs.UserClubId })

    let private standingsPanel (gs: GameState) (leagueId: CompetitionId) (dispatch: Msg -> unit) : Element =
        let rows = tableRows gs leagueId

        let headerCell (text: string) (cellWidth: float32) (alignment: TextAlign) : Element =
            Ui.label
                (Palette.bodyBold 9.5f Palette.textDim)
                (text.ToUpperInvariant())
                [ width cellWidth; textAlign alignment ]

        let header =
            hstack
                [ widthFill
                  height 30f
                  paddingLeft 10f
                  paddingRight 18f
                  gap 8f
                  align Align.Center
                  background (fill Palette.bgElevated)
                  borderBottom (stroke Palette.border) ]
                [ headerCell "#" 24f TextAlign.Center
                  Ui.label
                      (Palette.bodyBold 9.5f Palette.textDim)
                      ((tr TranslationKey.TableClub).ToUpperInvariant())
                      [ flex 1f; textAlign TextAlign.Left ]
                  headerCell (tr TranslationKey.TableRecord) 64f TextAlign.Center
                  headerCell (tr TranslationKey.HomeTableGoalDiff) 44f TextAlign.Center
                  headerCell (tr TranslationKey.TablePoints) 44f TextAlign.Right ]

        let row (table: TableRow) : Element =
            let badgeColor, badgeText =
                if table.RowIsUser then
                    Palette.accent, Palette.bgSidebar
                else
                    match table.RowZone with
                    | TableZone.Promotion -> Palette.accentAlt, Palette.onAccent
                    | TableZone.Relegation -> Palette.danger, Palette.onAccent
                    | TableZone.Playoff -> Palette.warning, Palette.bgSidebar
                    | TableZone.Middle -> Palette.bgElevated, Palette.textMuted

            hstack
                [ widthFill
                  height 32f
                  paddingLeft 10f
                  paddingRight 18f
                  gap 8f
                  align Align.Center
                  background (
                      fill (
                          if table.RowIsUser then
                              Palette.accent.WithOpacity 0.08f
                          else
                              Color.Transparent
                      )
                  )
                  borderBottom (stroke Palette.border) ]
                [ hstack
                      [ width 24f
                        height 20f
                        cornerRadius 4f
                        background (fill badgeColor)
                        align Align.Center
                        justify Justify.Center ]
                      [ Ui.label (Palette.bodyBold 10f badgeText) (string table.RowPlace) [ textAlign TextAlign.Center ] ]
                  Ui.clubLink
                      table.RowClub
                      table.RowClubId
                      (if table.RowIsUser then
                           Palette.bodyBold 12f Palette.textMain
                       else
                           Palette.body 12f Palette.textSub)
                      dispatch
                      [ flex 1f ]
                  Ui.label
                      (Palette.body 11f Palette.textMuted)
                      table.RowRecord
                      [ width 64f; textAlign TextAlign.Center ]
                  Ui.label
                      (Palette.body 11f Palette.textMuted)
                      (signed table.RowGoalDiff)
                      [ width 44f; textAlign TextAlign.Center ]
                  Ui.label
                      (Palette.display 13f (if table.RowIsUser then Palette.accent else Palette.textMain))
                      (string table.RowPoints)
                      [ width 44f; textAlign TextAlign.Right ] ]

        let body: Element =
            if rows.IsEmpty then
                emptyLine (tr TranslationKey.NoStandings)
            else
                ScrollContainer.create
                    [ widthFill; maxHeight 420f ]
                    [ vstack [ widthFill ] [ for table in rows -> row table ] ]

        Panel.withHeader
            (Panel.header (Some(UiIcons.glyph IconKind.Trophy)) (tr TranslationKey.StatPosition) [])
            []
            [ (vstack [ widthFill ] [ header; body ]) ]

    /// What the selected league plays, read from the plans its sides fielded, with where it stands among all leagues
    /// on each dial: "the league that presses most" is a measurement, not a label from the data.
    let private leagueProfilePanel (gs: GameState) (leagueId: CompetitionId) : Element =
        let leagues = LeagueProfile.rank (fun _ -> 0.0) gs

        let line (text: string) (color: Color) : Element =
            Ui.body 12f color text [ textWrap true; widthFill ]

        let body: Element =
            match leagues |> List.tryFind (fun (competition, _) -> competition.Id = leagueId) with
            | None -> line (tr TranslationKey.LeagueProfileEmpty) Palette.textMuted
            | Some(_, profile) ->
                let sides = profile.Matches * 2

                let rankOn (measure: LeagueProfile -> float) =
                    let position =
                        leagues
                        |> List.sortByDescending (snd >> measure)
                        |> List.findIndex (fun (competition, _) -> competition.Id = leagueId)

                    Localization.resolve
                        TranslationKey.LeagueProfileRank
                        [ "rank", string (position + 1); "count", string leagues.Length ]

                let dial (instruction: Instruction) (measure: LeagueProfile -> float) : Element =
                    hstack
                        [ widthFill; gap 8f; align Align.Center ]
                        [ Ui.body
                              12f
                              Palette.textSub
                              (Localization.resolve
                                  TranslationKey.LeagueProfileDial
                                  [ "dial", Localization.resolve (TacticsText.instruction instruction) []
                                    "value", (measure profile).ToString("0.0")
                                    "max", string TacticalInstructions.MaxLevel ])
                              [ flex 1f ]
                          Ui.body 11f Palette.textMuted (rankOn measure) [] ]

                let percent (share: float) = (share * 100.0).ToString("0")

                vstack
                    [ widthFill; gap 6f ]
                    [ for record in profile.Philosophies do
                          hstack
                              [ widthFill; gap 8f; align Align.Center ]
                              [ Ui.bold
                                    12.5f
                                    Palette.textMain
                                    (Localization.resolve (TacticsText.philosophy record.Philosophy) [])
                                    [ flex 1f ]
                                Ui.body
                                    11f
                                    Palette.textMuted
                                    (Localization.resolve
                                        TranslationKey.LeagueProfileFielded
                                        [ "sides", string record.Fielded
                                          "total", string sides
                                          "points", (LeagueProfile.pointsPerMatch record).ToString("0.00") ])
                                    [] ]
                      dial Instruction.PressingIntensity (fun profile -> profile.Pressing)
                      dial Instruction.DefensiveLine (fun profile -> profile.DefensiveLine)
                      dial Instruction.Directness (fun profile -> profile.Directness)
                      dial Instruction.Tempo (fun profile -> profile.Tempo)
                      dial Instruction.Width (fun profile -> profile.Width)
                      line
                          (Localization.resolve
                              TranslationKey.LeagueProfileManMarking
                              [ "share", percent profile.ManMarking ])
                          Palette.textSub
                      line
                          (Localization.resolve
                              TranslationKey.LeagueProfileFreeMovement
                              [ "share", percent profile.FreeMovement ])
                          Palette.textSub
                      line
                          (Localization.resolve TranslationKey.LeagueProfileBasis [ "matches", string profile.Matches ])
                          Palette.textDim ]

        Panel.withHeader
            (Panel.header (Some(UiIcons.glyph IconKind.SoccerField)) (tr TranslationKey.LeagueProfileTitle) [])
            []
            [ (vstack [ widthFill; padding 14f ] [ body ]) ]

    type private RecentResult =
        { HomeName: string
          AwayName: string
          HomeScore: int
          AwayScore: int
          UserWon: bool option }

    let private recentResults (gs: GameState) (count: int) : RecentResult list =
        gs.Competitions
        |> Map.toSeq
        |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
        |> Seq.filter (fun (_, fixture) -> MatchFixture.isPlayed fixture && MatchFixture.involves gs.UserClubId fixture)
        |> Seq.sortByDescending (fun (_, fixture) -> fixture.ScheduledDate)
        |> Seq.truncate count
        |> Seq.choose (fun (_, fixture) ->
            match fixture.HomeScore, fixture.AwayScore with
            | Some homeScore, Some awayScore ->
                let isHome = fixture.HomeClubId = gs.UserClubId

                let userWon =
                    if isHome then
                        if homeScore > awayScore then Some true
                        elif homeScore < awayScore then Some false
                        else None
                    elif awayScore > homeScore then
                        Some true
                    elif awayScore < homeScore then
                        Some false
                    else
                        None

                Some
                    { HomeName = Formatters.clubName gs fixture.HomeClubId
                      AwayName = Formatters.clubName gs fixture.AwayClubId
                      HomeScore = homeScore
                      AwayScore = awayScore
                      UserWon = userWon }
            | _ -> None)
        |> Seq.toList

    let private recentResultsPanel (results: RecentResult list) : Element =
        let row (result: RecentResult) : Element =
            let resultColor =
                match result.UserWon with
                | Some true -> Palette.success
                | Some false -> Palette.danger
                | None -> Palette.warning

            hstack
                [ widthFill
                  gap 10f
                  paddingHorizontal 14f
                  paddingVertical 9f
                  align Align.Center
                  borderBottom (stroke Palette.border) ]
                [ Ui.bold 12f Palette.textMain result.HomeName [ flex 1f; textAlign TextAlign.Right; textMaxLines 1 ]
                  hstack
                      [ background (fill (resultColor.WithOpacity 0.13f))
                        border (stroke (resultColor.WithOpacity 0.33f))
                        cornerRadius 6f
                        paddingHorizontal 10f
                        paddingVertical 3f
                        align Align.Center ]
                      [ Ui.label (Palette.display 14f resultColor) $"{result.HomeScore} - {result.AwayScore}" [] ]
                  Ui.bold 12f Palette.textMain result.AwayName [ flex 1f; textMaxLines 1 ] ]

        Panel.withHeader
            (Panel.header (Some(UiIcons.glyph IconKind.BallFootball)) (tr TranslationKey.RecentResults) [])
            []
            [ (vstack
                  [ widthFill ]
                  (if results.IsEmpty then
                       [ emptyLine (tr TranslationKey.NoResultsYet) ]
                   else
                       results |> List.map row)) ]

    let private upcomingFixtures (gs: GameState) (count: int) : (MatchId * MatchFixture) list =
        gs.Competitions
        |> Map.toSeq
        |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
        |> Seq.filter (fun (_, fixture) ->
            MatchFixture.isPending fixture && MatchFixture.involves gs.UserClubId fixture)
        |> Seq.sortBy (fun (_, fixture) -> fixture.ScheduledDate)
        |> Seq.truncate count
        |> Seq.toList

    let private upcomingPanel (gs: GameState) (fixtures: (MatchId * MatchFixture) list) : Element =
        let row (_, fixture: MatchFixture) : Element =
            let isHome = fixture.HomeClubId = gs.UserClubId
            let rival = Formatters.clubName gs (rivalOf gs fixture)
            let locationColor = if isHome then Palette.accentAlt else Palette.warning

            let locationTag =
                tr (
                    if isHome then
                        TranslationKey.HomeTag
                    else
                        TranslationKey.AwayTag
                )

            hstack
                [ widthFill
                  gap 10f
                  paddingHorizontal 14f
                  paddingVertical 10f
                  align Align.Center
                  borderBottom (stroke Palette.border) ]
                [ hstack
                      [ background (fill (locationColor.WithOpacity 0.13f))
                        border (stroke (locationColor.WithOpacity 0.33f))
                        cornerRadius 4f
                        paddingHorizontal 6f
                        paddingVertical 2f ]
                      [ Ui.label (Palette.bodyBold 9.5f locationColor) locationTag [] ]
                  Ui.body 12.5f Palette.textMain rival [ flex 1f; textMaxLines 1 ]
                  Ui.body 11f Palette.textMuted (Formatters.shortDate fixture.ScheduledDate) [] ]

        Panel.withHeader
            (Panel.header (Some(UiIcons.glyph IconKind.CalendarMonth)) (tr TranslationKey.UpcomingFixtures) [])
            []
            [ (vstack
                  [ widthFill ]
                  (if fixtures.IsEmpty then
                       [ emptyLine (tr TranslationKey.NoUpcomingFixtures) ]
                   else
                       fixtures |> List.map row)) ]

    /// Every competition the user can read, grouped the way the picker shows them.
    let private competitionGroups (gs: GameState) : (string * IconKind * (CompetitionId * string) list) list =
        let all =
            gs.Competitions
            |> Map.toList
            |> List.map (fun (id, competition) -> id, competition.Name, competition.Type)
            |> List.sortBy (fun (_, name, _) -> name)

        let leagues =
            all
            |> List.choose (fun (id, name, kind) ->
                match kind with
                | NationalLeague _ -> Some(id, name)
                | _ -> None)

        let cups =
            all
            |> List.choose (fun (id, name, kind) ->
                match kind with
                | NationalCup _ -> Some(id, name)
                | _ -> None)

        let international =
            all
            |> List.choose (fun (id, name, kind) ->
                match kind with
                | InternationalCup _ -> Some(id, name)
                | _ -> None)

        [ if not leagues.IsEmpty then
              ((tr TranslationKey.HomeLeagues).ToUpperInvariant(), IconKind.Trophy, leagues)
          if not cups.IsEmpty then
              ((tr TranslationKey.HomeCups).ToUpperInvariant(), IconKind.BuildingStadium, cups)
          if not international.IsEmpty then
              ((tr TranslationKey.HomeInternational).ToUpperInvariant(), IconKind.Trophy, international) ]

    let private competitionPicker
        (groups: (string * IconKind * (CompetitionId * string) list) list)
        (selected: CompetitionId)
        (dispatch: Msg -> unit)
        : Element =
        vstack
            [ widthFill
              background (fill Palette.bgCard)
              border (stroke Palette.border)
              cornerRadius 10f
              overflow Overflow.Hidden ]
            [ for groupLabel, icon, items in groups do
                  hstack
                      [ widthFill
                        gap 6f
                        paddingHorizontal 14f
                        paddingVertical 9f
                        align Align.Center
                        background (fill Palette.bgElevated)
                        borderBottom (stroke Palette.border) ]
                      [ UiIcons.draw icon 13f Palette.textDim
                        Label.overline groupLabel [ textColor _.Dim ] ]

                  for competitionId, name in items do
                      let isActive = selected = competitionId

                      hstack
                          [ widthFill
                            height 34f
                            gap 0f
                            align Align.Center
                            background (
                                fill (
                                    if isActive then
                                        Palette.accent.WithOpacity 0.12f
                                    else
                                        Color.Transparent
                                )
                            )
                            cursor Fenix.Platform.Cursor.Hand
                            onClick (fun () -> dispatch (ChangeLeague competitionId)) ]
                          [ Ui.label
                                (if isActive then
                                     Palette.bodyBold 12f Palette.accent
                                 else
                                     Palette.body 12f Palette.textSub)
                                name
                                [ paddingLeft 11f; textMaxLines 1 ] ] ]

    let private notificationRow (dispatch: Msg -> unit) (note: Notification) : Element =
        let color =
            match note.Icon with
            | IconKind.TrophyFilled
            | IconKind.CircleCheck -> Palette.accent
            | IconKind.CircleArrowUp -> Palette.success
            | IconKind.CircleArrowDown
            | IconKind.AlertCircle -> Palette.danger
            | IconKind.Flag2 -> Palette.warning
            | _ -> Palette.textMuted

        hstack
            [ widthFill
              gap 10f
              paddingHorizontal 14f
              paddingVertical 10f
              align Align.Start
              background (fill (color.WithOpacity 0.04f))
              borderBottom (stroke Palette.border) ]
            [ UiIcons.draw note.Icon 16f color
              vstack
                  [ flex 1f; gap 2f ]
                  [ Ui.bold 12f Palette.textMain note.Title [ textWrap true ]
                    if note.Body <> "" then
                        Ui.body 11f Palette.textMuted note.Body [ textWrap true ] ]
              hstack
                  [ paddingHorizontal 4f
                    paddingVertical 2f
                    cursor Fenix.Platform.Cursor.Hand
                    tooltip (tr TranslationKey.HomeDismissNotification)
                    onClick (fun () -> dispatch (NotificationMsg(DismissNotification note.Id))) ]
                  [ UiIcons.draw IconKind.X 11f Palette.textMuted ] ]

    let private notificationsPanel (state: State) (dispatch: Msg -> unit) : Element =
        let notes = state.Notifications

        let trailing: Element list =
            [ Badge.count notes.Length []
              linkLabel (tr TranslationKey.ClearAll) (fun () -> dispatch (NotificationMsg DismissAll)) ]

        let body: Element =
            ScrollContainer.create
                [ widthFill; maxHeight 260f ]
                [ vstack [ widthFill ] [ for note in notes -> notificationRow dispatch note ] ]

        Panel.withHeader
            (Panel.header (Some(UiIcons.glyph IconKind.InfoCircle)) (tr TranslationKey.Notifications) trailing)
            []
            [ (vstack [ widthFill ] [ body ]) ]

    /// The league corner: picker, the selected league's table and how that league plays, side by side.
    let private leagueSection (state: State) (gs: GameState) (dispatch: Msg -> unit) : Element =
        hstack
            [ widthFill; gap Ui.gutter; align Align.Start ]
            [ vstack
                  [ width 190f; shrink 0f ]
                  [ competitionPicker (competitionGroups gs) state.SelectedLeagueId dispatch ]
              vstack [ flex 1.4f ] [ standingsPanel gs state.SelectedLeagueId dispatch ]
              vstack [ flex 1f ] [ leagueProfilePanel gs state.SelectedLeagueId ] ]

    let private userStanding (gs: GameState) (leagueId: CompetitionId) =
        gs.Competitions.TryFind leagueId
        |> Option.bind (fun competition ->
            let sorted = Competition.rankedStandings competition |> List.indexed

            sorted
            |> List.tryFind (fun (_, (clubId, _)) -> clubId = gs.UserClubId)
            |> Option.map (fun (index, (_, standing)) -> index + 1, sorted.Length, standing))

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            let pos, total, standing =
                match userStanding gs state.SelectedLeagueId with
                | Some(p, t, s) -> Some p, Some t, Some s
                | None -> None, None, None

            Ui.scrollPage
                [ yield! DeadlineDay.card state gs dispatch |> Option.toList
                  careerJourney state gs dispatch
                  todayPanel gs dispatch
                  match NationalSquad.managed gs with
                  | Some(team, _) -> nationalBar team
                  | None -> summaryBar gs pos total standing
                  Ui.columns
                      460f
                      [ [ upcomingPanel gs (upcomingFixtures gs 5)
                          recentResultsPanel (recentResults gs 5) ]
                        [ yield! PeopleCards.promises gs dispatch |> Option.toList
                          worldPanel gs dispatch
                          if not state.Notifications.IsEmpty then
                              notificationsPanel state dispatch ] ]
                  leagueSection state gs dispatch ]
        | _ -> vstack [] []
