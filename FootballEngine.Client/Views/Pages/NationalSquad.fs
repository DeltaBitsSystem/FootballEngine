namespace FootballEngine.Views

open System
open Fenix.Controls
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.Views.Ui
open FootballEngine.World.Supervisors

/// The national coach's desk: who travels to the next window, who stays at home and what the federation makes of him.
module NationalSquadPage =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private engine = WorldEngineConfig.defaults

    type private Facts =
        {
            Team: Club
            Travelling: PlayerSight list
            /// The next ones in line and whoever the coach has left at home.
            AtHome: PlayerSight list
            Fixtures: MatchFixture list
        }

    // Enough names to find a replacement in any line without reading the whole country.
    let private atHomeShown = 25

    let private gather (gs: GameState) (team: Club) (code: CountryCode) : Facts =
        let see = PlayerEye.reader gs

        let squad =
            if team.Squad.IsEmpty then
                NationalSquad.select engine.NationalTeams gs.CallUpWord code gs
            else
                team.Squad

        let travelling = Set.ofList squad

        let left, next =
            NationalSquad.candidates code gs
            |> List.filter (fun p -> not (travelling.Contains p.Id))
            |> List.partition (fun p -> gs.CallUpWord |> Map.containsKey p.Id)

        let ordered =
            List.sortByDescending (fun (s: PlayerSight) -> PlayerSight.middle s.Skill)

        { Team = team
          Travelling = squad |> List.choose gs.Players.TryFind |> List.map see |> ordered
          AtHome =
            left @ (next |> List.truncate (max 0 (atHomeShown - left.Length)))
            |> List.map see
            |> ordered
          Fixtures =
            gs.Competitions.Values
            |> Seq.collect (fun comp -> comp.Fixtures.Values)
            |> Seq.filter (fun f -> MatchFixture.isPending f && MatchFixture.involves team.Id f)
            |> Seq.sortBy _.ScheduledDate
            |> Seq.truncate 3
            |> List.ofSeq }

    // Ranking a country reads every player of the world, and a view runs on every message.
    let mutable private cache: (GameState * Facts) option = None

    let private factsOf gs team code =
        match cache with
        | Some(known, facts) when obj.ReferenceEquals(known, gs) -> facts
        | _ ->
            let facts = gather gs team code
            cache <- Some(gs, facts)
            facts

    let private name dispatch player word =
        fun () -> dispatch (CareerMsg(NameForCountry(player, word)))

    let private tracks =
        [ Dim.Px 50f
          Dim.Fr 2.0f
          Dim.Fr 1.4f
          Dim.Px 100f
          Dim.Px 80f
          Dim.Px 90f
          Dim.Px 230f ]

    let private row (gs: GameState) (gathered: bool) (travels: bool) dispatch (sight: PlayerSight) =
        let p = sight.Player

        let caps =
            gs.InternationalRecords
            |> Map.tryFind p.Id
            |> Option.map _.InternationalCaps
            |> Option.defaultValue 0

        let word = gs.CallUpWord |> Map.tryFind p.Id

        Ui.tableRow
            tracks
            [ paddingVertical 4f ]
            [ Ui.positionBadge p.Position
              vstack
                  [ minWidth 0f; gap 1f ]
                  [ Ui.playerLink p.Name p.Id (Palette.bodyBold 14f Palette.textMain) dispatch []
                    Ui.body
                        11.5f
                        Palette.textMuted
                        (let age = Player.age gs.CurrentDate p in es' $"{age} años" $"{age} years old")
                        [ textMaxLines 1 ] ]
              match Player.clubOf p |> Option.bind gs.Clubs.TryFind with
              | Some club -> Ui.clubLink club.Name club.Id (Palette.body 13f Palette.textSub) dispatch []
              | None -> Ui.body 13f Palette.textMuted (es' "Sin club" "No club") []
              Ui.bold 14f Palette.textMain (PlayerEye.range sight.Skill) [ textMaxLines 1 ]
              Ui.body 13f Palette.textSub (string caps) []
              Ui.body 13f (Palette.condition p.Fitness.Condition) $"{p.Fitness.Condition}%%" []
              hstack
                  [ gap 8f; justify Justify.End; align Align.Center; widthFill ]
                  [ if not gathered then
                        match travels, word with
                        | true, Some true ->
                            Ui.body 12f Palette.accent (es' "Lo citaste vos" "Your call") []
                            Button.ghost (es' "Soltar" "Undo") [ onClick (name dispatch p.Id None) ]
                        | true, _ ->
                            Button.secondary (es' "Asegurar" "Confirm") [ onClick (name dispatch p.Id (Some true)) ]
                            Button.ghost (es' "Dejar afuera" "Leave out") [ onClick (name dispatch p.Id (Some false)) ]
                        | false, Some false ->
                            Ui.body 12f Palette.warning (es' "Afuera por vos" "Left out by you") []
                            Button.ghost (es' "Soltar" "Undo") [ onClick (name dispatch p.Id None) ]
                        | false, Some true ->
                            Ui.body 12f Palette.warning (es' "Citado, sin lugar" "Called, no room") []
                            Button.ghost (es' "Soltar" "Undo") [ onClick (name dispatch p.Id None) ]
                        | false, None ->
                            Button.secondary (es' "Citar" "Call up") [ onClick (name dispatch p.Id (Some true)) ] ] ]

    let private table gs gathered travels title players dispatch =
        Panel.create
            title
            [ padding 0f; gap 0f ]
            (Ui.tableHeader
                tracks
                [ ""
                  es' "Jugador" "Player"
                  es' "Club" "Club"
                  es' "Nivel" "Level"
                  es' "Partidos" "Caps"
                  es' "Estado" "Condition"
                  "" ]
             :: (players |> List.map (row gs gathered travels dispatch)))

    /// How many of each line travel: the ranking looks at form alone, so a short line is the coach's to notice.
    let private lines (players: PlayerSight list) =
        let count belongs =
            players |> List.filter (fun s -> belongs s.Player.Position) |> List.length

        let keepers = count ((=) GK)

        let defenders =
            count (function
                | DC
                | DL
                | DR
                | WBL
                | WBR -> true
                | _ -> false)

        let forwards =
            count (function
                | ST
                | AML
                | AMR -> true
                | _ -> false)

        let midfielders = players.Length - keepers - defenders - forwards

        es'
            $"{keepers} arqueros, {defenders} defensores, {midfielders} volantes y {forwards} delanteros"
            $"{keepers} goalkeepers, {defenders} defenders, {midfielders} midfielders and {forwards} forwards"

    let private fixtureLine (gs: GameState) (team: Club) dispatch (fixture: MatchFixture) =
        let home = fixture.HomeClubId = team.Id
        let rival = if home then fixture.AwayClubId else fixture.HomeClubId

        hstack
            [ widthFill; gap 10f; align Align.Center ]
            [ Ui.bold 13f Palette.textMain (Formatters.shortDate fixture.ScheduledDate) [ width 70f; textMaxLines 1 ]
              Ui.clubLink (Formatters.clubName gs rival) rival (Palette.body 13f Palette.textSub) dispatch []
              Ui.body
                  12f
                  Palette.textMuted
                  (if home then
                       es' "en casa" "at home"
                   else
                       es' "afuera" "away")
                  [] ]

    let private deskPanel (facts: Facts) =
        let gathered = not facts.Team.Squad.IsEmpty

        let status =
            if gathered then
                es'
                    "El plantel está concentrado. La lista se vuelve a abrir cuando termine la fecha."
                    "The squad is together. The list opens again when the window ends."
            else
                es'
                    "Los que asegurás viajan si están sanos. Los lugares que dejás libres los llenan los que mejor llegan."
                    "Those you confirm travel if they are fit. The places you leave open go to whoever is in the best shape."

        Panel.create
            (es' "La lista" "The squad list")
            [ flex 2f; minWidth 0f; padding 18f; gap 10f ]
            [ Ui.bold 15f Palette.textMain (lines facts.Travelling) [ textWrap true ]
              Ui.body 13f Palette.textSub status [ textWrap true ]
              Ui.body
                  13f
                  Palette.textMuted
                  (es'
                      $"Confianza de la federación: {facts.Team.BoardConfidence} de 100."
                      $"The federation's confidence: {facts.Team.BoardConfidence} out of 100.")
                  [ textWrap true ] ]

    let private fixturesPanel gs facts dispatch =
        Panel.create
            (es' "Lo que viene" "Coming up")
            [ flex 1f; minWidth 0f; padding 18f; gap 8f ]
            (if facts.Fixtures.IsEmpty then
                 [ Ui.body
                       13f
                       Palette.textMuted
                       (es' "No quedan partidos esta temporada." "No matches are left this season.")
                       [ textWrap true ] ]
             else
                 facts.Fixtures |> List.map (fixtureLine gs facts.Team dispatch))

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            match NationalSquad.managed gs with
            | None -> Ui.scrollPage []
            | Some(team, code) ->
                let facts = factsOf gs team code
                let gathered = not team.Squad.IsEmpty

                Ui.scrollPage
                    [ hstack [ widthFill; gap Ui.gutter ] [ deskPanel facts; fixturesPanel gs facts dispatch ]
                      table
                          gs
                          gathered
                          true
                          (es' $"Viajan ({facts.Travelling.Length})" $"Travelling ({facts.Travelling.Length})")
                          facts.Travelling
                          dispatch
                      table gs gathered false (es' "Se quedan" "Staying at home") facts.AtHome dispatch ]
        | _ -> Ui.scrollPage []
