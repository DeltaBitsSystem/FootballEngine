namespace FootballEngine.Domain

open FootballEngine

open System
open FootballEngine.Core.Match.DetMath


/// What a player answers to the wage on the table.
type PlayerResponse =
    | ContractOffered of salary: Money * years: int
    | ContractRejectedByPlayer of PlayerRefusal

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
    | RefuseFee

/// What a player's skill is worth in wages at one club.
module Wages =

    let at (club: Club) (skill: int) : Money =
        Money.ofDecimal (Decimal.Round(Money.toDecimal (Player.playerSalary skill) * decimal club.Finance.WageScale, 2))

module TransferNegotiation =

    let private clubBudgetSafetyFactor = 1.2m

    /// The highest fee `club` can commit to: its free transfer budget less the margin that keeps a deal from emptying it.
    let purseOf (club: Club) : Money =
        max Money.zero (Finance.availableForTransfers club.Finance / clubBudgetSafetyFactor)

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
            RefuseFee

    /// A selling club may not drop below the squad floor or its goalkeeper minimum, whatever the fee.
    let sellWouldBreakSquad (config: MarketConfig) (squad: Player list) (playerId: PlayerId) : bool =
        let remaining = squad |> List.filter (fun p -> p.Id <> playerId)
        let keepers = remaining |> List.filter (fun p -> p.Position = GK) |> List.length

        remaining.Length < config.TargetSquadMin || keepers < config.MinGoalkeepers

    /// What he asks `buyer` for in wages: a contracted player wants a raise to change clubs, a free agent what the club
    /// pays players like him.
    let demandOf (config: MarketConfig) (buyer: Club) (p: Player) : Money =
        match p.Affiliation with
        | Contracted(_, contract) -> Money.ofDecimal (decimal (Money.toFloat contract.Salary * config.RaiseDemandRatio))
        | _ -> Wages.at buyer p.CurrentSkill

    /// The share of minutes `p` can expect in `squad`: the best of his position starts, the second rotates, the rest
    /// wait on the bench. He is not counted against himself; between equals the lower id plays, so a row of equal
    /// players does not all count as starters.
    let minutesShare (config: MarketConfig) (squad: Player list) (p: Player) : float =
        let ahead =
            squad
            |> List.sumBy (fun q ->
                if
                    q.Id <> p.Id
                    && q.Position = p.Position
                    && (q.CurrentSkill > p.CurrentSkill
                        || (q.CurrentSkill = p.CurrentSkill && q.Id < p.Id))
                then
                    1
                else
                    0)

        match ahead with
        | 0 -> config.StarterMinutesShare
        | 1 -> config.RotationMinutesShare
        | _ -> config.BenchMinutesShare

    /// A move as the player weighs it: the club that wants him and its squad, and the club he is at and its squad.
    type PlayerMove =
        {
            Buyer: Club
            BuyerSquad: Player list
            Current: Club option
            CurrentSquad: Player list
            /// What the buyer's manager is worth to him (ManagerTrust.rapport): zero when they have no past.
            Rapport: float
        }

    /// The wage at which money neither pulls nor holds him: his demand, less the homecoming discount when the buyer is a
    /// former home.
    let wageAsked (config: MarketConfig) (people: PeopleConfig) (buyer: Club) (p: Player) : Money =
        if PlayerSpells.isFormerHome people buyer.Id p then
            demandOf config buyer p * decimal people.HomeSalaryDiscount
        else
            demandOf config buyer p

    /// The wage he will not go below, however much he wants the move: a contracted player gives up AgencyWageCutMax of
    /// what he asks for minutes or a bigger club; a free agent asks the club's own level and takes no less.
    let wageFloor (config: MarketConfig) (people: PeopleConfig) (buyer: Club) (p: Player) : Money =
        let asked = wageAsked config people buyer p

        match p.Affiliation with
        | Contracted _ when not (PlayerSpells.isFormerHome people buyer.Id p) ->
            asked * decimal (1.0 - config.AgencyWageCutMax)
        | _ -> asked

    /// What a move is worth to him, part by part: the log of the wage over the one he asks, the minutes he
    /// expects at the buyer over those he has now, the reputation he gains or loses and what the buyer's manager is
    /// worth to him. Going home he minds no reputation; a player who asked to leave or is unhappy minds only reputation
    /// he would gain.
    let weighMove
        (config: MarketConfig)
        (people: PeopleConfig)
        (move: PlayerMove)
        (p: Player)
        (salary: Money)
        : MoveWeights =
        let homecoming = PlayerSpells.isFormerHome people move.Buyer.Id p
        let asked = Money.toFloat (wageAsked config people move.Buyer p)

        let salaryTerm =
            if asked <= 0.0 then
                0.0
            else
                config.AgencySalaryWeight * log (Money.toFloat salary / asked)

        let current =
            match move.Current, p.Affiliation with
            | Some club, Contracted _ -> Some club
            | _ -> None

        let nowShare =
            match current with
            | Some _ -> minutesShare config move.CurrentSquad p
            // A free agent plays nowhere; any squad is minutes he does not have.
            | None -> 0.0

        let minutesTerm =
            config.AgencyMinutesWeight * (minutesShare config move.BuyerSquad p - nowShare)

        let reputationTerm =
            match current with
            | Some club when not homecoming ->
                let gap =
                    float (move.Buyer.Reputation - club.Reputation)
                    / float config.AgencyReputationScale

                if p.Mood.TransferListed || p.Mood.Unrest.IsSome then
                    max 0.0 gap
                else
                    gap
            | _ -> 0.0

        { Wage = salaryTerm
          Minutes = minutesTerm
          Standing = reputationTerm
          Manager = move.Rapport }

    let moveAppeal config people move p salary : float =
        weighMove config people move p salary |> MoveWeights.total

    /// He signs when the wage reaches his floor and the move is worth it to him (appeal at or above 0).
    let playerResponse
        (config: MarketConfig)
        (people: PeopleConfig)
        (move: PlayerMove)
        (p: Player)
        (salary: Money)
        : PlayerResponse =
        let floor = wageFloor config people move.Buyer p
        let weights = weighMove config people move p salary

        if salary < floor then
            ContractRejectedByPlayer(PlayerRefusal.WageBelow floor)
        elif MoveWeights.total weights < 0.0 then
            ContractRejectedByPlayer(PlayerRefusal.PrefersToStay weights)
        else
            ContractOffered(salary, config.TransferContractYears)

    let suggestedFee (p: Player) = Player.playerValue p.CurrentSkill

    /// The wage a buyer offers: what it pays players of his skill, stretched by WageStretch at most to meet what a
    /// contracted player asks.
    let offerSalary (config: MarketConfig) (buyer: Club) (p: Player) : Money =
        let own = Wages.at buyer p.CurrentSkill
        max own (min (demandOf config buyer p) (own * decimal (1.0 + config.WageStretch)))

    /// The wage a buyer offers. A player returning to a former home is offered his demand less the homecoming discount;
    /// everyone else gets `offerSalary`.
    let offerSalaryFor (config: MarketConfig) (people: PeopleConfig) (buyer: Club) (p: Player) : Money =
        if PlayerSpells.isFormerHome people buyer.Id p then
            demandOf config buyer p * decimal people.HomeSalaryDiscount
        else
            offerSalary config buyer p

    /// The lowest buyer reputation a player at `current` could be tempted by, with a starting place and the wage of a
    /// club that pays `bestScale` times the going rate: the optimistic bound the AI uses to skip clubs he would never
    /// join. None when no reputation stops him (a free agent or an unsettled player).
    let reputationFloor
        (config: MarketConfig)
        (bestScale: float)
        (current: Club)
        (currentSquad: Player list)
        (p: Player)
        : int option =
        if p.Mood.TransferListed || p.Mood.Unrest.IsSome then
            None
        else
            let asked = Money.toFloat (demandOf config current p)

            let salaryTerm =
                if asked <= 0.0 then
                    0.0
                else
                    config.AgencySalaryWeight
                    * max 0.0 (log (bestScale * Money.toFloat (Player.playerSalary p.CurrentSkill) / asked))

            let best =
                salaryTerm
                + config.AgencyMinutesWeight
                  * (config.StarterMinutesShare - minutesShare config currentSquad p)

            Some(current.Reputation - int (Math.Floor(best * float config.AgencyReputationScale)))

    let hasWageRoom (club: Club) (salary: Money) =
        club.Finance.WageBudget - club.Finance.WageCommitment
        >= Finance.annualWage salary

    let canAfford (buyer: Club) (fee: Money) (salary: Money) =
        Finance.availableForTransfers buyer.Finance >= fee * clubBudgetSafetyFactor
        && hasWageRoom buyer salary

