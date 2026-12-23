namespace FootballEngine.World

open FootballEngine

open System
open FootballEngine.Domain

/// What clubs earn and may spend: weekly TV and sponsor money, gate receipts, the prize table, and the budgets built on them.
module Economy =

    // Clubs outside every league pass Int32.MaxValue and so take the deepest entry.
    let private atLevel (values: 'T list) (level: int) : 'T = values[min level (values.Length - 1)]

    // Budgets, bills and the world index ask for the league of every club many times a day; the answer depends only on
    // the competitions map and the season, so it is built once per map instance and season.
    let private leagues =
        System.Runtime.CompilerServices.ConditionalWeakTable<
            Map<CompetitionId, Competition>,
            System.Collections.Concurrent.ConcurrentDictionary<int, Map<ClubId, int * int>>
         >()

    /// Level and size of the current season's league that lists each club.
    let leagueIndex (gs: GameState) : Map<ClubId, int * int> =
        leagues
            .GetValue(
                gs.Competitions,
                fun _ -> System.Collections.Concurrent.ConcurrentDictionary<int, Map<ClubId, int * int>>()
            )
            .GetOrAdd(
                gs.Season,
                fun season ->
                    gs.Competitions
                    |> Map.values
                    |> Seq.fold
                        (fun index comp ->
                            match comp.Type with
                            | NationalLeague(LeagueLevel level, _) when comp.Season = season ->
                                comp.ClubIds
                                |> List.fold (fun acc clubId -> Map.add clubId (level, comp.ClubIds.Length) acc) index
                            | _ -> index)
                        Map.empty
            )

    let private levelOf (leagues: Map<ClubId, int * int>) (clubId: ClubId) : int =
        leagues
        |> Map.tryFind clubId
        |> Option.map fst
        |> Option.defaultValue Int32.MaxValue

    let broadcastPerWeek (config: EconomyConfig) (level: int) : Money = atLevel config.BroadcastPerWeek level

    /// What a shirt is worth a year at `club`'s standing now: the rate a new deal is signed at.
    let sponsorValue (config: EconomyConfig) (club: Club) : Money =
        config.SponsorPerReputationPerWeek
        * decimal club.Reputation
        * Finance.weeksPerYear

    /// A week of the club's running deal; a club with no deal sells its shirt week by week at its standing's rate.
    let sponsorshipPerWeek (config: EconomyConfig) (club: Club) : Money =
        match club.Finance.Sponsor with
        | Some deal -> Money.ofDecimal (Decimal.Round(Money.toDecimal deal.AnnualValue / Finance.weeksPerYear, 2))
        | None -> config.SponsorPerReputationPerWeek * decimal club.Reputation

    /// Signs a new shirt deal for every professional club whose deal has run out by `season`, at the value its
    /// standing now commands, for DealSeasons seasons. At world creation (`stagger`) the deals are spread over the
    /// cycle by club id, so the market does not renew every shirt in the same summer.
    let signSponsors (config: EconomyConfig) (sponsor: SponsorConfig) (stagger: bool) (season: int) (gs: GameState) =
        { gs with
            Clubs =
                gs.Clubs
                |> Map.map (fun clubId club ->
                    let due =
                        match club.Finance.Sponsor with
                        | Some deal -> deal.LastSeason < season
                        | None -> true

                    if club.Kind = ClubKind.Professional && due then
                        let length =
                            if stagger then
                                1 + (int clubId % sponsor.DealSeasons)
                            else
                                sponsor.DealSeasons

                        { club with
                            Finance =
                                { club.Finance with
                                    Sponsor =
                                        Some
                                            { AnnualValue = sponsorValue config club
                                              LastSeason = season + length - 1 } } }
                    else
                        club) }

    /// Prize for a finish with `below` clubs under it in a league at `level`.
    let meritFor (config: EconomyConfig) (level: int) (below: int) : Money =
        atLevel config.MeritBase level
        + decimal below * atLevel config.MeritPerPositionAbove level

    /// People who would come to a match if every one of them found a seat.
    let support (config: EconomyConfig) (reputation: int) : float =
        float config.SupportBase + config.SupportPerReputation * float reputation

    /// The crowd an ordinary match draws, before anyone is turned away.
    let ordinaryCrowd (config: EconomyConfig) (reputation: int) : float =
        support config reputation * config.FillBase

    let private seated (seats: int) (crowd: float) =
        min seats (int (Math.Round(crowd, MidpointRounding.AwayFromZero)))

    // Mood runs 0..100, so (mood - 50) / 50 is the fans' pull from -1 (hostile) to +1 (euphoric).
    let fillRate
        (config: EconomyConfig)
        (rivalryConfig: RivalryConfig)
        (homeReputation: int)
        (awayReputation: int)
        (fansMood: int)
        (cupTie: bool)
        (rivalry: bool)
        : float =
        let fansPull = float (fansMood - 50) / 50.0
        let rivalPull = float (awayReputation - homeReputation) / config.RivalReputationGap
        let cupPull = if cupTie then config.FillCupBonus else 0.0

        // A derby sells seats to the travelling side and to people who only come to see it; only a rivalry adds this.
        let rivalryPull = if rivalry then rivalryConfig.FillRivalryWeight else 0.0

        Math.Clamp(
            config.FillBase
            + config.FillFansWeight * fansPull
            + config.FillRivalWeight * rivalPull
            + cupPull
            + rivalryPull,
            config.FillMin,
            1.0
        )

    let attendance
        (config: EconomyConfig)
        (rivalryConfig: RivalryConfig)
        (seats: int)
        (homeReputation: int)
        (awayReputation: int)
        (fansMood: int)
        (cupTie: bool)
        (rivalry: bool)
        : int =
        let fill =
            fillRate config rivalryConfig homeReputation awayReputation fansMood cupTie rivalry

        seated seats (support config homeReputation * fill)

    let ticketPrice (config: EconomyConfig) (reputation: int) : Money =
        config.TicketBase + config.TicketPerReputation * decimal reputation

    let private ordinaryGate (config: EconomyConfig) (club: Club) : Money =
        let crowd =
            seated (Stadium.capacity club.Stadium) (ordinaryCrowd config club.Reputation)

        decimal crowd * ticketPrice config club.Reputation

    let gateReceipts
        (config: EconomyConfig)
        (rivalryConfig: RivalryConfig)
        (seats: int)
        (homeReputation: int)
        (awayReputation: int)
        (fansMood: int)
        (cupTie: bool)
        (rivalry: bool)
        : Money =
        decimal (attendance config rivalryConfig seats homeReputation awayReputation fansMood cupTie rivalry)
        * ticketPrice config homeReputation

    // Several phases of one day read the bills of the same player map; the totals are summed once per map instance,
    // in the map's key order, so the decimals match a fold over the map exactly.
    let private playerBills =
        System.Runtime.CompilerServices.ConditionalWeakTable<Map<PlayerId, Player>, Lazy<Map<ClubId, Money>>>()

    /// The weekly salaries each club's contracts hold, one total per club, before any loan moves a share of them.
    let private contractBills (gs: GameState) : Map<ClubId, Money> =
        playerBills
            .GetValue(
                gs.Players,
                fun players ->
                    lazy
                        (let totals = System.Collections.Generic.Dictionary<ClubId, Money>()

                         for player in players.Values do
                             match player.Affiliation with
                             | Contracted(clubId, contract) ->
                                 match totals.TryGetValue clubId with
                                 | true, total -> totals[clubId] <- total + contract.Salary
                                 | false, _ -> totals[clubId] <- Money.zero + contract.Salary
                             | _ -> ()

                         totals |> Seq.map (fun kv -> kv.Key, kv.Value) |> Map.ofSeq)
            )
            .Value

    /// The weekly player wages each club pays. A loan moves the borrower's share of the player's wage from the owner's
    /// bill to the borrower's, so a club that lends a player saves the share the agreement gives away.
    let weeklyPlayerBills (gs: GameState) : Map<ClubId, Money> =
        let bills = contractBills gs

        if gs.Market.Loans.IsEmpty then
            bills
        else
            gs.Market.Loans
            |> Map.fold
                (fun (bills: Map<ClubId, Money>) playerId loan ->
                    match gs.Players |> Map.tryFind playerId |> Option.bind Player.contractOf with
                    | Some contract ->
                        let moved =
                            Money.ofDecimal (
                                Decimal.Round(Money.toDecimal contract.Salary * loan.WageShareDestination, 2)
                            )

                        let owner = bills |> Map.tryFind loan.Origin |> Option.defaultValue Money.zero

                        let borrower =
                            bills |> Map.tryFind loan.Destination |> Option.defaultValue Money.zero

                        bills
                        |> Map.add loan.Origin (owner - moved)
                        |> Map.add loan.Destination (borrower + moved)
                    | None -> bills)
                bills

    // A national squad's coach is paid by the federation, not by a club's ledger, so national squads book no staff bills.
    let weeklyStaffBills (gs: GameState) : Map<ClubId, Money> =
        gs.Staff
        |> Map.fold
            (fun bills _ staff ->
                match staff.Contract with
                | Some contract when
                    gs.Clubs
                    |> Map.tryFind contract.ClubId
                    |> Option.exists (fun club -> club.Kind = ClubKind.Professional)
                    ->
                    bills
                    |> Map.change contract.ClubId (fun total -> Some(defaultArg total Money.zero + contract.Salary))
                | _ -> bills)
            Map.empty

    /// Cash as it stood before today's postings, rebuilt from today's ledger entries so no state is stored between days.
    let cashBeforeToday (date: DateTime) (finance: ClubFinance) : Money =
        let cashOf (postings: LedgerPosting list) =
            postings
            |> List.filter (fun p -> p.Account = CashAccount)
            |> List.sumBy _.Amount

        let postedToday =
            finance.Ledger
            |> List.filter (fun entry -> entry.Date.Date = date.Date)
            |> List.sumBy (fun entry -> cashOf entry.Debits - cashOf entry.Credits)

        finance.Cash - postedToday

    let private recordIncome
        (date: DateTime)
        (operationId: string)
        (item: LedgerItem)
        (amount: Money)
        (clubId: ClubId)
        (gs: GameState)
        : GameState =
        // The ledger rejects an empty entry, so a club with nothing to receive has nothing to post.
        if amount <= Money.zero then
            gs
        else
            match Map.tryFind clubId gs.Clubs with
            | None -> gs
            | Some club ->
                let finance =
                    Finance.recordRevenue date operationId (LedgerCause.Received item) item amount None club.Finance
                    |> Result.defaultValue club.Finance

                { gs with
                    Clubs = gs.Clubs |> Map.add clubId { club with Finance = finance } }

    /// One broadcast and one sponsorship entry per club; called on the Monday that pays the week's wages.
    let creditWeeklyIncome (config: EconomyConfig) (date: DateTime) (gs: GameState) : GameState =
        let leagues = leagueIndex gs

        gs.Clubs
        |> Map.toList
        |> List.filter (fun (_, club) -> club.Kind = ClubKind.Professional)
        |> List.fold
            (fun state (clubId, club) ->
                let level = levelOf leagues clubId

                state
                |> recordIncome
                    date
                    $"broadcast:{int clubId}:{date:yyyyMMdd}"
                    LedgerItem.Broadcast
                    (broadcastPerWeek config level)
                    clubId
                |> recordIncome
                    date
                    $"sponsor:{int clubId}:{date:yyyyMMdd}"
                    LedgerItem.Sponsorship
                    (sponsorshipPerWeek config club)
                    clubId)
            gs

    /// The home club takes the gate; the visitors earn nothing from the ticket office.
    let creditMatchday
        (config: EconomyConfig)
        (rivalryConfig: RivalryConfig)
        (date: DateTime)
        (fixture: MatchFixture)
        (gs: GameState)
        : GameState =
        match Map.tryFind fixture.HomeClubId gs.Clubs, Map.tryFind fixture.AwayClubId gs.Clubs with
        // A national match has no gate: its squads book no receipts.
        | Some home, Some away when home.Kind = ClubKind.Professional && away.Kind = ClubKind.Professional ->
            let rivalry =
                GameState.isRivalry rivalryConfig fixture.HomeClubId fixture.AwayClubId gs

            let receipts =
                gateReceipts
                    config
                    rivalryConfig
                    (Stadium.capacity home.Stadium)
                    home.Reputation
                    away.Reputation
                    home.FansMood
                    (MatchFixture.isKnockout fixture)
                    rivalry

            recordIncome date $"matchday:{int fixture.Id}" LedgerItem.Matchday receipts fixture.HomeClubId gs
        | _ -> gs

    /// Prize for each league finish, paid when the season closes; the table's bottom club still earns the base merit.
    let creditCompetitionPrizes (config: EconomyConfig) (gs: GameState) : GameState =
        (gs, gs.Competitions)
        ||> Map.fold (fun state _ comp ->
            match comp.Type with
            | NationalLeague(LeagueLevel level, _) ->
                let ranked = Competition.rankedStandings comp

                ranked
                |> List.mapi (fun index (clubId, _) -> clubId, ranked.Length - 1 - index)
                |> List.fold
                    (fun acc (clubId, below) ->
                        recordIncome
                            gs.CurrentDate
                            $"league-revenue:{int clubId}:{gs.Season}"
                            LedgerItem.CompetitionPrize
                            (meritFor config level below)
                            clubId
                            acc)
                    state
            | _ -> state)

    let private expectedFor (config: EconomyConfig) (leagues: Map<ClubId, int * int>) (club: Club) : Money =
        let level, size =
            leagues |> Map.tryFind club.Id |> Option.defaultValue (Int32.MaxValue, 0)

        let weekly = broadcastPerWeek config level + sponsorshipPerWeek config club
        let gate = ordinaryGate config club

        // A club outside every league earns no prize, so merit is only counted for a club that has a table to finish in.
        let merit =
            if size = 0 then
                Money.zero
            else
                meritFor config level (size / 2)

        let homeMatches = max 0 (size - 1) + config.CupHomeMatchesEstimate

        Finance.weeksPerYear * weekly + decimal homeMatches * gate + merit

    /// What a club can count on in a season: broadcast, sponsorship, a season's home gates and a mid-table prize.
    let expectedAnnualRevenue (config: EconomyConfig) (gs: GameState) (clubId: ClubId) : Money =
        match Map.tryFind clubId gs.Clubs with
        | None -> Money.zero
        | Some club -> expectedFor config (leagueIndex gs) club

    /// The dividend `club`'s owners take at the roll: DividendShare of its cash above DividendReserveRevenueShare of a
    /// year's expected income, rounded down to the cent. Zero for a club with no more than that in the bank.
    let dividendFor (config: EconomyConfig) (leagues: Map<ClubId, int * int>) (club: Club) : Money =
        let reserve =
            expectedFor config leagues club * decimal config.DividendReserveRevenueShare

        let excess =
            club.Finance.Cash - max reserve club.Finance.BoardPolicy.MinimumCashReserve

        if club.Kind <> ClubKind.Professional || excess <= Money.zero then
            Money.zero
        else
            Money.ofDecimal (Math.Floor(Money.toDecimal excess * decimal config.DividendShare * 100m) / 100m)

    /// The owners of every professional club with cash above its reserve take their dividend; run at the season roll,
    /// before the budgets read the cash that is left.
    let payDividends (config: EconomyConfig) (gs: GameState) : GameState =
        let leagues = leagueIndex gs

        let changed =
            gs.Clubs
            |> Map.toList
            |> List.choose (fun (clubId, club) ->
                let dividend = dividendFor config leagues club

                if dividend <= Money.zero then
                    None
                else
                    Finance.recordExpense
                        gs.CurrentDate
                        $"dividend:{int clubId}:{gs.Season}"
                        (LedgerCause.Paid LedgerItem.Dividend)
                        LedgerItem.Dividend
                        dividend
                        (Some LedgerParty.Owners)
                        club.Finance
                    |> Result.toOption
                    |> Option.map (fun finance -> clubId, { club with Finance = finance }))

        { gs with
            Clubs = changed |> List.fold (fun clubs (id, club) -> Map.add id club clubs) gs.Clubs }

    /// The relegation clause of every contract at a club that `after`'s leagues place below where `before`'s had it:
    /// the player's wage falls by RelegationWageCut, rounded to the cent. A club in no league in either season has
    /// nothing to compare and keeps its contracts.
    let applyRelegationClauses (config: EconomyConfig) (before: GameState) (after: GameState) : GameState =
        let levelsBefore = leagueIndex before
        let levelsAfter = leagueIndex after

        let relegated =
            levelsAfter
            |> Map.filter (fun clubId (level, _) ->
                match levelsBefore |> Map.tryFind clubId with
                | Some(previous, _) -> level > previous
                | None -> false)

        if relegated.IsEmpty then
            after
        else
            let keep = 1m - decimal config.RelegationWageCut

            { after with
                Players =
                    after.Players
                    |> Map.map (fun _ p ->
                        match p.Affiliation with
                        | Contracted(clubId, contract) when relegated.ContainsKey clubId ->
                            { p with
                                Affiliation =
                                    Contracted(
                                        clubId,
                                        { contract with
                                            Salary =
                                                Money.ofDecimal (
                                                    Decimal.Round(Money.toDecimal contract.Salary * keep, 2)
                                                ) }
                                    ) }
                        | _ -> p) }

    /// The weekly upkeep of each professional club's ground: a share of its expected income, so a bigger club runs a
    /// bigger ground, plus the upkeep of every level of its academy, training centre and scouting network. A national
    /// squad has no facilities of its own.
    let weeklyFacilitiesBills
        (config: EconomyConfig)
        (infrastructure: InfrastructureConfig)
        (gs: GameState)
        : Map<ClubId, Money> =
        let leagues = leagueIndex gs

        gs.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.map (fun _ club ->
            Money.ofDecimal (
                Decimal.Round(
                    Money.toDecimal (expectedFor config leagues club * decimal config.FacilitiesRevenueShare)
                    / Finance.weeksPerYear,
                    2
                )
            )
            + ClubInfrastructure.weeklyUpkeep infrastructure club)
        |> Map.filter (fun _ amount -> amount > Money.zero)

    /// How a club stands with its money: Strained is cash under zero, Crisis is debt past the board's limit.
    type CrisisLevel =
        | Healthy
        | Strained
        | Crisis

    let crisisLevel (club: Club) : CrisisLevel =
        if Finance.inCrisis club.Finance then Crisis
        elif club.Finance.Cash < Money.zero then Strained
        else Healthy

    /// The annual bill a club pays whoever plays: its staff and the upkeep of its ground and facilities.
    let annualFixedCosts (config: EconomyConfig) (infrastructure: InfrastructureConfig) (gs: GameState) =
        let staff = weeklyStaffBills gs
        let facilities = weeklyFacilitiesBills config infrastructure gs

        fun (clubId: ClubId) ->
            let weekly (bills: Map<ClubId, Money>) =
                bills |> Map.tryFind clubId |> Option.defaultValue Money.zero

            Finance.annualWage (weekly staff + weekly facilities)

    /// The player wage bill a club's income can carry: WageRevenueRatio of expected income covers every recurring cost,
    /// so the staff and facilities bills come out of it first. A third-division club whose coaches and academy take a
    /// quarter of its income has that much less for its squad; reading the ratio as players alone left those clubs
    /// spending past their income.
    let playerWagePlan (config: EconomyConfig) (expected: Money) (annualFixed: Money) : Money =
        max Money.zero (expected * decimal config.WageRevenueRatio - annualFixed)

    /// Every board sets the money it keeps in the bank: its model's share of a year's expected income. Run before the
    /// dividend and the budgets, which both start above it.
    let setReserves (config: EconomyConfig) (identity: IdentityConfig) (gs: GameState) : GameState =
        let leagues = leagueIndex gs

        { gs with
            Clubs =
                gs.Clubs
                |> Map.map (fun _ club ->
                    match club.Kind with
                    | ClubKind.NationalTeam _ -> club
                    | ClubKind.Professional ->
                        let share = (ClubPolicy.profileOf identity club).CashReserveShare

                        { club with
                            Finance =
                                { club.Finance with
                                    BoardPolicy =
                                        { club.Finance.BoardPolicy with
                                            MinimumCashReserve =
                                                Money.ofDecimal (
                                                    Decimal.Round(
                                                        Money.toDecimal (expectedFor config leagues club)
                                                        * decimal share,
                                                        2
                                                    )
                                                ) } } }) }

    /// The transfer money a board releases: TransferCashShare of the cash above its reserve, as its model shares it out.
    /// The one rule every club's transfer budget follows, the user's included, at the roll and at the winter window.
    let transferRelease (config: EconomyConfig) (identity: IdentityConfig) (club: Club) : Money =
        let spare =
            max Money.zero (club.Finance.Cash - club.Finance.BoardPolicy.MinimumCashReserve)

        (ClubPolicy.shapeBudget
            identity
            club
            (crisisLevel club = Crisis)
            Money.zero
            { Transfers = spare * decimal config.TransferCashShare
              Wages = Money.zero
              Infrastructure = Money.zero })
            .Transfers

    /// At the winter window every board reads its cash again and tops the transfer budget up to what the same rule would
    /// release now. It never takes money back: a coach who saved his budget keeps it.
    let reviewTransferBudgets (config: EconomyConfig) (identity: IdentityConfig) (gs: GameState) : GameState =
        { gs with
            Clubs =
                gs.Clubs
                |> Map.map (fun _ club ->
                    let released = transferRelease config identity club

                    if club.Kind <> ClubKind.Professional || released <= club.Finance.TransferBudget then
                        club
                    else
                        let budget =
                            { Transfers = released
                              Wages = club.Finance.WageBudget
                              Infrastructure = club.Finance.InfrastructureBudget }

                        { club with
                            Finance =
                                club.Finance
                                |> Finance.approveBudget $"winter-review:{int club.Id}:{gs.Season}" budget
                                |> Result.defaultValue club.Finance }) }

    /// The wage level at which a squad that costs `goingBill` at the going wage would cost WageScaleAim of `carried`, the
    /// bill the club's income can carry, within the bounds players accept. It is what makes wages follow income both
    /// ways: a club that grows pays more for the same player. Money in the bank does not set it, since a contract
    /// outlives the money.
    let private wageScale (config: EconomyConfig) (goingBill: Money) (carried: Money) : float =
        if goingBill <= Money.zero then
            1.0
        else
            Math.Clamp(
                config.WageScaleAim * Money.toFloat carried / Money.toFloat goingBill,
                config.WageScaleMin,
                config.WageScaleMax
            )

    /// What each club's contracted squad would cost a year at the going wage for its skill.
    let private goingBills (gs: GameState) : Map<ClubId, Money> =
        gs.Players.Values
        |> Seq.choose (fun p ->
            match p.Affiliation with
            | Contracted(clubId, _) -> Some(clubId, Finance.annualWage (Player.playerSalary p.CurrentSkill))
            | _ -> None)
        |> Seq.groupBy fst
        |> Seq.map (fun (clubId, wages) -> clubId, wages |> Seq.sumBy snd)
        |> Map.ofSeq

    /// Sets the season's spending limits from expected income; run at world generation and at each season start.
    /// Renewals read the wage budget set here, so the season roll runs it before any contract is offered.
    let resetBudgets
        (config: EconomyConfig)
        (infrastructure: InfrastructureConfig)
        (identity: IdentityConfig)
        (gs: GameState)
        : GameState =
        let leagues = leagueIndex gs
        let bills = weeklyPlayerBills gs
        let fixedCosts = annualFixedCosts config infrastructure gs
        let going = goingBills gs

        let budgeted =
            gs.Clubs
            |> Map.map (fun clubId club ->
                let expected = expectedFor config leagues club

                let level = crisisLevel club

                // Surplus cash above the reserve funds part of the wage budget, so a club that has piled up profit can
                // afford to renew and sign. A club that is not healthy has no surplus to spend, and a club in crisis also
                // plans its bill lower, since each contract it cannot fund deepens the hole.
                let surplus =
                    match level with
                    | Healthy ->
                        decimal config.SurplusWageShare
                        * max Money.zero (club.Finance.Cash - club.Finance.BoardPolicy.MinimumCashReserve)
                    | Strained
                    | Crisis -> Money.zero

                // The board's risk policy: an ambitious board budgets above its plan, betting on the results the money
                // buys, and a cautious one below it. A board in crisis has no appetite left, so its policy can only cut.
                let risk = 1.0 + config.AmbitionWageSpan * (float club.Board.Ambition - 50.0) / 50.0

                let policy =
                    match level with
                    | Crisis -> min 1.0 risk
                    | Healthy
                    | Strained -> risk

                let carried =
                    playerWagePlan config expected (fixedCosts clubId)
                    * decimal policy
                    * (if level = Crisis then decimal config.CrisisWageCut else 1m)

                let wageBudget = carried + surplus * decimal policy

                // The plan is the same for every club; its model decides how the board splits it.
                let split (wages: Money) =
                    ClubPolicy.shapeBudget
                        identity
                        club
                        (level = Crisis)
                        expected
                        { Transfers = Money.zero
                          Wages = wages
                          Infrastructure = Money.zero }

                let budget =
                    { split wageBudget with
                        Transfers = transferRelease config identity club }

                let finance =
                    club.Finance
                    |> Finance.approveBudget $"budget:{int clubId}:{gs.Season}" budget
                    |> Result.defaultValue club.Finance

                { club with
                    Finance =
                        { finance with
                            WageCommitment =
                                Finance.annualWage (bills |> Map.tryFind clubId |> Option.defaultValue Money.zero)
                            WageScale =
                                wageScale
                                    config
                                    (going |> Map.tryFind clubId |> Option.defaultValue Money.zero)
                                    (split carried).Wages
                            BoardPolicy =
                                { finance.BoardPolicy with
                                    MaximumDebt = expected * decimal config.DebtLimitRevenueShare } } })

        { gs with Clubs = budgeted }

    /// The annual bill of current contracts is what a new wage must fit beside; it moves with every signing.
    let refreshWageCommitments (gs: GameState) : GameState =
        let bills = weeklyPlayerBills gs

        // Only clubs whose commitment moved are rewritten: most days no contract changes, and an untouched club map
        // keeps every index cached against it.
        let changed =
            gs.Clubs
            |> Map.fold
                (fun changed clubId club ->
                    let commitment =
                        Finance.annualWage (bills |> Map.tryFind clubId |> Option.defaultValue Money.zero)

                    if commitment = club.Finance.WageCommitment then
                        changed
                    else
                        (clubId,
                         { club with
                             Finance =
                                 { club.Finance with
                                     WageCommitment = commitment } })
                        :: changed)
                []

        match changed with
        | [] -> gs
        | _ ->
            { gs with
                Clubs = changed |> List.fold (fun clubs (id, club) -> Map.add id club clubs) gs.Clubs }
