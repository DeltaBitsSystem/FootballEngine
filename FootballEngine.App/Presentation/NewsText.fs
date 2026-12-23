namespace FootballEngine

open FootballEngine

open FootballEngine.Domain

/// Turns structured news facts into prose. Core stores facts only; every word the player reads is chosen here.
module NewsText =

    /// Deterministic by Id so the same item reads the same on every redraw and in every replay of a save.
    let variantIndex (id: int) (count: int) : int = (abs (int64 id) % int64 count) |> int

    /// One phrasing: Spanish headline, Spanish body, English headline, English body.
    type private Variant = string * string * string * string

    let private missing = "—"

    let private clubName (gs: GameState) (id: ClubId) =
        gs.Clubs |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue missing

    let private playerName (gs: GameState) (id: PlayerId) =
        GameState.playerName gs id |> Option.defaultValue missing

    let private staffName (gs: GameState) (id: StaffId) =
        gs.Staff |> Map.tryFind id |> Option.map _.Name |> Option.defaultValue missing

    let private competitionName (gs: GameState) (id: CompetitionId) =
        gs.Competitions
        |> Map.tryFind id
        |> Option.map _.Name
        |> Option.defaultValue missing

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private streakWhat (kind: StreakKind) =
        match kind with
        | StreakKind.Wins -> es' "victorias seguidas" "straight wins"
        | StreakKind.Unbeaten -> es' "partidos sin perder" "matches unbeaten"
        | StreakKind.Winless -> es' "partidos sin ganar" "matches without a win"
        | StreakKind.Losses -> es' "derrotas seguidas" "straight defeats"

    let private moodWord (band: FansMoodBand) =
        match band with
        | FansMoodBand.Furious -> es' "furiosa" "furious"
        | FansMoodBand.Restless -> es' "inquieta" "restless"
        | FansMoodBand.Content -> es' "conforme" "content"
        | FansMoodBand.Euphoric -> es' "eufórica" "euphoric"

    let private reasonWord (reason: UnrestReason) =
        match reason with
        | UnrestReason.LackOfMinutes -> es' "la falta de minutos" "a lack of playing time"
        | UnrestReason.ContractStalled -> es' "el contrato que no avanza" "his stalled contract talks"
        | UnrestReason.BiggerClubInterest -> es' "el interés de un club más grande" "interest from a bigger club"

    let private windowWord (window: WindowKind) =
        match window with
        | WindowKind.Summer -> es' "de verano" "summer"
        | WindowKind.Winter -> es' "de invierno" "winter"

    let awardWord (kind: AwardKind) =
        match kind with
        | AwardKind.TopScorer -> es' "Goleador de la temporada" "Top scorer of the season"
        | AwardKind.PlayerOfSeason -> es' "Jugador de la temporada" "Player of the season"
        | AwardKind.YoungPlayer -> es' "Mejor jugador joven" "Best young player"
        | AwardKind.ManagerOfSeason -> es' "Entrenador de la temporada" "Manager of the season"

    let private variants (gs: GameState) (kind: NewsKind) : Variant list * (string * string) list =
        let club = clubName gs
        let player = playerName gs
        let n (value: int) = string value

        // English places read as ordinals (1st, 2nd, 11th), with 11 to 13 taking "th" whatever their last digit.
        let placeEn (value: int) =
            let suffix =
                match value % 100, value % 10 with
                | (11 | 12 | 13), _ -> "th"
                | _, 1 -> "st"
                | _, 2 -> "nd"
                | _, 3 -> "rd"
                | _ -> "th"

            $"{value}{suffix}"

        let count (value: int) (oneEs: string) (manyEs: string) (oneEn: string) (manyEn: string) =
            if value = 1 then
                es' $"1 {oneEs}" $"1 {oneEn}"
            else
                es' $"{value} {manyEs}" $"{value} {manyEn}"

        match kind with
        | NewsKind.BigWin(winner, loser, gf, ga) ->
            [ ("{winner} golea {gf}-{ga} a {loser}",
               "Una exhibición: {winner} se llevó el partido por {gf} a {ga} y {loser} no tuvo respuesta.",
               "{winner} thrash {loser} {gf}-{ga}",
               "A statement win: {winner} took the match {gf}-{ga} and {loser} had no answer.")
              ("Paliza de {winner}: {gf}-{ga} sobre {loser}",
               "{loser} salió goleado por {gf} a {ga} y tendrá que dar explicaciones.",
               "{winner} run riot: {gf}-{ga} over {loser}",
               "{loser} were beaten {gf}-{ga} and will have questions to answer.")
              ("{loser} cae {ga}-{gf} ante {winner}",
               "Un resultado abultado que pesa: {winner} fue muy superior durante todo el partido.",
               "{loser} crushed {ga}-{gf} by {winner}",
               "A heavy result: {winner} were far superior throughout.") ],
            [ "winner", club winner; "loser", club loser; "gf", n gf; "ga", n ga ]
        | NewsKind.Upset(underdog, favourite, gu, gf) ->
            [ ("Batacazo: {underdog} derrota a {favourite} por {gu}-{gf}",
               "Nadie lo esperaba. {underdog} dio la sorpresa frente a un {favourite} que llegaba como favorito.",
               "Shock: {underdog} beat {favourite} {gu}-{gf}",
               "Nobody saw it coming. {underdog} stunned a {favourite} side that arrived as favourites.")
              ("{underdog} sorprende a {favourite} ({gu}-{gf})",
               "El resultado más inesperado de la fecha: {favourite} se va con las manos vacías.",
               "{underdog} stun {favourite} ({gu}-{gf})",
               "The most unexpected result of the round: {favourite} go home empty-handed.") ],
            [ "underdog", club underdog
              "favourite", club favourite
              "gu", n gu
              "gf", n gf ]
        | NewsKind.Streak(c, kind, length) ->
            [ ("{club} suma {length} {what}",
               "La racha de {club} llega a {length} {what} y el vestuario lo nota.",
               "{club} reach {length} {what}",
               "{club}'s run has stretched to {length} {what} and the dressing room feels it.")
              ("Racha de {length} {what} para {club}",
               "{club} sostiene un momento que ya es noticia en toda la liga.",
               "A run of {length} {what} for {club}",
               "{club} are keeping up a spell that is now making headlines across the league.") ],
            [ "club", club c; "length", n length; "what", streakWhat kind ]
        | NewsKind.NewLeader(c, comp) ->
            [ ("{club} es el nuevo líder de {competition}",
               "{club} se queda con la punta y ahora los demás deben perseguirlo.",
               "{club} go top of {competition}",
               "{club} take the lead and the rest now have to chase them.")
              ("Cambio en la cima de {competition}: manda {club}",
               "Tras esta fecha, {club} encabeza la tabla.",
               "New leaders in {competition}: {club}",
               "After this round, {club} sit at the top of the table.") ],
            [ "club", club c; "competition", competitionName gs comp ]
        | NewsKind.Clasico(home, away) ->
            [ ("Se viene el clásico: {home} vs {away}",
               "Los dos rivales de siempre se miran de frente y la previa ya se siente en la ciudad.",
               "Derby day looms: {home} v {away}",
               "The old rivals face each other and the build-up is already felt around town.")
              ("{home} y {away}, un clásico para no perderse",
               "Hay mucho en juego y nadie quiere ceder terreno en este partido.",
               "{home} and {away}: a derby not to be missed",
               "There is a lot at stake and nobody wants to give an inch in this one.") ],
            [ "home", club home; "away", club away ]
        | NewsKind.HatTrick(p, c, goals) ->
            [ ("{player} marca {goals} goles para {club}",
               "Una tarde de ensueño: {player} se llevó la pelota a casa con {goals} tantos.",
               "{player} scores {goals} for {club}",
               "A dream afternoon: {player} took the match ball home with {goals} goals.")
              ("Tarde de {player}: {goals} goles con {club}",
               "{player} fue imparable y dejó su firma en el partido.",
               "{player} on fire: {goals} goals for {club}",
               "{player} was unstoppable and left his mark on the match.") ],
            [ "player", player p; "club", club c; "goals", n goals ]
        | NewsKind.ScoringRun(p, matches) ->
            [ ("{player} lleva goles en {matches} partidos seguidos",
               "El delantero está en racha y los rivales ya no saben cómo frenarlo.",
               "{player} has scored in {matches} games in a row",
               "The striker is in form and rivals no longer know how to stop him.")
              ("Racha goleadora: {player}, {matches} partidos convirtiendo",
               "{player} no para de marcar y se mete en la conversación por el premio al goleador.",
               "Scoring streak: {player}, {matches} matches on the mark",
               "{player} keeps on scoring and is entering the golden boot conversation.") ],
            [ "player", player p; "matches", n matches ]
        | NewsKind.BoardUnrest(c, confidence) ->
            [ ("La directiva de {club} pierde la paciencia",
               "La confianza en el entrenador cayó a {confidence}/100 y se habla de cambios si no mejoran los resultados.",
               "The {club} board is losing patience",
               "Confidence in the manager has fallen to {confidence}/100 and changes are being discussed if results do not improve.")
              ("Malestar en los despachos de {club}",
               "Con una confianza de {confidence}/100, el cargo del entrenador está bajo la lupa.",
               "Unrest in the {club} boardroom",
               "With confidence at {confidence}/100, the manager's job is under scrutiny.") ],
            [ "club", club c; "confidence", n confidence ]
        | NewsKind.FinancialCrisis c ->
            [ ("{club} entra en crisis financiera",
               "Las deudas de {club} superan el límite que fijó la directiva y el club no puede pagar sus compromisos con normalidad.",
               "{club} enter a financial crisis",
               "{club}'s debts have passed the limit the board set and the club cannot meet its commitments as normal.")
              ("Alarma en las cuentas de {club}",
               "La directiva revisa cada gasto después de que el balance de {club} cruzara la línea roja.",
               "Alarm over the {club} accounts",
               "The board is reviewing every expense after {club}'s balance crossed the red line.") ],
            [ "club", club c ]
        | NewsKind.ClubRising(c, delta) ->
            [ ("{club} da un salto de prestigio",
               "El club sube {delta} puntos de reputación tras una temporada que superó lo esperado.",
               "{club} gain standing",
               "The club gains {delta} reputation points after a season that beat expectations.")
              ("Crece la reputación de {club}",
               "Con {delta} puntos más de peso, {club} se hace un nombre en el mercado y ante los patrocinadores.",
               "{club}'s reputation climbs",
               "{delta} more reputation points put {club} higher in the eyes of sponsors and players.") ],
            [ "club", club c; "delta", n delta ]
        | NewsKind.FallingGiant(c, delta) ->
            [ ("{club} pierde prestigio: {delta} puntos",
               "Una temporada por debajo de lo que su nombre prometía le cuesta {delta} puntos de reputación.",
               "{club} lose standing: {delta} points",
               "A season below what its name promised costs {club} {delta} reputation points.")
              ("Caída de un gigante: {club}",
               "{club} ya no tiene la reputación de antes después de este año.",
               "A giant falls: {club}",
               "{club} no longer carry the reputation they had before this season.") ],
            [ "club", club c; "delta", n (-delta) ]
        | NewsKind.FinanceAlert c ->
            [ ("La directiva de {club} vigila las cuentas",
               "La deuda de {club} ya supera la mitad de lo que la directiva permite y cada gasto pasa por revisión.",
               "The {club} board watches the accounts",
               "{club}'s debt is past half of what the board allows, and every expense is now reviewed.")
              ("Primer aviso financiero en {club}",
               "El club sigue operando con normalidad, pero la directiva pide contención antes de que lleguen las restricciones.",
               "First financial warning at {club}",
               "The club still runs as normal, but the board asks for restraint before restrictions arrive.") ],
            [ "club", club c ]
        | NewsKind.WageCapImposed c ->
            [ ("{club}, con la masa salarial congelada",
               "La deuda obliga a {club} a no subir sueldos: ni renovaciones al alza ni fichajes que aumenten la nómina.",
               "Wage bill frozen at {club}",
               "The debt bars {club} from raising wages: no richer renewals and no signings that add to the bill.")
              ("Tope salarial en {club}",
               "Hasta que la deuda baje, el club solo puede pagar lo que ya paga.",
               "Wage cap at {club}",
               "Until the debt comes down, the club may pay only what it already pays.") ],
            [ "club", club c ]
        | NewsKind.RegistrationEmbargoed c ->
            [ ("{club} no puede inscribir jugadores",
               "La deuda de {club} superó el límite y el club queda bajo embargo de fichajes, salvo para completar la plantilla mínima.",
               "{club} barred from registering players",
               "{club}'s debt passed its limit and the club is under a registration embargo, save to reach the minimum squad.")
              ("Embargo de fichajes para {club}",
               "Sin altas hasta sanear las cuentas: el club solo puede vender.",
               "Registration embargo for {club}",
               "No arrivals until the accounts recover: the club can only sell.") ],
            [ "club", club c ]
        | NewsKind.ControlsLifted c ->
            [ ("{club} sale del control financiero",
               "La deuda bajó lo suficiente y la directiva levanta todas las restricciones.",
               "{club} out of financial control",
               "The debt came down far enough and the board lifts every restriction.")
              ("Cuentas saneadas en {club}",
               "El club vuelve a operar sin límites en salarios ni en fichajes.",
               "Accounts back in order at {club}",
               "The club runs again with no limit on wages or signings.") ],
            [ "club", club c ]
        | NewsKind.Administration(c) ->
            [ ("{club} entra en administración concursal",
               "La deuda de {club} con sus acreedores la pone bajo control judicial: pierde puntos y recorta salarios.",
               "{club} placed in administration",
               "{club}'s debts have placed the club under administration: points are docked and wages cut.")
              ("Administración en {club}: sanción y recorte de salarios",
               "El club pierde puntos en la liga y debe ajustar la masa salarial hasta recuperar el equilibrio.",
               "Administration at {club}: points docked and wages cut",
               "The club loses league points and must bring its wage bill back in line.") ],
            [ "club", club c ]
        | NewsKind.Takeover(c) ->
            [ ("Un inversor rescata a {club}",
               "Una toma de control inyecta dinero para que {club} vuelva a cubrir sus compromisos.",
               "Investor rescues {club}",
               "A takeover injects cash so that {club} can meet its commitments again.")
              ("{club} tiene nuevo dueño que aporta liquidez",
               "La directiva cambia de manos en la operación y el club recupera su colchón de caja.",
               "{club} have new backing",
               "The takeover changes hands at the board and restores the club's cash reserve.") ],
            [ "club", club c ]
        | NewsKind.ManagerSacked(c, manager, matches) ->
            [ ("{club} despide a {manager}",
               "El técnico dejó el cargo tras {matches} partidos al frente del equipo.",
               "{club} sack {manager}",
               "The manager leaves after {matches} matches in charge.")
              ("Se terminó el ciclo de {manager} en {club}",
               "Después de {matches} partidos, la directiva decidió cortar por lo sano.",
               "{manager} is out at {club}",
               "After {matches} matches, the board decided to cut its losses.") ],
            [ "club", club c; "manager", staffName gs manager; "matches", n matches ]
        | NewsKind.ManagerAppointed(c, manager) ->
            [ ("{manager} es el nuevo entrenador de {club}",
               "El club presentó a su nuevo técnico, que tendrá la misión de cambiar la dinámica.",
               "{manager} named new {club} manager",
               "The club unveiled its new boss, who is tasked with turning things around.")
              ("{club} confía en {manager}",
               "{manager} asume el banco con la ilusión de empezar una nueva etapa.",
               "{club} put their faith in {manager}",
               "{manager} takes the dugout hoping to start a new chapter.") ],
            [ "club", club c; "manager", staffName gs manager ]
        | NewsKind.FansMood(c, band) ->
            [ ("La hinchada de {club} está {mood}",
               "El clima en las tribunas se refleja en el estadio y en la recaudación del club.",
               "{club} supporters are {mood}",
               "The mood on the terraces shows in the stadium and in the club's income.")
              ("En {club}, la hinchada se muestra {mood}",
               "Lo que se dice en la calle y en las redes pesa cada vez más sobre el equipo.",
               "{club} fans are feeling {mood}",
               "What is said on the street and online weighs ever more on the team.") ],
            [ "club", club c; "mood", moodWord band ]
        | NewsKind.TransferRequest(p, c, reason) ->
            [ ("{player} pide salir de {club}",
               "El jugador comunicó que quiere marcharse por {reason}.",
               "{player} wants out of {club}",
               "The player has said he wants to leave because of {reason}.")
              ("{player} solicita su transferencia",
               "Según su entorno, {reason} lo empuja a buscar otro destino lejos de {club}.",
               "{player} requests a transfer",
               "According to his camp, {reason} is pushing him to look for a move away from {club}.") ],
            [ "player", player p; "club", club c; "reason", reasonWord reason ]
        | NewsKind.ContractRunningOut(p, c, months) ->
            [ ("El contrato de {player} vence en {months} meses",
               "{club} tiene poco tiempo para renovarlo antes de que quede libre.",
               "{player}'s contract expires in {months} months",
               "{club} have little time to renew him before he becomes a free agent.")
              ("{player} entra en la recta final de su contrato",
               "Quedan {months} meses y el futuro del jugador en {club} sigue abierto.",
               "{player} enters the final stretch of his deal",
               "{months} months remain and his future at {club} is still open.") ],
            [ "player", player p; "club", club c; "months", n months ]
        | NewsKind.Milestone(p, MilestoneKind.Debut, _) ->
            [ ("Debut de {player}",
               "{player} jugó su primer partido como profesional.",
               "{player} makes his debut",
               "{player} played his first professional match.")
              ("{player} estrena su carrera profesional",
               "Un día que no va a olvidar: {player} se estrenó en primera.",
               "{player} begins his professional career",
               "A day he will not forget: {player} made his bow.") ],
            [ "player", player p ]
        | NewsKind.Milestone(p, MilestoneKind.Appearances, value) ->
            [ ("{player} llega a los {value} partidos",
               "Un hito en su carrera: {player} alcanzó los {value} encuentros como profesional.",
               "{player} reaches {value} appearances",
               "A career landmark: {player} has now played {value} professional matches.")
              ("{value} partidos para {player}",
               "{player} suma una nueva marca de regularidad y trayectoria.",
               "{value} games for {player}",
               "{player} adds another mark of consistency and longevity.") ],
            [ "player", player p; "value", n value ]
        | NewsKind.Milestone(p, MilestoneKind.Goals, value) ->
            [ ("{player} alcanza los {value} goles",
               "Un número redondo en su carrera: {value} goles que ya son historia.",
               "{player} hits {value} career goals",
               "A round number in his career: {value} goals that are already history.")
              ("Gol {value} en la carrera de {player}",
               "{player} sigue sumando y escribe su nombre en los libros.",
               "Goal number {value} for {player}",
               "{player} keeps adding to the tally and writes his name in the books.") ],
            [ "player", player p; "value", n value ]
        | NewsKind.Breakout(p, c) ->
            [ ("{player} explota en {club}",
               "El joven está dando un salto de nivel y ya se habla de él en todo el país.",
               "{player} breaks through at {club}",
               "The youngster has stepped up a level and the whole country is talking about him.")
              ("La gran revelación: {player}",
               "{club} descubrió una joya y otros clubes ya tomaron nota.",
               "The big revelation: {player}",
               "{club} have found a gem and other clubs have taken note.") ],
            [ "player", player p; "club", club c ]
        | NewsKind.Retirement(p, age) ->
            [ ("{player} se retira a los {age} años",
               "Cuelga los botines un jugador que dejó huella en el fútbol.",
               "{player} retires at {age}",
               "A player who left his mark on the game hangs up his boots.")
              ("Adiós al fútbol: {player}, {age} años",
               "{player} anunció su retiro tras una larga carrera.",
               "Farewell to football: {player}, {age}",
               "{player} announced his retirement after a long career.") ],
            [ "player", player p; "age", n age ]
        | NewsKind.Rumour(p, from, interested) ->
            [ ("{interested} sigue de cerca a {player}",
               "Se dice que {interested} prepara una oferta por el jugador de {from}.",
               "{interested} keeping tabs on {player}",
               "It is said {interested} are preparing an offer for the {from} player.")
              ("Rumor: {player} podría dejar {from} para ir a {interested}",
               "Nada oficial todavía, pero las conversaciones habrían comenzado.",
               "Rumour: {player} could leave {from} for {interested}",
               "Nothing official yet, but talks are said to have begun.") ],
            [ "player", player p; "from", club from; "interested", club interested ]
        | NewsKind.TransferDone(p, from, toClub, fee) ->
            let fromName =
                from
                |> Option.map club
                |> Option.defaultValue (es' "el mercado libre" "free agency")

            let feeText =
                if fee <= 0m<eur> then
                    es' "gratis" "on a free"
                else
                    Formatters.money fee

            [ ("{player} ficha por {to} ({fee})",
               "{to} cerró la incorporación de {player}, que llega desde {from}.",
               "{player} joins {to} ({fee})",
               "{to} completed the signing of {player} from {from}.")
              ("{to} se refuerza con {player}",
               "La operación con {from} se cerró por {fee} y el jugador ya es oficialmente de {to}.",
               "{to} land {player}",
               "The deal with {from} was agreed at {fee} and the player is officially {to}'s.") ],
            [ "player", player p; "from", fromName; "to", club toClub; "fee", feeText ]
        | NewsKind.ReleaseClausePaid(p, from, toClub, fee) ->
            [ ("{to} paga la cláusula de {player} ({fee})",
               "{from} no pudo negarse: {to} depositó la cláusula de rescisión y el jugador aceptó.",
               "{to} pay {player}'s release clause ({fee})",
               "{from} could not say no: {to} paid the release clause and the player accepted.")
              ("Cláusula pagada: {player} deja {from}",
               "{to} ejecutó la cláusula de {fee} y se lleva al jugador sin negociar con su club.",
               "Clause paid: {player} leaves {from}",
               "{to} met the {fee} clause and take the player without a word to his club.") ],
            [ "player", player p
              "from", club from
              "to", club toClub
              "fee", Formatters.money fee ]
        | NewsKind.PreContractMove(p, from, toClub) ->
            [ ("{player} llega gratis a {to}",
               "Su contrato con {from} terminó y cumple el acuerdo que firmó en primavera con {to}.",
               "{player} joins {to} on a free",
               "His contract with {from} ran out and he keeps the agreement he signed with {to} in the spring.")
              ("{to} cobra su precontrato: {player} ya es suyo",
               "{from} lo pierde sin recibir nada; {to} lo había atado meses antes.",
               "{to} collect on a pre-contract: {player} is theirs",
               "{from} lose him for nothing; {to} had tied him up months ago.") ],
            [ "player", player p; "from", club from; "to", club toClub ]
        | NewsKind.Outbid(loser, winner, p) ->
            [ ("{winner} se queda con {player}",
               "{loser} se quedó sin el jugador: otra oferta fue superior.",
               "{winner} win the race for {player}",
               "{loser} were outbid for the player.")
              ("{loser} pierde a {player} ante {winner}",
               "La oferta de {winner} fue la más alta y la negociación queda cerrada para {loser}.",
               "{loser} lose {player} to {winner}",
               "{winner} offered more, and the talks are closed for {loser}.") ],
            [ "player", player p; "loser", club loser; "winner", club winner ]
        | NewsKind.Released(p, c) ->
            [ ("{player} queda libre tras dejar {club}",
               "{club} cierra la ventana con el plantel recortado; el jugador queda sin club.",
               "{player} becomes a free agent after leaving {club}",
               "{club} closed the window with a smaller squad, and the player is now without a club.")
              ("{club} libera a {player}",
               "El jugador sale al mercado libre al cierre de la ventana.",
               "{club} release {player}",
               "The player goes to the free-agent market at the close of the window.") ],
            [ "player", player p; "club", club c ]
        | NewsKind.LeftOnFree(p, c) ->
            [ ("{player} se queda libre: {club} no le renueva",
               "Rechazó la oferta de {club} y ya no tiene contrato al cierre de temporada.",
               "{player} leaves {club} as a free agent",
               "He turned down {club}'s terms and has no contract after the season closed.")
              ("Sin renovación: {player} abandona {club}",
               "El jugador de la primera plantilla se marcha sin club al terminar la temporada.",
               "No renewal: {player} leaves {club}",
               "A first-team player leaves the club without a contract at the end of the season.") ],
            [ "player", player p; "club", club c ]
        | NewsKind.Award(kind, p, staff, comp) ->
            let winner =
                match p, staff with
                | Some pid, _ -> player pid
                | None, Some sid -> staffName gs sid
                | None, None -> missing

            [ ("{award}: {winner}",
               "{winner} se llevó el premio de {competition}.",
               "{award}: {winner}",
               "{winner} claimed the {competition} award.")
              ("{winner} gana el premio {award}",
               "El reconocimiento de {competition} fue para {winner}.",
               "{winner} wins {award}",
               "The {competition} recognition went to {winner}.") ],
            [ "award", awardWord kind
              "winner", winner
              "competition", competitionName gs comp ]
        | NewsKind.Promotion(c, comp) ->
            [ ("{club} asciende",
               "{club} logra el ascenso desde {competition} y volverá a jugar en una categoría superior.",
               "{club} promoted",
               "{club} earn promotion from {competition} and will play in a higher division.")
              ("Ascenso de {club}",
               "Festejo en {club}: la temporada en {competition} termina con premio.",
               "Promotion for {club}",
               "Celebrations at {club}: the {competition} season ends with a reward.") ],
            [ "club", club c; "competition", competitionName gs comp ]
        | NewsKind.Relegation(c, comp) ->
            [ ("{club} desciende",
               "{club} pierde la categoría en {competition} y deberá reconstruirse.",
               "{club} relegated",
               "{club} drop out of {competition} and will have to rebuild.")
              ("Descenso de {club}",
               "Un golpe duro: la temporada en {competition} termina con la caída de {club}.",
               "Relegation for {club}",
               "A heavy blow: the {competition} season ends with {club} going down.") ],
            [ "club", club c; "competition", competitionName gs comp ]
        | NewsKind.Champion(c, comp) ->
            [ ("{club} es campeón de {competition}",
               "{club} se consagra campeón y su gente sale a festejar.",
               "{club} are {competition} champions",
               "{club} are crowned champions and their fans take to the streets.")
              ("¡{club} se corona en {competition}!",
               "Una temporada para el recuerdo cierra con el título.",
               "{club} crowned {competition} champions!",
               "A season to remember ends with the title.") ],
            [ "club", club c; "competition", competitionName gs comp ]
        | NewsKind.WindowOpened window ->
            [ ("Se abre el mercado {window}",
               "Desde hoy los clubes pueden iniciar conversaciones y cerrar fichajes.",
               "The {window} transfer window opens",
               "From today clubs can start talks and close deals.")
              ("La ventana {window} ya está abierta",
               "Los equipos tienen hasta el cierre para completar sus plantillas.",
               "The {window} window is open",
               "Clubs have until it shuts to complete their squads.") ],
            [ "window", windowWord window ]
        | NewsKind.DeadlineSummary(window, deals, fee, buyer) ->
            let feeText =
                if fee <= 0m<eur> then
                    es' "sin coste" "at no cost"
                else
                    Formatters.money fee

            [ ("Cierra la ventana {window}: {deals} operaciones",
               "La mayor cifra la pagó {buyer}: {fee}.",
               "The {window} window shuts: {deals} deals",
               "The biggest fee was {fee}, paid by {buyer}.")
              ("Balance de la ventana {window}: {deals} movimientos",
               "{buyer} fue el club que más gastó, con {fee} por su principal fichaje.",
               "Window review: {deals} moves in the {window}",
               "{buyer} spent the most, {fee} on their main signing.") ],
            [ "window", windowWord window
              "deals", n deals
              "fee", feeText
              "buyer", club buyer ]
        | NewsKind.SeasonPreview(c, favourites, userRank) ->
            let names = favourites |> List.map club |> String.concat ", "

            let rank =
                match userRank with
                | Some place ->
                    es' $"Tu club se ubica {place}.º en la previa." $"Your club ranks {place} in the preview."
                | None -> ""

            [ ("Arranca {competition}: los favoritos son {favourites}",
               "La temporada empieza y la previa ya tiene nombres. {rank}",
               "{competition} kicks off: the favourites are {favourites}",
               "The season starts and the preview already has its names. {rank}")
              ("Previa de {competition}: {favourites} parten como favoritos",
               "Con la plantilla que tiene cada club, esta es la lista de candidatos. {rank}",
               "Preview: {favourites} start as favourites in {competition}",
               "On squad strength alone, this is the list of contenders. {rank}") ],
            [ "competition", competitionName gs c; "favourites", names; "rank", rank ]
        | NewsKind.LeagueFinale(c, leader, runnerUp, titleRace) ->
            let names =
                [ "leader", club leader
                  "runnerUp", club runnerUp
                  "competition", competitionName gs c ]

            if titleRace then
                [ ("El título de {competition} se decide en la última fecha",
                   "{leader} y {runnerUp} llegan separados por pocos puntos.",
                   "The {competition} title is decided on the last day",
                   "{leader} and {runnerUp} go into the final round separated by only a few points.")
                  ("Carrera por el título: {leader} y {runnerUp} en la última fecha",
                   "Una sola jornada puede cambiar la historia de {competition}.",
                   "Title race: {leader} and {runnerUp} on the last day",
                   "A single round can still change the story of {competition}.") ],
                names
            else
                [ ("{leader} se encamina al título de {competition}",
                   "La ventaja es tan grande que la última fecha ya no cambia el desenlace.",
                   "{leader} are on course for the {competition} title",
                   "The lead is too big for the final round to change the outcome.")
                  ("{leader} ya tiene el título de {competition} en la mano",
                   "{runnerUp} llega a la última fecha sin poder alcanzarlo.",
                   "{leader} hold the {competition} title in hand",
                   "{runnerUp} go into the final round with no way to catch them.") ],
                names

        | NewsKind.MatchdayPreview(c, home, away, homePos, awayPos) ->
            [ ("Mañana: {home} ({homePos}.º) recibe a {away} ({awayPos}.º)",
               "El partido destacado de la fecha en {competition}: dos equipos con mucho en juego.",
               "Tomorrow: {home} ({homePos}) host {away} ({awayPos})",
               "The headline fixture of the {competition} round, with a lot at stake for both.")
              ("Fecha en {competition}: {home} contra {away}",
               "{home} marcha {homePos}.º y {away} {awayPos}.º antes de la jornada.",
               "Round preview: {home} against {away}",
               "{home} sit {homePos} and {away} {awayPos} going into the round.") ],
            [ "competition", competitionName gs c
              "home", club home
              "away", club away
              "homePos", n homePos
              "awayPos", n awayPos ]
        | NewsKind.Homecoming(p, c) ->
            [ ("{player} vuelve a {club}",
               "Se fue como juvenil o tras años de buen fútbol, y ahora regresa a casa.",
               "{player} is back at {club}",
               "He left after years that mattered, and now he is home again.")
              ("Regreso a {club}: {player} firma otra vez",
               "El club que lo formó le abre la puerta de nuevo, a un precio que no discute.",
               "Back where it started: {player} rejoins {club}",
               "The club that shaped him opens the door again, at a price he does not argue.") ],
            [ "player", player p; "club", club c ]
        | NewsKind.ReturnsToHaunt(p, scoredFor, former) ->
            [ ("{player} le marca a su excasa, {former}",
               "Tenía a {former} como casa y hoy le hizo daño a su antiguo club con {scoredFor}.",
               "{player} scores against his old club, {former}",
               "He once called {former} home, and today he hurt them for {scoredFor}.")
              ("Ajuste de cuentas: {player} celebra contra {former}",
               "El gol no tiene perdón para quienes lo vieron crecer.",
               "Settling scores: {player} celebrates against {former}",
               "The goal has no mercy for the people who watched him grow up.") ],
            [ "player", player p; "former", club former; "scoredFor", club scoredFor ]
        | NewsKind.RemembersManager(p, occasion, memory) ->
            let struct (actEs, actEn) = MemoryText.told memory.Kind
            let good = memory.Weight > 0

            let variants =
                match occasion, good with
                | MemoryOccasion.Faces _, false ->
                    [ ("{player} espera a {manager}: «No me olvido»",
                       "Juega en {opponent}, el próximo rival. {manager} {act} en {then}, en {club}, y él lo tiene presente.",
                       "{player} is waiting for {manager}: \"I have not forgotten\"",
                       "He plays for {opponent}, the next opponent. {manager} {act} at {club} in {then}, and it is still on his mind.")
                      ("Una cuenta pendiente entre {player} y {manager}",
                       "Se cruzan en el partido contra {opponent}. Todo viene de {then}: {manager} {act}.",
                       "Unfinished business between {player} and {manager}",
                       "They meet when {opponent} come up next. It goes back to {then}: {manager} {act}.") ]
                | MemoryOccasion.Faces _, true ->
                    [ ("{player} habla bien de {manager} antes de enfrentarlo",
                       "Hoy juega en {opponent}, pero se acuerda de {then} en {club}: {manager} {act}.",
                       "{player} speaks well of {manager} before facing him",
                       "He plays for {opponent} now, but he remembers {then} at {club}: {manager} {act}.")
                      ("{manager} se cruza con un viejo conocido: {player}",
                       "{player} va a estar enfrente con {opponent}. Los une lo de {then}: {manager} {act}.",
                       "{manager} meets an old friend in {player}",
                       "{player} will be on the other side with {opponent}. They go back to {then}: {manager} {act}.") ]
                | MemoryOccasion.Bids, false ->
                    [ ("{club} va por {player}, que no se olvida de {manager}",
                       "{manager} {act} en {then}. Convencerlo no va a ser fácil.",
                       "{club} go for {player}, who has not forgotten {manager}",
                       "{manager} {act} in {then}. He will take some convincing.")
                      ("{player} y {manager}, otra vez frente a frente",
                       "{club} hizo la oferta. {player} recuerda bien {then}: {manager} {act}.",
                       "{player} and {manager}, face to face again",
                       "{club} have made the offer. {player} remembers {then} well: {manager} {act}.") ]
                | MemoryOccasion.Bids, true ->
                    [ ("{player} escucha a {manager}",
                       "{manager} {act} en {then}, y eso pesa más que otras ofertas.",
                       "{player} is listening to {manager}",
                       "{manager} {act} in {then}, and that counts for more than other offers.")
                      ("{manager} vuelve a buscar a {player}",
                       "{club} ya ofertó. Los dos se entienden desde {then}: {manager} {act}.",
                       "{manager} goes back for {player}",
                       "{club} have bid. The two have been on good terms since {then}: {manager} {act}.") ]
                | MemoryOccasion.Signs, false ->
                    [ ("{player} vuelve a trabajar con {manager}, con historia de por medio",
                       "{manager} {act} en {then}. Firmó igual, pero no empieza de cero.",
                       "{player} works with {manager} again, and there is history",
                       "{manager} {act} in {then}. He has signed all the same, but it is not a clean start.")
                      ("{player} firma con el técnico que no olvidó",
                       "En {then}, {manager} {act}. Ahora comparten vestuario.",
                       "{player} signs for the coach he has not forgotten",
                       "In {then}, {manager} {act}. Now they share a dressing room.") ]
                | MemoryOccasion.Signs, true ->
                    [ ("{player} elige a {manager}",
                       "Firmó sin muchas vueltas. {manager} {act} en {then}.",
                       "{player} chooses {manager}",
                       "He signed without much talk. {manager} {act} in {then}.")
                      ("{player} y {manager}, juntos otra vez",
                       "Todo empezó en {then}: {manager} {act}. Por eso eligió venir.",
                       "{player} and {manager}, together again",
                       "It goes back to {then}: {manager} {act}. That is why he came.") ]

            variants,
            [ "player", player p
              "manager", GameState.userManagerName gs
              "opponent",
              (match occasion with
               | MemoryOccasion.Faces opponent -> club opponent
               | MemoryOccasion.Bids
               | MemoryOccasion.Signs -> missing)
              "club",
              (match occasion with
               | MemoryOccasion.Bids -> club gs.UserClubId
               | MemoryOccasion.Faces _
               | MemoryOccasion.Signs -> club memory.Club)
              "act", es' actEs actEn
              "then", MemoryText.monthOf memory.Date ]
        | NewsKind.SettlesScore(p, playsFor, scored, eliminated, memory) ->
            let struct (actEs, actEn) = MemoryText.told memory.Kind

            let variants =
                match memory.Weight > 0, eliminated, scored with
                | false, true, true ->
                    [ ("{player} le hizo un gol a {manager} y lo eliminó",
                       "{manager} {act} en {then}. Hoy {player} hizo un gol para {club} y lo dejó afuera.",
                       "{player} scores against {manager} and knocks him out",
                       "{manager} {act} in {then}. Today {player} scored for {club} and put him out.")
                      ("La revancha de {player}: gol y eliminación para {manager}",
                       "Esperaba este partido desde {then}, cuando {manager} {act}. {club} sigue en carrera gracias a él.",
                       "{player} has his revenge: a goal, and {manager} is out",
                       "He had waited for this since {then}, when {manager} {act}. {club} go through thanks to him.") ]
                | false, true, false ->
                    [ ("{player} festeja la eliminación de {manager}",
                       "Fue parte de {club} hoy. No se olvida de {then}, cuando {manager} {act}.",
                       "{player} celebrates as {manager} goes out",
                       "He was part of the {club} side today. He has not forgotten {then}, when {manager} {act}.")
                      ("{manager} queda eliminado y {player} no lo lamenta",
                       "Jugó para {club} con {then} en la cabeza: {manager} {act}.",
                       "{manager} is out, and {player} is not sorry",
                       "He played for {club} with {then} on his mind: {manager} {act}.") ]
                | false, false, _ ->
                    [ ("{player} se cobró una vieja cuenta con {manager}",
                       "Le hizo un gol con {club}. En {then}, {manager} {act}.",
                       "{player} settles an old score with {manager}",
                       "He scored against him for {club}. In {then}, {manager} {act}.")
                      ("El gol de {player} tenía dueño",
                       "Lo gritó mirando a {manager}, que en {then} {act}.",
                       "{player} knew who that goal was for",
                       "He celebrated it looking at {manager}, who in {then} {act}.") ]
                | true, true, _ ->
                    [ ("{player} elimina a {manager}, el técnico que más lo ayudó",
                       "No lo festejó. {manager} {act} en {then}, y hoy {club} lo dejó afuera.",
                       "{player} knocks out {manager}, a coach he owes a lot",
                       "He did not celebrate. {manager} {act} in {then}, and today {club} put him out.")
                      ("{player} deja afuera a {manager} y le pide disculpas",
                       "Fueron a saludarse al final. {manager} {act} en {then}, pero hoy jugaba para {club}.",
                       "{player} puts {manager} out, and says sorry",
                       "They embraced at the end. {manager} {act} in {then}, but today he played for {club}.") ]
                | true, false, _ ->
                    [ ("{player} hizo un gol y le pidió perdón a {manager}",
                       "Marcó para {club} y no lo gritó. {manager} {act} en {then}.",
                       "{player} scores and says sorry to {manager}",
                       "He scored for {club} and did not celebrate. {manager} {act} in {then}.")
                      ("{player} le marca a {manager} y baja la cabeza",
                       "Hizo el gol de {club} sin festejar. Se acuerda de {then}: {manager} {act}.",
                       "{player} scores against {manager} and bows his head",
                       "He scored for {club} without a celebration. He remembers {then}: {manager} {act}.") ]

            variants,
            [ "player", player p
              "manager", GameState.userManagerName gs
              "club", club playsFor
              "act", es' actEs actEn
              "then", MemoryText.monthOf memory.Date ]
        | NewsKind.CoachPoached(fromClub, toClub, coach) ->
            [ ("{coach} deja {fromClub} y se va a {toClub}",
               "Un club más grande fue a buscar a su técnico tras una destitución.",
               "{coach} leaves {fromClub} for {toClub}",
               "A bigger club reached down the table for its coach after a sacking.")
              ("Salto de carrera: {coach} llega a {toClub}",
               "{fromClub} se queda sin entrenador y tendrá que salir a buscar uno nuevo.",
               "A career step up: {coach} joins {toClub}",
               "{fromClub} now has to find a coach of its own.") ],
            [ "coach", staffName gs coach
              "fromClub", club fromClub
              "toClub", club toClub ]
        | NewsKind.RivalryBorn(a, b) ->
            [ ("Nace una rivalidad: {club} y {rival}",
               "Partidos que pesaron demasiado han convertido a estos dos clubes en enemigos. Desde hoy, son clásicos.",
               "A rivalry is born: {club} and {rival}",
               "Games that mattered too much have made these two enemies. From now on, they are a clásico.")
              ("{club} contra {rival}: el partido que ya es clásico",
               "La historia reciente basta para que cada cruce importe más de lo que dice la tabla.",
               "{club} against {rival}: a derby in the making",
               "Recent history is enough to make every meeting matter more than the table says.") ],
            [ "club", club a; "rival", club b ]
        | NewsKind.CallUp(pid, team) ->
            [ ("{player} es convocado a {club}",
               "Para la ventana internacional, {club} lo llama. Sus partidos con la selección no se juegan con el club.",
               "{player} called up to {club}",
               "For the international window, {club} calls him up. His national matches are played apart from his club's.")
              ("{player} convocado con {club}",
               "La ventana internacional empieza y {player} viaja con la selección. Su club lo espera al volver.",
               "{player} named in the {club} squad",
               "The international window opens and {player} travels with the squad. His club expects him back afterwards.") ],
            [ "player", player pid; "club", club team ]
        | NewsKind.HiddenGem(pid, academy) ->
            [ ("{player} debuta en primera desde una cantera escondida",
               "{club} guardaba un secreto entre sus juveniles, y su debut lo confirma.",
               "{player} debuts in the top flight from a hidden academy",
               "{club} kept a secret in its youth ranks, and his debut confirms it.")
              ("{player} sorprende como joya escondida de {club}",
               "Nadie lo esperaba en primera, pero su cantera ya lo tenía marcado desde antes.",
               "{player} is a hidden gem from {club}",
               "Nobody expected him in the top flight, but his academy had marked him long before.") ],
            [ "player", player pid; "club", club academy ]
        | NewsKind.FamilyDebut(pid, Kinship.SonOf father, c) ->
            [ ("{player} debuta en el club donde jugó su padre",
               "{father} dejó su apellido en {club}, y desde hoy lo lleva otro en la espalda.",
               "{player} makes his debut where his father played",
               "{father} left his surname at {club}, and from today somebody else wears it.")
              ("El hijo de {father} ya jugó en {club}",
               "{player} tuvo su primer partido. En la tribuna muchos vieron jugar al padre.",
               "{club} field the son of {father}",
               "{player} played his first match. Many in the stand saw his father play.") ],
            [ "player", player pid; "father", player father; "club", club c ]
        | NewsKind.FamilyDebut(pid, Kinship.BrotherOf brother, c) ->
            [ ("{player} sigue los pasos de su hermano en {club}",
               "Debutó el hermano de {brother}. Los dos salieron de la misma cantera.",
               "{player} follows his brother at {club}",
               "The brother of {brother} made his debut. Both came through the same academy.")
              ("Otro de la familia: debutó {player}",
               "Primero fue {brother}. Hoy le tocó a su hermano, también con la camiseta de {club}.",
               "One more of the family: {player} makes his debut",
               "First it was {brother}. Today it was his brother's turn, in the same {club} shirt.") ],
            [ "player", player pid; "brother", player brother; "club", club c ]
        | NewsKind.InjuryReturn(pid, c) ->
            [ ("{player} vuelve de su lesión en {club}",
               "Estuvo fuera más de lo previsto, y el entrenador ya lo tiene disponible otra vez.",
               "{player} back from injury at {club}",
               "He was out longer than planned, and the coach has him available again.")
              ("{club} recupera a {player}",
               "Su baja pesó en el once; ya puede volver a ser elegido.",
               "{club} get {player} back",
               "His absence weighed on the side; he is available for selection again.") ],
            [ "player", player pid; "club", club c ]
        | NewsKind.PlayerOfMonth(pid, c, goals, assists) ->
            [ ("Jugador del mes: {player}",
               "{goals} goles y {assists} asistencias con {club} durante el mes.",
               "Player of the Month: {player}",
               "{goals} goals and {assists} assists for {club} over the month.")
              ("{player} es el mejor de {club} en el mes",
               "Sumó más goles y asistencias que nadie en la liga durante el mes.",
               "{player} is {club}'s best of the month",
               "He had more goals and assists than anyone in the league over the month.") ],
            [ "player", player pid; "club", club c; "goals", n goals; "assists", n assists ]
        | NewsKind.ManagerOfMonth(c, coach, points) ->
            [ ("Entrenador del mes: {coach}",
               "{club} sumó {points} puntos en el mes, y su técnico se lleva el mérito.",
               "Manager of the Month: {coach}",
               "{club} collected {points} points over the month, and its coach gets the credit.")
              ("{coach} guía a {club} en el mes",
               "Los puntos del mes llevan la firma del cuerpo técnico.",
               "{coach} leads {club} through the month",
               "The month's points carry the bench's signature.") ],
            [ "coach", staffName gs coach; "club", club c; "points", n points ]
        | NewsKind.FirstCap(pid, team) ->
            [ ("{player} debuta con {club}",
               "Su primera convocatoria con la selección termina en el campo: ya tiene su primera internacionalidad.",
               "{player} wins his first cap for {club}",
               "His first call-up ends on the pitch: the first cap is his.")
              ("{player} suma su primera internacionalidad",
               "Entró al campo con la camiseta de {club} por primera vez y ya figura en la lista histórica.",
               "{player} earns his first cap",
               "He pulled on the {club} shirt for the first time, and his name is in the squad's history now.") ],
            [ "player", player pid; "club", club team ]
        | NewsKind.RoundReview(c, mover, places, leader, gap) ->
            let moveWord =
                if places > 0 then
                    es' $"sube {places} puestos" $"climbs {places} places"
                else
                    es' $"baja {-places} puestos" $"drops {-places} places"

            // Level on points or a single point apart are the tables people talk about; "0 points clear" is not a sentence.
            let lead =
                match gap with
                | 0 -> es' "comparte los puntos con el segundo" "level on points with second"
                | 1 -> es' "le saca un punto al segundo" "a point clear of second"
                | _ -> es' $"le saca {gap} puntos al segundo" $"{gap} points clear of second"

            [ ("Tras la fecha en {competition}: {mover} {move}",
               "{leader} sigue arriba y {lead}.",
               "After the round in {competition}: {mover} {move}",
               "{leader} stay on top, {lead}.")
              ("Movimientos en {competition}: {mover} se mueve con fuerza",
               "En la cima, {leader} {lead}.",
               "Movers in {competition}: {mover} on the move",
               "{leader} are top, {lead}.") ],
            [ "competition", competitionName gs c
              "mover", club mover
              "move", moveWord
              "leader", club leader
              "lead", lead ]
        | NewsKind.TableWatch(c, me, rival, place, gap) ->
            let standing =
                if gap = 0 then
                    es' "empatado en puntos con" "level on points with"
                elif place = 1 then
                    let lead = count (-gap) "punto" "puntos" "point" "points"
                    es' $"con {lead} de ventaja sobre" $"{lead} clear of"
                else
                    let behind = count gap "punto" "puntos" "point" "points"
                    es' $"a {behind} de" $"{behind} behind"

            if place = 1 then
                [ ("{club} encabeza {competition}",
                   "Tras la última fecha, {standing} {rival}.",
                   "{club} top {competition}",
                   "After the last round, {standing} {rival}.")
                  ("Mitad de semana en {competition}: {club} manda",
                   "{standing} {rival}: la próxima fecha puede cambiarlo todo.",
                   "Midweek in {competition}: {club} on top",
                   "{standing} {rival}: the next round can still change that.") ],
                [ "competition", competitionName gs c
                  "club", club me
                  "rival", club rival
                  "standing", standing ]
            else
                [ ("{club} persigue a {rival} en {competition}",
                   "Antes de la próxima fecha, {club} marcha {place}.º y {standing} {rival}.",
                   "{club} chase {rival} in {competition}",
                   "Before the next round, {club} sit {placeEn} and {standing} {rival}.")
                  ("Mitad de semana en {competition}: {rival} es el rival directo",
                   "{standing} {rival}: la fecha decide quién sube en la tabla.",
                   "Midweek in {competition}: {rival} is the rival to watch",
                   "{standing} {rival}: the next round decides who moves up.") ],
                [ "competition", competitionName gs c
                  "club", club me
                  "rival", club rival
                  "place", n place
                  "placeEn", placeEn place
                  "standing", standing ]
        | NewsKind.OpponentFocus(me, opponent, opponentPlace, formPoints, formMatches) ->
            let form =
                if formMatches = 0 then
                    es' "aún no ha jugado en liga" "has not played a league match yet"
                else
                    let points = count formPoints "punto" "puntos" "point" "points"

                    if formMatches = 1 then
                        es' $"llega con {points} en su único partido" $"arrives with {points} from its only match"
                    else
                        es'
                            $"llega con {points} en sus últimos {n formMatches} partidos"
                            $"arrives with {points} from its last {n formMatches} matches"

            [ ("Rival de la semana: {opponent} ({place}.º)",
               "{opponent} {form}.",
               "This week's opponent: {opponent} ({placeEn})",
               "{opponent} {form}.")
              ("La previa de {club}: {opponent} ({place}.º en la tabla)",
               "{opponent} {form}.",
               "The build-up for {club}: {opponent} ({placeEn} in the table)",
               "{opponent} {form}.") ],
            [ "club", club me
              "opponent", club opponent
              "place", n opponentPlace
              "placeEn", placeEn opponentPlace
              "form", form ]

    /// Headline and body in the active language.
    let render (gs: GameState) (item: NewsItem) : string * string =
        let options, parameters = variants gs item.Kind

        let (hEs, bEs, hEn, bEn) =
            options[variantIndex (NewsId.value item.Id) options.Length]

        let label = $"news:{NewsId.value item.Id}"

        // The world names the user's journey when his club, risen from where he found it, makes the news.
        let journey =
            match item.Kind with
            | NewsKind.Upset(c, _, _, _)
            | NewsKind.Promotion(c, _)
            | NewsKind.Champion(c, _)
            | NewsKind.ClubRising(c, _)
            | NewsKind.BigWin(c, _, _, _)
            | NewsKind.TransferDone(_, _, c, _) ->
                ProjectText.journey gs c
                |> Option.map (fun line -> " " + line)
                |> Option.defaultValue ""
            | _ -> ""

        Localization.resolveVariant label hEs hEn parameters,
        Localization.resolveVariant label bEs bEn parameters + journey

    /// How many phrasings the kind has; exposed so tests can prove variation without reaching into templates.
    let variantCount (gs: GameState) (kind: NewsKind) : int = (variants gs kind |> fst).Length