/// The clauses a club writes into a new contract and the rule for a player who has outgrown his.
module ContractRules =

    /// The release clause a club writes when it signs `player`: a multiple of his value at signing.
    let releaseClauseFor (market: MarketConfig) (player: Player) : Money option =
        Some(
            Player.playerValue player.CurrentSkill
            * decimal market.ReleaseClauseValueMultiple
        )

    /// The clauses of a contract a club writes for `player`: its release clause, and the sell-on his last club kept
    /// when it sold him (`sellOn`, a share of 0 writes none).
    let clausesFor (market: MarketConfig) (player: Player) (sellOn: SellOnClause option) : ContractClauses =
        { ReleaseClause = releaseClauseFor market player
          SellOn = sellOn |> Option.filter (fun clause -> clause.Share > 0.0) |> Option.toList }

    /// The release clause of his contract with a club, if he has one.
    let releaseClauseOf (player: Player) : Money option =
        Player.contractOf player |> Option.bind _.Clauses.ReleaseClause

    /// The wage a renewal pays: a `raise` over the old wage, but never below what `club` pays the player's skill now
    /// and never above `raise` over it. A raise on the old wage alone compounded every renewal, so a declining veteran
    /// kept the pay of his prime and lower-division wage bills outgrew their income within a few seasons.
    let renewalSalary (raise: float) (club: Club) (current: Money) (p: Player) : Money =
        let market = Wages.at club p.CurrentSkill

        let raised (wage: Money) =
            Money.ofDecimal (Decimal.Round(decimal raise * Money.toDecimal wage, 2))

        max market (min (raised current) (raised market))

    /// A player has outgrown his contract when he has grown WageSkillRise points since he joined and earns less than
    /// WageSalaryShare of what `club`, his own, pays that skill. The user's squad raises it as a situation; an AI club
    /// answers it at its contract desk.
    let outgrown (config: WorldSituationConfig) (club: Club) (p: Player) : bool =
        match Player.contractOf p, PlayerSpells.current p with
        | Some contract, Some spell ->
            p.CurrentSkill - spell.SkillAtJoin >= config.WageSkillRise
            && Money.toFloat contract.Salary < config.WageSalaryShare * Money.toFloat (Wages.at club p.CurrentSkill)
        | _ -> false

