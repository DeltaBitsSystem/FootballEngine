namespace FootballEngine.Components

open Avalonia.Controls
open Avalonia.Controls.Shapes
open Avalonia.FuncUI.DSL
open Avalonia.FuncUI.Types
open Avalonia.Layout
open Avalonia.Media
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Core.Match

/// The post-match report: what the numbers were and where on the pitch it happened. It only draws a `MatchReport`,
/// it never counts events itself.
module MatchReportView =

    let private tr key = Localization.resolve key []

    /// The two sides keep one colour on every panel, so a dot on the shot map and a bar in the comparison read as
    /// the same team without a legend.
    let private colorOf side =
        if side = ClubSide.Home then
            Theme.Accent
        else
            Theme.AccentAlt

    let private name (gs: GameState) (id: PlayerId) =
        GameState.playerName gs id |> Option.defaultValue (string (PlayerId.value id))

    let private label (size: float) (color: string) (value: string) : IView =
        TextBlock.create
            [ TextBlock.text value
              TextBlock.fontSize size
              TextBlock.foreground color
              TextBlock.verticalAlignment VerticalAlignment.Center ]

    let private card (title: string) (children: IView list) : IView =
        Border.create
            [ Border.background Theme.BgCard
              Border.borderBrush Theme.BorderLight
              Border.borderThickness 1.0
              Border.cornerRadius Theme.RadiusLg
              Border.padding 20.0
              Border.child (
                  StackPanel.create
                      [ StackPanel.spacing 10.0
                        StackPanel.children [ label 12.0 Theme.Accent title; yield! children ] ]
              ) ]

    // ---- comparison -------------------------------------------------------------------------------------------

    let private bar (share: float) (color: string) (alignRight: bool) : IView =
        Border.create
            [ Border.height 6.0
              Border.cornerRadius 3.0
              Border.background (Theme.withAlpha "26" color)
              Border.child (
                  Border.create
                      [ Border.height 6.0
                        Border.cornerRadius 3.0
                        Border.background color
                        Border.horizontalAlignment (
                            if alignRight then
                                HorizontalAlignment.Right
                            else
                                HorizontalAlignment.Left
                        )
                        // A bar is drawn against the larger of the two values, so equal numbers fill equal lengths.
                        Border.width (180.0 * max 0.0 (min 1.0 share)) ]
              ) ]

    let private compareRow (title: string) (home: float) (away: float) (format: float -> string) : IView =
        let top = max home away
        let share value = if top > 0.0 then value / top else 0.0

        Grid.create
            [ Grid.columnDefinitions "60, 180, *, 180, 60"
              Grid.rowDefinitions "auto"
              Grid.children
                  [ TextBlock.create
                        [ Grid.column 0
                          TextBlock.text (format home)
                          TextBlock.fontSize 15.0
                          TextBlock.fontWeight FontWeight.SemiBold
                          TextBlock.foreground Theme.TextMain ]
                    Border.create
                        [ Grid.column 1
                          Border.verticalAlignment VerticalAlignment.Center
                          Border.child (bar (share home) (colorOf ClubSide.Home) true) ]
                    TextBlock.create
                        [ Grid.column 2
                          TextBlock.text title
                          TextBlock.fontSize 13.0
                          TextBlock.foreground Theme.TextSub
                          TextBlock.horizontalAlignment HorizontalAlignment.Center ]
                    Border.create
                        [ Grid.column 3
                          Border.verticalAlignment VerticalAlignment.Center
                          Border.child (bar (share away) (colorOf ClubSide.Away) false) ]
                    TextBlock.create
                        [ Grid.column 4
                          TextBlock.text (format away)
                          TextBlock.fontSize 15.0
                          TextBlock.fontWeight FontWeight.SemiBold
                          TextBlock.foreground Theme.TextMain
                          TextBlock.horizontalAlignment HorizontalAlignment.Right ] ] ]

    let private comparison (gs: GameState) (fixture: MatchFixture) (report: MatchReport) : IView =
        let h, a = report.Home, report.Away
        let count (value: float) = string (int value)
        let percent (value: float) = $"{System.Math.Round(value * 100.0)}%%"

        let accuracy (t: TeamReport) =
            if t.Passes > 0 then
                float t.PassesCompleted / float t.Passes
            else
                0.0

        let clubName clubId =
            gs.Clubs |> Map.tryFind clubId |> Option.map _.Name |> Option.defaultValue ""

        card
            (tr TranslationKey.ReportComparison)
            [ DockPanel.create
                  [ DockPanel.children
                        [ TextBlock.create
                              [ DockPanel.dock Dock.Right
                                TextBlock.text (clubName fixture.AwayClubId)
                                TextBlock.fontWeight FontWeight.Bold
                                TextBlock.foreground (colorOf ClubSide.Away) ]
                          TextBlock.create
                              [ TextBlock.text (clubName fixture.HomeClubId)
                                TextBlock.fontWeight FontWeight.Bold
                                TextBlock.foreground (colorOf ClubSide.Home) ] ] ]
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

    // ---- pitch ------------------------------------------------------------------------------------------------

    let private pitchWidth = 420.0
    let private pitchHeight = pitchWidth * float Pitch.Width / float Pitch.Length
    let private scale = pitchWidth / float Pitch.Length

    let private px (x: float<meter>) =
        (float x + float Pitch.HalfLength) * scale
    // Screen y grows downwards, pitch y grows towards the far touchline.
    let private py (y: float<meter>) =
        (float Pitch.HalfWidth - float y) * scale

    let private line = Theme.withAlpha "8C" "#FFFFFF"

    let private box (left: float) (top: float) (width: float) (height: float) : IView =
        Rectangle.create
            [ Canvas.left left
              Canvas.top top
              Shape.width width
              Shape.height height
              Shape.stroke line
              Shape.strokeThickness 1.0 ]

    let private markings: IView list =
        let area depth halfWidth =
            let w = float depth * scale
            let h = 2.0 * float halfWidth * scale
            let top = (pitchHeight - h) / 2.0
            [ box 0.0 top w h; box (pitchWidth - w) top w h ]

        let radius = 9.15 * scale

        [ box 0.0 0.0 pitchWidth pitchHeight
          Rectangle.create
              [ Canvas.left (pitchWidth / 2.0)
                Canvas.top 0.0
                Shape.width 1.0
                Shape.height pitchHeight
                Shape.fill line ]
          Ellipse.create
              [ Canvas.left (pitchWidth / 2.0 - radius)
                Canvas.top (pitchHeight / 2.0 - radius)
                Shape.width (radius * 2.0)
                Shape.height (radius * 2.0)
                Shape.stroke line
                Shape.strokeThickness 1.0 ]
          yield! area 16.5 Pitch.PenaltyAreaHalfWidth
          yield! area 5.5 Pitch.GoalAreaHalfWidth ]

    let private pitch (layers: IView list) : IView =
        Border.create
            [ Border.background "#1E5E37"
              Border.cornerRadius 6.0
              Border.clipToBounds true
              Border.width pitchWidth
              Border.height pitchHeight
              Border.horizontalAlignment HorizontalAlignment.Left
              Border.child (
                  Canvas.create
                      [ Canvas.width pitchWidth
                        Canvas.height pitchHeight
                        Canvas.children [ yield! layers; yield! markings ] ]
              ) ]

    let private outcomeKey =
        function
        | ShotOutcome.Scored -> TranslationKey.ReportLegendGoal
        | ShotOutcome.Saved -> TranslationKey.ReportLegendSaved
        | ShotOutcome.Missed -> TranslationKey.ReportLegendMissed
        | ShotOutcome.Blocked -> TranslationKey.ReportLegendBlocked
        | ShotOutcome.HitWoodwork -> TranslationKey.ReportLegendWoodwork

    let private shotDot (gs: GameState) (report: MatchReport) (shot: ShotMark) : IView =
        let color = colorOf shot.Side
        // Home attacks the right goal; the away side is turned back to attack the left one, as on a broadcast.
        let x, y =
            if shot.Side = ClubSide.Home then
                shot.X, shot.Y
            else
                -shot.X, -shot.Y

        // Area grows with xG, so a 0.6 chance reads as six times a 0.1 one.
        let size = 6.0 + 26.0 * sqrt (max 0.0 shot.XG)

        Ellipse.create
            [ Canvas.left (px x - size / 2.0)
              Canvas.top (py y - size / 2.0)
              Shape.width size
              Shape.height size
              Shape.fill (
                  match shot.Outcome with
                  | ShotOutcome.Scored -> color
                  | ShotOutcome.Saved -> Theme.withAlpha "66" color
                  | _ -> Theme.withAlpha "1A" color
              )
              Shape.stroke (
                  match shot.Outcome with
                  | ShotOutcome.HitWoodwork -> Theme.Warning
                  | ShotOutcome.Scored -> "#FFFFFF"
                  | _ -> color
              )
              Shape.strokeThickness (
                  match shot.Outcome with
                  | ShotOutcome.Scored
                  | ShotOutcome.HitWoodwork -> 2.0
                  | _ -> 1.0
              )
              ToolTip.tip
                  $"{MatchReport.minuteLabel report.Clock shot.At} {name gs shot.Shooter} · {tr (outcomeKey shot.Outcome)} · xG {shot.XG:F2}" ]

    let private legend: IView =
        WrapPanel.create
            [ WrapPanel.children
                  [ for outcome in
                        [ ShotOutcome.Scored
                          ShotOutcome.Saved
                          ShotOutcome.Missed
                          ShotOutcome.Blocked
                          ShotOutcome.HitWoodwork ] do
                        StackPanel.create
                            [ StackPanel.orientation Orientation.Horizontal
                              StackPanel.spacing 6.0
                              StackPanel.margin (0.0, 0.0, 14.0, 0.0)
                              StackPanel.children
                                  [ Ellipse.create
                                        [ Shape.width 10.0
                                          Shape.height 10.0
                                          Shape.verticalAlignment VerticalAlignment.Center
                                          Shape.fill (
                                              match outcome with
                                              | ShotOutcome.Scored -> Theme.TextMain
                                              | ShotOutcome.Saved -> Theme.withAlpha "66" Theme.TextMain
                                              | _ -> "Transparent"
                                          )
                                          Shape.stroke (
                                              if outcome = ShotOutcome.HitWoodwork then
                                                  Theme.Warning
                                              else
                                                  Theme.TextMain
                                          )
                                          Shape.strokeThickness 1.5 ]
                                    label 12.0 Theme.TextSub (tr (outcomeKey outcome)) ] ]
                        :> IView ] ]

    let private shotMap (gs: GameState) (report: MatchReport) : IView =
        card
            (tr TranslationKey.ReportShotMap)
            [ pitch [ for shot in report.Shots -> shotDot gs report shot ]
              legend
              label 12.0 Theme.TextMuted (tr TranslationKey.ReportShotMapHint) ]

    let private heatMap (title: string) (side: ClubSide) (team: TeamReport) : IView =
        let peak = max 1 (Array.max team.Touches)
        let cellW = pitchWidth / float MatchReport.heatColumns
        let cellH = pitchHeight / float MatchReport.heatRows

        let cells: IView list =
            [ for row in 0 .. MatchReport.heatRows - 1 do
                  for column in 0 .. MatchReport.heatColumns - 1 do
                      let touches = team.Touches[row * MatchReport.heatColumns + column]

                      if touches > 0 then
                          // Rows run from -Y, which is the bottom of the drawn pitch.
                          let alpha = int (220.0 * float touches / float peak)

                          Rectangle.create
                              [ Canvas.left (float column * cellW)
                                Canvas.top (pitchHeight - float (row + 1) * cellH)
                                Shape.width cellW
                                Shape.height cellH
                                Shape.fill (Theme.withAlpha (alpha.ToString "X2") (colorOf side)) ] ]

        card
            title
            [ pitch cells
              label 12.0 Theme.TextMuted (tr TranslationKey.ReportHeatMapHint) ]

    // ---- timeline and players ---------------------------------------------------------------------------------

    let private timeline (gs: GameState) (report: MatchReport) : IView =
        let text (entry: TimelineEntry) =
            match entry.Kind with
            | TimelineKind.GoalScored(scorer, assist) ->
                let scorer = scorer |> Option.map (name gs) |> Option.defaultValue "?"

                match assist with
                | Some assist ->
                    Localization.resolve
                        TranslationKey.ReportGoalAssisted
                        [ "player", scorer; "assist", name gs assist ]
                | None -> Localization.resolve TranslationKey.ReportGoal [ "player", scorer ]
            | TimelineKind.OwnGoal player ->
                Localization.resolve TranslationKey.ReportOwnGoal [ "player", name gs player ]
            | TimelineKind.Booked player ->
                Localization.resolve TranslationKey.ReportBooked [ "player", name gs player ]
            | TimelineKind.SentOff player ->
                Localization.resolve TranslationKey.ReportSentOff [ "player", name gs player ]
            | TimelineKind.Substituted(out, incoming) ->
                Localization.resolve TranslationKey.ReportSubstitution [ "in", name gs incoming; "out", name gs out ]

        let marker (entry: TimelineEntry) =
            match entry.Kind with
            | TimelineKind.GoalScored _
            | TimelineKind.OwnGoal _ -> colorOf entry.Side
            | TimelineKind.Booked _ -> Theme.Warning
            | TimelineKind.SentOff _ -> Theme.Danger
            | TimelineKind.Substituted _ -> Theme.TextDim

        card
            (tr TranslationKey.ReportTimeline)
            [ if report.Timeline.IsEmpty then
                  label 14.0 Theme.TextSub (tr TranslationKey.ReportQuiet)
              for entry in report.Timeline do
                  StackPanel.create
                      [ StackPanel.orientation Orientation.Horizontal
                        StackPanel.spacing 10.0
                        // The away side reads from the right, as on a scoreboard.
                        StackPanel.horizontalAlignment (
                            if entry.Side = ClubSide.Home then
                                HorizontalAlignment.Left
                            else
                                HorizontalAlignment.Right
                        )
                        StackPanel.children
                            [ label 14.0 Theme.TextMuted (MatchReport.minuteLabel report.Clock entry.At)
                              Border.create
                                  [ Border.width 10.0
                                    Border.height 10.0
                                    Border.cornerRadius 2.0
                                    Border.verticalAlignment VerticalAlignment.Center
                                    Border.background (marker entry) ]
                              label 14.0 Theme.TextMain (text entry) ] ]
                  :> IView ]

    let private players (gs: GameState) (title: string) (side: ClubSide) (report: MatchReport) : IView =
        let columns = "*, 60, 80, 55, 50, 50, 60"

        let row (cells: string list) (header: bool) : IView =
            Grid.create
                [ Grid.columnDefinitions columns
                  Grid.children
                      [ for index, cell in List.indexed cells do
                            TextBlock.create
                                [ Grid.column index
                                  TextBlock.text cell
                                  TextBlock.fontSize (if header then 11.0 else 14.0)
                                  TextBlock.foreground (if header then Theme.TextDim else Theme.TextMain)
                                  TextBlock.textTrimming TextTrimming.CharacterEllipsis
                                  TextBlock.horizontalAlignment (
                                      if index = 0 then
                                          HorizontalAlignment.Left
                                      else
                                          HorizontalAlignment.Right
                                  ) ] ] ]

        card
            title
            [ row
                  [ tr TranslationKey.ReportPlayer
                    tr TranslationKey.ReportTouches
                    tr TranslationKey.ReportPasses
                    tr TranslationKey.ReportShots
                    tr TranslationKey.ReportGoals
                    tr TranslationKey.ReportAssists
                    tr TranslationKey.ReportTackles ]
                  true
              for line in report.Players |> List.filter (fun l -> l.Side = side) do
                  row
                      [ name gs line.Player
                        string line.Touches
                        $"{line.PassesCompleted}/{line.Passes}"
                        string line.Shots
                        string line.Goals
                        string line.Assists
                        string line.Tackles ]
                      false ]

    /// Every section of the report below the result and its causes.
    let sections (gs: GameState) (fixture: MatchFixture) (report: MatchReport) : IView list =
        let clubName clubId =
            gs.Clubs |> Map.tryFind clubId |> Option.map _.Name |> Option.defaultValue ""

        let homeName, awayName = clubName fixture.HomeClubId, clubName fixture.AwayClubId

        let twoColumns (left: IView) (right: IView) : IView =
            Grid.create
                [ Grid.columnDefinitions "*, 16, *"
                  Grid.children
                      [ Border.create [ Grid.column 0; Border.child left ]
                        Border.create [ Grid.column 2; Border.child right ] ] ]

        [ twoColumns (comparison gs fixture report) (timeline gs report)
          twoColumns
              (shotMap gs report)
              (StackPanel.create
                  [ StackPanel.spacing 16.0
                    StackPanel.children
                        [ heatMap
                              (Localization.resolve TranslationKey.ReportHeatMap [ "team", homeName ])
                              ClubSide.Home
                              report.Home
                          heatMap
                              (Localization.resolve TranslationKey.ReportHeatMap [ "team", awayName ])
                              ClubSide.Away
                              report.Away ] ])
          twoColumns (players gs homeName ClubSide.Home report) (players gs awayName ClubSide.Away report) ]
