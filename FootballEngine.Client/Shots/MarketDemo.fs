namespace FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.World
open FootballEngine.World.Supervisors

/// A demo career in the middle of its transfer talks: a rival past the user's bid, a club and a player who said no, and
/// a release clause paid for one of his players. The market's own rules answer every talk, so the pages show what a
/// career would. `--shots-market <talk>` picks the talk on show: rival, club, player or deadline (the last day).
module MarketDemo =

    let private balance = BalanceConfig.defaultConfig
    let private engine = balance.World.Engine
    let private market = engine.Market

    let private firstDay accepts (from: DateTime) =
        Seq.initInfinite (float >> from.AddDays) |> Seq.find accepts

    let private context gs =
        WorldContext.create balance (WorldAgenda.eventsOn engine gs gs.CurrentDate) gs

    let private tomorrow (gs: GameState) =
        let next =
            { gs with
                CurrentDate = gs.CurrentDate.AddDays 1.0 }

        TransferSupervisor.advance (context next) next

    let private openBid buyer (player: Player) fee ceiling (gs: GameState) =
        let negotiation =
            { Transfers.newNegotiation
                  gs
                  buyer
                  (Player.clubOf player |> Option.defaultValue gs.UserClubId)
                  player.Id
                  (OfferMade fee)
                  (gs.CurrentDate.AddDays(float market.NegotiationDays)) with
                MaxFee = ceiling }

        negotiation.Id, Transfers.register negotiation gs

    /// The career, and the talk to show open on its page.
    let furnish (talk: string) (gs: GameState) : GameState * NegotiationId option =
        let isOpen = MarketConfig.windowOpen market
        let opens = gs.CurrentDate |> firstDay (isOpen >> not) |> firstDay isOpen

        let today =
            if talk = "deadline" then
                firstDay (fun day -> not (isOpen (day.AddDays 1.0))) opens
            else
                opens.AddDays 10.0

        let rich (club: Club) =
            { club with
                Finance =
                    { club.Finance with
                        TransferBudget = club.Finance.TransferBudget + 200_000_000m<eur> } }

        let others =
            gs.Clubs.Values
            |> Seq.filter (fun c -> c.Kind = ClubKind.Professional && c.Id <> gs.UserClubId)
            |> Seq.sortByDescending (fun c -> c.Reputation, c.Id)
            |> List.ofSeq

        let gs =
            { gs with
                CurrentDate = today.AddDays(-float(market.BidWindowDays + 1))
                PendingNegotiations = Map.empty
                Clubs =
                    [ gs.UserClubId; others[2].Id; others[3].Id ]
                    |> List.fold (fun clubs id -> clubs |> Map.change id (Option.map rich)) gs.Clubs }

        let user = gs.Clubs[gs.UserClubId]
        let value (p: Player) = Player.playerValue p.CurrentSkill

        let targets =
            others
            |> List.collect (fun c ->
                let squad =
                    GameState.getSquad c.Id gs
                    |> List.filter (fun p -> (Player.contractOf p).IsSome)

                squad
                |> List.filter (fun p ->
                    value p * 2m < user.Finance.TransferBudget
                    && not (TransferNegotiation.sellWouldBreakSquad market squad p.Id))
                |> List.map (fun p ->
                    p,
                    TransferNegotiation.playerResponse
                        market
                        engine.People
                        (Transfers.moveOf engine gs user c p.Id)
                        p
                        (TransferNegotiation.offerSalaryFor market engine.People user p)))
            |> List.sortByDescending (fun (p, _) -> p.CurrentSkill, p.Id)

        let willing =
            targets
            |> List.filter (fun (_, answer) -> answer.IsContractOffered)
            |> List.map fst

        let unwilling =
            targets
            |> List.choose (fun (p, answer) ->
                match answer with
                | ContractRejectedByPlayer(PlayerRefusal.PrefersToStay _) -> Some p
                | _ -> None)

        // Talks the two sides have already answered are opened first; the bidding and the clause are a day old.
        let clubNo, gs = openBid user.Id willing[1] (value willing[1] * 0.3m) None gs

        let playerNo, gs =
            openBid user.Id unwilling.Head (value unwilling.Head * 2m) None gs

        let gs =
            [ 1 .. market.BidWindowDays ] |> List.fold (fun state _ -> tomorrow state) gs

        let rival, gs = openBid user.Id willing[0] (value willing[0]) None gs

        let _, gs =
            openBid others[2].Id willing[0] (value willing[0] * 1.1m) (Some(value willing[0] * 1.3m)) gs

        let kept =
            GameState.getUserSquad gs
            |> List.sortByDescending _.CurrentSkill
            |> List.tryPick (fun p ->
                ContractRules.releaseClauseOf p
                |> Option.bind (fun clause ->
                    let id, bid = openBid others[3].Id p clause (Some clause) gs

                    match Renewals.keepTerms engine bid bid.PendingNegotiations[id] with
                    | Ok _ -> Some bid
                    | Error _ -> None))

        let gs = kept |> Option.defaultValue gs |> tomorrow

        let shown =
            match talk with
            | "club" -> clubNo
            | "player" -> playerNo
            | _ -> rival

        gs, Some shown
