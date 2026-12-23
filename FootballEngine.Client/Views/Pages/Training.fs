namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Controls
open Fenix.Dsl
open Fenix.Dsl.Props
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.World.Phases
open FootballEngine.Routing
open FootballEngine.Views.Ui
open Fenix.Icons

module TrainingView =

    let private tr key = Localization.resolve key []

    let private emphasisOptions: (TeamEmphasis * IconKind * TranslationKey) list =
        [ EmHighPress, IconKind.Bolt, TranslationKey.TrainingEmphasisHighPressHint
          EmPossession, IconKind.Refresh, TranslationKey.TrainingEmphasisPossessionHint
          EmAttack, IconKind.TrendingUp, TranslationKey.TrainingEmphasisAttackHint
          EmDefense, IconKind.Shield, TranslationKey.TrainingEmphasisDefenseHint
          EmSetPieces, IconKind.Flag, TranslationKey.TrainingEmphasisSetPiecesHint
          EmRecovery, IconKind.BatteryVerticalCharging, TranslationKey.TrainingEmphasisRecoveryHint ]

    let private groupName (g: AttributeGroup) : string =
        tr (
            match g with
            | AttributeGroup.Finishing -> TranslationKey.TrainingGroupFinishing
            | AttributeGroup.Creation -> TranslationKey.TrainingGroupCreation
            | AttributeGroup.Technique -> TranslationKey.TrainingGroupTechnique
            | AttributeGroup.Defending -> TranslationKey.TrainingGroupDefending
            | AttributeGroup.Physical -> TranslationKey.TrainingGroupPhysical
            | AttributeGroup.Mental -> TranslationKey.TrainingGroupMental
            | AttributeGroup.Goalkeeping -> TranslationKey.TrainingGroupGoalkeeping
        )

    let private groupIcon (g: AttributeGroup) : IconKind =
        match g with
        | AttributeGroup.Finishing -> IconKind.BallFootball
        | AttributeGroup.Creation -> IconKind.Brain
        | AttributeGroup.Technique -> IconKind.Star
        | AttributeGroup.Defending -> IconKind.Shield
        | AttributeGroup.Physical -> IconKind.Run
        | AttributeGroup.Mental -> IconKind.Brain
        | AttributeGroup.Goalkeeping -> IconKind.HandStop

    let private emphasisName (e: TeamEmphasis) : string =
        tr (
            match e with
            | EmHighPress -> TranslationKey.TrainingEmphasisHighPress
            | EmPossession -> TranslationKey.TrainingEmphasisPossession
            | EmAttack -> TranslationKey.TrainingEmphasisAttack
            | EmDefense -> TranslationKey.TrainingEmphasisDefense
            | EmSetPieces -> TranslationKey.TrainingEmphasisSetPieces
            | EmRecovery -> TranslationKey.TrainingEmphasisRecovery
        )

    let private planName (plan: IndividualPlan) : string =
        match plan with
        | Develop g -> Localization.resolve TranslationKey.TrainingPlanDevelop [ "group", groupName g ]
        | Perform -> tr TranslationKey.TrainingPlanPerform
        | Rest -> tr TranslationKey.TrainingPlanRest

    let private planDescription (plan: IndividualPlan) : string =
        match plan with
        | Develop _ -> tr TranslationKey.TrainingPlanDevelopHint
        | Perform -> tr TranslationKey.TrainingPlanPerformHint
        | Rest -> tr TranslationKey.TrainingPlanRestHint

    let private planIcon (plan: IndividualPlan) : IconKind =
        match plan with
        | Develop _ -> IconKind.TrendingUp
        | Perform -> IconKind.CircleCaretRight
        | Rest -> IconKind.BatteryVerticalCharging

    let private planColor (plan: IndividualPlan) : Color =
        match plan with
        | Develop _ -> Palette.accent
        | Perform -> Palette.accentAlt
        | Rest -> Palette.success

    let private targetName (target: TrainingPhaseEngine.TrainingTarget) : string =
        match target with
        | TrainingPhaseEngine.TargetGroup g -> groupName g
        | TrainingPhaseEngine.TargetSharpness -> tr TranslationKey.TrainingTargetSharpness
        | TrainingPhaseEngine.TargetRecovery -> tr TranslationKey.TrainingTargetRecovery

    // Thresholds mirror the match-day warnings: below 45 is a real risk, 70 and up is fine.
    let private batteryColor (v: int) : Color =
        if v >= 70 then Palette.success
        elif v >= 45 then Palette.warning
        else Palette.danger

    let private planChipText (p: Player) : string * Color =
        match TrainingPlans.effectivePlan p with
        | None -> tr TranslationKey.TrainingPlanRehab, Palette.warning
        | Some plan -> planName plan, planColor plan

    // Goalkeepers first, then defence, midfield and attack; the order is the squad's reading order.
    let private unitOf (pos: Position) : int * TranslationKey =
        match pos with
        | GK -> 0, TranslationKey.TrainingUnitGoalkeepers
        | DR
        | DC
        | DL
        | WBR
        | WBL -> 1, TranslationKey.TrainingUnitDefenders
        | DM
        | MC
        | MR
        | ML
        | AMR
        | AMC
        | AML -> 2, TranslationKey.TrainingUnitMidfielders
        | ST -> 3, TranslationKey.TrainingUnitAttackers

    let private groupedByUnit (squad: Player list) : (string * Player list) list =
        squad
        |> List.groupBy (fun p -> unitOf p.Position)
        |> List.sortBy fst
        |> List.map (fun ((_, labelKey), ps) ->
            (tr labelKey).ToUpperInvariant(), ps |> List.sortByDescending _.CurrentSkill)

    let private lineupIds (gs: GameState) : Set<PlayerId> =
        GameState.getLineup gs.UserClubId gs
        |> Option.map (fun lu -> lu.Slots |> List.choose _.PlayerId |> Set.ofList)
        |> Option.defaultValue Set.empty

    // Two or more fixtures inside a week is the threshold the congestion warning uses.
    let private congestedFixtures (gs: GameState) : int =
        let horizon = gs.CurrentDate.Date.AddDays(7.0)

        gs.Competitions
        |> Map.toSeq
        |> Seq.collect (fun (_, comp) -> comp.Fixtures |> Map.toSeq |> Seq.map snd)
        |> Seq.filter (fun f ->
            MatchFixture.involves gs.UserClubId f
            && MatchFixture.isPending f
            && f.ScheduledDate.Date >= gs.CurrentDate.Date
            && f.ScheduledDate.Date <= horizon)
        |> Seq.length

    type private RowCtx =
        { Cfg: Core.Match.TrainingConfig
          Date: DateTime
          Tilt: AttributeGroup option
          Recovery: bool
          Ratings: TrainingPhaseEngine.CoachRatings
          Xi: Set<PlayerId>
          See: Player -> FootballEngine.World.Supervisors.PlayerSight }

    let private sectionLabel (text: string) : Element =
        Label.overline text ([ textColor _.Dim ] @ [ paddingBottom 8f ])

    let private emphasisChip
        (gs: GameState)
        (emphasis: TeamEmphasis)
        (icon: IconKind)
        (hint: TranslationKey)
        (dispatch: Msg -> unit)
        : Element =
        let isSelected = gs.TeamEmphasis = emphasis

        let color =
            if emphasis = EmRecovery then
                Palette.success
            else
                Palette.accent

        hstack
            [ background (
                  fill (
                      if isSelected then
                          color.WithOpacity 0.09f
                      else
                          Palette.bgCard
                  )
              )
              border (stroke (if isSelected then color else Palette.border))
              cornerRadius 8f
              paddingHorizontal 12f
              paddingVertical 8f
              gap 8f
              align Align.Center
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> dispatch (TrainingMsg(TrainingMsg.SetTeamEmphasis emphasis))) ]
            [ UiIcons.draw icon 16f (if isSelected then color else Palette.textMuted)
              vstack
                  [ gap 1f ]
                  [ label
                        (Palette.bodyBold 11.5f (if isSelected then color else Palette.textMain))
                        (emphasisName emphasis)
                        []
                    label (Palette.body 9.5f Palette.textDim) (tr hint) [] ] ]

    let private emphasisStrip (gs: GameState) (squad: Player list) (dispatch: Msg -> unit) : Element =
        let nextText =
            match GameState.getUserNextFixture gs with
            | None -> tr TranslationKey.TrainingNoFixture
            | Some(_, fixture) ->
                Localization.resolve
                    TranslationKey.TrainingNextFixture
                    [ "home", Formatters.clubName gs fixture.HomeClubId
                      "away", Formatters.clubName gs fixture.AwayClubId
                      "date", Formatters.shortDate fixture.ScheduledDate ]

        let average (value: Player -> int) =
            if squad.IsEmpty then
                0
            else
                squad |> List.averageBy (fun p -> float (value p)) |> int

        let avgCond = average (fun p -> p.Fitness.Condition)
        let avgFit = average (fun p -> p.Fitness.MatchFitness)
        let tired = squad |> List.filter (fun p -> p.Fitness.Condition < 65) |> List.length
        let injured = squad |> List.filter TrainingPlans.isRehab |> List.length
        let ratings = TrainingPhaseEngine.coachingOf gs gs.UserClubId

        let coachCount =
            GameState.getStaff gs.UserClubId gs
            |> List.filter Staff.isCoachingRole
            |> List.length

        let congestion = congestedFixtures gs
        let xi = lineupIds gs

        let xiFresh =
            squad
            |> List.filter (fun p -> xi.Contains p.Id)
            |> function
                | [] -> None
                | starters -> Some(starters |> List.averageBy (fun p -> float p.Fitness.Condition) |> int)

        let stateLine =
            label
                (Palette.bodyBold 11f Palette.textMuted)
                (Localization.resolve
                    TranslationKey.TrainingSquadState
                    [ "condition", string avgCond
                      "fitness", string avgFit
                      "tired", string tired
                      "out", string injured ])
                []

        let staffLine =
            label
                (Palette.body 11f Palette.textDim)
                (Localization.resolve
                    TranslationKey.TrainingStaffLine
                    [ "coaches", string coachCount
                      "youth", string ratings.Youngsters
                      "fitness", string ratings.Fitness
                      "physio", string ratings.Physio ])
                []

        let xiLine =
            match xiFresh with
            | Some value ->
                [ label
                      (Palette.bodyBold 11f (batteryColor value))
                      (Localization.resolve TranslationKey.TrainingXiFreshness [ "value", string value ])
                      [] ]
            | None -> []

        let congestionBanner =
            if congestion >= 2 then
                [ hstack
                      [ widthFill
                        paddingHorizontal 12f
                        paddingVertical 8f
                        cornerRadius 8f
                        background (fill (Palette.warning.WithOpacity 0.08f))
                        border (stroke (Palette.warning.WithOpacity 0.25f)) ]
                      [ label
                            (Palette.bodyBold 11f Palette.warning)
                            (Localization.resolve TranslationKey.TrainingCongested [ "count", string congestion ])
                            [ textWrap true ] ] ]
            else
                []

        let chips =
            emphasisOptions
            |> List.map (fun (emphasis, icon, hint) -> emphasisChip gs emphasis icon hint dispatch)

        vstack
            [ widthFill
              shrink 0f
              gap 10f
              paddingHorizontal 20f
              paddingVertical 12f
              background (fill Palette.bgSidebar)
              borderBottom (stroke Palette.border) ]
            ([ hstack
                   [ widthFill; gap 14f; align Align.Center; wrap Wrap ]
                   ([ label
                          (Palette.bodyBold 14f Palette.textMain)
                          ((tr TranslationKey.TrainingEmphasis).ToUpperInvariant())
                          []
                      label (Palette.body 11f Palette.textDim) nextText [] ]
                    @ [ stateLine; staffLine ]
                    @ xiLine)
               yield! congestionBanner
               hstack [ widthFill; gap 8f; wrap Wrap ] chips ])

    let private unitTag (text: string) (color: Color) : Element =
        Badge.color color (text.ToUpperInvariant()) []

    let private trainingTracks =
        [ Dim.Px 3f
          Dim.Px 50f
          Dim.Fr 2.6f
          Dim.Fr 0.5f
          Dim.Fr 1.8f
          Dim.Fr 1.1f
          Dim.Fr 1.1f
          Dim.Fr 0.7f
          Dim.Fr 0.7f ]

    let private trainingHeader () : Element =
        Ui.tableHeader
            trainingTracks
            [ ""
              tr TranslationKey.TransferColPos
              tr TranslationKey.ColumnPlayer
              tr TranslationKey.SortByAge
              tr TranslationKey.ColumnPlan
              tr TranslationKey.ColumnCondition
              tr TranslationKey.PlayerMatchFitness
              tr TranslationKey.ColumnInjury
              tr TranslationKey.ColumnGrowth ]

    let private playerRow (ctx: RowCtx) (p: Player) (isSelected: bool) (dispatch: Msg -> unit) : Element =
        let chipText, chipColor = planChipText p
        let condColor = batteryColor p.Fitness.Condition
        let fitColor = batteryColor p.Fitness.MatchFitness
        // Growth still ahead of him, as far as the staff can tell.
        let potentialGap =
            (ctx.See p).Potential
            |> Option.map (fun range ->
                max 0 (FootballEngine.World.Supervisors.PlayerSight.middle range - p.CurrentSkill))
            |> Option.defaultValue 0

        let risk =
            (TrainingPhaseEngine.previewWith ctx.Cfg ctx.Date ctx.Tilt ctx.Recovery ctx.Ratings p).InjuryPct

        let figure (value: string) (color: Color) =
            label (Palette.bodyBold 12f color) value [ textMaxLines 1 ]

        let gauge (value: int) (color: Color) =
            hstack
                [ gap 8f; align Align.Center ]
                [ Ui.rangeBar (value, value) 100 color [ flex 1f; height 6f ]
                  label (Palette.bodyBold 11f color) $"{value}%%" [ width 38f; shrink 0f ] ]

        Ui.tableRow
            trainingTracks
            [ height 46f
              background (
                  fill (
                      if isSelected then
                          Palette.bgCardHover
                      else
                          Color.Transparent
                  )
              )
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> dispatch (TrainingMsg(TrainingMsg.SelectPlayer p.Id))) ]
            [ Ui.selectionMark isSelected 30f
              hstack [] [ Ui.positionBadge p.Position ]
              hstack
                  [ gap 8f; align Align.Center ]
                  [ label (Palette.bodyBold 13f Palette.textMain) p.Name [ textMaxLines 1; shrink 1f ]
                    if ctx.Xi.Contains p.Id then
                        unitTag "XI" Palette.accentAlt ]
              label (Palette.body 12f Palette.textSub) (string (Player.age ctx.Date p)) []
              hstack [] [ unitTag chipText chipColor ]
              gauge p.Fitness.Condition condColor
              gauge p.Fitness.MatchFitness fitColor
              figure (sprintf "%.1f%%" risk) (if risk > 2.0 then Palette.danger else Palette.textMuted)
              figure
                  (if potentialGap = 0 then
                       tr TranslationKey.TrainingMax
                   else
                       $"+{potentialGap}")
                  (if potentialGap = 0 then Palette.textDim else Palette.accent) ]

    let private groupHeader (labelText: string) : Element =
        hstack
            [ widthFill
              gap 8f
              paddingHorizontal 14f
              paddingTop 12f
              paddingBottom 4f
              align Align.Center ]
            [ hstack [ width 3f; height 12f; cornerRadius 2f; background (fill Palette.accent) ] []
              label (Palette.bodyBold 10f Palette.accent) labelText [] ]

    let private planCard
        (props: Prop list)
        (plan: IndividualPlan)
        (isSelected: bool)
        (isRehab: bool)
        (onSelect: unit -> unit)
        : Element =
        let color = planColor plan

        hstack
            ([ background (
                   fill (
                       if isSelected then
                           color.WithOpacity 0.09f
                       else
                           Palette.bgCard
                   )
               )
               border (stroke (if isSelected then color else Palette.border))
               cornerRadius 10f
               paddingHorizontal 12f
               paddingVertical 10f
               gap 10f
               align Align.Center
               opacity (if isRehab then 0.85f else 1f)
               cursor Fenix.Platform.Cursor.Hand
               onClick onSelect ]
             @ props)
            [ hstack
                  [ background (fill (color.WithOpacity 0.09f)); cornerRadius 8f; padding 8f ]
                  [ UiIcons.draw (planIcon plan) 16f color ]
              vstack
                  [ gap 1f; flex 1f ]
                  [ label (Palette.bodyBold 12f (if isSelected then color else Palette.textMain)) (planName plan) []
                    label (Palette.body 10f Palette.textMuted) (planDescription plan) [ textWrap true ] ] ]

    let private groupChip (g: AttributeGroup) (isSelected: bool) (onSelect: unit -> unit) : Element =
        let color = Palette.accent

        hstack
            [ background (
                  fill (
                      if isSelected then
                          color.WithOpacity 0.09f
                      else
                          Palette.bgCard
                  )
              )
              border (stroke (if isSelected then color else Palette.border))
              cornerRadius 8f
              paddingHorizontal 10f
              paddingVertical 7f
              gap 6f
              align Align.Center
              cursor Fenix.Platform.Cursor.Hand
              onClick onSelect ]
            [ UiIcons.draw (groupIcon g) 14f (if isSelected then color else Palette.textMuted)
              label (Palette.bodyBold 11f (if isSelected then color else Palette.textMain)) (groupName g) [] ]

    let private batteryRow (labelText: string) (value: int) : Element =
        let color = batteryColor value

        vstack
            [ widthFill; gap 4f; paddingBottom 10f ]
            [ hstack
                  [ gap 6f; align Align.Center ]
                  [ label (Palette.bodyBold 10f Palette.textMuted) labelText []
                    label (Palette.bodyBold 12f color) (string value) [] ]
              Ui.rangeBar (value, value) 100 color [ widthFill; height 6f ] ]

    /// A figure here would give his ceiling away, since the chance is a share of what he has left to learn.
    let private growthWord (chance: float) : TranslationKey =
        if chance < 0.5 then TranslationKey.TrainingGrowthNone
        elif chance < 3.0 then TranslationKey.TrainingGrowthSlow
        elif chance < 7.0 then TranslationKey.TrainingGrowthSteady
        else TranslationKey.TrainingGrowthFast

    let private previewStat (labelText: string) (value: string) (color: Color) : Element =
        vstack
            [ gap 2f; flex 1f; align Align.Center ]
            [ label (Palette.display 15f color) value [ textAlign TextAlign.Center ]
              label (Palette.bodyBold 9f Palette.textDim) labelText [ textAlign TextAlign.Center ] ]

    let private detailPanel
        (gs: GameState)
        (cfg: Core.Match.TrainingConfig)
        (player: Player)
        (dispatch: Msg -> unit)
        : Element =
        let rehab = TrainingPlans.isRehab player
        let storedPlan = player.TrainingPlan
        let tilt = Training.tiltOf gs.TeamEmphasis
        let recoveryWeek = gs.TeamEmphasis = EmRecovery
        let ratings = TrainingPhaseEngine.coachingOf gs gs.UserClubId

        let prev =
            TrainingPhaseEngine.previewWith cfg gs.CurrentDate tilt recoveryWeek ratings player

        let rehabBanner =
            match player.Status with
            | Injured(sev, until) ->
                let days = max 0 (int (until - gs.CurrentDate).TotalDays)

                [ Banner.create
                      Tone.Warning
                      (UiIcons.glyph IconKind.Ambulance)
                      (Localization.resolve
                          TranslationKey.TrainingRehabBanner
                          [ "severity", string sev; "days", string days ])
                      (tr TranslationKey.TrainingRehabResume)
                      [] ]
            | _ -> []

        let isDevelop =
            match storedPlan with
            | Develop _ -> true
            | _ -> false

        // The develop card keeps the original's label (Physical), while the plan it stores follows the target chips below.
        let developOrCurrent () =
            match storedPlan with
            | Develop g -> g
            | _ ->
                TrainingPlans.groupsFor player.Position
                |> List.tryHead
                |> Option.defaultValue AttributeGroup.Physical

        let planGrid =
            vstack
                [ widthFill; gap 8f ]
                [ planCard [ widthFill ] (Develop AttributeGroup.Physical) isDevelop rehab (fun () ->
                      dispatch (TrainingMsg(TrainingMsg.SetPlan(player.Id, Develop(developOrCurrent ())))))
                  planCard [ widthFill ] Perform (storedPlan = Perform) rehab (fun () ->
                      dispatch (TrainingMsg(TrainingMsg.SetPlan(player.Id, Perform))))
                  planCard [ widthFill ] Rest (storedPlan = Rest) rehab (fun () ->
                      dispatch (TrainingMsg(TrainingMsg.SetPlan(player.Id, Rest)))) ]

        let targetChips =
            match storedPlan with
            | Develop _ ->
                [ vstack
                      [ widthFill; paddingTop 12f ]
                      [ sectionLabel (tr TranslationKey.TrainingTargetArea)
                        hstack
                            [ widthFill; gap 6f; wrap Wrap ]
                            [ for g in TrainingPlans.groupsFor player.Position ->
                                  groupChip g (storedPlan = Develop g) (fun () ->
                                      dispatch (TrainingMsg(TrainingMsg.SetPlan(player.Id, Develop g)))) ] ] ]
            | _ -> []

        let previewInjuryColor =
            if prev.InjuryPct > 2.0 then
                Palette.danger
            else
                Palette.textMuted

        let previewCondition =
            let delta = prev.ConditionDelta
            let deltaText = if delta >= 0 then $"+{delta}" else string delta
            let resulting = max 0 (min 100 (player.Fitness.Condition + delta))
            deltaText, batteryColor resulting

        let conditionText, conditionColor = previewCondition

        let thisWeek =
            Card.create
                [ widthFill; paddingHorizontal 14f; paddingVertical 12f; gap 10f ]
                [ label
                      (Palette.bodyBold 12f Palette.textDim)
                      ((tr TranslationKey.TrainingThisWeek).ToUpperInvariant())
                      []
                  hstack
                      [ widthFill; gap 6f ]
                      [ previewStat
                            (tr TranslationKey.TrainingPreviewGrowth)
                            (tr (growthWord prev.GrowthPct))
                            Palette.accent
                        previewStat (tr TranslationKey.TrainingPreviewTarget) (targetName prev.Target) Palette.textMain
                        previewStat (tr TranslationKey.TrainingPreviewCondition) conditionText conditionColor
                        previewStat
                            (tr TranslationKey.TrainingPreviewInjury)
                            (sprintf "%.1f%%" prev.InjuryPct)
                            previewInjuryColor ] ]

        let sight = PlayerEye.reader gs player

        // How much of the ceiling his staff see in him he has reached.
        let potential =
            match sight.Potential with
            | Some range ->
                min
                    100
                    (player.CurrentSkill * 100
                     / max 1 (FootballEngine.World.Supervisors.PlayerSight.middle range))
            | None -> 0

        ScrollContainer.create
            [ widthFill; heightFill ]
            [ vstack
                  [ widthFill; gap 12f; padding 20f ]
                  ([ label (Palette.display 22f Palette.textMain) player.Name []
                     label
                         (Palette.body 11f Palette.textMuted)
                         (Localization.resolve
                             TranslationKey.TrainingPlayerLine
                             [ "position", string player.Position
                               "age", string (Player.age gs.CurrentDate player)
                               "ca", string player.CurrentSkill
                               "pa", PlayerEye.potential sight ])
                         [] ]
                   @ rehabBanner
                   @ [ batteryRow (tr TranslationKey.TrainingBatteryCondition) player.Fitness.Condition
                       batteryRow (tr TranslationKey.TrainingBatterySharpness) player.Fitness.MatchFitness
                       batteryRow (tr TranslationKey.TrainingBatteryPotential) potential
                       sectionLabel (tr TranslationKey.TrainingWeeklyPlan)
                       planGrid ]
                   @ targetChips
                   @ [ thisWeek ]) ]

    let private bulkBar (dispatch: Msg -> unit) : Element =
        let bulkButton (labelText: string) (rule: TrainingRule) =
            Button.secondary labelText [ onClick (fun () -> dispatch (TrainingMsg(TrainingMsg.BulkApply rule))) ]

        hstack
            [ widthFill
              shrink 0f
              gap 6f
              paddingHorizontal 14f
              paddingTop 12f
              paddingBottom 4f
              wrap Wrap ]
            [ bulkButton (tr TranslationKey.TrainingBulkU21) U21Develop
              bulkButton (tr TranslationKey.TrainingBulkTired) RestTired
              bulkButton (tr TranslationKey.TrainingBulkStarters) RestStarters
              bulkButton (tr TranslationKey.TrainingBulkAll) AllPerform ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            let cfg = (CareerBalance.forSave (Some state.SaveSettings)).Training

            let squad = TrainingSlice.Query.sortedSquad gs
            let groups = groupedByUnit squad
            let selected = TrainingSlice.Query.selectedPlayer gs state.Training

            // With nothing selected the panel opens on the first player of the list, as the original does.
            let effectivePlayer =
                selected
                |> Option.orElseWith (fun () -> groups |> List.tryPick (fun (_, ps) -> List.tryHead ps))

            let selectedId = effectivePlayer |> Option.map _.Id

            let rowCtx: RowCtx =
                { Cfg = cfg
                  Date = gs.CurrentDate
                  Tilt = Training.tiltOf gs.TeamEmphasis
                  Recovery = gs.TeamEmphasis = EmRecovery
                  Ratings = TrainingPhaseEngine.coachingOf gs gs.UserClubId
                  Xi = lineupIds gs
                  See = PlayerEye.reader gs }

            let listColumn =
                vstack
                    [ widthFill; heightFill; grow 1f ]
                    [ bulkBar dispatch
                      trainingHeader ()
                      ScrollContainer.create
                          [ widthFill; heightFill; grow 1f ]
                          [ vstack
                                [ widthFill; gap 0f ]
                                [ for label, players in groups do
                                      groupHeader label

                                      for p in players do
                                          playerRow rowCtx p (selectedId = Some p.Id) dispatch ] ] ]

            let detailColumn =
                match effectivePlayer with
                | Some player -> detailPanel gs cfg player dispatch
                | None ->
                    EmptyState.create
                        (UiIcons.glyph IconKind.UsersGroup)
                        (tr TranslationKey.TrainingSelectPlayer)
                        (tr TranslationKey.TrainingSelectPlayerHint)
                        []

            vstack
                [ widthFill; heightFill ]
                [ emphasisStrip gs squad dispatch
                  hstack
                      [ widthFill; heightFill; grow 1f ]
                      [ listColumn
                        vstack
                            [ width 340f
                              heightFill
                              shrink 0f
                              background (fill Palette.bgSidebar)
                              borderLeft (stroke Palette.border) ]
                            [ detailColumn ] ] ]
        | _ -> EmptyState.loading (UiIcons.glyph IconKind.ClockHour4) (tr TranslationKey.Loading) []
