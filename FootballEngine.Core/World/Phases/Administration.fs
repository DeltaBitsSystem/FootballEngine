namespace FootballEngine.World.Phases

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World

/// What happens to a club still insolvent at a month end: a points sanction, wages brought under what the club can
/// earn, a takeover that restores its reserve, and a fresh start for the board and the coach.
module Administration =

    /// The annual bill of the club's own contracts: the figure insolvency is measured against.
    let annualBill (gs: GameState) (clubId: ClubId) : Money =
        GameState.getSquad clubId gs
        |> List.filter (fun p -> Player.clubOf p = Some clubId)
        |> List.sumBy (fun p ->
            match Player.contractOf p with
            | Some contract -> Finance.annualWage contract.Salary
            | None -> Money.zero)

    /// Insolvent is cash below the same number of years of wages the world invariants report (InsolvencyWageYears).
    let isInsolvent (config: WorldEngineConfig) (gs: GameState) (clubId: ClubId) (club: Club) : bool =
        let bill = annualBill gs clubId

        bill > Money.zero
        && club.Finance.Cash < -(decimal config.InsolvencyWageYears * bill)

    /// A month's accounts close on its last day, the only day a club's insolvency is judged.
    let isMonthEnd (date: DateTime) : bool =
        date.Day = DateTime.DaysInMonth(date.Year, date.Month)

    /// The season a date falls in: seasons start on 1 July, so June belongs to the season that is closing.
    let private seasonOf (date: DateTime) : int =
        if date.Month >= 7 then date.Year else date.Year - 1

    let private cooldownOver (config: BoardConfig) (date: DateTime) (club: Club) : bool =
        match club.LastAdministration with
        | None -> true
        | Some last -> seasonOf date - seasonOf last >= config.AdministrationCooldownSeasons

    let private isLeague (comp: Competition) =
        match comp.Type with
        | NationalLeague _ -> true
        | _ -> false

    /// The league a club plays in this season, when it has one.
    let private leagueOf (clubId: ClubId) (gs: GameState) : (CompetitionId * Competition) option =
        gs.Competitions
        |> Map.toList
        |> List.tryFind (fun (_, comp) -> isLeague comp && List.contains clubId comp.ClubIds)

    /// Points come off the table the club is playing in. Once its league has finished, the table is already final,
    /// so the sanction waits for the next season's table (PendingPointsDeduction) and is applied when that table opens.
    let private deductPoints (points: int) (clubId: ClubId) (gs: GameState) : GameState =
        match leagueOf clubId gs with
        | Some(compId, comp) when not (Competition.isComplete comp) ->
            let comp' =
                { comp with
                    Standings =
                        comp.Standings
                        |> Map.change clubId (fun existing ->
                            let standing =
                                existing
                                |> Option.defaultWith (fun () ->
                                    { ClubId = clubId
                                      Played = 0
                                      Won = 0
                                      Drawn = 0
                                      Lost = 0
                                      GoalsFor = 0
                                      GoalsAgainst = 0
                                      Points = 0 })

                            Some
                                { standing with
                                    Points = standing.Points - points }) }

            { gs with
                Competitions = Map.add compId comp' gs.Competitions }
        | _ ->
            { gs with
                Clubs =
                    gs.Clubs
                    |> Map.change
                        clubId
                        (Option.map (fun c ->
                            { c with
                                PendingPointsDeduction = c.PendingPointsDeduction + points })) }

    /// Applies the points held over from an administration that fell after its league ended to the new season's table.
    let settlePendingDeductions (gs: GameState) : GameState =
        gs.Clubs
        |> Map.toList
        |> List.filter (fun (_, club) -> club.PendingPointsDeduction > 0)
        |> List.fold
            (fun (state: GameState) (clubId, club) ->
                match leagueOf clubId state with
                | Some(compId, comp) ->
                    let comp' =
                        { comp with
                            Standings =
                                comp.Standings
                                |> Map.change clubId (fun existing ->
                                    let standing =
                                        existing
                                        |> Option.defaultWith (fun () ->
                                            { ClubId = clubId
                                              Played = 0
                                              Won = 0
                                              Drawn = 0
                                              Lost = 0
                                              GoalsFor = 0
                                              GoalsAgainst = 0
                                              Points = 0 })

                                    Some
                                        { standing with
                                            Points = standing.Points - club.PendingPointsDeduction }) }

                    { state with
                        Competitions = Map.add compId comp' state.Competitions
                        Clubs = state.Clubs |> Map.add clubId { club with PendingPointsDeduction = 0 } }
                | None -> state)
            gs

    /// Brings every contract above the player's wage ceiling down to it. A cut player's grievance is the existing reason
    /// closest to a pay dispute; the weekly review may clear it once the contract is no longer in its stalled window.
    let private capContracts (ceiling: float) (club: Club) (gs: GameState) : GameState =
        { gs with
            Players =
                gs.Players
                |> Map.map (fun _ p ->
                    match p.Affiliation with
                    | Contracted(owner, contract) when owner = club.Id ->
                        let limit = decimal ceiling * Wages.at club p.CurrentSkill

                        if contract.Salary > limit then
                            { p with
                                Affiliation = Contracted(owner, { contract with Salary = limit })
                                Mood =
                                    { p.Mood with
                                        Unrest = Some UnrestReason.ContractStalled } }
                        else
                            p
                    | _ -> p) }

    /// The owners put the club's cash back to its reserve. Cents are rounded up so the ledger's two-decimal cash lands at
    /// or above the reserve.
    let private takeover (date: DateTime) (clubId: ClubId) (finance: ClubFinance) : ClubFinance =
        let shortfall = finance.BoardPolicy.MinimumCashReserve - finance.Cash

        let injection =
            Money.ofDecimal (Math.Ceiling(Money.toDecimal shortfall * 100m) / 100m)

        if injection > Money.zero then
            Finance.recordRevenue
                date
                $"takeover:{int clubId}:{date:yyyyMMdd}"
                (LedgerCause.Received LedgerItem.OwnerCapital)
                LedgerItem.OwnerCapital
                injection
                (Some LedgerParty.Owners)
                finance
            |> Result.defaultValue finance
        else
            finance

    /// The club enters administration: the sanction, the wage cap, the cut contracts, the takeover and the fresh start.
    let private enter
        (config: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (date: DateTime)
        (clubId: ClubId)
        (gs: GameState)
        =
        let board = config.Board

        let expected = Economy.expectedAnnualRevenue config.Economy gs clubId

        let wageCap =
            Economy.playerWagePlan
                config.Economy
                expected
                (Economy.annualFixedCosts config.Economy config.Infrastructure gs clubId)

        let gs = deductPoints board.AdministrationPointDeduction clubId gs

        let gs =
            match gs.Clubs |> Map.tryFind clubId with
            | Some club -> capContracts board.AdministrationWageCeiling club gs
            | None -> gs

        let gs =
            { gs with
                Clubs =
                    gs.Clubs
                    |> Map.change
                        clubId
                        (Option.map (fun club ->
                            let rescued = takeover date clubId club.Finance

                            let capped =
                                { rescued with
                                    WageBudget = min rescued.WageBudget wageCap
                                    BoardPolicy =
                                        { rescued.BoardPolicy with
                                            WageApprovalLimit = min rescued.BoardPolicy.WageApprovalLimit wageCap } }

                            let rescuedClub = { club with Finance = capped }

                            { rescuedClub with
                                // The new owners read the club again: a big name with no money left is run for value.
                                Identity = ClubPolicy.reread config.Identity gs.Countries gs.Clubs rescuedClub
                                BoardConfidence = pulse.InitialBoardConfidence
                                // Restarting the coach's clock is the job-security reset: the sacking protection counts from today.
                                ManagerSince = Some date
                                LastAdministration = Some date })) }

        Economy.refreshWageCommitments gs

    /// A club insolvent again inside its administration cooldown is rescued by its owners and gets no second sanction: the
    /// reserve is restored, so the club is not left insolvent, but the points and the wage cuts are the cooldown's to avoid.
    let private rescue (date: DateTime) (clubId: ClubId) (gs: GameState) : GameState =
        { gs with
            Clubs =
                gs.Clubs
                |> Map.change
                    clubId
                    (Option.map (fun club ->
                        { club with
                            Finance = takeover date clubId club.Finance })) }

    /// Closes the accounts of every club insolvent now: a club that has not been in administration within the cooldown enters it,
    /// and one that has is rescued by its owners instead.
    let closeAccounts (config: WorldEngineConfig) (pulse: WorldPulseConfig) (gs: GameState) : GameState =
        let date = gs.CurrentDate

        gs.Clubs
        |> Map.toList
        |> List.fold
            (fun (state: GameState) (clubId, _) ->
                match Map.tryFind clubId state.Clubs with
                | Some club when isInsolvent config state clubId club ->
                    if cooldownOver config.Board date club then
                        enter config pulse date clubId state
                    else
                        rescue date clubId state
                | _ -> state)
            gs

    /// Runs at every month end, after the month's postings: the accounts close for the month.
    let apply (config: WorldEngineConfig) (pulse: WorldPulseConfig) (gs: GameState) : GameState =
        if isMonthEnd gs.CurrentDate then
            closeAccounts config pulse gs
        else
            gs
