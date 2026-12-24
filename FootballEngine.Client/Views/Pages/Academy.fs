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
open FootballEngine.Routing
open FootballEngine.Views.Ui
open FootballEngine.World.Supervisors
open Fenix.Icons

/// The club's future: the boys in the academy, the young players on their way and the school that makes them.
module AcademyPage =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private engine = WorldEngineConfig.defaults

    type private Step =
        | FirstTeam
        | Bench
        | Away of club: ClubId * until: DateTime

    type private Facts =
        {
            Club: Club
            Level: int
            Boys: PlayerSight list
            /// Players under contract young enough to be still growing, with what a loan would find for them.
            Growing: (PlayerSight * Step * Result<ClubId, LoanRefusal>) list
            /// The best players the academy has made who are now elsewhere, with their club if they have one.
            Gone: (PlayerSight * ClubId option) list
        }

    let private goneShown = 5

    let private gather (gs: GameState) (club: Club) : Facts =
        let see = PlayerEye.reader gs
        let squad = GameState.getSquad club.Id gs
        let boys, seniors = squad |> List.partition (Prospects.isOf club.Id)
        let own = seniors |> List.filter (fun p -> Player.clubOf p = Some club.Id)

        let starters =
            GameState.getLineup club.Id gs
            |> Option.map (fun lineup -> lineup.Slots |> List.choose _.PlayerId |> Set.ofList)
            |> Option.defaultValue Set.empty

        let away =
            gs.Market.Loans.Values
            |> Seq.filter (fun loan -> loan.Origin = club.Id)
            |> Seq.choose (fun loan -> gs.Players |> Map.tryFind loan.Player |> Option.map (fun p -> p, loan))
            |> List.ofSeq

        let stepOf (p: Player) =
            if starters.Contains p.Id then FirstTeam else Bench

        let young (p: Player) =
            Player.age gs.CurrentDate p <= engine.Identity.YoungPlayerMaxAge

        let raised (p: Player) =
            p.History |> List.exists (fun spell -> spell.Youth && spell.Club = club.Id)

        { Club = club
          Level = Club.medianSkill own
          Boys =
            boys
            |> List.map see
            |> List.sortByDescending (fun s -> s.Potential |> Option.map PlayerSight.middle, s.Player.CurrentSkill)
          Growing =
            [ for p in own |> List.filter young -> see p, stepOf p, Loans.destination engine.Market gs p
              for p, loan in away |> List.filter (fst >> young) ->
                  see p, Away(loan.Destination, loan.Ends), Error LoanRefusal.AlreadyOnLoan ]
            |> List.sortByDescending (fun (s, _, _) -> s.Player.CurrentSkill)
          Gone =
            gs.Players.Values
            |> Seq.filter (fun p -> p.Affiliation <> Retired && Player.clubOf p <> Some club.Id && raised p)
            |> Seq.map see
            |> Seq.sortByDescending (fun s -> PlayerSight.middle s.Skill, -(int s.Player.Id))
            |> Seq.truncate goneShown
            |> Seq.map (fun s -> s, Player.clubOf s.Player)
            |> List.ofSeq }

    // The facts read every player of the world, and a view runs on every message; the world is immutable, so its
    // reference is a sound key.
    let mutable private cache: (GameState * Facts) option = None

    let private factsOf (gs: GameState) (club: Club) : Facts =
        match cache with
        | Some(known, facts) when obj.ReferenceEquals(known, gs) -> facts
        | _ ->
            let facts = gather gs club
            cache <- Some(gs, facts)
            facts

    let private expectationColor (value: Expectation) =
        match value with
        | Expectation.Star -> Palette.hot
        | Expectation.Starter -> Palette.success
        | Expectation.Squad -> Palette.textSub
        | Expectation.Unlikely -> Palette.textDim

    let private nameCell (gs: GameState) (sight: PlayerSight) dispatch =
        let p = sight.Player

        vstack
            [ minWidth 0f; gap 1f ]
            [ Ui.playerLink p.Name p.Id (Palette.bodyBold 14f Palette.textMain) dispatch []
              Ui.body
                  11.5f
                  Palette.textMuted
                  (String.concat
                      " · "
                      [ let age = Player.age gs.CurrentDate p
                        es' $"{age} años" $"{age} years old"
                        yield! AcademyText.family gs p |> Option.toList ])
                  [ textMaxLines 1 ] ]

    let private potentialCell (sight: PlayerSight) =
        vstack
            [ widthFill; gap 5f ]
            [ Ui.bold 13f Palette.textMain (PlayerEye.potential sight) [ textMaxLines 1 ]
              Ui.rangeBar
                  (sight.Potential |> Option.defaultValue sight.Skill)
                  Player.maxSkill
                  Palette.accent
                  [ widthFill; height 5f ] ]

    let private skillCell (sight: PlayerSight) =
        Ui.bold 15f Palette.textMain (PlayerEye.range sight.Skill) [ textMaxLines 1 ]

    let private send dispatch msg = fun () -> dispatch (AcademyMsg msg)

    let private boyTracks =
        [ Dim.Px 50f; Dim.Fr 2.0f; Dim.Fr 0.6f; Dim.Fr 1.1f; Dim.Fr 1.5f; Dim.Px 210f ]

    let private boyRow (gs: GameState) (facts: Facts) (toRelease: PlayerId option) dispatch (sight: PlayerSight) =
        let p = sight.Player
        let expectation, words = AcademyText.expectation facts.Level sight

        Ui.tableRow
            boyTracks
            [ paddingVertical 5f ]
            [ Ui.positionBadge p.Position
              nameCell gs sight dispatch
              skillCell sight
              potentialCell sight
              Ui.body 13f (expectationColor expectation) words [ textWrap true ]
              hstack
                  [ gap 8f; justify Justify.End; align Align.Center; widthFill ]
                  (if toRelease = Some p.Id then
                       [ Button.danger
                             (es' "Sí, que se vaya" "Yes, let him go")
                             [ onClick (send dispatch (AcademyMsg.Release p.Id)) ]
                         Button.ghost "No" [ onClick (send dispatch (AcademyMsg.ConsiderRelease None)) ] ]
                   else
                       [ Button.secondary
                             (es' "Contrato" "Sign him")
                             [ onClick (send dispatch (AcademyMsg.Promote p.Id)) ]
                         Button.ghost
                             (es' "Dejar ir" "Let go")
                             [ onClick (send dispatch (AcademyMsg.ConsiderRelease(Some p.Id))) ] ]) ]

    let private boysPanel gs facts toRelease dispatch =
        Panel.create
            (es' "En inferiores" "In the academy")
            [ padding 0f; gap 0f ]
            (if facts.Boys.IsEmpty then
                 [ Ui.body
                       13f
                       Palette.textMuted
                       (es'
                           "No queda nadie. La próxima camada llega el 1 de julio."
                           "Nobody is left. The next intake arrives on 1 July.")
                       [ padding 16f; textWrap true ] ]
             else
                 Ui.tableHeader
                     boyTracks
                     [ ""
                       es' "Jugador" "Player"
                       es' "Hoy" "Now"
                       es' "Techo" "Ceiling"
                       es' "El cuerpo técnico" "The staff"
                       "" ]
                 :: (facts.Boys |> List.map (boyRow gs facts toRelease dispatch)))

    let private growingTracks =
        [ Dim.Px 50f; Dim.Fr 2.0f; Dim.Fr 0.6f; Dim.Fr 1.1f; Dim.Fr 1.5f; Dim.Px 210f ]

    let private growingRow
        (gs: GameState)
        dispatch
        (sight: PlayerSight, step: Step, loan: Result<ClubId, LoanRefusal>)
        =
        let p = sight.Player

        let place, color =
            match step with
            | FirstTeam -> es' "Titular" "In the first eleven", Palette.success
            | Bench -> es' "Suplente" "Out of the eleven", Palette.warning
            | Away(club, until) ->
                let name, date = Formatters.clubName gs club, Formatters.shortDate until
                es' $"A préstamo en {name} hasta el {date}" $"On loan at {name} until {date}", Palette.accentAlt

        Ui.tableRow
            growingTracks
            [ paddingVertical 5f ]
            [ Ui.positionBadge p.Position
              nameCell gs sight dispatch
              skillCell sight
              potentialCell sight
              Ui.body 13f color place [ textWrap true ]
              hstack
                  [ justify Justify.End; widthFill ]
                  [ match loan with
                    | Ok club ->
                        let name = Formatters.clubName gs club

                        Button.secondary
                            (es' $"Ceder a {name}" $"Lend to {name}")
                            [ textMaxLines 1; onClick (send dispatch (AcademyMsg.Lend p.Id)) ]
                    | Error LoanRefusal.AlreadyOnLoan -> ()
                    | Error reason ->
                        Ui.body
                            12f
                            Palette.textDim
                            (AcademyText.loanRefusal reason)
                            [ textWrap true; textAlign TextAlign.Right ] ] ]

    let private growingPanel gs facts dispatch =
        Panel.create
            (es' "Los pibes con contrato" "Young players under contract")
            [ padding 0f; gap 0f ]
            (Ui.tableHeader
                growingTracks
                [ ""
                  es' "Jugador" "Player"
                  es' "Hoy" "Now"
                  es' "Techo" "Ceiling"
                  es' "Dónde juega" "Where he plays"
                  "" ]
             :: (facts.Growing |> List.map (growingRow gs dispatch)))

    let private choice (selected: bool) (text: string) (onPick: unit -> unit) =
        let button = if selected then Button.primary else Button.secondary

        button
            text
            [ onClick (fun () ->
                  if not selected then
                      onPick ()) ]

    let private schoolPanel (gs: GameState) (facts: Facts) dispatch =
        let plan = facts.Club.AcademyPlan
        let school = plan.School

        let next =
            AcademyPlan.turned engine.Population.AcademyTurnSeasons (gs.Season + 1) plan

        let choose school =
            send dispatch (AcademyMsg.ChooseSchool school)

        let ideas =
            None
            :: ([ Philosophy.Possession
                  Philosophy.Pressing
                  Philosophy.Counter
                  Philosophy.Direct
                  Philosophy.Fortress
                  Philosophy.Fluid ]
                |> List.map Some)

        let lines =
            [ AcademyLine.Everywhere
              AcademyLine.Defence
              AcademyLine.Midfield
              AcademyLine.Attack ]

        Panel.create
            (es' "La escuela" "The school")
            [ flex 2f; minWidth 0f; padding 18f; gap 12f ]
            [ Label.overline (es' "Qué fútbol enseña" "The football it teaches") [ textColor _.Dim ]
              hstack
                  [ widthFill; gap 8f; wrap Wrap ]
                  [ for idea in ideas ->
                        choice (school.Idea = idea) (AcademyText.idea idea) (choose { school with Idea = idea }) ]
              Ui.body 13f Palette.textSub (AcademyText.teaches school.Idea) [ textWrap true; widthFill ]
              Label.overline (es' "A quiénes busca más" "Whom it looks for most") [ textColor _.Dim ]
              hstack
                  [ widthFill; gap 8f; wrap Wrap ]
                  [ for line in lines ->
                        choice (school.Line = line) (AcademyText.line line) (choose { school with Line = line }) ]
              Divider.horizontal []
              Ui.body 13f Palette.textMain (AcademyText.turning next) [ textWrap true; widthFill ]
              Label.muted
                  (es'
                      $"Llega el 1 de julio. Cambiar de escuela lleva {engine.Population.AcademyTurnSeasons} camadas."
                      $"It arrives on 1 July. A change of school takes {engine.Population.AcademyTurnSeasons} intakes.")
                  [ textWrap true; widthFill ] ]

    let private gonePanel (gs: GameState) (facts: Facts) dispatch =
        Panel.create
            (es' "Salieron de acá" "They came through here")
            [ flex 1f; minWidth 0f; padding 18f; gap 4f ]
            (if facts.Gone.IsEmpty then
                 [ Ui.body
                       13f
                       Palette.textMuted
                       (es'
                           "Todavía no hay nadie formado acá jugando en otro club."
                           "Nobody raised here plays for another club yet.")
                       [ textWrap true; widthFill ] ]
             else
                 [ for sight, club in facts.Gone ->
                       hstack
                           [ widthFill; gap 10f; paddingVertical 5f; align Align.Center ]
                           [ Ui.positionBadge sight.Player.Position
                             vstack
                                 [ flex 1f; minWidth 0f; gap 1f ]
                                 [ Ui.playerLink
                                       sight.Player.Name
                                       sight.Player.Id
                                       (Palette.bodyBold 13f Palette.textMain)
                                       dispatch
                                       []
                                   Ui.body
                                       11.5f
                                       Palette.textMuted
                                       (club
                                        |> Option.map (Formatters.clubName gs)
                                        |> Option.defaultValue (es' "Sin club" "Without a club"))
                                       [ textMaxLines 1 ] ]
                             Ui.bold 14f Palette.textSub (PlayerEye.range sight.Skill) [ textMaxLines 1 ] ] ])

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            match gs.Clubs |> Map.tryFind gs.UserClubId with
            | None -> Ui.scrollPage []
            | Some club ->
                let facts = factsOf gs club

                Ui.scrollPage
                    [ PageHeader.create (Localization.resolve TranslationKey.Academy []) None [] []
                      hstack [ widthFill; gap Ui.gutter ] [ schoolPanel gs facts dispatch; gonePanel gs facts dispatch ]
                      boysPanel gs facts state.ProspectToRelease dispatch
                      if not facts.Growing.IsEmpty then
                          growingPanel gs facts dispatch ]
        | _ -> Ui.scrollPage []
