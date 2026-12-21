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

    let private isSpanish () = Localization.active () = Locale.Es

    /// Day names follow the language, so the career line reads like the rest of the page in either tongue.
    let private longDate = Formatters.dayDate

    let private signed (value: int) =
        if value >= 0 then $"+{value}" else $"{value}"

    let private rivalOf (gs: GameState) (fixture: MatchFixture) =
        if fixture.HomeClubId = gs.UserClubId then
            fixture.AwayClubId
        else
            fixture.HomeClubId

    let private teamLine (gs: GameState) (clubId: ClubId) (color: Color) =
        hstack
            [ gap 12f; align Align.Center ]
            [ Ui.crest (ClubIdentity.kitOf gs clubId) 38f
              Label.title (Formatters.clubName gs clubId) ([ fontSize 34f; foreground color ] @ [ textMaxLines 1 ]) ]

    /// Link-style action in a panel header or footer; the label is uppercase like the other controls.
    let private linkLabel (text: string) (action: unit -> unit) : Element =
        Ui.label
            (Palette.bodyBold 11.5f Palette.accent)
            (text.ToUpperInvariant())
            [ cursor Fenix.Platform.Cursor.Hand; onClick action ]

    let private emptyLine (text: string) : Element =
        Ui.body 12.5f Palette.textMuted text [ paddingVertical 12f; paddingHorizontal 16f ]

    // The rival's head coach is scored against every formation, too heavy to repeat on each render; the inputs are
    // immutable values, so one entry keyed by reference is enough.
    let mutable private coachCache: (obj * obj * bool * RivalCoachPresenter.RivalCoachVM option) option =
        None

    let private coachFor (state: State) (gs: GameState) =
        let spanish = isSpanish ()

        match coachCache with
        | Some(cachedGs, cachedSettings, cachedSpanish, vm) when
            obj.ReferenceEquals(cachedGs, gs)
            && obj.ReferenceEquals(cachedSettings, state.SaveSettings)
            && cachedSpanish = spanish
            ->
            vm
        | _ ->
            let balance = WeightMergeSettings.mergeWithOverridesSave (Some state.SaveSettings)
            let vm = RivalCoachPresenter.project spanish balance gs
            coachCache <- Some(box gs, box state.SaveSettings, spanish, vm)
            vm

    /// The rival head coach: who he is, how well he reads the game, what happened between the two coaches and how
    /// he will set up against the user.
    let private coachCard (vm: RivalCoachPresenter.RivalCoachVM) : Element =
        let record =
            match vm.RecordVs with
            | RivalCoachPresenter.FirstMeeting -> tr TranslationKey.HomeCoachFirstMeeting
            | RivalCoachPresenter.Meetings(played, won, drawn, lost) ->
                Localization.resolve
                    TranslationKey.HomeCoachRecordLine
                    [ "played", string played
                      "won", string won
                      "drawn", string drawn
                      "lost", string lost ]

        let column (title: string) (content: Element) : Element =
            vstack [ gap 4f ] [ Label.overline title [ textColor _.Muted ]; content ]

        vstack
            [ widthFill
              gap 9f
              padding 14f
              background (fill Palette.bgSubtle)
              border (stroke Palette.border)
              cornerRadius 8f ]
            [ hstack
                  [ gap 8f; align Align.Center; wrap Wrap ]
                  [ UiIcons.draw IconKind.Whistle 17f Palette.accent
                    Ui.bold 14.5f Palette.textMain vm.CoachName []
                    Badge.create Tone.Accent (vm.Archetype.ToUpperInvariant()) [] ]
              Ui.body 12.5f Palette.textSub vm.Behaviour [ textWrap true; widthFill ]
              hstack
                  [ gap 26f; wrap Wrap ]
                  [ column (tr TranslationKey.HomeCoachReading) (Ui.stars vm.Stars)
                    column (tr TranslationKey.HomeCoachRecord) (Ui.body 12.5f Palette.textMain record []) ]
              column
                  (tr TranslationKey.HomeCoachPlan)
                  (Ui.body
                      12.5f
                      (Palette.color "#F2A06B")
                      $"{vm.Formation} · {vm.PlanReason}"
                      [ textWrap true; widthFill ]) ]

    /// The rival's staff, from the memory they persisted about the user's side.
    let private rivalCard (gs: GameState) (rivalId: ClubId) (dispatch: Msg -> unit) : Element =
        let memory =
            gs.Clubs
            |> Map.tryFind rivalId
            |> Option.bind (fun rival -> Map.tryFind gs.UserClubId rival.ScoutingMemory)
            |> Option.filter (fun memory -> memory.MatchesSeen > 0.0)

        let tags (pattern: PatternVector) : string list =
            let longest =
                [ pattern.PassShort, TranslationKey.StyleShortPassing
                  pattern.PassMedium, TranslationKey.StyleMixedPassing
                  pattern.PassLong, TranslationKey.StyleLongBalls ]
                |> List.maxBy fst

            [ yield tr (snd longest)
              if pattern.Directness > 0.55 then
                  yield tr TranslationKey.StyleDirect
              if pattern.CrossRate > 0.35 then
                  yield tr TranslationKey.StyleCrosses ]

        let title, body, chips =
            match memory with
            | Some memory ->
                let pattern = memory.Weighted

                let corridor =
                    [ pattern.CorridorLeft, TranslationKey.CorridorLeft
                      pattern.CorridorCenter, TranslationKey.CorridorCenter
                      pattern.CorridorRight, TranslationKey.CorridorRight ]
                    |> List.maxBy fst
                    |> snd
                    |> tr

                (tr TranslationKey.RivalStudiedTitle,
                 Localization.resolve
                     TranslationKey.RivalStudiedBody
                     [ "count", string (int (round memory.MatchesSeen)); "corridor", corridor ],
                 tags pattern)
            | None -> (tr TranslationKey.RivalUnknownTitle, tr TranslationKey.RivalUnknownBody, [])

        let chipColor = Palette.color "#F2A06B"

        vstack
            [ widthFill
              gap 10f
              padding 16f
              background (fill Palette.bgElevated)
              border (stroke Palette.border)
              cornerRadius 8f ]
            [ hstack
                  [ gap 8f; align Align.Center ]
                  [ UiIcons.draw IconKind.History 18f Palette.hot
                    Ui.bold 14f Palette.textMain title [] ]
              Ui.body 13f Palette.textSub body [ textWrap true; widthFill ]
              if not chips.IsEmpty then
                  hstack
                      [ gap 6f; wrap Wrap ]
                      [ for chip in chips -> Badge.color chipColor (chip.ToUpperInvariant()) [] ]
              label
                  (Palette.bodyBold 13f Palette.accent)
                  (tr TranslationKey.AdjustTactics)
                  [ cursor Fenix.Platform.Cursor.Hand
                    onClick (fun () -> dispatch (Navigate(Route.Tactics TacticsRoute.Overview))) ] ]

    let private actionButton (labelText: string) (enabled: bool) (action: unit -> unit) : Element =
        if enabled then
            Button.secondary labelText [ onClick action ]
        else
            Button.secondary labelText [ disabledBecause (tr TranslationKey.DisabledTitle) ]

    /// The match-day hero: the next fixture as a scoreboard line, the lineup status, the actions the day allows and
    /// the rival's read of the user beside them.
    let private careerJourney (state: State) (gs: GameState) (dispatch: Msg -> unit) : Element =
        let pending = GameState.pendingActionCount gs
        let next = GameState.getUserNextFixture gs

        let headline: Element list =
            match next with
            | Some(_, fixture) ->
                let isToday = fixture.ScheduledDate.Date = gs.CurrentDate.Date
                let isHome = fixture.HomeClubId = gs.UserClubId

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
                  hstack
                      [ gap 18f; align Align.Center; widthFill ]
                      [ teamLine gs fixture.HomeClubId Palette.textMain
                        Label.title (tr TranslationKey.Versus) [ fontSize 22f; foreground Palette.textDim ]
                        teamLine gs fixture.AwayClubId Palette.textSub ]
                  Ui.body
                      14f
                      Palette.textMuted
                      ($"{longDate fixture.ScheduledDate} · "
                       + tr (
                           if isHome then
                               TranslationKey.VenueHome
                           else
                               TranslationKey.VenueAway
                       ))
                      [] ]
            | None -> [ Ui.body 18f Palette.textMain (tr TranslationKey.NoScheduledFixture) [] ]

        let lineup: Element list =
            let readiness = CareerFlow.lineupReadiness gs
            let empty = max readiness.EmptySlots (11 - readiness.SlotCount)

            [ Ui.body
                  16f
                  (if readiness.IsReady then
                       Palette.textMain
                   else
                       Palette.warning)
                  (tr (
                      if readiness.IsReady then
                          TranslationKey.LineupReady
                      else
                          TranslationKey.LineupNeedsAttention
                  ))
                  []
              Ui.body
                  13f
                  Palette.textSub
                  (Localization.resolve
                      TranslationKey.LineupCount
                      [ "count", string (readiness.SlotCount - readiness.EmptySlots) ])
                  []
              if empty > 0 then
                  Ui.body
                      13f
                      Palette.warning
                      (Localization.resolve TranslationKey.LineupEmpty [ "count", string empty ])
                      []
              if not readiness.UnavailableStarters.IsEmpty then
                  Ui.body
                      13f
                      Palette.warning
                      (Localization.resolve
                          TranslationKey.LineupUnavailable
                          [ "names", String.concat ", " readiness.UnavailableStarters ])
                      []
              if readiness.HasDuplicates then
                  Ui.body 13f Palette.warning (tr TranslationKey.LineupDuplicates) [] ]

        let actions: Element =
            hstack
                [ gap 10f; wrap Wrap ]
                [ actionButton (tr TranslationKey.ReviewLineup) (not state.IsProcessing) (fun () ->
                      dispatch (Navigate(Route.Tactics TacticsRoute.Overview)))
                  if pending > 0 then
                      actionButton
                          (Localization.resolve TranslationKey.PendingDecisions [ "count", string pending ])
                          true
                          (fun () ->
                              dispatch (InboxMsg(SetRequiresActionOnly true))
                              dispatch (Navigate(Route.Inbox(InboxRoute None))))
                  if state.AdvanceTarget.IsSome then
                      actionButton (tr TranslationKey.StopAfterDay) true (fun () -> dispatch (SimMsg CancelAdvance))
                  elif
                      next
                      |> Option.exists (fun (_, fixture) -> fixture.ScheduledDate.Date > gs.CurrentDate.Date)
                  then
                      actionButton (tr TranslationKey.AdvanceNextEvent) (CareerJourneyText.canContinue state) (fun () ->
                          dispatch (SimMsg AdvanceToNextEvent))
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

        let coach = coachFor state gs

        let left =
            vstack
                [ flex 1f; gap 14f ]
                [ yield! headline
                  match coach with
                  | Some vm -> coachCard vm
                  | None -> ()
                  yield! lineup
                  actions
                  Ui.body 12.5f Palette.textDim hint [] ]

        let rival =
            next
            |> Option.map (fun (_, fixture) -> rivalCard gs (rivalOf gs fixture) dispatch)

        hstack
            [ widthFill
              background (fill Palette.bgCard)
              border (stroke Palette.borderLight)
              cornerRadius 10f
              overflow Overflow.Hidden ]
            [ hstack [ width 4f; shrink 0f; background (fill Palette.accent) ] []
              hstack
                  [ widthFill; padding 22f; gap 24f; align Align.Start ]
                  [ left
                    match rival with
                    | Some card -> vstack [ width 340f; shrink 0f ] [ card ]
                    | None -> () ] ]

    let private pulseChip (labelText: string) (color: Color) (action: unit -> unit) : Element =
        hstack
            [ background (fill (color.WithOpacity 0.16f))
              border (stroke (color.WithOpacity 0.7f))
              cornerRadius 999f
              paddingHorizontal 12f
              paddingVertical 6f
              align Align.Center
              cursor Fenix.Platform.Cursor.Hand
              onClick action ]
            [ Ui.label (Palette.bodyBold 11.5f Palette.textMain) labelText [] ]

    /// Open decisions, ticking promises, incoming bids, unsettled players and market moves, each one click away.
    let private clubPulsePanel (gs: GameState) (dispatch: Msg -> unit) : Element =
        let openDecisions = gs.Situations |> List.filter SituationRules.isOpen
        let activePromises = FootballEngine.World.Pulse.Situations.activePromises gs

        let incomingBids =
            gs.PendingNegotiations.Values
            |> Seq.filter (fun negotiation ->
                negotiation.SellerClubId = gs.UserClubId && Negotiation.isOfferMade negotiation)
            |> Seq.toList

        let unsettledPlayers =
            GameState.getUserSquad gs
            |> List.filter (fun player -> player.Mood.Unrest.IsSome || player.Mood.TransferListed)

        let recentDeals = gs.Market.Completed.Length + gs.Market.Loans.Count

        let counted (one: TranslationKey) (many: TranslationKey) (count: int) =
            if count = 1 then
                Localization.resolve one []
            else
                Localization.resolve many [ "count", string count ]

        let chips: Element list =
            [ yield!
                  openDecisions
                  |> List.tryHead
                  |> Option.map (fun first ->
                      pulseChip
                          (counted
                              TranslationKey.ClubPulseOpenDecisionsOne
                              TranslationKey.ClubPulseOpenDecisions
                              openDecisions.Length)
                          Palette.warning
                          (fun () -> dispatch (Navigate(Route.Inbox(InboxRoute(Some first.MessageId))))))
                  |> Option.toList
              yield!
                  activePromises
                  |> List.tryHead
                  |> Option.map (fun (_, firstPlayer, _) ->
                      pulseChip
                          (counted
                              TranslationKey.ClubPulseActivePromisesOne
                              TranslationKey.ClubPulseActivePromises
                              activePromises.Length)
                          Palette.accent
                          (fun () -> dispatch (Navigate(Route.Squad(SquadRoute.Detail firstPlayer)))))
                  |> Option.toList
              if not incomingBids.IsEmpty then
                  pulseChip
                      (counted
                          TranslationKey.ClubPulseIncomingBidsOne
                          TranslationKey.ClubPulseIncomingBids
                          incomingBids.Length)
                      Palette.success
                      (fun () -> dispatch (Navigate(Route.Transfers TransferRoute.IncomingOffers)))
              yield!
                  unsettledPlayers
                  |> List.tryHead
                  |> Option.map (fun first ->
                      pulseChip
                          (counted
                              TranslationKey.ClubPulseUnhappyPlayersOne
                              TranslationKey.ClubPulseUnhappyPlayers
                              unsettledPlayers.Length)
                          Palette.hot
                          (fun () -> dispatch (Navigate(Route.Squad(SquadRoute.Detail first.Id)))))
                  |> Option.toList
              if recentDeals > 0 then
                  pulseChip
                      (counted TranslationKey.ClubPulseMarketMovesOne TranslationKey.ClubPulseMarketMoves recentDeals)
                      Palette.accentAlt
                      (fun () -> dispatch (Navigate(Route.Transfers TransferRoute.History))) ]

        vstack
            [ widthFill
              gap 10f
              paddingHorizontal 18f
              paddingVertical 14f
              background (fill Palette.bgCard)
              border (stroke Palette.border)
              cornerRadius 10f ]
            [ Label.overline (tr TranslationKey.ClubPulseTitle) [ foreground Palette.accent ]
              if chips.IsEmpty then
                  Ui.body 13f Palette.textMuted (tr TranslationKey.ClubPulseQuiet) []
              else
                  hstack [ gap 8f; wrap Wrap ] chips ]

    let private messageWeight (message: InboxMessage) =
        let pending =
            if message.RequiresAction && message.ActionTaken.IsNone then
                0
            else
                10

        let category =
            match message.Category with
            | InjuryMessage -> 0
            | Contract -> 1
            | Transfer -> 2
            | BoardUpdate -> 3
            | Development -> 4
            | MatchReport -> 5
            | Situation -> 6

        pending + category

    let private categoryStyle (category: InboxMessageCategory) : string * Color =
        match category with
        | InjuryMessage -> tr TranslationKey.CategoryInjury, Palette.danger
        | Contract -> tr TranslationKey.CategoryContract, Palette.hot
        | Transfer -> tr TranslationKey.CategoryTransfer, Palette.accentAlt
        | BoardUpdate -> tr TranslationKey.CategoryBoard, Palette.warning
        | Development -> tr TranslationKey.CategoryDevelopment, Palette.success
        | MatchReport -> tr TranslationKey.CategoryMatch, Palette.textMuted
        | Situation -> tr TranslationKey.InboxCategorySituation, Palette.hot

    /// Messages the game surfaces so the manager never has to read the whole inbox: decisions waiting on them first,
    /// then the categories that change a squad or a job.
    let private inboxPreview (gs: GameState) (dispatch: Msg -> unit) : Element =
        let unread = gs.Inbox |> List.filter (fun message -> not message.IsRead)

        let important =
            unread
            |> List.sortBy (fun message -> messageWeight message, -message.Date.Ticks)
            |> List.truncate 3

        let routine = unread.Length - important.Length

        let row (message: InboxMessage) : Element =
            let categoryLabel, color = categoryStyle message.Category
            let struct (sender, subject, body) = InboxText.text gs message

            hstack
                [ widthFill
                  gap 12f
                  paddingVertical 10f
                  align Align.Center
                  borderBottom (stroke Palette.border) ]
                [ Badge.color color (categoryLabel.ToUpperInvariant()) []
                  vstack
                      [ gap 2f; flex 1f ]
                      [ Ui.bold 14f Palette.textMain subject [ textMaxLines 1 ]
                        Ui.body 12.5f Palette.textMuted $"{sender} · {body}" [ textMaxLines 1 ] ]
                  Button.primary
                      (tr TranslationKey.InboxOpen)
                      [ onClick (fun () ->
                            dispatch (InboxMsg(SelectMessage message.Id))
                            dispatch (Navigate(Route.Inbox(InboxRoute(Some message.Id))))) ]
                  Button.ghost
                      (tr TranslationKey.InboxLater)
                      [ onClick (fun () -> dispatch (InboxMsg(MarkAsRead message.Id))) ] ]

        let seeAll =
            linkLabel (Localization.resolve TranslationKey.InboxSeeAll [ "count", string gs.Inbox.Length ]) (fun () ->
                dispatch (Navigate(Route.Inbox(InboxRoute None))))

        Panel.withHeader
            (Panel.header (Some(UiIcons.glyph IconKind.Mail)) (tr TranslationKey.InboxImportantTitle) [ seeAll ])
            []
            [ (vstack
                  [ widthFill; paddingHorizontal 18f; paddingBottom 8f ]
                  [ if important.IsEmpty then
                        Ui.body 13f Palette.textMuted (tr TranslationKey.InboxAllClear) [ paddingVertical 12f ]
                    yield! important |> List.map row
                    if routine > 0 then
                        Ui.body
                            12.5f
                            Palette.textMuted
                            (Localization.resolve TranslationKey.InboxRoutineHint [ "count", string routine ])
                            [ paddingTop 10f ] ]) ]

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

        hstack
            [ widthFill; gap 12f; wrap Wrap ]
            [ Stat.tile
                  { Stat.spec (tr TranslationKey.StatCash) $"€{int (userTeam.Finance.Cash / 1_000_000m<eur>)}M" with
                      Icon = Some(UiIcons.glyph IconKind.BuildingBank)
                      Detail =
                          (if (tr TranslationKey.StatCashSub) <> "" then
                               Some(tr TranslationKey.StatCashSub)
                           else
                               None)
                      ValueSize = Some 26f }
                  [ flex 1f; minWidth 180f ]
              Stat.tile
                  { Stat.spec (tr TranslationKey.StatPosition) position with
                      Icon = Some(UiIcons.glyph IconKind.Trophy)
                      Detail = (if positionSub <> "" then Some positionSub else None)
                      ValueSize = Some 26f }
                  [ flex 1f; minWidth 180f ]
              Stat.tile
                  { Stat.spec (tr TranslationKey.StatForm) form with
                      Icon = Some(UiIcons.glyph IconKind.BallFootball)
                      Detail = (if formSub <> "" then Some formSub else None)
                      ValueSize = Some 26f }
                  [ flex 1f; minWidth 180f ]
              Stat.tile
                  { Stat.spec (tr TranslationKey.StatMorale) $"{userTeam.Morale}%%" with
                      Icon = Some(UiIcons.glyph IconKind.MoodSmile)
                      Detail = (if moraleSub <> "" then Some moraleSub else None)
                      ValueSize = Some 26f }
                  [ flex 1f; minWidth 180f ] ]

    /// The league's standings, with the user's row marked and the position badges coloured by what they mean.
    type private TableRow =
        { RowPlace: int
          RowClubId: ClubId
          RowClub: string
          RowPoints: int
          RowRecord: string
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
                elif table.RowPlace <= 4 then
                    Palette.accentAlt, Palette.onAccent
                elif table.RowPlace >= 18 then
                    Palette.danger, Palette.onAccent
                else
                    Palette.bgElevated, Palette.textMuted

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
                  Ui.label (Palette.body 11f Palette.textMuted) "—" [ width 44f; textAlign TextAlign.Center ]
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
                          [ hstack
                                [ width 3f
                                  heightFill
                                  background (fill (if isActive then Palette.accent else Color.Transparent)) ]
                                []
                            Ui.label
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
            if notes.IsEmpty then
                []
            else
                [ Badge.count notes.Length []
                  linkLabel (tr TranslationKey.ClearAll) (fun () -> dispatch (NotificationMsg DismissAll)) ]

        let body: Element =
            if notes.IsEmpty then
                emptyLine (tr TranslationKey.NoNotifications)
            else
                ScrollContainer.create
                    [ widthFill; maxHeight 260f ]
                    [ vstack [ widthFill ] [ for note in notes -> notificationRow dispatch note ] ]

        Panel.withHeader
            (Panel.header (Some(UiIcons.glyph IconKind.InfoCircle)) (tr TranslationKey.Notifications) trailing)
            []
            [ (vstack [ widthFill ] [ body ]) ]

    /// Competition picker, the selected league's table, its profile and recent results on the left; upcoming
    /// fixtures and notifications on the right.
    let private bodyColumns (state: State) (gs: GameState) (dispatch: Msg -> unit) : Element =
        hstack
            [ widthFill; gap 20f; align Align.Start ]
            [ vstack
                  [ flex 1.6f; gap 16f ]
                  [ hstack
                        [ widthFill; gap 12f; align Align.Start ]
                        [ vstack
                              [ width 190f; shrink 0f ]
                              [ competitionPicker (competitionGroups gs) state.SelectedLeagueId dispatch ]
                          vstack
                              [ flex 1f; gap 16f ]
                              [ standingsPanel gs state.SelectedLeagueId dispatch
                                leagueProfilePanel gs state.SelectedLeagueId
                                recentResultsPanel (recentResults gs 5) ] ] ]
              vstack
                  [ flex 1f; gap 16f ]
                  [ upcomingPanel gs (upcomingFixtures gs 5); notificationsPanel state dispatch ] ]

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
                [ careerJourney state gs dispatch
                  clubPulsePanel gs dispatch
                  inboxPreview gs dispatch
                  worldPanel gs dispatch
                  summaryBar gs pos total standing
                  bodyColumns state gs dispatch ]
        | _ -> vstack [] []
