namespace FootballEngine.Components

open Avalonia.Controls
open Avalonia.Controls.Primitives
open Avalonia.Controls.Shapes
open Avalonia.Layout
open Avalonia.Media
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Types
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Client.Match3D
open FootballEngine.Client.Views.Components
open FootballEngine.Client.Views.MatchPitch
open FootballEngine.Domain
open FootballEngine.Icons
open FootballEngine.Core.Match
open FootballEngine.LiveMatch
open FootballEngine.Settings

module MatchViewer =
    let private panelWidth = 360.0

    let private tr key = Localization.resolve key []

    let private shiftKey shift =
        match shift with
        | ManagerShift.ChaseGame -> TranslationKey.MatchShiftChaseGame
        | ManagerShift.AllOut -> TranslationKey.MatchShiftAllOut
        | ManagerShift.ProtectLead -> TranslationKey.MatchShiftProtectLead
        | ManagerShift.WeatherStorm -> TranslationKey.MatchShiftWeatherStorm
        | ManagerShift.TakeInitiative -> TranslationKey.MatchShiftTakeInitiative
        | ManagerShift.BackToPlan -> TranslationKey.MatchShiftBackToPlan
        | ManagerShift.RedCardReshape -> TranslationKey.MatchShiftRedCardReshape

    let private keyMomentText reason =
        match reason with
        | GoalScored true -> tr TranslationKey.MatchKeyOurGoal
        | GoalScored false -> tr TranslationKey.MatchKeyRivalGoal
        | RedCardShown(name, true) -> Localization.resolve TranslationKey.MatchKeyOurRed [ "name", name ]
        | RedCardShown(name, false) -> Localization.resolve TranslationKey.MatchKeyRivalRed [ "name", name ]
        | PlayerTiring(name, condition) ->
            Localization.resolve TranslationKey.MatchKeyTiring [ "name", name; "condition", string condition ]
        | RivalChange "" -> tr TranslationKey.MatchKeyRivalApproach
        | RivalChange change -> Localization.resolve TranslationKey.MatchKeyRivalSub [ "change", change ]
        | RivalShift shift -> tr (shiftKey shift)

    let private statusText status =
        match status with
        | Connecting -> tr TranslationKey.MatchStatusConnecting
        | Preparing -> tr TranslationKey.MatchStatusPreparing
        | Live _ -> tr TranslationKey.MatchStatusLive
        | Cruising -> tr TranslationKey.MatchStatusFastForward
        | Seeking -> tr TranslationKey.MatchSeeking
        | Paused
        | KeyMomentStop _ -> tr TranslationKey.MatchStatusPaused
        | AwaitingDecision _ -> tr TranslationKey.MatchStatusDecision
        | HalfTime -> tr TranslationKey.MatchStatusHalfTime
        | Finished -> tr TranslationKey.MatchStatusFullTime
        | Failed message -> Localization.resolve TranslationKey.MatchStatusFailed [ "message", message ]

    let private statusColor status =
        match status with
        | Failed _ -> Theme.Negative
        | Preparing
        | Connecting
        | Seeking
        | AwaitingDecision _ -> Theme.Warning
        | Paused
        | KeyMomentStop _
        | HalfTime
        | Finished -> Theme.TextSub
        | _ -> Theme.Accent

    let private commentaryKey key =
        match key with
        | "match.commentary.goal.assisted" -> Some TranslationKey.MatchCommGoalAssisted
        | "match.commentary.goal" -> Some TranslationKey.MatchCommGoal
        | "match.commentary.shot.saved" -> Some TranslationKey.MatchCommShotSaved
        | "match.commentary.shot.blocked" -> Some TranslationKey.MatchCommShotBlocked
        | "match.commentary.shot" -> Some TranslationKey.MatchCommShot
        | "match.commentary.yellow" -> Some TranslationKey.MatchCommYellow
        | "match.commentary.red" -> Some TranslationKey.MatchCommRed
        | "match.commentary.injury" -> Some TranslationKey.MatchCommInjury
        | "match.commentary.substitution" -> Some TranslationKey.MatchCommSubstitution
        | "match.commentary.var.overturned" -> Some TranslationKey.MatchCommVarOverturned
        | "match.commentary.var.stands" -> Some TranslationKey.MatchCommVarStands
        | "match.commentary.halftime" -> Some TranslationKey.MatchCommHalfTime
        | "match.commentary.fulltime" -> Some TranslationKey.MatchCommFullTime
        | "match.commentary.foul" -> Some TranslationKey.MatchCommFoul
        | "match.commentary.offside" -> Some TranslationKey.MatchCommOffside
        | _ -> None

    let private commentaryText (entry: CommentaryEntry) =
        match commentaryKey entry.LocalizationKey with
        | Some key -> Localization.resolve key (Map.toList entry.Arguments)
        | None -> entry.Text

    let private isHomeUser (live: LiveMatchState) =
        live.Fixture.UserClubId = live.Fixture.Home.ClubId

    let private userSquad (live: LiveMatchState) =
        if isHomeUser live then
            live.Squads.Home
        else
            live.Squads.Away

    let private userLineup (live: LiveMatchState) =
        if isHomeUser live then
            live.Fixture.HomeLineup
        else
            live.Fixture.AwayLineup

    let private playerName (live: LiveMatchState) playerId =
        live.Fixture.PlayerNames |> Map.tryFind playerId |> Option.defaultValue ""

    let private isGoalkeeper (live: LiveMatchState) playerId =
        Array.append live.Fixture.HomeLineup.Players live.Fixture.AwayLineup.Players
        |> Array.exists (fun player -> player.Id = playerId && player.IsGoalkeeper)

    /// Kit colours arrive packed 0xFFRRGGBB; zero means the club has none and the theme colour stands in.
    /// A dark kit is lifted halfway to white, or a black bar would vanish on the night panels.
    let private clubColor (packed: uint32) fallback =
        if packed = 0u then
            fallback
        else
            let channel shift = float ((packed >>> shift) &&& 255u)
            let r, g, b = channel 16, channel 8, channel 0
            let luminance = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0

            let lift value =
                if luminance < 0.25 then (value + 255.0) / 2.0 else value

            sprintf "#%02X%02X%02X" (int (lift r)) (int (lift g)) (int (lift b))

    let private homeColor (live: LiveMatchState) =
        clubColor live.Fixture.Home.PrimaryColor Theme.Accent

    let private awayColor (live: LiveMatchState) =
        let away = clubColor live.Fixture.Away.PrimaryColor Theme.Info
        // Two clubs in the same colour would make every paired bar unreadable.
        if away = homeColor live then Theme.Info else away

    let private canManage (live: LiveMatchState) =
        live.Source = LiveSession && live.Status <> Finished

    let private submit (live: LiveMatchState) (dispatch: Msg -> unit) payload =
        dispatch (
            LiveMsg(
                LiveMsg.CommandSubmitted
                    { CommandId = MatchCommandId live.NextCommandId
                      SessionId = live.SessionId
                      ExpectedRevision = live.Revision
                      IssuedAt = live.Clock.Elapsed
                      Payload = payload }
            )
        )

    let private isOpen (pending: PendingCommand) =
        match pending.Lifecycle with
        | Queued
        | Accepted _ -> true
        | Applied _
        | Rejected _ -> false

    /// The plan as the manager last set it. Every tactical command sets absolute values, so replaying the ones the
    /// engine has not rejected over the published plan shows a change at once instead of after the next publication.
    let private plannedTactics (live: LiveMatchState) =
        live.PendingCommands
        |> Map.toList
        |> List.sortBy (fst >> LiveMatchCommand.idValue)
        |> List.filter (fun (_, pending) ->
            match pending.Lifecycle with
            | Rejected _ -> false
            | _ -> true)
        |> List.fold
            (fun (plan: TacticsConfig) (_, pending) ->
                match pending.Command.Payload with
                | ChangeFormation formation ->
                    { plan with
                        Formation = string formation }
                | SetTacticalDial(instruction, level) -> TacticsConfig.withLevel instruction level plan
                | SetMarking marking -> { plan with Marking = marking }
                | SetMovement movement -> { plan with Movement = movement }
                | ApplyPlaybook playbook ->
                    TacticalPlaybook.values playbook
                    |> List.fold (fun plan (instruction, level) -> TacticsConfig.withLevel instruction level plan) plan
                | _ -> plan)
            (userSquad live).Tactics

    let private pendingSubstitutions (live: LiveMatchState) =
        live.PendingCommands
        |> Map.toList
        |> List.choose (fun (_, pending) ->
            match pending.Command.Payload with
            | ConfirmSubstitution change when isOpen pending -> Some change
            | _ -> None)

    // ── Building blocks ─────────────────────────────────────────────

    let private sectionTitle (text: string) : IView =
        TextBlock.create
            [ TextBlock.text (text.ToUpperInvariant())
              TextBlock.fontSize 12.0
              TextBlock.fontWeight FontWeight.Bold
              TextBlock.foreground Theme.TextMuted
              TextBlock.margin (0.0, 4.0, 0.0, 2.0) ]

    let private hint (text: string) : IView =
        TextBlock.create
            [ TextBlock.text text
              TextBlock.fontSize 12.0
              TextBlock.foreground Theme.TextDim
              TextBlock.textWrapping TextWrapping.Wrap ]

    let private card (children: IView list) : IView =
        Border.create
            [ Border.background Theme.BgCard
              Border.borderBrush Theme.Border
              Border.borderThickness 1.0
              Border.cornerRadius Theme.RadiusMd
              Border.padding (12.0, 10.0)
              Border.child (StackPanel.create [ StackPanel.spacing 8.0; StackPanel.children children ]) ]

    let private chip (text: string) (selected: bool) (enabled: bool) onClick : IView =
        Button.create
            [ Button.content text
              Button.isEnabled enabled
              Button.background (if selected then Theme.Accent else Theme.BgElevated)
              Button.foreground (if selected then Theme.OnAccent else Theme.TextSub)
              Button.borderBrush (if selected then Theme.Accent else Theme.BorderLight)
              Button.borderThickness 1.0
              Button.cornerRadius Theme.RadiusPill
              Button.padding (12.0, 5.0)
              Button.margin (0.0, 0.0, 6.0, 6.0)
              Button.fontSize 12.0
              Button.fontWeight FontWeight.SemiBold
              Button.onClick (fun _ -> onClick ()) ]
        :> IView

    let private conditionColor (condition: float32) =
        if condition >= 0.7f then Theme.Success
        elif condition >= 0.45f then Theme.Warning
        else Theme.Danger

    let private conditionBar (condition: float32) : IView =
        let filled = float (max 0.0f (min 1.0f condition))

        Grid.create
            [ Grid.width 64.0
              Grid.height 6.0
              Grid.verticalAlignment VerticalAlignment.Center
              Grid.columnDefinitions $"{filled}*, {1.0 - filled}*"
              ToolTip.tip $"{tr TranslationKey.MatchEnergy} {int (filled * 100.0)}%%"
              Grid.children
                  [ Border.create [ Border.background Theme.Border; Border.cornerRadius 3.0; Grid.columnSpan 2 ]
                    Border.create
                        [ Grid.column 0
                          Border.background (conditionColor condition)
                          Border.cornerRadius 3.0 ] ] ]

    let private yellowCard: IView =
        Border.create
            [ Border.width 9.0
              Border.height 12.0
              Border.cornerRadius 2.0
              Border.background "#F5C518"
              Border.verticalAlignment VerticalAlignment.Center ]

    let private redCard: IView =
        Border.create
            [ Border.width 9.0
              Border.height 12.0
              Border.cornerRadius 2.0
              Border.background Theme.Danger
              Border.verticalAlignment VerticalAlignment.Center ]

    let private tag (text: string) (color: string) : IView =
        Border.create
            [ Border.background (Theme.withAlpha "30" color)
              Border.cornerRadius Theme.RadiusXs
              Border.padding (5.0, 1.0)
              Border.verticalAlignment VerticalAlignment.Center
              Border.child (
                  TextBlock.create
                      [ TextBlock.text text
                        TextBlock.fontSize 11.0
                        TextBlock.fontWeight FontWeight.Bold
                        TextBlock.foreground color ]
              ) ]

    /// One player row: name and state on the left, energy on the right. Clicking it runs `onClick` when given.
    let private playerRow (live: LiveMatchState) (player: LivePlayer) (detail: string option) onClick : IView =
        let statusTag =
            match player.Status with
            | Injured
            | InjuredOff -> Some(tag (tr TranslationKey.MatchPlayerInjured) Theme.Danger)
            | SentOff -> Some(tag (tr TranslationKey.MatchPlayerSentOff) Theme.Danger)
            | SubstitutedOff -> Some(tag (tr TranslationKey.MatchPlayerSubbedOff) Theme.TextMuted)
            | OnPitch
            | OnBench -> None

        let content =
            DockPanel.create
                [ DockPanel.lastChildFill true
                  DockPanel.children
                      [ StackPanel.create
                            [ DockPanel.dock Dock.Right
                              StackPanel.orientation Orientation.Horizontal
                              StackPanel.spacing 6.0
                              StackPanel.children
                                  [ if player.Status = SentOff then
                                        redCard
                                    elif player.Yellows > 0 then
                                        yellowCard
                                    conditionBar player.Condition
                                    TextBlock.create
                                        [ TextBlock.text $"{int (player.Condition * 100.0f)}"
                                          TextBlock.width 24.0
                                          TextBlock.textAlignment TextAlignment.Right
                                          TextBlock.fontSize 12.0
                                          TextBlock.foreground (conditionColor player.Condition)
                                          TextBlock.verticalAlignment VerticalAlignment.Center ] ] ]
                        StackPanel.create
                            [ StackPanel.spacing 1.0
                              StackPanel.children
                                  [ StackPanel.create
                                        [ StackPanel.orientation Orientation.Horizontal
                                          StackPanel.spacing 6.0
                                          StackPanel.children
                                              [ if isGoalkeeper live player.Id then
                                                    tag "GK" Theme.Info
                                                TextBlock.create
                                                    [ TextBlock.text (playerName live player.Id)
                                                      TextBlock.fontSize 13.0
                                                      TextBlock.fontWeight FontWeight.SemiBold
                                                      TextBlock.foreground (
                                                          match player.Status with
                                                          | OnPitch
                                                          | OnBench -> Theme.TextMain
                                                          | _ -> Theme.TextMuted
                                                      )
                                                      TextBlock.textTrimming TextTrimming.CharacterEllipsis
                                                      TextBlock.verticalAlignment VerticalAlignment.Center ]
                                                match statusTag with
                                                | Some view -> view
                                                | None -> () ] ]
                                    match detail with
                                    | Some text ->
                                        TextBlock.create
                                            [ TextBlock.text text
                                              TextBlock.fontSize 11.0
                                              TextBlock.foreground Theme.TextDim ]
                                    | None -> () ] ] ] ]

        match onClick with
        | Some action ->
            Button.create
                [ Button.content content
                  Button.horizontalAlignment HorizontalAlignment.Stretch
                  Button.horizontalContentAlignment HorizontalAlignment.Stretch
                  Button.background Theme.BgCard
                  Button.borderBrush Theme.Border
                  Button.borderThickness 1.0
                  Button.cornerRadius Theme.RadiusSm
                  Button.padding (10.0, 7.0)
                  Button.margin (0.0, 0.0, 0.0, 4.0)
                  Button.onClick (fun _ -> action ()) ]
            :> IView
        | None ->
            Border.create
                [ Border.background Theme.BgCard
                  Border.borderBrush Theme.Border
                  Border.borderThickness 1.0
                  Border.cornerRadius Theme.RadiusSm
                  Border.padding (10.0, 7.0)
                  Border.margin (0.0, 0.0, 0.0, 4.0)
                  Border.child content ]
            :> IView

    let private playerDetail (player: LivePlayer) =
        Localization.resolve
            TranslationKey.MatchPlayerLine
            [ "passes", $"{player.PassesCompleted}/{player.PassesMade}"
              "shots", string player.Shots
              "duels", string player.DuelsWon ]

    // ── Overview: paired statistics, quick plans and commentary ─────

    let private statRow (live: LiveMatchState) (label: string) (home: float) (away: float) (format: float -> string) =
        // A side with nothing to measure yet (no passes) shows a dash and leaves the bar neutral, not a false 0%.
        let measured value =
            if System.Double.IsNaN value then 0.0 else value

        let shown value =
            if System.Double.IsNaN value then "-" else format value

        let total = measured home + measured away

        let homeShare, awayShare =
            if total <= 0.0 then
                1.0, 1.0
            else
                measured home, measured away

        let leader value other =
            if value > other then FontWeight.Bold else FontWeight.Normal

        StackPanel.create
            [ StackPanel.spacing 4.0
              StackPanel.children
                  [ Grid.create
                        [ Grid.columnDefinitions "60, *, 60"
                          Grid.children
                              [ TextBlock.create
                                    [ Grid.column 0
                                      TextBlock.text (shown home)
                                      TextBlock.fontSize 14.0
                                      TextBlock.fontWeight (leader home away)
                                      TextBlock.foreground Theme.TextMain ]
                                TextBlock.create
                                    [ Grid.column 1
                                      TextBlock.text label
                                      TextBlock.fontSize 11.0
                                      TextBlock.fontWeight FontWeight.SemiBold
                                      TextBlock.foreground Theme.TextMuted
                                      TextBlock.horizontalAlignment HorizontalAlignment.Center
                                      TextBlock.verticalAlignment VerticalAlignment.Center ]
                                TextBlock.create
                                    [ Grid.column 2
                                      TextBlock.text (shown away)
                                      TextBlock.fontSize 14.0
                                      TextBlock.fontWeight (leader away home)
                                      TextBlock.foreground Theme.TextMain
                                      TextBlock.horizontalAlignment HorizontalAlignment.Right ] ] ]
                    Grid.create
                        [ Grid.height 5.0
                          Grid.columnDefinitions $"{homeShare}*, 3, {awayShare}*"
                          Grid.children
                              [ Border.create
                                    [ Grid.column 0
                                      Border.cornerRadius 2.5
                                      Border.background (if total <= 0.0 then Theme.Border else homeColor live) ]
                                Border.create
                                    [ Grid.column 2
                                      Border.cornerRadius 2.5
                                      Border.background (if total <= 0.0 then Theme.Border else awayColor live) ] ] ] ] ]
        :> IView

    let private statsCard (live: LiveMatchState) =
        let home = live.Metrics.Home
        let away = live.Metrics.Away
        let count (value: float) = string (int value)
        let percent (value: float) = $"{int (System.Math.Round value)}%%"

        let accuracy (stats: TeamStats) =
            if stats.Passes = 0 then
                nan
            else
                100.0 * float stats.PassesCompleted / float stats.Passes

        let possession =
            let touches = home.Touches + away.Touches

            if touches = 0 then
                50.0, 50.0
            else
                let share = 100.0 * float home.Touches / float touches
                share, 100.0 - share

        card
            [ Grid.create
                  [ Grid.columnDefinitions "*, *"
                    Grid.children
                        [ TextBlock.create
                              [ Grid.column 0
                                TextBlock.text live.Fixture.Home.ShortName
                                TextBlock.fontSize 12.0
                                TextBlock.fontWeight FontWeight.Bold
                                TextBlock.foreground (homeColor live)
                                TextBlock.textTrimming TextTrimming.CharacterEllipsis ]
                          TextBlock.create
                              [ Grid.column 1
                                TextBlock.text live.Fixture.Away.ShortName
                                TextBlock.fontSize 12.0
                                TextBlock.fontWeight FontWeight.Bold
                                TextBlock.foreground (awayColor live)
                                TextBlock.textTrimming TextTrimming.CharacterEllipsis
                                TextBlock.horizontalAlignment HorizontalAlignment.Right ] ] ]
              statRow live (tr TranslationKey.MatchPossession) (fst possession) (snd possession) percent
              statRow live (tr TranslationKey.MatchShots) (float home.Shots) (float away.Shots) count
              statRow live (tr TranslationKey.MatchOnTarget) (float home.OnTarget) (float away.OnTarget) count
              statRow live (tr TranslationKey.MatchExpectedGoals) home.XgSum away.XgSum (sprintf "%.2f")
              statRow live (tr TranslationKey.MatchPassAccuracy) (accuracy home) (accuracy away) percent
              statRow live (tr TranslationKey.MatchCorners) (float home.Corners) (float away.Corners) count
              statRow live (tr TranslationKey.MatchFouls) (float home.Fouls) (float away.Fouls) count
              statRow live (tr TranslationKey.MatchOffsides) (float home.Offsides) (float away.Offsides) count ]

    /// Cumulative xG as steps over match time, with each goal pinned to the line of the side that scored. It shows
    /// who has been creating, which the final numbers alone hide (a side can lead on xG and still have been second
    /// best for the last half hour).
    let private chanceFlow (live: LiveMatchState) =
        let width, height = 296.0, 92.0
        let ticksPerMinute = float (60 * SimulationClock.defaultClock.SubTicksPerSecond)
        let minuteOf (tick: int<subtick>) = float tick / ticksPerMinute
        let now = minuteOf live.Clock.Elapsed
        let span = max 90.0 now

        let series side =
            live.Chances
            |> List.filter (fun chance -> chance.Side = side)
            |> List.scan (fun (_, total) chance -> minuteOf chance.Tick, total + chance.Xg) (0.0, 0.0)

        let home, away = series ClubSide.Home, series ClubSide.Away
        let top = max 1.0 (1.15 * (List.map snd (home @ away) |> List.fold max 0.0))
        let x minute = width * minute / span
        let y value = height - height * value / top

        let line (points: (float * float) list) (color: string) : IView =
            let last = snd (List.last points)

            let steps =
                points
                |> List.pairwise
                |> List.collect (fun ((_, before), (minute, after)) ->
                    [ Avalonia.Point(x minute, y before); Avalonia.Point(x minute, y after) ])

            Polyline.create
                [ Polyline.points (
                      [ Avalonia.Point(0.0, height) ]
                      @ steps
                      @ [ Avalonia.Point(x (min now span), y last) ]
                  )
                  Shape.stroke color
                  Shape.strokeThickness 2.0 ]

        let valueAt (points: (float * float) list) minute =
            points
            |> List.filter (fun (at, _) -> at <= minute)
            |> List.tryLast
            |> Option.map snd
            |> Option.defaultValue 0.0

        let goal (scored: LiveGoal) : IView =
            let minute = minuteOf scored.Tick

            let points, color =
                if scored.Side = ClubSide.Home then
                    home, homeColor live
                else
                    away, awayColor live

            let scorer =
                scored.Scorer
                |> Option.bind (fun id -> live.Fixture.PlayerNames |> Map.tryFind id)
                |> Option.defaultValue ""

            Ellipse.create
                [ Canvas.left (x minute - 5.0)
                  Canvas.top (y (valueAt points minute) - 5.0)
                  Shape.width 10.0
                  Shape.height 10.0
                  Shape.fill color
                  Shape.stroke Theme.TextMain
                  Shape.strokeThickness 2.0
                  ToolTip.tip $"{int minute + 1}' {scorer}" ]

        // The running total sits where the line ends, so the chart reads without a legend.
        let total (points: (float * float) list) (color: string) : IView =
            let value = snd (List.last points)

            TextBlock.create
                [ Canvas.left (min (x (min now span) + 4.0) (width - 26.0))
                  Canvas.top (y value - 15.0)
                  TextBlock.text (sprintf "%.2f" value)
                  TextBlock.fontSize 10.0
                  TextBlock.fontWeight FontWeight.Bold
                  TextBlock.foreground color ]

        let label text left : IView =
            TextBlock.create
                [ Canvas.left left
                  Canvas.top (height + 4.0)
                  TextBlock.text text
                  TextBlock.fontSize 10.0
                  TextBlock.foreground Theme.TextDim ]

        card
            [ sectionTitle (tr TranslationKey.MatchChanceFlow)
              Canvas.create
                  [ Canvas.width width
                    Canvas.height (height + 18.0)
                    Canvas.children
                        [ Rectangle.create
                              [ Canvas.left 0.0
                                Canvas.top height
                                Shape.width width
                                Shape.height 1.0
                                Shape.fill Theme.Border ]
                          Rectangle.create
                              [ Canvas.left (x 45.0)
                                Canvas.top 0.0
                                Shape.width 1.0
                                Shape.height height
                                Shape.fill Theme.Border ]
                          label "0'" 0.0
                          label "45'" (x 45.0 - 8.0)
                          label $"{int span}'" (width - 18.0)
                          line away (awayColor live)
                          line home (homeColor live)
                          total away (awayColor live)
                          total home (homeColor live)
                          yield! live.Goals |> List.map goal ] ] ]

    let private quickPlans (live: LiveMatchState) dispatch =
        let ours, theirs =
            if isHomeUser live then
                live.Score
            else
                snd live.Score, fst live.Score

        let recommended playbook =
            match playbook with
            | TacticalPlaybook.ProtectLead -> ours > theirs
            | TacticalPlaybook.ChaseGoal -> ours < theirs
            | _ -> false

        StackPanel.create
            [ StackPanel.spacing 6.0
              StackPanel.children
                  [ sectionTitle (tr TranslationKey.MatchQuickPlans)
                    yield!
                        TacticalPlaybook.all
                        |> List.map (fun playbook ->
                            let keys = TacticsText.playbook playbook

                            Button.create
                                [ Button.horizontalAlignment HorizontalAlignment.Stretch
                                  Button.horizontalContentAlignment HorizontalAlignment.Stretch
                                  Button.isEnabled (canManage live)
                                  Button.background (
                                      if recommended playbook then
                                          Theme.withAlpha "26" Theme.Accent
                                      else
                                          Theme.BgCard
                                  )
                                  Button.borderBrush (if recommended playbook then Theme.Accent else Theme.Border)
                                  Button.borderThickness 1.0
                                  Button.cornerRadius Theme.RadiusSm
                                  Button.padding (10.0, 7.0)
                                  ToolTip.tip (tr keys.Summary)
                                  Button.onClick (fun _ -> submit live dispatch (ApplyPlaybook playbook))
                                  Button.content (
                                      StackPanel.create
                                          [ StackPanel.spacing 2.0
                                            StackPanel.children
                                                [ TextBlock.create
                                                      [ TextBlock.text (tr keys.Name)
                                                        TextBlock.fontSize 13.0
                                                        TextBlock.fontWeight FontWeight.SemiBold
                                                        TextBlock.foreground Theme.TextMain ]
                                                  TextBlock.create
                                                      [ TextBlock.text (tr keys.Summary)
                                                        TextBlock.fontSize 11.0
                                                        TextBlock.foreground Theme.TextDim
                                                        TextBlock.textWrapping TextWrapping.Wrap ] ] ]
                                  ) ]
                            :> IView) ] ]
        :> IView

    let private commentaryFeed (live: LiveMatchState) =
        let entries =
            live.Commentary
            |> List.filter (fun entry -> entry.Importance <> Routine)
            |> List.rev
            |> List.truncate 14

        StackPanel.create
            [ StackPanel.spacing 6.0
              StackPanel.children
                  [ sectionTitle (tr TranslationKey.MatchCommentary)
                    if entries.IsEmpty then
                        hint (tr TranslationKey.MatchCommentaryEmpty)
                    else
                        yield!
                            entries
                            |> List.map (fun entry ->
                                let critical = entry.Importance = Critical

                                Grid.create
                                    [ Grid.columnDefinitions "36, *"
                                      Grid.children
                                          [ TextBlock.create
                                                [ Grid.column 0
                                                  TextBlock.text
                                                      $"{int (SimulationClock.toMatchMinute entry.Tick) + 1}'"
                                                  TextBlock.fontSize 12.0
                                                  TextBlock.fontWeight FontWeight.Bold
                                                  TextBlock.foreground (
                                                      if critical then Theme.Accent else Theme.TextMuted
                                                  ) ]
                                            TextBlock.create
                                                [ Grid.column 1
                                                  TextBlock.text (commentaryText entry)
                                                  TextBlock.fontSize 13.0
                                                  TextBlock.fontWeight (
                                                      if critical then FontWeight.SemiBold else FontWeight.Normal
                                                  )
                                                  TextBlock.foreground (
                                                      if critical then Theme.TextMain else Theme.TextSub
                                                  )
                                                  TextBlock.textWrapping TextWrapping.Wrap ] ] ]
                                :> IView) ] ]
        :> IView

    let private overviewPanel (live: LiveMatchState) dispatch =
        [ statsCard live
          chanceFlow live
          if canManage live then
              quickPlans live dispatch
          commentaryFeed live ]

    // ── Tactics: formation, dials, marking and movement ─────────────

    let private levelNames =
        [| TranslationKey.Level1
           TranslationKey.Level2
           TranslationKey.Level3
           TranslationKey.Level4
           TranslationKey.Level5 |]

    let private dial (live: LiveMatchState) dispatch (plan: TacticsConfig) (instruction: Instruction) : IView =
        let current = TacticsConfig.level instruction plan
        let levels = TacticalInstructions.MaxLevel + 1

        let step level : IView =
            Button.create
                [ Grid.column level
                  Button.height 22.0
                  Button.margin (0.0, 0.0, (if level < levels - 1 then 4.0 else 0.0), 0.0)
                  Button.horizontalAlignment HorizontalAlignment.Stretch
                  Button.cornerRadius Theme.RadiusXs
                  Button.borderThickness 0.0
                  Button.isEnabled (canManage live)
                  Button.background (
                      if level <= current then
                          Theme.withAlpha (sprintf "%02X" (115 + level * 35)) Theme.Accent
                      else
                          Theme.Border
                  )
                  ToolTip.tip (tr levelNames[level])
                  Button.onClick (fun _ ->
                      if level <> current then
                          submit live dispatch (SetTacticalDial(instruction, level))) ]
            :> IView

        StackPanel.create
            [ StackPanel.spacing 5.0
              ToolTip.tip (tr (TacticsText.instructionDescription instruction))
              StackPanel.children
                  [ DockPanel.create
                        [ DockPanel.children
                              [ TextBlock.create
                                    [ DockPanel.dock Dock.Right
                                      TextBlock.text (tr levelNames[current])
                                      TextBlock.fontSize 12.0
                                      TextBlock.foreground Theme.TextMuted ]
                                TextBlock.create
                                    [ TextBlock.text (tr (TacticsText.instruction instruction))
                                      TextBlock.fontSize 13.0
                                      TextBlock.fontWeight FontWeight.SemiBold
                                      TextBlock.foreground Theme.TextMain ] ] ]
                    Grid.create
                        [ Grid.columnDefinitions (String.concat ", " (List.replicate levels "*"))
                          Grid.children [ for level in 0 .. levels - 1 -> step level ] ] ] ]

    let private tacticsPanel (live: LiveMatchState) dispatch =
        let plan = plannedTactics live
        let enabled = canManage live

        // When a change lands matters more than the rest of the panel, so it is read before the first click.
        [ hint (tr TranslationKey.MatchTacticsHint)
          card
              [ sectionTitle (tr TranslationKey.TacticsFormation)
                WrapPanel.create
                    [ WrapPanel.children
                          [ for formation in FormationLineups.all ->
                                chip
                                    (RivalCoachPresenter.formationLabel formation)
                                    (string formation = plan.Formation)
                                    enabled
                                    (fun () ->
                                        if string formation <> plan.Formation then
                                            submit live dispatch (ChangeFormation formation)) ] ] ]
          card
              [ sectionTitle (tr TranslationKey.TacticsHowWePlay)
                yield! TacticalInstructions.all |> List.map (dial live dispatch plan) ]
          card
              [ sectionTitle (tr TranslationKey.TacticsMarking)
                WrapPanel.create
                    [ WrapPanel.children
                          [ for marking in [ Marking.Zonal; Marking.Mixed; Marking.ManToMan ] ->
                                chip (tr (TacticsText.marking marking)) (marking = plan.Marking) enabled (fun () ->
                                    if marking <> plan.Marking then
                                        submit live dispatch (SetMarking marking)) ] ]
                sectionTitle (tr TranslationKey.TacticsMovement)
                WrapPanel.create
                    [ WrapPanel.children
                          [ for movement in [ Movement.Fixed; Movement.Free ] ->
                                chip (tr (TacticsText.movement movement)) (movement = plan.Movement) enabled (fun () ->
                                    if movement <> plan.Movement then
                                        submit live dispatch (SetMovement movement)) ] ] ] ]

    // ── Players and substitutions ───────────────────────────────────

    let private playersPanel (live: LiveMatchState) dispatch =
        let squad = userSquad live

        let select (player: LivePlayer) =
            Some(fun () ->
                let next =
                    if live.Ui.SelectedPlayerId = Some player.Id then
                        None
                    else
                        Some player.Id

                dispatch (LiveMsg(LiveMsg.SelectPlayer next)))

        let onPitch = squad.Players |> Array.filter (fun player -> player.Status = OnPitch)

        let others = squad.Players |> Array.filter (fun player -> player.Status <> OnPitch)

        [ sectionTitle (tr TranslationKey.MatchYourTeam)
          yield!
              onPitch
              |> Array.map (fun player -> playerRow live player (Some(playerDetail player)) (select player))
          sectionTitle (tr TranslationKey.MatchPlayerOnBench)
          yield!
              others
              |> Array.map (fun player ->
                  let detail =
                      if player.UsedIncoming || player.Status <> OnBench then
                          Some(playerDetail player)
                      else
                          None

                  playerRow live player detail (select player)) ]

    let private substitutionsPanel (live: LiveMatchState) dispatch =
        let squad = userSquad live
        let pending = pendingSubstitutions live
        let maxSubs = live.Fixture.SubstitutionRules.MaxSubstitutions
        let used = squad.SubstitutionsUsed + pending.Length

        let committed id =
            pending
            |> List.exists (fun change -> change.Outgoing = id || change.Incoming = id)

        let header =
            DockPanel.create
                [ DockPanel.children
                      [ TextBlock.create
                            [ DockPanel.dock Dock.Right
                              TextBlock.text (
                                  Localization.resolve
                                      TranslationKey.MatchSubsUsed
                                      [ "used", string squad.SubstitutionsUsed; "max", string maxSubs ]
                              )
                              TextBlock.fontSize 12.0
                              TextBlock.fontWeight FontWeight.Bold
                              TextBlock.foreground (if used >= maxSubs then Theme.Warning else Theme.TextSub) ]
                        sectionTitle (tr TranslationKey.MatchSubstitutions) ] ]
            :> IView

        let waiting =
            pending
            |> List.map (fun change ->
                Border.create
                    [ Border.background (Theme.withAlpha "22" Theme.Warning)
                      Border.borderBrush Theme.Warning
                      Border.borderThickness (3.0, 0.0, 0.0, 0.0)
                      Border.cornerRadius Theme.RadiusXs
                      Border.padding (10.0, 6.0)
                      Border.child (
                          hint (
                              Localization.resolve
                                  TranslationKey.MatchSubWaiting
                                  [ "incoming", playerName live change.Incoming
                                    "outgoing", playerName live change.Outgoing ]
                          )
                      ) ]
                :> IView)

        let picker =
            if not (canManage live) then
                []
            elif used >= maxSubs then
                [ hint (tr TranslationKey.MatchSubLimit) ]
            else
                match live.Ui.SubstitutionOutgoing with
                | None ->
                    let candidates =
                        squad.Players
                        |> Array.filter (fun player ->
                            (player.Status = OnPitch || player.Status = Injured)
                            && not (committed player.Id))
                        // The tired and the injured are the usual reasons to change, so they come first.
                        |> Array.sortBy (fun player -> (if player.Status = Injured then 0 else 1), player.Condition)

                    [ sectionTitle (tr TranslationKey.MatchSubPickOff)
                      yield!
                          candidates
                          |> Array.map (fun player ->
                              playerRow
                                  live
                                  player
                                  None
                                  (Some(fun () ->
                                      dispatch (LiveMsg(LiveMsg.SelectSubstitutionOutgoing(Some player.Id)))))) ]
                | Some outgoing ->
                    let bench =
                        squad.Players
                        |> Array.filter (fun player ->
                            LiveSquad.canSubstitute
                                maxSubs
                                squad
                                { Outgoing = outgoing
                                  Incoming = player.Id }
                            && not (committed player.Id))

                    [ DockPanel.create
                          [ DockPanel.children
                                [ Button.create
                                      [ DockPanel.dock Dock.Right
                                        Button.content (tr TranslationKey.MatchSubCancel)
                                        Button.fontSize 12.0
                                        Button.padding (10.0, 4.0)
                                        Button.background Theme.BgElevated
                                        Button.foreground Theme.TextSub
                                        Button.cornerRadius Theme.RadiusPill
                                        Button.onClick (fun _ ->
                                            dispatch (LiveMsg(LiveMsg.SelectSubstitutionOutgoing None))) ]
                                  sectionTitle (
                                      Localization.resolve
                                          TranslationKey.MatchSubPickOn
                                          [ "name", playerName live outgoing ]
                                  ) ] ]
                      if bench.Length = 0 then
                          hint (tr TranslationKey.MatchNoEligibleSubstitute)
                      yield!
                          bench
                          |> Array.map (fun player ->
                              playerRow
                                  live
                                  player
                                  None
                                  (Some(fun () ->
                                      submit
                                          live
                                          dispatch
                                          (ConfirmSubstitution
                                              { Outgoing = outgoing
                                                Incoming = player.Id })

                                      dispatch (LiveMsg(LiveMsg.SelectSubstitutionOutgoing None))))) ]

        header :: waiting @ picker

    // ── Side panel, banners and dock ────────────────────────────────

    let private sidePanel (live: LiveMatchState) workspace dispatch : IView =
        let children =
            match workspace with
            | Overview -> overviewPanel live dispatch
            | Tactics -> tacticsPanel live dispatch
            | Players -> playersPanel live dispatch
            | Substitutions -> substitutionsPanel live dispatch

        Border.create
            [ Border.horizontalAlignment HorizontalAlignment.Right
              Border.verticalAlignment VerticalAlignment.Stretch
              Border.width panelWidth
              Border.background Theme.BgSidebar
              Border.borderBrush Theme.Border
              Border.borderThickness (1.0, 0.0, 0.0, 0.0)
              Border.child (
                  ScrollViewer.create
                      [ ScrollViewer.horizontalScrollBarVisibility ScrollBarVisibility.Disabled
                        ScrollViewer.content (
                            StackPanel.create
                                [ StackPanel.margin (14.0, 14.0, 14.0, 18.0)
                                  StackPanel.spacing 10.0
                                  StackPanel.children children ]
                        ) ]
              ) ]

    let private keyMomentBanner (live: LiveMatchState) dispatch : IView =
        match live.Status with
        | KeyMomentStop reason ->
            Border.create
                [ Border.horizontalAlignment HorizontalAlignment.Center
                  Border.verticalAlignment VerticalAlignment.Bottom
                  Border.margin (0.0, 0.0, 0.0, 24.0)
                  Border.background (Theme.withAlpha "F2" Theme.BgElevated)
                  Border.borderBrush Theme.Accent
                  Border.borderThickness (4.0, 0.0, 0.0, 0.0)
                  Border.cornerRadius Theme.RadiusMd
                  Border.padding (16.0, 10.0)
                  Border.child (
                      StackPanel.create
                          [ StackPanel.orientation Orientation.Horizontal
                            StackPanel.spacing 16.0
                            StackPanel.children
                                [ StackPanel.create
                                      [ StackPanel.spacing 2.0
                                        StackPanel.children
                                            [ TextBlock.create
                                                  [ TextBlock.text (tr TranslationKey.MatchKeyMoment)
                                                    TextBlock.fontSize 11.0
                                                    TextBlock.fontWeight FontWeight.Bold
                                                    TextBlock.foreground Theme.Accent ]
                                              TextBlock.create
                                                  [ TextBlock.text (keyMomentText reason)
                                                    TextBlock.fontSize 16.0
                                                    TextBlock.fontWeight FontWeight.SemiBold
                                                    TextBlock.foreground Theme.TextMain ] ] ]
                                  Button.create
                                      [ Button.content (tr TranslationKey.MatchResume)
                                        Button.verticalAlignment VerticalAlignment.Center
                                        Button.background Theme.Accent
                                        Button.foreground Theme.OnAccent
                                        Button.fontWeight FontWeight.Bold
                                        Button.cornerRadius Theme.RadiusPill
                                        Button.padding (16.0, 6.0)
                                        Button.onClick (fun _ -> dispatch (LiveMsg LiveMsg.TogglePause)) ] ] ]
                  ) ]
            :> IView
        | _ -> Border.create [] :> IView

    let private rejectionText rejection =
        match rejection with
        | StaleRevision _ -> tr TranslationKey.MatchRejectStale
        | InvalidMatchState _ -> tr TranslationKey.MatchRejectState
        | IllegalSubstitution _ -> tr TranslationKey.MatchRejectSubstitution
        | InvalidTacticalChange _ -> tr TranslationKey.MatchRejectTactics
        | CommandNotPermitted _ -> tr TranslationKey.MatchRejectEngine

    /// The last managerial order and what became of it; an applied one fades after a few seconds of play.
    let private commandToast (live: LiveMatchState) : IView =
        let visibleFor = 10 * SimulationClock.defaultClock.SubTicksPerSecond * 1<subtick>

        let latest =
            live.PendingCommands
            |> Map.toList
            |> List.sortByDescending (fst >> LiveMatchCommand.idValue)
            |> List.tryFind (fun (_, pending) ->
                match pending.Command.Payload with
                | SetLiveSpeed _
                | SetHighlightFilter _
                | SkipAhead _
                | HoldAt _
                | PauseMatch
                | ResumeMatch -> false
                | _ -> true)
            |> Option.filter (fun (_, pending) ->
                match pending.Lifecycle with
                | Applied(_, appliedAt) -> live.Clock.Elapsed - appliedAt < visibleFor
                | _ -> true)

        match latest with
        | None -> Border.create [] :> IView
        | Some(_, pending) ->
            let action =
                match pending.Command.Payload with
                | ChangeFormation formation ->
                    $"{tr TranslationKey.TacticsFormation}: {RivalCoachPresenter.formationLabel formation}"
                | SetTacticalDial(instruction, level) ->
                    $"{tr (TacticsText.instruction instruction)}: {tr levelNames[level]}"
                | SetMarking marking -> $"{tr TranslationKey.TacticsMarking}: {tr (TacticsText.marking marking)}"
                | SetMovement movement -> $"{tr TranslationKey.TacticsMovement}: {tr (TacticsText.movement movement)}"
                | ApplyPlaybook playbook -> tr (TacticsText.playbook playbook).Name
                | ConfirmSubstitution change ->
                    Localization.resolve
                        TranslationKey.MatchCommSubstitution
                        [ "incoming", playerName live change.Incoming
                          "outgoing", playerName live change.Outgoing ]
                | _ -> ""

            let status, color =
                match pending.Lifecycle with
                | Queued -> tr TranslationKey.MatchChangeQueued, Theme.TextSub
                | Accepted _ -> tr TranslationKey.MatchChangeAccepted, Theme.Warning
                | Applied(revision, _) ->
                    Localization.resolve TranslationKey.MatchChangeApplied [ "revision", string revision ],
                    Theme.Success
                | Rejected reason ->
                    Localization.resolve TranslationKey.MatchChangeRejected [ "reason", rejectionText reason ],
                    Theme.Danger

            Border.create
                [ Border.horizontalAlignment HorizontalAlignment.Left
                  Border.verticalAlignment VerticalAlignment.Bottom
                  Border.margin (16.0, 0.0, 0.0, 16.0)
                  Border.maxWidth 460.0
                  Border.background (Theme.withAlpha "EE" Theme.BgElevated)
                  Border.borderBrush color
                  Border.borderThickness (3.0, 0.0, 0.0, 0.0)
                  Border.cornerRadius Theme.RadiusSm
                  Border.padding (12.0, 8.0)
                  ToolTip.tip (tr TranslationKey.MatchChangeHint)
                  Border.child (
                      StackPanel.create
                          [ StackPanel.spacing 2.0
                            StackPanel.children
                                [ TextBlock.create
                                      [ TextBlock.text action
                                        TextBlock.fontSize 13.0
                                        TextBlock.fontWeight FontWeight.SemiBold
                                        TextBlock.foreground Theme.TextMain ]
                                  TextBlock.create
                                      [ TextBlock.text status
                                        TextBlock.fontSize 12.0
                                        TextBlock.foreground color
                                        TextBlock.textWrapping TextWrapping.Wrap ] ] ]
                  ) ]
            :> IView

    let mutable private cachedDockLocale = None
    let mutable private cachedHighlightChoices: (HighlightFilter * string) array = [||]
    let mutable private cachedHighlightLabels: string array = [||]
    let mutable private cachedCameraChoices: (ViewerCamera * string) array = [||]
    let mutable private cachedCameraLabels: string array = [||]

    let private dockChoiceArrays () =
        let locale = Localization.active ()

        if cachedDockLocale <> Some locale then
            let highlights =
                [| HighlightFilter.KeyMoments, TranslationKey.MatchModeKeyMoments
                   HighlightFilter.GoalsOnly, TranslationKey.MatchModeGoalsOnly
                   HighlightFilter.All, TranslationKey.MatchModeFullMatch |]
                |> Array.map (fun (mode, key) -> mode, tr key)

            let cameras =
                [| ViewerCamera.Broadcast, TranslationKey.MatchCameraBroadcast
                   ViewerCamera.Tactical, TranslationKey.MatchCameraTactical
                   ViewerCamera.BehindGoal, TranslationKey.MatchCameraBehindGoal
                   ViewerCamera.Touchline, TranslationKey.MatchCameraTouchline
                   ViewerCamera.CloseUp, TranslationKey.MatchCameraCloseUp |]
                |> Array.map (fun (mode, key) -> mode, tr key)

            cachedHighlightChoices <- highlights
            cachedHighlightLabels <- highlights |> Array.map snd
            cachedCameraChoices <- cameras
            cachedCameraLabels <- cameras |> Array.map snd
            cachedDockLocale <- Some locale

        cachedHighlightChoices, cachedHighlightLabels, cachedCameraChoices, cachedCameraLabels

    let private controlDock
        (live: LiveMatchState)
        camera
        (readPlay: bool)
        (highlight: HighlightFilter)
        (dispatch: Msg -> unit)
        : IView =
        let tokens = Theme.currentTokens.Value
        let colors = tokens.Colors
        // A recording can be paused and sped up like a live match; only the manager's own changes stay live-only.
        let canPlay = live.Status <> Finished

        // Reuse the same dataItems array references across renders so FuncUI does not rebind ComboBox items every tick.
        let highlightChoices, highlightLabels, cameraChoices, cameraLabels =
            dockChoiceArrays ()

        let highlightSelector: IView =
            ComboBox.create
                [ ComboBox.dataItems highlightLabels
                  ComboBox.selectedItem (highlightChoices |> Array.find (fun (mode, _) -> mode = highlight) |> snd)
                  ComboBox.minWidth 150.0
                  ComboBox.minHeight tokens.Controls.StandardHeight
                  ComboBox.verticalAlignment VerticalAlignment.Center
                  ComboBox.isEnabled (canPlay && live.Source = LiveSession)
                  ComboBox.onSelectedItemChanged (fun value ->
                      if not (isNull value) then
                          highlightChoices
                          |> Array.tryFind (fun (_, label) -> label = string value)
                          |> Option.iter (fun (mode, _) ->
                              if mode <> highlight then
                                  dispatch (
                                      SettingsMsg(
                                          UpdateGlobal(fun gs ->
                                              { gs with
                                                  MatchView =
                                                      { gs.MatchView with
                                                          HighlightFilter = mode } })
                                      )
                                  )

                                  submit live dispatch (SetHighlightFilter mode))) ]

        let cameraSelector: IView =
            ComboBox.create
                [ ComboBox.dataItems cameraLabels
                  ComboBox.selectedItem (cameraChoices |> Array.find (fun (mode, _) -> mode = camera) |> snd)
                  ComboBox.minWidth 170.0
                  ComboBox.minHeight tokens.Controls.StandardHeight
                  ComboBox.verticalAlignment VerticalAlignment.Center
                  ToolTip.tip (tr TranslationKey.MatchCamera)
                  ComboBox.onSelectedItemChanged (fun value ->
                      if not (isNull value) then
                          cameraChoices
                          |> Array.tryFind (fun (_, label) -> label = string value)
                          |> Option.iter (fun (mode, _) ->
                              if mode <> camera then
                                  dispatch (LiveMsg(LiveMsg.SelectViewerCamera mode)))) ]

        let dockButton (label: string) icon selected enabled onClick : IView =
            let foreground =
                if not enabled then colors.DisabledText
                elif selected then colors.Accent
                else colors.TextSecondary

            Button.create
                [ Button.background (if selected then colors.Surface3 else colors.Surface2)
                  Button.foreground foreground
                  Button.borderBrush (if selected then colors.Accent else colors.BorderSubtle)
                  Button.borderThickness 1.0
                  Button.cornerRadius tokens.Radii.Control
                  Button.padding (12.0, 6.0)
                  Button.minHeight tokens.Controls.StandardHeight
                  Button.isEnabled enabled
                  Button.onClick (fun _ -> onClick ())
                  ToolTip.tip label
                  Button.content (
                      StackPanel.create
                          [ StackPanel.orientation Orientation.Horizontal
                            StackPanel.spacing 6.0
                            StackPanel.children
                                [ match icon with
                                  | Some kind -> Icons.iconSm kind foreground
                                  | None -> ()
                                  TextBlock.create
                                      [ TextBlock.text label
                                        TextBlock.fontSize 13.0
                                        TextBlock.fontWeight FontWeight.SemiBold
                                        TextBlock.foreground foreground
                                        TextBlock.verticalAlignment VerticalAlignment.Center ] ] ]
                  ) ]
            :> IView

        // Clicking the open workspace closes the panel and gives the pitch the whole width.
        let workspace label icon target =
            let selected = live.Ui.ManagerWorkspace = Some target

            dockButton label (Some icon) selected true (fun () ->
                dispatch (LiveMsg(LiveMsg.SelectManagerWorkspace(if selected then None else Some target))))

        let isPaused =
            match live.Status with
            | Paused
            | KeyMomentStop _
            | HalfTime -> true
            | _ -> false

        let speed label value =
            dockButton label None (live.Speed = value) canPlay (fun () ->
                if live.Speed <> value then
                    submit live dispatch (SetLiveSpeed value))

        // Jumps play forward through the same seek the replay uses; what was skipped still reaches the stats, the
        // chance flow and the commentary, so nothing that happened is lost.
        let skip minutes =
            let ticks =
                minutes * 60 * SimulationClock.defaultClock.SubTicksPerSecond * 1<subtick>

            dockButton $"+{minutes}'" None false canPlay (fun () ->
                submit live dispatch (SkipAhead(live.Clock.Elapsed + ticks)))

        Border.create
            [ Grid.row 1
              Border.background colors.Surface1
              Border.borderBrush colors.BorderSubtle
              Border.borderThickness (0.0, 1.0, 0.0, 0.0)
              Border.padding (12.0, 8.0)
              Border.child (
                  ScrollViewer.create
                      [ ScrollViewer.horizontalScrollBarVisibility ScrollBarVisibility.Auto
                        ScrollViewer.verticalScrollBarVisibility ScrollBarVisibility.Disabled
                        ScrollViewer.content (
                            Grid.create
                                [ Grid.columnDefinitions "Auto, *, Auto"
                                  Grid.minWidth 1000.0
                                  Grid.children
                                      [ StackPanel.create
                                            [ Grid.column 0
                                              StackPanel.orientation Orientation.Horizontal
                                              StackPanel.spacing 6.0
                                              StackPanel.children
                                                  [ workspace (tr TranslationKey.MatchOverview) IconName.home Overview
                                                    workspace (tr TranslationKey.Tactics) IconName.tactics Tactics
                                                    workspace (tr TranslationKey.MatchPlayers) IconName.squad Players
                                                    workspace
                                                        (tr TranslationKey.MatchSubstitutions)
                                                        ClubIcon.transfer
                                                        Substitutions ] ]
                                        StackPanel.create
                                            [ Grid.column 1
                                              StackPanel.orientation Orientation.Horizontal
                                              StackPanel.horizontalAlignment HorizontalAlignment.Center
                                              StackPanel.spacing 6.0
                                              StackPanel.margin (14.0, 0.0)
                                              StackPanel.children
                                                  [ highlightSelector
                                                    cameraSelector
                                                    dockButton
                                                        (tr TranslationKey.ReadPlay)
                                                        None
                                                        readPlay
                                                        true
                                                        (fun () ->
                                                            dispatch (LiveMsg(LiveMsg.SetReadPlay(not readPlay))))
                                                    dockButton
                                                        (tr TranslationKey.MatchEvidence)
                                                        None
                                                        (live.Ui.IntelligenceWorkspace = Events)
                                                        true
                                                        (fun () ->
                                                            dispatch (
                                                                LiveMsg(
                                                                    LiveMsg.SelectIntelligenceWorkspace(
                                                                        if live.Ui.IntelligenceWorkspace = Events then
                                                                            Commentary
                                                                        else
                                                                            Events
                                                                    )
                                                                )
                                                            )) ] ]
                                        StackPanel.create
                                            [ Grid.column 2
                                              StackPanel.orientation Orientation.Horizontal
                                              StackPanel.spacing 6.0
                                              StackPanel.children
                                                  [ TextBlock.create
                                                        [ TextBlock.text (statusText live.Status)
                                                          TextBlock.fontSize 12.0
                                                          TextBlock.fontWeight FontWeight.Bold
                                                          TextBlock.foreground (statusColor live.Status)
                                                          TextBlock.verticalAlignment VerticalAlignment.Center
                                                          TextBlock.margin (0.0, 0.0, 8.0, 0.0) ]
                                                    dockButton
                                                        (tr (
                                                            if isPaused then
                                                                TranslationKey.MatchResume
                                                            else
                                                                TranslationKey.MatchPause
                                                        ))
                                                        (Some(if isPaused then Nav.play else Nav.pause))
                                                        isPaused
                                                        canPlay
                                                        (fun () -> dispatch (LiveMsg LiveMsg.TogglePause))
                                                    speed "1x" LiveSpeed.Normal
                                                    speed "2x" Fast
                                                    speed "4x" VeryFast
                                                    skip 5
                                                    skip 15
                                                    dockButton
                                                        (tr (
                                                            if live.Status = Finished then
                                                                TranslationKey.MatchPostMatch
                                                            else
                                                                TranslationKey.ReturnHome
                                                        ))
                                                        (Some IconName.next)
                                                        (live.Status = Finished)
                                                        true
                                                        (fun () ->
                                                            if live.Status = Finished then
                                                                dispatch (LiveMsg LiveMsg.ConfirmFinish)
                                                            else
                                                                dispatch (Navigate FootballEngine.Routing.Route.Home)) ] ] ] ]
                        ) ]
              ) ]

    /// Compact reactive touchline chips driven by live engine signals (fatigue, scoreline pressure).
    /// Offers 1-click speed while keeping the full Tactics and Substitutions panels 1 click away.
    let private touchlineStrip (live: LiveMatchState) (dispatch: Msg -> unit) : IView option =
        if not (canManage live) then
            None
        else
            let squad = userSquad live
            let pending = pendingSubstitutions live
            let maxSubs = live.Fixture.SubstitutionRules.MaxSubstitutions
            let subsRemaining = squad.SubstitutionsUsed + pending.Length < maxSubs

            let committed id =
                pending
                |> List.exists (fun change -> change.Outgoing = id || change.Incoming = id)

            let tiredPlayer =
                if not subsRemaining then
                    None
                else
                    squad.Players
                    |> Array.filter (fun p -> p.Status = OnPitch && p.Condition < 0.55f && not (committed p.Id))
                    |> Array.sortBy _.Condition
                    |> Array.tryHead

            let ours, theirs =
                if isHomeUser live then
                    live.Score
                else
                    snd live.Score, fst live.Score

            let suggestedPlaybook =
                if live.Clock.DisplayMinute >= 60 && ours < theirs then
                    Some TacticalPlaybook.ChaseGoal
                elif live.Clock.DisplayMinute >= 70 && ours = theirs + 1 then
                    Some TacticalPlaybook.ProtectLead
                else
                    None

            let pill (label: string) (accent: string) onClick : IView =
                Button.create
                    [ Button.content label
                      Button.background (Theme.withAlpha "24" accent)
                      Button.foreground Theme.TextMain
                      Button.borderBrush accent
                      Button.borderThickness 1.0
                      Button.cornerRadius Theme.RadiusPill
                      Button.padding (12.0, 4.0)
                      Button.fontSize 12.0
                      Button.fontWeight FontWeight.SemiBold
                      Button.onClick (fun _ -> onClick ()) ]
                :> IView

            let chips =
                [ match tiredPlayer with
                  | Some player ->
                      let energy = int (player.Condition * 100.0f)

                      let label =
                          Localization.resolve
                              TranslationKey.TouchlineSubTired
                              [ "name", playerName live player.Id; "energy", string energy ]

                      yield
                          pill label Theme.Warning (fun () ->
                              dispatch (LiveMsg(LiveMsg.SelectManagerWorkspace(Some Substitutions)))
                              dispatch (LiveMsg(LiveMsg.SelectSubstitutionOutgoing(Some player.Id))))
                  | None -> ()
                  match suggestedPlaybook with
                  | Some playbook ->
                      let keys = TacticsText.playbook playbook
                      yield pill (tr keys.Name) Theme.Accent (fun () -> submit live dispatch (ApplyPlaybook playbook))
                  | None -> () ]

            if chips.IsEmpty then
                None
            else
                let fullTacticsChip =
                    pill (tr TranslationKey.TouchlineQuickTactics) Theme.BorderLight (fun () ->
                        dispatch (LiveMsg(LiveMsg.SelectManagerWorkspace(Some Tactics))))

                Some(
                    Border.create
                        [ Border.background Theme.BgSidebar
                          Border.borderBrush Theme.Border
                          Border.borderThickness (0.0, 1.0, 0.0, 0.0)
                          Border.padding (14.0, 5.0)
                          Border.child (
                              StackPanel.create
                                  [ StackPanel.orientation Orientation.Horizontal
                                    StackPanel.spacing 8.0
                                    StackPanel.children (chips @ [ fullTacticsChip ]) ]
                          ) ]
                    :> IView
                )

    let private noMatch (error: string option) : IView =
        Grid.create
            [ Grid.background Theme.BgMain
              Grid.children
                  [ StackPanel.create
                        [ StackPanel.spacing 12.0
                          StackPanel.horizontalAlignment HorizontalAlignment.Center
                          StackPanel.verticalAlignment VerticalAlignment.Center
                          StackPanel.children
                              [ UI.display
                                    (tr (
                                        if error.IsSome then
                                            TranslationKey.MatchCouldNotStart
                                        else
                                            TranslationKey.MatchPreparingTitle
                                    ))
                                    28.0
                                    Theme.TextMain
                                TextBlock.create
                                    [ TextBlock.text (
                                          error |> Option.defaultValue (tr TranslationKey.MatchConnectingDetail)
                                      )
                                      TextBlock.foreground (if error.IsSome then Theme.Negative else Theme.TextMuted)
                                      TextBlock.textWrapping TextWrapping.Wrap
                                      TextBlock.horizontalAlignment HorizontalAlignment.Center
                                      TextBlock.maxWidth 520.0 ] ] ] ] ]

    let view (state: State) (dispatch: Msg -> unit) : IView =
        match state.Match.Live, state.Match.RuntimeId with
        | Some live, Some runtimeId ->
            let inspect = live.Ui.IntelligenceWorkspace = Events
            let recording = live.Source = RecordedReplay

            let moments, total =
                if recording then
                    let fixtureEvents =
                        match state.Mode with
                        | InGame(gs, _) ->
                            gs.Competitions
                            |> Map.toSeq
                            |> Seq.tryPick (fun (_, competition) ->
                                competition.Fixtures |> Map.tryFind live.Fixture.MatchId |> Option.map _.Events)
                            |> Option.defaultValue []
                        | _ -> []

                    ReplayMoments.ofEvents fixtureEvents,
                    (fixtureEvents |> List.fold (fun last event -> max last event.Tick) 0<subtick>)
                else
                    [], 0<subtick>

            let side, rightOverlayWidth: IView option * float =
                if inspect then
                    Some(
                        Border.create
                            [ Border.horizontalAlignment HorizontalAlignment.Right
                              Border.verticalAlignment VerticalAlignment.Stretch
                              Border.width 380.0
                              Border.background Theme.BgSidebar
                              Border.borderBrush Theme.Border
                              Border.borderThickness (1.0, 0.0, 0.0, 0.0)
                              Border.child (MatchEvidenceInspector.view runtimeId live dispatch) ]
                    ),
                    380.0
                else
                    match live.Ui.ManagerWorkspace with
                    | Some workspace -> Some(sidePanel live workspace dispatch), panelWidth
                    | None -> None, 0.0

            Grid.create
                [ Grid.background Theme.BgMain
                  Grid.rowDefinitions "*, Auto"
                  Grid.children
                      [ Grid.create
                            [ Grid.children
                                  [ Border.create
                                        [ Border.background Theme.BgMain
                                          Border.child (
                                              MatchPitch.view
                                                  runtimeId
                                                  live
                                                  state.Match.Camera
                                                  state.Match.ReadPlay
                                                  rightOverlayWidth
                                          ) ]
                                    if not state.Match.CleanView then
                                        commandToast live
                                        keyMomentBanner live dispatch
                                    match side with
                                    | Some panel -> panel
                                    | None -> () ] ]
                        StackPanel.create
                            [ Grid.row 1
                              StackPanel.isVisible (not state.Match.CleanView)
                              StackPanel.children
                                  [ if recording then
                                        ReplayTimeline.view live moments total dispatch
                                    match touchlineStrip live dispatch with
                                    | Some strip -> strip
                                    | None -> ()
                                    controlDock
                                        live
                                        state.Match.Camera
                                        state.Match.ReadPlay
                                        state.Settings.Global.MatchView.HighlightFilter
                                        dispatch ] ] ] ]
            :> IView
        | _ -> noMatch state.Match.Error

module MatchDayView =
    let view (state: State) (dispatch: Msg -> unit) : IView = MatchViewer.view state dispatch
