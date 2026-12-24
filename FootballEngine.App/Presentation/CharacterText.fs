namespace FootballEngine

open System
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.World.Pulse

/// The words of the user's manager as a person: what he is good at and why, what he is known for and what that changes,
/// and the goals of his career.
module CharacterText =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private missing = "—"

    let private clubName (gs: GameState) (id: ClubId) =
        gs.Clubs |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue missing

    let private playerName (gs: GameState) (id: PlayerId) =
        GameState.playerName gs id |> Option.defaultValue missing

    let private staffName (gs: GameState) (id: StaffId) =
        gs.Staff |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue missing

    let private percent (share: float) = int (Math.Round(100.0 * abs share))

    let private times (n: int) (one: string) (many: string) = if n = 1 then one else many

    // ---- abilities -----------------------------------------------------------------------------------------

    let abilityName (ability: ManagerAbility) : string =
        match ability with
        | ManagerAbility.ReadingTheGame -> es' "Lectura del juego" "Reading the game"
        | ManagerAbility.YouthDevelopment -> es' "Formación de juveniles" "Youth development"
        | ManagerAbility.ManManagement -> es' "Manejo del grupo" "Man management"
        | ManagerAbility.Recruitment -> es' "Ojo para fichar" "Eye for a player"
        | ManagerAbility.Negotiation -> es' "Negociación" "Negotiation"

    /// The one thing the ability changes, at the level he has.
    let abilityEffect (config: ManagerCharacterConfig) (ability: ManagerAbility) (level: int) : string =
        let share = percent (ManagerAbilities.effectAt config ability level)

        match ability with
        | ManagerAbility.ReadingTheGame ->
            es'
                $"El informe del próximo rival tiene {share}%% menos error."
                $"The report on your next rival has {share}%% less error."
        | ManagerAbility.YouthDevelopment ->
            es'
                $"Tus jugadores de hasta {config.YoungAge} años progresan {share}%% más en los entrenamientos."
                $"Your players aged {config.YoungAge} or under improve {share}%% more in training."
        | ManagerAbility.ManManagement ->
            es'
                $"Cuando un jugador se enoja con vos, pierde {share}%% menos de moral."
                $"When a player is upset with you he loses {share}%% less morale."
        | ManagerAbility.Recruitment ->
            es'
                $"Ves el nivel de otros jugadores y el potencial de los tuyos con {share}%% menos margen."
                $"You read other players' level and your own players' potential with {share}%% less doubt."
        | ManagerAbility.Negotiation ->
            es'
                $"Te piden {share}%% menos por los pases y en las renovaciones."
                $"You are asked {share}%% less for players and in renewals."

    /// What he does that raises the ability.
    let abilitySource (ability: ManagerAbility) : string =
        match ability with
        | ManagerAbility.ReadingTheGame ->
            es' "Sube cuando les ganás a equipos mucho más grandes." "It grows when you beat much bigger clubs."
        | ManagerAbility.YouthDevelopment ->
            es' "Sube cuando hacés debutar a chicos del club." "It grows when you give academy players their debut."
        | ManagerAbility.ManManagement ->
            es' "Sube cuando resolvés bien lo que te plantean." "It grows when you handle people's problems well."
        | ManagerAbility.Recruitment ->
            es' "Sube cuando un jugador que trajiste mejora mucho." "It grows when a player you signed improves a lot."
        | ManagerAbility.Negotiation ->
            es' "Sube cuando vendés caro o comprás barato." "It grows when you sell high or buy low."

    let private matter (kind: SituationKind) : string =
        match kind with
        | SituationKind.WageDemand _ -> es' "un pedido de aumento" "a wage demand"
        | SituationKind.FamilyLeave _ -> es' "un pedido de licencia" "a request for leave"
        | SituationKind.JournalistTip _ -> es' "el dato de un periodista" "a journalist's tip"
        | SituationKind.BoardOffer _ -> es' "una oferta de la directiva" "an offer from the board"
        | SituationKind.YouthPlea _ -> es' "el futuro de un juvenil" "a young player's future"
        | SituationKind.PlayingTimeDemand _ -> es' "un pedido de minutos" "a demand for playing time"
        | SituationKind.StarWantsMove _
        | SituationKind.MovePromiseCalled _ -> es' "la salida que pedía un jugador" "a player's wish to leave"
        | SituationKind.TeammatesFallOut _ -> es' "una pelea entre compañeros" "a quarrel between teammates"
        | SituationKind.IdolFarewell _ -> es' "la despedida de un ídolo" "an idol's farewell"
        | SituationKind.HomesickForeigner _ -> es' "la adaptación de un jugador" "a player's homesickness"
        | SituationKind.VeteranMentor _ -> es' "el pedido de un veterano" "a veteran's request"
        | SituationKind.SupportersWant _
        | SituationKind.SupportersAgainst _ -> es' "un reclamo de la hinchada" "a complaint from the supporters"
        | SituationKind.BoardNeedsSale _ -> es' "una venta que pedía la directiva" "a sale the board asked for"
        | SituationKind.RivalTalks _ -> es' "el cruce con un rival" "a rival's words"
        | SituationKind.TrialRequest _ -> es' "un pedido de prueba" "a request for a trial"
        | SituationKind.StaffRequest _ -> es' "la vuelta de un ex jugador" "a former player's return"
        | SituationKind.DressingRoomSplit _ -> es' "un vestuario partido" "a split dressing room"
        | SituationKind.ContractTalks _ -> es' "tu continuidad" "your own renewal"
        | SituationKind.ClubWantsRest _ -> es' "el descanso de un jugador" "a player's rest"
        | SituationKind.AsksForCallUp _ -> es' "la vuelta de un convocado" "a player's return to the squad"
        | SituationKind.CountryWants _ -> es' "el pedido de la gente por un pibe" "the call for a youngster"

    /// One thing he did, as the reason for a point. The date is shown beside it.
    let deed (gs: GameState) (d: ManagerDeed) : string =
        match d.Kind with
        | ManagerDeedKind.BeatStronger opponent ->
            es' $"Le ganaste a {clubName gs opponent}" $"You beat {clubName gs opponent}"
        | ManagerDeedKind.DebutOfYoungster p ->
            es' $"Hiciste debutar a {playerName gs p}" $"You gave {playerName gs p} his debut"
        | ManagerDeedKind.HandledPeople kind -> es' $"Resolviste bien {matter kind}" $"You handled {matter kind} well"
        | ManagerDeedKind.SigningGrew p ->
            es'
                $"{playerName gs p}, que trajiste vos, mejoró mucho"
                $"{playerName gs p}, whom you signed, has improved a lot"
        | ManagerDeedKind.SoldWell(p, fee) ->
            es'
                $"Vendiste bien a {playerName gs p}: {Formatters.money fee}"
                $"You sold {playerName gs p} well: {Formatters.money fee}"
        | ManagerDeedKind.BoughtWell(p, fee) ->
            es'
                $"Compraste barato a {playerName gs p}: {Formatters.money fee}"
                $"You got {playerName gs p} cheaply: {Formatters.money fee}"

    // ---- traits --------------------------------------------------------------------------------------------

    let traitName (who: ManagerTrait) : string =
        match who with
        | ManagerTrait.TrustsYoungsters -> es' "Confía en los pibes" "Trusts youngsters"
        | ManagerTrait.KeepsHisWord -> es' "Cumple su palabra" "Keeps his word"
        | ManagerTrait.BreaksHisWord -> es' "No cumple lo que promete" "Breaks his word"
        | ManagerTrait.GiantKiller -> es' "Matagigantes" "Giant killer"
        | ManagerTrait.BigSpender -> es' "Gasta fuerte" "Spends big"
        | ManagerTrait.Firefighter -> es' "Salva equipos del descenso" "Saves clubs from the drop"
        | ManagerTrait.Loyal -> es' "Hombre de un club" "Loyal to his club"
        | ManagerTrait.Wanderer -> es' "Anda de club en club" "Moves from club to club"
        | ManagerTrait.OneIdea -> es' "Hombre de una idea" "Man of one idea"
        | ManagerTrait.Reinventor -> es' "Se reinventa" "Reinvents himself"
        | ManagerTrait.Winner -> es' "Ganador" "Winner"

    /// The record behind the trait, in one sentence with its figures.
    let traitReason (config: ManagerCharacterConfig) (gs: GameState) (reading: TraitReading) : string =
        let n = reading.Have
        let years = config.TraitYears

        match reading.Trait with
        | ManagerTrait.TrustsYoungsters ->
            es'
                $"Hiciste debutar a {n} chicos de tus clubes en los últimos {years} años."
                $"You gave {n} academy players their debut in the last {years} years."
        | ManagerTrait.KeepsHisWord ->
            es'
                $"Cumpliste {n} promesas y rompiste {reading.Against} en los últimos {years} años."
                $"You kept {n} promises and broke {reading.Against} in the last {years} years."
        | ManagerTrait.BreaksHisWord ->
            es'
                $"Rompiste {n} promesas y cumpliste {reading.Against} en los últimos {years} años."
                $"You broke {n} promises and kept {reading.Against} in the last {years} years."
        | ManagerTrait.GiantKiller ->
            es'
                $"Les ganaste {n} partidos a equipos mucho más grandes en los últimos {years} años."
                $"You won {n} matches against much bigger clubs in the last {years} years."
        | ManagerTrait.BigSpender ->
            es'
                $"En las últimas dos temporadas pagaste en pases el {n}%% del presupuesto anual de sueldos."
                $"In the last two seasons you paid {n}%% of the yearly wage budget in transfer fees."
        | ManagerTrait.Firefighter ->
            es'
                $"Agarraste {n} equipos entre los últimos {config.RescuePlaces} y no descendieron."
                $"You took over {n} clubs in the bottom {config.RescuePlaces} and kept them up."
        | ManagerTrait.Loyal ->
            es' $"Llevás {n} años en el mismo club." $"You have been at the same club for {n} years."
        | ManagerTrait.Wanderer ->
            es'
                $"Dirigiste {n} clubes en los últimos {config.WandererYears} años."
                $"You have managed {n} clubs in the last {config.WandererYears} years."
        | ManagerTrait.OneIdea ->
            let shape =
                ManagerTraits.shapes config gs
                |> List.tryHead
                |> Option.map (fst >> Formatters.formationLabel)
                |> Option.defaultValue missing

            es' $"Jugaste el {n}%% de los partidos con {shape}." $"You played {n}%% of your matches in a {shape}."
        | ManagerTrait.Reinventor ->
            es'
                $"Usaste en serio {n} esquemas distintos en los últimos {years} años."
                $"You have really used {n} different shapes in the last {years} years."
        | ManagerTrait.Winner ->
            es'
                $"Ganaste {n} títulos en los últimos {config.WinnerYears} años."
                $"You won {n} trophies in the last {config.WinnerYears} years."

    /// What the trait changes in one place, good or bad.
    let traitEffect (effect: TraitEffect) : string =
        let up = effect.Value > 0.0
        let share = percent effect.Value

        match effect.Channel with
        | TraitChannel.CrisisOffers ->
            if up then
                es' "Los clubes en crisis te buscan más." "Clubs in trouble look for you more."
            else
                es' "Los clubes en crisis te buscan menos." "Clubs in trouble look for you less."
        | TraitChannel.GiantOffers ->
            if up then
                es' "Los clubes más grandes te buscan más." "Bigger clubs look for you more."
            else
                es' "Los clubes más grandes te buscan menos." "Bigger clubs look for you less."
        | TraitChannel.OffersAbroad ->
            if up then
                es' "Te llegan más ofertas de otros países." "You get more offers from other countries."
            else
                es' "Te llegan menos ofertas de otros países." "You get fewer offers from other countries."
        | TraitChannel.SigningAppeal ->
            if up then
                es' "Los jugadores quieren venir a jugar con vos." "Players want to come and play for you."
            else
                es' "A los jugadores les cuesta más venir." "Players are less keen to join you."
        | TraitChannel.YoungSigningAppeal ->
            if up then
                es' "Los juveniles quieren venir a jugar con vos." "Young players want to come and play for you."
            else
                es' "A los juveniles les cuesta más venir." "Young players are less keen to join you."
        | TraitChannel.RenewalWage ->
            if up then
                es' $"Tus jugadores piden {share}%% más para renovar." $"Your players ask {share}%% more to renew."
            else
                es' $"Tus jugadores piden {share}%% menos para renovar." $"Your players ask {share}%% less to renew."
        | TraitChannel.PromiseWorth ->
            if up then
                es' "Una promesa tuya calma más." "A promise of yours is worth more."
            else
                es' "Una promesa tuya vale poco." "A promise of yours is worth little."
        | TraitChannel.SellerPrice ->
            if up then
                es' $"Los otros clubes te piden {share}%% más." $"Other clubs ask you {share}%% more."
            else
                es' $"Los otros clubes te piden {share}%% menos." $"Other clubs ask you {share}%% less."
        | TraitChannel.FansImpatience ->
            if up then
                es' "La hinchada perdona menos una derrota." "The supporters forgive a defeat less."
            else
                es' "La hinchada te tiene más paciencia." "The supporters are more patient with you."
        | TraitChannel.BoardImpatience ->
            if up then
                es' "La directiva perdona menos una derrota." "The board forgives a defeat less."
            else
                es' "La directiva te tiene más paciencia." "The board is more patient with you."
        | TraitChannel.RivalPlans ->
            if up then
                es' "Los rivales te preparan el partido más seguido." "Rivals plan against you more often."
            else
                es' "A los rivales les cuesta prepararte el partido." "Rivals find it harder to plan against you."
        | TraitChannel.Grievances ->
            if up then
                es' "Te llegan más quejas del plantel." "You hear more complaints from the squad."
            else
                es' "Te llegan menos quejas del plantel." "You hear fewer complaints from the squad."
        | TraitChannel.AcademyMatters ->
            if up then
                es' "Inferiores te consulta más seguido." "The academy comes to you more often."
            else
                es' "Inferiores te consulta menos." "The academy comes to you less often."

    /// What about him drew a club that wants him; empty when it was only his name.
    let offerReason (offer: JobOffer) : string option =
        offer.Because
        |> Option.map (fun who ->
            let name = traitName who
            es' $"Te buscan por lo que se dice de vos: «{name}»." $"They want you for what is said of you: “{name}”.")

    // ---- goals ---------------------------------------------------------------------------------------------

    let goalTitle (gs: GameState) (goal: CareerGoalKind) : string =
        match goal with
        | CareerGoalKind.BestFinish(club, _) ->
            es'
                $"Terminar con {clubName gs club} más arriba que nunca"
                $"Take {clubName gs club} to their best finish with you"
        | CareerGoalKind.WinPromotion club ->
            es' $"Ascender con {clubName gs club}" $"Win promotion with {clubName gs club}"
        | CareerGoalKind.WinLeague club ->
            es' $"Salir campeón de liga con {clubName gs club}" $"Win the league with {clubName gs club}"
        | CareerGoalKind.TitleCountries 1 -> es' "Ganar tu primer título" "Win your first title"
        | CareerGoalKind.TitleCountries 2 -> es' "Ganar un título en otro país" "Win a title in a second country"
        | CareerGoalKind.TitleCountries n ->
            es' $"Ganar títulos en {n} países distintos" $"Win titles in {n} different countries"
        | CareerGoalKind.AcademyInternational p ->
            es' $"Que {playerName gs p} llegue a la selección" $"See {playerName gs p} play for his country"
        | CareerGoalKind.BeatRival coach -> es' $"Ganarle a {staffName gs coach}" $"Beat {staffName gs coach}"
        | CareerGoalKind.AcademyDebuts n ->
            es' $"Llegar a {n} debuts de juveniles del club" $"Reach {n} debuts for academy players"
        | CareerGoalKind.BeatGiant(_, giant) -> es' $"Ganarle a {clubName gs giant}" $"Beat {clubName gs giant}"

    /// Where the goal stands today.
    let goalStatus (gs: GameState) (goal: CareerGoal) : string =
        let p = CareerGoals.progress gs goal

        match goal.Kind with
        | CareerGoalKind.BestFinish _ ->
            es'
                $"Hoy: puesto {p.Have} del país. Tenés que terminar {p.Need} o mejor."
                $"Today: number {p.Have} in the country. You have to finish {p.Need} or better."
        | CareerGoalKind.WinPromotion _ ->
            es' $"Hoy están en el puesto {p.Have} de la liga." $"Today you are number {p.Have} in the league."
        | CareerGoalKind.WinLeague _ -> es' $"Hoy están en el puesto {p.Have}." $"Today you are number {p.Have}."
        | CareerGoalKind.TitleCountries _ ->
            es'
                $"""{p.Have} de {p.Need} {times p.Need "país" "países"}."""
                $"""{p.Have} of {p.Need} {times p.Need "country" "countries"}."""
        | CareerGoalKind.AcademyInternational _ ->
            es' "Salió de tus inferiores y todavía no lo llamaron." "He came through your academy and has no caps yet."
        | CareerGoalKind.BeatRival coach ->
            let record =
                GameState.userManager gs
                |> Option.bind (fun user -> user.Mind.Rivals |> Map.tryFind coach)

            match record with
            | Some r ->
                es'
                    $"Te ganó {r.Lost} veces y vos a él {r.Won}."
                    $"He has beaten you {r.Lost} times and you have beaten him {r.Won}."
            | None -> ""
        | CareerGoalKind.AcademyDebuts _ ->
            let left = p.Need - p.Have
            es' $"""{times left "Te falta" "Te faltan"} {left}.""" $"{left} to go."
        | CareerGoalKind.BeatGiant _ ->
            es' "Todavía no le ganaste con este club." "You have not beaten them with this club yet."

    // ---- messages ------------------------------------------------------------------------------------------

    let private config = lazy ((CareerBalance.forSave None).World.Engine.Character)

    /// The tuning every page reads his character with. Difficulty does not touch it.
    let rules () : ManagerCharacterConfig = config.Force()

    let private effectsOf (who: ManagerTrait) =
        rules().TraitEffects
        |> List.filter (fun e -> e.Trait = who)
        |> List.map traitEffect
        |> String.concat " "

    /// News of himself as an inbox message: sender, subject and body.
    let noteMessage (gs: GameState) (note: CharacterNote) : struct (string * string * string) =
        let sender = es' "Tu carrera" "Your career"

        match note with
        | CharacterNote.AbilityRaised(ability, level) ->
            struct (sender,
                    es' $"{abilityName ability}: nivel {level}" $"{abilityName ability}: level {level}",
                    abilityEffect (rules ()) ability level)
        | CharacterNote.TraitEarned who ->
            struct (sender,
                    es'
                        $"Ahora sos conocido por algo: «{traitName who}»"
                        $"You are now known for something: “{traitName who}”",
                    effectsOf who)
        | CharacterNote.TraitLost who ->
            struct (sender,
                    es' $"Ya no se dice de vos: «{traitName who}»" $"No longer said of you: “{traitName who}”",
                    es'
                        "Hace tiempo que no das motivos, y la gente se olvida."
                        "You have not given people a reason for a while, and they forget.")
        | CharacterNote.GoalReached goal ->
            struct (sender,
                    es' $"Lo lograste: {goalTitle gs goal}" $"You did it: {goalTitle gs goal}",
                    es'
                        "Queda en la historia de tu carrera. Ya hay otra meta esperando en Tu carrera."
                        "It is now part of your career. Another goal is waiting in Your career.")
