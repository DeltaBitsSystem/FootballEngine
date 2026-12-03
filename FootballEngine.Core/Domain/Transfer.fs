namespace FootballEngine.Domain

open FootballEngine

open System


/// What a player answers to the wage on the table.
type PlayerResponse =
    | ContractOffered of salary: Money * years: int
    | ContractRejectedByPlayer

type TransferRecord =
    { PlayerId: PlayerId
      PlayerName: string
      FromClubName: string
      ToClubName: string
      Fee: Money
      Season: int }

/// What a selling club answers to a fee that is on the table.
type SellerVerdict =
    | AcceptFee
    | CounterAt of asking: Money
    | RefuseFee of reason: string

module TransferNegotiation =

    let private clubBudgetSafetyFactor = 1.2m

    /// Skill ranks inside a squad, best first; ties go to the lower id so the ranking is the same on every run.
    let skillRanks (squad: Player list) : Map<PlayerId, int> =
        squad
        |> List.sortBy (fun p -> -p.CurrentSkill, p.Id)
        |> List.mapi (fun rank p -> p.Id, rank)
        |> Map.ofList

    /// The price a seller asks: market value scaled by how much the club needs the player, or by a listing or crisis.
    /// A seller in crisis asks less again, since the buyer knows the club has to sell.
    let askingPrice (config: MarketConfig) (sellerInCrisis: bool) (rank: int) (p: Player) : Money =
        let multiplier =
            if p.Mood.TransferListed || sellerInCrisis then
                config.ListedSellMultiplier
            elif rank < config.ImportantSellRank then
                config.ImportantSellMultiplier
            elif rank < config.RegularSellRank then
                config.RegularSellMultiplier
            else
                config.SurplusSellMultiplier

        let multiplier =
            if sellerInCrisis then
                multiplier * config.CrisisPriceDiscount
            else
                multiplier

        Money.ofDecimal (decimal (Money.toFloat (Player.playerValue p.CurrentSkill) * multiplier))

    /// A bid at or above the ask is taken; one within the floor earns a counter at the ask; anything lower is refused.
    let sellerVerdict (config: MarketConfig) (asking: Money) (fee: Money) : SellerVerdict =
        if fee >= asking then
            AcceptFee
        elif fee >= decimal config.CounterFloor * asking then
            CounterAt asking
        else
            RefuseFee "fee below market value"

    /// A selling club may not drop below the squad floor or its goalkeeper minimum, whatever the fee.
    let sellWouldBreakSquad (config: MarketConfig) (squad: Player list) (playerId: PlayerId) : bool =
        let remaining = squad |> List.filter (fun p -> p.Id <> playerId)
        let keepers = remaining |> List.filter (fun p -> p.Position = GK) |> List.length

        remaining.Length < config.TargetSquadMin || keepers < config.MinGoalkeepers

    /// What he asks in wages: a contracted player wants a raise to change clubs, a free agent the market salary for his skill.
    let demandOf (config: MarketConfig) (p: Player) : Money =
        match p.Affiliation with
        | Contracted(_, contract) -> Money.ofDecimal (decimal (Money.toFloat contract.Salary * config.RaiseDemandRatio))
        | _ -> Player.playerSalary p.CurrentSkill

    /// The lowest buyer reputation a player leaves `seller` for. A contracted player will not leave a club far above
    /// the buyer unless he asked to go or is unhappy; a free agent, or a player with no seller, minds no gap.
    let reputationFloor (config: MarketConfig) (seller: Club option) (p: Player) : int =
        match seller, p.Affiliation with
        | Some s, Contracted _ when not (p.Mood.TransferListed || p.Mood.Unrest.IsSome) ->
            s.Reputation - config.PlayerReputationGap
        | _ -> Int32.MinValue

    /// Whether `salary` meets what he asks: his demand, less the homecoming discount when the buyer is a former home.
    let acceptsSalary (config: MarketConfig) (people: PeopleConfig) (homecoming: bool) (p: Player) (salary: Money) =
        if homecoming then
            salary >= demandOf config p * decimal people.HomeSalaryDiscount
        else
            salary >= demandOf config p

    /// A player accepts when his salary matches his demand. A contracted player wants a raise to change clubs, and
    /// he will not leave a club far above the buyer unless he asked to go or is unhappy. Free agents need only the
    /// market salary for his skill. A player returning to a former home takes the homecoming discount and does not
    /// mind the reputation gap.
    let playerResponse
        (config: MarketConfig)
        (people: PeopleConfig)
        (buyer: Club)
        (seller: Club option)
        (p: Player)
        (salary: Money)
        : PlayerResponse =
        let homecoming = PlayerSpells.isFormerHome people buyer.Id p

        if
            acceptsSalary config people homecoming p salary
            && (homecoming || buyer.Reputation >= reputationFloor config seller p)
        then
            ContractOffered(salary, config.TransferContractYears)
        else
            ContractRejectedByPlayer

    let suggestedFee (p: Player) = Player.playerValue p.CurrentSkill
    let suggestedSalary (p: Player) = Player.playerSalary p.CurrentSkill

    /// The wage a buyer offers: the market salary for the skill, raised to the demand of a contracted player, since
    /// a player who is not offered his demand never answers yes.
    let offerSalary (config: MarketConfig) (p: Player) : Money =
        match Player.contractOf p with
        | Some contract ->
            max
                (suggestedSalary p)
                (Money.ofDecimal (decimal (Money.toFloat contract.Salary * config.RaiseDemandRatio)))
        | None -> suggestedSalary p

    /// The wage a buyer offers. A player returning to a former home is offered his demand less the homecoming discount;
    /// everyone else gets `offerSalary`.
    let offerSalaryFor (config: MarketConfig) (people: PeopleConfig) (buyerId: ClubId) (p: Player) : Money =
        if PlayerSpells.isFormerHome people buyerId p then
            demandOf config p * decimal people.HomeSalaryDiscount
        else
            offerSalary config p

    let canAfford (buyer: Club) (fee: Money) (salary: Money) =
        Finance.availableForTransfers buyer.Finance >= fee * clubBudgetSafetyFactor
        && buyer.Finance.WageBudget - buyer.Finance.WageCommitment
           >= Finance.annualWage salary

