namespace FootballEngine.Views

open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open FootballEngine
open FootballEngine.AppTypes
open FootballEngine.AppMsgs
open FootballEngine.Domain
open FootballEngine.Views.Ui
open Fenix.Icons

module ScoutingView =

    let private tr key = Localization.resolve key []

    /// The engine words evidence as keys; the client turns each key into its localised sentence.
    let private evidenceText (key: string) : string =
        match key with
        | "form:rising" -> tr TranslationKey.ScoutingEvidenceFormRising
        | "form:falling" -> tr TranslationKey.ScoutingEvidenceFormFalling
        | "form:steady" -> tr TranslationKey.ScoutingEvidenceFormSteady
        | "age:young" -> tr TranslationKey.ScoutingEvidenceAgeYoung
        | "age:prime" -> tr TranslationKey.ScoutingEvidenceAgePrime
        | "age:veteran" -> tr TranslationKey.ScoutingEvidenceAgeVeteran
        | "fit:on-target" -> tr TranslationKey.ScoutingEvidenceFitOn
        | "fit:off-target" -> tr TranslationKey.ScoutingEvidenceFitOff
        | "This academy produces above-average talent." -> tr TranslationKey.ScoutingEvidenceAcademyAbove
        | "This academy produces below-average talent." -> tr TranslationKey.ScoutingEvidenceAcademyBelow
        | other -> other

    let private reportLines (knowledge: PlayerKnowledge) : Element list =
        let low, high = knowledge.CurrentSkillRange
        let potentialLow, potentialHigh = knowledge.PotentialRange
        let wageLow, wageHigh = knowledge.WageRange
        let confidence = $"{int (knowledge.Confidence * 100.0)}%%"

        [ label
              (Palette.bodyBold 12f Palette.textMain)
              (Localization.resolve
                  TranslationKey.ScoutingRanges
                  [ "low", string low
                    "high", string high
                    "potentialLow", string potentialLow
                    "potentialHigh", string potentialHigh
                    "confidence", confidence ])
              []
          Ui.body
              11f
              Palette.textSub
              (Localization.resolve
                  TranslationKey.ScoutingMarketWage
                  [ "low", Formatters.money wageLow; "high", Formatters.money wageHigh ])
              [] ]
        @ (knowledge.Evidence
           |> List.map (fun key -> Ui.body 11f Palette.textSub (evidenceText key) []))

    let private assignmentCard (row: ScoutingSlice.AssignmentRow) (gs: GameState) (dispatch: Msg -> unit) : Element =
        let playerEl =
            match row.Player with
            | Some player -> Ui.playerLink player.Name player.Id (Palette.bodyBold 13f Palette.textMain) dispatch []
            | None -> label (Palette.bodyBold 13f Palette.textMain) (tr TranslationKey.ScoutingTargetUnavailable) []

        let scoutName =
            gs.Staff
            |> Map.tryFind row.Assignment.Scout
            |> Option.map _.Name
            |> Option.defaultValue (tr TranslationKey.ScoutingScoutUnavailable)

        let reports: Element list =
            match row.Knowledge with
            | Some knowledge -> reportLines knowledge
            | None -> [ Ui.body 11f Palette.textSub (tr TranslationKey.ScoutingNoReportYet) [] ]

        Card.create
            [ widthFill; padding 14f; gap 5f ]
            ([ playerEl
               label (Palette.body 10f Palette.accent) (ScoutingSlice.status row) []
               hstack
                   [ gap 6f; align Align.Center ]
                   [ Ui.staffLink scoutName row.Assignment.Scout (Palette.bodyBold 11f Palette.accentAlt) dispatch []
                     Ui.body
                         11f
                         Palette.textMuted
                         $"· {Formatters.shortDate row.Assignment.Due} · {Formatters.money row.Assignment.Cost}"
                         [] ] ]
             @ reports)

    let private candidateRow (player: Player) (gs: GameState) (selected: bool) (dispatch: Msg -> unit) : Element =
        let clubName =
            Player.clubOf player
            |> Option.bind (fun clubId -> gs.Clubs |> Map.tryFind clubId)
            |> Option.map _.Name
            |> Option.defaultValue (tr TranslationKey.ScoutingFreeAgent)

        hstack
            [ widthFill
              paddingLeft 10f
              paddingRight 18f
              paddingVertical 7f
              gap 10f
              align Align.Center
              background (fill (if selected then Palette.bgCardHover else Color.Transparent))
              borderBottom (stroke Palette.border)
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> dispatch (TransferMsg(SelectScoutingPlayer(Some player.Id)))) ]
            [ hstack
                  [ width 3f
                    height 24f
                    cornerRadius 2f
                    shrink 0f
                    background (fill (if selected then Palette.accent else Color.Transparent)) ]
                  []
              hstack [ width 54f; shrink 0f; align Align.Center ] [ Ui.positionBadge player.Position ]
              label
                  (if selected then
                       Palette.bodyBold 12.5f Palette.accent
                   else
                       Palette.bodyBold 12.5f Palette.textMain)
                  player.Name
                  [ flex 1f; textMaxLines 1 ]
              label (Palette.body 11.5f Palette.textSub) clubName [ width 180f; shrink 0f; textMaxLines 1 ]
              label
                  (Palette.body 11.5f Palette.textMuted)
                  (Formatters.years (Player.age gs.CurrentDate player))
                  [ width 60f; shrink 0f; textAlign TextAlign.Right ] ]

    let private createPanel (transfer: TransferState) (gs: GameState) (dispatch: Msg -> unit) : Element =
        let staff =
            GameState.getStaff gs.UserClubId gs
            |> List.filter (fun staffMember -> staffMember.Role = Scout || staffMember.Role = RecruitmentAnalyst)
            |> List.sortByDescending (fun staffMember -> staffMember.Knowledge.JudgingPlayerAbility)

        let candidates =
            gs.Players
            |> Map.toList
            |> List.map snd
            |> List.filter (fun player -> Player.clubOf player <> Some gs.UserClubId)
            |> List.sortBy _.Name
            |> List.truncate 24

        Card.create
            [ widthFill; padding 14f; gap 8f ]
            [ Label.title (tr TranslationKey.ScoutingNewAssignment) [ fontSize 16f; foreground Palette.textMain ]
              Ui.body 11f Palette.textMuted (tr TranslationKey.ScoutingNewAssignmentHint) [ textWrap true ]
              Card.create
                  [ widthFill; height 196f; overflow Overflow.Hidden ]
                  [ ScrollContainer.create
                        [ widthFill; heightFill ]
                        [ vstack
                              [ widthFill ]
                              [ for player in candidates ->
                                    candidateRow player gs (transfer.ScoutingPlayerId = Some player.Id) dispatch ] ] ]
              if staff.IsEmpty then
                  EmptyState.create
                      (UiIcons.glyph IconKind.Tie)
                      (tr TranslationKey.ScoutingNoScout)
                      (tr TranslationKey.ScoutingNoScoutHint)
                      []
              else
                  hstack
                      [ gap 6f; wrap Wrap ]
                      [ for staffMember in staff ->
                            Button.toggle
                                (transfer.ScoutingScoutId = Some staffMember.Id)
                                $"{staffMember.Name} · {staffMember.Knowledge.JudgingPlayerAbility}"
                                [ onClick (fun () -> dispatch (TransferMsg(SelectScoutingScout(Some staffMember.Id)))) ] ]
              hstack
                  [ gap 6f; align Align.Center ]
                  [ TextInput.create
                        transfer.ScoutingCostText
                        (tr TranslationKey.ScoutingCostPlaceholder)
                        [ flex 1f; height 40f ]
                        (fun value -> dispatch (TransferMsg(SetScoutingCost value)))
                    TextInput.create
                        transfer.ScoutingDaysText
                        (tr TranslationKey.ScoutingDaysPlaceholder)
                        [ flex 1f; height 40f ]
                        (fun value -> dispatch (TransferMsg(SetScoutingDays value)))
                    Button.primary
                        (tr TranslationKey.ScoutingCreateAssignment)
                        [ onClick (fun () -> dispatch (TransferMsg CreateScoutingAssignment)) ] ] ]

    let private shortlistRow (player: Player) (gs: GameState) (dispatch: Msg -> unit) : Element =
        let confidenceText =
            gs.Market.Knowledge
            |> Map.tryFind player.Id
            |> Option.map (fun knowledge ->
                Localization.resolve
                    TranslationKey.ScoutingConfidence
                    [ "confidence", string (int (knowledge.Confidence * 100.0)) ])
            |> Option.defaultValue (tr TranslationKey.ScoutingNoReport)

        hstack
            [ widthFill
              paddingVertical 7f
              gap 10f
              align Align.Center
              borderBottom (stroke Palette.border) ]
            [ vstack
                  [ gap 3f; flex 1f ]
                  [ Ui.playerLink player.Name player.Id (Palette.bodyBold 12.5f Palette.textMain) dispatch []
                    label (Palette.body 10f Palette.textMuted) confidenceText [] ]
              Button.secondary
                  (tr TranslationKey.ScoutingMakeOffer)
                  [ onClick (fun () -> dispatch (TransferMsg(OpenScoutingOffer player.Id))) ]
              Button.secondary
                  (tr TranslationKey.ScoutingRemove)
                  [ onClick (fun () -> dispatch (TransferMsg(TransferMsg.ToggleShortlist player.Id))) ] ]

    let private shortlistPanel (gs: GameState) (dispatch: Msg -> unit) : Element =
        let players =
            ScoutingSlice.shortlist gs
            |> List.choose (fun playerId -> gs.Players |> Map.tryFind playerId)

        let body: Element list =
            if players.IsEmpty then
                [ EmptyState.create
                      (UiIcons.glyph IconKind.Star)
                      (tr TranslationKey.ScoutingShortlistEmpty)
                      (tr TranslationKey.ScoutingShortlistEmptyHint)
                      [] ]
            else
                players |> List.map (fun player -> shortlistRow player gs dispatch)

        Card.create
            [ widthFill; padding 14f; gap 6f ]
            (Label.title (tr TranslationKey.ScoutingShortlist) [ fontSize 16f; foreground Palette.textMain ]
             :: body)

    let private scoutingContent (state: State) (gs: GameState) (dispatch: Msg -> unit) : Element =
        let assignments = ScoutingSlice.assignmentRows gs

        let assignmentBody: Element list =
            if assignments.IsEmpty then
                [ Card.create
                      [ widthFill ]
                      [ EmptyState.create
                            (UiIcons.glyph IconKind.Binoculars)
                            (tr TranslationKey.ScoutingNoAssignments)
                            (tr TranslationKey.ScoutingNoAssignmentsHint)
                            [] ] ]
            else
                assignments |> List.map (fun row -> assignmentCard row gs dispatch)

        Ui.scrollPage
            [ hstack
                  [ widthFill; justify Justify.Center; align Align.Start ]
                  [ vstack
                        [ widthFill; maxWidth 980f; gap 14f ]
                        ([ PageHeader.create (tr TranslationKey.Scouting) None [] []
                           createPanel state.Transfer gs dispatch
                           shortlistPanel gs dispatch
                           Label.title
                               (tr TranslationKey.ScoutingAssignmentsTitle)
                               [ fontSize 16f; foreground Palette.textMain ] ]
                         @ assignmentBody) ] ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) -> scoutingContent state gs dispatch
        | _ -> vstack [] []
