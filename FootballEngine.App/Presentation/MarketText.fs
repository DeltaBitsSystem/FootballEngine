namespace FootballEngine

open System
open FootballEngine.Domain

/// What the market says to the manager: why a club, a player or a deal said no, always for the reason the rules used.
module MarketText =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private club (gs: GameState) (id: ClubId) = Formatters.clubName gs id

    let clubRefusal (gs: GameState) (reason: ClubRefusal) : string =
        match reason with
        | ClubRefusal.NeedsHim ->
            es'
                "No lo venden a ningún precio: sin él se quedan cortos de plantel."
                "He is not for sale at any price: without him their squad is too short."
        | ClubRefusal.FeeTooLow ->
            es' "La oferta está muy lejos de lo que piden." "The offer is far below what they ask."
        | ClubRefusal.Outbid winner ->
            es' $"Se quedaron con la oferta de {club gs winner}." $"They took the bid from {club gs winner}."
        | ClubRefusal.NotForSale -> es' "Le dijiste que no." "You said no."

    // A part of the answer smaller than this did not decide anything, so it is not named.
    let private counts = 0.05

    let private joined (parts: string list) =
        match List.rev parts with
        | [] -> ""
        | [ only ] -> only
        | last :: rest ->
            let head = rest |> List.rev |> String.concat ", "
            es' $"{head} y {last}" $"{head} and {last}"

    let playerRefusal (reason: PlayerRefusal) : string =
        match reason with
        | PlayerRefusal.WageBelow floor ->
            es'
                $"No se mueve por menos de {Formatters.salary floor}."
                $"He will not move for less than {Formatters.salary floor}."
        | PlayerRefusal.KeptByHisClub ->
            es' "Arregló un contrato nuevo con su club." "He agreed new terms with his club."
        | PlayerRefusal.PrefersToStay weights ->
            let against =
                [ if weights.Standing < -counts then
                      es' "sería un paso atrás en su carrera" "it would be a step down"
                  if weights.Minutes < -counts then
                      es' "jugaría menos que ahora" "he would play less than now"
                  if weights.Wage < -counts then
                      es' "el sueldo no le alcanza" "the wage is short of what he asks"
                  if weights.Manager < -counts then
                      es' "no confía en vos" "he does not trust you" ]

            let inFavour =
                [ if weights.Standing > counts then
                      es' "el club" "the club"
                  if weights.Minutes > counts then
                      es' "los minutos" "the minutes"
                  if weights.Wage > counts then
                      es' "el sueldo" "the wage"
                  if weights.Manager > counts then
                      es' "trabajar con vos" "working with you" ]

            let why =
                if against.IsEmpty then
                    es' "nada le hace valer el cambio" "nothing makes the change worth it"
                else
                    joined against

            let tempted =
                if inFavour.IsEmpty then
                    ""
                else
                    es' $" Lo tentaba: {joined inFavour}." $" What tempted him: {joined inFavour}."

            es' $"Prefiere quedarse: {why}.{tempted}" $"He prefers to stay: {why}.{tempted}"

    let collapse (reason: CollapseReason) : string =
        match reason with
        | CollapseReason.NoFunds -> es' "No alcanzó la plata." "The money was not there."
        | CollapseReason.RanOutOfTime -> es' "Se acabó el tiempo para acordar." "Time ran out."
        | CollapseReason.PlayerMoved -> es' "El jugador ya cambió de club." "The player has already moved."
        | CollapseReason.TooExpensive -> es' "Pedían demasiado." "They asked too much."
        | CollapseReason.NoLongerWanted -> es' "Ya no les interesa." "They are no longer interested."
        | CollapseReason.PartyGone -> es' "Ya no hay con quién negociar." "There is nobody left to talk to."
        | CollapseReason.Withdrawn -> es' "La oferta se retiró." "The offer was withdrawn."

    /// The last thing the other side said, for a message and for the list of talks.
    let answer (gs: GameState) (stage: NegotiationStage) : string =
        match stage with
        | Approaching -> es' "Todavía no hay oferta." "There is no offer yet."
        | OfferMade _ -> es' "El club la está estudiando." "The club is weighing it."
        | CounterReceived(_, ask) -> es' $"Piden {Formatters.money ask}." $"They ask for {Formatters.money ask}."
        | AwaitingPlayerResponse _ ->
            es' "El club aceptó. Ahora decide el jugador." "The club has accepted. The player decides now."
        | Agreed(fee, salary, _) ->
            es'
                $"Está todo acordado: {Formatters.money fee} y {Formatters.salary salary}."
                $"All agreed: {Formatters.money fee} and {Formatters.salary salary}."
        | RejectedByClub(_, reason) -> clubRefusal gs reason
        | RejectedByPlayer(_, _, reason) -> playerRefusal reason
        | Collapsed reason -> collapse reason

    /// Why an order to the market did not go through.
    let orderRefusal (error: TransferError) : string =
        match error with
        | WindowClosed -> es' "La ventana de fichajes está cerrada." "The transfer window is closed."
        | CannotAfford ->
            es'
                "No alcanza el presupuesto para esa oferta y ese sueldo."
                "The budget does not cover that fee and that wage."
        | RegistrationEmbargo ->
            es'
                "Las deudas del club superan el límite: no puede inscribir jugadores nuevos."
                "The club's debt is past its limit: it may not register new players."
        | TalksBroken ->
            es' "Se cansaron de negociar: no escuchan más ofertas." "They are tired of talking: no more offers."
        | ClauseCannotBeRefused ->
            es'
                "Pagan la cláusula: el club no puede negarse. Decide el jugador."
                "They pay the release clause: the club cannot refuse. The player decides."
        | FreeAgentRefused _
        | UnknownClub
        | UnknownPlayer
        | PlayerHasNoClub
        | UnknownNegotiation
        | NegotiationNotOpen
        | NotYourNegotiation -> es' "Ya no es posible." "It is no longer possible."

    /// The hour a deadline day has reached: noon when it starts, midnight when the last round is played.
    let deadlineHour (market: MarketConfig) (played: int) : string =
        let hour = 12 + 12 * played / max 1 market.DeadlineRounds
        $"{hour}:00"
