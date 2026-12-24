namespace FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.World.Pulse

/// What a matter puts at risk if the manager leaves it, from the worst down; the day's list follows the order of the
/// cases among matters that are equally close.
[<RequireQualifiedAccess>]
type Stakes =
    /// The next match, or the job itself.
    | Everything
    /// A player of his may leave.
    | APlayer
    /// Somebody else answers for him.
    | HisWord
    /// Something he was after.
    | AChance

/// One thing that needs the manager today.
type Matter =
    {
        Stakes: Stakes
        /// The day it is out of his hands.
        Due: DateTime option
        Title: string
        /// What happens if he does nothing.
        Otherwise: string
        Act: string
        Page: Route
        /// The message that asks for it, so opening the matter shows its own words.
        Message: MessageId option
    }

/// The manager's day: everything waiting for him in one list, ordered by what it costs to leave it.
module Agenda =

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    // An eleven with a hole is only urgent when the match is close; before that the squad still changes by itself.
    let private daysToWarnOfTheEleven = 3

    // From half a year out a player may agree terms with another club, so that is when his contract becomes a matter.
    let private monthsToWarnOfContracts = 6

    let private engine = WorldEngineConfig.defaults

    let private eleven (gs: GameState) (isReady: bool) : Matter list =
        match GameState.getUserNextFixture gs with
        | Some(_, fixture) when
            not isReady
            && (fixture.ScheduledDate.Date - gs.CurrentDate.Date).Days <= daysToWarnOfTheEleven
            && not gs.Clubs[gs.UserClubId].Squad.IsEmpty
            ->
            [ { Stakes = Stakes.Everything
                Due = Some fixture.ScheduledDate.Date
                Title = es' "Tu once no está listo" "Your eleven is not ready"
                Otherwise =
                  es'
                      "El partido no puede empezar hasta que lo completes."
                      "The match cannot start until you complete it."
                Act = es' "Armar el once" "Pick the eleven"
                Page = Route.Tactics TacticsRoute.Overview
                Message = None } ]
        | _ -> []

    let private job (gs: GameState) : Matter list =
        let club = gs.Clubs[gs.UserClubId]
        let line = Pressure.ultimatumLine engine.Board WorldPulseConfig.defaults club

        if club.BoardConfidence < line then
            [ { Stakes = Stakes.Everything
                Due = None
                Title = es' "Tu puesto está en juego" "Your job is on the line"
                Otherwise =
                  es'
                      $"La confianza de la directiva está en {club.BoardConfidence}%% y el ultimátum corre por debajo de {line}%%."
                      $"The board's confidence is at {club.BoardConfidence}%% and the ultimatum runs below {line}%%."
                Act = es' "Ver qué piden" "See what they ask"
                Page = Route.Board
                Message = None } ]
        else
            []

    // A lack of wage room is the manager's to solve; a player who has made up his mind is not a matter for today.
    let private canBeKept (terms: Result<RenewalTerms, RenewalRefusal>) =
        match terms with
        | Ok _
        | Error RenewalRefusal.NoWageRoom -> true
        | Error _ -> false

    /// The user's regulars who can walk away for nothing, soonest first, as one matter: five renewals are one afternoon.
    let private contracts (gs: GameState) : Matter list =
        let starters =
            GameState.getLineup gs.UserClubId gs
            |> Option.map (_.Slots >> List.choose _.PlayerId >> Set.ofList)
            |> Option.defaultValue Set.empty

        let ending =
            GameState.getUserSquad gs
            |> List.filter (fun p ->
                starters.Contains p.Id
                && Player.clubOf p = Some gs.UserClubId
                && not (gs.Market.PreContracts.ContainsKey p.Id)
                && (Player.contractOf p
                    |> Option.exists (fun c -> PlayerStories.monthsLeft gs.CurrentDate c <= monthsToWarnOfContracts))
                && canBeKept (Renewals.terms engine gs p.Id))
            |> List.sortByDescending (fun p -> p.CurrentSkill, p.Id)

        match ending with
        | [] -> []
        | first :: others ->
            [ { Stakes = Stakes.APlayer
                Due =
                  Player.contractOf first
                  |> Option.map (fun c -> DateTime(c.ExpiryYear + 1, 6, 30))
                Title =
                  match others.Length with
                  | 0 -> es' $"{first.Name} termina contrato" $"{first.Name}'s contract is ending"
                  | 1 ->
                      es'
                          $"{first.Name} y otro titular terminan contrato"
                          $"{first.Name} and another starter are out of contract soon"
                  | n ->
                      es'
                          $"{first.Name} y otros {n} titulares terminan contrato"
                          $"{first.Name} and {n} other starters are out of contract soon"
                Otherwise =
                  match Renewals.terms engine gs first.Id with
                  | Error RenewalRefusal.NoWageRoom ->
                      es'
                          "Se va gratis. Hoy no entra en el presupuesto de sueldos: hay que hacerle lugar."
                          "He leaves for nothing. The wage budget has no room for him today: some has to be made."
                  | _ ->
                      es'
                          "Se va gratis, y ya puede arreglar con otro club."
                          "He leaves for nothing, and may already agree with another club."
                Act = es' "Renovar" "Renew"
                Page = Route.Squad(SquadRoute.Detail first.Id)
                Message = None } ]

    let private asked (gs: GameState) (message: InboxMessage) : Matter =
        let struct (_, title, _) = InboxText.text gs message
        let inbox = Route.Inbox(InboxRoute(Some message.Id))

        let matter stakes due otherwise act page =
            { Stakes = stakes
              Due = due
              Title = title
              Otherwise = otherwise
              Act = act
              Page = page
              Message = Some message.Id }

        let talks = Route.Transfers TransferRoute.Negotiations

        match InboxText.situationOf gs message, message.Content with
        | Some situation, _ ->
            let answer = SituationText.choice gs situation.Kind situation.Default

            matter
                Stakes.HisWord
                (Some situation.Expires)
                (es' $"Si no contestás, vale por: {answer}." $"With no answer it counts as: {answer}.")
                (es' "Decidir" "Decide")
                inbox
        | None, InboxContent.ClausePaid(_, _, _, closes) ->
            matter
                Stakes.APlayer
                (Some closes)
                (es' "Decide él, con el contrato que tiene hoy." "He decides, on the contract he has today.")
                (es' "Responder" "Answer")
                (Route.Transfers TransferRoute.IncomingOffers)
        | None, InboxContent.IncomingBid(buyer, player, _) ->
            let due =
                gs.PendingNegotiations.Values
                |> Seq.tryFind (fun n -> n.PlayerId = player && n.BuyerClubId = buyer)
                |> Option.map _.Deadline

            matter
                Stakes.AChance
                due
                (es' "La oferta se cae y tu jugador se queda." "The bid lapses and your player stays.")
                (es' "Responder" "Answer")
                (Route.Transfers TransferRoute.IncomingOffers)
        | None, InboxContent.BidBeaten(rival, _, _, closes) ->
            matter
                Stakes.AChance
                (Some closes)
                (es' $"Se lo queda {Formatters.clubName gs rival}." $"{Formatters.clubName gs rival} get him.")
                (es' "Ver la puja" "See the bidding")
                talks
        | None, InboxContent.TalksAnswer(_, player, stage) ->
            let due =
                match stage with
                | NegotiationStage.CounterReceived _ ->
                    gs.PendingNegotiations.Values
                    |> Seq.tryFind (fun n -> n.PlayerId = player && n.BuyerClubId = gs.UserClubId)
                    |> Option.map _.Deadline
                | _ -> None

            matter Stakes.AChance due (MarketText.answer gs stage) (es' "Seguir" "Go on") talks
        | None, InboxContent.CallUpListCloses(_, gathers) ->
            matter
                Stakes.HisWord
                (Some gathers)
                (es'
                    "Los lugares que dejes abiertos los llenan los que mejor llegan."
                    "The places you leave open go to the players in the best shape.")
                (es' "Ver la lista" "See the list")
                Route.NationalSquad
        | None, _ ->
            matter Stakes.AChance None (es' "Espera tu respuesta." "It is waiting for you.") (es' "Abrir" "Open") inbox

    // A contract that ends in five months can wait for a bid that is answered tomorrow, whatever each one costs.
    let private soonDays = 3

    let private isSoon (gs: GameState) (matter: Matter) =
        matter.Stakes = Stakes.Everything
        || matter.Due
           |> Option.exists (fun due -> (due.Date - gs.CurrentDate.Date).Days <= soonDays)

    /// Everything that needs the manager: first what runs out within days, then the rest. In each group the worst to
    /// leave comes first and, among equals, the one that runs out sooner.
    let today (gs: GameState) (elevenIsReady: bool) : Matter list =
        if not (gs.Clubs.ContainsKey gs.UserClubId) then
            []
        else
            let isNational = (NationalSquad.managed gs).IsSome

            [ yield! eleven gs elevenIsReady
              yield! job gs
              if not isNational then
                  yield! contracts gs
              yield!
                  gs.Inbox
                  |> List.filter (fun m -> m.RequiresAction && m.ActionTaken <> Some true)
                  |> List.map (asked gs) ]
            |> List.sortBy (fun m ->
                not (isSoon gs m), m.Stakes, m.Due |> Option.defaultValue DateTime.MaxValue, m.Message)

    /// The messages that are out of the manager's hands if he lets another day go by. An advance waits for these and for
    /// nothing else he has already seen: what has no date, or has days left, stays on his list.
    let lastCalls (gs: GameState) : MessageId list =
        today gs true
        |> List.filter (fun m -> m.Due |> Option.exists (fun due -> (due.Date - gs.CurrentDate.Date).Days <= 1))
        |> List.choose _.Message
