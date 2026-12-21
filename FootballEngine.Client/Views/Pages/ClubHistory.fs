namespace FootballEngine.Views

open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open Fenix.Icons
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Views.Ui

/// The user's time at his club, as the board page shows it: what the club was the day he arrived against what it is
/// now, the season-by-season curve, the moments, records and legends, and his legacy at every club before.
module ClubHistoryView =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    /// Then and now of one measure, coloured by whether it went up.
    let private compare (title: string) (before: string) (after: string) (better: bool option) : Element =
        let color =
            match better with
            | Some true -> Palette.success
            | Some false -> Palette.danger
            | None -> Palette.textMain

        Card.create
            [ flex 1f; padding 18f; gap 8f ]
            [ Label.overline title [ textColor _.Dim ]
              label (Palette.display 22f color) after [ textMaxLines 1 ]
              label
                  (Palette.body 13f Palette.textMuted)
                  (es' $"al llegar: {before}" $"on arrival: {before}")
                  [ textMaxLines 1 ] ]

    let private direction (before: int) (after: int) =
        if after > before then Some true
        elif after < before then Some false
        else None

    let private chart (title: string) (invert: bool) (format: float -> string) (points: (int * float option) list) =
        let style =
            { LineChartStyle.Default with
                Invert = invert
                Labels = points |> List.map (fun (season, _) -> string season)
                FormatValue = format }

        Panel.create
            title
            [ padding 22f ]
            [ (LineChart.createWith
                  style
                  [ { Name = title
                      Values = points |> List.map snd
                      Color = Some Palette.accent } ]
                  [ widthFill; height 180f ]) ]

    let private momentRow (gs: GameState) (m: Moment) : Element =
        let color =
            match m.Kind with
            | MomentKind.Relegated _ -> Palette.danger
            | MomentKind.Promoted _
            | MomentKind.Trophy _ -> Palette.success
            | MomentKind.Stayed _
            | MomentKind.LegendNamed _ -> Palette.accent
            | _ -> Palette.textSub

        hstack
            [ widthFill; gap 12f; align Align.Center ]
            [ label (Palette.bodyBold 13f Palette.textDim) (string m.Season) [ width 48f ]
              hstack [ width 8f; height 8f; cornerRadius 4f; background (fill color) ] []
              label (Palette.body 14f Palette.textMain) (ProjectText.momentTitle gs m) [ flex 1f ]
              label (Palette.body 12f Palette.textMuted) (Formatters.shortDate m.Date) [] ]

    let private recordLines (gs: GameState) (r: ClubRecords) : Element =
        let line (title: string) (value: string) =
            hstack
                [ widthFill; gap 12f ]
                [ label (Palette.body 14f Palette.textSub) title [ flex 1f ]
                  label (Palette.bodyBold 14f Palette.textMain) value [] ]

        let none = "—"

        vstack
            [ widthFill; gap 8f ]
            [ line
                  (es' "Mejor público" "Best crowd")
                  (if r.BestAttendance > 0 then
                       Formatters.thousands r.BestAttendance
                   else
                       none)
              line
                  (es' "Goleada más amplia" "Biggest win")
                  (match r.BiggestWin with
                   | Some(opponent, f, a, _) -> $"{f}-{a} {Formatters.clubName gs opponent}"
                   | None -> none)
              line
                  (es' "Categoría más alta" "Highest division")
                  (r.HighestLevel |> Option.map ProjectText.levelName |> Option.defaultValue none)
              line
                  (es' "Mejor final" "Best finish")
                  (match r.BestFinish with
                   | Some(_, level, position, season) ->
                       es'
                           $"{position}.º en {ProjectText.levelName level} ({season})"
                           $"{position} in {ProjectText.levelName level} ({season})"
                   | None -> none)
              line (es' "Invicto más largo" "Longest unbeaten run") (string r.LongestUnbeaten) ]

    let private legendRow (dispatch: Msg -> unit) (legend: ClubLegend) : Element =
        let tags =
            [ if legend.Academy then
                  yield Badge.create Tone.Accent ((es' "CANTERA" "ACADEMY").ToUpperInvariant()) []
              if legend.Promotions > 0 then
                  yield
                      Badge.create
                          Tone.Success
                          ((es' $"{legend.Promotions} ASC." $"{legend.Promotions} PROM.").ToUpperInvariant())
                          []
              if legend.Trophies > 0 then
                  yield
                      Badge.create
                          Tone.Warning
                          ((es' $"{legend.Trophies} TÍT." $"{legend.Trophies} TROPH.").ToUpperInvariant())
                          [] ]

        hstack
            [ widthFill; gap 12f; align Align.Center ]
            [ Ui.playerLink legend.Name legend.Player (Palette.bodyBold 14f Palette.textMain) dispatch [ flex 1f ]
              hstack [ gap 6f ] tags
              label
                  (Palette.body 13f Palette.textMuted)
                  (es'
                      $"{legend.Seasons} temp. · {legend.Appearances} PJ · {legend.Goals} goles"
                      $"{legend.Seasons} seas. · {legend.Appearances} apps · {legend.Goals} goals")
                  [] ]

    let private legacyRow (s: ProjectSummary) : Element =
        let level (l: int option) =
            l |> Option.map ProjectText.levelName |> Option.defaultValue "—"

        let trophies =
            if s.Trophies.IsEmpty then
                ""
            else
                " · " + String.concat ", " s.Trophies

        vstack
            [ widthFill; gap 4f ]
            [ hstack
                  [ widthFill; gap 12f ]
                  [ label (Palette.bodyBold 15f Palette.textMain) s.ClubName [ flex 1f ]
                    label (Palette.body 13f Palette.textMuted) $"{s.From}–{s.Until}" [] ]
              Label.muted
                  (es'
                      $"De {level s.StartLevel} a {level s.BestLevel} · reputación {s.StartReputation} → {s.EndReputation} · {s.Promotions} ascensos{trophies}"
                      $"From {level s.StartLevel} to {level s.BestLevel} · reputation {s.StartReputation} → {s.EndReputation} · {s.Promotions} promotions{trophies}")
                  []
              if s.OffersDeclined > 0 then
                  Label.muted
                      (es'
                          $"Rechazó {s.OffersDeclined} ofertas para quedarse."
                          $"Turned down {s.OffersDeclined} offers to stay.")
                      [] ]

    let private body (dispatch: Msg -> unit) (gs: GameState) (project: ClubProject) : Element list =
        let o = project.Origin

        // Today's standing, not the last closed season: the cards read the club as it is now.
        let now =
            let crowd =
                if project.SeasonHomeMatches = 0 then
                    (Chronicle.latest project).AverageAttendance
                else
                    int (project.SeasonCrowd / int64 project.SeasonHomeMatches)

            FootballEngine.World.Pulse.ProjectStories.snapshot gs project.Club crowd

        let seasons = o :: List.rev project.Chapters

        let rankBetter =
            match o.OverallRank, now.OverallRank with
            | Some before, Some after -> direction after before
            | _ -> None

        [ hstack
              [ widthFill; gap 12f ]
              [ compare (es' "Posición" "Standing") (ProjectText.standing o) (ProjectText.standing now) rankBetter
                compare
                    (es' "Reputación" "Reputation")
                    (string o.Reputation)
                    (string now.Reputation)
                    (direction o.Reputation now.Reputation)
                compare
                    (es' "Público medio" "Average crowd")
                    (Formatters.thousands o.AverageAttendance)
                    (Formatters.thousands now.AverageAttendance)
                    (direction o.AverageAttendance now.AverageAttendance)
                compare
                    (es' "Valor del plantel" "Squad value")
                    (Formatters.money o.SquadValue)
                    (Formatters.money now.SquadValue)
                    (direction
                        (int (Money.toDecimal o.SquadValue / 1000m))
                        (int (Money.toDecimal now.SquadValue / 1000m))) ]
          if project.Chapters.IsEmpty then
              Panel.create
                  (es' "La curva" "The curve")
                  [ padding 22f ]
                  [ (Label.muted
                        (es'
                            "La curva aparece al cerrar tu primera temporada completa."
                            "The curve appears once your first full season closes.")
                        []) ]
          else
              hstack
                  [ widthFill; gap 12f ]
                  [ chart
                        (es' "Puesto en el país (1 = el mejor)" "Rank in the country (1 = the best)")
                        true
                        (fun v -> string (int (System.Math.Round v)))
                        (seasons |> List.map (fun s -> s.Season, s.OverallRank |> Option.map float))
                    chart
                        (es' "Reputación" "Reputation")
                        false
                        (fun v -> string (int (System.Math.Round v)))
                        (seasons |> List.map (fun s -> s.Season, Some(float s.Reputation))) ]
          hstack
              [ widthFill; gap 12f; align Align.Start ]
              [ vstack
                    [ flex 1f; gap 12f ]
                    [ Panel.create
                          (es' "Momentos" "Moments")
                          [ padding 22f ]
                          [ vstack
                                [ widthFill; gap 10f ]
                                (project.Moments |> List.truncate 40 |> List.map (momentRow gs)) ] ]
                vstack
                    [ flex 1f; gap 12f ]
                    [ Panel.create (es' "Récords" "Records") [ padding 22f ] [ recordLines gs project.Records ]
                      Panel.create
                          (es' "Leyendas" "Legends")
                          [ padding 22f ]
                          [ if project.Legends.IsEmpty then
                                Label.muted
                                    (es'
                                        "Un jugador se vuelve leyenda con años en el club, ascensos o títulos ganados con vos."
                                        "A player becomes a legend with years at the club, or promotions or trophies won with you.")
                                    []
                            else
                                vstack
                                    [ widthFill; gap 10f ]
                                    (project.Legends
                                     |> List.sortBy (fun l -> -(l.Promotions * 100 + l.Trophies * 100 + l.Appearances))
                                     |> List.map (legendRow dispatch)) ] ] ] ]

    /// The user's legacy across clubs, also shown on his staff profile.
    let legacyPanel (gs: GameState) : Element option =
        match Chronicle.legacy gs.Season gs.Chronicle with
        | [] -> None
        | summaries ->
            Some(
                Panel.create
                    (es' $"Legado de {GameState.userManagerName gs}" $"{GameState.userManagerName gs}'s legacy")
                    [ padding 22f ]
                    [ (vstack [ widthFill; gap 14f ] (summaries |> List.map legacyRow)) ]
            )

    /// The club's journey since the user arrived, read on the board page beside its objectives and supporters: the
    /// bigger clubs sounding him out, then and now, the curve, moments, records and legends. Empty without a project
    /// at the club he runs.
    let sections (dispatch: Msg -> unit) (gs: GameState) : Element list =
        match gs.Chronicle.Project with
        | Some project when project.Club = gs.UserClubId ->
            let approaches =
                FootballEngine.World.Pulse.JobMarket.activeOffers gs.CurrentDate gs
                |> List.filter _.Approach

            [ if not approaches.IsEmpty then
                  Label.overline (es' "Te buscan" "They want you") [ foreground Palette.accent ]
                  vstack [ widthFill; gap 12f ] [ for offer in approaches -> JobsView.offerCard gs dispatch offer ]
              Label.overline
                  (es' $"El recorrido desde {project.Origin.Season}" $"The journey since {project.Origin.Season}")
                  [ textColor _.Dim; paddingTop 14f; paddingBottom 4f; paddingLeft 12f ]
              yield! body dispatch gs project ]
        | _ -> []
