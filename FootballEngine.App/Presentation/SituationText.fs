namespace FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World.Pulse

/// The words of the decisions the user is asked to make: what is asked, what each answer is known to cost before he
/// gives it, what he said, and how it turned out.
module SituationText =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private missing = "—"

    let private clubName (gs: GameState) (id: ClubId) =
        gs.Clubs |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue missing

    let private playerName (gs: GameState) (id: PlayerId) =
        GameState.playerName gs id |> Option.defaultValue missing

    let private together (names: string list) =
        match List.rev names with
        | [] -> missing
        | [ one ] -> one
        | last :: rest ->
            let first = rest |> List.rev |> String.concat ", "
            es' $"{first} y {last}" $"{first} and {last}"

    let sender (kind: SituationKind) : string =
        match kind with
        | SituationKind.JournalistTip _
        | SituationKind.RivalTalks _ -> es' "Prensa" "Press desk"
        | SituationKind.BoardOffer _
        | SituationKind.ContractTalks _
        | SituationKind.BoardNeedsSale _ -> es' "Directiva" "Board"
        | SituationKind.YouthPlea _
        | SituationKind.VeteranMentor _
        | SituationKind.StaffRequest _ -> es' "Inferiores" "Academy"
        | SituationKind.ClubWantsRest _ -> es' "Otro club" "Another club"
        | SituationKind.AsksForCallUp _ -> es' "Selección" "National squad"
        | SituationKind.CountryWants _
        | SituationKind.SupportersWant _
        | SituationKind.SupportersAgainst _ -> es' "Hinchada" "Supporters"
        | SituationKind.WageDemand _
        | SituationKind.FamilyLeave _
        | SituationKind.PlayingTimeDemand _
        | SituationKind.StarWantsMove _
        | SituationKind.MovePromiseCalled _
        | SituationKind.TeammatesFallOut _
        | SituationKind.IdolFarewell _
        | SituationKind.HomesickForeigner _
        | SituationKind.TrialRequest _
        | SituationKind.DressingRoomSplit _ -> es' "Vestuario" "Dressing room"

    /// Subject and body of the question.
    let question (gs: GameState) (kind: SituationKind) : struct (string * string) =
        let player = playerName gs
        let club = clubName gs

        match kind with
        | SituationKind.WageDemand p ->
            struct (es' $"{player p} pide que le mejores el contrato" $"{player p} wants a better contract",
                    es'
                        "Creció mucho desde que firmó y cobra menos que otros de su nivel. Quiere saber qué pensás hacer."
                        "He has improved a lot since he signed and earns less than others at his level. He wants to know what you plan to do.")
        | SituationKind.FamilyLeave p ->
            struct (es' $"{player p} pide unos días con su familia" $"{player p} asks for time with his family",
                    es'
                        "Anda bajo de ánimo y quiere pasar una semana en su casa. Si se la das, se pierde el próximo partido."
                        "His morale is low and he wants a week at home. If you give it to him he misses the next match.")
        | SituationKind.JournalistTip(opponent, fixture) ->
            struct (es'
                        $"Un periodista sabe cómo va a jugar {club opponent}"
                        $"A journalist knows how {club opponent} will play",
                    es'
                        $"El técnico nuevo de {club opponent} ya tiene el equipo para el {Formatters.shortDate fixture}. El periodista te lo cuenta, pero se puede saber de dónde salió."
                        $"The new coach of {club opponent} has settled his side for {Formatters.shortDate fixture}. The journalist will tell you, but it may come out where you got it.")
        | SituationKind.BoardOffer _ ->
            struct (es' "La directiva ofrece plata si apuntás más alto" "The board offers money for a higher target",
                    es'
                        "Está conforme con tu trabajo. Pone más presupuesto de fichajes si aceptás un objetivo un escalón más alto."
                        "It is happy with your work. It will add to the transfer budget if you accept a target one step higher.")
        | SituationKind.YouthPlea p ->
            struct (es' $"Hay que decidir el futuro de {player p}" $"{player p} needs an answer about his future",
                    es'
                        "Ya tiene edad para firmar su primer contrato. Podés subirlo, dejarlo un año más en inferiores o dejarlo libre."
                        "He is old enough to sign his first contract. You can promote him, keep him in the academy one more year, or release him.")
        | SituationKind.PlayingTimeDemand p ->
            struct (es' $"{player p} pide minutos" $"{player p} wants to play",
                    es'
                        "Lleva semanas sin jugar y quiere saber si contás con él."
                        "He has gone weeks without playing and wants to know if he is in your plans.")
        | SituationKind.StarWantsMove(p, suitor) ->
            struct (es'
                        $"{club suitor} quiere a {player p}, y él quiere ir"
                        $"{club suitor} want {player p}, and he wants to go",
                    es'
                        $"{club suitor} está dispuesto a pagar lo que vale. {player p} siente que es su momento y te pide que lo dejes ir."
                        $"{club suitor} are ready to pay what he is worth. {player p} feels this is his moment and asks you to let him go.")
        | SituationKind.MovePromiseCalled(p, suitor) ->
            struct (es' $"{player p} viene a buscar lo que le prometiste" $"{player p} has come for what you promised",
                    es'
                        $"Le dijiste que este verano lo dejabas ir. {club suitor} está en la puerta y él se acuerda de tus palabras."
                        $"You told him he could leave this summer. {club suitor} are at the door and he remembers what you said.")
        | SituationKind.TeammatesFallOut(a, b) ->
            struct (es' $"{player a} y {player b} se pelearon" $"{player a} and {player b} have fallen out",
                    es'
                        $"Se cruzaron en el entrenamiento y no se hablan. {player a} fue el que empezó. El grupo espera a ver qué hacés."
                        $"They clashed in training and are not speaking. {player a} started it. The group is waiting to see what you do.")
        | SituationKind.IdolFarewell p ->
            let matches =
                gs.Players
                |> Map.tryFind p
                |> Option.bind (fun q -> q.History |> List.tryFind (fun s -> s.Club = gs.UserClubId))
                |> Option.map _.Appearances
                |> Option.defaultValue 0

            struct (es' $"{player p} pregunta cómo termina esto" $"{player p} asks how this ends",
                    es'
                        $"Jugó {matches} partidos en el club y su contrato se termina. Quiere un año más o, por lo menos, despedirse adentro de la cancha."
                        $"He has played {matches} matches for the club and his contract is ending. He wants one more year or, at least, a goodbye on the pitch.")
        | SituationKind.ContractTalks c ->
            struct (es' $"{club c} quiere que sigas" $"{club c} want you to stay",
                    es'
                        "Tu contrato se termina en junio. La directiva te ofrece seguir. Si preferís terminarlo, te vas libre a buscar otro lugar."
                        "Your contract ends in June. The board offers you more time. If you would rather see it out, you leave free to look elsewhere.")
        | SituationKind.ClubWantsRest(p, c) ->
            let condition =
                gs.Players
                |> Map.tryFind p
                |> Option.map (fun q -> $" ({q.Fitness.Condition}%%)")
                |> Option.defaultValue ""

            struct (es' $"{club c} pide que no lleves a {player p}" $"{club c} ask you not to call {player p}",
                    es'
                        $"Viene muy cargado de partidos{condition} y su técnico teme que se rompa. Si lo dejás descansar, vas sin él a la próxima fecha."
                        $"He has played too much{condition} and his coach fears an injury. If you let him rest, you go without him to the next window.")
        | SituationKind.AsksForCallUp p ->
            let caps = SituationTerms.caps gs p

            struct (es' $"{player p} quiere volver a la selección" $"{player p} wants his place back",
                    es'
                        $"Jugó {caps} veces con esa camiseta y hoy no entra en tu lista. Te llamó para saber si todavía contás con él."
                        $"He has worn the shirt {caps} times and is not on your list today. He called to ask if you still count on him.")
        | SituationKind.CountryWants p ->
            let age =
                gs.Players
                |> Map.tryFind p
                |> Option.map (Player.age gs.CurrentDate >> Formatters.years)
                |> Option.defaultValue missing

            struct (es' $"Todos hablan de {player p}" $"Everyone is talking about {player p}",
                    es'
                        $"Tiene {age} y la gente lo pide en la selección. Llevarlo es sacarle el lugar a uno más hecho."
                        $"He is {age} and people want him in the national squad. Taking him means leaving out somebody more proven.")
        | SituationKind.HomesickForeigner p ->
            struct (es' $"{player p} no se adapta" $"{player p} is not settling",
                    es'
                        "Es su primer año en el país, está solo y se le nota en la cara. Preguntó si hay algo que el club pueda hacer."
                        "It is his first year in the country, he is on his own and it shows. He asked if the club can do anything.")
        | SituationKind.VeteranMentor(veteran, prospect) ->
            struct (es'
                        $"{player veteran} se ofrece a guiar a {player prospect}"
                        $"{player veteran} offers to guide {player prospect}",
                    es'
                        $"Dice que el pibe tiene condiciones y que él le puede enseñar a estar tranquilo en la cancha. A cambio quiere un año más de contrato."
                        $"He says the boy has talent and that he can teach him to stay calm on the pitch. In return he wants one more year of contract.")
        | SituationKind.SupportersWant p ->
            struct (es' $"La hinchada pide a {player p}" $"The supporters want {player p}",
                    es'
                        $"El equipo no gana y en la tribuna cantan el nombre de {player p}, que no está jugando."
                        $"The team is not winning and the stand is singing for {player p}, who is not playing.")
        | SituationKind.SupportersAgainst p ->
            struct (es' $"La hinchada silba a {player p}" $"The supporters are booing {player p}",
                    es'
                        $"El equipo no gana y la tribuna encontró un culpable. {player p} es titular y lo escucha cada vez que toca la pelota."
                        $"The team is not winning and the stand has found someone to blame. {player p} is a regular and hears it every time he touches the ball.")
        | SituationKind.BoardNeedsSale(_, p) ->
            struct (es' "La directiva pide una venta" "The board asks for a sale",
                    es'
                        $"La caja no alcanza para los próximos meses. La directiva propone vender a {player p}, que no es de los mejores tres y tiene mercado."
                        $"The cash will not cover the coming months. The board suggests selling {player p}, who is not one of your best three and would find a buyer.")
        | SituationKind.RivalTalks(opponent, fixture) ->
            struct (es'
                        $"El técnico de {club opponent} habló antes del partido"
                        $"The {club opponent} coach has been talking about you",
                    es'
                        $"Dijo que el {Formatters.shortDate fixture} van a ganar caminando. Los periodistas te esperan en la puerta."
                        $"He said they will win at a walk on {Formatters.shortDate fixture}. The reporters are waiting for you at the door.")
        | SituationKind.TrialRequest p ->
            struct (es' $"{player p} pide una prueba" $"{player p} asks for a trial",
                    es'
                        "Jugó en el club, hoy no tiene equipo y todavía se siente bien. Acepta cobrar poco hasta que termine la temporada."
                        "He used to play here, has no club today and still feels fit. He will take a low wage until the season ends.")
        | SituationKind.StaffRequest p ->
            struct (es' $"{player p} quiere trabajar en inferiores" $"{player p} wants a job in the academy",
                    es'
                        "Se retiró hace poco y quiere volver al club a formar juveniles. La gente lo quiere."
                        "He retired recently and wants to come back to the club to coach youngsters. The supporters like him.")
        | SituationKind.DressingRoomSplit voices ->
            let names = voices |> List.map player |> together

            struct (es' "El vestuario se partió" "The dressing room has split",
                    es'
                        $"{names} ya no confían en vos y se lo dicen al resto. Si no hacés nada, se extiende."
                        $"{names} no longer trust you and are telling the others. If you do nothing, it spreads.")

    /// The button. Where the matter is about more than one person, or about somebody only the body of the question
    /// names, the button says who it touches.
    let choice (gs: GameState) (kind: SituationKind) (choice: SituationChoice) : string =
        let person (index: int) =
            SituationRules.people kind
            |> List.tryItem index
            |> Option.bind (GameState.playerName gs)

        // Two brothers in one quarrel need more than the surname they share.
        let label (name: string option) (other: string option) =
            match name, other with
            | Some name, Some other when Formatters.familyName name = Formatters.familyName other -> name
            | Some name, _ -> Formatters.familyName name
            | None, _ -> missing

        let first = label (person 0) (person 1)
        let second = label (person 1) (person 0)

        match choice with
        | SituationChoice.RaiseSalary -> es' "Subirle el sueldo" "Raise his wage"
        | SituationChoice.PromiseNextSummer -> es' "Prometerle otro contrato" "Promise him a new contract"
        | SituationChoice.RefuseDemand -> es' "Decirle que no" "Say no"
        | SituationChoice.GrantLeave -> es' "Darle la semana" "Give him the week"
        | SituationChoice.RefuseLeave -> es' "Negársela" "Refuse"
        | SituationChoice.AcceptTip -> es' "Escuchar al periodista" "Hear the journalist out"
        | SituationChoice.DeclineTip -> es' "No meterse" "Stay out of it"
        | SituationChoice.AcceptBoardTerms -> es' "Aceptar plata y objetivo" "Take money and target"
        | SituationChoice.KeepObjective -> es' "Seguir como estamos" "Leave things as they are"
        | SituationChoice.PromoteNow -> es' "Subirlo al primer equipo" "Promote him now"
        | SituationChoice.KeepInAcademy -> es' "Un año más en inferiores" "One more academy year"
        | SituationChoice.LetGo -> es' "Dejarlo libre" "Release him"
        | SituationChoice.PromisePlayingTime -> es' "Prometerle minutos" "Promise him matches"
        | SituationChoice.ExplainSquadRole -> es' "Explicarle su lugar" "Explain his place"
        | SituationChoice.OfferLoanOrSale -> es' "Ponerlo en venta" "Put him up for sale"
        | SituationChoice.AcceptMove -> es' "Dejarlo ir ahora" "Let him go now"
        | SituationChoice.PromiseMoveNextSummer -> es' "Prometérselo para el verano" "Promise him next summer"
        | SituationChoice.BlockMove -> es' "No dejarlo ir" "Keep him"
        | SituationChoice.HonourMovePromise -> es' "Cumplir y dejarlo ir" "Keep your word"
        | SituationChoice.GoBackOnMove -> es' "Echarte atrás" "Go back on it"
        | SituationChoice.BackFirst -> es' $"Bancar a {first}" $"Back {first}"
        | SituationChoice.BackSecond -> es' $"Bancar a {second}" $"Back {second}"
        | SituationChoice.SitThemDown -> es' "Sentarlos a hablar" "Sit them down to talk"
        | SituationChoice.GiveLastYear -> es' "Darle un año más" "Give him one more year"
        | SituationChoice.PrepareFarewell -> es' "Prometerle una despedida" "Promise him a farewell"
        | SituationChoice.DenyFarewell -> es' "Decirle que se terminó" "Tell him it is over"
        | SituationChoice.PayForSettling -> es' "Traerle a la familia" "Bring his family over"
        | SituationChoice.GiveTimeAtHome -> es' "Darle unos días en su país" "Give him time at home"
        | SituationChoice.SendHome -> es' "Buscarle otro club" "Find him another club"
        | SituationChoice.PairWithVeteran -> es' $"Renovarle a {first}" $"Renew {first}"
        | SituationChoice.PayACoach -> es' $"Un entrenador para {second}" $"A coach for {second}"
        | SituationChoice.DeclineMentor -> es' $"Agradecerle a {first}" $"Thank {first}, but no"
        | SituationChoice.GiveHimARun -> es' $"Darle minutos a {first}" $"Give {first} matches"
        | SituationChoice.KeepTheEleven -> es' "Seguir con los mismos" "Stay with the same side"
        | SituationChoice.TakeHimOut -> es' $"Sacar a {first}" $"Leave {first} out"
        | SituationChoice.StandByHim -> es' $"Bancar a {first}" $"Stand by {first}"
        | SituationChoice.AgreeToSell -> es' $"Poner en venta a {first}" $"Put {first} up for sale"
        | SituationChoice.AskForTime -> es' "Pedir tiempo" "Ask for time"
        | SituationChoice.RefuseToSell -> es' $"No vender a {first}" $"Do not sell {first}"
        | SituationChoice.AnswerBack -> es' "Contestarle al técnico" "Answer their coach"
        | SituationChoice.StayQuiet -> es' "No decir nada" "Say nothing"
        | SituationChoice.PraiseRival -> es' "Elogiar al rival" "Praise the rival"
        | SituationChoice.GiveTrial -> es' "Probarlo" "Give him the trial"
        | SituationChoice.TurnAway -> es' "Decirle que no" "Turn him away"
        | SituationChoice.OfferStaffJob -> es' "Darle el trabajo" "Give him the job"
        | SituationChoice.DeclineStaffJob -> es' "Decirle que no hay lugar" "Tell him there is no room"
        | SituationChoice.HoldMeeting -> es' "Hablar con todos" "Talk to everyone"
        | SituationChoice.BackTheVoice -> es' $"Darle la razón a {first}" $"Side with {first}"
        | SituationChoice.ShowTheDoor -> es' $"Poner en venta a {first}" $"Put {first} up for sale"
        | SituationChoice.ExtendStay -> es' "Firmar y seguir" "Sign and stay"
        | SituationChoice.SeeItOut -> es' "Irme en junio" "Leave in June"
        | SituationChoice.SpareHim -> es' "Dejarlo descansar" "Let him rest"
        | SituationChoice.CallHimAnyway -> es' "Llevarlo igual" "Call him anyway"
        | SituationChoice.PromiseCallUp -> es' "Prometerle la próxima" "Promise him the next one"
        | SituationChoice.LeaveHimOut -> es' "Decirle que hoy no" "Tell him not today"
        | SituationChoice.CallHimUp -> es' $"Citar a {first}" $"Call up {first}"
        | SituationChoice.NotYet -> es' "Todavía no" "Not yet"

    let private lasting = 7

    /// What is known about an answer before it is given. The figures are the ones the answer will use, and what only
    /// time can tell is said to be so.
    let consequence
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (gs: GameState)
        (kind: SituationKind)
        (choice: SituationChoice)
        : string =
        let config = engine.Situations
        let player = playerName gs

        let price =
            SituationTerms.cost engine pulse gs kind choice
            |> Option.map Formatters.money
            |> Option.defaultValue missing

        let gain =
            SituationTerms.income engine gs kind choice
            |> Option.map Formatters.money
            |> Option.defaultValue missing

        let weeks (days: int) =
            int (round (float days / float lasting))

        match choice with
        | SituationChoice.RaiseSalary ->
            es' $"Cuesta {price} más por año. Levanta el ánimo." $"Costs {price} more a year. Lifts his morale."
        | SituationChoice.PromiseNextSummer ->
            es'
                "No cuesta nada hoy. Si no le renovás antes de julio, lo va a recordar."
                "Costs nothing today. If you have not renewed his contract by July, he will remember it."
        | SituationChoice.RefuseDemand -> es' "Se enoja y puede pedir irse." "He will be angry and may ask to leave."
        | SituationChoice.GrantLeave ->
            es' "Se pierde un partido. Te lo agradece." "He misses one match. He will be grateful."
        | SituationChoice.RefuseLeave ->
            es'
                "Lo tenés para el próximo partido. Él lo va a recordar y a los más grandes no les gusta."
                "You have him for the next match. He will remember it and the senior players will not like it."
        | SituationChoice.AcceptTip ->
            es'
                "Ves el equipo rival antes del partido. Si se filtra, la hinchada lo toma mal."
                "You see their side before the match. If it leaks, the supporters take it badly."
        | SituationChoice.DeclineTip -> es' "No cambia nada." "Nothing changes."
        | SituationChoice.AcceptBoardTerms ->
            es'
                $"Suma {gain} al presupuesto de fichajes. El objetivo sube un escalón."
                $"Adds {gain} to the transfer budget. The target goes up one step."
        | SituationChoice.KeepObjective -> es' "Mismo objetivo, misma plata." "Same target, same money."
        | SituationChoice.PromoteNow ->
            es'
                "Firma por tres años y ocupa un lugar en el plantel."
                "He signs for three years and takes a squad place."
        | SituationChoice.KeepInAcademy -> es' "Sigue creciendo sin minutos." "He keeps growing without matches."
        | SituationChoice.LetGo ->
            es'
                "Se va gratis hoy. Lo va a recordar por años."
                "He leaves for free today. He will remember it for years."
        | SituationChoice.PromisePlayingTime
        | SituationChoice.GiveHimARun ->
            es'
                $"Tiene que jugar {config.PlayingTimeMatches} partidos en {config.PlayingTimeDays} días. Si no, pide irse y lo va a recordar."
                $"He has to play {config.PlayingTimeMatches} matches in {config.PlayingTimeDays} days. If not, he asks to leave and will remember it."
        | SituationChoice.ExplainSquadRole ->
            es' "Baja un poco el ánimo. No te compromete." "His morale drops a little. It commits you to nothing."
        | SituationChoice.OfferLoanOrSale
        | SituationChoice.SendHome ->
            es'
                "Queda en el mercado hasta que alguien venga. Te lo agradece."
                "He is on the market until somebody comes. He will be grateful."
        | SituationChoice.AcceptMove ->
            es'
                $"Entran {gain}. La hinchada lo sufre y perdés a uno de los mejores."
                $"Brings in {gain}. The supporters feel it and you lose one of your best."
        | SituationChoice.PromiseMoveNextSummer ->
            es'
                "Se queda tranquilo esta temporada. El próximo verano va a venir a cobrarse la promesa."
                "He settles for this season. Next summer he will come for what you promised."
        | SituationChoice.BlockMove ->
            es'
                $"Se queda, enojado. En unas {weeks config.MoveReviewDays} semanas se ve si lo superó. Lo va a recordar."
                $"He stays, and he is angry. In about {weeks config.MoveReviewDays} weeks you will see if he got over it. He will remember it."
        | SituationChoice.HonourMovePromise ->
            es'
                $"Entran {gain}. Lo perdés, y todos ven que cumplís."
                $"Brings in {gain}. You lose him, and he knows your word is good."
        | SituationChoice.GoBackOnMove ->
            es'
                "Se queda a la fuerza. No te va a creer otra promesa."
                "He stays against his will. He will not believe another promise."
        | SituationChoice.BackFirst
        | SituationChoice.BackSecond ->
            let backed, other =
                match kind, choice with
                | SituationKind.TeammatesFallOut(a, b), SituationChoice.BackFirst -> player a, player b
                | SituationKind.TeammatesFallOut(a, b), _ -> player b, player a
                | _ -> missing, missing

            es' $"Ganás a {backed}. {other} lo va a recordar." $"You win {backed} over. {other} will remember it."
        | SituationChoice.SitThemDown ->
            let leader = SituationTerms.bestLeader (SituationRules.people kind) gs

            let help =
                if leader >= config.MentorLeadership then
                    es' "Tenés un líder en el grupo que ayuda." "You have a leader in the group who will help."
                else
                    es' "Nadie en el grupo te ayuda mucho." "Nobody in the group will be of much help."

            es' $"Puede arreglarse o empeorar para los dos. {help}" $"It may mend, or get worse for both. {help}"
        | SituationChoice.GiveLastYear ->
            es'
                $"Cuesta {price}, el sueldo de otra temporada, por alguien que ya baja."
                $"Costs {price}, another season of wages, for somebody past his best."
        | SituationChoice.PrepareFarewell ->
            es'
                $"Tiene que jugar {config.FarewellMatches} partidos más. Si no juega, él y la hinchada lo van a recordar."
                $"He has to play {config.FarewellMatches} more matches. If he does not, he and the supporters will remember it."
        | SituationChoice.DenyFarewell ->
            es'
                "Te libera el lugar y el sueldo. La hinchada no lo perdona y él tampoco."
                "Frees his place and his wage. The supporters will not forgive it and neither will he."
        | SituationChoice.PayForSettling -> es' $"Cuesta {price}. Suele funcionar." $"Costs {price}. It usually works."
        | SituationChoice.GiveTimeAtHome ->
            es'
                $"Se pierde {config.TimeAtHomeMatches} partidos. Puede volver mejor o igual."
                $"He misses {config.TimeAtHomeMatches} matches. He may come back better, or the same."
        | SituationChoice.PairWithVeteran ->
            es'
                $"Cuesta {price}, un año más de su sueldo. El pibe aprende más así, si {together (SituationRules.people kind |> List.truncate 1 |> List.map player)} no se va antes."
                $"Costs {price}, one more year of his wage. The boy learns most this way, if {together (SituationRules.people kind |> List.truncate 1 |> List.map player)} does not leave first."
        | SituationChoice.PayACoach ->
            es'
                $"Cuesta {price}. El pibe aprende menos y al veterano le duele."
                $"Costs {price}. The boy learns less and the veteran is hurt."
        | SituationChoice.DeclineMentor -> es' "Gratis. Al veterano le duele." "Free. The veteran is hurt."
        | SituationChoice.KeepTheEleven ->
            es'
                $"No cambiás nada. En {weeks config.SupportersDays} semanas los resultados te dan la razón, o no."
                $"You change nothing. In {weeks config.SupportersDays} weeks the results prove you right, or wrong."
        | SituationChoice.TakeHimOut ->
            es'
                $"La hinchada se calma si no juega en {weeks config.SupportersDays} semanas. Él lo va a recordar."
                $"The supporters calm down if he stays out for {weeks config.SupportersDays} weeks. He will remember it."
        | SituationChoice.StandByHim ->
            es'
                $"Él te lo agradece. En {weeks config.SupportersDays} semanas los resultados te dan la razón, o no."
                $"He will be grateful. In {weeks config.SupportersDays} weeks the results prove you right, or wrong."
        | SituationChoice.AgreeToSell ->
            es'
                $"Pedirían unos {gain}. Tenés {weeks config.BoardSaleDays} semanas para vender."
                $"The asking price is about {gain}. You have {weeks config.BoardSaleDays} weeks to sell."
        | SituationChoice.AskForTime ->
            es'
                $"La directiva pierde un poco de confianza. Tenés {weeks config.BoardSaleDays} semanas para ordenar la caja."
                $"The board loses a little confidence. You have {weeks config.BoardSaleDays} weeks to put the cash in order."
        | SituationChoice.RefuseToSell ->
            es'
                "La directiva pierde bastante confianza y cierra el presupuesto de fichajes."
                "The board loses a good deal of confidence and closes the transfer budget."
        | SituationChoice.AnswerBack ->
            es'
                "El plantel se enciende. Si perdés, la hinchada te lo recuerda."
                "The squad gets fired up. If you lose, the supporters will remind you."
        | SituationChoice.StayQuiet ->
            es' "Nada que lamentar. La hinchada esperaba algo." "Nothing to regret. The supporters expected something."
        | SituationChoice.PraiseRival ->
            es'
                "A la hinchada no le gusta. Si perdés, duele menos."
                "The supporters do not like it. If you lose, it hurts less."
        | SituationChoice.GiveTrial ->
            es'
                $"Cuesta {price} por año, hasta junio. Si no juega {config.TrialMatches} partidos, se va dolido."
                $"Costs {price} a year, until June. If he does not play {config.TrialMatches} matches, he leaves hurt."
        | SituationChoice.TurnAway -> es' "Gratis. Lo va a recordar." "Free. He will remember it."
        | SituationChoice.OfferStaffJob ->
            es'
                $"Cuesta {price} por año. Trabaja con los juveniles."
                $"Costs {price} a year. He works with the youngsters."
        | SituationChoice.DeclineStaffJob ->
            es' "Gratis. A la hinchada no le gusta." "Free. The supporters do not like it."
        | SituationChoice.HoldMeeting ->
            es'
                "Puede unirlos o terminar de romper el grupo. Depende de cómo manejás a la gente."
                "It may bring them together or break the group for good. It depends on how you handle people."
        | SituationChoice.BackTheVoice ->
            let voice, others =
                match SituationRules.people kind |> List.map player with
                | first :: rest -> first, together rest
                | [] -> missing, missing

            es'
                $"Recuperás a {voice}. {others} lo ven como una traición."
                $"You win {voice} back. {others} see it as a betrayal."
        | SituationChoice.ShowTheDoor ->
            let voice =
                SituationRules.kindPlayer kind
                |> Option.map player
                |> Option.defaultValue missing

            es'
                $"{voice} va al mercado. Si en {weeks config.SplitReviewDays} semanas sigue acá, es peor."
                $"{voice} goes on the market. If he is still here in {weeks config.SplitReviewDays} weeks, it gets worse."
        | SituationChoice.ExtendStay ->
            es' $"Son {config.ContractTalksYears} temporadas más." $"It is {config.ContractTalksYears} more seasons."
        | SituationChoice.SeeItOut ->
            es'
                "Dirigís hasta junio y quedás libre. Las ofertas llegan según tu nombre."
                "You stay in charge until June and leave free. Offers come according to your name."
        | SituationChoice.SpareHim ->
            es'
                "No va a la próxima fecha. Si perdés sin él, te lo van a decir."
                "He misses the next window. If you lose without him, you will hear about it."
        | SituationChoice.CallHimAnyway ->
            es'
                "Va aunque esté cansado. Si se lesiona, la gente te lo cobra."
                "He goes, tired as he is. If he gets hurt, people will hold it against you."
        | SituationChoice.PromiseCallUp ->
            es'
                "Entra en la próxima lista y tiene que jugar. Si no juega, le mentiste."
                "He is on the next list and he has to play. If he does not, you lied to him."
        | SituationChoice.LeaveHimOut ->
            es'
                "Le duele, pero sabe dónde está parado. Podés citarlo más adelante."
                "It hurts him, but he knows where he stands. You can still call him later."
        | SituationChoice.CallHimUp ->
            es'
                "Entra en la próxima lista. La gente quiere verlo en la cancha, no en el banco."
                "He is on the next list. People want to see him on the pitch, not on the bench."
        | SituationChoice.NotYet ->
            es'
                "A la gente no le gusta, pero el lugar queda para otro."
                "People do not like it, but the place stays with somebody else."

    /// What a settled question shows under it: the answer and its day.
    let answered (gs: GameState) (kind: SituationKind) (choiceMade: SituationChoice) (date: DateTime) : string =
        let label = choice gs kind choiceMade
        es' $"Tu respuesta, {Formatters.fullDate date}: {label}." $"Your answer, {Formatters.fullDate date}: {label}."

    /// Subject and body of what came of an answer. The body opens with the day and the answer it comes from.
    let outcome
        (gs: GameState)
        (kind: SituationKind)
        (made: SituationChoice)
        (date: DateTime)
        (result: SituationResult)
        : struct (string * string) =
        let player = playerName gs
        let well = result = SituationResult.WentWell

        let who = SituationRules.people kind |> List.map player
        let first = who |> List.tryHead |> Option.defaultValue missing
        let second = who |> List.tryItem 1 |> Option.defaultValue missing

        let struct (subject, body) =
            match kind with
            | SituationKind.WageDemand _ when well ->
                struct (es' $"{first} tiene su contrato" $"{first} has his contract",
                        es'
                            "Le renovaste como habías dicho. Sabe que tu palabra vale."
                            "You renewed his contract as you said. He knows your word is good.")
            | SituationKind.WageDemand _ ->
                struct (es' $"{first} sigue esperando el contrato" $"{first} is still waiting for his contract",
                        es'
                            "Llegó julio y no hubo renovación. Dice que le mentiste."
                            "July came without new terms. He says you lied to him.")
            | SituationKind.JournalistTip _ when well ->
                struct (es' "Lo del periodista quedó entre ustedes" "The journalist kept quiet",
                        es'
                            "Nadie se enteró de dónde sacaste el equipo rival."
                            "Nobody learned where you got their side from.")
            | SituationKind.JournalistTip _ ->
                struct (es' "Se filtró lo del periodista" "The tip has leaked",
                        es'
                            "Se supo que tenías el equipo rival antes del partido. A la hinchada no le gustó."
                            "It came out that you had their side before the match. The supporters did not like it.")
            | SituationKind.PlayingTimeDemand _ when well ->
                struct (es' $"{first} jugó, como le dijiste" $"{first} played, as you said",
                        es'
                            "Tuvo sus minutos y no volvió a quejarse."
                            "He got his matches and has not complained since.")
            | SituationKind.PlayingTimeDemand _ ->
                struct (es' $"{first} no jugó y quiere irse" $"{first} did not play and wants to leave",
                        es'
                            "Pasó el plazo sin los minutos prometidos. Pidió salir."
                            "The time ran out without the matches you promised. He has asked to leave.")
            | SituationKind.StarWantsMove _
            | SituationKind.MovePromiseCalled _ when well ->
                struct (es' $"{first} superó lo del traspaso" $"{first} has got over the move",
                        es'
                            "Volvió a estar contento y no pide más salir."
                            "He is happy again and no longer asks to leave.")
            | SituationKind.StarWantsMove _
            | SituationKind.MovePromiseCalled _ ->
                struct (es' $"{first} no te perdona" $"{first} has not forgiven you",
                        es'
                            "Sigue pensando en lo que se perdió. Pidió formalmente que lo vendas."
                            "He still thinks about what he missed. He has formally asked to be sold.")
            | SituationKind.TeammatesFallOut _ when well ->
                struct (es' $"{first} y {second} hicieron las paces" $"{first} and {second} have made up",
                        es'
                            "La charla sirvió. Se los ve bien en los entrenamientos."
                            "The talk worked. They look fine in training.")
            | SituationKind.TeammatesFallOut _ ->
                struct (es' $"{first} y {second} volvieron a pelearse" $"{first} and {second} have clashed again",
                        es'
                            "La paz no duró y ahora los dos están peor."
                            "The peace did not last and both are worse off now.")
            | SituationKind.IdolFarewell _ when well ->
                struct (es' $"{first} se despidió en la cancha" $"{first} said goodbye on the pitch",
                        es'
                            "Jugó sus últimos partidos con la gente de pie. No se lo olvida."
                            "He played his last matches with the crowd on its feet. He will not forget it.")
            | SituationKind.IdolFarewell _ ->
                struct (es' $"{first} se fue sin despedida" $"{first} left without a farewell",
                        es'
                            "Miró sus últimos partidos desde afuera. Él y la hinchada lo sintieron."
                            "He watched his last matches from the bench. He and the supporters felt it.")
            | SituationKind.HomesickForeigner _ when well ->
                struct (es' $"{first} se adaptó" $"{first} has settled",
                        es'
                            "Se lo ve contento y recuerda quién lo ayudó."
                            "He looks happy and remembers who helped him.")
            | SituationKind.HomesickForeigner _ ->
                struct (es' $"{first} sigue sin adaptarse" $"{first} has still not settled",
                        es' "No alcanzó. Está peor que antes." "It was not enough. He is worse than before.")
            | SituationKind.VeteranMentor _ when well ->
                struct (es' $"{second} creció" $"{second} has grown",
                        es'
                            "Se lo ve más tranquilo y más concentrado que hace unos meses."
                            "He is calmer and more focused than a few months ago.")
            | SituationKind.VeteranMentor _ ->
                struct (es' $"{second} se quedó sin guía" $"{second} lost his guide",
                        es'
                            $"{first} dejó el club antes de terminar lo que había empezado."
                            $"{first} left the club before finishing what he started.")
            | SituationKind.SupportersWant _ when made = SituationChoice.GiveHimARun && well ->
                struct (es' $"{first} jugó y la tribuna lo notó" $"{first} played and the stand noticed",
                        es' "Cumpliste con él y con la hinchada." "You kept your word to him and to the supporters.")
            | SituationKind.SupportersWant _ when made = SituationChoice.GiveHimARun ->
                struct (es' $"{first} sigue sin jugar" $"{first} is still not playing",
                        es'
                            "Prometiste minutos que no llegaron. Se enojaron él y la hinchada."
                            "You promised matches that never came. He and the supporters are angry.")
            | SituationKind.SupportersAgainst _ when made = SituationChoice.TakeHimOut && well ->
                struct (es' "La tribuna se calmó" "The stand has calmed down",
                        es' $"{first} no jugó y dejaron de silbar." $"{first} did not play and the booing stopped.")
            | SituationKind.SupportersAgainst _ when made = SituationChoice.TakeHimOut ->
                struct (es'
                            $"{first} volvió a jugar y la tribuna no lo entendió"
                            $"{first} played again and the stand did not understand",
                        es' "Habías dicho que salía del equipo." "You had said he was out of the side.")
            | SituationKind.SupportersWant _
            | SituationKind.SupportersAgainst _ when well ->
                struct (es' "Los resultados te dieron la razón" "The results proved you right",
                        es'
                            "El equipo sumó puntos y la tribuna cambió de tema."
                            "The team picked up points and the stand moved on.")
            | SituationKind.SupportersWant _
            | SituationKind.SupportersAgainst _ ->
                struct (es' "La tribuna te lo recuerda" "The stand reminds you",
                        es'
                            $"El equipo siguió sin ganar y vuelven a hablar de {first}."
                            $"The team kept failing to win and they are talking about {first} again.")
            | SituationKind.BoardNeedsSale _ when well ->
                struct (es' "La caja está en orden" "The cash is in order",
                        es' "La directiva reconoce que cumpliste." "The board accepts that you delivered.")
            | SituationKind.BoardNeedsSale _ ->
                struct (es' "La caja sigue en rojo" "The cash is still short",
                        es'
                            "Se terminó el plazo sin venta. La directiva perdió confianza."
                            "The time ran out without a sale. The board has lost confidence.")
            | SituationKind.RivalTalks _ when made = SituationChoice.PraiseRival ->
                struct (es' "Una derrota sin ruido" "A quiet defeat",
                        es'
                            "Habías respetado al rival y la hinchada no te cargó la derrota a vos."
                            "You had respected the rival and the supporters did not pin the defeat on you.")
            | SituationKind.RivalTalks _ when well ->
                struct (es' "Hablaste y ganaste" "You talked and you won",
                        es'
                            "La hinchada va a repetir tu respuesta por mucho tiempo."
                            "The supporters will repeat your answer for a long time.")
            | SituationKind.RivalTalks _ ->
                struct (es' "Hablaste y perdiste" "You talked and you lost",
                        es'
                            "Hoy tu respuesta la repiten los del otro lado."
                            "Today it is the other side repeating your answer.")
            | SituationKind.TrialRequest _ when well ->
                struct (es' $"{first} aprovechó la prueba" $"{first} made the most of his trial",
                        es'
                            "Jugó, sumó y no se olvida de quién le abrió la puerta."
                            "He played, he helped, and he will not forget who opened the door.")
            | SituationKind.TrialRequest _ ->
                struct (es' $"{first} casi no jugó" $"{first} hardly played",
                        es'
                            "Volvió para estar en la cancha y miró desde el banco."
                            "He came back to be on the pitch and watched from the bench.")
            | SituationKind.DressingRoomSplit _ when well ->
                struct (es' "El vestuario volvió a unirse" "The dressing room is together again",
                        es'
                            "Costó, pero otra vez tiran para el mismo lado."
                            "It took work, but they are pulling the same way again.")
            | SituationKind.DressingRoomSplit _ ->
                struct (es' "El vestuario sigue partido" "The dressing room is still split",
                        es'
                            "Lo que hiciste no alcanzó y ahora lo siente todo el grupo."
                            "What you did was not enough and now the whole group feels it.")
            | SituationKind.ClubWantsRest _ when well && made = SituationChoice.SpareHim ->
                struct (es' $"{first} descansó y no se notó" $"{first} rested and was not missed",
                        es'
                            "Sacaste la fecha adelante sin él, y su club te lo agradece."
                            "You came through the window without him, and his club is grateful.")
            | SituationKind.ClubWantsRest _ when well ->
                struct (es' $"{first} volvió entero" $"{first} went back in one piece",
                        es' "Se la jugó y salió bien." "You took the risk and it came off.")
            | SituationKind.ClubWantsRest _ when made = SituationChoice.SpareHim ->
                struct (es' $"Se notó la falta de {first}" $"{first} was missed",
                        es'
                            "Los resultados no acompañaron, y todos saben quién no estaba."
                            "The results did not come, and everyone knows who was not there.")
            | SituationKind.ClubWantsRest _ ->
                struct (es' $"{first} se lesionó con la selección" $"{first} was injured with the national squad",
                        es'
                            "Su club te había avisado. La gente está enojada con vos."
                            "His club had warned you. People are angry with you.")
            | SituationKind.AsksForCallUp _ when well ->
                struct (es' $"{first} volvió a ponerse la camiseta" $"{first} wore the shirt again",
                        es' "Le cumpliste, y no se lo olvida." "You kept your word, and he will not forget it.")
            | SituationKind.AsksForCallUp _ ->
                struct (es' $"{first} no jugó con la selección" $"{first} did not play for the national squad",
                        es'
                            "Le habías dicho que contabas con él. Dice que le mentiste."
                            "You had told him you counted on him. He says you lied to him.")
            | SituationKind.CountryWants _ when well ->
                struct (es' $"{first} jugó con la mayor" $"{first} has played for the national squad",
                        es'
                            "La gente lo vio y te lo reconoce. Él sabe quién confió primero."
                            "People saw him and give you credit. He knows who trusted him first.")
            | SituationKind.CountryWants _ ->
                struct (es' $"{first} miró desde afuera" $"{first} watched from the side",
                        es'
                            "Lo citaste y no jugó. La gente esperaba verlo."
                            "You called him and he did not play. People expected to see him.")
            // These end the day they are answered and send no message later.
            | SituationKind.ContractTalks _
            | SituationKind.FamilyLeave _
            | SituationKind.BoardOffer _
            | SituationKind.YouthPlea _
            | SituationKind.StaffRequest _ -> struct (choice gs kind made, "")

        struct (subject, $"{answered gs kind made date} {body}")

    /// An open promise: what has to happen before its date.
    let promise (gs: GameState) (open': SituationFollowUps.OpenPromise) : string =
        let played (pid: PlayerId) (before: int) (needed: int) =
            let sofar =
                gs.Players
                |> Map.tryFind pid
                |> Option.map (fun p -> p.History |> List.tryFind (fun s -> s.Club = gs.UserClubId))
                |> Option.flatten
                |> Option.map _.Appearances
                |> Option.defaultValue 0

            $"{max 0 (sofar - before) |> min needed}/{needed}"

        let config = WorldEngineConfig.defaults.Situations

        match open'.FollowUp with
        | PromiseDue _ -> es' "Un contrato nuevo" "A new contract"
        | PlayingTimePromiseDue(pid, before, _) ->
            let count = played pid before config.PlayingTimeMatches
            es' $"Que juegue ({count} partidos)" $"Matches ({count} played)"
        | MovePromised(_, suitor, _) ->
            es'
                $"Dejarlo ir el próximo verano ({clubName gs suitor} lo quería)"
                $"Let him go next summer ({clubName gs suitor} wanted him)"
        | FarewellDue(pid, before, _) ->
            let count = played pid before config.FarewellMatches
            es' $"Una despedida en la cancha ({count} partidos)" $"A farewell on the pitch ({count} matches)"
        | TrialDue(pid, _) ->
            let count = played pid 0 config.TrialMatches
            es' $"Una prueba en serio ({count} partidos)" $"A real trial ({count} matches)"
        | CallUpDue _ -> es' "Que juegue la próxima fecha de selecciones" "A match in the next international window"
        | BoardSaleDue(_, pid, _) ->
            es'
                $"Ordenar la caja, con la venta de {playerName gs pid} o sin ella"
                $"Put the cash in order, with or without selling {playerName gs pid}"
        | _ -> missing

    /// Whom the promise was made to.
    let promisedTo (gs: GameState) (open': SituationFollowUps.OpenPromise) : string =
        match open'.Player with
        | Some pid -> playerName gs pid
        | None -> es' "La directiva" "The board"

    /// Why the answer did not go through, for the notification.
    let refusal (reason: SituationRefusal) : string =
        match reason with
        | SituationRefusal.NotEnoughMoney ->
            es'
                "La caja del club no alcanza para eso. Podés elegir otra respuesta."
                "The club cannot cover it. You can choose another answer."
        | SituationRefusal.NoLongerPossible ->
            es'
                "Ya no se puede: la situación cambió. Podés elegir otra respuesta."
                "It is no longer possible: things have changed. You can choose another answer."
        | SituationRefusal.NotOpen -> es' "Esa decisión ya está tomada." "That decision has already been made."

    /// What a player's renewal comes to, or why he does not sign.
    let renewalRefusal (reason: RenewalRefusal) : string =
        match reason with
        | RenewalRefusal.NotYourPlayer -> es' "No es jugador tuyo." "He is not your player."
        | RenewalRefusal.DoesNotTrustYou ->
            es'
                "No quiere firmar con vos. Se acuerda de lo que pasó."
                "He will not sign for you. He remembers what happened."
        | RenewalRefusal.WantsAway -> es' "Quiere irse y no va a firmar." "He wants to leave and will not sign."
        | RenewalRefusal.AgreedElsewhere ->
            es'
                "Ya arregló con otro club para la próxima temporada."
                "He has already agreed to join another club next season."
        | RenewalRefusal.AlreadyLong ->
            es'
                "Su contrato ya es largo. No hay nada que renovar."
                "His contract already runs long. There is nothing to renew."
        | RenewalRefusal.NoWageRoom ->
            es' "No entra en el presupuesto de sueldos." "The wage budget has no room for it."
        | RenewalRefusal.MindMadeUp ->
            es'
                "Ya tomó la decisión: ningún aumento que el club pueda pagar lo haría quedarse."
                "His mind is made up: no raise the club can pay would make him stay."

    /// Why the club may not sign a player without a club today.
    let freeAgentRefusal (engine: WorldEngineConfig) (reason: FreeAgentRefusal) : string =
        match reason with
        | FreeAgentRefusal.NotFree -> es' "Ya no está libre." "He is no longer free."
        | FreeAgentRefusal.SquadFull ->
            es'
                $"El plantel ya tiene {engine.Market.TargetSquadMax} jugadores. Hacé lugar primero."
                $"The squad already has {engine.Market.TargetSquadMax} players. Make room first."
        | FreeAgentRefusal.NoWageRoom ->
            es' "Su sueldo no entra en el presupuesto." "The wage budget has no room for him."
        | FreeAgentRefusal.NoFeeRoom ->
            es'
                "La prima que pide no entra en el presupuesto de fichajes."
                "The transfer budget cannot pay the signing fee he asks."
        | FreeAgentRefusal.HoldsOut ->
            es'
                "Viene de un club más grande y espera otro parecido. Probá más adelante."
                "He comes from a bigger club and is waiting for another like it. Try again later."
        | FreeAgentRefusal.WaitAWeek ->
            es'
                "El club ya fichó un libre esta semana. Probá la próxima."
                "The club has already signed a free agent this week. Try next week."
        | FreeAgentRefusal.Embargoed ->
            es'
                "Por las deudas, el club solo puede inscribir a quien le falte para armar el equipo."
                "Because of its debts, the club may only register players it needs to field a team."
        | FreeAgentRefusal.SaysNo -> es' "No quiere firmar con vos." "He does not want to sign for you."
