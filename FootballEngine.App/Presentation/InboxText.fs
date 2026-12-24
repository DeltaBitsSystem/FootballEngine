namespace FootballEngine

open FootballEngine.Domain

/// What an inbox message reads as. Core stores each message as facts with ids; every word is chosen here, in the
/// career's language, so a message reads the same whichever language the save is opened in.
module InboxText =

    let private missing = "—"

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private clubName (gs: GameState) (id: ClubId) =
        gs.Clubs |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue missing

    let private playerName (gs: GameState) (id: PlayerId) =
        GameState.playerName gs id |> Option.defaultValue missing

    let private competitionName (gs: GameState) (id: CompetitionId) =
        gs.Competitions
        |> Map.tryFind id
        |> Option.map _.Name
        |> Option.defaultValue missing

    let private severityWord (severity: InjurySeverity) =
        match severity with
        | Minor -> es' "leve" "minor"
        | Moderate -> es' "moderada" "moderate"
        | Major -> es' "grave" "major"
        | Severe -> es' "muy grave" "severe"

    let private weeks (n: int) =
        match n with
        | 1 -> es' "1 semana" "1 week"
        | n -> es' $"{n} semanas" $"{n} weeks"

    let private list (lines: string list) = lines |> String.concat "\n"

    let situationOf (gs: GameState) (message: InboxMessage) : Situation option =
        gs.Situations
        |> List.tryFind (fun situation -> situation.MessageId = message.Id)

    let private situationText (gs: GameState) (situation: Situation) : struct (string * string * string) =
        let struct (subject, body) = SituationText.question gs situation.Kind

        let body =
            match situation.Resolved with
            | Some choice ->
                body
                + "\n\n"
                + SituationText.answered
                    gs
                    situation.Kind
                    choice
                    (situation.ResolvedOn |> Option.defaultValue situation.Created)
            | None -> body

        struct (SituationText.sender situation.Kind, subject, body)

    let private contentText (gs: GameState) (content: InboxContent) : struct (string * string * string) =
        let player = playerName gs
        let club = clubName gs
        let squad = es' "Gestión del plantel" "Squad management"
        let board = es' "Directiva" "Board"
        let desk = es' "Mesa de competición" "Competition desk"

        // What about him made the club ask, while the offer is still open.
        let because id =
            gs.JobOffers
            |> List.tryFind (fun o -> o.ClubId = id)
            |> Option.bind CharacterText.offerReason
            |> Option.map (fun line -> " " + line)
            |> Option.defaultValue ""

        match content with
        | InboxContent.Injury(id, severity, out) ->
            struct (es' "Cuerpo médico" "Medical department",
                    es' $"Lesión: {player id}" $"Injury: {player id}",
                    es'
                        $"{player id} sufrió una lesión {severityWord severity} y estará afuera unas {weeks out}."
                        $"{player id} has a {severityWord severity} injury and will be out for about {weeks out}.")
        | InboxContent.SeasonStart season ->
            struct (desk,
                    es' $"Arranca la temporada {season}" $"Season {season} begins",
                    es'
                        "Empieza una nueva temporada. La directiva espera ver al equipo competir desde la primera fecha."
                        "A new season is under way. The board expects the team to compete from the first match.")
        | InboxContent.TrainingWeek(improved, injured) ->
            let gains = improved |> List.map (fun (id, gain) -> $"• {player id}: +{gain}")

            let hurt =
                injured
                |> List.map (fun (id, severity, out) -> $"• {player id}: {severityWord severity}, {weeks out}")

            struct (es' "Cuerpo técnico" "Coaching staff",
                    es' "Resumen semanal de entrenamiento" "Weekly training summary",
                    list
                        [ if not gains.IsEmpty then
                              yield es' "Mejoraron:" "Improved:"
                              yield! gains
                          if not hurt.IsEmpty then
                              if not gains.IsEmpty then
                                  yield ""

                              yield es' "Lesionados:" "Injured:"
                              yield! hurt ])
        | InboxContent.SeasonDevelopment(season, improved) ->
            struct (es' "Cuerpo técnico" "Coaching staff",
                    es' $"Desarrollo de la temporada {season}" $"Season {season} development",
                    list
                        [ yield
                              es'
                                  "Estos jugadores progresaron durante la temporada:"
                                  "These players improved over the season:"
                          for id, gain in improved do
                              yield $"• {player id}: +{gain}" ])
        | InboxContent.Title(competition, season) ->
            let name = competitionName gs competition

            let journey =
                gs.Chronicle.Project
                |> Option.bind (fun p -> ProjectText.journey gs p.Club)
                |> Option.map (fun line -> " " + line)
                |> Option.defaultValue ""

            struct (desk,
                    es' $"{name}: campeones" $"{name}: champions",
                    es'
                        $"Temporada {season}: el club ganó {name}.{journey}"
                        $"Season {season}: the club won {name}.{journey}")
        | InboxContent.Promotion(id, season) ->
            let journey =
                ProjectText.journey gs id
                |> Option.map (fun line -> " " + line)
                |> Option.defaultValue ""

            struct (desk,
                    es' "Ascenso confirmado" "Promotion confirmed",
                    es'
                        $"Temporada {season}: {club id} ascendió según la tabla final.{journey}"
                        $"Season {season}: {club id} are promoted on the final table.{journey}")
        | InboxContent.StadiumOpened(id, work, seats) ->
            let subject, body = StadiumText.opened (club id) work seats
            struct (desk, subject, body)
        | InboxContent.Character note -> CharacterText.noteMessage gs note
        | InboxContent.ProjectMoment m -> ProjectText.momentMessage gs m
        | InboxContent.SeasonChapter(id, season) -> ProjectText.chapterMessage gs id season
        | InboxContent.Relegation(id, season) ->
            struct (desk,
                    es' "Descenso confirmado" "Relegation confirmed",
                    es'
                        $"Temporada {season}: {club id} descendió según la tabla final."
                        $"Season {season}: {club id} are relegated on the final table.")
        | InboxContent.ScoutingReport(id, (lo, hi), (plo, phi), confidence, academy) ->
            let academyLine =
                if academy then
                    es'
                        " También identificamos la cantera que lo formó; el informe dice cómo se compara."
                        " The academy that developed him has been identified; the report says how it compares."
                else
                    ""

            struct (es' "Departamento de scouting" "Scouting department",
                    es' $"Informe de scouting: {player id}" $"Scouting report: {player id}",
                    es'
                        $"El informe sobre {player id} está listo. Nivel actual {lo}–{hi}, potencial {plo}–{phi}, confianza {confidence} sobre 100.{academyLine} Abrí Scouting para leerlo."
                        $"The report on {player id} is ready. Current ability {lo}–{hi}, potential {plo}–{phi}, confidence {confidence} out of 100.{academyLine} Open Scouting to read it.")
        | InboxContent.JobOffer id when
            gs.JobOffers |> List.exists (fun o -> o.ClubId = id && o.Approach)
            || gs.Chronicle.Project
               |> Option.exists (fun p ->
                   p.Moments
                   |> List.exists (fun m ->
                       match m.Kind with
                       | MomentKind.Stayed(suitor, _) -> suitor = id
                       | _ -> false))
            ->
            let current =
                gs.Chronicle.Project |> Option.map _.ClubName |> Option.defaultValue missing

            struct (club id,
                    es' $"{club id} pregunta por vos" $"{club id} ask about you",
                    es'
                        $"La directiva de {club id} siguió tu trabajo. {ProjectText.approachReasons gs}{because id} Te ofrece el cargo de entrenador; aceptar significa dejar {current}. La oferta está en Club, Directiva."
                        $"The board of {club id} has followed your work. {ProjectText.approachReasons gs}{because id} They offer you the head coach job; taking it means leaving {current}. The offer is in Club, Board.")
        | InboxContent.JobOffer id ->
            struct (club id,
                    es' $"Oferta de trabajo: {club id}" $"Job offer: {club id}",
                    es'
                        $"La directiva de {club id} te quiere como entrenador.{because id} La oferta está abierta en Carrera."
                        $"The board of {club id} wants you as head coach.{because id} The offer is open in Career.")
        | InboxContent.NationalSquad id ->
            struct (club id,
                    es' $"Nombrado: {club id}" $"Appointed: {club id}",
                    es'
                        "Una selección solo juega en las fechas internacionales. La lista de convocados la hacés vos, en Convocatoria, y se cierra cuando el plantel se junta. Los lugares que dejes libres los llenan los que mejor llegan."
                        "A national squad plays only in the international windows. The call-up list is yours to make, in Call-ups, and it closes when the squad gathers. The places you leave open go to whoever is in the best shape.")
        | InboxContent.CallUpListCloses(id, gathers) ->
            let day = Formatters.dayDate gathers

            struct (club id,
                    es' $"La lista se cierra el {day}" $"The list closes on {day}",
                    es'
                        $"El plantel de {club id} se junta el {day}. Hasta ese día podés citar y dejar afuera a quien quieras. Los jugadores se acuerdan de quién los llamó por primera vez y de quién los dejó sin torneo."
                        $"The {club id} squad gathers on {day}. Until then you can call up or leave out whoever you want. Players remember who called them first and who left them out of a tournament.")
        | InboxContent.NationalReport(rising, injured) ->
            let name pid =
                GameState.playerName gs pid |> Option.defaultValue missing

            let climbing =
                rising
                |> List.map (fun (pid, gain) ->
                    let club =
                        gs.Players
                        |> Map.tryFind pid
                        |> Option.bind Player.clubOf
                        |> Option.map (fun id -> $", {clubName gs id}")
                        |> Option.defaultValue ""

                    $"{name pid} (+{gain}{club})")
                |> String.concat "; "

            let hurt = injured |> List.map name |> String.concat ", "

            let subject =
                match rising with
                | (first, _) :: _ -> es' $"{name first} viene creciendo" $"{name first} is growing"
                | [] -> es' "Hay lesionados que te importan" "Injuries that matter to you"

            struct (es' "Cuerpo técnico" "Coaching staff",
                    subject,
                    String.concat
                        " "
                        [ if not rising.IsEmpty then
                              es'
                                  $"Los que más crecieron esta temporada: {climbing}."
                                  $"Who has grown most this season: {climbing}."
                          if not injured.IsEmpty then
                              es' $"Lesionados: {hurt}." $"Injured: {hurt}." ])
        | InboxContent.ContractInDoubt id ->
            struct (board,
                    es' "Tu contrato se termina en junio" "Your contract ends in June",
                    es'
                        $"La directiva de {clubName gs id} todavía no te ofrece seguir. Si los resultados mejoran, vuelve a hablar con vos antes del final."
                        $"The board of {clubName gs id} is not offering you more time yet. If results improve, it will talk to you before the end.")
        | InboxContent.ContractEnded id ->
            struct (board,
                    es' $"Terminó tu contrato con {clubName gs id}" $"Your contract with {clubName gs id} is over",
                    es'
                        "Te vas libre. Los clubes que busquen entrenador se van a contactar con vos."
                        "You leave as a free man. Clubs looking for a manager will contact you.")
        | InboxContent.IncomingBid(buyer, id, fee) ->
            let growth =
                match gs.Chronicle.Project, gs.Players |> Map.tryFind id with
                | Some project, Some p ->
                    p.History
                    |> List.tryFind (fun spell -> spell.Club = project.Club && spell.Until.IsNone)
                    |> Option.filter (fun spell -> p.CurrentSkill - spell.SkillAtJoin >= 8)
                    |> Option.map (fun spell ->
                        es'
                            $" Llegó con nivel {spell.SkillAtJoin} y hoy tiene {p.CurrentSkill}: lo que creció con vos es lo que pagan."
                            $" He arrived at {spell.SkillAtJoin} and stands at {p.CurrentSkill} today: what he grew under you is what they are paying for.")
                    |> Option.defaultValue ""
                | _ -> ""

            struct (es' "Mesa de fichajes" "Transfer desk",
                    es' $"Oferta por {player id} de {club buyer}" $"Incoming offer: {player id} from {club buyer}",
                    es'
                        $"{club buyer} ofreció {Formatters.money fee} por {player id}.{growth} Respondé en Fichajes, pestaña Recibidas."
                        $"{club buyer} have bid {Formatters.money fee} for {player id}.{growth} Answer in Transfers, Incoming tab.")
        | InboxContent.BidBeaten(rival, id, fee, closes) ->
            struct (es' "Mesa de fichajes" "Transfer desk",
                    es'
                        $"{club rival} superó tu oferta por {player id}"
                        $"{club rival} have beaten your bid for {player id}",
                    es'
                        $"{club rival} puso {Formatters.money fee} por {player id}. Su club contesta el {Formatters.dayDate closes}. Podés mejorar tu oferta en Fichajes hasta ese día."
                        $"{club rival} have bid {Formatters.money fee} for {player id}. His club answers on {Formatters.dayDate closes}. You can raise your offer in Transfers until then.")
        | InboxContent.ClausePaid(buyer, id, fee, closes) ->
            struct (es' "Mesa de fichajes" "Transfer desk",
                    es' $"{club buyer} paga la cláusula de {player id}" $"{club buyer} pay {player id}'s release clause",
                    es'
                        $"{club buyer} puso los {Formatters.money fee} de la cláusula. No podés rechazarla: {player id} decide el {Formatters.dayDate closes}. Hasta ese día podés mejorarle el contrato para que se quede."
                        $"{club buyer} have put down the {Formatters.money fee} of the clause. You cannot refuse it: {player id} decides on {Formatters.dayDate closes}. Until then you can offer him better terms to stay.")
        | InboxContent.TalksAnswer(seller, id, stage) ->
            let subject =
                match stage with
                | NegotiationStage.CounterReceived _ ->
                    es' $"{club seller} pide más por {player id}" $"{club seller} want more for {player id}"
                | NegotiationStage.RejectedByClub _ ->
                    es' $"{club seller} dijo que no por {player id}" $"{club seller} said no over {player id}"
                | NegotiationStage.RejectedByPlayer _ ->
                    es' $"{player id} no quiere venir" $"{player id} does not want to come"
                | NegotiationStage.Agreed _ -> es' $"Fichaste a {player id}" $"You have signed {player id}"
                | _ -> es' $"Se cayó lo de {player id}" $"The {player id} deal is off"

            struct (es' "Mesa de fichajes" "Transfer desk", subject, MarketText.answer gs stage)
        | InboxContent.ContractRunningOut id ->
            struct (squad,
                    es' $"Contrato por vencer: {player id}" $"Contract running out: {player id}",
                    es'
                        $"El contrato de {player id} vence pronto y no hay renovación acordada."
                        $"{player id}'s contract expires soon and no renewal has been agreed.")
        | InboxContent.TransferRequest id ->
            struct (squad,
                    es' $"Pedido de salida: {player id}" $"Transfer request: {player id}",
                    es'
                        $"{player id} no está conforme y pidió que lo dejen salir del club."
                        $"{player id} is unhappy and has asked to be allowed to leave the club.")
        | InboxContent.Retirement(id, age) ->
            struct (squad,
                    es' $"Retiro: {player id}" $"Retirement: {player id}",
                    es'
                        $"{player id} se retiró del fútbol a los {age} años."
                        $"{player id} has retired from football at {age}.")
        | InboxContent.Award(kind, playerId, staffId, competition) ->
            let title = NewsText.awardWord kind
            let name = competitionName gs competition

            let winner =
                match playerId, staffId with
                | Some id, _ -> player id
                | None, Some id -> gs.Staff |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue missing
                | None, None -> es' "Tu club" "Your club"

            struct (desk,
                    $"{title}: {name}",
                    es' $"{winner} ganó el premio «{title}» en {name}." $"{winner} won the {title} award in {name}.")
        | InboxContent.BoardConcern ->
            struct (board,
                    es' "Preocupación de la directiva" "Board concern",
                    es'
                        "A la directiva le preocupan los últimos resultados y espera una reacción."
                        "The board is worried about recent results and expects a response.")
        | InboxContent.BoardUltimatum ->
            struct (board,
                    es' "Ultimátum de la directiva" "Board ultimatum",
                    es'
                        "Los resultados tienen que mejorar ya; la directiva evalúa cambiar de entrenador."
                        "Results must improve immediately; the board is considering a change of manager.")
        | InboxContent.Dismissed ->
            struct (board,
                    es' "Despedido" "Dismissed",
                    es'
                        "La directiva rescindió tu contrato. Los clubes que busquen entrenador se van a contactar con vos."
                        "The board has terminated your contract. Clubs looking for a manager will contact you.")
        | InboxContent.SituationOutcome(kind, choice, answered, result) ->
            let struct (subject, body) = SituationText.outcome gs kind choice answered result
            struct (SituationText.sender kind, subject, body)
        | InboxContent.Decision -> struct (squad, missing, missing)
        | InboxContent.Recorded(from, subject, body) -> struct (from, subject, body)

    /// Sender, subject and body.
    let text (gs: GameState) (message: InboxMessage) : struct (string * string * string) =
        match situationOf gs message with
        | Some situation -> situationText gs situation
        | None -> contentText gs message.Content
