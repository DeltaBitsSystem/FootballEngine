namespace FootballEngine.Domain

open System
open FootballEngine

/// Why a player of the user's club does not sign new terms.
[<RequireQualifiedAccess>]
type RenewalRefusal =
    | NotYourPlayer
    /// He is a bad memory away from ever signing for this manager again.
    | DoesNotTrustYou
    | WantsAway
    /// He already gave his word to another club for next season.
    | AgreedElsewhere
    /// His contract already runs as long as a new one would.
    | AlreadyLong
    | NoWageRoom
    /// No raise the club pays would change his mind about the club that wants him.
    | MindMadeUp

/// What he signs for: his price, which his memory of the manager moves.
type RenewalTerms = { Salary: Money; ExpiryYear: int }

/// New terms for a player already at the club: how long they run, what they cost and whether he takes them.
module Renewals =

    /// Seasons a renewal runs for, by age.
    let years (config: PopulationConfig) (age: int) : int =
        config.RenewYearsByAge
        |> List.tryFind (fun (maxAge, _) -> age <= maxAge)
        |> Option.map snd
        |> Option.defaultValue 1

    /// The one place a club's contract with a player changes outside a transfer: the player's affiliation and any open
    /// market contract change together. The wage room is the caller's to check, since only the caller knows what the
    /// club has committed this season; the club's wage commitment is refreshed from the contracts after the renewals.
    let applyContract
        (market: MarketConfig)
        (clubId: ClubId)
        (playerId: PlayerId)
        (salary: Money)
        (expiry: int)
        (gs: GameState)
        : GameState option =
        if not (gs.Players.ContainsKey playerId) || not (gs.Clubs.ContainsKey clubId) then
            None
        else
            // A contract record that the market holds is renewed through the market's own rules; a player without
            // one (most of the world, which starts without records) only has his affiliation changed.
            let record =
                gs.Market.Contracts
                |> Map.tryPick (fun cid c ->
                    if c.Employer = clubId && c.Player = playerId then
                        Some(cid, c)
                    else
                        None)

            let marketed =
                match record with
                | Some(cid, c) ->
                    match TransferMarket.renewInGame cid (DateTime(expiry, 6, 30)) salary c.MinutesPromised gs with
                    | Ok renewed -> renewed
                    | Error _ -> gs
                | None -> gs

            // A renewal reprices his release clause at what he is worth now; the sell-ons of his old sales still stand.
            let clauses =
                match gs.Players |> Map.tryFind playerId with
                | Some player ->
                    { (Player.contractOf player
                       |> Option.map _.Clauses
                       |> Option.defaultValue ContractClauses.none) with
                        ReleaseClause = ContractRules.releaseClauseFor market player }
                | None -> ContractClauses.none

            Some(
                Roster.renewContract
                    playerId
                    { Salary = salary
                      ExpiryYear = expiry
                      Clauses = clauses }
                    marketed
            )

    let private promisedRenewal (gs: GameState) (player: PlayerId) : bool =
        gs.Situations
        |> List.exists (fun s ->
            match s.FollowUp with
            | Some(PromiseDue(promised, _, _)) -> promised = player
            | _ -> false)

    // The room an AI club reads at the roll: the budget less the contracts that run on past this season. His own old wage
    // is not among them, since the new one replaces it.
    let private hasRoom (gs: GameState) (club: Club) (player: PlayerId) (salary: Money) : bool =
        let runningOn =
            GameState.affiliatedPlayers club.Id gs
            |> List.sumBy (fun q ->
                match Player.contractOf q with
                | Some c when q.Id <> player && c.ExpiryYear > gs.Season -> Finance.annualWage c.Salary
                | _ -> Money.zero)

        Finance.annualWage salary <= club.Finance.WageBudget - runningOn

    /// What a player of the user's club asks for to stay, or why he will not. Trust moves the price either way; far
    /// enough below zero he does not sign at any price, and someone who wants away listens only to a manager he
    /// trusts strongly.
    let terms (engine: WorldEngineConfig) (gs: GameState) (player: PlayerId) : Result<RenewalTerms, RenewalRefusal> =
        match GameState.managedClub gs, gs.Players |> Map.tryFind player with
        | Some clubId, Some p when Player.clubOf p = Some clubId ->
            match Player.contractOf p, gs.Clubs |> Map.tryFind clubId with
            | Some contract, Some club ->
                let trust = ManagerTrust.trustOf engine.Memory gs player

                let wantsAway =
                    match p.Mood.Unrest with
                    | Some UnrestReason.ContractStalled -> false
                    | Some _
                    | None -> p.Mood.TransferListed && not p.Mood.ClubListed

                let runsTo = gs.Season + years engine.Population (Player.age gs.CurrentDate p)

                // A promise of new terms must be one the manager can keep, however long the old contract still ran.
                let expiry =
                    if promisedRenewal gs player then
                        max runsTo (contract.ExpiryYear + 1)
                    else
                        runsTo

                let salary =
                    let asked =
                        ContractRules.renewalSalary engine.Population.RenewRaise club contract.Salary p

                    let share =
                        1.0 - engine.Memory.RenewWageSwing * float trust / 100.0
                        |> ManagerTraits.scaled engine.Character TraitChannel.RenewalWage gs
                        |> (*) (ManagerAbilities.bargain engine.Character gs)

                    Money.ofDecimal (Decimal.Round(Money.toDecimal asked * decimal share, 2))

                if gs.Market.PreContracts.ContainsKey player then
                    Error RenewalRefusal.AgreedElsewhere
                elif trust < engine.Memory.RefuseRenewBelow then
                    Error RenewalRefusal.DoesNotTrustYou
                elif wantsAway && trust < engine.Memory.StrongTrust then
                    Error RenewalRefusal.WantsAway
                elif expiry <= contract.ExpiryYear then
                    Error RenewalRefusal.AlreadyLong
                elif not (hasRoom gs club player salary) then
                    Error RenewalRefusal.NoWageRoom
                else
                    Ok { Salary = salary; ExpiryYear = expiry }
            | _ -> Error RenewalRefusal.NotYourPlayer
        | _ -> Error RenewalRefusal.NotYourPlayer

    /// Signs the terms: the stall and any request it caused end with them. A player who was in his last season, or
    /// already unsettled about it, remembers that the manager kept him.
    let sign (engine: WorldEngineConfig) (player: PlayerId) (terms: RenewalTerms) (gs: GameState) : GameState =
        match gs.Players |> Map.tryFind player with
        | None -> gs
        | Some p ->
            match p.Affiliation with
            | Contracted(clubId, old) ->
                let inDoubt =
                    old.ExpiryYear <= gs.Season || p.Mood.Unrest = Some UnrestReason.ContractStalled

                let gs = TransferMarket.ownerPaysRaise player old.Salary terms.Salary gs

                match applyContract engine.Market clubId player terms.Salary terms.ExpiryYear gs with
                | None -> gs
                | Some signed ->
                    let lift =
                        ManagerTrust.moraleMove
                            engine.Memory
                            (ManagerTrust.trustOf engine.Memory gs player)
                            engine.Situations.WageRaiseMorale

                    let settled =
                        { signed with
                            Clubs =
                                signed.Clubs
                                |> Map.change
                                    clubId
                                    (Option.map (fun club ->
                                        { club with
                                            Finance =
                                                { club.Finance with
                                                    WageCommitment =
                                                        club.Finance.WageCommitment + Finance.annualWage terms.Salary
                                                        - Finance.annualWage old.Salary } }))
                            Players =
                                signed.Players
                                |> Map.change
                                    player
                                    (Option.map (fun q ->
                                        { q with
                                            Mood =
                                                { PlayerMood.shift
                                                      gs.CurrentDate
                                                      MoraleCause.ContractRenewed
                                                      lift
                                                      q.Mood with
                                                    Unrest = None
                                                    UnrestWeeks = 0
                                                    TransferListed = false
                                                    ClubListed = false } })) }

                    if inDoubt then
                        ManagerTrust.remember
                            engine.Memory
                            gs.CurrentDate
                            ManagerMemoryKind.RenewedInDoubt
                            player
                            settled
                    else
                        settled
            | _ -> gs

    // Terms are offered in steps of a tenth, as a real offer is: a round raise, not the exact wage that tips him.
    let private keepStep = 0.1

    /// The smallest raise that keeps a player of the user's club from a buyer who pays his clause, or why none does. He
    /// is asked the same question as when he answers the buyer, with the wage the buyer would then offer.
    let keepTerms
        (engine: WorldEngineConfig)
        (gs: GameState)
        (negotiation: Negotiation)
        : Result<RenewalTerms, RenewalRefusal> =
        match
            gs.Players |> Map.tryFind negotiation.PlayerId,
            gs.Clubs |> Map.tryFind negotiation.BuyerClubId,
            gs.Clubs |> Map.tryFind negotiation.SellerClubId
        with
        | Some p, Some buyer, Some own when
            GameState.managedClub gs = Some own.Id
            && Player.clubOf p = Some own.Id
            && not (Negotiation.isClosed negotiation)
            ->
            match p.Affiliation with
            | Contracted(_, contract) ->
                let stays (salary: Money) =
                    let paid =
                        { p with
                            Affiliation = Contracted(own.Id, { contract with Salary = salary }) }

                    let known =
                        { gs with
                            Players = gs.Players |> Map.add p.Id paid }

                    match
                        TransferNegotiation.playerResponse
                            engine.Market
                            engine.People
                            (Transfers.moveOf engine known buyer own p.Id)
                            paid
                            (TransferNegotiation.offerSalaryFor engine.Market engine.People buyer paid)
                    with
                    | ContractRejectedByPlayer _ -> true
                    | ContractOffered _ -> false

                let steps = int (Math.Floor((engine.Market.KeepRaiseMax - 1.0) / keepStep + 1e-9))

                let raised =
                    [ 0..steps ]
                    |> List.map (fun step ->
                        Money.ofDecimal (
                            Decimal.Round(Money.toDecimal contract.Salary * decimal (1.0 + keepStep * float step), 2)
                        ))
                    |> List.tryFind stays

                if ManagerTrust.trustOf engine.Memory gs p.Id < engine.Memory.RefuseRenewBelow then
                    Error RenewalRefusal.DoesNotTrustYou
                else
                    match raised with
                    | None -> Error RenewalRefusal.MindMadeUp
                    | Some salary when not (hasRoom gs own p.Id salary) -> Error RenewalRefusal.NoWageRoom
                    | Some salary ->
                        Ok
                            { Salary = salary
                              ExpiryYear =
                                max
                                    contract.ExpiryYear
                                    (gs.Season + years engine.Population (Player.age gs.CurrentDate p)) }
            | _ -> Error RenewalRefusal.NotYourPlayer
        | _ -> Error RenewalRefusal.NotYourPlayer

    /// He takes the new terms and the buyer is told no.
    let keep (engine: WorldEngineConfig) (negotiation: Negotiation) (terms: RenewalTerms) (gs: GameState) : GameState =
        let fee, wage =
            match negotiation.Stage with
            | OfferMade fee -> fee, Money.zero
            | AwaitingPlayerResponse(fee, wage) -> fee, wage
            | _ -> Money.zero, Money.zero

        let signed = sign engine negotiation.PlayerId terms gs

        { signed with
            PendingNegotiations =
                signed.PendingNegotiations
                |> Map.add
                    negotiation.Id
                    (Transfers.closeAs
                        gs.CurrentDate
                        (RejectedByPlayer(fee, wage, PlayerRefusal.KeptByHisClub))
                        negotiation) }
        |> Transfers.settleTalks negotiation.PlayerId
