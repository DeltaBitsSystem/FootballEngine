namespace FootballEngine.Domain

open FootballEngine

open System

/// The reason a player cannot go out on loan.
[<RequireQualifiedAccess>]
type LoanRefusal =
    | NotUnderContract
    | AlreadyOnLoan
    | WindowShut
    | SquadTooThin
    /// No club of the country that would play him more has room for his wage.
    | NobodyWouldPlayHim

/// Sending a player where he will play. The world's clubs and the manager lend by the same rules.
module Loans =

    let private endOn (now: DateTime) =
        let endYear = if now.Month >= 7 then now.Year + 1 else now.Year
        DateTime(endYear, 6, 30)

    let contracted (clubId: ClubId) (gs: GameState) : Player list =
        GameState.getSquad clubId gs
        |> List.filter (fun p -> (Player.contractOf p).IsSome)

    /// The clubs the computer runs, best known first: the order borrowers are asked in.
    let aiClubs (gs: GameState) : Club list =
        let managed = GameState.managedClub gs

        gs.Clubs.Values
        |> Seq.filter (fun c -> c.Kind = ClubKind.Professional && managed <> Some c.Id)
        |> Seq.sortBy (fun c -> -c.Reputation, c.Id)
        |> List.ofSeq

    /// The best known of `candidates` that would play him more than the `home` squad does: of the same country, at least
    /// LoanReputationGap below the lender, solvent, under its squad ceiling and with wage room for its share.
    let borrower
        (market: MarketConfig)
        (candidates: Club list)
        (gs: GameState)
        (lender: Club)
        (home: Player list)
        (player: Player)
        : Club option =
        let wage =
            match Player.contractOf player with
            | Some c -> Finance.annualWage c.Salary * decimal market.LoanDestinationWageShare
            | None -> Money.zero

        let minutesNow = TransferNegotiation.minutesShare market home player

        candidates
        |> List.tryFind (fun b ->
            b.Id <> lender.Id
            && b.Nationality = lender.Nationality
            && b.Reputation <= lender.Reputation - market.LoanReputationGap
            && not (Finance.inCrisis b.Finance)
            && b.Finance.Control <> FinancialControl.Embargo
            && b.Finance.WageBudget - b.Finance.WageCommitment >= wage
            && (let squad = contracted b.Id gs

                squad.Length < market.TargetSquadMax
                && (let there = TransferNegotiation.minutesShare market squad player
                    there >= market.RotationMinutesShare && there > minutesNow)))

    let send
        (market: MarketConfig)
        (lender: ClubId)
        (destination: ClubId)
        (player: PlayerId)
        (gs: GameState)
        : Result<GameState, TransferReason> =
        let date = gs.CurrentDate

        let loan: LoanAgreement =
            { Player = player
              Origin = lender
              Destination = destination
              Starts = date
              Ends = endOn date
              WageShareOrigin = 1m - decimal market.LoanDestinationWageShare
              WageShareDestination = decimal market.LoanDestinationWageShare
              BuyOption = None
              RecallDate = None }

        TransferMarket.startLoanInGame loan gs
        |> Result.map (fun loaned ->
            { loaned with
                Players =
                    loaned.Players
                    |> Map.change
                        player
                        (Option.map (fun p ->
                            let shifted =
                                PlayerMood.shift date MoraleCause.LoanMove market.LoanMoveMorale p.Mood

                            // Minutes are what the loan is for, so a lack-of-minutes grievance ends.
                            { p with
                                Mood =
                                    { shifted with
                                        BenchWeeks = 0
                                        Unrest =
                                            if shifted.Unrest = Some UnrestReason.LackOfMinutes then
                                                None
                                            else
                                                shifted.Unrest } })) })

    /// Where the manager's player would go if he were lent today.
    let destination (market: MarketConfig) (gs: GameState) (player: Player) : Result<ClubId, LoanRefusal> =
        match gs.Clubs |> Map.tryFind gs.UserClubId with
        | Some club when Player.clubOf player = Some club.Id && (Player.contractOf player).IsSome ->
            let home = contracted club.Id gs

            if gs.Market.Loans.ContainsKey player.Id then
                Error LoanRefusal.AlreadyOnLoan
            elif not (MarketConfig.windowOpen market gs.CurrentDate) then
                Error LoanRefusal.WindowShut
            elif TransferNegotiation.sellWouldBreakSquad market home player.Id then
                Error LoanRefusal.SquadTooThin
            else
                match borrower market (aiClubs gs) gs club home player with
                | Some b -> Ok b.Id
                | None -> Error LoanRefusal.NobodyWouldPlayHim
        | _ -> Error LoanRefusal.NotUnderContract

/// The way out of the academy.
module Prospects =

    let isOf (club: ClubId) (player: Player) = player.Affiliation = YouthProspect club

    /// A first professional contract: his market salary for three years.
    let promote (clubId: ClubId) (pid: PlayerId) (gs: GameState) : Result<GameState, TransferReason> =
        match gs.Players |> Map.tryFind pid, gs.Clubs |> Map.tryFind clubId with
        | Some prospect, Some club ->
            TransferMarket.promoteYouth
                gs.CurrentDate
                clubId
                pid
                (Wages.at club prospect.CurrentSkill)
                3
                ContractRole.Prospect
                0
                gs
        | _ -> Error(InvalidOperation "Player or club not found")

    /// The manager gives him the contract, and the player knows who did.
    let promoteByManager
        (engine: WorldEngineConfig)
        (pid: PlayerId)
        (gs: GameState)
        : Result<GameState, TransferReason> =
        let lift =
            ManagerTrust.moraleMove
                engine.Memory
                (ManagerTrust.trustOf engine.Memory gs pid)
                engine.Situations.PromoteMorale

        promote gs.UserClubId pid gs
        |> Result.map (fun promoted ->
            { promoted with
                // Counted at once, so the budget that pays for one promotion is not spent twice before the month ends.
                Clubs =
                    promoted.Clubs
                    |> Map.change
                        gs.UserClubId
                        (Option.map (fun club ->
                            let wage =
                                promoted.Players[pid]
                                |> Player.contractOf
                                |> Option.map (fun c -> Finance.annualWage c.Salary)
                                |> Option.defaultValue Money.zero

                            { club with
                                Finance =
                                    { club.Finance with
                                        WageCommitment = club.Finance.WageCommitment + wage } }))
                Players =
                    promoted.Players
                    |> Map.change
                        pid
                        (Option.map (fun p ->
                            { p with
                                Mood = PlayerMood.shift gs.CurrentDate MoraleCause.PromotedToFirstTeam lift p.Mood })) })

    /// The manager lets a prospect go. The boy remembers it if they meet again.
    let letGo (engine: WorldEngineConfig) (pid: PlayerId) (gs: GameState) : GameState =
        gs
        |> ManagerTrust.remember engine.Memory gs.CurrentDate ManagerMemoryKind.ReleasedYoung pid
        |> Transfer.release pid
