namespace FootballEngine.Domain

open System
open FootballEngine

/// Why a club may not sign a free agent now.
[<RequireQualifiedAccess>]
type FreeAgentRefusal =
    /// He has a club, or he has left football.
    | NotFree
    | SquadFull
    | NoWageRoom
    /// What he asks to sign is more than the club has left for transfers.
    | NoFeeRoom
    /// The club has already signed the free agents a week allows.
    | WaitAWeek
    /// Under an embargo a club registers only the players it needs to field a team.
    | Embargoed
    /// He would rather wait than play for this manager.
    | SaysNo
    /// He has just left a much bigger club and still expects another like it.
    | HoldsOut

/// What a club pays a free agent and for how long.
type FreeAgentTerms =
    {
        Salary: Money
        Years: int
        /// Paid to him on the day he signs, out of the transfer budget.
        SigningFee: Money
    }

/// A club looking at the free agents: what the rules ask about it, read once for all of them.
type FreeAgentSuitor =
    {
        Club: Club
        Squad: Player list
        /// Free agents it has signed in the last seven days.
        SignedThisWeek: int
    }

/// Signing a player without a club: one set of rules for the clubs the AI runs and for the user's. It needs no window,
/// since he leaves nobody.
module FreeAgency =

    /// A club wants a cover keeper beside the MinGoalkeepers a sale may leave it with, since an injury and a suspension
    /// in one week would otherwise leave nobody to play in goal.
    let keeperFloor (market: MarketConfig) : int = market.MinGoalkeepers + 1

    let private keepersIn (squad: Player list) : int =
        squad |> List.filter (fun p -> p.Position = GK) |> List.length

    let shortOfKeepers (market: MarketConfig) (squad: Player list) : bool = keepersIn squad < keeperFloor market

    let contractYears (market: MarketConfig) (age: int) : int =
        if age <= market.YoungMaxAge then
            market.YoungContractYears
        elif age <= market.PrimeMaxAge then
            market.PrimeContractYears
        else
            market.VeteranContractYears

    let private signedThisWeek (gs: GameState) (club: ClubId) : int =
        gs.Market.Completed
        |> List.filter (fun t ->
            t.To = club
            && t.Route = TransferPath.FreeAgent
            && (gs.CurrentDate.Date - t.Date.Date).TotalDays < 7.0)
        |> List.length

    let suitor (gs: GameState) (club: Club) : FreeAgentSuitor =
        { Club = club
          Squad =
            GameState.getSquad club.Id gs
            |> List.filter (fun p -> (Player.contractOf p).IsSome)
          SignedThisWeek = signedThisWeek gs club.Id }

    /// Whether the club may take on players it does not need to field a team: a free place, no embargo and its week open.
    let mayRegister (market: MarketConfig) (suitor: FreeAgentSuitor) : bool =
        suitor.Squad.Length < market.TargetSquadMax
        && suitor.Club.Finance.Control <> FinancialControl.Embargo
        && suitor.SignedThisWeek < market.FreeAgentSigningsPerWeek

    /// What he asks to sign: with no club to pay, he keeps a share of what he is worth.
    let feeAsked (market: MarketConfig) (p: Player) : Money =
        Money.ofDecimal (
            Math.Round(
                Money.toDecimal (Player.playerValue p.CurrentSkill)
                * decimal market.FreeAgentFeeShare
            )
        )

    /// How much a smaller club than his last one puts him off, in the units of a move's appeal: the step down on the
    /// scale every player measures it by, fading to nothing over FreeAgentPatienceDays without a club. A club he calls
    /// home is no step down.
    let private stepDown (engine: WorldEngineConfig) (gs: GameState) (buyer: Club) (p: Player) : float =
        let left =
            p.History
            |> List.choose (fun spell -> spell.Until |> Option.map (fun until -> until, spell.Club))
            |> function
                | [] -> None
                | spells -> Some(List.maxBy fst spells)

        match
            left
            |> Option.bind (fun (until, id) -> gs.Clubs |> Map.tryFind id |> Option.map (fun c -> until, c))
        with
        | Some(until, last) when not (PlayerSpells.isFormerHome engine.People buyer.Id p) ->
            let waited =
                (gs.CurrentDate - until).TotalDays / float engine.Market.FreeAgentPatienceDays

            float (max 0 (last.Reputation - buyer.Reputation))
            / float engine.Market.AgencyReputationScale
            * Math.Clamp(1.0 - waited, 0.0, 1.0)
        | _ -> 0.0

    /// The terms the suitor may sign him on today, or why it may not. A club that cannot field a team is let past the
    /// ceiling, the embargo, the week and the wage room for the players it is short of and no others; he is sure to play
    /// there, so he does not hold out, and he takes what the club has left if it cannot pay all he asks.
    let answer
        (engine: WorldEngineConfig)
        (gs: GameState)
        (suitor: FreeAgentSuitor)
        (p: Player)
        : Result<FreeAgentTerms, FreeAgentRefusal> =
        if p.Affiliation <> FreeAgent then
            Error FreeAgentRefusal.NotFree
        else
            let market = engine.Market
            let club = suitor.Club
            let squad = suitor.Squad

            let urgent =
                squad.Length < engine.MinSquad
                || (p.Position = GK && shortOfKeepers market squad)

            let purse = max Money.zero (Finance.availableForTransfers club.Finance)
            let asked = feeAsked market p

            let agreed =
                { Salary = Wages.at club p.CurrentSkill
                  Years = contractYears market (Player.age gs.CurrentDate p)
                  SigningFee = if urgent then min asked purse else asked }

            let move: TransferNegotiation.PlayerMove =
                { Buyer = club
                  BuyerSquad = squad
                  Current = None
                  CurrentSquad = []
                  Rapport = ManagerTrust.rapport engine gs club.Id p.Id }

            let appeal =
                TransferNegotiation.moveAppeal market engine.People move p agreed.Salary

            if appeal < 0.0 then
                Error FreeAgentRefusal.SaysNo
            elif urgent then
                Ok agreed
            elif club.Finance.Control = FinancialControl.Embargo then
                Error FreeAgentRefusal.Embargoed
            elif squad.Length >= market.TargetSquadMax then
                Error FreeAgentRefusal.SquadFull
            elif suitor.SignedThisWeek >= market.FreeAgentSigningsPerWeek then
                Error FreeAgentRefusal.WaitAWeek
            elif appeal < stepDown engine gs club p then
                Error FreeAgentRefusal.HoldsOut
            elif
                club.Finance.WageCommitment + Finance.annualWage agreed.Salary > club.Finance.WageBudget
                                                                                 * decimal market.FreeAgentWageShare
            then
                Error FreeAgentRefusal.NoWageRoom
            elif agreed.SigningFee > purse then
                Error FreeAgentRefusal.NoFeeRoom
            else
                Ok agreed

    let agree
        (engine: WorldEngineConfig)
        (gs: GameState)
        (clubId: ClubId)
        (p: Player)
        : Result<FreeAgentTerms, FreeAgentRefusal> =
        match gs.Clubs |> Map.tryFind clubId with
        | Some club -> answer engine gs (suitor gs club) p
        | None -> Error FreeAgentRefusal.NotFree

    /// He joins on the terms agreed: his fee leaves the club's cash and its transfer budget the same day.
    let sign (market: MarketConfig) (clubId: ClubId) (terms: FreeAgentTerms) (p: Player) (gs: GameState) : GameState =
        let paid (club: Club) =
            Finance.recordExpense
                gs.CurrentDate
                $"signing-fee:{int p.Id}:{int clubId}:{gs.CurrentDate:yyyyMMdd}"
                (LedgerCause.Paid LedgerItem.SigningFee)
                LedgerItem.SigningFee
                terms.SigningFee
                (Some LedgerParty.Squad)
                club.Finance
            // The ledger rejects an empty entry, so a club that pays nothing has nothing to post.
            |> Result.map (fun finance ->
                { club with
                    Finance =
                        { finance with
                            TransferBudget = max Money.zero (finance.TransferBudget - terms.SigningFee) } })
            |> Result.defaultValue club

        { gs with
            Clubs = gs.Clubs |> Map.change clubId (Option.map paid) }
        |> Transfer.signFreeAgent clubId terms.Salary terms.Years (ContractRules.clausesFor market p None) p.Id
