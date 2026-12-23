namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain

/// Transfers that happened and the whispers before them.
module MarketStories =

    let private involvesUser (gs: GameState) (clubs: ClubId list) = List.contains gs.UserClubId clubs

    let private adjustMood (delta: int) (clubId: ClubId) (gs: GameState) : GameState =
        match Map.tryFind clubId gs.Clubs with
        | Some club ->
            { gs with
                Clubs =
                    Map.add
                        clubId
                        { club with
                            FansMood = Scale.clamp100 (club.FansMood + delta) }
                        gs.Clubs }
        | None -> gs

    /// Whether `player` is among the `rank` best of `squad`, counting him even when he is not listed in it.
    let private isTopOf (rank: int) (squad: Player list) (player: Player) : bool =
        (player :: (squad |> List.filter (fun p -> p.Id <> player.Id)))
        |> PlayerStories.bySkill
        |> List.truncate rank
        |> List.exists (fun p -> p.Id = player.Id)

    /// A new arrival starts clean: grievances belonged to the old club.
    let private settle (player: Player) : Player =
        { player with
            Mood =
                { player.Mood with
                    Unrest = None
                    UnrestWeeks = 0
                    BenchWeeks = 0
                    TransferListed = false
                    ClubListed = false } }

    let private applyTransfer
        (people: PeopleConfig)
        (config: WorldPulseConfig)
        (transfer: CompletedTransfer)
        (state: GameState, news: NewsCandidate list)
        : GameState * NewsCandidate list =
        match state.Players |> Map.tryFind transfer.Player with
        | None -> state, news
        | Some player ->
            let state =
                { state with
                    Players = Map.add player.Id (settle player) state.Players }

            let squadOf clubId =
                state.Clubs
                |> Map.tryFind clubId
                |> Option.map (fun club -> club.Squad |> List.choose state.Players.TryFind)
                |> Option.defaultValue []

            // The seller's squad no longer holds him, so he is re-added to judge whether he was a star there.
            let state =
                match transfer.From with
                | Some seller when isTopOf config.StarSaleTopRank (squadOf seller) player ->
                    adjustMood -config.FansStarSalePenalty seller state
                | _ -> state

            let others =
                squadOf transfer.To
                |> List.filter (fun p -> p.Id <> player.Id)
                |> PlayerStories.bySkill
                |> List.truncate config.StarSaleTopRank

            // Needs a full top group: a thin squad has no meaningful "top three" to out-class.
            let state =
                if
                    others.Length = config.StarSaleTopRank
                    && float player.CurrentSkill > (others |> List.averageBy (fun p -> float p.CurrentSkill))
                then
                    adjustMood config.FansMarqueeBoost transfer.To state
                else
                    state

            let clubs = (transfer.From |> Option.toList) @ [ transfer.To ]

            // A clause paid or a free move agreed months ahead is a story whatever the fee; a negotiated fee is news
            // only from TransferNewsMinFee up.
            let kind =
                match transfer.Route, transfer.From with
                | TransferPath.ReleaseClause, Some from ->
                    Some(NewsKind.ReleaseClausePaid(player.Id, from, transfer.To, transfer.Fee))
                | TransferPath.PreContract, Some from -> Some(NewsKind.PreContractMove(player.Id, from, transfer.To))
                | _ when transfer.Fee >= config.TransferNewsMinFee ->
                    Some(NewsKind.TransferDone(player.Id, transfer.From, transfer.To, transfer.Fee))
                | _ -> None

            let items =
                match kind with
                | Some kind ->
                    let importance =
                        if involvesUser state clubs then
                            NewsImportance.Major
                        else
                            NewsImportance.Notable

                    [ kind, importance, NewsDesk.classifyScope state clubs, clubs, [ player.Id ] ]
                | None -> []

            // A player back at a club he once called home is news whatever the fee: it is a story about the people, not the money.
            let homecomings =
                if PlayerSpells.isFormerHome people transfer.To player then
                    let importance =
                        if involvesUser state clubs then
                            NewsImportance.Major
                        else
                            NewsImportance.Notable

                    [ NewsKind.Homecoming(player.Id, transfer.To),
                      importance,
                      NewsDesk.classifyScope state clubs,
                      clubs,
                      [ player.Id ] ]
                else
                    []

            state, news @ items @ homecomings

    /// Reputation decides who can credibly be linked with whom; the roll decides whether it leaks.
    let private rumourFor
        (config: WorldPulseConfig)
        (date: DateTime)
        (negotiation: Negotiation)
        (state: GameState, news: NewsCandidate list)
        : GameState * NewsCandidate list =
        match
            state.Clubs |> Map.tryFind negotiation.BuyerClubId,
            state.Clubs |> Map.tryFind negotiation.SellerClubId,
            state.Players |> Map.tryFind negotiation.PlayerId
        with
        | Some buyer, Some seller, Some player when buyer.Reputation > seller.Reputation ->
            let roll =
                PulseRandom.seedFor state.ExecutionSeed date "rumour" (NegotiationId.value negotiation.Id)
                |> PulseRandom.roll

            if roll < config.RumourChance then
                // Interest only unsettles someone the club depends on, and never overrides a grievance he already has.
                let state =
                    if player.Mood.Unrest.IsNone && PlayerStories.isRegular config state player then
                        { state with
                            Players =
                                Map.add
                                    player.Id
                                    { player with
                                        Mood =
                                            { player.Mood with
                                                Unrest = Some UnrestReason.BiggerClubInterest } }
                                    state.Players }
                    else
                        state

                let clubs = [ seller.Id; buyer.Id ]

                let importance =
                    if involvesUser state clubs then
                        NewsImportance.Notable
                    else
                        NewsImportance.Minor

                state,
                news
                @ [ NewsKind.Rumour(player.Id, seller.Id, buyer.Id),
                    importance,
                    NewsDesk.classifyScope state clubs,
                    clubs,
                    [ player.Id ] ]
            else
                state, news
        | _ -> state, news

    let private feeOf (stage: NegotiationStage) : Money option =
        match stage with
        | NegotiationStage.OfferMade fee
        | NegotiationStage.CounterReceived(fee, _)
        | NegotiationStage.AwaitingPlayerResponse(fee, _)
        | NegotiationStage.Agreed(fee, _, _) -> Some fee
        | _ -> None

    /// Clubs of the league that lists `clubId`, or none when the club is outside every league.
    let private leagueMates (gs: GameState) (clubId: ClubId) : ClubId list =
        gs.Competitions
        |> Map.values
        |> Seq.tryPick (fun comp ->
            match comp.Type with
            | NationalLeague(_, _) when List.contains clubId comp.ClubIds -> Some comp.ClubIds
            | _ -> None)
        |> Option.defaultValue []

    /// A loss is a story for the user's club and for the top of each league, where a rival outbidding them matters.
    /// The winner is the live bid for the same player that the seller weighed above it, ties to the lower buyer id.
    let private outbidNews (market: MarketConfig) (date: DateTime) (gs: GameState) =
        let closedToday =
            gs.PendingNegotiations
            |> Map.values
            |> Seq.filter (fun n ->
                match n.Stage with
                | NegotiationStage.RejectedByClub(_, "outbid") -> n.Deadline.Date = date.Date
                | _ -> false)
            |> Seq.sortBy _.Id
            |> List.ofSeq

        let live =
            gs.PendingNegotiations
            |> Map.values
            |> Seq.filter (fun n -> not (Negotiation.isClosed n))
            |> List.ofSeq

        closedToday
        |> List.choose (fun loser ->
            let winner =
                live
                |> List.filter (fun n -> n.PlayerId = loser.PlayerId && n.BuyerClubId <> loser.BuyerClubId)
                |> List.choose (fun n -> feeOf n.Stage |> Option.map (fun fee -> fee, n))
                |> List.sortBy (fun (fee, n) -> -fee, n.BuyerClubId)
                |> List.tryHead
                |> Option.map snd

            let topOfLeague =
                let mates = leagueMates gs loser.BuyerClubId

                mates
                |> List.sortBy (fun c ->
                    -(gs.Clubs |> Map.tryFind c |> Option.map _.Reputation |> Option.defaultValue 0), c)
                |> List.truncate market.OutbidNewsRank
                |> List.contains loser.BuyerClubId

            match winner with
            | Some w when loser.BuyerClubId = gs.UserClubId || topOfLeague ->
                let clubs = [ loser.BuyerClubId; w.BuyerClubId ]

                let importance =
                    if List.contains gs.UserClubId clubs then
                        NewsImportance.Major
                    else
                        NewsImportance.Notable

                Some(
                    NewsKind.Outbid(loser.BuyerClubId, w.BuyerClubId, loser.PlayerId),
                    importance,
                    NewsDesk.classifyScope gs clubs,
                    clubs,
                    [ loser.PlayerId ]
                )
            | _ -> None)

    /// Inside a window the user's league is where the talk is: while a talk involving its clubs is open, one rumour a
    /// day may name one of them. The day's roll decides whether the gossip runs at all, and the same roll family picks
    /// the talk, so a day's rumour is a pure function of the live state and the execution seed.
    let private dailyRumour
        (market: MarketConfig)
        (config: WorldPulseConfig)
        (date: DateTime)
        (gs: GameState)
        : NewsCandidate list =
        if not (MarketConfig.windowOpen market date) then
            []
        else
            let talks =
                gs.PendingNegotiations
                |> Map.values
                |> Seq.filter (fun n ->
                    not (Negotiation.isClosed n)
                    && NewsDesk.classifyScope gs [ n.BuyerClubId; n.SellerClubId ] <> NewsScope.World)
                |> Seq.sortBy _.Id
                |> Array.ofSeq

            if talks.Length = 0 then
                []
            else
                let gossip =
                    PulseRandom.seedFor gs.ExecutionSeed date "daily-rumour" 0 |> PulseRandom.roll

                if gossip >= config.RumourChance then
                    []
                else
                    let pick =
                        PulseRandom.seedFor gs.ExecutionSeed date "daily-rumour-pick" 0
                        |> PulseRandom.roll

                    let talk = talks[min (talks.Length - 1) (int (pick * float talks.Length))]
                    let clubs = [ talk.SellerClubId; talk.BuyerClubId ]

                    [ NewsKind.Rumour(talk.PlayerId, talk.SellerClubId, talk.BuyerClubId),
                      NewsImportance.Notable,
                      NewsDesk.classifyScope gs clubs,
                      clubs,
                      [ talk.PlayerId ] ]

    let apply
        (engine: WorldEngineConfig)
        (config: WorldPulseConfig)
        (date: DateTime)
        (gs: GameState)
        : GameState * NewsCandidate list =
        let transfers = gs.PulseQueues.Transfers |> List.rev

        let settled, transferNews =
            ((gs, []), transfers)
            ||> List.fold (fun acc t -> applyTransfer engine.People config t acc)

        let fresh =
            settled.PendingNegotiations
            |> Map.values
            |> Seq.filter (fun n -> not (settled.PulseQueues.NegotiationsSeen.Contains n.Id))
            |> Seq.sortBy _.Id
            |> List.ofSeq

        let whispered, rumourNews =
            ((settled, []), fresh) ||> List.fold (fun acc n -> rumourFor config date n acc)

        // Only live ids are kept: a finished negotiation can never reappear.
        let alive = settled.PendingNegotiations |> Map.keys |> Set.ofSeq

        let queues =
            { Appearances = whispered.PulseQueues.Appearances
              Transfers = []
              NegotiationsSeen =
                Set.union
                    (Set.intersect settled.PulseQueues.NegotiationsSeen alive)
                    (fresh |> List.map _.Id |> Set.ofList) }

        let market = engine.Market

        let talkNews = dailyRumour market config date whispered

        { whispered with PulseQueues = queues }, transferNews @ outbidNews market date whispered @ rumourNews @ talkNews
