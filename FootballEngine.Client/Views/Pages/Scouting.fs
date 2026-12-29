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
open FootballEngine.World.Supervisors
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

    let private candidateTracks =
        [ Dim.Px 54f; Dim.Fr 2f; Dim.Fr 1.6f; Dim.Fr 0.6f; Dim.Fr 1.2f ]

    let private clubNameOf (gs: GameState) (player: Player) : string =
        Player.clubOf player
        |> Option.bind (fun clubId -> gs.Clubs |> Map.tryFind clubId)
        |> Option.map _.Name
        |> Option.defaultValue (tr TranslationKey.ScoutingFreeAgent)

    let private candidateRow (sight: PlayerSight) (gs: GameState) (selected: bool) (dispatch: Msg -> unit) : Element =
        let player = sight.Player

        Ui.tableRow
            candidateTracks
            [ paddingHorizontal 10f
              background (fill (if selected then Palette.bgCardHover else Color.Transparent))
              cursor Fenix.Platform.Cursor.Hand
              onClick (fun () -> dispatch (TransferMsg(SelectScoutingPlayer(Some player.Id)))) ]
            [ hstack [] [ Ui.positionBadge player.Position ]
              hstack
                  [ gap 8f; align Align.Center ]
                  [ Ui.portrait gs player 30f
                    label
                        (Palette.bodyBold 13f (if selected then Palette.accent else Palette.textMain))
                        player.Name
                        [ textMaxLines 1; shrink 1f ] ]
              label (Palette.body 12f Palette.textSub) (clubNameOf gs player) [ textMaxLines 1 ]
              label (Palette.body 12f Palette.textMuted) (string (Player.age gs.CurrentDate player)) []
              label (Palette.body 12f Palette.textSub) (PlayerEye.range sight.Skill) [ textMaxLines 1 ] ]

    // A list longer than this is a search the user should narrow, not one to scroll.
    let private candidateLimit = 40

    /// Who can be scouted: what the search names or, with nothing typed, the shortlist and then the players who
    /// sound best. The player picked elsewhere always leads, so the desk opens on him.
    let private rankCandidates (query: string) (picked: PlayerId option) (gs: GameState) : PlayerSight list =
        let shortlist = ScoutingSlice.shortlist gs |> Set.ofList
        let read = PlayerEye.reader gs

        let matches (player: Player) =
            query = ""
            || player.Name.ToLowerInvariant().Contains query
            || (clubNameOf gs player).ToLowerInvariant().Contains query

        gs.Players.Values
        |> Seq.filter (fun player -> Player.clubOf player <> Some gs.UserClubId && matches player)
        |> Seq.map read
        |> Seq.sortByDescending (fun sight ->
            struct (picked = Some sight.Player.Id,
                    Set.contains sight.Player.Id shortlist,
                    PlayerSight.middle sight.Skill))
        |> Seq.truncate candidateLimit
        |> List.ofSeq

    // Ranking reads every player of the world, so it is done when the world or the search changes, not on each redraw.
    let mutable private ranked: (GameState * string * PlayerId option * PlayerSight list) option =
        None

    let private candidates (transfer: TransferState) (gs: GameState) : PlayerSight list =
        let query = transfer.ScoutingSearch.Trim().ToLowerInvariant()

        match ranked with
        | Some(world, search, picked, sights) when
            obj.ReferenceEquals(world, gs)
            && search = query
            && picked = transfer.ScoutingPlayerId
            ->
            sights
        | _ ->
            let sights = rankCandidates query transfer.ScoutingPlayerId gs
            ranked <- Some(gs, query, transfer.ScoutingPlayerId, sights)
            sights

    let private lengths = [ 7; 14; 28 ]

    let private createPanel (transfer: TransferState) (gs: GameState) (dispatch: Msg -> unit) : Element =
        let staff = ManagerCommands.scoutingStaff gs
        let rules = PlayerEye.scoutingRules ()

        let quote =
            transfer.ScoutingScoutId
            |> Option.bind (fun id -> staff |> List.tryFind (fun s -> s.Id = id))
            |> Option.map (fun scout ->
                Localization.resolve
                    TranslationKey.ScoutingQuote
                    [ "days", string transfer.ScoutingDays
                      "cost", Formatters.money (rules.DailyCost * decimal transfer.ScoutingDays)
                      "half",
                      string (
                          ScoutingSupervisor.halfWidth rules scout.Knowledge.JudgingPlayerAbility transfer.ScoutingDays
                      ) ])

        let ready = transfer.ScoutingPlayerId.IsSome && quote.IsSome

        let choice (title: TranslationKey) (buttons: Element list) : Element =
            vstack
                [ widthFill; gap 8f ]
                [ Label.overline (tr title) [ textColor _.Dim ]
                  hstack [ gap 8f; wrap Wrap ] buttons ]

        Card.create
            [ widthFill; padding 18f; gap 14f ]
            [ Label.title (tr TranslationKey.ScoutingNewAssignment) [ fontSize 16f; foreground Palette.textMain ]
              Ui.body 12f Palette.textMuted (tr TranslationKey.ScoutingNewAssignmentHint) [ textWrap true ]
              TextInput.create
                  transfer.ScoutingSearch
                  (tr TranslationKey.ScoutingSearchPlaceholder)
                  [ widthFill; height 38f ]
                  (fun value -> dispatch (TransferMsg(SetScoutingSearch value)))
              Card.create
                  [ widthFill; overflow Overflow.Hidden ]
                  [ ScrollContainer.create
                        [ widthFill; height 260f ]
                        [ vstack
                              [ widthFill ]
                              [ for sight in candidates transfer gs ->
                                    candidateRow sight gs (transfer.ScoutingPlayerId = Some sight.Player.Id) dispatch ] ] ]
              if staff.IsEmpty then
                  EmptyState.create
                      (UiIcons.glyph IconKind.Tie)
                      (tr TranslationKey.ScoutingNoScout)
                      (tr TranslationKey.ScoutingNoScoutHint)
                      []
              else
                  choice
                      TranslationKey.ScoutingScouts
                      [ for scout in staff ->
                            let judging =
                                Localization.resolve
                                    TranslationKey.ScoutingJudging
                                    [ "value", string scout.Knowledge.JudgingPlayerAbility ]

                            if ManagerCommands.isScoutFree gs scout.Id then
                                Button.toggle
                                    (transfer.ScoutingScoutId = Some scout.Id)
                                    $"{scout.Name} · {judging}"
                                    [ onClick (fun () -> dispatch (TransferMsg(SelectScoutingScout(Some scout.Id)))) ]
                            else
                                Button.secondary
                                    $"{scout.Name} · {tr TranslationKey.ScoutingBusy}"
                                    [ disabledBecause (tr TranslationKey.ScoutingBusy) ] ]

                  choice
                      TranslationKey.ScoutingLength
                      [ for days in lengths ->
                            Button.toggle
                                (transfer.ScoutingDays = days)
                                (Localization.resolve TranslationKey.ScoutingDays [ "days", string days ])
                                [ onClick (fun () -> dispatch (TransferMsg(SetScoutingDays days))) ] ]
              hstack
                  [ widthFill; gap 12f; align Align.Center ]
                  [ Ui.body 12.5f Palette.textSub (quote |> Option.defaultValue "") [ flex 1f; textWrap true ]
                    Button.primary
                        (tr TranslationKey.ScoutingCreateAssignment)
                        (if ready then
                             [ onClick (fun () -> dispatch (TransferMsg CreateScoutingAssignment)) ]
                         else
                             [ disabledBecause (tr TranslationKey.ScoutingNewAssignmentHint) ]) ] ]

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
            [ Ui.portrait gs player 34f
              vstack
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
            [ widthFill; padding 18f; gap 6f ]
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
            [ PageHeader.create (tr TranslationKey.Scouting) None [] []
              Ui.columns
                  460f
                  [ [ createPanel state.Transfer gs dispatch ]
                    [ shortlistPanel gs dispatch
                      Label.title
                          (tr TranslationKey.ScoutingAssignmentsTitle)
                          [ fontSize 16f; foreground Palette.textMain ]
                      yield! assignmentBody ] ] ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) -> scoutingContent state gs dispatch
        | _ -> vstack [] []
