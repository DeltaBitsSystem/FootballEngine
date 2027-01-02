namespace FootballEngine.Views

open System.Globalization
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Render
open Fenix.Controls
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.LiveMatch
open FootballEngine.Routing
open FootballEngine.Settings
open FootballEngine.Client.Match3D
open FootballEngine.Views.Ui
open Fenix.Icons

/// The part of the window where the pitch shows, measured where the page lays it out: the controls take one row or two
/// depending on the window, the language and the scale of the interface, and the scoreboard's cards must stay clear.
module PitchArea =
    let mutable private pitch: Rect = Unchecked.defaultof<Rect>
    let mutable private page: Rect = Unchecked.defaultof<Rect>

    let private probe keep : Element =
        Drawing.create [ widthFill; height 1f ] (fun context -> keep context.Bounds)

    /// Goes last in the area left free for the pitch.
    let pitchEnd () = probe (fun bounds -> pitch <- bounds)
    /// Goes last in the page.
    let pageEnd () = probe (fun bounds -> page <- bounds)

    /// The shares of the window to the right of the pitch and below it.
    let covered () : FootballEngine.Client.Match3D.MatchHudInsets =
        let width = page.X + page.Width
        let height = page.Y + page.Height

        if width <= 0f || height <= 0f || pitch.Width <= 0f then
            FootballEngine.Client.Match3D.MatchHudInsets.zero
        else
            { Right = System.Math.Clamp(1f - (pitch.X + pitch.Width) / width, 0f, 1f)
              Bottom = System.Math.Clamp(1f - (pitch.Y + pitch.Height) / height, 0f, 1f) }

/// The cumulative xG of both sides over the match, drawn as steps, with each goal marked on its side's line.
type ChanceChart =
    {
        Now: float
        Span: float
        Top: float
        /// The steps of each side's cumulative xG as (minute, value) points, and its colour.
        Home: (float * float) list * Color
        Away: (float * float) list * Color
        Goals: (float * float * Color) list
    }

module ChanceChart =
    let private pt x y : Point = { X = x; Y = y }

    /// The plot fills `bounds` above a band of minute ticks; the ticks sit under the axis, so no line crosses them.
    let paint (canvas: ICanvas) (bounds: Rect) (chart: ChanceChart) =
        let tickStyle = Palette.body 10f Palette.textDim
        let tickTop = bounds.Y + bounds.Height - 12f
        let plotHeight = tickTop - bounds.Y - 4f
        let axisY = bounds.Y + plotHeight

        let x (minute: float) =
            bounds.X + float32 (minute / chart.Span) * bounds.Width

        let y (value: float) =
            axisY - float32 (value / chart.Top) * plotHeight

        let axis = { Width = 1f; Color = Palette.border }
        canvas.DrawLine(pt bounds.X axisY, pt (bounds.X + bounds.Width) axisY, axis)
        canvas.DrawLine(pt (x 45.0) bounds.Y, pt (x 45.0) axisY, axis)

        let lastOf (steps: (float * float) list, _) =
            steps |> List.tryLast |> Option.map snd |> Option.defaultValue 0.0

        let drawLine (steps: (float * float) list, color: Color) =
            let path =
                ((0.0, 0.0) :: steps) @ [ min chart.Now chart.Span, lastOf (steps, color) ]

            path
            |> List.pairwise
            |> List.iter (fun ((ax, ay), (bx, by)) ->
                canvas.DrawLine(pt (x ax) (y ay), pt (x bx) (y by), { Width = 2f; Color = color }))

        drawLine chart.Away
        drawLine chart.Home

        // Two totals that are nearly equal are stacked, the higher one on top, instead of written over each other.
        let higher, lower =
            if lastOf chart.Home >= lastOf chart.Away then
                chart.Home, chart.Away
            else
                chart.Away, chart.Home

        let labelHeight = 12f

        let lowerTop =
            max (bounds.Y + labelHeight) (min (y (lastOf lower) - 15f) (axisY - 16f))

        let higherTop =
            max bounds.Y (min (y (lastOf higher) - 15f) (lowerTop - labelHeight))

        let labelX =
            max (bounds.X + 18f) (min (x (min chart.Now chart.Span) + 4f) (bounds.X + bounds.Width - 26f))

        for line, top in [ lower, lowerTop; higher, higherTop ] do
            CanvasText.drawTopLeft
                canvas
                (sprintf "%.2f" (lastOf line))
                (pt labelX top)
                (Palette.bodyBold 10f (snd line))

        for minute, value, color in chart.Goals do
            canvas.DrawPath(
                Path.Circle(pt (x minute) (y value), 5f),
                Some(Palette.fill color),
                Some { Width = 2f; Color = Palette.textMain }
            )

        let widthOf (text: string) =
            canvas.MeasureText(text, tickStyle).Width

        let tick (text: string) (left: float32) =
            CanvasText.drawTopLeft canvas text (pt left tickTop) tickStyle

        let endTick = $"{int chart.Span}'"
        tick "0'" bounds.X
        tick "45'" (x 45.0 - widthOf "45'" * 0.5f)
        tick endTick (bounds.X + bounds.Width - widthOf endTick)

