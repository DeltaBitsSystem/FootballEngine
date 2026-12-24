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
open FootballEngine.World.Pulse
open FootballEngine.Views.Ui

/// The user's manager as a person, with or without a club: who he is, what he is known for and good at and because of
/// what, what he is after, where he has been and the coaches he has met.
module CareerView =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    /// Deeds shown under an ability: enough to say where the last points came from.
    let private deedsShown = 2

    /// Traits he is on the way to, shown so the user can see one coming.
    let private comingShown = 3

    /// From this share of what a trait asks, people start to talk.
    let private comingFrom = 0.5

    let private rivalsShown = 8
    let private eventsShown = 8

    let private countryName (gs: GameState) (code: CountryCode) =
        gs.Countries
        |> Map.tryFind code
        |> Option.map (fun c -> Formatters.countryName c.Country.Name)
        |> Option.defaultValue code

    let private line (text: string) (props: Prop list) =
        label (Palette.body 13f Palette.textSub) text ([ textWrap true; widthFill ] @ props)

    // ---- who he is -----------------------------------------------------------------------------------------

    let private identity (gs: GameState) : Element =
        let legacy = Chronicle.legacy gs.Season gs.Chronicle
        let trophies = legacy |> List.sumBy _.Trophies.Length

        let first =
            legacy |> List.tryLast |> Option.map _.From |> Option.defaultValue gs.Season

        let fame =
            GameState.userManager gs |> Option.map _.Reputation |> Option.defaultValue 0

        let tile title value detail tone =
            Stat.tile
                { Stat.spec title value with
                    Tone = tone
                    Detail = Some detail
                    ValueSize = Some 24f }
                []

        Ui.cards
            170f
            [ tile
                  (es' "Fama" "Fame")
                  (Formatters.thousands fame)
                  (es' "En cualquier país" "In any country")
                  Tone.Accent
              tile
                  (es' "Temporadas" "Seasons")
                  (string (max 1 (gs.Season - first + 1)))
                  (es' $"Desde {first}" $"Since {first}")
                  Tone.Neutral
              tile
                  (es' "Clubes" "Clubs")
                  (string (ManagerTraits.stints gs).Length)
                  (es' "En toda tu carrera" "In your whole career")
                  Tone.Neutral
              tile
                  (es' "Títulos" "Trophies")
                  (string trophies)
                  (match (CareerGoals.titleCountries gs).Count with
                   | 0 -> es' "Todavía ninguno" "None yet"
                   | 1 -> es' "En un país" "In one country"
                   | countries -> es' $"En {countries} países" $"In {countries} countries")
                  Tone.Success
              tile
                  (es' "Metas cumplidas" "Goals reached")
                  (string gs.Manager.Reached.Length)
                  (es' "En toda tu carrera" "In your whole career")
                  Tone.Neutral ]

    // ---- goals ---------------------------------------------------------------------------------------------

    let private goalCard (gs: GameState) (goal: CareerGoal) : Element =
        let progress = CareerGoals.progress gs goal

        Card.create
            [ widthFill; padding 18f; gap 8f ]
            [ label (Palette.bodyBold 15f Palette.textMain) (CharacterText.goalTitle gs goal.Kind) [ textWrap true ]
              line (CharacterText.goalStatus gs goal) []
              // Only a count fills a bar; a place in a table or a single match does not.
              match goal.Kind with
              | CareerGoalKind.AcademyDebuts _ ->
                  Ui.progressBar (float32 progress.Have) (float32 progress.Need) Palette.accent [ widthFill ]
              | _ -> ()
              label
                  (Palette.body 12f Palette.textDim)
                  (es' $"Desde el {Formatters.fullDate goal.Set}" $"Since {Formatters.fullDate goal.Set}")
                  [] ]

    let private goals (gs: GameState) : Element list =
        [ Label.overline (es' "Tus metas" "Your goals") [ textColor _.Dim ]
          if gs.Manager.Goals.IsEmpty then
              Card.create
                  [ widthFill; padding 18f ]
                  [ line
                        (es'
                            "Tu carrera te propone metas cuando estás dirigiendo un club."
                            "Your career sets you goals while you are in charge of a club.")
                        [] ]
          else
              Ui.cards 260f (gs.Manager.Goals |> List.map (goalCard gs)) ]

    // ---- traits --------------------------------------------------------------------------------------------

    let private traitRow (config: ManagerCharacterConfig) (gs: GameState) (who: ManagerTrait) : Element =
        vstack
            [ widthFill
              gap 5f
              paddingBottom 12f
              borderBottom (Palette.stroke Palette.border) ]
            [ label (Palette.bodyBold 15f Palette.textMain) (CharacterText.traitName who) []
              line (CharacterText.traitReason config gs (ManagerTraits.read config gs who)) []
              for effect in config.TraitEffects |> List.filter (fun e -> e.Trait = who) do
                  let helps = TraitEffect.helps effect

                  hstack
                      [ widthFill; gap 8f; align Align.Start ]
                      [ label
                            (Palette.bodyBold 13f (if helps then Palette.success else Palette.danger))
                            (if helps then "+" else "−")
                            [ width 12f; shrink 0f ]
                        line (CharacterText.traitEffect effect) [ flex 1f ] ] ]

    let private comingRow (reading: TraitReading) : Element =
        hstack
            [ widthFill; gap 12f; align Align.Center ]
            [ label (Palette.body 13f Palette.textSub) (CharacterText.traitName reading.Trait) [ flex 1f ]
              Ui.progressBar (float32 reading.Have) (float32 reading.Need) Palette.textDim [ width 90f ]
              label
                  (Palette.body 12f Palette.textDim)
                  (es' $"{reading.Have} de {reading.Need}" $"{reading.Have} of {reading.Need}")
                  [ width 64f; textAlign TextAlign.Right ] ]

    let private traits (config: ManagerCharacterConfig) (gs: GameState) : Element =
        let known = ManagerTraits.all |> List.filter (ManagerTraits.has gs)

        let coming =
            ManagerTraits.all
            |> List.filter (ManagerTraits.has gs >> not)
            |> List.map (ManagerTraits.read config gs)
            // One whose count is already full is held back by something else, such as a broken promise for each kept.
            |> List.filter (fun r -> r.Have < r.Need && float r.Have >= comingFrom * float r.Need)
            |> List.sortBy (fun r -> -(float r.Have / float r.Need))
            |> List.truncate comingShown

        Panel.create
            (es' "Lo que se dice de vos" "What is said of you")
            [ padding 22f ]
            [ if known.IsEmpty then
                  line
                      (es'
                          "Todavía nada. La fama se gana con lo que hacés durante años, y también se pierde."
                          "Nothing yet. A name is earned by what you do over the years, and it can be lost too.")
                      []
              for who in known do
                  traitRow config gs who
              if not coming.IsEmpty then
                  label (Palette.bodyBold 13f Palette.textMain) (es' "Se empieza a decir" "People start to say") []

                  for reading in coming do
                      comingRow reading ]

    // ---- abilities -----------------------------------------------------------------------------------------

    let private abilityRow (config: ManagerCharacterConfig) (gs: GameState) (ability: ManagerAbility) : Element =
        let standing = ManagerAbilities.standing config gs.Manager ability

        let deeds = ManagerAbilities.deedsOf gs.Manager ability |> List.truncate deedsShown

        vstack
            [ widthFill
              gap 5f
              paddingBottom 12f
              borderBottom (Palette.stroke Palette.border) ]
            [ hstack
                  [ widthFill; gap 12f; align Align.Center ]
                  [ label (Palette.bodyBold 15f Palette.textMain) (CharacterText.abilityName ability) [ flex 1f ]
                    label
                        (Palette.bodyBold 14f Palette.accent)
                        (es' $"Nivel {standing.Level}" $"Level {standing.Level}")
                        [] ]
              if standing.Need > 0 then
                  hstack
                      [ widthFill; gap 12f; align Align.Center ]
                      [ Ui.progressBar (float32 standing.Have) (float32 standing.Need) Palette.accent [ flex 1f ]
                        label
                            (Palette.body 12f Palette.textDim)
                            (es' $"{standing.Have} de {standing.Need}" $"{standing.Have} of {standing.Need}")
                            [ width 56f; textAlign TextAlign.Right ] ]
              // At the first level it changes nothing yet, so the page says what the next one brings.
              if standing.Level > 1 then
                  line (CharacterText.abilityEffect config ability standing.Level) []
              else
                  line
                      (es'
                          $"En el nivel 2: {CharacterText.abilityEffect config ability 2}"
                          $"At level 2: {CharacterText.abilityEffect config ability 2}")
                      []
              for deed in deeds do
                  hstack
                      [ widthFill; gap 10f; align Align.Start ]
                      [ label
                            (Palette.body 12f Palette.textDim)
                            (Formatters.fullDate deed.Date)
                            [ width 88f; shrink 0f ]
                        label
                            (Palette.body 12f Palette.textMuted)
                            (CharacterText.deed gs deed)
                            [ flex 1f; textWrap true ] ]
              if deeds.IsEmpty then
                  label (Palette.body 12f Palette.textMuted) (CharacterText.abilitySource ability) [ textWrap true ] ]

    let private abilities (config: ManagerCharacterConfig) (gs: GameState) : Element =
        Panel.create
            (es' "En qué sos bueno" "What you are good at")
            [ padding 22f ]
            [ for ability in ManagerAbilities.all |> List.sortByDescending (ManagerAbilities.level config gs) do
                  abilityRow config gs ability ]

    // ---- countries -----------------------------------------------------------------------------------------

    let private countries (config: ManagerCharacterConfig) (gs: GameState) : Element =
        let rows =
            JobMarket.reachByCountry config WorldPulseConfig.defaults gs
            |> List.sortBy (fun (country, _) -> -(ManagerStanding.inCountry config gs country), country)

        Panel.create
            (es' "Tu nombre en cada país" "Your name in each country")
            [ padding 22f ]
            [ for country, struct (within, total) in rows do
                  vstack
                      [ widthFill; gap 3f ]
                      [ hstack
                            [ widthFill; gap 12f ]
                            [ label (Palette.bodyBold 14f Palette.textMain) (countryName gs country) [ flex 1f ]
                              label
                                  (Palette.bodyBold 14f Palette.accent)
                                  (Formatters.thousands (ManagerStanding.inCountry config gs country))
                                  [] ]
                        label
                            (Palette.body 12f Palette.textMuted)
                            (es'
                                $"{within} de {total} clubes pensarían en vos"
                                $"{within} of {total} clubs would consider you")
                            [] ] ]

    // ---- clubs ---------------------------------------------------------------------------------------------

    let private clubRow (s: ProjectSummary) : Element =
        let level (l: int option) =
            l |> Option.map ProjectText.levelName |> Option.defaultValue "—"

        let journey =
            if s.StartLevel = s.BestLevel then
                es' $"En {level s.BestLevel}" $"In {level s.BestLevel}"
            else
                es' $"De {level s.StartLevel} a {level s.BestLevel}" $"From {level s.StartLevel} to {level s.BestLevel}"

        let promotions =
            match s.Promotions with
            | 0 -> []
            | 1 -> [ es' "un ascenso" "one promotion" ]
            | n -> [ es' $"{n} ascensos" $"{n} promotions" ]

        vstack
            [ widthFill; gap 4f ]
            [ hstack
                  [ widthFill; gap 12f ]
                  [ label (Palette.bodyBold 15f Palette.textMain) s.ClubName [ flex 1f ]
                    label (Palette.body 13f Palette.textMuted) $"{s.From}–{s.Until}" [] ]
              line
                  ([ journey
                     es'
                         $"reputación {s.StartReputation} → {s.EndReputation}"
                         $"reputation {s.StartReputation} → {s.EndReputation}" ]
                   @ promotions
                   @ s.Trophies
                   |> String.concat " · ")
                  []
              if s.OffersDeclined > 0 then
                  line
                      (es'
                          $"Rechazaste {s.OffersDeclined} ofertas para quedarte."
                          $"You turned down {s.OffersDeclined} offers to stay.")
                      [] ]

    let private clubs (gs: GameState) : Element =
        Panel.create
            (es' "Tus clubes" "Your clubs")
            [ padding 22f ]
            [ for summary in Chronicle.legacy gs.Season gs.Chronicle do
                  clubRow summary
              if not gs.CareerHistory.IsEmpty then
                  label
                      (Palette.bodyBold 13f Palette.textMain)
                      (es' "Contratos y objetivos" "Contracts and objectives")
                      []

              for event in gs.CareerHistory |> List.truncate eventsShown do
                  let date, text = FootballEngine.Pages.Jobs.careerLine gs event

                  hstack
                      [ widthFill; gap 12f; align Align.Start ]
                      [ label (Palette.body 12f Palette.textDim) (Formatters.fullDate date) [ width 88f; shrink 0f ]
                        line text [ flex 1f ] ] ]

    let private reachedGoals (gs: GameState) : Element option =
        if gs.Manager.Reached.IsEmpty then
            None
        else
            Some(
                Panel.create
                    (es' "Metas cumplidas" "Goals reached")
                    [ padding 22f ]
                    [ for goal in gs.Manager.Reached |> List.truncate eventsShown do
                          hstack
                              [ widthFill; gap 12f; align Align.Start ]
                              [ label
                                    (Palette.body 12f Palette.textDim)
                                    (Formatters.fullDate goal.On)
                                    [ width 88f; shrink 0f ]
                                line (CharacterText.goalTitle gs goal.Kind) [ flex 1f ] ] ]
            )

    // ---- rival coaches -------------------------------------------------------------------------------------

    let private rivals (dispatch: Msg -> unit) (gs: GameState) : Element =
        let met =
            GameState.userManager gs
            |> Option.map (fun user -> Map.toList user.Mind.Rivals)
            |> Option.defaultValue []
            |> List.choose (fun (id, record) -> gs.Staff |> Map.tryFind id |> Option.map (fun coach -> coach, record))
            |> List.sortBy (fun (coach, record) -> -record.Played, coach.Id)
            |> List.truncate rivalsShown

        Panel.create
            (es' "Vos contra otros técnicos" "You against other managers")
            [ padding 22f ]
            [ if met.IsEmpty then
                  line (es' "Todavía no enfrentaste a nadie." "You have not faced anyone yet.") []
              for coach, record in met do
                  let color =
                      if record.Won > record.Lost then Palette.success
                      elif record.Won < record.Lost then Palette.danger
                      else Palette.textSub

                  hstack
                      [ widthFill; gap 12f; align Align.Center ]
                      [ vstack
                            [ flex 1f; gap 2f ]
                            [ Ui.staffLink coach.Name coach.Id (Palette.bodyBold 14f Palette.textMain) dispatch []
                              label
                                  (Palette.body 12f Palette.textMuted)
                                  (Staff.clubId coach
                                   |> Option.map (Formatters.clubName gs)
                                   |> Option.defaultValue (es' "Sin club" "Without a club"))
                                  [ textMaxLines 1 ] ]
                        label
                            (Palette.bodyBold 14f color)
                            (es'
                                $"{record.Won} G · {record.Drawn} E · {record.Lost} P"
                                $"{record.Won} W · {record.Drawn} D · {record.Lost} L")
                            [ shrink 0f ] ] ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            let config = CharacterText.rules ()

            let where =
                match GameState.managedClub gs with
                | Some club ->
                    let name = Formatters.clubName gs club

                    match ManagerContract.current gs with
                    | Some contract ->
                        let year = ContractEnd.year contract.ExpiryYear
                        es' $"{name}, contrato hasta junio de {year}" $"{name}, contract to June {year}"
                    | None -> name
                | None -> es' "Sin club" "Without a club"

            Ui.scrollPage
                [ PageHeader.create (GameState.userManagerName gs) (Some where) [] []
                  identity gs
                  yield! goals gs
                  Ui.columns
                      400f
                      [ [ traits config gs
                          countries config gs
                          clubs gs
                          match reachedGoals gs with
                          | Some panel -> panel
                          | None -> () ]
                        [ abilities config gs; rivals dispatch gs ] ] ]
        | _ -> label (Palette.body 13f Palette.textSub) (Localization.resolve TranslationKey.NoCareerLoaded []) []