module Transfer =

    /// The one place a player's contract and the club lists change together. Transfers and free-agent signings both
    /// go through it, so a player can never be listed by one club and contracted to another.
    let signPlayer (buyerId: ClubId) (salary: Money) (years: int) (playerId: PlayerId) (gs: GameState) : GameState =
        match gs.Players |> Map.tryFind playerId, gs.Clubs |> Map.containsKey buyerId with
        | Some player, true ->
            let previousClub = Player.clubOf player

            let previousSalary =
                Player.contractOf player
                |> Option.map _.Salary
                |> Option.defaultValue Money.zero

            let signed =
                Roster.sign
                    buyerId
                    { Salary = salary
                      ExpiryYear = gs.Season + years }
                    playerId
                    gs

            let withBuyer =
                signed.Clubs
                |> Map.change
                    buyerId
                    (Option.map (fun club ->
                        { club with
                            Finance =
                                { club.Finance with
                                    WageCommitment = club.Finance.WageCommitment + Finance.annualWage salary } }))

            let withSeller =
                match previousClub with
                | Some sellerId when sellerId <> buyerId ->
                    withBuyer
                    |> Map.change
                        sellerId
                        (Option.map (fun club ->
                            { club with
                                Finance =
                                    { club.Finance with
                                        WageCommitment =
                                            club.Finance.WageCommitment - Finance.annualWage previousSalary } }))
                | _ -> withBuyer

            let updatedPlayer (signedPlayer: Player) =
                { signedPlayer with
                    Mood =
                        { signedPlayer.Mood with
                            Morale = min 100 (player.Mood.Morale + 10) } }
                |> PlayerSpells.moveTo gs.CurrentDate (Some buyerId) false

            { signed with
                Clubs = withSeller
                Players = signed.Players |> Map.change playerId (Option.map updatedPlayer) }
        | _ -> gs

    /// A free agent joins a club for no fee. It is recorded like any other completed transfer, so the market's own
    /// record is the one place every signing is read from.
    let signFreeAgent (buyerId: ClubId) (salary: Money) (years: int) (playerId: PlayerId) (gs: GameState) : GameState =
        match gs.Players |> Map.tryFind playerId, gs.Clubs |> Map.containsKey buyerId with
        | Some player, true ->
            let signed = signPlayer buyerId salary years playerId gs

            { signed with
                Market =
                    { signed.Market with
                        Completed =
                            { Player = playerId
                              From = Player.clubOf player
                              To = buyerId
                              Fee = Money.zero
                              Date = gs.CurrentDate }
                            :: signed.Market.Completed } }
        | _ -> gs

    /// Moves a player for a fee that is paid in full or not at all: any finance step that fails returns the state
    /// exactly as it was, so money and affiliation can never disagree.
    let complete
        (buyer: Club)
        (seller: Club)
        (player: Player)
        (fee: Money)
        (salary: Money)
        (years: int)
        (gs: GameState)
        : Result<GameState, string> =
        match gs.Clubs |> Map.tryFind buyer.Id, gs.Clubs |> Map.tryFind seller.Id with
        | Some currentBuyer, Some currentSeller ->
            let reservationId = $"transfer:{int player.Id}:{int buyer.Id}:{fee}"

            let obligation =
                { Id = reservationId
                  Counterparty = currentSeller.Name
                  Description = "Transfer fee"
                  DueDate = gs.CurrentDate
                  Amount = fee
                  Currency = EUR
                  Condition = "Confirmed transfer"
                  State = ObligationCommitted
                  AccruedAmount = Money.zero
                  PaidAmount = Money.zero }

            let buyerFinance =
                currentBuyer.Finance
                |> Finance.releaseReservation reservationId
                |> Finance.commitObligation
                    gs.CurrentDate
                    ("transfer-commit:" + reservationId)
                    "Confirmed transfer"
                    obligation
                |> Result.bind (
                    Finance.settleObligation
                        gs.CurrentDate
                        ("transfer-payment:" + reservationId)
                        "Transfer completed"
                        reservationId
                )

            let sellerFinance =
                Finance.recordRevenue
                    gs.CurrentDate
                    ("transfer-receipt:" + reservationId)
                    "Transfer completed"
                    "Transfer fee"
                    fee
                    (Some currentBuyer.Name)
                    currentSeller.Finance

            match buyerFinance, sellerFinance with
            | Ok bf, Ok sf ->
                // A completed fee is spent from the season's authorization, so later bids see only what remains.
                let spentBudget =
                    { bf with
                        TransferBudget = max Money.zero (bf.TransferBudget - fee) }

                let completed =
                    { Player = player.Id
                      From = Some seller.Id
                      To = buyer.Id
                      Fee = fee
                      Date = gs.CurrentDate }

                let withFinance =
                    { gs with
                        Market =
                            { gs.Market with
                                Completed = completed :: gs.Market.Completed }
                        Clubs =
                            gs.Clubs
                            |> Map.add
                                buyer.Id
                                { currentBuyer with
                                    Finance = spentBudget }
                            |> Map.add seller.Id { currentSeller with Finance = sf }
                        PulseQueues = PulseQueues.recordTransfer completed gs.PulseQueues }

                Ok(signPlayer buyer.Id salary years player.Id withFinance)
            | Error reason, _
            | _, Error reason -> Error reason
        | _ -> Error "a club of the transfer is missing"

    /// A club gives a player up to the free-agent pool: his contract and his wage commitment end with it. A youth
    /// prospect leaves without a wage commitment, so only the club's list changes for him.
    let release (playerId: PlayerId) (gs: GameState) : GameState =
        match gs.Players |> Map.tryFind playerId with
        | Some player ->
            match player.Affiliation with
            | Contracted _
            | YouthProspect _ ->
                let wage =
                    Player.contractOf player
                    |> Option.map (fun contract -> Finance.annualWage contract.Salary)
                    |> Option.defaultValue Money.zero

                let released = Roster.release playerId gs

                let clubs =
                    match Player.clubOf player with
                    | Some clubId ->
                        released.Clubs
                        |> Map.change
                            clubId
                            (Option.map (fun club ->
                                { club with
                                    Finance =
                                        { club.Finance with
                                            WageCommitment = club.Finance.WageCommitment - wage } }))
                    | None -> released.Clubs

                { released with
                    Clubs = clubs
                    Players =
                        released.Players
                        |> Map.change
                            playerId
                            (Option.map (fun releasedPlayer ->
                                { releasedPlayer with
                                    Mood =
                                        { releasedPlayer.Mood with
                                            TransferListed = false } }
                                |> PlayerSpells.moveTo gs.CurrentDate None false)) }
            | FreeAgent
            | Retired -> gs
        | None -> gs