module MatchView =

    let private tr key = Localization.resolve key []

    let private panelWidth = 360f

    // ── Shared lookups ──────────────────────────────────────────────

    let private findFixture (gs: GameState) (matchId: MatchId) =
        gs.Competitions
        |> Map.toSeq
        |> Seq.tryPick (fun (_, competition) -> Map.tryFind matchId competition.Fixtures)

    let private competitionName (gs: GameState) (fixture: MatchFixture) =
        gs.Competitions
        |> Map.toSeq
        |> Seq.tryPick (fun (_, competition) ->
            if Map.containsKey fixture.Id competition.Fixtures then
                Some competition.Name
            else
                None)
        |> Option.defaultValue ""

    let private clubName (gs: GameState) clubId =
        gs.Clubs |> Map.tryFind clubId |> Option.map _.Name |> Option.defaultValue "—"

    let private dateText = Formatters.dayDate

    let private fixtureTitle (gs: GameState) (fixture: MatchFixture) =
        $"{clubName gs fixture.HomeClubId} · {clubName gs fixture.AwayClubId} — {dateText fixture.ScheduledDate}"

    let private pt (x: float32) (y: float32) : Point = { X = x; Y = y }

    let private text (size: float32) (color: Color) (value: string) : Element =
        label (Palette.body size color) value [ textWrap true ]

    let private hint (value: string) : Element =
        label (Palette.body 12f Palette.textDim) value [ textWrap true; widthFill ]

    let private panelSection (title: string) (children: Element list) : Element =
        Card.create
            [ widthFill; padding 20f; gap 12f ]
            (label (Palette.bodyBold 12f Palette.accent) title [] :: children)

    /// Kit colours arrive packed 0xFFRRGGBB; zero means the club has none and the fallback stands in.
    /// On dark themes, very dark kits lift toward white; on light themes, very bright/white kits darken toward slate.
    let private kitColor (packed: uint32) (fallback: Color) : Color =
        if packed = 0u then
            fallback
        else
            let channel shift = byte ((packed >>> shift) &&& 255u)
            let r, g, b = channel 16, channel 8, channel 0
            let luminance = (0.2126 * float r + 0.7152 * float g + 0.0722 * float b) / 255.0

            let adapt (value: byte) =
                if Palette.isDark () then
                    if luminance < 0.25 then
                        byte ((int value + 255) / 2)
                    else
                        value
                else if luminance > 0.76 then
                    byte (int value * 45 / 100)
                else
                    value

            { R = adapt r
              G = adapt g
              B = adapt b
              A = 255uy }

    // ── Live match helpers ──────────────────────────────────────────

    let private statusText status =
        match status with
        | Connecting -> tr TranslationKey.MatchStatusConnecting
        | Preparing -> tr TranslationKey.MatchStatusPreparing
        | LiveMatchStatus.Live _ -> tr TranslationKey.MatchStatusLive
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
        | Failed _ -> Palette.danger
        | Preparing
        | Connecting
        | Seeking
        | AwaitingDecision _ -> Palette.warning
        | Paused
        | KeyMomentStop _
        | HalfTime
        | Finished -> Palette.textSub
        | _ -> Palette.accent

    let private shiftKey shift =
        match shift with
        | ManagerShift.ChaseGame -> TranslationKey.MatchShiftChaseGame
        | ManagerShift.AllOut -> TranslationKey.MatchShiftAllOut
        | ManagerShift.ProtectLead -> TranslationKey.MatchShiftProtectLead
        | ManagerShift.WeatherStorm -> TranslationKey.MatchShiftWeatherStorm
        | ManagerShift.TakeInitiative -> TranslationKey.MatchShiftTakeInitiative
        | ManagerShift.BackToPlan -> TranslationKey.MatchShiftBackToPlan
        | ManagerShift.RedCardReshape -> TranslationKey.MatchShiftRedCardReshape

    let private answerKeys answer =
        match answer with
        | ManagerAnswer.AttackTiredDefender ->
            TranslationKey.MatchAnswerAttackTiredDefender, TranslationKey.MatchAnswerAdviceAttackTiredDefender
        | ManagerAnswer.AttackBeatenDefender ->
            TranslationKey.MatchAnswerAttackBeatenDefender, TranslationKey.MatchAnswerAdviceAttackBeatenDefender
        | ManagerAnswer.OverTheTop -> TranslationKey.MatchAnswerOverTheTop, TranslationKey.MatchAnswerAdviceOverTheTop
        | ManagerAnswer.StretchDeepBlock ->
            TranslationKey.MatchAnswerStretchDeepBlock, TranslationKey.MatchAnswerAdviceStretchDeepBlock
        | ManagerAnswer.DropLine -> TranslationKey.MatchAnswerDropLine, TranslationKey.MatchAnswerAdviceDropLine
        | ManagerAnswer.GoLonger -> TranslationKey.MatchAnswerGoLonger, TranslationKey.MatchAnswerAdviceGoLonger
        | ManagerAnswer.ShieldFlank ->
            TranslationKey.MatchAnswerShieldFlank, TranslationKey.MatchAnswerAdviceShieldFlank
        | ManagerAnswer.CommitForward ->
            TranslationKey.MatchAnswerCommitForward, TranslationKey.MatchAnswerAdviceCommitForward

    /// What the manager can do about the moment, when it asks something of him.
    let private keyMomentAdvice reason =
        match reason with
        | PlayerTiring _ -> Some(tr TranslationKey.MatchAdviceTiring)
        | DefenderBeatenOften _ -> Some(tr TranslationKey.MatchAdviceBeaten)
        | RivalAnswer(answer, _) -> Some(tr (snd (answerKeys answer)))
        | GoalScored _
        | RedCardShown _
        | RivalChange _
        | RivalShift _ -> None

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
        | DefenderBeatenOften(name, times) ->
            Localization.resolve TranslationKey.MatchKeyBeaten [ "name", name; "times", string times ]
        | RivalAnswer(answer, name) -> Localization.resolve (fst (answerKeys answer)) [ "name", name ]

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

    let private rivalSquad (live: LiveMatchState) =
        if isHomeUser live then
            live.Squads.Away
        else
            live.Squads.Home

    let private playerName (live: LiveMatchState) playerId =
        live.Fixture.PlayerNames |> Map.tryFind playerId |> Option.defaultValue ""

    let private isGoalkeeper (live: LiveMatchState) playerId =
        Array.append live.Fixture.HomeLineup.Players live.Fixture.AwayLineup.Players
        |> Array.exists (fun player -> player.Id = playerId && player.IsGoalkeeper)

    let private homeColor (live: LiveMatchState) =
        kitColor live.Fixture.Home.PrimaryColor Palette.accent

    let private awayColor (live: LiveMatchState) =
        let away = kitColor live.Fixture.Away.PrimaryColor Palette.accentAlt
        // Two clubs in the same colour would make every paired bar unreadable.
        if away = homeColor live then Palette.accentAlt else away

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
            (fun plan (_, pending) -> LiveMatchCommand.retune pending.Command.Payload plan |> Option.defaultValue plan)
            (userSquad live).Tactics

    let private pendingSubstitutions (live: LiveMatchState) =
        live.PendingCommands
        |> Map.toList
        |> List.choose (fun (_, pending) ->
            match pending.Command.Payload with
            | ConfirmSubstitution change when isOpen pending -> Some change
            | _ -> None)

    let private rejectionText rejection =
        match rejection with
        | StaleRevision _ -> tr TranslationKey.MatchRejectStale
        | InvalidMatchState _ -> tr TranslationKey.MatchRejectState
        | IllegalSubstitution _ -> tr TranslationKey.MatchRejectSubstitution
        | InvalidTacticalChange _ -> tr TranslationKey.MatchRejectTactics
        | CommandNotPermitted _ -> tr TranslationKey.MatchRejectEngine

    let private levelNames =
        [| TranslationKey.Level1
           TranslationKey.Level2
           TranslationKey.Level3
           TranslationKey.Level4
           TranslationKey.Level5 |]

    let private cameraChoices =
        [| ViewerCamera.Broadcast, TranslationKey.MatchCameraBroadcast
           ViewerCamera.Tactical, TranslationKey.MatchCameraTactical
           ViewerCamera.BehindGoal, TranslationKey.MatchCameraBehindGoal
           ViewerCamera.Touchline, TranslationKey.MatchCameraTouchline
           ViewerCamera.CloseUp, TranslationKey.MatchCameraCloseUp |]

    let private highlightChoices =
        [| HighlightFilter.KeyMoments, TranslationKey.MatchModeKeyMoments
           HighlightFilter.GoalsOnly, TranslationKey.MatchModeGoalsOnly
           HighlightFilter.All, TranslationKey.MatchModeFullMatch |]

    // ── Live building blocks ────────────────────────────────────────

    let private conditionColor (condition: float32) =
        if condition >= 0.7f then Palette.success
        elif condition >= 0.45f then Palette.warning
        else Palette.danger

    let private conditionBar (condition: float32) : Element =
        let filled = max 0.02f (min 1f condition)

        hstack
            [ width 64f
              height 6f
              cornerRadius 3f
              align Align.Center
              background (fill Palette.border) ]
            [ vstack
                  [ flex filled
                    height 6f
                    cornerRadius 3f
                    background (fill (conditionColor condition)) ]
                  []
              vstack [ flex (1f - filled) ] [] ]

    let private yellowCard: Element =
        vstack
            [ width 9f
              height 12f
              cornerRadius 2f
              background (fill (Color.rgb 245uy 197uy 24uy)) ]
            []

    let private redCard: Element =
        vstack [ width 9f; height 12f; cornerRadius 2f; background (fill Palette.danger) ] []

    let private tag (value: string) (color: Color) : Element =
        label
            (Palette.bodyBold 10.5f color)
            value
            [ paddingHorizontal 5f
              paddingVertical 1f
              cornerRadius 4f
              background (fill (color.WithOpacity 0.19f)) ]

    /// One player row: name and state on the left, energy on the right. Clicking it runs `action` when given.
    let private playerRow
        (live: LiveMatchState)
        (player: LivePlayer)
        (detail: string option)
        (action: (unit -> unit) option)
        : Element =
        let statusTag: Element option =
            match player.Status with
            | Injured
            | InjuredOff -> Some(tag (tr TranslationKey.MatchPlayerInjured) Palette.danger)
            | SentOff -> Some(tag (tr TranslationKey.MatchPlayerSentOff) Palette.danger)
            | SubstitutedOff -> Some(tag (tr TranslationKey.MatchPlayerSubbedOff) Palette.textMuted)
            | OnPitch
            | OnBench -> None

        let nameColor =
            match player.Status with
            | OnPitch
            | OnBench -> Palette.textMain
            | _ -> Palette.textMuted

        let rowProps =
            [ widthFill
              padding 10f
              cornerRadius 8f
              align Align.Center
              background (fill Palette.bgCard)
              border (stroke Palette.border) ]

        let pressProps =
            match action with
            | Some act -> [ onClick act ]
            | None -> []

        hstack
            (rowProps @ pressProps)
            [ vstack
                  [ flex 1f; gap 1f; shrink 1f ]
                  [ hstack
                        [ gap 6f; align Align.Center ]
                        ([ if isGoalkeeper live player.Id then
                               yield tag (tr TranslationKey.MatchGoalkeeperTag) Palette.accentAlt
                           yield label (Palette.bodyBold 13f nameColor) (playerName live player.Id) [ textMaxLines 1 ]
                           match statusTag with
                           | Some view -> yield view
                           | None -> () ])
                    match detail with
                    | Some value -> label (Palette.body 11f Palette.textDim) value []
                    | None -> () ]
              hstack
                  [ gap 6f; align Align.Center; shrink 0f ]
                  [ if player.Status = SentOff then
                        redCard
                    elif player.Yellows > 0 then
                        yellowCard
                    conditionBar player.Condition
                    label
                        (Palette.body 12f (conditionColor player.Condition))
                        $"{int (player.Condition * 100.0f)}"
                        [ width 26f ] ] ]

    let private playerDetail (player: LivePlayer) =
        Localization.resolve
            TranslationKey.MatchPlayerLine
            [ "passes", $"{player.PassesCompleted}/{player.PassesMade}"
              "shots", string player.Shots
              "duels", string player.DuelsWon ]

    // ── Overview: paired statistics, quick plans and commentary ─────

    let private statRow (live: LiveMatchState) (name: string) (home: float) (away: float) (format: float -> string) =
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

        let bar =
            hstack
                [ widthFill; height 5f; gap 3f ]
                [ vstack
                      [ flex (float32 homeShare)
                        height 5f
                        cornerRadius 3f
                        background (fill (if total <= 0.0 then Palette.border else homeColor live)) ]
                      []
                  vstack
                      [ flex (float32 awayShare)
                        height 5f
                        cornerRadius 3f
                        background (fill (if total <= 0.0 then Palette.border else awayColor live)) ]
                      [] ]

        vstack
            [ widthFill; gap 4f ]
            [ hstack
                  [ widthFill; align Align.Center ]
                  [ label
                        (Palette.bodyBold 14f (if home > away then Palette.textMain else Palette.textSub))
                        (shown home)
                        [ width 60f ]
                    label (Palette.bodyBold 11f Palette.textMuted) name [ flex 1f; textAlign TextAlign.Center ]
                    label
                        (Palette.bodyBold 14f (if away > home then Palette.textMain else Palette.textSub))
                        (shown away)
                        [ width 60f; textAlign TextAlign.Right ] ]
              bar ]

    let private statsCard (live: LiveMatchState) : Element =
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

        Card.create
            [ widthFill; padding 12f; gap 8f ]
            [ hstack
                  [ widthFill; justify Justify.SpaceBetween ]
                  [ label (Palette.bodyBold 12f (homeColor live)) live.Fixture.Home.ShortName []
                    label (Palette.bodyBold 12f (awayColor live)) live.Fixture.Away.ShortName [] ]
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
    let private chanceFlow (live: LiveMatchState) : Element =
        let ticksPerMinute = float (60 * SimulationClock.defaultClock.SubTicksPerSecond)

        let minuteOf (tick: int<subtick>) =
            float (MatchReport.playClock live.EventClock tick) / ticksPerMinute

        let now = minuteOf live.Clock.Elapsed
        let span = max 90.0 now

        let series side =
            live.Chances
            |> List.filter (fun chance -> chance.Side = side)
            |> List.scan (fun (_, total) chance -> minuteOf chance.Tick, total + chance.Xg) (0.0, 0.0)

        let home, away = series ClubSide.Home, series ClubSide.Away
        let top = max 1.0 (1.15 * (List.map snd (home @ away) |> List.fold max 0.0))

        let valueAt (points: (float * float) list) minute =
            points
            |> List.filter (fun (at, _) -> at <= minute)
            |> List.tryLast
            |> Option.map snd
            |> Option.defaultValue 0.0

        let stepsOf (points: (float * float) list) =
            points
            |> List.pairwise
            |> List.collect (fun ((_, before), (minute, after)) -> [ minute, before; minute, after ])

        let goalMarks =
            live.Goals
            |> List.map (fun scored ->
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

                let label = MatchReport.minuteLabel live.EventClock scored.Tick
                minute, valueAt points minute, color, $"{label} {scorer}")

        let chart =
            { Now = now
              Span = span
              Top = top
              Home = stepsOf home, homeColor live
              Away = stepsOf away, awayColor live
              Goals = goalMarks |> List.map (fun (minute, value, color, _) -> minute, value, color) }

        let plot =
            Drawing.create [ widthFill; height 104f ] (fun context ->
                ChanceChart.paint context.Canvas context.Bounds chart)

        Card.create
            [ widthFill; padding 12f; gap 8f ]
            [ Label.overline (tr TranslationKey.MatchChanceFlow) [ textColor _.Muted; paddingTop 4f ]
              plot ]

    let private quickPlans (live: LiveMatchState) (dispatch: Msg -> unit) : Element =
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

        let canAct = canManage live

        vstack
            [ widthFill; gap 6f ]
            (Label.overline (tr TranslationKey.MatchQuickPlans) [ textColor _.Muted; paddingTop 4f ]
             :: (TacticalPlaybook.all
                 |> List.map (fun playbook ->
                     let keys = TacticsText.playbook playbook
                     let isRecommended = recommended playbook

                     vstack
                         ([ widthFill
                            padding 10f
                            gap 2f
                            cornerRadius 8f
                            background (
                                fill (
                                    if isRecommended then
                                        Palette.accent.WithOpacity 0.15f
                                    else
                                        Palette.bgCard
                                )
                            )
                            border (stroke (if isRecommended then Palette.accent else Palette.border))
                            tooltip (tr keys.Summary) ]
                          @ if canAct then
                                [ onClick (fun () -> submit live dispatch (ApplyPlaybook playbook)) ]
                            else
                                [ enabled false ])
                         [ label (Palette.bodyBold 13f Palette.textMain) (tr keys.Name) []
                           label (Palette.body 11f Palette.textSub) (tr keys.Summary) [ textWrap true ] ])))

    let private commentaryFeed (live: LiveMatchState) : Element =
        let entries =
            live.Commentary
            |> List.filter (fun entry -> entry.Importance <> Routine)
            |> List.rev
            |> List.truncate 14

        vstack
            [ widthFill; gap 6f ]
            (Label.overline (tr TranslationKey.MatchCommentary) [ textColor _.Muted; paddingTop 4f ]
             :: (if entries.IsEmpty then
                     [ hint (tr TranslationKey.MatchCommentaryEmpty) ]
                 else
                     entries
                     |> List.map (fun entry ->
                         let critical = entry.Importance = Critical

                         hstack
                             [ widthFill; gap 8f ]
                             [ label
                                   (Palette.bodyBold 12f (if critical then Palette.accent else Palette.textMuted))
                                   (MatchReport.minuteLabel live.EventClock entry.Tick)
                                   [ width 40f ]
                               label
                                   (if critical then
                                        Palette.bodyBold 13f Palette.textMain
                                    else
                                        Palette.body 13f Palette.textSub)
                                   (commentaryText entry)
                                   [ flex 1f; textWrap true ] ])))

    let private overviewPanel (live: LiveMatchState) (dispatch: Msg -> unit) : Element list =
        [ statsCard live
          chanceFlow live
          if canManage live then
              quickPlans live dispatch
          commentaryFeed live ]

    // ── Tactics: formation, dials, marking and movement ─────────────

    let private dial
        (live: LiveMatchState)
        (dispatch: Msg -> unit)
        (plan: TacticsConfig)
        (instruction: Instruction)
        : Element =
        let current = TacticsConfig.level instruction plan
        let levels = TacticalInstructions.MaxLevel + 1
        let canAct = canManage live

        let step level : Element =
            let filled = level <= current

            vstack
                ([ flex 1f
                   height 18f
                   cornerRadius 4f
                   background (
                       fill (
                           if filled then
                               Palette.accent.WithOpacity(float32 (115 + level * 35) / 255f)
                           else
                               Palette.border
                       )
                   )
                   tooltip (tr levelNames[level]) ]
                 @ if canAct && level <> current then
                       [ onClick (fun () -> submit live dispatch (SetTacticalDial(instruction, level))) ]
                   else
                       [ enabled false ])
                []

        vstack
            [ widthFill
              gap 5f
              tooltip (tr (TacticsText.instructionDescription instruction)) ]
            [ hstack
                  [ widthFill; justify Justify.SpaceBetween ]
                  [ label (Palette.bodyBold 13f Palette.textMain) (tr (TacticsText.instruction instruction)) []
                    label (Palette.body 12f Palette.textMuted) (tr levelNames[current]) [] ]
              hstack [ widthFill; gap 4f ] [ for level in 0 .. levels - 1 -> step level ] ]

    /// One toggle per routine, with what the chosen one gives and costs underneath.
    let private routineChoice
        (canAct: bool)
        (all: 'routine list)
        (textOf: 'routine -> TranslationKey * TranslationKey)
        (current: 'routine)
        (choose: 'routine -> unit)
        : Element =
        vstack
            [ widthFill; gap 6f ]
            [ hstack
                  [ widthFill; gap 6f; wrap Wrap.Wrap ]
                  [ for routine in all ->
                        Button.toggle
                            (routine = current)
                            (tr (fst (textOf routine)))
                            (if canAct then
                                 [ onClick (fun () ->
                                       if routine <> current then
                                           choose routine) ]
                             else
                                 [ enabled false ]) ]
              hint (tr (snd (textOf current))) ]

    /// One opponent on the pitch and the order about him; pressing the active order withdraws it.
    let private oppositionRow
        (live: LiveMatchState)
        (dispatch: Msg -> unit)
        (canAct: bool)
        (plan: TacticsConfig)
        (player: LivePlayer)
        : Element =
        let current = TacticalInstructions.orderAbout player.Id plan.Opposition

        hstack
            [ widthFill; gap 6f; align Align.Center ]
            [ label (Palette.body 13f Palette.textMain) (playerName live player.Id) [ flex 1f; textMaxLines 1 ]
              for order in OppositionOrder.all do
                  let active = current = Some order

                  Button.toggle
                      active
                      (tr (TacticsText.oppositionOrder (Some order)))
                      (if canAct then
                           [ onClick (fun () ->
                                 submit
                                     live
                                     dispatch
                                     (SetOppositionOrder(player.Id, (if active then None else Some order)))) ]
                       else
                           [ enabled false ]) ]

    let private tacticsPanel (live: LiveMatchState) (dispatch: Msg -> unit) : Element list =
        let plan = plannedTactics live
        let canAct = canManage live

        [ hint (tr TranslationKey.MatchTacticsHint)
          Card.create
              [ widthFill; padding 12f; gap 8f ]
              [ Label.overline (tr TranslationKey.TacticsFormation) [ textColor _.Muted; paddingTop 4f ]
                hstack
                    [ widthFill; gap 6f; wrap Wrap.Wrap ]
                    [ for formation in FormationLineups.all ->
                          Button.toggle
                              (string formation = plan.Formation)
                              (RivalCoachPresenter.formationLabel formation)
                              (if canAct then
                                   [ onClick (fun () ->
                                         if string formation <> plan.Formation then
                                             submit live dispatch (ChangeFormation formation)) ]
                               else
                                   [ enabled false ]) ] ]
          Card.create
              [ widthFill; padding 12f; gap 8f ]
              ([ Label.overline (tr TranslationKey.TacticsHowWePlay) [ textColor _.Muted; paddingTop 4f ] ]
               @ [ for instruction in TacticalInstructions.all -> dial live dispatch plan instruction ])
          Card.create
              [ widthFill; padding 12f; gap 8f ]
              [ Label.overline (tr TranslationKey.TacticsMarking) [ textColor _.Muted; paddingTop 4f ]
                hstack
                    [ widthFill; gap 6f; wrap Wrap.Wrap ]
                    [ for marking in [ Marking.Zonal; Marking.Mixed; Marking.ManToMan ] ->
                          Button.toggle
                              (marking = plan.Marking)
                              (tr (TacticsText.marking marking))
                              (if canAct then
                                   [ onClick (fun () ->
                                         if marking <> plan.Marking then
                                             submit live dispatch (SetMarking marking)) ]
                               else
                                   [ enabled false ]) ]
                Label.overline (tr TranslationKey.TacticsMovement) [ textColor _.Muted; paddingTop 4f ]
                hstack
                    [ widthFill; gap 6f; wrap Wrap.Wrap ]
                    [ for movement in [ Movement.Fixed; Movement.Free ] ->
                          Button.toggle
                              (movement = plan.Movement)
                              (tr (TacticsText.movement movement))
                              (if canAct then
                                   [ onClick (fun () ->
                                         if movement <> plan.Movement then
                                             submit live dispatch (SetMovement movement)) ]
                               else
                                   [ enabled false ]) ] ]
          Card.create
              [ widthFill; padding 12f; gap 8f ]
              [ Label.overline (tr TranslationKey.TacticsSetPieceAttack) [ textColor _.Muted; paddingTop 4f ]
                routineChoice
                    canAct
                    AttackingRoutine.all
                    TacticsText.attackingRoutine
                    plan.SetPieceAttack
                    (SetAttackingRoutine >> submit live dispatch)
                Label.overline (tr TranslationKey.TacticsSetPieceDefence) [ textColor _.Muted; paddingTop 4f ]
                routineChoice
                    canAct
                    DefendingRoutine.all
                    TacticsText.defendingRoutine
                    plan.SetPieceDefence
                    (SetDefendingRoutine >> submit live dispatch) ]
          Card.create
              [ widthFill; padding 12f; gap 6f ]
              [ Label.overline (tr TranslationKey.TacticsOpposition) [ textColor _.Muted; paddingTop 4f ]
                hint (tr TranslationKey.TacticsOppositionHint)
                vstack
                    [ widthFill; gap 4f ]
                    [ for player in (rivalSquad live).Players do
                          if player.Status = OnPitch then
                              yield oppositionRow live dispatch canAct plan player ] ] ]

    // ── Players and substitutions ───────────────────────────────────

    let private playersPanel (live: LiveMatchState) (dispatch: Msg -> unit) : Element list =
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

        [ Label.overline (tr TranslationKey.MatchYourTeam) [ textColor _.Muted; paddingTop 4f ]
          yield!
              onPitch
              |> Array.map (fun player -> playerRow live player (Some(playerDetail player)) (select player))
          Label.overline (tr TranslationKey.MatchPlayerOnBench) [ textColor _.Muted; paddingTop 4f ]
          yield!
              others
              |> Array.map (fun player ->
                  let detail =
                      if player.UsedIncoming || player.Status <> OnBench then
                          Some(playerDetail player)
                      else
                          None

                  playerRow live player detail (select player)) ]

    let private substitutionsPanel (live: LiveMatchState) (dispatch: Msg -> unit) : Element list =
        let squad = userSquad live
        let pending = pendingSubstitutions live
        let maxSubs = live.Fixture.SubstitutionRules.MaxSubstitutions
        let used = squad.SubstitutionsUsed + pending.Length

        let committed id =
            pending
            |> List.exists (fun change -> change.Outgoing = id || change.Incoming = id)

        let header =
            hstack
                [ widthFill; justify Justify.SpaceBetween; align Align.Center ]
                [ Label.overline (tr TranslationKey.MatchSubstitutions) [ textColor _.Muted; paddingTop 4f ]
                  label
                      (Palette.bodyBold 12f (if used >= maxSubs then Palette.warning else Palette.textSub))
                      (Localization.resolve
                          TranslationKey.MatchSubsUsed
                          [ "used", string squad.SubstitutionsUsed; "max", string maxSubs ])
                      [] ]

        let waiting =
            pending
            |> List.map (fun change ->
                hstack
                    [ widthFill
                      padding 10f
                      cornerRadius 6f
                      background (fill (Palette.warning.WithOpacity 0.13f))
                      border (stroke (Palette.warning.WithOpacity 0.5f)) ]
                    [ label
                          (Palette.body 12f Palette.textMain)
                          (Localization.resolve
                              TranslationKey.MatchSubWaiting
                              [ "incoming", playerName live change.Incoming
                                "outgoing", playerName live change.Outgoing ])
                          [ textWrap true; widthFill ] ])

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

                    [ Label.overline (tr TranslationKey.MatchSubPickOff) [ textColor _.Muted; paddingTop 4f ]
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

                    [ hstack
                          [ widthFill; justify Justify.SpaceBetween; align Align.Center ]
                          [ Label.overline
                                (Localization.resolve TranslationKey.MatchSubPickOn [ "name", playerName live outgoing ])
                                [ textColor _.Muted; paddingTop 4f ]
                            Button.ghost
                                (tr TranslationKey.MatchSubCancel)
                                [ onClick (fun () -> dispatch (LiveMsg(LiveMsg.SelectSubstitutionOutgoing None))) ] ]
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

        (header :: waiting) @ picker

    // ── Live chrome: side panel, banners, dock and touchline ────────

    let private sidePanel (live: LiveMatchState) (workspace: MatchDayWorkspace) (dispatch: Msg -> unit) : Element =
        let children =
            match workspace with
            | MatchDayWorkspace.Overview -> overviewPanel live dispatch
            | MatchDayWorkspace.Tactics -> tacticsPanel live dispatch
            | MatchDayWorkspace.Players -> playersPanel live dispatch
            | MatchDayWorkspace.Substitutions -> substitutionsPanel live dispatch

        hstack
            [ width panelWidth; heightFill; background (fill Palette.bgSidebar) ]
            [ vstack [ width 1f; heightFill; background (fill Palette.border) ] []
              ScrollContainer.create [ widthFill; heightFill ] [ vstack [ widthFill; gap 10f; padding 14f ] children ] ]

    let private keyMomentBanner (live: LiveMatchState) (dispatch: Msg -> unit) : Element =
        match live.Status with
        | KeyMomentStop reason ->
            hstack
                [ gap 16f
                  padding 12f
                  align Align.Center
                  cornerRadius 8f
                  background (fill (Palette.bgElevated.WithOpacity 0.95f))
                  border (stroke Palette.accent) ]
                [ vstack
                      [ gap 2f ]
                      [ label (Palette.bodyBold 11f Palette.accent) (tr TranslationKey.MatchKeyMoment) []
                        label (Palette.bodyBold 16f Palette.textMain) (keyMomentText reason) []
                        match keyMomentAdvice reason with
                        | Some advice -> label (Palette.body 14f Palette.textSub) advice []
                        | None -> () ]
                  Button.primary (tr TranslationKey.MatchResume) [ onClick (fun () -> dispatch (LiveMsg TogglePause)) ] ]
        | _ -> vstack [] []

    /// The last managerial order and what became of it; an applied one fades after a few seconds of play.
    let private commandToast (live: LiveMatchState) : Element =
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
        | None -> vstack [] []
        | Some(_, pending) ->
            let action =
                match pending.Command.Payload with
                | ChangeFormation formation ->
                    $"{tr TranslationKey.TacticsFormation}: {RivalCoachPresenter.formationLabel formation}"
                | SetTacticalDial(instruction, level) ->
                    $"{tr (TacticsText.instruction instruction)}: {tr levelNames[level]}"
                | SetMarking marking -> $"{tr TranslationKey.TacticsMarking}: {tr (TacticsText.marking marking)}"
                | SetAttackingRoutine routine ->
                    $"{tr TranslationKey.TacticsSetPieceAttack}: {tr (fst (TacticsText.attackingRoutine routine))}"
                | SetDefendingRoutine routine ->
                    $"{tr TranslationKey.TacticsSetPieceDefence}: {tr (fst (TacticsText.defendingRoutine routine))}"
                | SetOppositionOrder(rival, order) ->
                    $"{playerName live rival}: {tr (TacticsText.oppositionOrder order)}"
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
                | Queued -> tr TranslationKey.MatchChangeQueued, Palette.textSub
                | Accepted _ -> tr TranslationKey.MatchChangeAccepted, Palette.warning
                | Applied(revision, _) ->
                    Localization.resolve TranslationKey.MatchChangeApplied [ "revision", string revision ],
                    Palette.success
                | Rejected reason ->
                    Localization.resolve TranslationKey.MatchChangeRejected [ "reason", rejectionText reason ],
                    Palette.danger

            hstack
                [ maxWidth 460f
                  padding 12f
                  cornerRadius 6f
                  background (fill (Palette.bgElevated.WithOpacity 0.93f))
                  border (stroke color)
                  tooltip (tr TranslationKey.MatchChangeHint) ]
                [ vstack
                      [ gap 2f ]
                      [ label (Palette.bodyBold 13f Palette.textMain) action [ textWrap true ]
                        label (Palette.body 12f color) status [ textWrap true ] ] ]

    /// Compact reactive touchline chips driven by live engine signals (fatigue, scoreline pressure).
    /// Offers one-click tactics while keeping the full Tactics and Substitutions panels one click away.
    let private touchlineStrip (live: LiveMatchState) (dispatch: Msg -> unit) : Element option =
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

            let pill (value: string) (accent: Color) (action: unit -> unit) : Element =
                hstack
                    [ paddingHorizontal 12f
                      height 26f
                      cornerRadius 13f
                      align Align.Center
                      background (fill (accent.WithOpacity 0.14f))
                      border (stroke accent)
                      onClick action ]
                    [ label (Palette.bodyBold 12f Palette.textMain) value [] ]

            let chips =
                [ match tiredPlayer with
                  | Some player ->
                      let energy = int (player.Condition * 100.0f)

                      let value =
                          Localization.resolve
                              TranslationKey.TouchlineSubTired
                              [ "name", playerName live player.Id; "energy", string energy ]

                      yield
                          pill value Palette.warning (fun () ->
                              dispatch (LiveMsg(LiveMsg.SelectManagerWorkspace(Some MatchDayWorkspace.Substitutions)))
                              dispatch (LiveMsg(LiveMsg.SelectSubstitutionOutgoing(Some player.Id))))
                  | None -> ()
                  match suggestedPlaybook with
                  | Some playbook ->
                      let keys = TacticsText.playbook playbook
                      yield pill (tr keys.Name) Palette.accent (fun () -> submit live dispatch (ApplyPlaybook playbook))
                  | None -> () ]

            if chips.IsEmpty then
                None
            else
                let fullTacticsChip =
                    pill (tr TranslationKey.TouchlineQuickTactics) Palette.borderLight (fun () ->
                        dispatch (LiveMsg(LiveMsg.SelectManagerWorkspace(Some MatchDayWorkspace.Tactics))))

                Some(
                    hstack
                        [ widthFill
                          gap 8f
                          padding 8f
                          background (fill Palette.bgSidebar)
                          border (stroke Palette.border) ]
                        (chips @ [ fullTacticsChip ])
                )

    /// One dock button: an icon and label, selected or disabled as the match state says.
    let private dockButton
        (value: string)
        (icon: IconKind option)
        (selected: bool)
        (canAct: bool)
        (action: unit -> unit)
        : Element =
        let color =
            if not canAct then
                (Palette.theme ()).Interactive.DisabledForeground
            elif selected then
                Palette.accent
            else
                Palette.textSub

        hstack
            ([ height 34f
               paddingHorizontal 10f
               gap 5f
               cornerRadius 8f
               shrink 0f
               align Align.Center
               background (fill (if selected then Palette.bgCardHover else Palette.bgElevated))
               border (stroke (if selected then Palette.accent else Palette.border)) ]
             @ if canAct then
                   [ cursor Fenix.Platform.Cursor.Hand; onClick action ]
               else
                   [ enabled false ])
            [ match icon with
              | Some kind -> yield UiIcons.draw kind 15f color
              | None -> ()
              yield label (Palette.bodyBold 12.5f color) value [] ]

    let private controlDock
        (live: LiveMatchState)
        (camera: ViewerCamera)
        (readPlay: bool)
        (showPitchControl: bool)
        (showFps: bool)
        (highlight: HighlightFilter)
        (dispatch: Msg -> unit)
        : Element =
        // A recording can be paused and sped up like a live match; only the manager's own changes stay live-only.
        let canPlay = live.Status <> Finished
        let canChangeFilter = canPlay && live.Source = LiveSession

        let highlightIndex =
            highlightChoices |> Array.findIndex (fun (mode, _) -> mode = highlight)

        let cameraIndex = cameraChoices |> Array.findIndex (fun (mode, _) -> mode = camera)

        let highlightSelector =
            ComboBox.create
                (ComboBox.indexed (highlightChoices |> Array.map (fun (_, key) -> tr key) |> List.ofArray))
                (Some highlightIndex)
                ""
                [ width 144f; enabled canChangeFilter ]
                (fun index ->
                    let mode, _ = highlightChoices[index]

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

                        submit live dispatch (SetHighlightFilter mode))

        let cameraSelector =
            ComboBox.create
                (ComboBox.indexed (cameraChoices |> Array.map (fun (_, key) -> tr key) |> List.ofArray))
                (Some cameraIndex)
                ""
                [ width 144f ]
                (fun index ->
                    let mode, _ = cameraChoices[index]

                    if mode <> camera then
                        dispatch (LiveMsg(LiveMsg.SelectViewerCamera mode)))

        // Clicking the open workspace closes the panel and gives the pitch the whole width.
        let workspace (value: string) (icon: IconKind) (target: MatchDayWorkspace) =
            let selected = live.Ui.ManagerWorkspace = Some target

            dockButton value (Some icon) selected true (fun () ->
                dispatch (LiveMsg(LiveMsg.SelectManagerWorkspace(if selected then None else Some target))))

        let isPaused =
            match live.Status with
            | Paused
            | KeyMomentStop _
            | HalfTime -> true
            | _ -> false

        let speed (value: string) (speedValue: LiveSpeed) =
            dockButton value None (live.Speed = speedValue) canPlay (fun () ->
                if live.Speed <> speedValue then
                    submit live dispatch (SetLiveSpeed speedValue))

        // Jumps play forward through the same seek the replay uses; what was skipped still reaches the stats, the
        // chance flow and the commentary, so nothing that happened is lost.
        let skip minutes =
            let ticks =
                minutes * 60 * SimulationClock.defaultClock.SubTicksPerSecond * 1<subtick>

            dockButton $"+{minutes}'" None false canPlay (fun () ->
                submit live dispatch (SkipAhead(live.Clock.Elapsed + ticks)))

        let evidenceOpen = live.Ui.IntelligenceWorkspace = Events

        let dockDivider () =
            vstack [ width 1f; height 22f; background (fill Palette.border) ] []

        hstack
            [ widthFill
              gap 6f
              paddingHorizontal 10f
              paddingVertical 8f
              align Align.Center
              justify Justify.SpaceBetween
              wrap Wrap.Wrap
              background (fill Palette.bgSidebar)
              border (stroke Palette.border) ]
            [ hstack
                  [ gap 4f; align Align.Center ]
                  [ workspace (tr TranslationKey.MatchOverview) IconKind.Home MatchDayWorkspace.Overview
                    workspace (tr TranslationKey.Tactics) IconKind.SoccerField MatchDayWorkspace.Tactics
                    workspace (tr TranslationKey.MatchPlayers) IconKind.UsersGroup MatchDayWorkspace.Players
                    workspace
                        (tr TranslationKey.MatchSubstitutions)
                        IconKind.ArrowsExchange
                        MatchDayWorkspace.Substitutions ]
              dockDivider ()
              hstack
                  [ gap 4f; align Align.Center ]
                  [ highlightSelector
                    cameraSelector
                    dockButton (tr TranslationKey.ReadPlay) None readPlay true (fun () ->
                        dispatch (LiveMsg(LiveMsg.SetReadPlay(not readPlay))))
                    dockButton (tr TranslationKey.MatchEvidence) None evidenceOpen true (fun () ->
                        dispatch (
                            LiveMsg(LiveMsg.SelectIntelligenceWorkspace(if evidenceOpen then Commentary else Events))
                        ))
                    dockButton "Control" None showPitchControl true (fun () ->
                        dispatch (LiveMsg(LiveMsg.SetShowPitchControl(not showPitchControl))))
                    dockButton "FPS" None showFps true (fun () -> dispatch (LiveMsg(LiveMsg.SetShowFps(not showFps)))) ]
              dockDivider ()
              hstack
                  [ gap 4f; align Align.Center ]
                  [ label (Palette.bodyBold 12f (statusColor live.Status)) (statusText live.Status) [ paddingRight 6f ]
                    dockButton
                        (tr (
                            if isPaused then
                                TranslationKey.MatchResume
                            else
                                TranslationKey.MatchPause
                        ))
                        (Some(
                            if isPaused then
                                IconKind.PlayerPlay
                            else
                                IconKind.PlayerPause
                        ))
                        isPaused
                        canPlay
                        (fun () -> dispatch (LiveMsg LiveMsg.TogglePause))
                    |> shortcut Navigation.Shortcuts.pauseMatch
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
                        (Some IconKind.PlayerSkipForward)
                        (live.Status = Finished)
                        true
                        (fun () ->
                            if live.Status = Finished then
                                dispatch (LiveMsg LiveMsg.ConfirmFinish)
                            else
                                dispatch (Navigate Route.Home)) ] ]

    // ── Evidence inspector and replay timeline ──────────────────────

    let private notify (dispatch: Msg -> unit) (title: string) (body: string) =
        dispatch (
            AppMsgs.NotificationMsg(
                AppMsgs.PushNotification
                    { Id = 0
                      Icon = IconKind.InfoCircle
                      Title = title
                      Body = body
                      IsRead = false }
            )
        )

    let private evidenceText (color: Color) (value: string) : Element =
        label (Palette.body 12f color) value [ textWrap true ]

    let private evidenceLabel (value: string) : Element =
        label (Palette.body 11f Palette.textDim) value []

    /// One drop-down over labelled choices; the callback runs only when the choice changes.
    let private choiceSelect
        (choices: (string * 'a option) list)
        (selected: 'a option)
        (onSelected: 'a option -> unit)
        : Element =
        let index =
            choices
            |> List.tryFindIndex (fun (_, value) -> value = selected)
            |> Option.defaultValue 0

        ComboBox.create (ComboBox.indexed (List.map fst choices)) (Some index) "" [ widthFill ] (fun chosen ->
            let _, value = List.item chosen choices

            if value <> selected then
                onSelected value)

    /// Tick fields accept any value up to Int32.MaxValue; the reset default is that maximum.
    let private tickInput (tick: int<subtick>) (onChanged: int<subtick> -> unit) : Element =
        // The text form keeps large ticks as digits; a float would print the maximum as 2.1474836E+09.
        NumberInput.createFromText
            (string (int tick))
            "0"
            0f
            (float32 System.Int32.MaxValue)
            1f
            [ widthFill ]
            (fun (value: float32) ->
                let next =
                    (if value >= 2147483000f then
                         System.Int32.MaxValue
                     else
                         int value)
                    * 1<subtick>

                if next <> tick then
                    onChanged next)

    let private evidencePanel
        (runtimeId: MatchRuntimeId option)
        (live: LiveMatchState)
        (dispatch: Msg -> unit)
        : Element =
        let filter = live.Ui.EvidenceQuery

        let setFilter query =
            dispatch (LiveMsg(LiveMsg.SetEvidenceQuery query))

        let captured = live.Evidence |> Option.map _.Entries |> Option.defaultValue [||]

        let players: (string * PlayerId option) list =
            (tr TranslationKey.EvidenceAllPlayers, None)
            :: (live.Fixture.PlayerNames
                |> Map.toList
                |> List.map (fun (id, name) -> (sprintf "%s (#%d)" name (int id), Some id)))

        let actions: (string * ActionId option) list =
            (tr TranslationKey.EvidenceAllActions, None)
            :: (Array.append (captured |> Array.choose Observation.actionId) (filter.Action |> Option.toArray)
                |> Array.distinct
                |> Array.map (fun (ActionId id) ->
                    (Localization.resolve TranslationKey.EvidenceActionLabel [ "id", string id ], Some(ActionId id)))
                |> List.ofArray)

        let events: (string * EventId option) list =
            (tr TranslationKey.EvidenceAllEvents, None)
            :: (Array.append
                    (captured
                     |> Array.choose (fun entry ->
                         match entry.Data with
                         | EventCommitted event -> Some(MatchEvent.id event)
                         | _ -> None))
                    (filter.Event |> Option.toArray)
                |> Array.distinct
                |> Array.map (fun (EventId id) ->
                    (Localization.resolve TranslationKey.EvidenceEventLabel [ "id", string id ], Some(EventId id)))
                |> List.ofArray)

        let describe (entry: ObservationEntry) =
            let explanation = Observation.explain entry

            match Observation.actor entry with
            | Some actor ->
                match live.Fixture.PlayerNames |> Map.tryFind actor with
                | Some name -> explanation.Replace(sprintf "%A" actor, name)
                | None -> explanation
            | None -> explanation

        let rec chain (snapshot: ObservationSnapshot) (depth: int) (entry: ObservationEntry) : Element list =
            let own = [ evidenceText Palette.textMain (describe entry) ]

            if depth = 0 then
                own
            else
                let causes = Observation.causes snapshot entry |> List.ofSeq

                let outside =
                    if entry.Cause.IsSome && causes.IsEmpty then
                        [ evidenceText Palette.warning (tr TranslationKey.EvidenceOutsideWindow) ]
                    else
                        []

                let nested =
                    causes
                    |> List.collect (fun cause ->
                        let (ObservationId id) = cause.Id

                        [ evidenceText
                              Palette.accent
                              (Localization.resolve
                                  TranslationKey.EvidenceBecause
                                  [ "id", string id; "tick", string (int cause.Tick) ])
                          vstack [ paddingLeft 12f; gap 4f ] (chain snapshot (depth - 1) cause) ])

                own @ outside @ nested

        let record (snapshot: ObservationSnapshot) (entry: ObservationEntry) : Element =
            let (ObservationId id) = entry.Id

            Card.create
                [ widthFill; padding 10f; gap 6f ]
                (label
                    (Palette.bodyBold 12f Palette.accent)
                    (Localization.resolve
                        TranslationKey.EvidenceRecordTitle
                        [ "id", string id; "tick", string (int entry.Tick) ])
                    []
                 :: chain snapshot 3 entry)

        let rows: Element list =
            match live.Evidence with
            | None -> [ evidenceText Palette.textDim (tr TranslationKey.EvidenceWaiting) ]
            | Some snapshot ->
                let retained = Observation.query filter snapshot |> Result.defaultValue [||]
                let newest = retained |> Array.rev |> Array.truncate 24

                let counts =
                    [ evidenceText
                          Palette.textDim
                          (Localization.resolve
                              TranslationKey.EvidenceCounts
                              [ "total", string snapshot.Total; "evicted", string snapshot.Evicted ])
                      evidenceText
                          Palette.textDim
                          (Localization.resolve
                              TranslationKey.EvidenceMatches
                              [ "matched", string retained.Length
                                "from", string (int filter.FromTick)
                                "until", string (int filter.UntilTick) ]) ]

                let unlinked =
                    if snapshot.Unlinked > 0UL then
                        [ evidenceText
                              Palette.warning
                              (Localization.resolve
                                  TranslationKey.EvidenceUnlinked
                                  [ "count", string snapshot.Unlinked ]) ]
                    else
                        []

                let disclaimer =
                    [ evidenceText Palette.textSub (tr TranslationKey.EvidenceDisclaimer) ]

                let empty =
                    if newest.Length = 0 then
                        [ evidenceText Palette.textDim (tr TranslationKey.EvidenceNoRetained) ]
                    else
                        []

                counts
                @ unlinked
                @ disclaimer
                @ empty
                @ (newest |> Array.toList |> List.map (record snapshot))

        let controls: Element list =
            [ choiceSelect players live.Ui.SelectedPlayerId (fun id -> dispatch (LiveMsg(LiveMsg.SelectPlayer id)))
              choiceSelect actions filter.Action (fun action -> setFilter { filter with Action = action })
              choiceSelect events filter.Event (fun event -> setFilter { filter with Event = event })
              evidenceLabel (tr TranslationKey.EvidenceFromTick)
              tickInput filter.FromTick (fun tick -> setFilter { filter with FromTick = tick })
              evidenceLabel (tr TranslationKey.EvidenceUntilTick)
              tickInput filter.UntilTick (fun tick -> setFilter { filter with UntilTick = tick })
              Button.secondary
                  (tr TranslationKey.EvidenceReset)
                  [ onClick (fun () ->
                        setFilter
                            { filter with
                                Action = None
                                Event = None
                                FromTick = 0<subtick>
                                UntilTick = System.Int32.MaxValue * 1<subtick> }) ]
              Button.secondary
                  (tr TranslationKey.EvidenceCaptureSelected)
                  (match runtimeId, live.Ui.SelectedPlayerId with
                   | Some _, Some _ ->
                       [ onClick (fun () ->
                             let capture =
                                 match runtimeId, live.Ui.SelectedPlayerId with
                                 | Some rid, Some id ->
                                     MatchRuntime.selectUpcoming
                                         rid
                                         id
                                         (SimulationClock.defaultClock.SubTicksPerSecond * 60 * 1<tickDelta>)
                                 | None, _ -> Result.Error(tr TranslationKey.EvidenceCaptureUnavailable)
                                 | _, None -> Result.Error(tr TranslationKey.EvidenceSelectFirst)

                             match capture with
                             | Result.Ok() ->
                                 notify
                                     dispatch
                                     (tr TranslationKey.EvidenceCaptureStarted)
                                     (tr TranslationKey.EvidenceCaptureStartedBody)
                             | Result.Error error ->
                                 notify dispatch (tr TranslationKey.EvidenceCaptureUnavailable) error) ]
                   | _ -> [ disabledBecause (tr TranslationKey.DisabledTitle) ])
              Button.secondary
                  (tr TranslationKey.EvidenceStopCapture)
                  (if runtimeId.IsSome then
                       [ onClick (fun () ->
                             match runtimeId with
                             | Some rid ->
                                 match MatchRuntime.selectObservation rid None with
                                 | Result.Ok() ->
                                     notify
                                         dispatch
                                         (tr TranslationKey.EvidenceCaptureStopped)
                                         (tr TranslationKey.EvidenceCaptureStoppedBody)
                                 | Result.Error error ->
                                     notify dispatch (tr TranslationKey.EvidenceCaptureUnavailable) error
                             | None ->
                                 notify
                                     dispatch
                                     (tr TranslationKey.EvidenceCaptureUnavailable)
                                     (tr TranslationKey.EvidenceCaptureUnavailable)) ]
                   else
                       [ disabledBecause (tr TranslationKey.DisabledTitle) ])
              Button.secondary
                  (tr TranslationKey.EvidenceExport)
                  (if runtimeId.IsSome then
                       [ onClick (fun () ->
                             async {
                                 let! captured =
                                     match runtimeId with
                                     | Some rid -> MatchRuntime.captureObservation rid |> Async.AwaitTask
                                     | None -> async.Return(Result.Error(tr TranslationKey.EvidenceExportUnavailable))

                                 match captured with
                                 | Result.Error error ->
                                     notify dispatch (tr TranslationKey.EvidenceExportUnavailable) error
                                 | Result.Ok archive ->
                                     let! saved =
                                         System.Threading.Tasks.Task.Run(fun () ->
                                             try
                                                 let folder =
                                                     System.IO.Path.Combine(AppPaths.gameDirectory (), "Diagnostics")

                                                 System.IO.Directory.CreateDirectory folder |> ignore

                                                 let path =
                                                     System.IO.Path.Combine(
                                                         folder,
                                                         sprintf
                                                             "match-%d-%s.json"
                                                             archive.Input.MatchId
                                                             (System.DateTime.UtcNow.ToString(
                                                                 "yyyyMMdd-HHmmss-fffffff"
                                                             ))
                                                     )

                                                 System.IO.File.WriteAllText(
                                                     path,
                                                     MatchObservationArchive.encode archive
                                                 )

                                                 Result.Ok path
                                             with error ->
                                                 Result.Error error.Message)
                                         |> Async.AwaitTask

                                     match saved with
                                     | Result.Ok path -> notify dispatch (tr TranslationKey.EvidenceExported) path
                                     | Result.Error error ->
                                         notify dispatch (tr TranslationKey.EvidenceExportFailed) error
                             }
                             |> Async.StartImmediate) ]
                   else
                       [ disabledBecause (tr TranslationKey.DisabledTitle) ]) ]

        vstack
            [ width 380f
              heightFill
              padding 14f
              gap 10f
              background (fill Palette.bgSidebar)
              border (stroke Palette.border) ]
            [ label (Palette.bodyBold 12f Palette.accent) (tr TranslationKey.MatchEvidenceTitle) []
              ScrollContainer.create [ widthFill; heightFill; gap 10f ] (controls @ rows) ]

    let private momentColor (kind: ReplayMomentKind) : Color =
        // Semantic palette tokens so match timeline markers stay readable on both dark and light themes.
        match kind with
        | ReplayMomentKind.Goal -> Palette.success
        | ReplayMomentKind.Save -> Palette.accentAlt
        | ReplayMomentKind.Woodwork
        | ReplayMomentKind.Penalty -> Palette.textMuted
        | ReplayMomentKind.FreeKick -> Palette.accentAlt
        | ReplayMomentKind.Corner -> Palette.hot
        | ReplayMomentKind.YellowCard -> Palette.warning
        | ReplayMomentKind.RedCard -> Palette.danger
        | ReplayMomentKind.Substitution -> Palette.accent

    /// Recording bar: the playhead, one marker per moment, and seeks by bar, marker or moment step.
    let private replayTimeline
        (live: LiveMatchState)
        (moments: ReplayMoment list)
        (total: int<subtick>)
        (dispatch: Msg -> unit)
        : Element =
        let totalTicks = max 1 (int total)
        let playhead = int live.Clock.Elapsed

        let leadTicks =
            ReplayMoments.leadSeconds * SimulationClock.defaultClock.SubTicksPerSecond

        let seek (tick: int) =
            dispatch (LiveMsg(LiveMsg.SeekReplay(max 0 tick * 1<subtick>)))

        let momentStarts =
            moments |> List.map (fun moment -> max 0 (int moment.Tick - leadTicks))

        let previousStart =
            momentStarts |> List.filter (fun start -> start < playhead) |> List.tryLast

        let nextStart = momentStarts |> List.tryFind (fun start -> start > playhead)

        let positionOf (width: float32) (tick: int) =
            float32 tick / float32 totalTicks * width

        // The drawing reports its width only when it is drawn; clicks read the last width it reported.
        let barWidth = ref 1f

        // A click within a few pixels of a marker seeks to that moment; any other click seeks by position.
        let seekAt (x: float32) =
            let width = max 1f barWidth.Value

            match
                moments
                |> List.tryFind (fun moment -> abs (positionOf width (int moment.Tick) - x) <= 4f)
            with
            | Some moment -> seek (int moment.Tick - leadTicks)
            | None -> seek (int (x / width * float32 totalTicks))

        let bar: Element =
            Drawing.create
                [ widthFill; flex 1f; height 30f; onPointerDown (fun point -> seekAt point.X) ]
                (fun context ->
                    let canvas = context.Canvas
                    let bounds = context.Bounds
                    barWidth.Value <- bounds.Width
                    let ox = bounds.X
                    let oy = bounds.Y

                    canvas.DrawRoundedRect(
                        bounds,
                        6f,
                        Some(Palette.fill Palette.bgMain),
                        Some { Width = 1f; Color = Palette.border }
                    )

                    for moment in moments do
                        let x = ox + positionOf bounds.Width (int moment.Tick)

                        canvas.DrawRect(
                            { X = x - 2f
                              Y = oy + 4f
                              Width = 4f
                              Height = bounds.Height - 8f },
                            Some(Palette.fill (momentColor moment.Kind)),
                            None
                        )

                    let px = ox + positionOf bounds.Width playhead

                    canvas.DrawRect(
                        { X = px - 1f
                          Y = oy
                          Width = 2f
                          Height = bounds.Height },
                        Some(Palette.fill Palette.accent),
                        None
                    ))

        let stepButton (caption: string) (target: int option) : Element =
            Button.secondary
                caption
                (match target with
                 | Some _ -> [ onClick (fun () -> target |> Option.iter seek) ]
                 | None -> [ disabledBecause (tr TranslationKey.DisabledTitle) ])

        hstack
            [ widthFill
              gap 8f
              padding 6f
              align Align.Center
              background (fill Palette.bgSidebar) ]
            [ stepButton (tr TranslationKey.ReplayPreviousMoment) previousStart
              bar
              stepButton (tr TranslationKey.ReplayNextMoment) nextStart ]

    let private liveView
        (state: State)
        (runtimeId: MatchRuntimeId option)
        (live: LiveMatchState)
        (dispatch: Msg -> unit)
        : Element =
        if state.Match.CleanView then
            vstack [ widthFill; heightFill ] []
        else
            // Evidence replaces the manager panel while it is open, as in the original view.
            let side =
                match live.Ui.IntelligenceWorkspace, live.Ui.ManagerWorkspace with
                | Events, _ -> Some(evidencePanel runtimeId live dispatch)
                | _, Some workspace -> Some(sidePanel live workspace dispatch)
                | _, None -> None

            let fixtureEvents =
                match state.Mode with
                | InGame(gs, _) ->
                    findFixture gs live.Fixture.MatchId
                    |> Option.map (fun fixture -> fixture.Events)
                    |> Option.defaultValue []
                | _ -> []

            let replay =
                if live.Source = FootballEngine.LiveMatch.RecordedReplay then
                    let moments = ReplayMoments.ofEvents fixtureEvents

                    let total =
                        fixtureEvents
                        |> List.fold (fun last (event: MatchEvent) -> max last event.Tick) 0<subtick>

                    Some(replayTimeline live moments total dispatch)
                else
                    None

            let touchline = touchlineStrip live dispatch

            vstack
                [ widthFill; heightFill ]
                [ hstack
                      [ widthFill; heightFill; flex 1f ]
                      [ vstack
                            [ flex 1f; heightFill ]
                            [ if live.Status = Preparing then
                                  // The first match compiles the stadium's shaders, which takes several seconds of black.
                                  vstack
                                      [ widthFill; flex 1f; gap 12f; align Align.Center; justify Justify.Center ]
                                      [ label
                                            (Palette.display 28f Palette.textMain)
                                            (tr TranslationKey.MatchPreparingTitle)
                                            []
                                        label
                                            (Palette.body 13f Palette.textMuted)
                                            (tr TranslationKey.MatchFirstLoadDetail)
                                            [ textWrap true; width 520f; textAlign TextAlign.Center ] ]
                              else
                                  vstack
                                      [ widthFill; flex 1f; justify Justify.End; padding 16f; gap 10f ]
                                      [ hstack [ widthFill; justify Justify.Center ] [ keyMomentBanner live dispatch ]
                                        commandToast live ]
                              PitchArea.pitchEnd () ]
                        match side with
                        | Some panel -> panel
                        | None -> vstack [] [] ]
                  match replay with
                  | Some bar -> bar
                  | None -> vstack [] []
                  match touchline with
                  | Some strip -> strip
                  | None -> vstack [] []
                  controlDock
                      live
                      state.Match.Camera
                      state.Match.ReadPlay
                      state.Match.ShowPitchControl
                      state.Match.ShowFps
                      state.Settings.MatchView.HighlightFilter
                      dispatch
                  PitchArea.pageEnd () ]

    let private noMatch (error: string option) : Element =
        vstack
            [ widthFill
              heightFill
              gap 12f
              align Align.Center
              justify Justify.Center
              background (fill Palette.bgMain) ]
            [ label
                  (Palette.display 28f Palette.textMain)
                  (tr (
                      if error.IsSome then
                          TranslationKey.MatchCouldNotStart
                      else
                          TranslationKey.MatchPreparingTitle
                  ))
                  []
              label
                  (Palette.body 13f (if error.IsSome then Palette.danger else Palette.textMuted))
                  (error |> Option.defaultValue (tr TranslationKey.MatchConnectingDetail))
                  [ textWrap true; width 520f; textAlign TextAlign.Center ] ]

    // ── Pre-match: the lineup, the opponent and the way into the match ──

    /// The fixture as a scoreboard: both clubs at the same distance from the centre, whatever their names measure.
    let private scoreboard (gs: GameState) (fixture: MatchFixture) : Element =
        let side clubId =
            Ui.scarf (ClubIdentity.kitOf gs clubId) (clubName gs clubId) 58f 32f [ flex 1f; minWidth 0f ]

        Card.create
            [ widthFill; padding 24f; gap 14f; align Align.Center ]
            [ text 13f Palette.accent $"{competitionName gs fixture} · {dateText fixture.ScheduledDate}"
              hstack
                  [ widthFill; gap 24f; align Align.Center ]
                  [ side fixture.HomeClubId
                    label (Palette.display 40f Palette.textDim) (tr TranslationKey.MatchVersus) []
                    side fixture.AwayClubId ] ]

    /// Where both sides stand before kickoff: league place, points, goal difference and the last results.
    let private headToHead (gs: GameState) (fixture: MatchFixture) : Element =
        let standing clubId =
            gs.Competitions
            |> Map.toSeq
            |> Seq.choose (fun (_, competition) ->
                match competition.Type with
                | NationalLeague _ ->
                    Competition.rankedStandings competition
                    |> List.tryFindIndex (fun (id, _) -> id = clubId)
                    // The table only has a line for a club once it has played, so a season opener shows no figures.
                    |> Option.bind (fun index ->
                        competition.Standings
                        |> Map.tryFind clubId
                        |> Option.map (fun standing -> index + 1, standing))
                | _ -> None)
            |> Seq.tryHead

        let home = standing fixture.HomeClubId
        let away = standing fixture.AwayClubId

        let figure (read: int * LeagueStanding -> string) side =
            side
            |> Option.map read
            |> Option.defaultValue "—"
            |> fun value -> label (Palette.display 22f Palette.textMain) value []

        let form clubId =
            hstack
                [ gap 5f ]
                [ match gs.Clubs |> Map.tryFind clubId with
                  | Some club ->
                      for result in club.RecentResults |> List.truncate 5 do
                          Ui.resultChip result 24f
                  | None -> () ]

        let row (title: TranslationKey) (homeCell: Element) (awayCell: Element) =
            hstack
                [ widthFill
                  gap 12f
                  paddingVertical 9f
                  align Align.Center
                  borderBottom (stroke Palette.border) ]
                [ hstack [ flex 1f; justify Justify.End ] [ homeCell ]
                  hstack
                      [ width 150f; shrink 0f; justify Justify.Center ]
                      [ Label.overline (tr title) [ textColor _.Dim ] ]
                  hstack [ flex 1f ] [ awayCell ] ]

        let place = figure (fun (position, _) -> string position)
        let points = figure (fun (_, standing) -> string standing.Points)

        let goalDifference =
            figure (fun (_, standing) -> (standing.GoalsFor - standing.GoalsAgainst).ToString "+0;-0;0")

        panelSection
            (tr TranslationKey.PrematchComparison)
            [ vstack
                  [ widthFill ]
                  [ row TranslationKey.StatPosition (place home) (place away)
                    row TranslationKey.TablePoints (points home) (points away)
                    row TranslationKey.HomeTableGoalDiff (goalDifference home) (goalDifference away)
                    row TranslationKey.BoardRecentForm (form fixture.HomeClubId) (form fixture.AwayClubId) ] ]

    /// What the user's own staff have learned about the rival over past meetings.
    let private rivalStyle (state: State) (gs: GameState) : Element =
        let report =
            ScoutingSlice.rivalReport (CareerBalance.forSave (Some state.SaveSettings)) gs
            |> Option.filter (fun report -> not report.Findings.IsEmpty)

        let wording label =
            match label with
            | "Left corridor" -> Some TranslationKey.StyleLeftCorridor
            | "Center corridor" -> Some TranslationKey.StyleCenterCorridor
            | "Right corridor" -> Some TranslationKey.StyleRightCorridor
            | "Short passing" -> Some TranslationKey.StyleShortPassing
            | "Long passing" -> Some TranslationKey.StyleLongBalls
            | "Near-range shooting" -> Some TranslationKey.StyleNearShots
            | "Crossing" -> Some TranslationKey.StyleCrosses
            | "Direct play" -> Some TranslationKey.StyleDirect
            | _ -> None

        panelSection
            (tr TranslationKey.RivalPlayTitle)
            [ match report with
              | None -> text 13f Palette.textMuted (tr TranslationKey.RivalPlayUnknown)
              | Some report ->
                  text
                      13f
                      Palette.textSub
                      (Localization.resolve
                          TranslationKey.RivalPlayLikes
                          [ "confidence", string (int (report.Confidence * 100.0)) ])

                  hstack
                      [ gap 8f; wrap Wrap.Wrap ]
                      [ for finding in report.Findings do
                            match wording finding.Label with
                            | Some key -> Badge.create Tone.Info ((tr key).ToUpperInvariant()) []
                            | None -> () ] ]

    let private prematch (state: State) (gs: GameState) (matchId: MatchId) (dispatch: Msg -> unit) : Element =
        let fixture = findFixture gs matchId
        let readiness = CareerFlow.lineupReadiness gs

        let canStart =
            not state.IsProcessing
            && readiness.IsReady
            && (fixture
                |> Option.exists (fun fixture ->
                    not fixture.Played
                    && fixture.ScheduledDate.Date = gs.CurrentDate.Date
                    && MatchFixture.involves gs.UserClubId fixture))

        let startProps =
            if canStart then
                [ onClick (fun () -> dispatch (Navigate(Route.Match(matchId, MatchPhase.Live)))) ]
            else
                [ disabledBecause (tr TranslationKey.DisabledTitle) ]

        let currentPlan =
            match TacticsSlice.Query.currentLineup gs with
            | Some lineup ->
                [ text
                      14f
                      Palette.textMain
                      (Localization.resolve
                          TranslationKey.CurrentPlan
                          [ "formation", RivalCoachPresenter.formationLabel lineup.Formation ]) ]
            | None -> []

        let preparation =
            panelSection
                (tr TranslationKey.BeforeKickoff)
                [ text 14f Palette.textSub (tr TranslationKey.PreparationHint)
                  yield! LineupStatus.lines gs
                  yield! currentPlan
                  hstack
                      [ gap 10f; wrap Wrap.Wrap ]
                      [ Button.primary (tr TranslationKey.StartPreparedMatch) startProps
                        if not readiness.IsReady || not readiness.TiredStarters.IsEmpty then
                            Button.create
                                ButtonVariant.Secondary
                                (Ui.buttonIcon (Some IconKind.ArrowsExchange))
                                (tr TranslationKey.SuggestLineup)
                                [ onClick (fun () -> dispatch (TacticsMsg TacticsMsg.QuickPick)) ]
                        Button.secondary
                            (tr TranslationKey.ReviewLineup)
                            [ onClick (fun () -> dispatch (Navigate(Route.Tactics TacticsRoute.Overview))) ]
                        Button.secondary
                            (tr TranslationKey.ReturnHome)
                            [ onClick (fun () -> dispatch (Navigate Route.Home)) ] ] ]

        Ui.scrollPage
            [ match fixture with
              | Some fixture -> scoreboard gs fixture
              | None -> text 16f Palette.warning (tr TranslationKey.NoScheduledFixture)
              Ui.columns
                  420f
                  [ [ preparation
                      yield!
                          fixture
                          |> Option.filter (fun fixture ->
                              // Before the first round both sides are blank, and an empty comparison says nothing.
                              [ fixture.HomeClubId; fixture.AwayClubId ]
                              |> List.exists (fun id ->
                                  gs.Clubs |> Map.tryFind id |> Option.exists (_.RecentResults.IsEmpty >> not)))
                          |> Option.map (headToHead gs)
                          |> Option.toList ]
                    [ yield! RivalCard.forNextMatch state gs dispatch |> Option.toList
                      rivalStyle state gs ] ] ]

    // ── Post-match report: what the numbers were and where on the pitch it happened ──

    let private reportPitchWidth = 420f

    let private reportPitchHeight =
        reportPitchWidth * float32 (float Pitch.Width) / float32 (float Pitch.Length)

    let private reportScale = reportPitchWidth / float32 (float Pitch.Length)

    let private reportLine =
        { R = 255uy
          G = 255uy
          B = 255uy
          A = 140uy }

    let private reportLineStroke = { Width = 1f; Color = reportLine }
    let private reportPitchColor = Palette.color "#1E5E37"

    /// The two sides keep one colour on every panel, so a dot on the shot map and a bar in the comparison read as
    /// the same team without a legend.
    let private sideColor (side: ClubSide) =
        if side = ClubSide.Home then
            Palette.accent
        else
            Palette.accentAlt

    let private playerLabel (gs: GameState) (id: PlayerId) =
        GameState.playerName gs id |> Option.defaultValue (string (int id))

    let private compareRow (title: string) (home: float) (away: float) (format: float -> string) : Element =
        let top = max home away
        let share value = if top > 0.0 then value / top else 0.0

        // The bars share what the row has left: at a fixed width they squeezed the title down to two letters.
        let bar (value: float) (color: Color) (alignEnd: bool) : Element =
            let filled = float32 (max 0.0 (min 1.0 (share value)))

            let part size paint =
                vstack [ flex size; height 6f; cornerRadius 3f; background paint ] []

            hstack
                [ flex 1f
                  height 6f
                  cornerRadius 3f
                  align Align.Center
                  justify (if alignEnd then Justify.End else Justify.Start)
                  background (fill (color.WithOpacity 0.15f)) ]
                [ if alignEnd && filled < 1f then
                      part (1f - filled) (fill Color.Transparent)
                  if filled > 0f then
                      part filled (fill color)
                  if not alignEnd && filled < 1f then
                      part (1f - filled) (fill Color.Transparent) ]

        hstack
            [ widthFill; gap 12f; align Align.Center ]
            [ label (Palette.bodyBold 15f Palette.textMain) (format home) [ width 48f; textAlign TextAlign.Right ]
              bar home (sideColor ClubSide.Home) true
              label (Palette.body 13f Palette.textSub) title [ width 150f; textAlign TextAlign.Center ]
              bar away (sideColor ClubSide.Away) false
              label (Palette.bodyBold 15f Palette.textMain) (format away) [ width 48f ] ]

    let private comparison (gs: GameState) (fixture: MatchFixture) (report: MatchReport) : Element =
        let h, a = report.Home, report.Away
        let count (value: float) = string (int value)
        let percent (value: float) = $"{System.Math.Round(value * 100.0)}%%"

        let accuracy (t: TeamReport) =
            if t.Passes > 0 then
                float t.PassesCompleted / float t.Passes
            else
                0.0

        panelSection
            (tr TranslationKey.ReportComparison)
            [ hstack
                  [ widthFill; justify Justify.SpaceBetween ]
                  [ label (Palette.bodyBold 13f (sideColor ClubSide.Home)) (clubName gs fixture.HomeClubId) []
                    label (Palette.bodyBold 13f (sideColor ClubSide.Away)) (clubName gs fixture.AwayClubId) [] ]
              compareRow (tr TranslationKey.ReportPossession) h.Possession a.Possession percent
              compareRow (tr TranslationKey.ReportShots) (float h.Shots) (float a.Shots) count
              compareRow (tr TranslationKey.ReportOnTarget) (float h.OnTarget) (float a.OnTarget) count
              compareRow "xG" h.XG a.XG (fun v -> v.ToString("0.00"))
              compareRow (tr TranslationKey.ReportPasses) (float h.Passes) (float a.Passes) count
              compareRow (tr TranslationKey.ReportPassAccuracy) (accuracy h) (accuracy a) percent
              compareRow (tr TranslationKey.ReportCrosses) (float h.Crosses) (float a.Crosses) count
              compareRow (tr TranslationKey.ReportTackles) (float h.Tackles) (float a.Tackles) count
              compareRow (tr TranslationKey.ReportInterceptions) (float h.Interceptions) (float a.Interceptions) count
              compareRow (tr TranslationKey.ReportSaves) (float h.Saves) (float a.Saves) count
              compareRow (tr TranslationKey.ReportCorners) (float h.Corners) (float a.Corners) count
              compareRow (tr TranslationKey.ReportFouls) (float h.Fouls) (float a.Fouls) count
              compareRow (tr TranslationKey.ReportOffsides) (float h.Offsides) (float a.Offsides) count
              compareRow (tr TranslationKey.ReportYellows) (float h.Yellows) (float a.Yellows) count
              compareRow (tr TranslationKey.ReportReds) (float h.Reds) (float a.Reds) count ]

    /// The pitch on the canvas: the grass, the lines at the same sizes as the original, and whatever `layer` draws
    /// on top, with its origin at the pitch's top-left corner.
    let private reportPitch (layer: ICanvas -> float32 -> float32 -> unit) : Element =
        Drawing.create [ width reportPitchWidth; height reportPitchHeight; cornerRadius 6f ] (fun context ->
            let canvas = context.Canvas
            let ox = context.Bounds.X
            let oy = context.Bounds.Y

            let box left top w h =
                { X = ox + left
                  Y = oy + top
                  Width = w
                  Height = h }

            canvas.DrawRoundedRect(
                box 0f 0f reportPitchWidth reportPitchHeight,
                6f,
                Some(Palette.fill reportPitchColor),
                None
            )

            canvas.DrawRect(box 0f 0f reportPitchWidth reportPitchHeight, None, Some reportLineStroke)

            canvas.DrawLine(
                pt (ox + reportPitchWidth / 2f) oy,
                pt (ox + reportPitchWidth / 2f) (oy + reportPitchHeight),
                reportLineStroke
            )

            let radius = 9.15f * reportScale

            canvas.DrawPath(
                Path.Circle(pt (ox + reportPitchWidth / 2f) (oy + reportPitchHeight / 2f), radius),
                None,
                Some reportLineStroke
            )

            let area depth halfWidth =
                let w = float32 depth * reportScale
                let h = 2f * float32 halfWidth * reportScale
                let top = (reportPitchHeight - h) / 2f
                canvas.DrawRect(box 0f top w h, None, Some reportLineStroke)
                canvas.DrawRect(box (reportPitchWidth - w) top w h, None, Some reportLineStroke)

            area 16.5 (float32 (float Pitch.PenaltyAreaHalfWidth))
            area 5.5 (float32 (float Pitch.GoalAreaHalfWidth))
            layer canvas ox oy)

    /// Metres on the pitch to pixels on the drawing: x runs along the length, y towards the far touchline.
    let private reportX (ox: float32) (x: float) =
        ox + float32 ((x + float (Pitch.HalfLength)) * float reportScale)

    let private reportY (oy: float32) (y: float) =
        oy + float32 ((float (Pitch.HalfWidth) - y) * float reportScale)

    let private outcomeKey (outcome: ShotOutcome) =
        match outcome with
        | ShotOutcome.Scored -> TranslationKey.ReportLegendGoal
        | ShotOutcome.Saved -> TranslationKey.ReportLegendSaved
        | ShotOutcome.Missed -> TranslationKey.ReportLegendMissed
        | ShotOutcome.Blocked -> TranslationKey.ReportLegendBlocked
        | ShotOutcome.HitWoodwork -> TranslationKey.ReportLegendWoodwork

    /// Fill and outline of one shot marker; a goal is solid, a save faint, anything else fainter still.
    let private shotStyle (outcome: ShotOutcome) (color: Color) =
        let fillColor =
            match outcome with
            | ShotOutcome.Scored -> color
            | ShotOutcome.Saved -> color.WithOpacity 0.4f
            | _ -> color.WithOpacity 0.1f

        let stroke =
            match outcome with
            | ShotOutcome.HitWoodwork -> Palette.warning
            | ShotOutcome.Scored -> Color.rgb 255uy 255uy 255uy
            | _ -> color

        let strokeWidth =
            match outcome with
            | ShotOutcome.Scored
            | ShotOutcome.HitWoodwork -> 2f
            | _ -> 1f

        fillColor, { Width = strokeWidth; Color = stroke }

    let private shotMap (report: MatchReport) : Element =
        let layer (canvas: ICanvas) (ox: float32) (oy: float32) =
            for shot in report.Shots do
                let color = sideColor shot.Side
                // Home attacks the right goal; the away side is turned back to attack the left one, as on a broadcast.
                let x, y =
                    if shot.Side = ClubSide.Home then
                        float shot.X, float shot.Y
                    else
                        -(float shot.X), -(float shot.Y)

                // Area grows with xG, so a 0.6 chance reads as six times a 0.1 one.
                let size = 6f + 26f * sqrt (max 0f (float32 shot.XG))
                let fillColor, stroke = shotStyle shot.Outcome color

                canvas.DrawPath(
                    Path.Circle(pt (reportX ox x) (reportY oy y), size / 2f),
                    Some(Palette.fill fillColor),
                    Some stroke
                )

        let legendDot (outcome: ShotOutcome) : Element =
            let fillColor, stroke = shotStyle outcome Palette.textMain

            Drawing.create [ width 10f; height 10f; shrink 0f ] (fun context ->
                let r = context.Bounds
                let centre = pt (r.X + 5f) (r.Y + 5f)

                match outcome with
                | ShotOutcome.Missed
                | ShotOutcome.Blocked ->
                    context.Canvas.DrawPath(
                        Path.Circle(centre, 5f),
                        None,
                        Some
                            { Width = 1.5f
                              Color = Palette.textMain }
                    )
                | _ ->
                    context.Canvas.DrawPath(
                        Path.Circle(centre, 5f),
                        Some(Palette.fill fillColor),
                        Some { Width = 1.5f; Color = stroke.Color }
                    ))

        let legend =
            hstack
                [ gap 14f; wrap Wrap.Wrap ]
                [ for outcome in
                      [ ShotOutcome.Scored
                        ShotOutcome.Saved
                        ShotOutcome.Missed
                        ShotOutcome.Blocked
                        ShotOutcome.HitWoodwork ] ->
                      hstack
                          [ gap 6f; align Align.Center ]
                          [ legendDot outcome
                            label (Palette.body 12f Palette.textSub) (tr (outcomeKey outcome)) [] ] ]

        panelSection
            (tr TranslationKey.ReportShotMap)
            [ reportPitch layer
              legend
              label (Palette.body 12f Palette.textMuted) (tr TranslationKey.ReportShotMapHint) [ textWrap true ] ]

    let private heatMap (title: string) (side: ClubSide) (team: TeamReport) : Element =
        let peak = max 1 (Array.max team.Touches)
        let cellW = reportPitchWidth / float32 MatchReport.heatColumns
        let cellH = reportPitchHeight / float32 MatchReport.heatRows

        let layer (canvas: ICanvas) (ox: float32) (oy: float32) =
            for row in 0 .. MatchReport.heatRows - 1 do
                for column in 0 .. MatchReport.heatColumns - 1 do
                    let touches = team.Touches[row * MatchReport.heatColumns + column]

                    if touches > 0 then
                        // Rows run from -Y, which is the bottom of the drawn pitch.
                        let opacity = float32 (220 * touches / peak) / 255f

                        canvas.DrawRect(
                            { X = ox + float32 column * cellW
                              Y = oy + reportPitchHeight - float32 (row + 1) * cellH
                              Width = cellW
                              Height = cellH },
                            Some(Palette.fill ((sideColor side).WithOpacity opacity)),
                            None
                        )

        panelSection
            title
            [ reportPitch layer
              label (Palette.body 12f Palette.textMuted) (tr TranslationKey.ReportHeatMapHint) [ textWrap true ] ]

    let private timeline (gs: GameState) (report: MatchReport) : Element =
        let entryText (entry: TimelineEntry) =
            match entry.Kind with
            | TimelineKind.GoalScored(scorer, assist) ->
                let scorer = scorer |> Option.map (playerLabel gs) |> Option.defaultValue "?"

                match assist with
                | Some assist ->
                    Localization.resolve
                        TranslationKey.ReportGoalAssisted
                        [ "player", scorer; "assist", playerLabel gs assist ]
                | None -> Localization.resolve TranslationKey.ReportGoal [ "player", scorer ]
            | TimelineKind.OwnGoal player ->
                Localization.resolve TranslationKey.ReportOwnGoal [ "player", playerLabel gs player ]
            | TimelineKind.Booked player ->
                Localization.resolve TranslationKey.ReportBooked [ "player", playerLabel gs player ]
            | TimelineKind.SentOff player ->
                Localization.resolve TranslationKey.ReportSentOff [ "player", playerLabel gs player ]
            | TimelineKind.Substituted(out, incoming) ->
                Localization.resolve
                    TranslationKey.ReportSubstitution
                    [ "in", playerLabel gs incoming; "out", playerLabel gs out ]

        let marker (entry: TimelineEntry) =
            match entry.Kind with
            | TimelineKind.GoalScored _
            | TimelineKind.OwnGoal _ -> sideColor entry.Side
            | TimelineKind.Booked _ -> Palette.warning
            | TimelineKind.SentOff _ -> Palette.danger
            | TimelineKind.Substituted _ -> Palette.textDim

        panelSection
            (tr TranslationKey.ReportTimeline)
            [ if report.Timeline.IsEmpty then
                  yield text 14f Palette.textSub (tr TranslationKey.ReportQuiet)
              for entry in report.Timeline do
                  // The away side reads from the right, as on a scoreboard.
                  yield
                      hstack
                          [ widthFill
                            gap 10f
                            align Align.Center
                            justify (
                                if entry.Side = ClubSide.Home then
                                    Justify.Start
                                else
                                    Justify.End
                            ) ]
                          [ label
                                (Palette.body 14f Palette.textMuted)
                                (MatchReport.minuteLabel report.Clock entry.At)
                                []
                            vstack [ width 10f; height 10f; cornerRadius 2f; background (fill (marker entry)) ] []
                            label (Palette.body 14f Palette.textMain) (entryText entry) [] ] ]

    let private playerTable (gs: GameState) (title: string) (side: ClubSide) (report: MatchReport) : Element =
        let widths = [ 0f; 60f; 80f; 55f; 50f; 50f; 60f ]

        let row (cells: string list) (header: bool) : Element =
            hstack
                [ widthFill; gap 6f ]
                [ for index, cell in List.indexed cells ->
                      if index = 0 then
                          label
                              (if header then
                                   Palette.body 11f Palette.textDim
                               else
                                   Palette.body 14f Palette.textMain)
                              cell
                              [ flex 1f; textMaxLines 1 ]
                      else
                          label
                              (if header then
                                   Palette.body 11f Palette.textDim
                               else
                                   Palette.body 14f Palette.textMain)
                              cell
                              [ width widths[index]; textAlign TextAlign.Right; textMaxLines 1 ] ]

        panelSection
            title
            ([ row
                   [ tr TranslationKey.ReportPlayer
                     tr TranslationKey.ReportTouches
                     tr TranslationKey.ReportPasses
                     tr TranslationKey.ReportShots
                     tr TranslationKey.ReportGoals
                     tr TranslationKey.ReportAssists
                     tr TranslationKey.ReportTackles ]
                   true ]
             @ [ for line in report.Players |> List.filter (fun l -> l.Side = side) ->
                     row
                         [ playerLabel gs line.Player
                           string line.Touches
                           $"{line.PassesCompleted}/{line.Passes}"
                           string line.Shots
                           string line.Goals
                           string line.Assists
                           string line.Tackles ]
                         false ])

    /// Every section of the report below the result and its causes, in the original's two-column order.
    let private reportSections (gs: GameState) (fixture: MatchFixture) (report: MatchReport) : Element list =
        let homeName = clubName gs fixture.HomeClubId
        let awayName = clubName gs fixture.AwayClubId

        let twoColumns (left: Element) (right: Element) : Element =
            hstack
                [ widthFill; gap 16f; align Align.Start ]
                [ vstack [ widthFill; flex 1f ] [ left ]
                  vstack [ widthFill; flex 1f ] [ right ] ]

        [ twoColumns (comparison gs fixture report) (timeline gs report)
          twoColumns
              (shotMap report)
              (vstack
                  [ widthFill; gap 16f ]
                  [ heatMap
                        (Localization.resolve TranslationKey.ReportHeatMap [ "team", homeName ])
                        ClubSide.Home
                        report.Home
                    heatMap
                        (Localization.resolve TranslationKey.ReportHeatMap [ "team", awayName ])
                        ClubSide.Away
                        report.Away ])
          twoColumns (playerTable gs homeName ClubSide.Home report) (playerTable gs awayName ClubSide.Away report) ]

    // ── Post-match: the result, what decided it and where it leaves the career ──

    let private causeLeadSeconds = 8

    let private userSideOf (gs: GameState) (fixture: MatchFixture) =
        if fixture.HomeClubId = gs.UserClubId then
            ClubSide.Home
        else
            ClubSide.Away

    let private causesPanel
        (gs: GameState)
        (fixture: MatchFixture)
        (report: MatchReport)
        (causes: RankedCause list)
        (hasRecording: bool)
        (matchId: MatchId)
        (dispatch: Msg -> unit)
        : Element =
        let row (cause: RankedCause) : Element =
            hstack
                [ widthFill; gap 12f; align Align.Center ]
                [ vstack
                      [ flex 1f; gap 2f ]
                      [ label
                            (Palette.body 16f Palette.textMain)
                            (CausePhrases.sentence gs fixture report.Clock cause.Cause)
                            [ widthFill; textWrap true ]
                        match CausePhrases.advice (userSideOf gs fixture) cause.Cause with
                        | Some advice -> label (Palette.body 14f Palette.textSub) advice [ widthFill; textWrap true ]
                        | None -> () ]
                  if hasRecording then
                      Button.secondary
                          (tr TranslationKey.CauseWatch)
                          [ onClick (fun () ->
                                let lead =
                                    causeLeadSeconds * SimulationClock.defaultClock.SubTicksPerSecond * 1<subtick>

                                dispatch (LiveMsg(LiveMsg.OpenReplay(matchId, max 0<subtick> (cause.At - lead))))) ] ]

        panelSection
            (tr TranslationKey.CausesTitle)
            [ match causes with
              | [] -> yield text 15f Palette.textSub (tr TranslationKey.CauseNone)
              | causes ->
                  for cause in causes do
                      yield row cause ]

    let private goalChainsPanel
        (gs: GameState)
        (fixture: MatchFixture)
        (report: MatchReport)
        (goals: GoalChain list)
        (hasRecording: bool)
        (matchId: MatchId)
        (dispatch: Msg -> unit)
        : Element =
        let stageColor =
            function
            | GoalStepStage.Context -> Palette.warning
            | GoalStepStage.Origin -> Palette.accentAlt
            | GoalStepStage.Break -> Palette.hot
            | GoalStepStage.Finish -> Palette.success

        let stepRow (isLast: bool) (step: GoalStepView) : Element =
            let color = stageColor step.Stage

            hstack
                [ widthFill; gap 10f; align Align.Stretch ]
                [ vstack
                      [ width 14f; gap 3f; align Align.Center; shrink 0f; paddingTop 5f ]
                      [ vstack [ width 8f; height 8f; cornerRadius 4f; shrink 0f; background (fill color) ] []
                        if not isLast then
                            vstack [ width 2f; flex 1f; minHeight 10f; background (fill Palette.borderLight) ] [] ]
                  hstack
                      [ flex 1f
                        gap 10f
                        align Align.Center
                        paddingBottom (if isLast then 0f else 6f) ]
                      [ vstack
                            [ width 92f
                              paddingHorizontal 8f
                              paddingVertical 3f
                              cornerRadius 4f
                              align Align.Center
                              shrink 0f
                              background (fill (color.WithOpacity 0.12f)) ]
                            [ label (Palette.bodyBold 10f color) step.Label [ textMaxLines 1 ] ]
                        label (Palette.body 13.5f Palette.textMain) step.Text [ flex 1f; textWrap true ] ] ]

        let goalCard (chain: GoalChain) : Element =
            let accent = sideColor chain.Side

            let scoringClubId =
                if chain.Side = ClubSide.Home then
                    fixture.HomeClubId
                else
                    fixture.AwayClubId

            let scoringClub = clubName gs scoringClubId

            let scorerName =
                match chain.Finish with
                | GoalFinish.OwnGoalError defender ->
                    Localization.resolve TranslationKey.OwnGoalBy [ "name", playerLabel gs defender ]
                | _ -> chain.Scorer |> Option.map (playerLabel gs) |> Option.defaultValue scoringClub

            let minute = MatchReport.minuteLabel report.Clock chain.At
            let steps = MatchStoryPhrases.goalSteps gs report.Clock scoringClub chain

            hstack
                [ widthFill
                  align Align.Stretch
                  cornerRadius 8f
                  background (fill Palette.bgElevated)
                  border (stroke Palette.border)
                  overflow Overflow.Hidden ]
                [ vstack [ width 4f; shrink 0f; background (fill accent) ] []
                  vstack
                      [ flex 1f; gap 10f; padding 14f ]
                      [ hstack
                            [ widthFill; gap 10f; align Align.Center; wrap Wrap.Wrap ]
                            [ label (Palette.bodyBold 13f accent) minute []
                              vstack
                                  [ paddingHorizontal 8f
                                    paddingVertical 2f
                                    cornerRadius 4f
                                    background (fill Palette.bgCard)
                                    border (stroke Palette.border) ]
                                  [ label
                                        (Palette.bodyBold 12f Palette.textMain)
                                        $"{chain.HomeScoreAfter} – {chain.AwayScoreAfter}"
                                        [] ]
                              label (Palette.bodyBold 14f Palette.textMain) scorerName []
                              label (Palette.body 12.5f Palette.textMuted) $"· {scoringClub}" []
                              hstack [ flex 1f ] []
                              if chain.XG > 0.0 then
                                  label (Palette.bodyBold 12f Palette.textSub) $"{chain.XG:F2} xG" []
                              if hasRecording then
                                  Button.secondary
                                      (tr TranslationKey.CauseWatch)
                                      [ onClick (fun () ->
                                            let lead = 2 * SimulationClock.defaultClock.SubTicksPerSecond * 1<subtick>

                                            let startTick = max 0<subtick> (min chain.MoveStart chain.At - lead)
                                            dispatch (LiveMsg(LiveMsg.OpenReplay(matchId, startTick)))) ] ]
                        vstack
                            [ widthFill; gap 0f ]
                            [ let lastIdx = steps.Length - 1

                              for idx, step in List.indexed steps do
                                  yield stepRow (idx = lastIdx) step ] ] ]

        panelSection
            (MatchStoryPhrases.goalsSectionTitle ())
            [ match goals with
              | [] -> yield text 14f Palette.textSub (MatchStoryPhrases.goalsEmptyText ())
              | items ->
                  for chain in items do
                      yield goalCard chain ]

    let private teamBalancePanel (gs: GameState) (fixture: MatchFixture) (review: MatchReview) : Element =
        let bulletRow (color: Color) (symbol: string) (line: string) : Element =
            hstack
                [ widthFill; gap 8f; align Align.Start ]
                [ label (Palette.bodyBold 14f color) symbol [ width 14f; shrink 0f ]
                  label (Palette.body 13.5f Palette.textMain) line [ flex 1f; textWrap true ] ]

        let sideCard (side: ClubSide) (clubId: ClubId) (assessment: TeamAssessment) : Element =
            let accent = sideColor side
            let isUser = clubId = gs.UserClubId
            let title = clubName gs clubId

            vstack
                [ widthFill
                  flex 1f
                  gap 12f
                  padding 16f
                  cornerRadius 8f
                  background (fill Palette.bgElevated)
                  border (stroke Palette.border) ]
                [ hstack
                      [ widthFill; gap 8f; align Align.Center ]
                      [ vstack [ width 10f; height 10f; cornerRadius 2f; background (fill accent) ] []
                        label (Palette.bodyBold 15f Palette.textMain) title []
                        if isUser then
                            Badge.color Palette.accent (tr TranslationKey.CauseYourTeam) [] ]
                  vstack
                      [ widthFill; gap 6f ]
                      [ yield
                            label
                                (Palette.bodyBold 11f Palette.success)
                                ((MatchStoryPhrases.didWellTitle ()).ToUpperInvariant())
                                []
                        match assessment.Strengths with
                        | [] ->
                            yield
                                label
                                    (Palette.body 13f Palette.textMuted)
                                    (MatchStoryPhrases.nothingStandout ())
                                    [ textWrap true ]
                        | items ->
                            for item in items do
                                yield bulletRow Palette.success "+" (MatchStoryPhrases.strengthText item) ]
                  vstack
                      [ widthFill; gap 6f; paddingTop 4f ]
                      [ yield
                            label
                                (Palette.bodyBold 11f Palette.danger)
                                ((MatchStoryPhrases.didPoorlyTitle ()).ToUpperInvariant())
                                []
                        match assessment.Weaknesses with
                        | [] ->
                            yield
                                label
                                    (Palette.body 13f Palette.textMuted)
                                    (MatchStoryPhrases.nothingStandout ())
                                    [ textWrap true ]
                        | items ->
                            for item in items do
                                yield
                                    bulletRow
                                        Palette.danger
                                        "−"
                                        (MatchStoryPhrases.weaknessText gs review.Report.Clock item) ] ]

        panelSection
            (MatchStoryPhrases.balanceSectionTitle ())
            [ hstack
                  [ widthFill; gap 14f; align Align.Stretch ]
                  [ sideCard ClubSide.Home fixture.HomeClubId review.HomeAssessment
                    sideCard ClubSide.Away fixture.AwayClubId review.AwayAssessment ] ]

    /// Goals per scorer in the order they came, "Name 54', 59'", read from the report so every screen agrees.
    let private scorers (gs: GameState) (report: MatchReport) (side: ClubSide) : string list =
        let name id =
            gs.Players |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue "—"

        report.Timeline
        |> List.filter (fun entry -> entry.Side = side)
        |> List.choose (fun entry ->
            let minute = MatchReport.minuteLabel report.Clock entry.At

            match entry.Kind with
            | TimelineKind.GoalScored(Some scorer, _) -> Some(name scorer, minute)
            | TimelineKind.OwnGoal player ->
                Some(Localization.resolve TranslationKey.OwnGoalBy [ "name", name player ], minute)
            | _ -> None)
        |> List.groupBy fst
        |> List.map (fun (scorer, goals) -> $"""{scorer} {goals |> List.map snd |> String.concat ", "}""")

    let private resultScoreboard
        (gs: GameState)
        (fixture: MatchFixture)
        (score: int * int)
        (report: MatchReport option)
        (status: string)
        : Element =
        let goals side =
            report
            |> Option.map (fun report -> scorers gs report side)
            |> Option.defaultValue []

        let side clubId (alignment: Align) (lines: string list) : Element =
            vstack
                [ flex 1f; minWidth 0f; gap 10f; align alignment ]
                (Ui.scarf (ClubIdentity.kitOf gs clubId) (clubName gs clubId) 58f 32f []
                 :: (lines |> List.map (fun line -> label (Palette.body 14f Palette.textSub) line [])))

        let homeScore, awayScore = score

        vstack
            [ widthFill; gap 18f; align Align.Center ]
            [ text
                  12f
                  Palette.accent
                  ([ status; competitionName gs fixture; dateText fixture.ScheduledDate ]
                   |> List.filter (fun part -> part <> "")
                   |> String.concat " · ")
              hstack
                  [ widthFill; gap 28f; align Align.Start; justify Justify.Center ]
                  [ side fixture.HomeClubId Align.End (goals ClubSide.Home)
                    vstack
                        [ paddingHorizontal 22f
                          paddingVertical 6f
                          cornerRadius 10f
                          background (fill Palette.bgElevated) ]
                        [ label (Palette.display 56f Palette.textMain) $"{homeScore} – {awayScore}" [] ]
                    side fixture.AwayClubId Align.Start (goals ClubSide.Away) ] ]

    /// Three high-signal causal cards right below the post-match scoreboard: the decisive moment with one-click replay,
    /// the real chance/possession edge from the engine report, and the immediate career impact (table + next opponent).
    let private causalDigest
        (state: State)
        (gs: GameState)
        (fixture: MatchFixture)
        (matchReview: MatchReview)
        (hasRecording: bool)
        (matchId: MatchId)
        (dispatch: Msg -> unit)
        : Element =
        let report = matchReview.Report
        let isHome = fixture.HomeClubId = gs.UserClubId

        let ours, theirs =
            if isHome then
                report.Home, report.Away
            else
                report.Away, report.Home

        let digestCard (heading: string) (accent: Color) (body: Element list) : Element =
            hstack
                [ widthFill
                  flex 1f
                  align Align.Stretch
                  cornerRadius 10f
                  background (fill Palette.bgCard)
                  border (stroke Palette.borderLight)
                  overflow Overflow.Hidden ]
                [ vstack
                      [ widthFill; flex 1f; gap 8f; padding 16f ]
                      (label (Palette.bodyBold 11f accent) (heading.ToUpperInvariant()) [] :: body) ]

        let turningPointCard =
            match matchReview.Causes with
            | top :: _ ->
                let minute = MatchReport.minuteLabel report.Clock top.At

                digestCard
                    $"{tr TranslationKey.DigestTurningPoint} · {minute}"
                    Palette.accent
                    [ text 14f Palette.textMain (CausePhrases.sentence gs fixture report.Clock top.Cause)
                      match CausePhrases.advice (userSideOf gs fixture) top.Cause with
                      | Some advice -> text 13f Palette.textSub advice
                      | None -> ()
                      if hasRecording then
                          Button.secondary
                              (tr TranslationKey.CauseWatch)
                              [ onClick (fun () ->
                                    let lead =
                                        causeLeadSeconds * SimulationClock.defaultClock.SubTicksPerSecond * 1<subtick>

                                    dispatch (LiveMsg(LiveMsg.OpenReplay(matchId, max 0<subtick> (top.At - lead))))) ] ]
            | [] ->
                digestCard
                    (tr TranslationKey.DigestTurningPoint)
                    Palette.accent
                    [ text 14f Palette.textSub (tr TranslationKey.CauseNone) ]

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
                Palette.accentAlt
                [ text
                      15f
                      Palette.textMain
                      (Localization.resolve
                          TranslationKey.MatchChanceLine
                          [ "oursXg", $"{ours.XG:F2}"
                            "theirsXg", $"{theirs.XG:F2}"
                            "oursOn", string ours.OnTarget
                            "oursShots", string ours.Shots
                            "theirsOn", string theirs.OnTarget
                            "theirsShots", string theirs.Shots ])
                  text 13f Palette.textSub $"{tr TranslationKey.MatchPossession}: {possOurs}%% – {possTheirs}%%"
                  text 13f Palette.textSub edgeVerdict ]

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
            match GameState.getUserFixtureAfter matchId gs with
            | Some(_, nextFix) ->
                let oppId =
                    if nextFix.HomeClubId = gs.UserClubId then
                        nextFix.AwayClubId
                    else
                        nextFix.HomeClubId

                Localization.resolve
                    TranslationKey.DigestNextFixture
                    [ "opponent", clubName gs oppId; "date", dateText nextFix.ScheduledDate ]
            | None -> tr TranslationKey.DigestNoNextFixture

        let impactCard =
            digestCard
                (tr TranslationKey.DigestCareerImpact)
                Palette.hot
                [ // Until the result is recorded the table still shows the place he had before the match.
                  match standingLine with
                  | Some line when fixture.Played -> yield text 15f Palette.textMain line
                  | _ -> ()
                  yield text 13f Palette.textSub nextFixtureLine ]

        hstack [ widthFill; gap 12f ] [ turningPointCard; edgeCard; impactCard ]

    let private postmatch (state: State) (gs: GameState) (matchId: MatchId) (dispatch: Msg -> unit) : Element =
        let requestedPending =
            state.Match.PendingResult
            |> Option.filter (fun result -> result.MatchId = matchId)

        let requestedFixture = findFixture gs matchId

        // If opened for an unplayed/missing fixture id (e.g. a stale link), fall back to the user's actual last result.
        let matchId, pending, fixture =
            match requestedPending, requestedFixture with
            | Some _, _ -> matchId, requestedPending, requestedFixture
            | None, Some f when f.Played -> matchId, None, Some f
            | _ ->
                match CareerFlow.lastResult gs with
                | Some(lastId, lastFixture) -> lastId, None, Some lastFixture
                | None -> matchId, None, requestedFixture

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

        let header: Element =
            match fixture, result with
            | Some fixture, Some(score, matchReview) ->
                resultScoreboard gs fixture score (matchReview |> Option.map _.Report) status
            // A review opened before kickoff has no result to show; it says so instead of a blank score.
            | Some fixture, None ->
                vstack
                    [ gap 8f; align Align.Center ]
                    [ label (Palette.display 22f Palette.textMain) (fixtureTitle gs fixture) []
                      text 15f Palette.textSub (tr TranslationKey.MatchNotPlayedYet) ]
            | None, _ -> text 16f Palette.warning (tr TranslationKey.NoScheduledFixture)

        let actions: Element =
            hstack
                [ gap 10f; wrap Wrap.Wrap; justify Justify.Center ]
                [ if pending.IsSome then
                      Button.primary
                          (tr TranslationKey.ConfirmMatchResult)
                          (if state.IsProcessing then
                               [ disabledBecause (tr TranslationKey.DisabledTitle) ]
                           else
                               [ onClick (fun () -> dispatch (LiveMsg LiveMsg.ConfirmFinish)) ])
                  elif result.IsNone then
                      Button.primary
                          (tr TranslationKey.PrepareNextMatch)
                          [ onClick (fun () -> dispatch (Navigate(Route.Match(matchId, MatchPhase.Prematch)))) ]
                  else
                      let canContinue = CareerJourneyText.canContinue state

                      Button.primary
                          (tr TranslationKey.NextMatchFast)
                          (if canContinue then
                               [ onClick (fun () -> dispatch (SimMsg AdvanceToNextEvent)) ]
                           else
                               [ disabledBecause (tr TranslationKey.DisabledTitle) ])

                      Button.secondary
                          (CareerJourneyText.continueLabel state)
                          (if canContinue then
                               [ onClick (fun () -> dispatch (SimMsg ContinueCareer)) ]
                           else
                               [ disabledBecause (tr TranslationKey.DisabledTitle) ])

                      if hasRecording then
                          Button.secondary
                              (tr TranslationKey.WatchReplay)
                              [ onClick (fun () -> dispatch (LiveMsg(LiveMsg.OpenReplay(matchId, 0<subtick>)))) ]

                      Button.secondary
                          (tr TranslationKey.ReviewLineup)
                          [ onClick (fun () -> dispatch (Navigate(Route.Tactics TacticsRoute.Overview))) ]
                  Button.secondary (tr TranslationKey.ReturnHome) [ onClick (fun () -> dispatch (Navigate Route.Home)) ] ]

        let errorLine: Element list =
            match state.Match.Error with
            | Some error -> [ text 13f Palette.warning error ]
            | None -> []

        let details: Element list =
            match fixture, result with
            | Some fixture, Some(_, Some matchReview) ->
                [ causalDigest state gs fixture matchReview hasRecording matchId dispatch
                  causesPanel gs fixture matchReview.Report matchReview.Causes hasRecording matchId dispatch
                  goalChainsPanel gs fixture matchReview.Report matchReview.Goals hasRecording matchId dispatch
                  teamBalancePanel gs fixture matchReview ]
                @ reportSections gs fixture matchReview.Report
            | _ -> []

        Ui.scrollPage (
            [ Card.create [ widthFill; padding 24f; gap 16f ] ([ header ] @ errorLine @ [ actions ]) ]
            @ details
        )

    // ── Entry point ─────────────────────────────────────────────────

    let view (state: State) (matchId: MatchId) (phase: MatchPhase) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            match phase with
            | MatchPhase.Prematch -> prematch state gs matchId dispatch
            | MatchPhase.Live
            | MatchPhase.Replay ->
                match state.Match.Live with
                | Some live ->
                    // A finished match keeps its runtime only for the picture; its worker takes no more requests.
                    let runtimeId =
                        if state.Match.PendingResult.IsSome then
                            None
                        else
                            state.Match.RuntimeId

                    liveView state runtimeId live dispatch
                | None -> noMatch state.Match.Error
            | MatchPhase.Postmatch -> postmatch state gs matchId dispatch
        | _ -> EmptyState.loading (UiIcons.glyph IconKind.ClockHour4) (tr TranslationKey.MatchLoading) []
