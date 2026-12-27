namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open Fenix.Render
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Views.Ui
open Fenix.Icons

module TacticsView =

    let private nodeWidth = 96f
    let private shirtSize = 58f

    // ── Helpers ───────────────────────────────────────────────────────

    /// The shirt numbers the original pitch printed, by position rather than by the squad's own numbering.
    let private jerseyNumber (position: Position) =
        match position with
        | GK -> 1
        | DR -> 2
        | DL -> 3
        | DC -> 4
        | WBR
        | WBL -> 5
        | DM -> 6
        | MC -> 8
        | MR -> 7
        | ML -> 11
        | AMR -> 7
        | AMC
        | AML -> 10
        | ST -> 9

    /// Same colour family the rest of the app uses for a position badge, so the badges match the squad page.
    let private positionColorOf (position: Position) : Color =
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

    /// The surname, cut to eight letters and upper case so it fits under a shirt.
    let private shortName (name: string) =
        let parts = name.Split(' ')

        let word = if parts.Length >= 2 then Array.last parts else name

        word.Substring(0, min 12 word.Length).ToUpperInvariant()

    let private lastName (name: string) = name.Split(' ') |> Array.last

    let private fitnessColorOf (fitness: int) =
        if fitness >= 75 then Palette.success
        elif fitness >= 50 then Palette.warning
        else Palette.danger

    let private starsOf (player: Player) (role: Position) = TacticalSuitability.stars player role

    /// The club's kit as the original used it: the keeper kit for a goalkeeper, otherwise the club's own.
    let private kitFor (gs: GameState) (player: Player) : ClubKit =
        if player.Position = GK then
            ClubIdentity.keeperKit
        else
            ClubIdentity.kitOf gs gs.UserClubId

    /// The slots to draw: the saved XI, or the formation's empty positions before a lineup exists.
    let private slotsOf (formation: Formation) (lineup: Lineup option) : LineupSlot list =
        match lineup with
        | Some lineup -> lineup.Slots
        | None -> FormationData.getFormation formation

    let private nextMatchText (gs: GameState) : string =
        match GameState.getUserNextFixture gs with
        | None -> Localization.resolve TranslationKey.NoFixtureScheduled []
        | Some(_, fixture) ->
            let home = Formatters.clubName gs fixture.HomeClubId
            let away = Formatters.clubName gs fixture.AwayClubId
            $"{home} vs {away} · {Formatters.shortDate fixture.ScheduledDate}"

    /// Puts a player into a slot. Placing a player on the slot he already holds does nothing, as in the
    /// original combo box, so the history gains no entry that changes nothing.
    let private placeInto (lineup: Lineup option) (send: Msg -> unit) (index: int) (playerId: PlayerId) =
        let current =
            lineup
            |> Option.bind (fun l -> l.Slots |> List.tryFind (fun s -> s.Index = index))
            |> Option.bind _.PlayerId

        if current <> Some playerId then
            send (TacticsMsg(TacticsMsg.DropPlayerInSlot(index, playerId)))

    // ── Pitch ─────────────────────────────────────────────────────────

    /// The white lines and the striped grass, drawn over the whole pitch area.
    let private pitchLines (context: DrawContext) =
        let frame = context.Bounds
        let canvas = context.Canvas
        let lineColor = Color.rgba 235uy 240uy 230uy 150uy
        let line = { Width = 2f; Color = lineColor }
        let tokens = 8
        let inset = 14f

        for index in 0 .. tokens - 1 do
            let band = frame.Height / float32 tokens

            canvas.DrawRect(
                { X = frame.X
                  Y = frame.Y + float32 index * band
                  Width = frame.Width
                  Height = band },
                Some(fill (if index % 2 = 0 then Palette.pitch else Palette.pitchStripe)),
                None
            )

        let rect: Rect =
            { X = frame.X + inset
              Y = frame.Y + inset
              Width = frame.Width - inset * 2f
              Height = frame.Height - inset * 2f }

        canvas.DrawRect(rect, None, Some line)

        canvas.DrawLine(
            ({ X = rect.X
               Y = rect.Y + rect.Height / 2f }
            : Point),
            ({ X = rect.Right
               Y = rect.Y + rect.Height / 2f }
            : Point),
            line
        )

        let centre: Point =
            { X = rect.X + rect.Width / 2f
              Y = rect.Y + rect.Height / 2f }

        canvas.DrawPath(Path.Circle(centre, 64f), None, Some line)
        canvas.DrawPath(Path.Circle(centre, 4f), Some(fill lineColor), None)

        let box (widthShare: float32) (heightShare: float32) (top: bool) : Rect =
            let boxWidth = rect.Width * widthShare
            let boxHeight = rect.Height * heightShare

            { X = rect.X + (rect.Width - boxWidth) / 2f
              Y = if top then rect.Y else rect.Bottom - boxHeight
              Width = boxWidth
              Height = boxHeight }

        for top in [ true; false ] do
            canvas.DrawRect(box 0.62f 0.16f top, None, Some line)
            canvas.DrawRect(box 0.30f 0.06f top, None, Some line)
            canvas.DrawRect(box 0.14f 0.02f top, None, Some line)

        canvas.DrawPath(
            Path.Circle(
                ({ X = rect.X + rect.Width / 2f
                   Y = rect.Y + rect.Height * 0.115f }
                : Point),
                3.5f
            ),
            Some(fill lineColor),
            None
        )

        canvas.DrawPath(
            Path.Circle(
                ({ X = rect.X + rect.Width / 2f
                   Y = rect.Bottom - rect.Height * 0.115f }
                : Point),
                3.5f
            ),
            Some(fill lineColor),
            None
        )

    /// One player node: the shirt, the surname, the position badge and the condition and ability row.
    /// It is a click target for selecting its slot and a drop target for a player dragged from a list.
    let private playerNode
        (gs: GameState)
        (slot: LineupSlot)
        (player: Player option)
        (selectedSlot: int option)
        (extraProps: Prop list)
        (send: Msg -> unit)
        : Element =
        let isSelected = selectedSlot = Some slot.Index

        let primary, secondary, pattern, number =
            match player with
            | Some p ->
                let kit = kitFor gs p
                Palette.color kit.Primary, Palette.color kit.Secondary, kit.Pattern, string (jerseyNumber p.Position)
            | None -> Color.rgba 255uy 255uy 255uy 51uy, Color.rgba 255uy 255uy 255uy 51uy, Plain, ""

        let shirt =
            Ui.shirtWithOutline
                primary
                secondary
                pattern
                number
                (if isSelected then Palette.accent else Palette.bgMain)
                (if isSelected then 3f else 1.5f)
                shirtSize

        let nameLabel: Element =
            match player with
            | Some p ->
                hstack
                    [ background (fill (Palette.bgMain.WithOpacity 0.82f))
                      cornerRadius 4f
                      paddingHorizontal 6f
                      paddingVertical 1f
                      align Align.Center ]
                    [ label (Palette.bodyBold 10f Palette.textMain) (shortName p.Name) [ textMaxLines 1 ] ]
            | None -> hstack [ height 16f ] []

        let badge: Element =
            match player with
            | Some p -> Ui.positionBadge p.Position
            | None ->
                hstack
                    [ background (fill (Palette.bgElevated.WithOpacity 0.5f))
                      border (stroke Palette.border)
                      cornerRadius 3f
                      paddingHorizontal 6f
                      height 18f
                      align Align.Center ]
                    [ label (Palette.bodyBold 8f Palette.textDim) (string slot.Role) [ textMaxLines 1 ] ]

        let stats: Element =
            match player with
            | Some p ->
                let condition = fitnessColorOf p.Fitness.MatchFitness

                // Pitch markings run under the token; the plate keeps the numbers legible where a line crosses them.
                hstack
                    [ gap 4f
                      align Align.Center
                      background (fill (Palette.bgMain.WithOpacity 0.82f))
                      cornerRadius 4f
                      paddingHorizontal 5f
                      paddingVertical 1f ]
                    [ hstack [ width 5f; height 5f; cornerRadius 2.5f; background (fill condition) ] []
                      label (Palette.bodyBold 9f condition) $"{p.Fitness.MatchFitness}%%" []
                      label (Palette.body 9f Palette.textDim) "·" []
                      label (Palette.bodyBold 9f Palette.accent) (string p.CurrentSkill) [] ]
            | None -> hstack [ height 12f ] []

        vstack
            ([ key $"tactics.slot.{slot.Index}"
               width nodeWidth
               height 118f
               shrink 0f
               gap 3f
               cornerRadius 8f
               align Align.Center
               cursor Fenix.Platform.Cursor.Hand
               dragOverBackground (fill (Palette.accent.WithOpacity 0.22f))
               dragOverBorder { Width = 2f; Color = Palette.accent }
               onClick (fun () -> send (TacticsMsg(TacticsMsg.SelectSlot(Some slot.Index))))
               onDrop<PlayerId> (fun playerId -> send (TacticsMsg(TacticsMsg.DropPlayerInSlot(slot.Index, playerId)))) ]
             @ extraProps)
            [ shirt; nameLabel; badge; stats ]

    /// The pitch: the drawn lines underneath, and every player node placed at the formation's true
    /// coordinates using Fenix's absolute placement and clamping.
    let private pitch
        (gs: GameState)
        (formation: Formation)
        (lineup: Lineup option)
        (selectedSlot: int option)
        (send: Msg -> unit)
        : Element =
        let slots = slotsOf formation lineup

        let outfieldYs =
            slots
            |> List.filter (fun slot -> slot.Role <> GK)
            |> List.map (fun slot -> float32 slot.Y)

        let minY = if outfieldYs.IsEmpty then 0f else List.min outfieldYs
        let maxY = if outfieldYs.IsEmpty then 1f else List.max outfieldYs

        let nodeLayer (slot: LineupSlot) : Element =
            let player = slot.PlayerId |> Option.bind gs.Players.TryFind
            let x = float32 slot.X * 100f

            // FormationData puts DC at 0.80 and GK at 0.90 (only 0.10 apart), while each node is
            // 118px tall. Map outfielders to 10%..60% and bottom-anchor GK at 98.5% so they stay clear.
            let y, anchorY =
                if slot.Role = GK then
                    98.5f, 1.0f
                elif maxY - minY < 0.001f then
                    35f, 0.5f
                else
                    10f + (float32 slot.Y - minY) / (maxY - minY) * 50f, 0.5f

            playerNode
                gs
                slot
                player
                selectedSlot
                [ placeAt (Dim.Percent x) (Dim.Percent y); anchor 0.5f anchorY; clampInside ]
                send

        let lines =
            Drawing.create [ widthFill; heightFill ] (fun context -> pitchLines context)

        overlay [ widthFill; heightFill; padding 14f ] (lines :: [ for slot in slots -> nodeLayer slot ])

    // ── Left column ───────────────────────────────────────────────────

    let private sectionHeader (icon: IconKind) (color: Color) (title: string) : Element =
        hstack
            [ widthFill
              gap 10f
              paddingLeft 16f
              paddingRight 16f
              paddingTop 14f
              paddingBottom 8f
              align Align.Center ]
            [ UiIcons.draw icon 18f color
              Label.title title ([ fontSize 16f; foreground Palette.textMain ] @ [ textMaxLines 1 ]) ]

    /// A two-state chip used for the formation, the philosophy, marking and movement choices.
    let private choiceChip (text: string) (active: bool) (press: unit -> unit) : Element =
        hstack
            [ flex 1f
              height 30f
              paddingHorizontal 8f
              align Align.Center
              justify Justify.Center
              cornerRadius 6f
              background (
                  fill (
                      if active then
                          Palette.accent.WithOpacity 0.16f
                      else
                          Palette.bgElevated
                  )
              )
              border (stroke (if active then Palette.accent else Palette.border))
              cursor Fenix.Platform.Cursor.Hand
              onClick press ]
            [ label
                  (if active then
                       Palette.bodyBold 11f Palette.accent
                   else
                       Palette.body 11f Palette.textSub)
                  text
                  [ textMaxLines 1 ] ]

    let private pillButton (text: string) (enabledFlag: bool) (press: unit -> unit) : Element =
        hstack
            [ paddingHorizontal 10f
              paddingVertical 5f
              cornerRadius 6f
              align Align.Center
              shrink 0f
              background (fill (if enabledFlag then Palette.accent else Palette.bgElevated))
              border (stroke (if enabledFlag then Palette.accent else Palette.border))
              cursor Fenix.Platform.Cursor.Hand
              onClick press ]
            [ label
                  (Palette.bodyBold 10.5f (if enabledFlag then Palette.onAccent else Palette.textDim))
                  text
                  [ textMaxLines 1 ] ]

    /// Rows of chips, two to a row, so six philosophies fit the narrow side panel.
    let private choiceGrid (choices: ('a * string) list) (current: 'a) (select: 'a -> unit) : Element =
        vstack
            [ gap 6f; widthFill ]
            [ for row in List.chunkBySize 2 choices ->
                  hstack
                      [ gap 6f; widthFill ]
                      [ for choice, text in row -> choiceChip text (choice = current) (fun () -> select choice) ] ]

    let private formationSection (currentFormation: Formation) (send: Msg -> unit) : Element =
        Card.create
            [ widthFill ]
            [ sectionHeader
                  IconKind.SoccerField
                  Palette.accent
                  (Localization.resolve TranslationKey.TacticsFormation [])
              vstack
                  [ gap 6f; padding 14f; paddingTop 6f; widthFill ]
                  [ for row in List.chunkBySize 2 FormationLineups.all ->
                        hstack
                            [ gap 6f; widthFill ]
                            [ for formation in row ->
                                  choiceChip
                                      (Formatters.formationLabel formation)
                                      (formation = currentFormation)
                                      (fun () -> send (TacticsMsg(TacticsMsg.SetFormation formation))) ] ] ]

    let private playbookIcon (playbook: TacticalPlaybook) : IconKind =
        match playbook with
        | TacticalPlaybook.ProtectLead -> IconKind.ShieldFilled
        | TacticalPlaybook.ChaseGoal -> IconKind.ArrowBigUp
        | TacticalPlaybook.ContainFastAttack -> IconKind.Shield
        | TacticalPlaybook.OpenLowBlock -> IconKind.ArrowsMaximize

    let private playbookCard
        (current: TacticalInstructions)
        (send: Msg -> unit)
        (playbook: TacticalPlaybook)
        : Element =
        let target = TacticalPlaybook.apply playbook current
        let changed = target <> current
        let keys = TacticsText.playbook playbook
        let resolve (key: TranslationKey) = Localization.resolve key []

        vstack
            [ widthFill
              gap 4f
              padding 8f
              cornerRadius 6f
              background (fill Palette.bgCard)
              border (stroke Palette.border) ]
            [ hstack
                  [ widthFill; gap 6f; align Align.Center ]
                  [ UiIcons.draw (playbookIcon playbook) 14f Palette.warning
                    label (Palette.bodyBold 11f Palette.textMain) (resolve keys.Name) [ flex 1f ]
                    pillButton
                        (resolve (
                            if changed then
                                TranslationKey.TacticsApply
                            else
                                TranslationKey.TacticsActive
                        ))
                        changed
                        (fun () -> send (TacticsMsg(TacticsMsg.SetInstruction(TacticalPlaybook.apply playbook)))) ]
              label (Palette.body 10f Palette.textDim) (resolve keys.Summary) [ textWrap true ]
              label
                  (Palette.body 9f Palette.success)
                  (Localization.resolve TranslationKey.PlaybookEffects [ "text", resolve keys.Effects ])
                  [ textWrap true ]
              label
                  (Palette.body 9f Palette.warning)
                  (Localization.resolve TranslationKey.PlaybookCosts [ "text", resolve keys.Costs ])
                  [ textWrap true ]
              label
                  (Palette.body 9f Palette.textMuted)
                  (Localization.resolve TranslationKey.PlaybookBasis [ "text", resolve keys.Basis ])
                  [ textWrap true ] ]

    let private playbookSection (current: TacticalInstructions) (send: Msg -> unit) : Element =
        Card.create
            [ widthFill ]
            [ sectionHeader IconKind.Bolt Palette.warning (Localization.resolve TranslationKey.TacticsPlaybooks [])
              vstack
                  [ gap 6f; padding 10f; paddingTop 8f; widthFill ]
                  [ for playbook in TacticalPlaybook.all -> playbookCard current send playbook ] ]

    let private levelKeys =
        [| TranslationKey.Level1
           TranslationKey.Level2
           TranslationKey.Level3
           TranslationKey.Level4
           TranslationKey.Level5 |]

    /// Each graded instruction is shown as every step from 0 to MaxLevel, not as three coarse presets.
    let private instructionDial
        (instruction: Instruction)
        (instructions: TacticalInstructions)
        (send: Msg -> unit)
        : Element =
        let value = TacticalInstructions.get instruction instructions
        let levels = TacticalInstructions.MaxLevel + 1
        let levelName = Localization.resolve levelKeys[value] []

        vstack
            [ widthFill; gap 6f; paddingBottom 8f ]
            [ hstack
                  [ widthFill; align Align.Center ]
                  [ label
                        (Palette.bodyBold 13f Palette.textMain)
                        (Localization.resolve (TacticsText.instruction instruction) [])
                        [ flex 1f ]
                    label (Palette.body 12f Palette.textMuted) levelName [] ]
              hstack
                  [ widthFill; gap 4f ]
                  [ for level in 0 .. levels - 1 ->
                        hstack
                            [ flex 1f
                              height 26f
                              cornerRadius 4f
                              background (
                                  fill (
                                      if level <= value then
                                          Palette.accent.WithOpacity(0.45f + 0.14f * float32 level)
                                      else
                                          Palette.border
                                  )
                              )
                              tooltip (Localization.resolve levelKeys[level] [])
                              cursor Fenix.Platform.Cursor.Hand
                              onClick (fun () ->
                                  send (
                                      TacticsMsg(TacticsMsg.SetInstruction(TacticalInstructions.set instruction level))
                                  )) ]
                            [] ]
              label
                  (Palette.body 11f Palette.textDim)
                  (Localization.resolve (TacticsText.instructionDescription instruction) [])
                  [ textWrap true ] ]

    let private instructionsSection (lineup: Lineup option) (send: Msg -> unit) : Element =
        let philosophy =
            lineup |> Option.map _.Philosophy |> Option.defaultValue Philosophy.Possession

        let instructions =
            lineup
            |> Option.map _.Instructions
            |> Option.defaultValue (Philosophy.instructions philosophy)

        let philosophyName = Localization.resolve (TacticsText.philosophy philosophy) []

        let header =
            sectionHeader IconKind.SoccerField Palette.accent (Localization.resolve TranslationKey.TacticsHowWePlay [])

        let choiceTitle (key: TranslationKey) =
            label (Palette.bodyBold 13f Palette.textMain) (Localization.resolve key []) [ paddingTop 4f ]

        let choiceDescription (text: string) =
            label (Palette.body 11f Palette.textDim) text [ textWrap true ]

        Card.create
            [ widthFill ]
            [ header
              vstack
                  [ gap 10f; padding 14f; paddingTop 0f; widthFill ]
                  [ hstack
                        [ widthFill; gap 8f; align Align.Center ]
                        [ label
                              (Palette.body 12f Palette.textMuted)
                              (Localization.resolve TranslationKey.TacticsPhilosophy [])
                              []
                          Badge.create Tone.Accent (philosophyName.ToUpperInvariant()) [] ]
                    choiceGrid
                        [ for p in Philosophy.all -> p, Localization.resolve (TacticsText.philosophy p) [] ]
                        philosophy
                        (fun p -> send (TacticsMsg(TacticsMsg.SetPhilosophy p)))
                    choiceDescription (Localization.resolve (TacticsText.philosophyDescription philosophy) [])
                    choiceTitle TranslationKey.TacticsMarking
                    choiceGrid
                        [ for m in [ Marking.Zonal; Marking.Mixed; Marking.ManToMan ] ->
                              m, Localization.resolve (TacticsText.marking m) [] ]
                        instructions.Marking
                        (fun m -> send (TacticsMsg(TacticsMsg.SetInstruction(fun i -> { i with Marking = m }))))
                    choiceDescription (Localization.resolve (TacticsText.markingDescription instructions.Marking) [])
                    choiceTitle TranslationKey.TacticsMovement
                    choiceGrid
                        [ for m in [ Movement.Fixed; Movement.Free ] ->
                              m, Localization.resolve (TacticsText.movement m) [] ]
                        instructions.Movement
                        (fun m -> send (TacticsMsg(TacticsMsg.SetInstruction(fun i -> { i with Movement = m }))))
                    choiceDescription (Localization.resolve (TacticsText.movementDescription instructions.Movement) [])
                    for instruction in TacticalInstructions.all do
                        instructionDial instruction instructions send ] ]

    let private setPieceSection (instructions: TacticalInstructions) (send: Msg -> unit) : Element =
        let choice (title: TranslationKey) all textOf current (set: _ -> TacticalInstructions -> TacticalInstructions) =
            vstack
                [ widthFill; gap 8f ]
                [ label (Palette.bodyBold 13f Palette.textMain) (Localization.resolve title []) [ paddingTop 4f ]
                  choiceGrid
                      [ for routine in all -> routine, Localization.resolve (fst (textOf routine)) [] ]
                      current
                      (fun routine -> send (TacticsMsg(TacticsMsg.SetInstruction(set routine))))
                  label
                      (Palette.body 11f Palette.textDim)
                      (Localization.resolve (snd (textOf current)) [])
                      [ textWrap true ] ]

        Card.create
            [ widthFill ]
            [ vstack
                  [ gap 10f; padding 14f; widthFill ]
                  [ choice
                        TranslationKey.TacticsSetPieceAttack
                        AttackingRoutine.all
                        TacticsText.attackingRoutine
                        instructions.SetPieceAttack
                        (fun routine i -> { i with SetPieceAttack = routine })
                    choice
                        TranslationKey.TacticsSetPieceDefence
                        DefendingRoutine.all
                        TacticsText.defendingRoutine
                        instructions.SetPieceDefence
                        (fun routine i -> { i with SetPieceDefence = routine }) ] ]

    /// The opponents a manager can expect: the eleven on the rival's team sheet, or its best players when it has none.
    let private likelyRivals (gs: GameState) : Player list =
        GameState.getUserNextFixture gs
        |> Option.map (fun (_, fixture) ->
            let rivalId =
                if fixture.HomeClubId = gs.UserClubId then
                    fixture.AwayClubId
                else
                    fixture.HomeClubId

            let listed =
                GameState.getLineup rivalId gs
                |> Option.map (fun lineup -> lineup.Slots |> List.choose _.PlayerId |> List.choose gs.Players.TryFind)
                |> Option.defaultValue []

            if listed.IsEmpty then
                GameState.getSquad rivalId gs
                |> List.sortByDescending _.CurrentSkill
                |> List.truncate 11
            else
                listed)
        |> Option.defaultValue []
        |> List.sortBy (fun p -> PlayerPresenter.positionSortKey p.Position)

    let private oppositionSection (gs: GameState) (instructions: TacticalInstructions) (send: Msg -> unit) : Element =
        let row (player: Player) =
            let current = TacticalInstructions.orderAbout player.Id instructions.Opposition

            vstack
                [ widthFill; gap 4f; paddingBottom 4f ]
                [ hstack
                      [ widthFill; gap 6f; align Align.Center ]
                      [ positionBadge player.Position
                        label (Palette.bodyBold 12f Palette.textMain) player.Name [ flex 1f; textMaxLines 1 ] ]
                  hstack
                      [ widthFill; gap 6f ]
                      [ for order in OppositionOrder.all ->
                            let active = current = Some order

                            choiceChip
                                (Localization.resolve (TacticsText.oppositionOrder (Some order)) [])
                                active
                                (fun () ->
                                    let next = if active then None else Some order

                                    send (
                                        TacticsMsg(
                                            TacticsMsg.SetInstruction(fun i ->
                                                { i with
                                                    Opposition =
                                                        TacticalInstructions.withOrder player.Id next i.Opposition })
                                        )
                                    )) ] ]

        let note (key: TranslationKey) =
            label (Palette.body 11f Palette.textDim) (Localization.resolve key []) [ textWrap true ]

        Card.create
            [ widthFill ]
            [ sectionHeader IconKind.Shield Palette.accent (Localization.resolve TranslationKey.TacticsOpposition [])
              vstack
                  [ gap 6f; padding 14f; paddingTop 6f; widthFill ]
                  [ match likelyRivals gs with
                    | [] -> note TranslationKey.TacticsOppositionNone
                    | rivals ->
                        note TranslationKey.TacticsOppositionHint

                        for player in rivals do
                            row player ] ]

    // ── Centre: slot picker ───────────────────────────────────────────

    let private candidateRow (lineup: Lineup option) (slot: LineupSlot) (player: Player) (send: Msg -> unit) : Element =
        let isCurrent = slot.PlayerId = Some player.Id
        let stars = (starsOf player slot.Role).ToString("0.0")

        let text =
            Localization.resolve
                TranslationKey.PlayerChoice
                [ "name", player.Name
                  "position", string player.Position
                  "stars", stars
                  "fitness", string player.Fitness.MatchFitness ]

        hstack
            [ widthFill
              height 30f
              paddingHorizontal 8f
              cornerRadius 6f
              align Align.Center
              background (
                  fill (
                      if isCurrent then
                          Palette.accent.WithOpacity 0.16f
                      else
                          Color.Transparent
                  )
              )
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> placeInto lineup send slot.Index player.Id) ]
            [ label
                  (if isCurrent then
                       Palette.bodyBold 11f Palette.accent
                   else
                       Palette.body 11f Palette.textMain)
                  text
                  [ textMaxLines 1 ] ]

    let private slotPicker
        (gs: GameState)
        (lineup: Lineup option)
        (selectedSlot: int option)
        (send: Msg -> unit)
        : Element =
        let help = Localization.resolve TranslationKey.SelectLineupSlot []

        let selected =
            lineup
            |> Option.bind (fun l ->
                selectedSlot
                |> Option.bind (fun index -> l.Slots |> List.tryFind (fun slot -> slot.Index = index)))

        let controls =
            match selected with
            | None -> []
            | Some slot ->
                let candidates =
                    GameState.getUserSquad gs
                    |> List.filter (fun player -> player.Status = Available)
                    |> List.sortBy (fun player -> -(starsOf player slot.Role), -player.Fitness.MatchFitness, player.Id)

                [ label
                      (Palette.bodyBold 12f Palette.accent)
                      (Localization.resolve TranslationKey.ChooseForSlot [ "role", string slot.Role ])
                      []
                  ScrollContainer.create
                      [ widthFill; height 180f ]
                      [ vstack
                            [ widthFill; gap 2f ]
                            [ for player in candidates -> candidateRow lineup slot player send ] ]
                  hstack
                      [ widthFill; justify Justify.End ]
                      [ Button.ghost
                            (Localization.resolve TranslationKey.Cancel [])
                            [ onClick (fun () -> send (TacticsMsg(TacticsMsg.SelectSlot None))) ] ] ]

        vstack
            [ widthFill; gap 6f; padding 12f ]
            ([ label (Palette.body 12f Palette.textSub) help [ textWrap true ] ] @ controls)

    // ── Top strip: familiarity, next match, undo, quick pick ──────────

    let private topStrip (gs: GameState) (formation: Formation) (history: Lineup list) (send: Msg -> unit) : Element =
        let familiarity =
            gs.Clubs
            |> Map.tryFind gs.UserClubId
            |> Option.map (fun club ->
                club.CoordinationMemory.TacticalFamiliarity
                |> Map.tryFind (string formation)
                |> Option.defaultValue 0.5)
            |> Option.defaultValue 0.5

        let familiarityColor =
            if familiarity >= 0.8 then Palette.success
            elif familiarity >= 0.6 then Palette.accent
            else Palette.warning

        let familiarityLabel =
            Localization.resolve TranslationKey.TacticsFamiliarity [ "formation", Formatters.formationLabel formation ]

        let nextLine =
            nextMatchText gs
            + "\n"
            + Localization.resolve TranslationKey.ChangesNextMatch []

        hstack
            [ widthFill
              paddingHorizontal 16f
              paddingVertical 10f
              gap 16f
              align Align.Center
              background (fill Palette.bgSidebar)
              border (stroke Palette.border) ]
            [ hstack
                  [ gap 10f; align Align.Center; shrink 0f ]
                  [ label (Palette.body 14f Palette.textSub) familiarityLabel []
                    Ui.progressBar (float32 familiarity * 100f) 100f familiarityColor [ width 160f; height 8f ]
                    label (Palette.bodyBold 11f familiarityColor) (sprintf "%d%%" (int (familiarity * 100.0))) [] ]
              label (Palette.body 11f Palette.textDim) nextLine [ flex 1f; textWrap true; textAlign TextAlign.Center ]
              hstack
                  [ gap 8f; align Align.Center; shrink 0f ]
                  [ Button.create
                        ButtonVariant.Secondary
                        (Ui.buttonIcon (Some IconKind.ArrowBackUp))
                        (Localization.resolve TranslationKey.UndoLineup [])
                        (if history.IsEmpty then
                             [ disabledBecause "" ]
                         else
                             [ onClick (fun () -> send (TacticsMsg TacticsMsg.UndoTactics)) ])
                    Button.create
                        ButtonVariant.Primary
                        (Ui.buttonIcon (Some IconKind.ArrowsExchange))
                        (Localization.resolve TranslationKey.SuggestLineup [])
                        [ onClick (fun () -> send (TacticsMsg TacticsMsg.QuickPick)) ] ] ]

    // ── Right column: selection ───────────────────────────────────────

    let private adviceOf (gs: GameState) : (string * string) option =
        match GameState.getLineup gs.UserClubId gs with
        | None -> None
        | Some lineup ->
            let squad = GameState.getSquad gs.UserClubId gs

            let starters =
                lineup.Slots
                |> List.choose (fun s -> s.PlayerId |> Option.map (fun pid -> pid, s.Role))

            let startersSet = starters |> List.map fst |> Set.ofList

            starters
            |> List.choose (fun (pid, role) ->
                gs.Players
                |> Map.tryFind pid
                |> Option.map (fun p ->
                    let mine = starsOf p role

                    let best =
                        squad
                        |> List.filter (fun q -> q.Status = Available && not (startersSet.Contains q.Id))
                        |> List.sortByDescending (fun q -> starsOf q role)
                        |> List.tryHead
                        |> Option.map (fun q -> q, starsOf q role)

                    mine, role, p, best))
            |> List.choose (fun (mine, role, p, best) ->
                match best with
                | Some(q, theirs) when theirs - mine >= 1.0 -> Some(mine, role, p, (q, theirs))
                | _ -> None)
            |> List.sortByDescending (fun (_, _, _, (_, theirs)) -> theirs)
            |> List.tryHead
            |> Option.map (fun (mine, role, p, (q, theirs)) ->
                let weak =
                    Localization.resolve
                        TranslationKey.TacticsAdviceWeak
                        [ "name", lastName p.Name; "role", string role; "stars", mine.ToString("0.0") ]

                let tryText =
                    Localization.resolve
                        TranslationKey.TacticsAdviceTry
                        [ "name", lastName q.Name; "stars", theirs.ToString("0.0") ]

                weak, tryText)

    /// One row of the selection list. Starters and bench players are both drag sources: dragging one onto a
    /// pitch node puts him in that slot, as the original row did.
    let private selectionRow (gs: GameState) (player: Player) (slotRole: Position option) : Element =
        let fitnessColor = fitnessColorOf player.Fitness.MatchFitness
        let suitabilityPosition = slotRole |> Option.defaultValue player.Position
        let stars = starsOf player suitabilityPosition
        let kit = kitFor gs player

        hstack
            [ widthFill
              height 40f
              paddingHorizontal 10f
              gap 8f
              align Align.Center
              borderBottom (stroke Palette.border)
              cursor Fenix.Platform.Cursor.Hand
              draggable (box player.Id)
              dragPreview (
                  Ui.shirtWithOutline
                      (Palette.color kit.Primary)
                      (Palette.color kit.Secondary)
                      kit.Pattern
                      (string (jerseyNumber player.Position))
                      Palette.bgMain
                      1.5f
                      46f
              ) ]
            [ positionBadge player.Position
              vstack
                  [ flex 1f; gap 1f ]
                  [ label (Palette.bodyBold 11f Palette.textMain) player.Name [ textMaxLines 1 ]
                    label (Palette.body 9f Palette.textMuted) (Formatters.ability player.CurrentSkill) [] ]
              Ui.stars (int (round stars))
              hstack
                  [ gap 4f; align Align.Center; shrink 0f ]
                  [ hstack [ width 5f; height 5f; cornerRadius 2.5f; background (fill fitnessColor) ] []
                    label (Palette.bodyBold 9f fitnessColor) $"{player.Fitness.MatchFitness}%%" [] ] ]

    let private selectionPanel
        (gs: GameState)
        (lineup: Lineup option)
        (starterIds: Set<PlayerId>)
        (benchPlayers: Player list)
        : Element =
        let starters = starterIds |> Set.toList |> List.choose gs.Players.TryFind

        let slotRoleOf =
            lineup
            |> Option.map (fun lu ->
                lu.Slots
                |> List.choose (fun s -> s.PlayerId |> Option.map (fun pid -> pid, s.Role))
                |> Map.ofList)
            |> Option.defaultValue Map.empty

        let advice =
            match adviceOf gs with
            | None -> []
            | Some(weak, tryText) ->
                [ vstack
                      [ widthFill; padding 8f ]
                      [ vstack
                            [ widthFill
                              gap 2f
                              padding 10f
                              cornerRadius 8f
                              background (fill (Palette.accentAlt.WithOpacity 0.08f))
                              border (stroke (Palette.accentAlt.WithOpacity 0.35f)) ]
                            [ label (Palette.bodyBold 10f Palette.textMain) weak [ textWrap true ]
                              label (Palette.bodyBold 10f Palette.accentAlt) tryText [ textWrap true ] ] ] ]

        let columnHeader (key: TranslationKey) =
            label (Palette.bodyBold 8f Palette.textMuted) ((Localization.resolve key []).ToUpperInvariant()) []

        Card.create
            [ width 280f; shrink 0f; heightFill ]
            ([ hstack
                   [ widthFill
                     gap 10f
                     paddingLeft 16f
                     paddingRight 16f
                     paddingTop 16f
                     paddingBottom 8f
                     align Align.Center ]
                   [ UiIcons.draw IconKind.UsersGroup 18f Palette.accent
                     Label.title
                         (Localization.resolve TranslationKey.TacticsSelection [])
                         ([ fontSize 16f; foreground Palette.textMain ] @ [ textMaxLines 1 ])
                     Badge.count (starterIds.Count + benchPlayers.Length) [] ] ]
             @ advice
             @ [ hstack
                     [ widthFill
                       paddingHorizontal 10f
                       paddingVertical 6f
                       gap 8f
                       align Align.Center
                       borderBottom (stroke Palette.border) ]
                     [ hstack [ width 36f; shrink 0f ] [ columnHeader TranslationKey.ColPosition ]
                       hstack [ flex 1f ] [ columnHeader TranslationKey.ColPlayer ]
                       hstack
                           [ width 64f; shrink 0f; justify Justify.Center ]
                           [ columnHeader TranslationKey.ColSuitability ]
                       hstack [ width 40f; shrink 0f; justify Justify.End ] [ columnHeader TranslationKey.ColFitness ] ]
                 ScrollContainer.create
                     [ widthFill; flex 1f ]
                     [ vstack
                           [ widthFill ]
                           ([ for player in starters -> selectionRow gs player (Map.tryFind player.Id slotRoleOf)
                              for player in benchPlayers -> selectionRow gs player None ]) ] ])

    // ── Bottom: substitutes ───────────────────────────────────────────

    let private substituteSlot (player: Player option) (index: int) : Element =
        let name, subText, color, background' =
            match player with
            | Some p ->
                let color = positionColorOf p.Position
                lastName p.Name, string p.Position, Palette.textMain, color.WithOpacity 0.14f
            | None -> $"S{index + 1}", "", Palette.textDim, Palette.bgMain.WithOpacity 0.3f

        let borderColor =
            match player with
            | Some p -> (positionColorOf p.Position).WithOpacity 0.4f
            | None -> Palette.border

        vstack
            [ width 100f
              height 48f
              shrink 0f
              gap 2f
              align Align.Center
              justify Justify.Center
              cornerRadius 6f
              background (fill background')
              border (stroke borderColor) ]
            ([ label (Palette.bodyBold 10.5f color) name [ textMaxLines 1 ] ]
             @ (if subText = "" then
                    []
                else
                    [ label (Palette.bodyBold 9f Palette.textSub) subText [] ]))

    let private substitutesBar (benchPlayers: Player list) : Element =
        hstack
            [ widthFill
              paddingHorizontal 16f
              paddingVertical 10f
              gap 6f
              align Align.Center
              background (fill Palette.bgSidebar)
              border (stroke Palette.border) ]
            ([ vstack
                   [ gap 2f; paddingRight 8f ]
                   [ label
                         (Palette.bodyBold 13f Palette.textMain)
                         ((Localization.resolve TranslationKey.Substitutes []).ToUpperInvariant())
                         []
                     label
                         (Palette.body 12f Palette.textMuted)
                         (Localization.resolve
                             TranslationKey.SubstitutesAvailable
                             [ "count", string benchPlayers.Length ])
                         [] ] ]
             @ [ for index in 0..9 -> substituteSlot (List.tryItem index benchPlayers) index ])

    // ── Page ──────────────────────────────────────────────────────────

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            let lineup = GameState.getLineup gs.UserClubId gs

            let formation =
                lineup |> Option.map _.Formation |> Option.defaultValue state.SelectedTactics

            let starterIds =
                lineup
                |> Option.map (fun l -> l.Slots |> List.choose _.PlayerId)
                |> Option.defaultValue []
                |> Set.ofList

            let benchPlayers =
                GameState.getSquad gs.UserClubId gs
                |> List.filter (fun p -> not (starterIds.Contains p.Id))
                |> List.sortBy (fun p -> PlayerPresenter.positionSortKey p.Position, p.CurrentSkill * -1)

            let currentInstructions =
                lineup
                |> Option.map _.Instructions
                |> Option.defaultValue TacticalInstructions.defaultInstructions

            // Clicks are ignored while the game is busy or advancing, as the original page disabled its grid.
            let interactive = not state.IsProcessing && state.AdvanceTarget.IsNone

            let send (msg: Msg) =
                if interactive then
                    dispatch msg

            vstack
                [ widthFill; heightFill ]
                [ topStrip gs formation state.Tactics.History send
                  hstack
                      [ widthFill; flex 1f; gap 0f ]
                      [ ScrollContainer.create
                            [ width 256f
                              shrink 0f
                              heightFill
                              background (fill Palette.bgSidebar)
                              border (stroke Palette.border) ]
                            [ vstack
                                  [ widthFill; gap 8f; padding 8f ]
                                  [ formationSection formation send
                                    playbookSection currentInstructions send
                                    instructionsSection lineup send
                                    setPieceSection currentInstructions send
                                    oppositionSection gs currentInstructions send ] ]
                        vstack
                            [ flex 1f; heightFill; gap 0f; padding 8f ]
                            [ slotPicker gs lineup state.Tactics.SelectedSlot send
                              vstack
                                  [ flex 1f
                                    heightFill
                                    widthFill
                                    cornerRadius 12f
                                    overflow Overflow.Hidden
                                    background (fill Palette.bgSubtle)
                                    border (stroke Palette.border) ]
                                  [ pitch gs formation lineup state.Tactics.SelectedSlot send ] ]
                        selectionPanel gs lineup starterIds benchPlayers ]
                  substitutesBar benchPlayers ]
        | _ -> vstack [ widthFill; heightFill ] []
