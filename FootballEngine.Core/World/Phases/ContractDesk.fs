namespace FootballEngine.World.Phases

open System
open FootballEngine
open FootballEngine.Domain
open FootballEngine.World

/// The contract decisions of AI clubs during the season: renewing a player in his last year before the roll, answering
/// a player who has outgrown his wage, and signing players in the last months of their contracts for free. The roll
/// applies the free moves before any contract expires. The club the user manages decides its own contracts.
module ContractDesk =

    let private contracted (clubId: ClubId) (gs: GameState) : Player list =
        GameState.affiliatedPlayers clubId gs
        |> List.filter (fun p -> (Player.contractOf p).IsSome)

    let private wageRoom (club: Club) =
        club.Finance.WageBudget - club.Finance.WageCommitment

    let private updatePlayer (playerId: PlayerId) (change: Player -> Player) (gs: GameState) =
        { gs with
            Players = gs.Players |> Map.change playerId (Option.map change) }

    /// An AI club answers each player who has outgrown his contract. A club that counts on him (inside its renewal
    /// rank) and has the wage room pays what his skill now commands; otherwise his contract stalls and he is
    /// unsettled, as a player the user refuses is.
    let answerRaises
        (population: PopulationConfig)
        (situations: WorldSituationConfig)
        (managed: ClubId option)
        (gs: GameState)
        : GameState =
        let raised =
            gs.Clubs
            |> Map.toList
            |> List.filter (fun (clubId, club) -> club.Kind = ClubKind.Professional && managed <> Some clubId)
            |> List.fold
                (fun (state: GameState) (clubId, _) ->
                    // Squads come from the day's players: a raise changes no affiliation or skill, and reading them
                    // from the folded state would rebuild the affiliation index after every raise.
                    let squad = contracted clubId gs
                    let ranks = TransferNegotiation.skillRanks squad

                    squad
                    |> List.filter (fun p ->
                        ContractRules.outgrown situations gs.Clubs[clubId] p
                        && p.Mood.Unrest <> Some UnrestReason.ContractStalled)
                    |> List.sortBy (fun p -> -p.CurrentSkill, p.Id)
                    |> List.fold
                        (fun (state: GameState) p ->
                            match state.Clubs |> Map.tryFind clubId, Player.contractOf p with
                            | Some club, Some contract ->
                                let wanted =
                                    ranks
                                    |> Map.tryFind p.Id
                                    |> Option.exists (fun rank -> rank < population.RenewSquadRank)

                                let salary = Wages.at club p.CurrentSkill
                                let extra = Finance.annualWage (salary - contract.Salary)

                                if wanted && wageRoom club >= extra then
                                    let paid =
                                        updatePlayer
                                            p.Id
                                            (fun q ->
                                                { q with
                                                    Affiliation =
                                                        Contracted(clubId, { contract with Salary = salary })
                                                    Mood =
                                                        PlayerMood.shift
                                                            state.CurrentDate
                                                            MoraleCause.WageRaised
                                                            situations.WageRaiseMorale
                                                            q.Mood })
                                            state
                                        |> TransferMarket.ownerPaysRaise p.Id contract.Salary salary

                                    // The commitment grows with the raise at once, so the next answer sees the room left.
                                    { paid with
                                        Clubs =
                                            paid.Clubs
                                            |> Map.add
                                                clubId
                                                { club with
                                                    Finance =
                                                        { club.Finance with
                                                            WageCommitment = club.Finance.WageCommitment + extra } } }
                                else
                                    updatePlayer
                                        p.Id
                                        (fun q ->
                                            { q with
                                                Mood =
                                                    { (PlayerMood.shift
                                                          state.CurrentDate
                                                          MoraleCause.WageRefused
                                                          situations.WageRefuseMorale
                                                          q.Mood) with
                                                        Unrest = Some UnrestReason.ContractStalled } })
                                        state
                            | _ -> state)
                        state)
                gs

        Economy.refreshWageCommitments raised

    /// Whether `date` falls in the months before the roll when a player whose contract ends at it may agree to leave
    /// for free: from PreContractFromMonth of the year the season ends, until the roll on 1 July.
    let inPreContractMonths (market: MarketConfig) (season: int) (date: DateTime) : bool =
        date.Year = season + 1
        && date.Month >= market.PreContractFromMonth
        && date.Month < 7

    /// Players whose contract ends at the next roll and who have not agreed anything yet, best first at each position.
    let private expiringByPosition (season: int) (gs: GameState) : Map<Position, Player list> =
        gs.Players.Values
        |> Seq.filter (fun p ->
            not (gs.Market.PreContracts.ContainsKey p.Id)
            && not (gs.Market.Loans.ContainsKey p.Id)
            && Player.contractOf p |> Option.exists (fun c -> c.ExpiryYear <= season))
        |> Seq.groupBy _.Position
        |> Seq.map (fun (position, players) ->
            position, players |> Seq.sortBy (fun p -> -p.CurrentSkill, p.Id) |> List.ofSeq)
        |> Map.ofSeq

    let private promisedTo (clubId: ClubId) (gs: GameState) : (PlayerId * PreContract) list =
        gs.Market.PreContracts
        |> Map.toList
        |> List.filter (fun (_, agreed) -> agreed.Club = clubId)

    /// On each Monday of the pre-contract months, every AI club with a need looks at the players whose contracts end at
    /// the roll and agrees a free move with the best one at a needed position who wants it, if the wage fits. Bigger
    /// clubs ask first, as the best players hear from them first. A player already agreed counts as part of the squad,
    /// so a need is answered once, and a club agrees no more players than fit its target size beside those staying.
    let signPreContracts (market: MarketConfig) (people: PeopleConfig) (managed: ClubId option) (gs: GameState) =
        let date = gs.CurrentDate

        if
            date.DayOfWeek <> DayOfWeek.Monday
            || not (inPreContractMonths market gs.Season date)
        then
            gs
        else
            let expiring = expiringByPosition gs.Season gs

            gs.Clubs.Values
            |> Seq.filter (fun c ->
                c.Kind = ClubKind.Professional
                && managed <> Some c.Id
                && not (FinanceControl.embargoed c.Finance))
            |> Seq.sortBy (fun c -> -c.Reputation, c.Id)
            |> Seq.fold
                (fun (state: GameState) buyer ->
                    let incoming =
                        promisedTo buyer.Id state
                        |> List.choose (fun (id, _) -> state.Players |> Map.tryFind id)


                    let squad = contracted buyer.Id state @ incoming

                    let staying =
                        contracted buyer.Id state
                        |> List.filter (fun p ->
                            Player.contractOf p |> Option.exists (fun c -> c.ExpiryYear > state.Season))

                    let room = market.TargetSquadMax - staying.Length - incoming.Length
                    let needs = SquadAnalysis.assessNeeds market squad

                    let positions =
                        needs
                        |> List.map (function
                            | NeedsPosition p
                            | NeedsDepth p
                            | NeedsQualityUpgrade p -> p)
                        |> List.distinct

                    positions
                    |> List.fold
                        (fun (state: GameState, signed: int) position ->
                            if signed >= market.PreContractsPerClubPerWeek || signed >= room then
                                state, signed
                            else
                                // The wages already promised take their part of the room, or every spring signing would
                                // be measured against the same money and the club would start July over its budget.
                                let room =
                                    wageRoom buyer
                                    - (promisedTo buyer.Id state
                                       |> List.sumBy (fun (_, agreed) -> Finance.annualWage agreed.Salary))

                                let pick =
                                    expiring
                                    |> Map.tryFind position
                                    |> Option.defaultValue []
                                    |> List.tryPick (fun candidate ->
                                        match state.Players |> Map.tryFind candidate.Id with
                                        | Some p when
                                            not (state.Market.PreContracts.ContainsKey p.Id)
                                            && Player.clubOf p <> Some buyer.Id
                                            ->
                                            let current = Player.clubOf p |> Option.bind state.Clubs.TryFind
                                            let salary = TransferNegotiation.offerSalaryFor market people buyer p

                                            let move: TransferNegotiation.PlayerMove =
                                                { Buyer = buyer
                                                  BuyerSquad = squad
                                                  Current = current
                                                  CurrentSquad =
                                                    current
                                                    |> Option.map (fun c -> contracted c.Id state)
                                                    |> Option.defaultValue []
                                                  // Free moves are agreed by AI clubs only.
                                                  Rapport = 0.0 }

                                            let affordable = room >= Finance.annualWage salary

                                            match TransferNegotiation.playerResponse market people move p salary with
                                            | ContractOffered(agreed, years) when affordable ->
                                                Some(p, agreed, years)
                                            | _ -> None
                                        | _ -> None)

                                match pick with
                                | Some(p, salary, years) ->
                                    let preContract =
                                        { Club = buyer.Id
                                          Salary = salary
                                          Years = years
                                          Signed = date }

                                    { state with
                                        Market =
                                            { state.Market with
                                                PreContracts = state.Market.PreContracts |> Map.add p.Id preContract } },
                                    signed + 1
                                | None -> state, signed)
                        (state, 0)
                    |> fst)
                gs

    /// At the roll, before any contract expires, each pre-contract takes effect: the player joins his new club for no
    /// fee on the agreed wage, with the new club's release clause. A pre-contract whose club or player is gone lapses.
    let applyPreContracts (market: MarketConfig) (gs: GameState) : GameState =
        let applied =
            gs.Market.PreContracts
            |> Map.fold
                (fun (state: GameState) playerId agreed ->
                    match state.Players |> Map.tryFind playerId with
                    | Some p when state.Clubs.ContainsKey agreed.Club && (Player.contractOf p).IsSome ->
                        Transfer.joinOnPreContract
                            agreed.Club
                            agreed.Salary
                            agreed.Years
                            (ContractRules.clausesFor market p None)
                            playerId
                            state
                    | _ -> state)
                gs

        { applied with
            Market =
                { applied.Market with
                    PreContracts = Map.empty } }

    /// The day's contract desk: on the first of each month raises are answered and wanted players in their last year
    /// are renewed; on Mondays of the pre-contract months free moves are agreed.
    let run (ctx: WorldContext) (gs: GameState) : GameState =
        let engine = ctx.Engine

        let monthly =
            if WorldAgenda.contains MonthStarts ctx.DayEvents then
                gs
                |> answerRaises engine.Population engine.Situations ctx.ManagedClub
                |> Population.renewExpiring engine.Market engine.Identity engine.Population gs.Season gs.CurrentDate
            else
                gs

        signPreContracts engine.Market engine.People ctx.ManagedClub monthly