module Transfer =

    /// The one place a player's contract and the club lists change together. Transfers and free-agent signings both
    /// go through it, so a player can never be listed by one club and contracted to another.
    let signPlayer
        (buyerId: ClubId)
        (salary: Money)
        (years: int)
        (clauses: ContractClauses)
        (playerId: PlayerId)
        (gs: GameState)
        : GameState =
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
                      ExpiryYear = gs.Season + years
                      Clauses = clauses }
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
                    Mood = PlayerMood.shift gs.CurrentDate MoraleCause.SignedForClub 10 signedPlayer.Mood }
                |> PlayerSpells.moveTo gs.CurrentDate (Some buyerId) false

            { signed with
                Clubs = withSeller
                Players = signed.Players |> Map.change playerId (Option.map updatedPlayer) }
        | _ -> gs

    /// A free agent joins a club for no fee. It is recorded like any other completed transfer, so the market's own
    /// record is the one place every signing is read from.
    let signFreeAgent
        (buyerId: ClubId)
        (salary: Money)
        (years: int)
        (clauses: ContractClauses)
        (playerId: PlayerId)
        (gs: GameState)
        : GameState =
        match gs.Players |> Map.tryFind playerId, gs.Clubs |> Map.containsKey buyerId with
        | Some player, true ->
            let signed = signPlayer buyerId salary years clauses playerId gs

            { signed with
                Market =
                    { signed.Market with
                        Completed =
                            { Player = playerId
                              From = Player.clubOf player
                              To = buyerId
                              Fee = Money.zero
                              Date = gs.CurrentDate
                              Route = TransferPath.FreeAgent }
                            :: signed.Market.Completed } }
        | _ -> gs

    /// A player joins the club he agreed a free move with, at the roll before his contract expires. It is recorded and
    /// queued for the pulse like a fee transfer, so the move is news.
    let joinOnPreContract
        (buyerId: ClubId)
        (salary: Money)
        (years: int)
        (clauses: ContractClauses)
        (playerId: PlayerId)
        (gs: GameState)
        : GameState =
        match gs.Players |> Map.tryFind playerId, gs.Clubs |> Map.containsKey buyerId with
        | Some player, true ->
            let completed =
                { Player = playerId
                  From = Player.clubOf player
                  To = buyerId
                  Fee = Money.zero
                  Date = gs.CurrentDate
                  Route = TransferPath.PreContract }

            let signed = signPlayer buyerId salary years clauses playerId gs

            { signed with
                Market =
                    { signed.Market with
                        Completed = completed :: signed.Market.Completed }
                PulseQueues = PulseQueues.recordTransfer completed signed.PulseQueues }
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
        (clauses: ContractClauses)
        (gs: GameState)
        : Result<GameState, string> =
        match gs.Clubs |> Map.tryFind buyer.Id, gs.Clubs |> Map.tryFind seller.Id with
        // A player out on loan plays for another club until the loan ends; selling him then would leave him in two.
        | _ when gs.Market.Loans.ContainsKey player.Id -> Error "the player is out on loan"
        | Some currentBuyer, Some currentSeller ->
            let reservationId = $"transfer:{int player.Id}:{int buyer.Id}:{fee}"

            let obligation =
                { Id = reservationId
                  Counterparty = LedgerParty.Club currentSeller.Id
                  Item = LedgerItem.TransferFee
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
                    (LedgerCause.Accrued LedgerItem.TransferFee)
                    obligation
                |> Result.bind (
                    Finance.settleObligation
                        gs.CurrentDate
                        ("transfer-payment:" + reservationId)
                        (LedgerCause.Paid LedgerItem.TransferFee)
                        reservationId
                )

            // The sell-on clauses of the contract he leaves are owed out of this fee, each to the club that wrote it.
            let owed =
                Player.contractOf player
                |> Option.map _.Clauses.SellOn
                |> Option.defaultValue []
                |> List.choose (fun clause ->
                    match gs.Clubs |> Map.tryFind clause.Beneficiary with
                    | Some beneficiary when clause.Beneficiary <> seller.Id && clause.Beneficiary <> buyer.Id ->
                        let share =
                            Money.ofDecimal (Decimal.Round(Money.toDecimal fee * decimal clause.Share, 2))

                        if share > Money.zero then
                            Some(beneficiary, share)
                        else
                            None
                    | _ -> None)

            let sellerFinance =
                Finance.recordRevenue
                    gs.CurrentDate
                    ("transfer-receipt:" + reservationId)
                    (LedgerCause.Received LedgerItem.TransferFee)
                    LedgerItem.TransferFee
                    fee
                    (Some(LedgerParty.Club currentBuyer.Id))
                    currentSeller.Finance
                |> Result.bind (fun finance ->
                    owed
                    |> List.fold
                        (fun acc (beneficiary: Club, share) ->
                            acc
                            |> Result.bind (
                                Finance.recordExpense
                                    gs.CurrentDate
                                    $"sell-on-paid:{reservationId}:{int beneficiary.Id}"
                                    (LedgerCause.Paid LedgerItem.SellOn)
                                    LedgerItem.SellOn
                                    share
                                    (Some(LedgerParty.Club beneficiary.Id))
                            ))
                        (Ok finance))

            // The beneficiaries are credited on the ledger of the same day; the buyer and seller are never among them.
            let beneficiaryFinances =
                owed
                |> List.fold
                    (fun acc (beneficiary: Club, share) ->
                        acc
                        |> Result.bind (fun clubs ->
                            let current =
                                clubs |> Map.tryFind beneficiary.Id |> Option.defaultValue beneficiary.Finance

                            Finance.recordRevenue
                                gs.CurrentDate
                                $"sell-on-received:{reservationId}:{int beneficiary.Id}"
                                (LedgerCause.Received LedgerItem.SellOn)
                                LedgerItem.SellOn
                                share
                                (Some(LedgerParty.Club currentSeller.Id))
                                current
                            |> Result.map (fun finance -> Map.add beneficiary.Id finance clubs)))
                    (Ok Map.empty)

            match buyerFinance, sellerFinance, beneficiaryFinances with
            | Ok bf, Ok sf, Ok credited ->
                // A completed fee is spent from the season's authorization, so later bids see only what remains.
                let spentBudget =
                    { bf with
                        TransferBudget = max Money.zero (bf.TransferBudget - fee) }

                let route =
                    if
                        ContractRules.releaseClauseOf player
                        |> Option.exists (fun clause -> fee >= clause)
                    then
                        TransferPath.ReleaseClause
                    else
                        TransferPath.Negotiated

                let completed =
                    { Player = player.Id
                      From = Some seller.Id
                      To = buyer.Id
                      Fee = fee
                      Date = gs.CurrentDate
                      Route = route }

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
                            |> fun clubs ->
                                credited
                                |> Map.fold
                                    (fun acc clubId finance ->
                                        acc |> Map.change clubId (Option.map (fun c -> { c with Finance = finance })))
                                    clubs
                        PulseQueues = PulseQueues.recordTransfer completed gs.PulseQueues }

                Ok(signPlayer buyer.Id salary years clauses player.Id withFinance)
            | Error reason, _, _
            | _, Error reason, _
            | _, _, Error reason -> Error reason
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
                                            TransferListed = false
                                            ClubListed = false } }
                                |> PlayerSpells.moveTo gs.CurrentDate None false)) }
            | FreeAgent
            | Retired -> gs
        | None -> gs
