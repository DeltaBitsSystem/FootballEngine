namespace FootballEngine.Components

open System.Globalization
open Avalonia.Controls
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Types
open Avalonia.Layout
open Avalonia.Media
open FootballEngine
open FootballEngine.AppTypes
open FootballEngine.AppMsgs
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.Icons

module CareerJourney =
    let private tr key = Localization.resolve key []

    let private date (value: System.DateTime) =
        let culture =
            CultureInfo.GetCultureInfo(
                if Localization.active () = Locale.Es then
                    "es-AR"
                else
                    "en-GB"
            )

        value.ToString("ddd dd MMM", culture)

    let continueLabel state =
        match CareerFlow.continuation state with
        | CareerFlow.PrepareMatch _ -> tr TranslationKey.PrepareNextMatch
        | CareerFlow.ReturnToMatch(_, Postmatch) -> tr TranslationKey.MatchPostMatch
        | CareerFlow.ReturnToMatch _ -> tr TranslationKey.MatchResume
        | CareerFlow.AdvanceDay tomorrow -> Localization.resolve TranslationKey.ContinueToDate [ "date", date tomorrow ]
        | CareerFlow.Working -> tr TranslationKey.JourneyWorking
        | CareerFlow.Unavailable -> tr TranslationKey.Continue

    let canContinue state =
        match CareerFlow.continuation state with
        | CareerFlow.Working
        | CareerFlow.Unavailable -> false
        | _ -> true

    let private text size (color: string) value =
        TextBlock.create
            [ TextBlock.text value
              TextBlock.fontSize size
              TextBlock.foreground color
              TextBlock.textWrapping TextWrapping.Wrap ]
        :> IView

    let private actions children =
        WrapPanel.create [ WrapPanel.children children ] :> IView

    let private button label primary enabled action =
        let state =
            if enabled then
                UI.ControlState.Default
            else
                UI.ControlState.Disabled(tr TranslationKey.DisabledTitle)

        let view =
            if primary then
                UI.primaryButtonWithState label None state (fun _ -> action ())
            else
                UI.secondaryButton label None state (fun _ -> action ())

        Border.create [ Border.margin (0.0, 0.0, 8.0, 8.0); Border.child view ] :> IView

    let private panel title children =
        Border.create
            [ Border.background Theme.BgCard
              Border.borderBrush Theme.BorderLight
              Border.borderThickness 1.0
              Border.cornerRadius Theme.RadiusLg
              Border.padding 20.0
              Border.child (
                  StackPanel.create
                      [ StackPanel.spacing 12.0
                        StackPanel.children [ text 12.0 Theme.Accent title; yield! children ] ]
              ) ]
        :> IView

    let private lineupDetails gs =
        let readiness = CareerFlow.lineupReadiness gs
        let empty = max readiness.EmptySlots (11 - readiness.SlotCount)

        [ text
              16.0
              (if readiness.IsReady then Theme.TextMain else Theme.Warning)
              (tr (
                  if readiness.IsReady then
                      TranslationKey.LineupReady
                  else
                      TranslationKey.LineupNeedsAttention
              ))
          text
              13.0
              Theme.TextSub
              (Localization.resolve
                  TranslationKey.LineupCount
                  [ "count", string (readiness.SlotCount - readiness.EmptySlots) ])
          if empty > 0 then
              text 13.0 Theme.Warning (Localization.resolve TranslationKey.LineupEmpty [ "count", string empty ])
          if not readiness.UnavailableStarters.IsEmpty then
              text
                  13.0
                  Theme.Warning
                  (Localization.resolve
                      TranslationKey.LineupUnavailable
                      [ "names", String.concat ", " readiness.UnavailableStarters ])
          if readiness.HasDuplicates then
              text 13.0 Theme.Warning (tr TranslationKey.LineupDuplicates) ]

    let private fixtureTitle (gs: GameState) (fixture: MatchFixture) =
        let name id =
            gs.Clubs |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue "—"

        $"{name fixture.HomeClubId} · {name fixture.AwayClubId} — {date fixture.ScheduledDate}"

    let private chip (label: string) (foreground: string) (background: string) : IView =
        Border.create
            [ Border.background background
              Border.cornerRadius Theme.RadiusPill
              Border.padding (12.0, 6.0)
              Border.horizontalAlignment HorizontalAlignment.Left
              Border.child (
                  TextBlock.create
                      [ TextBlock.text (label.ToUpperInvariant())
                        TextBlock.fontSize 13.0
                        TextBlock.fontWeight FontWeight.Bold
                        TextBlock.foreground foreground ]
              ) ]
        :> IView

    /// What the rival's staff actually learned about the user's side, from its persisted memory.
    let private rivalCard (gs: GameState) (rivalId: ClubId) dispatch : IView =
        let memory =
            gs.Clubs
            |> Map.tryFind rivalId
            |> Option.bind (fun rival -> Map.tryFind gs.UserClubId rival.ScoutingMemory)
            |> Option.filter (fun memory -> memory.MatchesSeen > 0.0)

        let tags (pattern: PatternVector) =
            [ let longest =
                  [ pattern.PassShort, TranslationKey.StyleShortPassing
                    pattern.PassMedium, TranslationKey.StyleMixedPassing
                    pattern.PassLong, TranslationKey.StyleLongBalls ]
                  |> List.maxBy fst

              yield tr (snd longest)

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

                tr TranslationKey.RivalStudiedTitle,
                Localization.resolve
                    TranslationKey.RivalStudiedBody
                    [ "count", string (int (round memory.MatchesSeen)); "corridor", corridor ],
                tags pattern
            | None -> tr TranslationKey.RivalUnknownTitle, tr TranslationKey.RivalUnknownBody, []

        Border.create
            [ Border.background Theme.BgElevated
              Border.borderBrush Theme.Border
              Border.borderThickness 1.0
              Border.cornerRadius Theme.RadiusMd
              Border.padding (16.0, 14.0)
              Border.child (
                  StackPanel.create
                      [ StackPanel.spacing 10.0
                        StackPanel.children
                            [ StackPanel.create
                                  [ StackPanel.orientation Orientation.Horizontal
                                    StackPanel.spacing 8.0
                                    StackPanel.children
                                        [ Icons.icon Material.Icons.MaterialIconKind.History 18.0 Theme.Hot
                                          TextBlock.create
                                              [ TextBlock.text title
                                                TextBlock.fontSize 14.0
                                                TextBlock.fontWeight FontWeight.Bold
                                                TextBlock.foreground Theme.TextMain
                                                TextBlock.verticalAlignment VerticalAlignment.Center ] ] ]
                              text 13.0 Theme.TextSub body
                              if not chips.IsEmpty then
                                  WrapPanel.create
                                      [ WrapPanel.children
                                            [ for label in chips ->
                                                  Border.create
                                                      [ Border.background (Theme.withAlpha "22" Theme.Hot)
                                                        Border.borderBrush (Theme.withAlpha "55" Theme.Hot)
                                                        Border.borderThickness 1.0
                                                        Border.cornerRadius Theme.RadiusXs
                                                        Border.padding (8.0, 4.0)
                                                        Border.margin (0.0, 0.0, 6.0, 4.0)
                                                        Border.child (
                                                            TextBlock.create
                                                                [ TextBlock.text label
                                                                  TextBlock.fontSize 12.0
                                                                  TextBlock.fontWeight FontWeight.SemiBold
                                                                  TextBlock.foreground "#F2A06B" ]
                                                        ) ] ] ]
                              Button.create
                                  [ Button.background "Transparent"
                                    Button.borderThickness 0.0
                                    Button.padding 0.0
                                    Button.horizontalAlignment HorizontalAlignment.Left
                                    Button.onClick (fun _ -> dispatch (Navigate(Route.Tactics TacticsRoute.Overview)))
                                    Button.content (
                                        TextBlock.create
                                            [ TextBlock.text (tr TranslationKey.AdjustTactics)
                                              TextBlock.fontSize 13.0
                                              TextBlock.fontWeight FontWeight.SemiBold
                                              TextBlock.foreground Theme.Accent ]
                                    ) ] ] ]
              ) ]
        :> IView

    /// The rival head coach before the match: who he is, how well he reads the game, what happened between the two
    /// coaches and how he will set up against the user.
    let private coachCard (es: bool) (vm: RivalCoachPresenter.RivalCoachVM) : IView =
        let label value =
            TextBlock.create
                [ TextBlock.text value
                  TextBlock.fontSize 11.0
                  TextBlock.fontWeight FontWeight.SemiBold
                  TextBlock.foreground Theme.TextMuted ]
            :> IView

        let stars =
            StackPanel.create
                [ StackPanel.orientation Orientation.Horizontal
                  StackPanel.spacing 2.0
                  StackPanel.children
                      [ for index in 1..5 ->
                            Icons.icon
                                Material.Icons.MaterialIconKind.Star
                                14.0
                                (if index <= vm.Stars then
                                     Theme.Warning
                                 else
                                     Theme.withAlpha "55" Theme.TextDim) ] ]
            :> IView

        let record =
            match vm.RecordVs with
            | RivalCoachPresenter.FirstMeeting -> if es then "Primer cruce" else "First meeting"
            | RivalCoachPresenter.Meetings(played, won, drawn, lost) ->
                if es then
                    $"PJ {played} · G {won} · E {drawn} · P {lost}"
                else
                    $"P {played} · W {won} · D {drawn} · L {lost}"

        let column (title: string) (body: IView) =
            StackPanel.create
                [ StackPanel.spacing 4.0
                  StackPanel.margin (0.0, 0.0, 28.0, 0.0)
                  StackPanel.children [ label (title.ToUpperInvariant()); body ] ]
            :> IView

        Border.create
            [ Border.background Theme.BgElevated
              Border.borderBrush Theme.Border
              Border.borderThickness 1.0
              Border.cornerRadius Theme.RadiusMd
              Border.padding (16.0, 14.0)
              Border.child (
                  StackPanel.create
                      [ StackPanel.spacing 8.0
                        StackPanel.children
                            [ WrapPanel.create
                                  [ WrapPanel.children
                                        [ Icons.icon Material.Icons.MaterialIconKind.Whistle 18.0 Theme.Accent
                                          Border.create
                                              [ Border.margin (8.0, 0.0, 10.0, 0.0)
                                                Border.child (
                                                    TextBlock.create
                                                        [ TextBlock.text vm.CoachName
                                                          TextBlock.fontSize 15.0
                                                          TextBlock.fontWeight FontWeight.Bold
                                                          TextBlock.foreground Theme.TextMain
                                                          TextBlock.verticalAlignment VerticalAlignment.Center ]
                                                ) ]
                                          chip vm.Archetype Theme.Accent (Theme.withAlpha "20" Theme.Accent) ] ]
                              text 13.0 Theme.TextSub vm.Behaviour
                              WrapPanel.create
                                  [ WrapPanel.children
                                        [ column (if es then "Lectura de juego" else "Game reading") stars
                                          column
                                              (if es then "Historial contra vos" else "Record against you")
                                              (text 13.0 Theme.TextMain record) ] ]
                              column
                                  (if es then "Cómo te va a jugar" else "How he'll play you")
                                  (text 13.0 "#F2A06B" $"{vm.Formation} · {vm.PlanReason}") ] ]
              ) ]
        :> IView

    /// The plan preview scores every formation for the rival's squad, which is too much to repeat on each render of
    /// the home page; the inputs are immutable values, so one entry keyed by reference is enough.
    let mutable private coachCache: (obj * obj * bool * RivalCoachPresenter.RivalCoachVM option) option =
        None

    let private coachFor (es: bool) (settings: FootballEngine.Settings.SaveSettings) (gs: GameState) =
        match coachCache with
        | Some(cachedGs, cachedSettings, cachedEs, vm) when
            obj.ReferenceEquals(cachedGs, gs)
            && obj.ReferenceEquals(cachedSettings, settings)
            && cachedEs = es
            ->
            vm
        | _ ->
            let cfg =
                FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave (Some settings)

            let vm = RivalCoachPresenter.project es cfg gs
            coachCache <- Some(box gs, box settings, es, vm)
            vm

    let private teamName (gs: GameState) (clubId: ClubId) =
        gs.Clubs |> Map.tryFind clubId |> Option.map _.Name |> Option.defaultValue "—"

    /// Match-day hero: the fixture in scoreboard type, lit like the pitch, with the rival's read beside it.
    let home (state: State) dispatch =
        match state.Mode with
        | InGame(gs, _) ->
            let pending = Inbox.pendingActionCount gs.Inbox
            let next = GameState.getUserNextFixture gs

            let headline: IView list =
                match next with
                | Some(_, fixture) ->
                    let isToday = fixture.ScheduledDate.Date = gs.CurrentDate.Date
                    let isHome = fixture.HomeClubId = gs.UserClubId

                    let team (clubId: ClubId) (color: string) =
                        StackPanel.create
                            [ StackPanel.orientation Orientation.Horizontal
                              StackPanel.spacing 12.0
                              StackPanel.children
                                  [ UI.crest (ClubIdentity.kitOf gs clubId) 38.0
                                    UI.display (teamName gs clubId) 40.0 color ] ]
                        :> IView

                    [ (if isToday then
                           chip (tr TranslationKey.MatchdayBadge) Theme.Accent (Theme.withAlpha "22" Theme.Accent)
                       else
                           chip
                               (Localization.resolve
                                   TranslationKey.NextMatchBadge
                                   [ "date", date fixture.ScheduledDate ])
                               Theme.TextSub
                               Theme.BgElevated)
                      WrapPanel.create
                          [ WrapPanel.children
                                [ Border.create
                                      [ Border.margin (0.0, 0.0, 18.0, 4.0)
                                        Border.child (team fixture.HomeClubId Theme.TextMain) ]
                                  Border.create
                                      [ Border.margin (0.0, 0.0, 18.0, 4.0)
                                        Border.verticalAlignment VerticalAlignment.Center
                                        Border.child (UI.display (tr TranslationKey.Versus) 22.0 Theme.TextDim) ]
                                  Border.create
                                      [ Border.margin (0.0, 0.0, 0.0, 4.0)
                                        Border.child (team fixture.AwayClubId Theme.TextSub) ] ] ]
                      text
                          14.0
                          Theme.TextMuted
                          ($"{date fixture.ScheduledDate} · "
                           + tr (
                               if isHome then
                                   TranslationKey.VenueHome
                               else
                                   TranslationKey.VenueAway
                           )) ]
                | None -> [ text 18.0 Theme.TextMain (tr TranslationKey.NoScheduledFixture) ]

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

            let coach = coachFor (Localization.active () = Locale.Es) state.SaveSettings gs

            let left =
                StackPanel.create
                    [ StackPanel.spacing 14.0
                      StackPanel.children
                          [ yield! headline
                            match coach with
                            | Some vm -> coachCard (Localization.active () = Locale.Es) vm
                            | None -> ()
                            yield! lineupDetails gs
                            actions
                                [ button (tr TranslationKey.ReviewLineup) false (not state.IsProcessing) (fun () ->
                                      dispatch (Navigate(Route.Tactics TacticsRoute.Overview)))
                                  if pending > 0 then
                                      button
                                          (Localization.resolve
                                              TranslationKey.PendingDecisions
                                              [ "count", string pending ])
                                          false
                                          true
                                          (fun () ->
                                              dispatch (InboxMsg(SetRequiresActionOnly true))
                                              dispatch (Navigate(Route.Inbox(InboxRoute None))))
                                  if state.AdvanceTarget.IsSome then
                                      button (tr TranslationKey.StopAfterDay) false true (fun () ->
                                          dispatch (SimMsg CancelAdvance))
                                  elif
                                      next
                                      |> Option.exists (fun (_, fixture) ->
                                          fixture.ScheduledDate.Date > gs.CurrentDate.Date)
                                  then
                                      button (tr TranslationKey.AdvanceNextEvent) false (canContinue state) (fun () ->
                                          dispatch (SimMsg AdvanceToNextEvent))
                                  match CareerFlow.lastResult gs with
                                  | Some(id, _) ->
                                      button (tr TranslationKey.OpenLastResult) false true (fun () ->
                                          dispatch (Navigate(Route.Match(id, Postmatch))))
                                  | None -> () ]
                            text 12.5 Theme.TextDim hint ] ]

            let rival =
                next
                |> Option.map (fun (_, fixture) ->
                    let rivalId =
                        if fixture.HomeClubId = gs.UserClubId then
                            fixture.AwayClubId
                        else
                            fixture.HomeClubId

                    rivalCard gs rivalId dispatch)

            Border.create
                [ Border.background Theme.BgCard
                  Border.borderBrush Theme.BorderLight
                  Border.borderThickness 1.0
                  Border.cornerRadius Theme.RadiusLg
                  Border.clipToBounds true
                  Border.child (
                      Border.create
                          [ Border.borderBrush Theme.Accent
                            Border.borderThickness (4.0, 0.0, 0.0, 0.0)
                            Border.padding (24.0, 20.0)
                            Border.child (
                                Grid.create
                                    [ Grid.columnDefinitions (if rival.IsSome then "*, 24, 340" else "*")
                                      Grid.children
                                          [ Border.create [ Grid.column 0; Border.child left ]
                                            match rival with
                                            | Some card ->
                                                Border.create
                                                    [ Grid.column 2
                                                      Border.verticalAlignment VerticalAlignment.Top
                                                      Border.child card ]
                                            | None -> () ] ]
                            ) ]
                  ) ]
            :> IView
        | _ -> Border.create [] :> IView

    /// A replay opens this long before the moment, so the play that led to it is seen too.
    let private causeLeadSeconds = 8

    let private causesPanel
        gs
        fixture
        (clock: FootballEngine.Core.Match.ReportClock)
        (causes: FootballEngine.Core.Match.RankedCause list)
        hasRecording
        matchId
        dispatch
        =
        let row (cause: FootballEngine.Core.Match.RankedCause) : IView =
            DockPanel.create
                [ DockPanel.lastChildFill true
                  DockPanel.children
                      [ if hasRecording then
                            Button.create
                                [ DockPanel.dock Dock.Right
                                  Button.margin (12.0, 0.0, 0.0, 0.0)
                                  Button.verticalAlignment VerticalAlignment.Center
                                  Button.content (tr TranslationKey.CauseWatch)
                                  Button.onClick (fun _ ->
                                      let lead =
                                          causeLeadSeconds
                                          * FootballEngine.Core.Match.SimulationClock.defaultClock.SubTicksPerSecond
                                          * 1<FootballEngine.Core.Match.subtick>

                                      dispatch (
                                          LiveMsg(
                                              LiveMsg.OpenReplay(
                                                  matchId,
                                                  max 0<FootballEngine.Core.Match.subtick> (cause.At - lead)
                                              )
                                          )
                                      )) ]
                        TextBlock.create
                            [ TextBlock.text (CausePhrases.sentence gs fixture clock cause.Cause)
                              TextBlock.fontSize 16.0
                              TextBlock.foreground Theme.TextMain
                              TextBlock.textWrapping TextWrapping.Wrap
                              TextBlock.verticalAlignment VerticalAlignment.Center ] ] ]

        panel
            (tr TranslationKey.CausesTitle)
            [ match causes with
              | [] -> text 15.0 Theme.TextSub (tr TranslationKey.CauseNone)
              | causes ->
                  for cause in causes do
                      row cause ]

    /// The kit colour stands for the club on the scoreboard; a club without a kit takes the theme colour.
    let private kitColor (gs: GameState) clubId fallback =
        gs.Clubs
        |> Map.tryFind clubId
        |> Option.bind _.Kit
        |> Option.map _.Primary
        |> Option.defaultValue fallback

    /// Goals per scorer in the order they came, "Name 54', 59'", read from the report so every screen agrees.
    let private scorers (gs: GameState) (report: FootballEngine.Core.Match.MatchReport) side =
        let name id =
            gs.Players |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue "—"

        report.Timeline
        |> List.filter (fun entry -> entry.Side = side)
        |> List.choose (fun entry ->
            let minute = FootballEngine.Core.Match.MatchReport.minuteLabel report.Clock entry.At

            match entry.Kind with
            | FootballEngine.Core.Match.TimelineKind.GoalScored(Some scorer, _) -> Some(name scorer, minute)
            | FootballEngine.Core.Match.TimelineKind.OwnGoal player ->
                Some(Localization.resolve TranslationKey.OwnGoalBy [ "name", name player ], minute)
            | _ -> None)
        |> List.groupBy fst
        |> List.map (fun (scorer, goals) -> $"""{scorer} {goals |> List.map snd |> String.concat ", "}""")

    let private scoreboard
        (gs: GameState)
        (fixture: MatchFixture)
        (score: (int * int) option)
        (report: FootballEngine.Core.Match.MatchReport option)
        (status: string)
        : IView =
        let competition =
            gs.Competitions
            |> Map.toSeq
            |> Seq.tryPick (fun (_, competition) ->
                if Map.containsKey fixture.Id competition.Fixtures then
                    Some competition.Name
                else
                    None)
            |> Option.defaultValue ""

        let side clubId (color: string) alignment goals : IView =
            StackPanel.create
                [ StackPanel.spacing 8.0
                  StackPanel.verticalAlignment VerticalAlignment.Center
                  StackPanel.children
                      [ StackPanel.create
                            [ StackPanel.orientation Orientation.Horizontal
                              StackPanel.spacing 12.0
                              StackPanel.horizontalAlignment alignment
                              StackPanel.children
                                  [ Border.create
                                        [ Border.width 8.0
                                          Border.height 34.0
                                          Border.cornerRadius 4.0
                                          Border.background color
                                          Border.borderBrush Theme.BorderLight
                                          Border.borderThickness 1.0 ]
                                    UI.display
                                        (gs.Clubs |> Map.tryFind clubId |> Option.map _.Name |> Option.defaultValue "—")
                                        30.0
                                        Theme.TextMain ] ]
                        yield!
                            goals
                            |> List.map (fun (line: string) ->
                                TextBlock.create
                                    [ TextBlock.text line
                                      TextBlock.fontSize 14.0
                                      TextBlock.foreground Theme.TextSub
                                      TextBlock.horizontalAlignment alignment ]
                                :> IView) ] ]

        let goals side =
            report
            |> Option.map (fun report -> scorers gs report side)
            |> Option.defaultValue []

        StackPanel.create
            [ StackPanel.spacing 18.0
              StackPanel.children
                  [ [ status; competition; date fixture.ScheduledDate ]
                    |> List.filter (fun part -> part <> "")
                    |> String.concat " · "
                    |> text 12.0 Theme.Accent
                    Grid.create
                        [ Grid.columnDefinitions "*, Auto, *"
                          Grid.children
                              [ ContentControl.create
                                    [ Grid.column 0
                                      ContentControl.verticalAlignment VerticalAlignment.Top
                                      ContentControl.content (
                                          side
                                              fixture.HomeClubId
                                              (kitColor gs fixture.HomeClubId Theme.Accent)
                                              HorizontalAlignment.Right
                                              (goals FootballEngine.Core.Match.ClubSide.Home)
                                      ) ]
                                Border.create
                                    [ Grid.column 1
                                      Border.margin (28.0, 0.0)
                                      Border.padding (22.0, 6.0)
                                      Border.cornerRadius Theme.RadiusMd
                                      Border.background Theme.BgElevated
                                      Border.verticalAlignment VerticalAlignment.Top
                                      Border.child (
                                          UI.display
                                              (match score with
                                               | Some(home, away) -> $"{home} – {away}"
                                               | None -> "VS")
                                              56.0
                                              Theme.TextMain
                                      ) ]
                                ContentControl.create
                                    [ Grid.column 2
                                      ContentControl.verticalAlignment VerticalAlignment.Top
                                      ContentControl.content (
                                          side
                                              fixture.AwayClubId
                                              (kitColor gs fixture.AwayClubId Theme.Info)
                                              HorizontalAlignment.Left
                                              (goals FootballEngine.Core.Match.ClubSide.Away)
                                      ) ] ] ] ] ]

    /// Three high-signal causal cards right below the post-match scoreboard: the decisive moment with 1-click replay,
    /// the real chance/possession edge from the engine report, and the immediate career impact (table + next opponent).
    let private causalDigestStrip
        (state: State)
        (gs: GameState)
        (fixture: MatchFixture)
        (matchReview: FootballEngine.Core.Match.MatchReview)
        (hasRecording: bool)
        (matchId: MatchId)
        dispatch
        : IView =
        let report = matchReview.Report
        let isHome = fixture.HomeClubId = gs.UserClubId

        let ours, theirs =
            if isHome then
                report.Home, report.Away
            else
                report.Away, report.Home

        let digestCard (label: string) (accent: string) (body: IView list) : IView =
            Border.create
                [ Border.background Theme.BgCard
                  Border.borderBrush Theme.BorderLight
                  Border.borderThickness 1.0
                  Border.cornerRadius Theme.RadiusLg
                  Border.clipToBounds true
                  Border.child (
                      Border.create
                          [ Border.borderBrush accent
                            Border.borderThickness (3.0, 0.0, 0.0, 0.0)
                            Border.padding (16.0, 14.0)
                            Border.child (
                                StackPanel.create
                                    [ StackPanel.spacing 8.0
                                      StackPanel.children
                                          [ TextBlock.create
                                                [ TextBlock.text (label.ToUpperInvariant())
                                                  TextBlock.fontSize 11.0
                                                  TextBlock.fontWeight FontWeight.Bold
                                                  TextBlock.foreground accent ]
                                            yield! body ] ]
                            ) ]
                  ) ]
            :> IView

        let turningPointCard =
            match matchReview.Causes with
            | top :: _ ->
                let minute = FootballEngine.Core.Match.MatchReport.minuteLabel report.Clock top.At

                digestCard
                    $"{tr TranslationKey.DigestTurningPoint} · {minute}"
                    Theme.Accent
                    [ text 14.0 Theme.TextMain (CausePhrases.sentence gs fixture report.Clock top.Cause)
                      if hasRecording then
                          button (tr TranslationKey.CauseWatch) false true (fun () ->
                              let lead =
                                  causeLeadSeconds
                                  * FootballEngine.Core.Match.SimulationClock.defaultClock.SubTicksPerSecond
                                  * 1<FootballEngine.Core.Match.subtick>

                              dispatch (
                                  LiveMsg(
                                      LiveMsg.OpenReplay(
                                          matchId,
                                          max 0<FootballEngine.Core.Match.subtick> (top.At - lead)
                                      )
                                  )
                              )) ]
            | [] ->
                digestCard
                    (tr TranslationKey.DigestTurningPoint)
                    Theme.Accent
                    [ text 14.0 Theme.TextSub (tr TranslationKey.CauseNone) ]

        let edgeVerdict =
            let xgDiff = ours.XG - theirs.XG

            if ours.Goals > theirs.Goals && xgDiff < -0.25 then
                tr TranslationKey.DigestVerdictClinical
            elif xgDiff >= 0.45 then
                tr TranslationKey.DigestVerdictDominated
            elif xgDiff <= -0.45 then
                tr TranslationKey.DigestVerdictOutplayed
            else
                tr TranslationKey.DigestVerdictEven

        let edgeCard =
            let possOurs = int (System.Math.Round(ours.Possession * 100.0))
            let possTheirs = 100 - possOurs

            digestCard
                (tr TranslationKey.DigestChanceEdge)
                Theme.Info
                [ text
                      15.0
                      Theme.TextMain
                      $"xG {ours.XG:F2} – {theirs.XG:F2}  ·  {ours.OnTarget}/{ours.Shots} vs {theirs.OnTarget}/{theirs.Shots}"
                  text 13.0 Theme.TextSub $"{tr TranslationKey.MatchPossession}: {possOurs}%% – {possTheirs}%%"
                  text 13.0 Theme.TextSub edgeVerdict ]

        let standingLine =
            gs.Competitions
            |> Map.tryFind state.SelectedLeagueId
            |> Option.bind (fun comp ->
                let ranked = Competition.rankedStandings comp

                ranked
                |> List.tryFindIndex (fun (id, _) -> id = gs.UserClubId)
                |> Option.map (fun idx ->
                    let _, row = ranked[idx]
                    let gd = row.GoalsFor - row.GoalsAgainst
                    let gdText = if gd > 0 then $"+{gd}" else string gd

                    Localization.resolve
                        TranslationKey.DigestLeagueStanding
                        [ "rank", string (idx + 1); "points", string row.Points; "gd", gdText ]))

        let nextFixtureLine =
            match GameState.getUserNextFixture gs with
            | Some(_, nextFix) ->
                let oppId =
                    if nextFix.HomeClubId = gs.UserClubId then
                        nextFix.AwayClubId
                    else
                        nextFix.HomeClubId

                let oppName =
                    gs.Clubs |> Map.tryFind oppId |> Option.map _.Name |> Option.defaultValue "—"

                Localization.resolve
                    TranslationKey.DigestNextFixture
                    [ "opponent", oppName; "date", date nextFix.ScheduledDate ]
            | None -> tr TranslationKey.DigestNoNextFixture

        let impactCard =
            digestCard
                (tr TranslationKey.DigestCareerImpact)
                Theme.Hot
                [ match standingLine with
                  | Some line -> text 15.0 Theme.TextMain line
                  | None -> ()
                  text 13.0 Theme.TextSub nextFixtureLine ]

        Grid.create
            [ Grid.columnDefinitions "*, 12, *, 12, *"
              Grid.children
                  [ ContentControl.create [ Grid.column 0; ContentControl.content turningPointCard ]
                    ContentControl.create [ Grid.column 2; ContentControl.content edgeCard ]
                    ContentControl.create [ Grid.column 4; ContentControl.content impactCard ] ] ]
        :> IView

    let review (state: State) matchId dispatch =
        match state.Mode with
        | InGame(gs, _) ->
            let pending =
                state.Match.PendingResult
                |> Option.filter (fun result -> result.MatchId = matchId)

            let fixture =
                gs.Competitions
                |> Map.toSeq
                |> Seq.tryPick (fun (_, competition) -> Map.tryFind matchId competition.Fixtures)

            let hasRecording = Map.containsKey matchId state.WorldClock.MatchExecutions

            let result =
                match pending, fixture with
                | Some result, _ -> Some((result.HomeScore, result.AwayScore), Some result.Review)
                | None, Some fixture when fixture.Played ->
                    Some(
                        (fixture.HomeScore |> Option.defaultValue 0, fixture.AwayScore |> Option.defaultValue 0),
                        fixture.Review
                    )
                | _ -> None

            let status =
                tr (
                    if pending.IsSome then
                        TranslationKey.ResultAwaitingConfirmation
                    else
                        TranslationKey.ResultRecorded
                )

            let header =
                match fixture, result with
                | Some fixture, Some(score, matchReview) ->
                    [ scoreboard gs fixture (Some score) (matchReview |> Option.map _.Report) status ]
                // A review opened before kickoff has no result to show; it says so instead of a blank score.
                | Some fixture, None ->
                    [ text 22.0 Theme.TextMain (fixtureTitle gs fixture)
                      text 15.0 Theme.TextSub (tr TranslationKey.MatchNotPlayedYet) ]
                | None, _ -> [ text 16.0 Theme.Warning (tr TranslationKey.NoScheduledFixture) ]

            ScrollViewer.create
                [ ScrollViewer.content (
                      StackPanel.create
                          [ StackPanel.margin 24.0
                            StackPanel.spacing 16.0
                            StackPanel.children
                                [ Border.create
                                      [ Border.background Theme.BgCard
                                        Border.borderBrush Theme.BorderLight
                                        Border.borderThickness 1.0
                                        Border.cornerRadius Theme.RadiusLg
                                        Border.padding 24.0
                                        Border.child (
                                            StackPanel.create
                                                [ StackPanel.spacing 16.0
                                                  StackPanel.children
                                                      [ yield! header
                                                        match state.Match.Error with
                                                        | Some error -> text 13.0 Theme.Warning error
                                                        | None -> ()
                                                        actions
                                                            [ if pending.IsSome then
                                                                  button
                                                                      (tr TranslationKey.ConfirmMatchResult)
                                                                      true
                                                                      (not state.IsProcessing)
                                                                      (fun () ->
                                                                          dispatch (LiveMsg LiveMsg.ConfirmFinish))
                                                              elif result.IsNone then
                                                                  button
                                                                      (tr TranslationKey.PrepareNextMatch)
                                                                      true
                                                                      true
                                                                      (fun () ->
                                                                          dispatch (
                                                                              Navigate(Route.Match(matchId, Prematch))
                                                                          ))
                                                              else
                                                                  button
                                                                      (tr TranslationKey.NextMatchFast)
                                                                      true
                                                                      (canContinue state)
                                                                      (fun () -> dispatch (SimMsg AdvanceToNextEvent))

                                                                  button
                                                                      (continueLabel state)
                                                                      false
                                                                      (canContinue state)
                                                                      (fun () -> dispatch (SimMsg ContinueCareer))

                                                                  if hasRecording then
                                                                      button
                                                                          (tr TranslationKey.WatchReplay)
                                                                          false
                                                                          true
                                                                          (fun () ->
                                                                              dispatch (
                                                                                  LiveMsg(
                                                                                      LiveMsg.OpenReplay(
                                                                                          matchId,
                                                                                          0<FootballEngine.Core.Match.subtick>
                                                                                      )
                                                                                  )
                                                                              ))

                                                                  button
                                                                      (tr TranslationKey.ReviewLineup)
                                                                      false
                                                                      true
                                                                      (fun () ->
                                                                          dispatch (
                                                                              Navigate(
                                                                                  Route.Tactics TacticsRoute.Overview
                                                                              )
                                                                          ))
                                                              button
                                                                  (tr TranslationKey.ReturnHome)
                                                                  false
                                                                  true
                                                                  (fun () -> dispatch (Navigate Route.Home)) ] ] ]
                                        ) ]
                                  match fixture, result with
                                  | Some fixture, Some(_, Some matchReview) ->
                                      causalDigestStrip state gs fixture matchReview hasRecording matchId dispatch

                                      causesPanel
                                          gs
                                          fixture
                                          matchReview.Report.Clock
                                          matchReview.Causes
                                          hasRecording
                                          matchId
                                          dispatch

                                      yield! MatchReportView.sections gs fixture matchReview.Report
                                  | _ -> () ] ]
                  ) ]
            :> IView
        | _ -> Border.create [] :> IView

    let preparation (state: State) matchId dispatch =
        match state.Mode with
        | InGame(gs, _) ->
            let fixture =
                gs.Competitions
                |> Map.toSeq
                |> Seq.tryPick (fun (_, competition) -> Map.tryFind matchId competition.Fixtures)

            let readiness = CareerFlow.lineupReadiness gs

            let canStart =
                not state.IsProcessing
                && readiness.IsReady
                && (fixture
                    |> Option.exists (fun fixture ->
                        not fixture.Played
                        && fixture.ScheduledDate.Date = gs.CurrentDate.Date
                        && MatchFixture.involves gs.UserClubId fixture))

            ScrollViewer.create
                [ ScrollViewer.content (
                      StackPanel.create
                          [ StackPanel.margin 24.0
                            StackPanel.spacing 16.0
                            StackPanel.children
                                [ panel
                                      (tr TranslationKey.BeforeKickoff)
                                      [ match fixture with
                                        | Some fixture -> scoreboard gs fixture None None ""
                                        | None -> text 16.0 Theme.Warning (tr TranslationKey.NoScheduledFixture)
                                        text 14.0 Theme.TextSub (tr TranslationKey.PreparationHint)
                                        yield! lineupDetails gs
                                        match TacticsSlice.Query.currentLineup gs with
                                        | Some lineup ->
                                            text
                                                14.0
                                                Theme.TextMain
                                                (Localization.resolve
                                                    TranslationKey.CurrentPlan
                                                    [ "formation", RivalCoachPresenter.formationLabel lineup.Formation ])
                                        | None -> ()
                                        actions
                                            [ button (tr TranslationKey.StartPreparedMatch) true canStart (fun () ->
                                                  dispatch (Navigate(Route.Match(matchId, Live))))
                                              button (tr TranslationKey.ReviewLineup) false true (fun () ->
                                                  dispatch (Navigate(Route.Tactics TacticsRoute.Overview)))
                                              button (tr TranslationKey.ReturnHome) false true (fun () ->
                                                  dispatch (Navigate Route.Home)) ] ]
                                  match fixture with
                                  | Some fixture ->
                                      rivalCard
                                          gs
                                          (if fixture.HomeClubId = gs.UserClubId then
                                               fixture.AwayClubId
                                           else
                                               fixture.HomeClubId)
                                          dispatch
                                  | None -> () ] ]
                  ) ]
            :> IView
        | _ -> Border.create [] :> IView
