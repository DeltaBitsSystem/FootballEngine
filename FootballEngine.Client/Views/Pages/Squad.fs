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
open FootballEngine.Views.Ui
open FootballEngine.World.Supervisors
open Fenix.Icons

module SquadView =

    let private tr key = Localization.resolve key []

    /// Groups the squad by line (goalkeepers, defenders, midfielders, attackers). Attacking midfielders
    /// count as midfielders.
    let private lineOf (position: Position) : int =
        match position with
        | GK -> 0
        | DR
        | DC
        | DL
        | WBR
        | WBL -> 1
        | DM
        | MC
        | MR
        | ML
        | AMR
        | AMC
        | AML -> 2
        | ST -> 3

    let private lineLabel (line: int) : TranslationKey =
        match line with
        | 0 -> TranslationKey.LineGoalkeepers
        | 1 -> TranslationKey.LineDefenders
        | 2 -> TranslationKey.LineMidfielders
        | _ -> TranslationKey.LineAttackers

    let private groupedPlayers
        (players: Player list)
        (currentDate: DateTime)
        (sortBy: SortField)
        : (TranslationKey option * Player list) list =
        match sortBy with
        | SortField.ByName -> [ None, players |> List.sortBy _.Name ]
        | SortField.ByCA -> [ None, players |> List.sortByDescending _.CurrentSkill ]
        | SortField.ByAge -> [ None, players |> List.sortBy (fun p -> Player.age currentDate p) ]
        | SortField.ByValue -> [ None, players |> List.sortByDescending (fun p -> Player.playerValue p.CurrentSkill) ]
        | SortField.ByPosition ->
            players
            |> List.groupBy (fun p -> lineOf p.Position)
            |> List.sortBy fst
            |> List.map (fun (line, group) -> Some(lineLabel line), group |> List.sortByDescending _.CurrentSkill)

    let private moraleColor (value: int) : Color =
        if value > 72 then Palette.success
        elif value > 45 then Palette.warning
        else Palette.danger

    let private positionTint (position: Position) : Color =
        match position with
        | GK -> Palette.warning
        | DC
        | DL
        | DR
        | WBL
        | WBR -> Palette.accentAlt
        | DM
        | MC
        | ML
        | MR -> Palette.success
        | AMC
        | AML
        | AMR
        | ST -> Palette.hot

    let private meter (fraction: float32) (color: Color) (trackWidth: float32 option) : Element =
        let widthProp =
            match trackWidth with
            | Some value -> [ width value; shrink 0f ]
            | None -> [ flex 1f ]

        Ui.progressBar fraction 1f color ([ height 6f ] @ widthProp)

    let private statusBadges (currentDate: DateTime) (player: Player) : Element list =
        match player.Status with
        | Injured(severity, until) ->
            let color =
                match severity with
                | Minor
                | Moderate -> Palette.warning
                | _ -> Palette.danger

            let days = max 1 (int (ceil (until.Date - currentDate.Date).TotalDays))

            let span =
                if days >= 14 then
                    let weeks = max 2 (days / 7)

                    if Localization.active () = Locale.Es then
                        $"{weeks} sem"
                    else
                        $"{weeks}w"
                else
                    $"{days}d"

            [ Badge.color color $"{(tr TranslationKey.StatusInjured).ToUpperInvariant()} · {span}" [] ]
        | Suspended days ->
            [ Badge.create
                  Tone.Warning
                  ((Localization.resolve TranslationKey.StatusSuspended [ "days", string days ]).ToUpperInvariant())
                  [] ]
        | Available -> []

    let private squadTracks =
        [ Dim.Px 50f
          Dim.Fr 2.3f
          Dim.Fr 0.5f
          Dim.Fr 0.7f
          Dim.Fr 1f
          Dim.Fr 0.7f
          Dim.Fr 0.9f
          Dim.Fr 0.9f
          Dim.Fr 0.6f ]

    let private squadHeader () : Element =
        Ui.tableHeader
            squadTracks
            [ tr TranslationKey.TransferColPos
              tr TranslationKey.ColumnPlayer
              tr TranslationKey.SortByAge
              tr TranslationKey.ColumnMorale
              tr TranslationKey.ColumnCondition
              tr TranslationKey.ColumnUntil
              tr TranslationKey.ColumnWage
              tr TranslationKey.SortByValue
              tr TranslationKey.PlayerLevel ]

    /// A squad row: who he is, how he is and what he costs, spread over the whole width.
    let private rowView
        (gs: GameState)
        (player: Player)
        (selected: bool)
        (dragged: bool)
        (onSelect: unit -> unit)
        : Element =
        let contract = Player.contractOf player
        let currentDate = gs.CurrentDate

        let cell (text: string) (color: Color) =
            label (Palette.mono 12.5f color) text [ textMaxLines 1 ]

        let rowH = if Palette.isCompact () then 38f else 48f
        let portraitSize = if Palette.isCompact () then 30f else 38f

        let selectedBg =
            if selected then
                Palette.accent.WithOpacity(if Palette.isDark () then 0.14f else 0.10f)
            else
                Color.Transparent

        // A deal inside its last year is the one a manager has to act on.
        let expiryColor =
            match contract with
            | Some c when ContractEnd.date c.ExpiryYear <= currentDate.AddYears 1 -> Palette.warning
            | _ -> Palette.textSub

        Ui.tableRow
            squadTracks
            [ height rowH
              background (fill selectedBg)
              borderBottom (stroke (if dragged then Palette.accentAlt else Palette.border))
              cursor Fenix.Platform.Cursor.Hand
              onClick onSelect ]
            [ hstack [] [ Ui.positionBadge player.Position ]
              hstack
                  [ gap 10f; align Align.Center ]
                  (Ui.portrait gs player portraitSize
                   :: label (Palette.bodyBold 13.5f Palette.textMain) player.Name [ textMaxLines 1; shrink 1f ]
                   :: statusBadges currentDate player)
              cell (string (Player.age currentDate player)) Palette.textSub
              cell $"{player.Mood.Morale}%%" (moraleColor player.Mood.Morale)
              hstack
                  [ gap 8f; align Align.Center ]
                  [ Ui.rangeBar
                        (player.Fitness.Condition, player.Fitness.Condition)
                        100
                        (Palette.condition player.Fitness.Condition)
                        [ flex 1f; height 6f ]
                    label
                        (Palette.mono 11.5f Palette.textMuted)
                        $"{player.Fitness.Condition}%%"
                        [ width 38f; shrink 0f; textAlign TextAlign.Right ] ]
              cell
                  (contract
                   |> Option.map (_.ExpiryYear >> ContractEnd.year >> string)
                   |> Option.defaultValue "—")
                  expiryColor
              cell (contract |> Option.map (_.Salary >> Formatters.money) |> Option.defaultValue "—") Palette.textSub
              cell (Formatters.money (PlayerSight.worth (PlayerEye.reader gs player))) Palette.textSub
              label (Palette.monoBold 15f Palette.textMain) (string player.CurrentSkill) [ textMaxLines 1 ] ]

    let private lineHeader (line: TranslationKey) : Element =
        hstack
            [ widthFill
              paddingHorizontal 14f
              paddingVertical 7f
              background (fill Palette.bgElevated)
              borderBottom (stroke Palette.border) ]
            [ Label.overline (tr line) [ textColor _.Dim ] ]

    let private figure (labelKey: TranslationKey) (value: string) (color: Color) : Element =
        vstack
            [ background (fill Palette.bgElevated)
              cornerRadius 8f
              paddingHorizontal 12f
              paddingVertical 10f
              gap 2f ]
            [ label (Palette.body 12f Palette.textMuted) (tr labelKey) []
              Label.title value [ fontSize 26f; foreground color ] ]

    let private moraleCauseText (cause: MoraleCause) : string =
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
        | MoraleCause.ContractRenewed -> tr TranslationKey.MoraleCauseContractRenewed
        | MoraleCause.ContractPromised -> tr TranslationKey.MoraleCauseContractPromised
        | MoraleCause.MovePromised -> tr TranslationKey.MoraleCauseMovePromised
        | MoraleCause.OfferDeclined -> tr TranslationKey.MoraleCauseOfferDeclined
        | MoraleCause.TookHisSide -> tr TranslationKey.MoraleCauseTookHisSide
        | MoraleCause.TookAnotherSide -> tr TranslationKey.MoraleCauseTookAnotherSide
        | MoraleCause.SettledIn -> tr TranslationKey.MoraleCauseSettledIn
        | MoraleCause.StillHomesick -> tr TranslationKey.MoraleCauseStillHomesick
        | MoraleCause.FarewellSeason -> tr TranslationKey.MoraleCauseFarewellSeason
        | MoraleCause.FarewellDenied -> tr TranslationKey.MoraleCauseFarewellDenied
        | MoraleCause.DressingRoomTalk -> tr TranslationKey.MoraleCauseDressingRoomTalk
        | MoraleCause.DerbyTalk -> tr TranslationKey.MoraleCauseDerbyTalk
        | MoraleCause.TransferBlocked -> tr TranslationKey.MoraleCauseTransferBlocked

    /// An open promise to this player, shown above the stats so the manager remembers what was agreed.
    let private promiseBanner (player: Player) (gs: GameState) : Element option =
        FootballEngine.World.Pulse.Situations.activePromises gs
        |> List.tryFind (fun promise -> promise.Player = Some player.Id)
        |> Option.map (fun promise ->
            Localization.resolve
                TranslationKey.ActivePromiseBy
                [ "what", SituationText.promise gs promise
                  "date", Formatters.fullDate promise.Due ])
        |> Option.map (fun description ->
            vstack
                [ widthFill
                  gap 3f
                  padding 12f
                  cornerRadius 6f
                  background (fill (Palette.warning.WithOpacity 0.11f))
                  border (stroke (Palette.warning.WithOpacity 0.6f)) ]
                [ Label.overline (tr TranslationKey.ActivePromiseTitle) [ foreground Palette.warning ]
                  Ui.bold 13f Palette.textMain description [ textWrap true ] ])

    let private moraleHistory (player: Player) : Element =
        vstack
            [ widthFill
              gap 6f
              padding 12f
              cornerRadius 6f
              background (fill Palette.bgElevated)
              border (stroke Palette.border) ]
            [ Label.overline (tr TranslationKey.MoraleHistoryTitle) [ foreground (moraleColor player.Mood.Morale) ]
              if player.Mood.RecentEvents.IsEmpty then
                  Ui.body 12f Palette.textMuted (tr TranslationKey.MoraleHistoryEmpty) []
              else
                  for ev in player.Mood.RecentEvents do
                      let signColor = if ev.Delta >= 0 then Palette.success else Palette.danger
                      let deltaText = if ev.Delta > 0 then $"+{ev.Delta}" else string ev.Delta

                      hstack
                          [ widthFill; gap 8f; align Align.Center ]
                          [ label (Palette.bodyBold 12f signColor) deltaText [ width 36f; shrink 0f ]
                            label
                                (Palette.body 12f Palette.textSub)
                                (moraleCauseText ev.Cause)
                                [ flex 1f; textMaxLines 1 ]
                            label (Palette.body 11f Palette.textMuted) (Formatters.shortDate ev.Date) [ shrink 0f ] ] ]

    type private StatGroup =
        { Title: TranslationKey
          Color: Color
          Stats: (TranslationKey * int) list }

    let private statGroupsFor (p: Player) : StatGroup list =
        let physical =
            { Title = TranslationKey.AttrGroupPhysical
              Color = Palette.accentAlt
              Stats =
                [ TranslationKey.AttrAcceleration, p.Physical.Acceleration
                  TranslationKey.AttrPace, p.Physical.Pace
                  TranslationKey.AttrAgility, p.Physical.Agility
                  TranslationKey.AttrBalance, p.Physical.Balance
                  TranslationKey.AttrJumpingReach, p.Physical.JumpingReach
                  TranslationKey.AttrStamina, p.Physical.Stamina
                  TranslationKey.AttrStrength, p.Physical.Strength ] }

        let mental =
            { Title = TranslationKey.AttrGroupMental
              Color = Palette.success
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
            { Title = TranslationKey.AttrGroupTechnical
              Color = Palette.hot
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
            { Title = TranslationKey.AttrGroupGoalkeeping
              Color = Palette.warning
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

    let private statRow (labelKey: TranslationKey) (value: int) (color: Color) : Element =
        let fraction = float32 value / 20f
        let barColor = if value >= 16 then Palette.accent else color

        hstack
            [ widthFill; gap 12f; align Align.Center; paddingVertical 4f ]
            [ label (Palette.body 13.5f Palette.textSub) (tr labelKey) [ width 130f; shrink 0f ]
              meter fraction barColor None
              Label.title
                  (string value)
                  ([ fontSize 20f; foreground Palette.textMain ]
                   @ [ width 34f; shrink 0f; textAlign TextAlign.Right ]) ]

    let private detailPanel
        (player: Player option)
        (gs: GameState)
        (clubKit: ClubKit)
        (dispatch: Msg -> unit)
        : Element =
        match player with
        | None ->
            Card.create
                [ width 340f; shrink 0f; padding 24f ]
                [ EmptyState.create
                      (UiIcons.glyph IconKind.UsersGroup)
                      (tr TranslationKey.SelectPlayer)
                      (tr TranslationKey.SelectPlayerHint)
                      [] ]
        | Some p ->
            let currentDate = gs.CurrentDate
            let sight = PlayerEye.reader gs p
            let kit = if p.Position = GK then ClubIdentity.keeperKit else clubKit
            let tint = positionTint p.Position

            Card.create
                [ width 340f; shrink 0f; overflow Overflow.Hidden ]
                [ vstack
                      [ widthFill
                        gap 14f
                        padding 20f
                        background (fill Palette.bgElevated)
                        borderBottom (stroke tint) ]
                      [ hstack
                            [ gap 16f; align Align.Center ]
                            [ Ui.portrait gs p 92f
                              vstack
                                  [ gap 6f; flex 1f ]
                                  [ Ui.playerLink
                                        p.Name
                                        p.Id
                                        (Palette.display 26f Palette.textMain)
                                        dispatch
                                        [ textWrap true ]
                                    hstack
                                        [ gap 8f; align Align.Center ]
                                        [ Ui.positionBadge p.Position; Ui.shirt kit p.Look.ShirtNumber 28f ]
                                    label
                                        (Palette.body 13f Palette.textSub)
                                        (Localization.resolve
                                            TranslationKey.PlayerAgeMorale
                                            [ "age", string (Player.age currentDate p); "morale", string p.Mood.Morale ])
                                        [ textMaxLines 1 ] ] ]
                        autoGrid
                            96f
                            [ widthFill; gap 10f ]
                            [ figure TranslationKey.PlayerLevel (string p.CurrentSkill) Palette.textMain
                              figure TranslationKey.PlayerPotential (PlayerEye.potential sight) Palette.accent
                              figure
                                  TranslationKey.PlayerCondition
                                  $"{p.Fitness.Condition}%%"
                                  (Palette.condition p.Fitness.Condition)
                              figure TranslationKey.PlayerMatchFitness $"{p.Fitness.MatchFitness}%%" Palette.textMain
                              figure
                                  TranslationKey.PlayerContract
                                  (Player.contractOf p
                                   |> Option.map (_.ExpiryYear >> ContractEnd.year >> string)
                                   |> Option.defaultValue "—")
                                  Palette.textMain ] ]
                  vstack
                      [ widthFill; gap 8f; padding 20f ]
                      [ yield! promiseBanner p gs |> Option.toList
                        yield! PeopleCards.renewal gs p dispatch |> Option.toList
                        moraleHistory p
                        yield! PeopleCards.memories gs p |> Option.toList
                        for group in statGroupsFor p do
                            Label.overline
                                (tr group.Title)
                                ([ foreground group.Color ] @ [ paddingTop 14f; paddingBottom 4f ])

                            for statKey, value in group.Stats do
                                statRow statKey value group.Color ] ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            let squad = GameState.getSquad gs.UserClubId gs

            let contracted, academy =
                squad |> List.partition (fun p -> (Player.contractOf p).IsSome)

            let sort = state.Squad.SortBy

            let totalValue =
                contracted |> List.sumBy (fun p -> PlayerSight.worth (PlayerEye.reader gs p))

            let totalWages =
                contracted
                |> List.sumBy (fun p -> Player.contractOf p |> Option.map _.Salary |> Option.defaultValue 0m<eur>)

            let summary =
                let baseText =
                    Localization.resolve
                        TranslationKey.SquadSummary
                        [ "count", string contracted.Length
                          "value", $"€{int (totalValue / 1_000_000m<eur>)}M"
                          "wages", $"€{totalWages / 1_000_000m:N1}M" ]

                if academy.IsEmpty then
                    baseText
                elif Localization.active () = Locale.Es then
                    $"{baseText} · +{academy.Length} juveniles"
                else
                    $"{baseText} · +{academy.Length} academy"

            let groups = groupedPlayers squad gs.CurrentDate sort
            let clubKit = ClubIdentity.kitOf gs gs.UserClubId

            let selected =
                state.Squad.SelectedPlayer
                |> Option.bind (fun id -> gs.Players |> Map.tryFind id)
                |> Option.orElseWith (fun () -> groups |> List.tryPick (fun (_, ps) -> List.tryHead ps))

            let selectedId = selected |> Option.map _.Id

            let sortButton (target: SortField) (key: TranslationKey) : Element =
                let text = tr key

                if sort = target then
                    Button.primary text [ onClick (fun () -> dispatch (SquadMsg(SquadMsg.SetSort target))) ]
                else
                    Button.secondary text [ onClick (fun () -> dispatch (SquadMsg(SquadMsg.SetSort target))) ]

            let rows =
                groups
                |> List.collect (fun (line, players) ->
                    let header = line |> Option.map lineHeader |> Option.toList

                    let playerRows =
                        players
                        |> List.map (fun player ->
                            rowView
                                gs
                                player
                                (selectedId = Some player.Id)
                                (state.Squad.DraggedPlayer = Some player.Id)
                                (fun () -> dispatch (SquadMsg(SquadMsg.SelectPlayer player.Id))))

                    header @ playerRows)

            let orderedPlayers = groups |> List.collect snd

            let stepSelection (delta: int) =
                if not orderedPlayers.IsEmpty then
                    let idx =
                        selectedId
                        |> Option.bind (fun id -> orderedPlayers |> List.tryFindIndex (fun p -> p.Id = id))
                        |> Option.defaultValue 0

                    let nextIdx = max 0 (min (orderedPlayers.Length - 1) (idx + delta))
                    dispatch (SquadMsg(SquadMsg.SelectPlayer orderedPlayers[nextIdx].Id))

            Ui.scrollPage
                [ Ui.keyboardListBindings
                      (fun () -> stepSelection -1)
                      (fun () -> stepSelection 1)
                      (selectedId
                       |> Option.map (fun pid () -> dispatch (Navigate(Routing.Route.Player pid))))
                  PageHeader.create
                      (tr TranslationKey.SquadTitle)
                      (Some summary)
                      [ sortButton SortField.ByPosition TranslationKey.SortByLine
                        sortButton SortField.ByCA TranslationKey.SortBySkill
                        sortButton SortField.ByAge TranslationKey.SortByAge
                        sortButton SortField.ByValue TranslationKey.SortByValue
                        sortButton SortField.ByName TranslationKey.SortByName ]
                      []
                  hstack
                      [ gap (Ui.sectionGap ()); align Align.Start; widthFill ]
                      [ Card.create [ flex 1f; minWidth 0f; overflow Overflow.Hidden ] (squadHeader () :: rows)
                        detailPanel selected gs clubKit dispatch ] ]
        | _ -> vstack [] []
