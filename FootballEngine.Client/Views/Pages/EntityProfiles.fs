namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.Views.Ui
open FootballEngine.World.Supervisors
open Fenix.Icons

module EntityProfiles =

    let private tr (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private breadcrumb (items: (string * Route) list) (current: string) (dispatch: Msg -> unit) : Element =
        hstack
            [ widthFill; gap 6f; align Align.Center; paddingBottom 4f ]
            ([ for labelText, route in items do
                   Ui.entityLink labelText (Palette.bodyBold 11.5f Palette.accent) route dispatch []
                   Ui.label (Palette.body 11.5f Palette.textDim) "›" [] ]
             @ [ Ui.label (Palette.body 11.5f Palette.textMuted) current [ textMaxLines 1 ] ])

    let private attrBar (name: string) (value: int * int) (color: Color) : Element =
        hstack
            [ widthFill; gap 8f; align Align.Center; paddingVertical 3f ]
            [ Ui.label (Palette.body 12.5f Palette.textSub) name [ width 130f; shrink 0f; textMaxLines 1 ]
              Ui.rangeBar value 20 (if fst value >= 16 then Palette.accent else color) [ flex 1f; height 7f ]
              Ui.label
                  (Palette.bodyBold 12.5f Palette.textMain)
                  (PlayerEye.range value)
                  [ width 56f; shrink 0f; textAlign TextAlign.Right ] ]

    let private attrCard (title: string) (color: Color) (rows: (string * (int * int)) list) : Element =
        Card.create
            [ widthFill; padding 16f; gap 6f ]
            (Label.overline title ([ foreground color ] @ [ paddingBottom 4f ])
             :: (rows |> List.map (fun (k, v) -> attrBar k v color)))

    let private known (rows: (string * int) list) =
        rows |> List.map (fun (name, value) -> name, (value, value))

    let private squadTracks =
        [ Dim.Px 54f; Dim.Fr 2.4f; Dim.Fr 0.6f; Dim.Fr 1.2f; Dim.Fr 1.2f; Dim.Fr 0.9f ]

    let private competitionTypeLabel (compType: CompetitionType) =
        match compType with
        | NationalLeague(LeagueLevel level, _) -> tr $"Liga · Nivel {level + 1}" $"League · Tier {level + 1}"
        | NationalCup _ -> tr "Copa nacional" "National Cup"
        | InternationalCup _ -> tr "Copa internacional" "International Cup"
        | NationalTeamSeries _ -> tr "Eliminatorias / Serie" "International Series"
        | NationsCup _ -> tr "Copa de naciones" "Nations Cup"

    let private clubModelLabel (model: ClubModel) =
        match model with
        | YouthDeveloper -> tr "Cantera y desarrollo" "Youth Developer"
        | WinNow -> tr "Ganar ahora" "Win Now"
        | SmartValue -> tr "Valor inteligente" "Smart Value"
        | LocalCore -> tr "Base local" "Local Core"
        | Balanced -> tr "Equilibrado" "Balanced"

    let private philosophyLabel (phi: Philosophy) =
        match phi with
        | Philosophy.Possession -> tr "Posesión" "Possession"
        | Philosophy.Pressing -> tr "Presión" "Pressing"
        | Philosophy.Counter -> tr "Contraataque" "Counter"
        | Philosophy.Direct -> tr "Juego directo" "Direct"
        | Philosophy.Fortress -> tr "Fortaleza" "Fortress"
        | Philosophy.Fluid -> tr "Fluido" "Fluid"

    let private staffRoleLabel (role: StaffRole) =
        match role with
        | HeadCoach -> tr "Director Técnico" "Head Coach"
        | AssistantManager -> tr "Segundo Entrenador" "Assistant Manager"
        | FirstTeamCoach -> tr "Preparador" "First Team Coach"
        | GoalkeeperCoach -> tr "Entrenador de Arqueros" "Goalkeeper Coach"
        | FitnessCoach -> tr "Preparador Físico" "Fitness Coach"
        | HeadOfYouthDevelopment -> tr "Jefe de Cantera" "Head of Youth Dev"
        | Scout -> tr "Ojeador" "Scout"
        | Physio -> tr "Fisioterapeuta" "Physio"
        | SportsScientist -> tr "Científico Deportivo" "Sports Scientist"
        | PerformanceAnalyst -> tr "Analista de Rendimiento" "Performance Analyst"
        | RecruitmentAnalyst -> tr "Analista de Fichajes" "Recruitment Analyst"
        | LoanManager -> tr "Gestor de Cedidos" "Loan Manager"
        | TechnicalDirector -> tr "Director Deportivo" "Technical Director"

    let private badgeLabel (badge: CoachingBadge) =
        match badge with
        | NoneBadge -> tr "Sin licencia" "None"
        | NationalC -> "National C"
        | NationalB -> "National B"
        | NationalA -> "National A"
        | ProLicense -> "Pro License"
        | ContinentalPro -> "Continental Pro"

    // ── World Explorer ────────────────────────────────────────────────────────

    let worldView (gs: GameState) (dispatch: Msg -> unit) : Element =
        let leaguesOf (code: CountryCode) =
            gs.Competitions.Values
            |> Seq.filter (fun c ->
                c.Country = Some code
                && match c.Type with
                   | NationalLeague _ -> true
                   | _ -> false)
            |> Seq.length

        // The data names every country's leagues, but only those this career generated have something to visit.
        let inCareer, elsewhere =
            gs.Countries.Values
            |> List.ofSeq
            |> List.sortBy (fun cd -> Formatters.countryName cd.Country.Name)
            |> List.partition (fun cd -> leaguesOf cd.Country.Code > 0)

        let internationalComps =
            gs.Competitions
            |> Map.toList
            |> List.map snd
            |> List.filter (fun c -> c.Country.IsNone)
            |> List.sortBy _.Name

        let recentTransfers =
            gs.Market.Completed |> List.sortByDescending _.Date |> List.truncate 14

        Ui.scrollPage
            [ PageHeader.create
                  (tr "Explorador del Mundo" "World Explorer")
                  (Some(
                      tr
                          $"Temporada {gs.Season} · {gs.Countries.Count} países · {gs.Competitions.Count} competiciones · {gs.Clubs.Count} clubes"
                          $"Season {gs.Season} · {gs.Countries.Count} countries · {gs.Competitions.Count} competitions · {gs.Clubs.Count} clubs"
                  ))
                  []
                  []
              Ui.cards
                  170f
                  [ Stat.tile
                        { Stat.spec (tr "Países" "Countries") (string gs.Countries.Count) with
                            Tone = Tone.Accent
                            ValueSize = Some 20f }
                        []
                    Stat.tile
                        { Stat.spec (tr "Competiciones" "Competitions") (string gs.Competitions.Count) with
                            Tone = Tone.Info
                            ValueSize = Some 20f }
                        []
                    Stat.tile
                        { Stat.spec (tr "Clubes" "Clubs") (string gs.Clubs.Count) with
                            Tone = Tone.Success
                            ValueSize = Some 20f }
                        []
                    Stat.tile
                        { Stat.spec (tr "Jugadores" "Players") (string gs.Players.Count) with
                            Tone = Tone.Warning
                            ValueSize = Some 20f }
                        []
                    Stat.tile
                        { Stat.spec "Staff" (string gs.Staff.Count) with
                            Tone = Tone.Neutral
                            ValueSize = Some 20f }
                        [] ]
              Ui.columns
                  440f
                  [ [ Card.create
                          [ widthFill; padding 16f; gap 10f ]
                          [ Label.overline
                                (tr "Países de esta partida" "Countries in this career")
                                [ foreground Palette.accentAlt ]
                            Ui.cards
                                200f
                                [ for cd in inCareer do
                                      let code = cd.Country.Code

                                      let clubCount =
                                          gs.Clubs.Values |> Seq.filter (fun c -> c.Nationality = code) |> Seq.length

                                      let leagueCount = leaguesOf code

                                      Card.create
                                          [ widthFill; padding 12f; gap 4f ]
                                          [ hstack
                                                [ gap 6f; align Align.Center ]
                                                [ Badge.create Tone.Accent (code.ToUpperInvariant()) []
                                                  Ui.countryLink
                                                      (Formatters.countryName cd.Country.Name)
                                                      code
                                                      (Palette.bodyBold 13f Palette.textMain)
                                                      dispatch
                                                      [ flex 1f ] ]
                                            Ui.label
                                                (Palette.body 11.5f Palette.textMuted)
                                                (tr
                                                    $"{leagueCount} ligas · {clubCount} clubes"
                                                    $"{leagueCount} leagues · {clubCount} clubs")
                                                [] ] ] ]
                      if not internationalComps.IsEmpty then
                          Card.create
                              [ widthFill; padding 16f; gap 10f ]
                              [ Label.overline
                                    (tr
                                        "Competiciones Internacionales y Continentales"
                                        "International & Continental Competitions")
                                    [ foreground Palette.accent ]
                                Ui.cards
                                    200f
                                    [ for comp in internationalComps do
                                          Card.create
                                              [ widthFill; padding 12f; gap 4f ]
                                              [ Ui.competitionLink
                                                    comp.Name
                                                    comp.Id
                                                    (Palette.bodyBold 13f Palette.accent)
                                                    dispatch
                                                    []
                                                Ui.label
                                                    (Palette.body 11.5f Palette.textMuted)
                                                    (tr
                                                        $"{competitionTypeLabel comp.Type} · {comp.ClubIds.Length} clubes"
                                                        $"{competitionTypeLabel comp.Type} · {comp.ClubIds.Length} clubs")
                                                    [] ] ] ]
                      if not elsewhere.IsEmpty then
                          Card.create
                              [ widthFill; padding 16f; gap 10f ]
                              [ Label.overline
                                    (Localization.resolve TranslationKey.WorldNoLeagues [])
                                    [ textColor _.Muted ]
                                hstack
                                    [ widthFill; gap 14f; wrap Wrap ]
                                    [ for cd in elsewhere ->
                                          Ui.countryLink
                                              (Formatters.countryName cd.Country.Name)
                                              cd.Country.Code
                                              (Palette.body 12.5f Palette.textSub)
                                              dispatch
                                              [] ] ] ]
                    [ if not recentTransfers.IsEmpty then
                          Card.create
                              [ widthFill; padding 16f; gap 4f ]
                              [ Label.overline
                                    (tr "Mercado reciente" "Recent Market Transfers")
                                    [ foreground Palette.warning ]
                                for (t: CompletedTransfer) in recentTransfers do
                                    let playerName =
                                        gs.Players
                                        |> Map.tryFind t.Player
                                        |> Option.map _.Name
                                        |> Option.defaultValue "—"

                                    Ui.tableRow
                                        [ Dim.Fr 1.3f; Dim.Fr 2f; Dim.Fr 0.7f ]
                                        [ paddingHorizontal 0f ]
                                        [ Ui.playerLink
                                              playerName
                                              t.Player
                                              (Palette.bodyBold 12.5f Palette.textMain)
                                              dispatch
                                              []
                                          hstack
                                              [ gap 8f; align Align.Center ]
                                              [ match t.From with
                                                | Some fromId ->
                                                    Ui.clubLink
                                                        (Formatters.clubName gs fromId)
                                                        fromId
                                                        (Palette.body 12f Palette.textSub)
                                                        dispatch
                                                        []
                                                | None ->
                                                    Ui.label (Palette.body 12f Palette.textMuted) (tr "Libre" "Free") []
                                                Ui.label (Palette.body 12f Palette.textDim) "→" []
                                                Ui.clubLink
                                                    (Formatters.clubName gs t.To)
                                                    t.To
                                                    (Palette.body 12f Palette.accent)
                                                    dispatch
                                                    [] ]
                                          Ui.label (Palette.bodyBold 12f Palette.textMain) (Formatters.fee t.Fee) [] ] ] ] ] ]

    // ── Country Profile ───────────────────────────────────────────────────────

    let countryView (gs: GameState) (code: CountryCode) (dispatch: Msg -> unit) : Element =
        match gs.Countries |> Map.tryFind code with
        | None ->
            Ui.scrollPage
                [ breadcrumb [ tr "Mundo" "World", Route.World ] code dispatch
                  EmptyState.create
                      (UiIcons.glyph IconKind.Trophy)
                      (tr "País no encontrado" "Country not found")
                      code
                      [] ]
        | Some cd ->
            let comps =
                gs.Competitions
                |> Map.toList
                |> List.map snd
                |> List.filter (fun c -> c.Country = Some code)
                // The pyramid from the top down, then the cups.
                |> List.sortBy (fun c ->
                    match c.Type with
                    | NationalLeague(level, _) -> 0, Some level, c.Name
                    | _ -> 1, None, c.Name)

            let clubs =
                gs.Clubs
                |> Map.toList
                |> List.map snd
                |> List.filter (fun c -> c.Nationality = code)
                |> List.sortByDescending _.Reputation

            Ui.scrollPage
                [ breadcrumb [ tr "Mundo" "World", Route.World ] (Formatters.countryName cd.Country.Name) dispatch
                  PageHeader.create
                      (Formatters.countryName cd.Country.Name)
                      (Some $"{Formatters.confederationName cd.Country.Confederation} · {cd.Country.Code}")
                      [ Ui.flag cd.Country 48f ]
                      []
                  Ui.cards
                      170f
                      [ Stat.tile
                            { Stat.spec (tr "Competiciones" "Competitions") (string comps.Length) with
                                Tone = Tone.Accent
                                ValueSize = Some 20f }
                            []
                        Stat.tile
                            { Stat.spec (tr "Clubes" "Clubs") (string clubs.Length) with
                                Tone = Tone.Success
                                ValueSize = Some 20f }
                            []
                        Stat.tile
                            { Stat.spec (tr "Ligas en pirámide" "Pyramid Tiers") (string cd.LeagueNames.Length) with
                                Tone = Tone.Info
                                ValueSize = Some 20f }
                            [] ]
                  Card.create
                      [ widthFill; padding 16f; gap 8f ]
                      [ Label.overline (tr "Competiciones" "Competitions") [ foreground Palette.accent ]
                        if comps.IsEmpty then
                            Ui.body
                                12f
                                Palette.textMuted
                                (tr "Sin competiciones registradas." "No registered competitions.")
                                []
                        else
                            for comp in comps do
                                hstack
                                    [ widthFill
                                      paddingVertical 8f
                                      gap 12f
                                      align Align.Center
                                      borderBottom (stroke Palette.border) ]
                                    [ Ui.competitionLink
                                          comp.Name
                                          comp.Id
                                          (Palette.bodyBold 13f Palette.accent)
                                          dispatch
                                          [ flex 1f ]
                                      Ui.label (Palette.body 11.5f Palette.textSub) (competitionTypeLabel comp.Type) []
                                      Ui.label
                                          (Palette.body 11.5f Palette.textMuted)
                                          (sprintf "%d %s" comp.ClubIds.Length (tr "clubes" "clubs"))
                                          [] ] ]
                  Card.create
                      [ widthFill; padding 16f; gap 8f ]
                      [ Label.overline (tr "Clubes" "Clubs") [ foreground Palette.success ]
                        for club in clubs do
                            let kit = ClubIdentity.kitOf gs club.Id

                            hstack
                                [ widthFill
                                  paddingVertical 7f
                                  gap 12f
                                  align Align.Center
                                  borderBottom (stroke Palette.border) ]
                                [ Ui.shirtWithOutline
                                      (Palette.color kit.Primary)
                                      (Palette.color kit.Secondary)
                                      kit.Pattern
                                      ""
                                      Palette.bgMain
                                      1.5f
                                      26f
                                  Ui.clubLink
                                      (Formatters.clubName gs club.Id)
                                      club.Id
                                      (Palette.bodyBold
                                          13f
                                          (if club.Id = gs.UserClubId then
                                               Palette.accent
                                           else
                                               Palette.textMain))
                                      dispatch
                                      [ flex 1f ]
                                  Ui.label
                                      (Palette.body 11.5f Palette.textMuted)
                                      (sprintf "Rep %d" club.Reputation)
                                      [ width 72f; textAlign TextAlign.Right ]
                                  Ui.label
                                      (Palette.body 11.5f Palette.textSub)
                                      (sprintf "%d %s" club.Squad.Length (tr "jug." "pl."))
                                      [ width 56f; textAlign TextAlign.Right ] ] ] ]

    // ── Competition Profile ───────────────────────────────────────────────────

    let competitionView (gs: GameState) (compId: CompetitionId) (dispatch: Msg -> unit) : Element =
        match gs.Competitions |> Map.tryFind compId with
        | None ->
            Ui.scrollPage
                [ breadcrumb [ tr "Mundo" "World", Route.World ] $"#{int compId}" dispatch
                  EmptyState.create
                      (UiIcons.glyph IconKind.Trophy)
                      (tr "Competición no encontrada" "Competition not found")
                      ""
                      [] ]
        | Some comp ->
            let crumbs =
                [ tr "Mundo" "World", Route.World
                  match comp.Country with
                  | Some code ->
                      let countryName =
                          gs.Countries
                          |> Map.tryFind code
                          |> Option.map (fun cd -> Formatters.countryName cd.Country.Name)
                          |> Option.defaultValue code

                      countryName, Route.Country code
                  | None -> () ]

            let standings =
                comp.Standings
                |> Map.toList
                |> List.map snd
                |> List.sortByDescending (fun s -> s.Points, s.GoalsFor - s.GoalsAgainst, s.GoalsFor)

            // Last-5 league form per club, newest rightmost.
            let formByClub: Map<ClubId, MatchOutcomeTag list> =
                comp.Fixtures.Values
                |> Seq.filter _.Played
                |> Seq.sortBy (fun f -> f.ScheduledDate, f.Id)
                |> Seq.collect (fun f ->
                    let h = f.HomeScore |> Option.defaultValue 0
                    let a = f.AwayScore |> Option.defaultValue 0

                    let hOut, aOut =
                        if h > a then MatchOutcomeTag.Won, MatchOutcomeTag.Lost
                        elif a > h then MatchOutcomeTag.Lost, MatchOutcomeTag.Won
                        else MatchOutcomeTag.Drawn, MatchOutcomeTag.Drawn

                    [ f.HomeClubId, hOut; f.AwayClubId, aOut ])
                |> Seq.groupBy fst
                |> Seq.map (fun (cid, items) ->
                    let list = items |> Seq.map snd |> List.ofSeq

                    let last5 =
                        if list.Length > 5 then
                            list |> List.skip (list.Length - 5)
                        else
                            list

                    cid, last5)
                |> Map.ofSeq

            // Top goalscorers & top assisters across played matches of this competition.
            let scorers, assisters =
                let goalEvents =
                    comp.Fixtures.Values
                    |> Seq.filter _.Played
                    |> Seq.collect _.Events
                    |> Seq.choose (fun ev ->
                        match ev.Data with
                        | EventData.Goal(_, scorer, assist, _) -> Some(scorer, assist)
                        | _ -> None)
                    |> List.ofSeq

                let rank picks =
                    picks
                    |> List.choose id
                    |> List.countBy id
                    |> List.sortByDescending snd
                    |> List.truncate 6

                rank (goalEvents |> List.map fst), rank (goalEvents |> List.map snd)

            // Qualification, promotion, playoff & relegation zone colour for row `pos` (1-based).
            let zoneColor, zoneLegend =
                match comp.Type with
                | NationalLeague(LeagueLevel level, rules) ->
                    let total = max 1 standings.Length

                    let autoPromo =
                        rules.Promotion
                        |> List.sumBy (function
                            | AutomaticPromotion n -> n
                            | _ -> 0)

                    let playoffPromo =
                        rules.Promotion
                        |> List.sumBy (function
                            | PlayoffPromotion n -> n
                            | _ -> 0)

                    let autoRel =
                        rules.Relegation
                        |> List.sumBy (function
                            | AutomaticRelegation n -> n
                            | _ -> 0)

                    let playoffRel =
                        rules.Relegation
                        |> List.sumBy (function
                            | PlayoffRelegation n -> n
                            | _ -> 0)

                    let continentalSpots = if level = 0 && total >= 8 then min 4 (total / 4) else 0

                    let colorFor (pos: int) =
                        if level = 0 && pos = 1 then
                            Some Palette.accent
                        elif level = 0 && pos <= continentalSpots then
                            Some Palette.success
                        elif level > 0 && pos <= autoPromo then
                            Some Palette.success
                        elif level > 0 && pos <= autoPromo + playoffPromo then
                            Some Palette.accentAlt
                        elif autoRel > 0 && pos > total - autoRel then
                            Some Palette.danger
                        elif playoffRel > 0 && pos > total - autoRel - playoffRel then
                            Some Palette.warning
                        else
                            None

                    let legend =
                        [ if level = 0 then
                              yield Palette.accent, tr "Campeón" "Title"
                          if level = 0 && continentalSpots > 1 then
                              yield Palette.success, tr "Copas continentales" "Continental"
                          if autoPromo > 0 then
                              yield Palette.success, tr "Ascenso directo" "Promotion"
                          if playoffPromo > 0 then
                              yield Palette.accentAlt, tr "Reducido / Playoff" "Playoff"
                          if playoffRel > 0 then
                              yield Palette.warning, tr "Promoción descenso" "Rel. Playoff"
                          if autoRel > 0 then
                              yield Palette.danger, tr "Descenso" "Relegation" ]

                    colorFor, legend
                | _ -> (fun _ -> None), []

            let leadersCard (title: string) (unitLabel: string) (accent: Color) (rows: (PlayerId * int) list) =
                Card.create
                    [ flex 1f; minWidth 280f; padding 16f; gap 6f ]
                    [ Label.overline title [ foreground accent ]
                      for idx, (pid, count) in rows |> List.indexed do
                          let name =
                              gs.Players
                              |> Map.tryFind pid
                              |> Option.map _.Name
                              |> Option.defaultWith (fun () -> GameState.playerName gs pid |> Option.defaultValue "—")

                          let clubOpt = gs.Players |> Map.tryFind pid |> Option.bind Player.clubOf

                          hstack
                              [ widthFill
                                paddingVertical 5f
                                gap 8f
                                align Align.Center
                                borderBottom (stroke Palette.border) ]
                              [ Ui.label (Palette.monoBold 11.5f Palette.textMuted) $"{idx + 1}." [ width 24f ]
                                vstack
                                    [ flex 1f; gap 1f ]
                                    [ Ui.playerLink name pid (Palette.bodyBold 12.5f Palette.textMain) dispatch []
                                      match clubOpt with
                                      | Some cid ->
                                          Ui.clubLink
                                              (Formatters.clubName gs cid)
                                              cid
                                              (Palette.body 11f Palette.textMuted)
                                              dispatch
                                              []
                                      | None -> () ]
                                Badge.color accent $"{count} {unitLabel}" [] ] ]

            let recentFixtures =
                comp.Fixtures
                |> Map.toList
                |> List.map snd
                |> List.sortByDescending _.ScheduledDate
                |> List.truncate 12

            Ui.scrollPage
                [ breadcrumb crumbs comp.Name dispatch
                  PageHeader.create
                      comp.Name
                      (Some(
                          sprintf
                              "%s · %s %d · %d %s"
                              (competitionTypeLabel comp.Type)
                              (tr "Temporada" "Season")
                              comp.Season
                              comp.ClubIds.Length
                              (tr "clubes" "clubs")
                      ))
                      []
                      []
                  if not standings.IsEmpty then
                      Card.create
                          [ widthFill; padding 16f; gap 6f ]
                          [ hstack
                                [ widthFill; gap 12f; align Align.Center; wrap Wrap ]
                                [ Label.overline
                                      (tr "Tabla de Posiciones" "Standings")
                                      [ foreground Palette.accent; flex 1f ]
                                  for col, text in zoneLegend do
                                      hstack
                                          [ gap 5f; align Align.Center ]
                                          [ vstack [ width 10f; height 10f; cornerRadius 2f; background (fill col) ] []
                                            Ui.label (Palette.body 11f Palette.textMuted) text [] ] ]
                            hstack
                                [ widthFill; paddingVertical 6f; gap 8f; borderBottom (stroke Palette.border) ]
                                [ Ui.label (Palette.bodyBold 10f Palette.textMuted) "#" [ width 34f ]
                                  Ui.label (Palette.bodyBold 10f Palette.textMuted) (tr "CLUB" "CLUB") [ flex 1f ]
                                  Ui.label
                                      (Palette.bodyBold 10f Palette.textMuted)
                                      (tr "RACHA" "FORM")
                                      [ width 116f; textAlign TextAlign.Center ]
                                  Ui.label
                                      (Palette.bodyBold 10f Palette.textMuted)
                                      (tr "PJ" "P")
                                      [ width 30f; textAlign TextAlign.Right ]
                                  Ui.label
                                      (Palette.bodyBold 10f Palette.textMuted)
                                      (tr "G" "W")
                                      [ width 28f; textAlign TextAlign.Right ]
                                  Ui.label
                                      (Palette.bodyBold 10f Palette.textMuted)
                                      (tr "E" "D")
                                      [ width 28f; textAlign TextAlign.Right ]
                                  Ui.label
                                      (Palette.bodyBold 10f Palette.textMuted)
                                      (tr "P" "L")
                                      [ width 28f; textAlign TextAlign.Right ]
                                  Ui.label
                                      (Palette.bodyBold 10f Palette.textMuted)
                                      (tr "DG" "GD")
                                      [ width 36f; textAlign TextAlign.Right ]
                                  Ui.label
                                      (Palette.bodyBold 10f Palette.textMuted)
                                      "PTS"
                                      [ width 36f; textAlign TextAlign.Right ] ]
                            for idx, row in standings |> List.indexed do
                                let isUser = row.ClubId = gs.UserClubId
                                let gd = row.GoalsFor - row.GoalsAgainst
                                let zone = zoneColor (idx + 1)
                                let form = formByClub |> Map.tryFind row.ClubId |> Option.defaultValue []

                                let rowPadV = if Palette.isCompact () then 4f else 6f

                                hstack
                                    [ widthFill
                                      paddingVertical rowPadV
                                      gap 8f
                                      align Align.Center
                                      background (
                                          fill (
                                              if isUser then
                                                  Palette.accent.WithOpacity(if Palette.isDark () then 0.14f else 0.10f)
                                              else
                                                  Color.Transparent
                                          )
                                      )
                                      borderBottom (stroke Palette.border) ]
                                    [ hstack
                                          [ width 34f; gap 6f; align Align.Center ]
                                          [ vstack
                                                [ width 3f
                                                  height 18f
                                                  cornerRadius 2f
                                                  background (fill (zone |> Option.defaultValue Color.Transparent)) ]
                                                []
                                            Ui.label
                                                (Palette.monoBold 12f (zone |> Option.defaultValue Palette.textMuted))
                                                (string (idx + 1))
                                                [] ]
                                      Ui.clubLink
                                          (Formatters.clubName gs row.ClubId)
                                          row.ClubId
                                          (Palette.bodyBold 12.5f (if isUser then Palette.accent else Palette.textMain))
                                          dispatch
                                          [ flex 1f ]
                                      hstack
                                          [ width 116f; gap 4f; align Align.Center; justify Justify.Center ]
                                          [ for outcome in form -> Ui.resultChip outcome 18f ]
                                      Ui.label
                                          (Palette.mono 12f Palette.textSub)
                                          (string row.Played)
                                          [ width 30f; textAlign TextAlign.Right ]
                                      Ui.label
                                          (Palette.mono 12f Palette.textSub)
                                          (string row.Won)
                                          [ width 28f; textAlign TextAlign.Right ]
                                      Ui.label
                                          (Palette.mono 12f Palette.textSub)
                                          (string row.Drawn)
                                          [ width 28f; textAlign TextAlign.Right ]
                                      Ui.label
                                          (Palette.mono 12f Palette.textSub)
                                          (string row.Lost)
                                          [ width 28f; textAlign TextAlign.Right ]
                                      Ui.label
                                          (Palette.mono 12f Palette.textSub)
                                          (if gd > 0 then $"+{gd}" else string gd)
                                          [ width 36f; textAlign TextAlign.Right ]
                                      Ui.label
                                          (Palette.monoBold 12.5f Palette.textMain)
                                          (string row.Points)
                                          [ width 36f; textAlign TextAlign.Right ] ] ]
                  if not scorers.IsEmpty || not assisters.IsEmpty then
                      hstack
                          [ widthFill; gap Ui.gutter; wrap Wrap ]
                          [ if not scorers.IsEmpty then
                                yield
                                    leadersCard
                                        (tr "Tabla de Goleadores" "Top Scorers")
                                        (tr "G" "G")
                                        Palette.accent
                                        scorers
                            if not assisters.IsEmpty then
                                yield
                                    leadersCard
                                        (tr "Máximos Asistidores" "Top Assisters")
                                        (tr "A" "A")
                                        Palette.accentAlt
                                        assisters ]
                  if not comp.KnockoutTies.IsEmpty then
                      Card.create
                          [ widthFill; padding 16f; gap 6f ]
                          [ Label.overline (tr "Eliminatorias" "Knockout Ties") [ foreground Palette.warning ]
                            for _, tie in comp.KnockoutTies |> Map.toList do
                                let scoreText =
                                    tie.AggregateScore
                                    |> Option.map (fun (h, a) -> $"{h} - {a}")
                                    |> Option.defaultValue "vs"

                                hstack
                                    [ widthFill
                                      paddingVertical 6f
                                      gap 10f
                                      align Align.Center
                                      borderBottom (stroke Palette.border) ]
                                    [ Ui.label (Palette.body 11f Palette.textMuted) (string tie.Round) [ width 100f ]
                                      Ui.clubLink
                                          (Formatters.clubName gs tie.HomeClubId)
                                          tie.HomeClubId
                                          (Palette.bodyBold 12f Palette.textMain)
                                          dispatch
                                          [ flex 1f ]
                                      Ui.label
                                          (Palette.bodyBold 12f Palette.accent)
                                          scoreText
                                          [ width 54f; textAlign TextAlign.Center ]
                                      Ui.clubLink
                                          (Formatters.clubName gs tie.AwayClubId)
                                          tie.AwayClubId
                                          (Palette.bodyBold 12f Palette.textMain)
                                          dispatch
                                          [ flex 1f ] ] ]
                  if not recentFixtures.IsEmpty then
                      Card.create
                          [ widthFill; padding 16f; gap 6f ]
                          [ Label.overline
                                (tr "Partidos recientes y próximos" "Recent & Upcoming Fixtures")
                                [ foreground Palette.accentAlt ]
                            for f in recentFixtures do
                                let score =
                                    match f.Played, f.HomeScore, f.AwayScore with
                                    | true, Some h, Some a -> $"{h} - {a}"
                                    | _ -> Formatters.shortDate f.ScheduledDate

                                hstack
                                    [ widthFill
                                      paddingVertical 6f
                                      gap 10f
                                      align Align.Center
                                      borderBottom (stroke Palette.border) ]
                                    [ Ui.clubLink
                                          (Formatters.clubName gs f.HomeClubId)
                                          f.HomeClubId
                                          (Palette.bodyBold 12f Palette.textMain)
                                          dispatch
                                          [ flex 1f ]
                                      if f.Played then
                                          Ui.entityLink
                                              score
                                              (Palette.bodyBold 12f Palette.accent)
                                              (Route.Match(f.Id, MatchPhase.Postmatch))
                                              dispatch
                                              [ width 64f; textAlign TextAlign.Center ]
                                      else
                                          Ui.label
                                              (Palette.body 11f Palette.textMuted)
                                              score
                                              [ width 64f; textAlign TextAlign.Center ]
                                      Ui.clubLink
                                          (Formatters.clubName gs f.AwayClubId)
                                          f.AwayClubId
                                          (Palette.bodyBold 12f Palette.textMain)
                                          dispatch
                                          [ flex 1f ] ] ] ]

    // ── Club Profile ──────────────────────────────────────────────────────────

    let clubView (gs: GameState) (clubId: ClubId) (dispatch: Msg -> unit) : Element =
        match gs.Clubs |> Map.tryFind clubId with
        | None ->
            Ui.scrollPage
                [ breadcrumb [ tr "Mundo" "World", Route.World ] $"#{int clubId}" dispatch
                  EmptyState.create (UiIcons.glyph IconKind.Shield) (tr "Club no encontrado" "Club not found") "" [] ]
        | Some club ->
            let countryName =
                gs.Countries
                |> Map.tryFind club.Nationality
                |> Option.map (fun cd -> Formatters.countryName cd.Country.Name)
                |> Option.defaultValue club.Nationality

            let squad =
                club.Squad
                |> List.choose gs.Players.TryFind
                |> List.map (PlayerEye.reader gs)
                |> List.sortByDescending (fun sight -> PlayerSight.middle sight.Skill)

            let staffList = club.StaffIds |> List.choose gs.Staff.TryFind

            let comps =
                gs.Competitions
                |> Map.toList
                |> List.map snd
                |> List.filter (fun c -> List.contains clubId c.ClubIds)

            let kit = ClubIdentity.kitOf gs club.Id

            Ui.scrollPage
                [ breadcrumb
                      [ tr "Mundo" "World", Route.World; countryName, Route.Country club.Nationality ]
                      (Formatters.clubName gs club.Id)
                      dispatch
                  hstack
                      [ widthFill; gap 14f; align Align.Center ]
                      [ Ui.shirtWithOutline
                            (Palette.color kit.Primary)
                            (Palette.color kit.Secondary)
                            kit.Pattern
                            ""
                            Palette.bgMain
                            2f
                            48f
                        vstack
                            [ flex 1f; gap 4f ]
                            [ Label.title (Formatters.clubName gs club.Id) [ fontSize 24f; foreground Palette.textMain ]
                              hstack
                                  [ gap 6f; align Align.Center ]
                                  [ Ui.countryLink
                                        countryName
                                        club.Nationality
                                        (Palette.bodyBold 12f Palette.accent)
                                        dispatch
                                        []
                                    Ui.label (Palette.body 12f Palette.textMuted) "·" []
                                    Ui.label
                                        (Palette.body 12f Palette.textMuted)
                                        (sprintf "%s %d" (tr "Reputación" "Reputation") club.Reputation)
                                        [] ] ] ]
                  Ui.cards
                      170f
                      [ Stat.tile
                            { Stat.spec (tr "Moral" "Morale") $"{club.Morale}%%" with
                                Tone = Tone.Success
                                ValueSize = Some 20f }
                            []
                        Stat.tile
                            { Stat.spec (tr "Directiva" "Board Confidence") $"{club.BoardConfidence}%%" with
                                Tone = Tone.Accent
                                ValueSize = Some 20f }
                            []
                        Stat.tile
                            { Stat.spec (tr "Hinchada" "Fans Mood") $"{club.FansMood}%%" with
                                Tone = Tone.Info
                                ValueSize = Some 20f }
                            []
                        Stat.tile
                            { Stat.spec
                                  (tr "Presupuesto fichajes" "Transfer Budget")
                                  (Formatters.money (Finance.availableForTransfers club.Finance)) with
                                Tone = Tone.Warning
                                ValueSize = Some 20f }
                            [] ]
                  hstack
                      [ widthFill; gap Ui.gutter; align Align.Start ]
                      [ vstack
                            [ flex 1.9f ]
                            [ Card.create
                                  [ widthFill; overflow Overflow.Hidden ]
                                  [ Ui.tableHeader
                                        squadTracks
                                        [ tr "Pos" "Pos"
                                          tr $"Plantilla ({squad.Length})" $"Squad ({squad.Length})"
                                          tr "Edad" "Age"
                                          tr "Nivel" "Level"
                                          tr "Potencial" "Potential"
                                          tr "Valor" "Value" ]
                                    for sight in squad do
                                        let p = sight.Player

                                        let cell (text: string) =
                                            Ui.label (Palette.body 12.5f Palette.textSub) text [ textMaxLines 1 ]

                                        Ui.tableRow
                                            squadTracks
                                            []
                                            [ hstack [] [ Ui.positionBadge p.Position ]
                                              Ui.playerLink
                                                  p.Name
                                                  p.Id
                                                  (Palette.bodyBold 13f Palette.textMain)
                                                  dispatch
                                                  []
                                              cell (string (Player.age gs.CurrentDate p))
                                              Ui.label
                                                  (Palette.bodyBold 12.5f Palette.accent)
                                                  (PlayerEye.range sight.Skill)
                                                  [ textMaxLines 1 ]
                                              cell (PlayerEye.potential sight)
                                              cell (PlayerEye.worth sight) ] ] ]
                        vstack
                            [ flex 1f; gap Ui.gutter ]
                            [ Card.create
                                  [ widthFill; padding 16f; gap 6f ]
                                  [ Label.overline
                                        (tr "Identidad e Infraestructura" "Identity & Facilities")
                                        [ foreground Palette.accent ]
                                    KeyValue.row
                                        (tr "Modelo de club" "Club Model")
                                        (Ui.label
                                            (Palette.bodyBold 12f Palette.textMain)
                                            (clubModelLabel club.Identity.Model)
                                            [])
                                        []
                                    KeyValue.row
                                        (tr "Filosofía" "Philosophy")
                                        (Ui.label
                                            (Palette.bodyBold 12f Palette.textMain)
                                            (club.Identity.Philosophy
                                             |> Option.map philosophyLabel
                                             |> Option.defaultValue (tr "Flexible" "Flexible"))
                                            [])
                                        []
                                    KeyValue.row
                                        (tr "Cantera / Entrenamiento / Scouting" "Academy / Training / Scouting")
                                        (Ui.label
                                            (Palette.bodyBold 12f Palette.textMain)
                                            $"{club.Infrastructure.Academy} / {club.Infrastructure.Training} / {club.Infrastructure.Scouting}"
                                            [])
                                        []
                                    vstack
                                        [ widthFill; gap 6f; paddingVertical 6f ]
                                        [ Ui.label
                                              (Palette.body 12f Palette.textMuted)
                                              (tr "Competiciones" "Competitions")
                                              []
                                          hstack
                                              [ widthFill; gap 8f; wrap Wrap ]
                                              [ for c in comps ->
                                                    Ui.competitionLink
                                                        c.Name
                                                        c.Id
                                                        (Palette.bodyBold 12f Palette.accent)
                                                        dispatch
                                                        [] ] ] ]
                              Card.create
                                  [ widthFill; padding 16f; gap 6f ]
                                  [ Label.overline
                                        (tr "Cuerpo Técnico" "Coaching & Staff")
                                        [ foreground Palette.accentAlt ]
                                    if staffList.IsEmpty then
                                        Ui.body
                                            12f
                                            Palette.textMuted
                                            (tr "Sin staff registrado." "No staff registered.")
                                            []
                                    else
                                        for s in staffList do
                                            hstack
                                                [ widthFill
                                                  paddingVertical 5f
                                                  gap 8f
                                                  align Align.Center
                                                  borderBottom (stroke Palette.border) ]
                                                [ Ui.staffLink
                                                      s.Name
                                                      s.Id
                                                      (Palette.bodyBold 12.5f Palette.textMain)
                                                      dispatch
                                                      [ flex 1f ]
                                                  Ui.label
                                                      (Palette.body 11.5f Palette.textMuted)
                                                      (staffRoleLabel s.Role)
                                                      [] ] ] ] ] ]

    // ── Player Profile ────────────────────────────────────────────────────────

    let playerView (gs: GameState) (playerId: PlayerId) (dispatch: Msg -> unit) : Element =
        match gs.Players |> Map.tryFind playerId with
        | None ->
            Ui.scrollPage
                [ breadcrumb [ tr "Mundo" "World", Route.World ] $"#{int playerId}" dispatch
                  EmptyState.create
                      (UiIcons.glyph IconKind.UsersGroup)
                      (tr "Jugador no encontrado" "Player not found")
                      ""
                      [] ]
        | Some p ->
            let clubOpt = Player.clubOf p |> Option.bind gs.Clubs.TryFind
            let sight = PlayerEye.reader gs p

            let countryName =
                gs.Countries
                |> Map.tryFind p.Nationality
                |> Option.map (fun cd -> Formatters.countryName cd.Country.Name)
                |> Option.defaultValue p.Nationality

            let crumbs =
                [ tr "Mundo" "World", Route.World
                  match clubOpt with
                  | Some c -> c.Name, Route.Club c.Id
                  | None -> () ]

            let contractEl =
                match p.Affiliation with
                | Contracted(cid, info) ->
                    let release =
                        info.Clauses.ReleaseClause
                        |> Option.map (fun m -> sprintf " · %s %s" (tr "Cláusula" "Release") (Formatters.money m))
                        |> Option.defaultValue ""

                    let cName = Formatters.clubName gs cid

                    Ui.label
                        (Palette.bodyBold 12f Palette.textMain)
                        (sprintf
                            "%s · %s · %s %d%s"
                            cName
                            (Formatters.salary info.Salary)
                            (tr "Hasta" "Until")
                            (ContractEnd.year info.ExpiryYear)
                            release)
                        []
                | FreeAgent -> Ui.label (Palette.bodyBold 12f Palette.warning) (tr "Agente libre" "Free Agent") []
                | YouthProspect cid ->
                    Ui.label
                        (Palette.bodyBold 12f Palette.accentAlt)
                        (sprintf "%s · %s" (tr "Juvenil" "Youth Prospect") (Formatters.clubName gs cid))
                        []
                | Retired -> Ui.label (Palette.bodyBold 12f Palette.textMuted) (tr "Retirado" "Retired") []

            let primaryCard =
                if p.Position = GK then
                    attrCard
                        (Localization.resolve TranslationKey.AttrGroupGoalkeeping [])
                        Palette.warning
                        (PlayerEye.goalkeeping sight)
                else
                    attrCard
                        (Localization.resolve TranslationKey.AttrGroupTechnical [])
                        Palette.accentAlt
                        (PlayerEye.technical sight)

            let physicalCard =
                attrCard
                    (Localization.resolve TranslationKey.AttrGroupPhysical [])
                    Palette.accent
                    (PlayerEye.physical sight)

            let mentalCard =
                attrCard
                    (Localization.resolve TranslationKey.AttrGroupMental [])
                    Palette.success
                    (PlayerEye.mental sight)

            let exp =
                gs.PlayerExperiences
                |> Map.tryFind p.Id
                |> Option.defaultValue PlayerExperience.empty

            let seasonGoals, seasonAssists =
                let events =
                    gs.Competitions.Values
                    |> Seq.filter (fun c -> c.Season = gs.Season)
                    |> Seq.collect (fun c -> c.Fixtures.Values)
                    |> Seq.filter _.Played
                    |> Seq.collect _.Events

                let mutable g = 0
                let mutable a = 0

                for ev in events do
                    match ev.Data with
                    | EventData.Goal(_, scorer, assist, _) ->
                        if scorer = Some p.Id then
                            g <- g + 1

                        if assist = Some p.Id then
                            a <- a + 1
                    | _ -> ()

                g, a

            Ui.scrollPage
                [ breadcrumb crumbs p.Name dispatch
                  hstack
                      [ widthFill; gap 14f; align Align.Center ]
                      [ Ui.portrait gs p 96f
                        Ui.positionBadge p.Position
                        vstack
                            [ flex 1f; gap 4f ]
                            [ Label.title p.Name [ fontSize 24f; foreground Palette.textMain ]
                              hstack
                                  [ gap 6f; align Align.Center ]
                                  [ Ui.countryLink
                                        countryName
                                        p.Nationality
                                        (Palette.bodyBold 12f Palette.accent)
                                        dispatch
                                        []
                                    Ui.label (Palette.body 12f Palette.textMuted) "·" []
                                    Ui.label
                                        (Palette.body 12f Palette.textMuted)
                                        $"{Formatters.years (Player.age gs.CurrentDate p)} · {p.Height} cm · {p.Weight} kg"
                                        []
                                    match AcademyText.family gs p with
                                    | Some words ->
                                        Ui.label (Palette.body 12f Palette.textMuted) "·" []
                                        Ui.label (Palette.bodyBold 12f Palette.textMain) words []
                                    | None -> ()
                                    match clubOpt with
                                    | Some c ->
                                        Ui.label (Palette.body 12f Palette.textMuted) "·" []
                                        Ui.clubLink c.Name c.Id (Palette.bodyBold 12f Palette.textMain) dispatch []
                                    | None -> () ] ] ]
                  Ui.cards
                      160f
                      [ Stat.tile
                            { Stat.spec
                                  (Localization.resolve TranslationKey.TransferColCaPa [])
                                  $"{PlayerEye.range sight.Skill} / {PlayerEye.potential sight}" with
                                Tone = Tone.Accent
                                ValueSize = Some 20f }
                            []
                        Stat.tile
                            { Stat.spec (tr "Valor" "Value") (PlayerEye.worth sight) with
                                Tone = Tone.Neutral
                                ValueSize = Some 20f }
                            []
                        Stat.tile
                            { Stat.spec (tr "Moral" "Morale") $"{p.Mood.Morale}%%" with
                                Tone = Tone.Success
                                ValueSize = Some 20f }
                            []
                        Stat.tile
                            { Stat.spec
                                  (Localization.resolve TranslationKey.PlayerMatchFitness [])
                                  $"{p.Fitness.MatchFitness}%%" with
                                Tone = Tone.Warning
                                ValueSize = Some 20f }
                            []
                        Stat.tile
                            { Stat.spec (tr "Temporada" "Season") $"{seasonGoals}G · {seasonAssists}A" with
                                Tone = Tone.Info
                                ValueSize = Some 20f }
                            []
                        Stat.tile
                            { Stat.spec (tr "Carrera" "Career") $"{exp.TotalMatchesPlayed} PJ · {exp.GoalsScored}G" with
                                Tone = Tone.Neutral
                                ValueSize = Some 20f }
                            [] ]
                  if sight.Source <> SightSource.OwnSquad then
                      hstack
                          [ widthFill; gap 12f; align Align.Center ]
                          [ UiIcons.draw IconKind.Binoculars 18f Palette.accent
                            Ui.body 13f Palette.textSub (PlayerEye.source sight) [ flex 1f; textWrap true ]
                            Button.secondary
                                (Localization.resolve TranslationKey.SightScout [])
                                [ onClick (fun () -> dispatch (TransferMsg(ScoutPlayer p.Id))) ] ]
                  Card.create
                      [ widthFill; padding 14f; gap 4f ]
                      [ Label.overline (tr "Contrato y Estado" "Contract & Status") [ textColor _.Muted ]
                        KeyValue.row (tr "Situación" "Affiliation") contractEl []
                        KeyValue.row
                            (tr "Pie hábil" "Preferred Foot")
                            (Ui.label (Palette.bodyBold 12f Palette.textMain) (Formatters.foot p.PreferredFoot) [])
                            []
                        KeyValue.row
                            (tr "Reputación" "Reputation")
                            (Ui.label (Palette.bodyBold 12f Palette.textMain) (string p.Reputation) [])
                            [] ]
                  yield! PeopleCards.memories gs p |> Option.toList
                  Ui.cards 300f [ primaryCard; physicalCard; mentalCard ]
                  if not p.History.IsEmpty then
                      Card.create
                          [ widthFill; padding 16f; gap 6f ]
                          [ Label.overline (tr "Trayectoria" "Career History") [ foreground Palette.accent ]
                            for spell in p.History do
                                let period =
                                    match spell.Until with
                                    | Some d -> $"{spell.From.Year}–{d.Year}"
                                    | None -> sprintf "%d–%s" spell.From.Year (tr "Presente" "Present")

                                hstack
                                    [ widthFill
                                      paddingVertical 6f
                                      gap 10f
                                      align Align.Center
                                      borderBottom (stroke Palette.border) ]
                                    [ Ui.clubLink
                                          (Formatters.clubName gs spell.Club)
                                          spell.Club
                                          (Palette.bodyBold 12.5f Palette.textMain)
                                          dispatch
                                          [ flex 1f ]
                                      Ui.label (Palette.body 12f Palette.textMuted) period [ width 100f ]
                                      Ui.label
                                          (Palette.body 12f Palette.textSub)
                                          (sprintf "%d %s" spell.Appearances (tr "PJ" "Apps"))
                                          [ width 70f; textAlign TextAlign.Right ]
                                      Ui.label
                                          (Palette.bodyBold 12f Palette.accent)
                                          (sprintf "%d %s" spell.Goals (tr "G" "G"))
                                          [ width 50f; textAlign TextAlign.Right ] ] ] ]

    // ── Staff / Manager Profile ───────────────────────────────────────────────

    let staffView (gs: GameState) (staffId: StaffId) (dispatch: Msg -> unit) : Element =
        match gs.Staff |> Map.tryFind staffId with
        | None ->
            Ui.scrollPage
                [ breadcrumb [ tr "Mundo" "World", Route.World ] $"#{int staffId}" dispatch
                  EmptyState.create (UiIcons.glyph IconKind.Tie) (tr "Staff no encontrado" "Staff not found") "" [] ]
        | Some s ->
            let clubOpt = Staff.clubId s |> Option.bind gs.Clubs.TryFind

            let countryName =
                gs.Countries
                |> Map.tryFind s.Nationality
                |> Option.map (fun cd -> Formatters.countryName cd.Country.Name)
                |> Option.defaultValue s.Nationality

            let crumbs =
                [ tr "Mundo" "World", Route.World
                  match clubOpt with
                  | Some c -> c.Name, Route.Club c.Id
                  | None -> () ]

            let coachingCard =
                attrCard
                    (tr "Entrenamiento" "Coaching")
                    Palette.accent
                    (known
                        [ tr "Ataque" "Attacking", s.Attributes.Coaching.Attacking
                          tr "Defensa" "Defending", s.Attributes.Coaching.Defending
                          tr "Táctica" "Tactical", s.Attributes.Coaching.Tactical
                          Localization.resolve TranslationKey.AttrGroupTechnical [], s.Attributes.Coaching.Technical
                          Localization.resolve TranslationKey.AttrGroupMental [], s.Attributes.Coaching.Mental
                          tr "Cantera" "Youth", s.Attributes.Coaching.WorkingWithYoungsters ])

            let knowledgeCard =
                attrCard
                    (tr "Conocimiento y Scouting" "Knowledge & Scouting")
                    Palette.accentAlt
                    (known
                        [ tr "Juzgar habilidad" "Judging CA", s.Knowledge.JudgingPlayerAbility
                          tr "Juzgar potencial" "Judging PA", s.Knowledge.JudgingPlayerPotential
                          tr "Negociación" "Negotiating", s.Knowledge.Negotiating
                          tr "Conoc. táctico" "Tactical Know.", s.Knowledge.TacticalKnowledge
                          tr "Red de ojeo" "Network Reach", s.Attributes.Scouting.NetworkReach
                          tr "Análisis de datos" "Data Analysis", s.Attributes.Scouting.DataAnalysis ])

            Ui.scrollPage
                [ breadcrumb crumbs s.Name dispatch
                  PageHeader.create
                      s.Name
                      (Some
                          $"{staffRoleLabel s.Role} · {Formatters.years (Staff.age gs.CurrentDate s)} · {badgeLabel s.Badge}")
                      [ if staffId = gs.UserStaffId then
                            Button.secondary
                                (Localization.resolve TranslationKey.Career [])
                                [ onClick (fun () -> dispatch (Navigate Route.Career)) ] ]
                      []
                  Ui.cards
                      170f
                      [ Stat.tile
                            { Stat.spec (tr "Nacionalidad" "Nationality") countryName with
                                Tone = Tone.Info
                                ValueSize = Some 20f }
                            []
                        Stat.tile
                            { Stat.spec (tr "Reputación" "Reputation") (string s.Reputation) with
                                Tone = Tone.Accent
                                ValueSize = Some 20f }
                            []
                        Stat.tile
                            { Stat.spec
                                  (tr "Salario" "Salary")
                                  (match s.Contract with
                                   | Some c -> Formatters.salary c.Salary
                                   | None -> tr "Libre" "Free") with
                                Tone = Tone.Warning
                                ValueSize = Some 20f }
                            [] ]
                  Card.create
                      [ widthFill; padding 14f; gap 4f ]
                      [ KeyValue.row
                            (tr "Club actual" "Current Club")
                            (match clubOpt with
                             | Some c -> Ui.clubLink c.Name c.Id (Palette.bodyBold 12.5f Palette.accent) dispatch []
                             | None -> Ui.label (Palette.body 12f Palette.textMuted) (tr "Sin club" "Unemployed") [])
                            []
                        KeyValue.row
                            (tr "País" "Country")
                            (Ui.countryLink countryName s.Nationality (Palette.bodyBold 12f Palette.accent) dispatch [])
                            [] ]
                  Ui.cards 360f [ coachingCard; knowledgeCard ]
                  Card.create
                      [ widthFill; padding 16f; gap 8f ]
                      [ Label.overline
                            (tr "Mente Táctica y Personalidad del DT" "Manager Mind & Tactical Identity")
                            [ foreground Palette.warning ]
                        KeyValue.row
                            (tr "Filosofía" "Philosophy")
                            (Ui.label (Palette.bodyBold 12f Palette.textMain) (philosophyLabel s.Mind.Philosophy) [])
                            []
                        KeyValue.row
                            (tr "Audacia / Temperamento / Orgullo" "Boldness / Temperament / Pride")
                            (Ui.label
                                (Palette.bodyBold 12f Palette.textMain)
                                $"{s.Mind.Boldness} / {s.Mind.Temperament} / {s.Mind.Pride}"
                                [])
                            []
                        match s.Mind.LastPlan with
                        | Some plan ->
                            KeyValue.row
                                (tr "Último plan táctico" "Last Tactical Plan")
                                (hstack
                                    [ gap 8f; align Align.Center ]
                                    [ Ui.clubLink
                                          (Formatters.clubName gs plan.OpponentClubId)
                                          plan.OpponentClubId
                                          (Palette.bodyBold 12f Palette.accent)
                                          dispatch
                                          []
                                      Ui.label
                                          (Palette.body 12f Palette.textSub)
                                          $"{Formatters.formationLabel plan.Formation} · {plan.Approach}"
                                          [] ])
                                []
                        | None -> ()
                        if not s.Mind.Rivals.IsEmpty then
                            Label.overline
                                (tr "Historial frente a rivales" "Rival Records")
                                ([ textColor _.Muted ] @ [ paddingTop 6f ])

                            for rivalStaffId, record in s.Mind.Rivals |> Map.toList |> List.truncate 8 do
                                let rivalName =
                                    gs.Staff
                                    |> Map.tryFind rivalStaffId
                                    |> Option.map _.Name
                                    |> Option.defaultValue $"#{int rivalStaffId}"

                                hstack
                                    [ widthFill
                                      paddingVertical 5f
                                      gap 10f
                                      align Align.Center
                                      borderBottom (stroke Palette.border) ]
                                    [ Ui.staffLink
                                          rivalName
                                          rivalStaffId
                                          (Palette.bodyBold 12f Palette.textMain)
                                          dispatch
                                          [ flex 1f ]
                                      Ui.label
                                          (Palette.body 11.5f Palette.textMuted)
                                          $"{record.Played} PJ · {record.Won}G {record.Drawn}E {record.Lost}P"
                                          [] ] ] ]
