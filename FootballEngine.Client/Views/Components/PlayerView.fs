namespace FootballEngine.Components

open System
open Avalonia.Automation
open Avalonia.Controls
open Avalonia.Controls.Primitives
open Avalonia.Controls.Shapes
open Avalonia.FuncUI.Builder
open Avalonia.FuncUI.Types
open Avalonia.Layout
open Avalonia.Media
open Avalonia.FuncUI.DSL
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Icons

module PlayerView =

    let private tr key = Localization.resolve key []

    let private statusBadge (p: Player) : IView list =
        match p.Status with
        | Injured(severity, _) ->
            let color =
                match severity with
                | Minor
                | Moderate -> Theme.Warning
                | _ -> Theme.Danger

            [ UI.badge (tr TranslationKey.StatusInjured) color ]
        | Suspended days ->
            [ UI.badge (Localization.resolve TranslationKey.StatusSuspended [ "days", string days ]) Theme.Warning ]
        | Available -> []

    let private bar (value: float) (maximum: float) (color: string) (height: float) : IView =
        ProgressBar.create
            [ ProgressBar.minimum 0.0
              ProgressBar.maximum maximum
              ProgressBar.value value
              ProgressBar.height height
              ProgressBar.minHeight height
              ProgressBar.cornerRadius (height / 2.0)
              ProgressBar.background Theme.Border
              ProgressBar.foreground color ]
        :> IView

    let private conditionColor (value: int) =
        if value >= 75 then Theme.Accent
        elif value >= 55 then Theme.Warning
        else Theme.Hot

    /// A dense tabular squad row: position chip, who, how fit, value and current level.
    let row (p: Player) (currentDate: DateTime) (isSelected: bool) (isDragged: bool) onSelect =
        Border.create
            [ Border.background (if isSelected then Theme.BgCardHover else "Transparent")
              Border.borderBrush (
                  if isSelected then Theme.Accent
                  elif isDragged then Theme.DragBorder
                  else Theme.Border
              )
              Border.borderThickness (
                  if isSelected then
                      Avalonia.Thickness(3.0, 0.0, 0.0, 1.0)
                  else
                      Avalonia.Thickness(0.0, 0.0, 0.0, 1.0)
              )
              Border.padding (14.0, 8.0)
              Border.cursor UI.handCursor
              Border.onTapped (fun _ -> onSelect ())
              Border.child (
                  Grid.create
                      [ Grid.columnDefinitions "Auto, 12, *, 14, 110, 14, 58, 12, 48"
                        Grid.children
                            [ Border.create
                                  [ Grid.column 0
                                    Border.verticalAlignment VerticalAlignment.Center
                                    Border.child (UI.positionBadge p.Position) ]
                              StackPanel.create
                                  [ Grid.column 2
                                    StackPanel.spacing 1.0
                                    StackPanel.verticalAlignment VerticalAlignment.Center
                                    StackPanel.children
                                        [ StackPanel.create
                                              [ StackPanel.orientation Orientation.Horizontal
                                                StackPanel.spacing 8.0
                                                StackPanel.children
                                                    [ TextBlock.create
                                                          [ TextBlock.text p.Name
                                                            TextBlock.fontWeight FontWeight.SemiBold
                                                            TextBlock.fontSize 14.0
                                                            TextBlock.foreground Theme.TextMain
                                                            TextBlock.textTrimming TextTrimming.CharacterEllipsis ]
                                                      yield! statusBadge p ] ]
                                          TextBlock.create
                                              [ TextBlock.text (
                                                    Localization.resolve
                                                        TranslationKey.PlayerAgeMorale
                                                        [ "age", string (Player.age currentDate p)
                                                          "morale", string p.Mood.Morale ]
                                                )
                                                TextBlock.fontSize 12.0
                                                TextBlock.foreground Theme.TextMuted ] ] ]
                              StackPanel.create
                                  [ Grid.column 4
                                    StackPanel.spacing 4.0
                                    StackPanel.verticalAlignment VerticalAlignment.Center
                                    StackPanel.children
                                        [ TextBlock.create
                                              [ TextBlock.text $"{p.Fitness.Condition}%%"
                                                TextBlock.fontSize 11.0
                                                TextBlock.foreground Theme.TextMuted ]
                                          bar (float p.Fitness.Condition) 100.0 (conditionColor p.Fitness.Condition) 5.0 ] ]
                              TextBlock.create
                                  [ Grid.column 6
                                    TextBlock.text $"€{int (Player.playerValue p.CurrentSkill / 1_000_000m<eur>)}M"
                                    TextBlock.fontSize 12.5
                                    TextBlock.foreground Theme.TextSub
                                    TextBlock.horizontalAlignment HorizontalAlignment.Right
                                    TextBlock.verticalAlignment VerticalAlignment.Center ]
                              Border.create
                                  [ Grid.column 8
                                    Border.horizontalAlignment HorizontalAlignment.Right
                                    Border.child (UI.display (string p.CurrentSkill) 24.0 Theme.TextMain) ] ] ]
              ) ]

    type private StatGroup =
        { Title: string
          Color: string
          Stats: (TranslationKey * int) list }

    let private statGroupsFor (p: Player) =
        let physical =
            { Title = tr TranslationKey.AttrGroupPhysical
              Color = Theme.AccentAlt
              Stats =
                [ TranslationKey.AttrAcceleration, p.Physical.Acceleration
                  TranslationKey.AttrPace, p.Physical.Pace
                  TranslationKey.AttrAgility, p.Physical.Agility
                  TranslationKey.AttrBalance, p.Physical.Balance
                  TranslationKey.AttrJumpingReach, p.Physical.JumpingReach
                  TranslationKey.AttrStamina, p.Physical.Stamina
                  TranslationKey.AttrStrength, p.Physical.Strength ] }

        let mental =
            { Title = tr TranslationKey.AttrGroupMental
              Color = Theme.Success
              Stats =
                [ TranslationKey.AttrAggression, p.Mental.Aggression
                  TranslationKey.AttrComposure, p.Mental.Composure
                  TranslationKey.AttrConcentration, p.Mental.Concentration
                  TranslationKey.AttrVision, p.Mental.Vision
                  TranslationKey.AttrPositioning, p.Mental.Positioning
                  TranslationKey.AttrBravery, p.Mental.Bravery
                  TranslationKey.AttrWorkRate, p.Mental.WorkRate
                  TranslationKey.AttrLeadership, p.Mental.Leadership ] }

        let technical =
            { Title = tr TranslationKey.AttrGroupTechnical
              Color = Theme.Hot
              Stats =
                [ TranslationKey.AttrFinishing, p.Technical.Finishing
                  TranslationKey.AttrLongShots, p.Technical.LongShots
                  TranslationKey.AttrDribbling, p.Technical.Dribbling
                  TranslationKey.AttrBallControl, p.Technical.BallControl
                  TranslationKey.AttrPassing, p.Technical.Passing
                  TranslationKey.AttrCrossing, p.Technical.Crossing
                  TranslationKey.AttrTackling, p.Technical.Tackling
                  TranslationKey.AttrMarking, p.Technical.Marking
                  TranslationKey.AttrHeading, p.Technical.Heading
                  TranslationKey.AttrFreeKick, p.Technical.FreeKick
                  TranslationKey.AttrPenalty, p.Technical.Penalty ] }

        let goalkeeping =
            { Title = tr TranslationKey.AttrGroupGoalkeeping
              Color = Theme.Warning
              Stats =
                [ TranslationKey.AttrReflexes, p.Goalkeeping.Reflexes
                  TranslationKey.AttrHandling, p.Goalkeeping.Handling
                  TranslationKey.AttrKicking, p.Goalkeeping.Kicking
                  TranslationKey.AttrOneOnOne, p.Goalkeeping.OneOnOne
                  TranslationKey.AttrAerialReach, p.Goalkeeping.AerialReach ] }

        if p.Position = GK then
            [ goalkeeping; physical; mental ]
        else
            [ technical; physical; mental ]

    let private statRow (label: TranslationKey) (value: int) (color: string) : IView =
        Grid.create
            [ Grid.columnDefinitions "120, 12, *, 12, 28"
              Grid.margin (0.0, 4.0)
              Grid.children
                  [ TextBlock.create
                        [ Grid.column 0
                          TextBlock.text (tr label)
                          TextBlock.fontSize 14.0
                          TextBlock.foreground Theme.TextSub
                          TextBlock.verticalAlignment VerticalAlignment.Center ]
                    Border.create
                        [ Grid.column 2
                          Border.verticalAlignment VerticalAlignment.Center
                          Border.child (bar (float value) 20.0 (if value >= 16 then Theme.Accent else color) 8.0) ]
                    Border.create
                        [ Grid.column 4
                          Border.horizontalAlignment HorizontalAlignment.Right
                          Border.child (UI.display (string value) 20.0 Theme.TextMain) ] ] ]
        :> IView

    let private figure (label: TranslationKey) (value: string) (color: string) : IView =
        Border.create
            [ Border.background Theme.BgElevated
              Border.cornerRadius Theme.RadiusMd
              Border.padding (12.0, 10.0)
              Border.margin (0.0, 0.0, 8.0, 8.0)
              Border.child (
                  StackPanel.create
                      [ StackPanel.spacing 2.0
                        StackPanel.children
                            [ TextBlock.create
                                  [ TextBlock.text (tr label)
                                    TextBlock.fontSize 12.0
                                    TextBlock.foreground Theme.TextMuted ]
                              UI.display value 28.0 color ] ]
              ) ]
        :> IView

    let private moraleCauseText (cause: MoraleCause) =
        match cause with
        | MoraleCause.MatchWin -> tr TranslationKey.MoraleCauseMatchWin
        | MoraleCause.MatchDraw -> tr TranslationKey.MoraleCauseMatchDraw
        | MoraleCause.MatchLoss -> tr TranslationKey.MoraleCauseMatchLoss
        | MoraleCause.DerbyWin -> tr TranslationKey.MoraleCauseDerbyWin
        | MoraleCause.DerbyLoss -> tr TranslationKey.MoraleCauseDerbyLoss
        | MoraleCause.ScoredGoal -> tr TranslationKey.MoraleCauseScoredGoal
        | MoraleCause.Unrest UnrestReason.LackOfMinutes -> tr TranslationKey.MoraleCauseUnrestMinutes
        | MoraleCause.Unrest UnrestReason.BiggerClubInterest -> tr TranslationKey.MoraleCauseUnrestInterest
        | MoraleCause.Unrest UnrestReason.ContractStalled -> tr TranslationKey.MoraleCauseUnrestContract
        | MoraleCause.PromiseKept -> tr TranslationKey.MoraleCausePromiseKept
        | MoraleCause.PromiseBroken -> tr TranslationKey.MoraleCausePromiseBroken
        | MoraleCause.WageRaised -> tr TranslationKey.MoraleCauseWageRaised
        | MoraleCause.WageRefused -> tr TranslationKey.MoraleCauseWageRefused
        | MoraleCause.LeaveGranted -> tr TranslationKey.MoraleCauseLeaveGranted
        | MoraleCause.LeaveRefused -> tr TranslationKey.MoraleCauseLeaveRefused
        | MoraleCause.PromotedToFirstTeam -> tr TranslationKey.MoraleCausePromoted
        | MoraleCause.PlayingTimePromised -> tr TranslationKey.MoraleCausePlayingTimePromised
        | MoraleCause.SquadRoleExplained -> tr TranslationKey.MoraleCauseSquadRoleExplained
        | MoraleCause.SignedForClub -> tr TranslationKey.MoraleCauseSignedForClub
        | MoraleCause.LoanMove -> tr TranslationKey.MoraleCauseLoanMove
        | MoraleCause.NewSeason -> tr TranslationKey.MoraleCauseNewSeason
        | MoraleCause.TransferBlocked -> tr TranslationKey.MoraleCauseTransferBlocked

    let private promiseSection (p: Player) (situations: Situation list) : IView option =
        let active =
            situations
            |> List.tryPick (fun s ->
                match s.FollowUp with
                | Some(PromiseDue(pid, _, due)) when pid = p.Id ->
                    Some(Localization.resolve TranslationKey.ActivePromiseWage [ "date", due.ToString("dd MMM yyyy") ])
                | Some(PlayingTimePromiseDue(pid, _, due)) when pid = p.Id ->
                    Some(
                        Localization.resolve
                            TranslationKey.ActivePromiseMinutes
                            [ "date", due.ToString("dd MMM yyyy") ]
                    )
                | _ -> None)

        active
        |> Option.map (fun description ->
            Border.create
                [ Border.margin (0.0, 12.0, 0.0, 4.0)
                  Border.background (Theme.withAlpha "1C" Theme.Warning)
                  Border.borderBrush Theme.Warning
                  Border.borderThickness (3.0, 0.0, 0.0, 0.0)
                  Border.cornerRadius Theme.RadiusSm
                  Border.padding (12.0, 8.0)
                  Border.child (
                      StackPanel.create
                          [ StackPanel.spacing 2.0
                            StackPanel.children
                                [ TextBlock.create
                                      [ TextBlock.text (tr TranslationKey.ActivePromiseTitle)
                                        TextBlock.fontSize 10.0
                                        TextBlock.fontWeight FontWeight.Bold
                                        TextBlock.foreground Theme.Warning ]
                                  TextBlock.create
                                      [ TextBlock.text description
                                        TextBlock.fontSize 13.0
                                        TextBlock.fontWeight FontWeight.SemiBold
                                        TextBlock.foreground Theme.TextMain
                                        TextBlock.textWrapping TextWrapping.Wrap ] ] ]
                  ) ]
            :> IView)

    let private moraleHistorySection (p: Player) : IView =
        Border.create
            [ Border.margin (0.0, 12.0, 0.0, 4.0)
              Border.background Theme.BgElevated
              Border.borderBrush Theme.Border
              Border.borderThickness 1.0
              Border.cornerRadius Theme.RadiusSm
              Border.padding (12.0, 10.0)
              Border.child (
                  StackPanel.create
                      [ StackPanel.spacing 6.0
                        StackPanel.children
                            [ UI.eyebrow (tr TranslationKey.MoraleHistoryTitle) (Theme.moraleColor p.Mood.Morale)
                              if p.Mood.RecentEvents.IsEmpty then
                                  TextBlock.create
                                      [ TextBlock.text (tr TranslationKey.MoraleHistoryEmpty)
                                        TextBlock.fontSize 12.0
                                        TextBlock.foreground Theme.TextMuted ]
                              else
                                  for ev in p.Mood.RecentEvents do
                                      let signColor = if ev.Delta >= 0 then Theme.Success else Theme.Danger
                                      let deltaText = if ev.Delta > 0 then $"+{ev.Delta}" else string ev.Delta

                                      Grid.create
                                          [ Grid.columnDefinitions "36, *, Auto"
                                            Grid.children
                                                [ TextBlock.create
                                                      [ Grid.column 0
                                                        TextBlock.text deltaText
                                                        TextBlock.fontSize 12.0
                                                        TextBlock.fontWeight FontWeight.Bold
                                                        TextBlock.foreground signColor ]
                                                  TextBlock.create
                                                      [ Grid.column 1
                                                        TextBlock.text (moraleCauseText ev.Cause)
                                                        TextBlock.fontSize 12.0
                                                        TextBlock.foreground Theme.TextSub
                                                        TextBlock.textTrimming TextTrimming.CharacterEllipsis ]
                                                  TextBlock.create
                                                      [ Grid.column 2
                                                        TextBlock.text (ev.Date.ToString("dd MMM"))
                                                        TextBlock.fontSize 11.0
                                                        TextBlock.foreground Theme.TextMuted ] ] ] ] ]
              ) ]
        :> IView

    let detail
        (player: Player option)
        (currentDate: DateTime)
        (clubKit: ClubIdentity.Kit)
        (situations: Situation list)
        =
        Border.create
            [ Border.background Theme.BgCard
              Border.borderBrush Theme.Border
              Border.borderThickness 1.0
              Border.cornerRadius Theme.RadiusLg
              Border.clipToBounds true
              Border.child (
                  match player with
                  | None ->
                      UI.emptyState IconName.squad (tr TranslationKey.SelectPlayer) (tr TranslationKey.SelectPlayerHint)
                  | Some p ->
                      let kit = if p.Position = GK then ClubIdentity.keeperKit else clubKit

                      let tint = Theme.positionColor p.Position

                      Grid.create
                          [ Grid.rowDefinitions "Auto, *"
                            Grid.children
                                [ Border.create
                                      [ Grid.row 0
                                        Border.background Theme.BgElevated
                                        Border.borderBrush tint
                                        Border.borderThickness (0.0, 0.0, 0.0, 2.0)
                                        Border.padding (20.0, 18.0, 20.0, 16.0)
                                        Border.child (
                                            StackPanel.create
                                                [ StackPanel.spacing 16.0
                                                  StackPanel.children
                                                      [ StackPanel.create
                                                            [ StackPanel.orientation Orientation.Horizontal
                                                              StackPanel.spacing 18.0
                                                              StackPanel.children
                                                                  [ UI.shirt kit "" 84.0 "#0A1020" 1.5
                                                                    StackPanel.create
                                                                        [ StackPanel.spacing 6.0
                                                                          StackPanel.verticalAlignment
                                                                              VerticalAlignment.Center
                                                                          StackPanel.children
                                                                              [ UI.display p.Name 30.0 Theme.TextMain
                                                                                StackPanel.create
                                                                                    [ StackPanel.orientation
                                                                                          Orientation.Horizontal
                                                                                      StackPanel.spacing 8.0
                                                                                      StackPanel.children
                                                                                          [ UI.positionBadge p.Position
                                                                                            TextBlock.create
                                                                                                [ TextBlock.text (
                                                                                                      Localization.resolve
                                                                                                          TranslationKey.PlayerAgeMorale
                                                                                                          [ "age",
                                                                                                            string (
                                                                                                                Player.age
                                                                                                                    currentDate
                                                                                                                    p
                                                                                                            )
                                                                                                            "morale",
                                                                                                            string
                                                                                                                p.Mood.Morale ]
                                                                                                  )
                                                                                                  TextBlock.fontSize
                                                                                                      14.0
                                                                                                  TextBlock.foreground
                                                                                                      Theme.TextSub
                                                                                                  TextBlock.verticalAlignment
                                                                                                      VerticalAlignment.Center ] ] ] ] ] ] ]
                                                        WrapPanel.create
                                                            [ WrapPanel.children
                                                                  [ figure
                                                                        TranslationKey.PlayerLevel
                                                                        (string p.CurrentSkill)
                                                                        Theme.TextMain
                                                                    figure
                                                                        TranslationKey.PlayerPotential
                                                                        (string p.PotentialSkill)
                                                                        Theme.Accent
                                                                    figure
                                                                        TranslationKey.PlayerCondition
                                                                        $"{p.Fitness.Condition}%%"
                                                                        (conditionColor p.Fitness.Condition)
                                                                    figure
                                                                        TranslationKey.PlayerMatchFitness
                                                                        $"{p.Fitness.MatchFitness}%%"
                                                                        Theme.TextMain
                                                                    figure
                                                                        TranslationKey.PlayerContract
                                                                        (Player.contractOf p
                                                                         |> Option.map (_.ExpiryYear >> string)
                                                                         |> Option.defaultValue "—")
                                                                        Theme.TextMain ] ] ] ]
                                        ) ]
                                  ScrollViewer.create
                                      [ Grid.row 1
                                        ScrollViewer.padding (24.0, 8.0, 24.0, 24.0)
                                        ScrollViewer.content (
                                            StackPanel.create
                                                [ StackPanel.spacing 4.0
                                                  StackPanel.children
                                                      [ match promiseSection p situations with
                                                        | Some banner -> banner
                                                        | None -> ()
                                                        moraleHistorySection p
                                                        for group in statGroupsFor p do
                                                            Border.create
                                                                [ Border.margin (0.0, 14.0, 0.0, 4.0)
                                                                  Border.child (UI.eyebrow group.Title group.Color) ]
                                                            :> IView

                                                            for label, value in group.Stats do
                                                                statRow label value group.Color ] ]
                                        ) ] ] ]
                      :> IView
              ) ]
