namespace FootballEngine.Domain

open FootballEngine

open System

module TransferMarket =

    let private fail reason = Error reason

    let renew (contractId: ContractId) (ends: DateTime) (salary: Money) (minutes: int) (state: MarketState) =
        match state.Contracts.TryFind contractId with
        | Some c when ends > c.Ends && salary > Money.zero && minutes >= 0 ->
            Ok
                { state with
                    Contracts =
                        state.Contracts.Add(
                            contractId,
                            { c with
                                Ends = ends
                                Salary = salary
                                MinutesPromised = minutes }
                        )
                    Events =
                        ContractRenewed(contractId, "future obligations replaced at agreed date")
                        :: state.Events }
        | Some _ -> fail (InvalidOperation "Renewal terms are invalid")
        | None -> fail (InvalidOperation "Contract not found")

    /// Moves `annual` wages onto the club's bill, or off it when negative. The bill is read by every signing of the week, so
    /// it changes with the contract and not at Monday's accounts: the room that pays for one is not spent twice.
    let private billWages (clubId: ClubId) (annual: Money) (game: GameState) : GameState =
        { game with
            Clubs =
                game.Clubs
                |> Map.change
                    clubId
                    (Option.map (fun club ->
                        { club with
                            Finance =
                                { club.Finance with
                                    WageCommitment = club.Finance.WageCommitment + annual } })) }

    /// What the borrower pays a year of the wage of a player on loan.
    let private borrowed (loan: LoanAgreement) (game: GameState) : Money =
        game.Players
        |> Map.tryFind loan.Player
        |> Option.bind Player.contractOf
        |> Option.map (fun contract -> Finance.annualWage contract.Salary * loan.WageShareDestination)
        |> Option.defaultValue Money.zero

    /// A raise the owner gives a player he has lent is his own to pay: the borrower agreed to a wage, and a share of a
    /// larger one would take it over a budget it never decided on.
    let ownerPaysRaise (playerId: PlayerId) (before: Money) (after: Money) (game: GameState) : GameState =
        match game.Market.Loans.TryFind playerId with
        | Some loan when after > before && before > Money.zero ->
            let share =
                loan.WageShareDestination * Money.toDecimal before / Money.toDecimal after

            { game with
                Market =
                    { game.Market with
                        Loans =
                            game.Market.Loans.Add(
                                playerId,
                                { loan with
                                    WageShareOrigin = 1m - share
                                    WageShareDestination = share }
                            ) } }
        | _ -> game

    let private promote
        (checkWages: bool)
        (now: DateTime)
        (clubId: ClubId)
        (playerId: PlayerId)
        (salary: Money)
        (years: int)
        (role: ContractRole)
        (minutes: int)
        (game: GameState)
        : Result<GameState, TransferReason> =
        match game.Players.TryFind playerId, game.Clubs.TryFind clubId with
        | Some player, Some club when
            player.Affiliation = YouthProspect clubId
            && salary > Money.zero
            && years > 0
            && minutes >= 0
            ->
            if
                checkWages
                && club.Finance.WageBudget - club.Finance.WageCommitment < Finance.annualWage salary
            then
                fail WageCapacityExceeded
            else
                let contractId = ContractId game.Market.NextContractId

                let contract =
                    { Id = contractId
                      Employer = clubId
                      Player = playerId
                      Starts = now
                      Ends = now.AddYears years
                      Salary = salary
                      Bonuses = Money.zero
                      Role = role
                      MinutesPromised = minutes
                      Options = []
                      Clauses = [] }

                let market =
                    { game.Market with
                        Contracts = game.Market.Contracts.Add(contractId, contract)
                        Registrations = game.Market.Registrations.Add(playerId, Eligible)
                        NextContractId = game.Market.NextContractId + 1
                        Events =
                            PlayerPromoted(playerId, "youth prospect promoted with first professional contract")
                            :: game.Market.Events }

                Ok
                    { Roster.sign
                          clubId
                          // A first professional contract: the academy keeps him, it does not price him yet.
                          { Salary = salary
                            ExpiryYear = now.Year + years
                            Clauses = ContractClauses.none }
                          playerId
                          (billWages clubId (Finance.annualWage salary) game) with
                        Market = market }
        | Some _, Some _ -> fail (InvalidOperation "Only a youth prospect of the club can be promoted")
        | _ -> fail (InvalidOperation "Player or club not found")

    /// A first professional contract for a prospect of the club, if its wage budget has room for it.
    let promoteYouth now clubId playerId salary years role minutes game =
        promote true now clubId playerId salary years role minutes game

    /// A first professional contract for a prospect of a club below the squad floor. The floor comes before the wage
    /// budget: a club that cannot field a team has no season to budget for, so its own academy is always registered.
    let promoteYouthToFloor now clubId playerId salary years role minutes game =
        promote false now clubId playerId salary years role minutes game

    let startLoan (loan: LoanAgreement) (state: MarketState) =
        if
            loan.Origin = loan.Destination
            || loan.Ends <= loan.Starts
            || loan.WageShareOrigin < 0m
            || loan.WageShareDestination < 0m
        then
            Error(InvalidOperation "Invalid loan agreement")
        elif state.Loans.ContainsKey loan.Player then
            Error(InvalidOperation "player already has an active loan")
        else
            Ok
                { state with
                    Loans = state.Loans.Add(loan.Player, loan) }

    let startLoanInGame (loan: LoanAgreement) (game: GameState) : Result<GameState, TransferReason> =
        match game.Players.TryFind loan.Player, game.Clubs.TryFind loan.Origin, game.Clubs.TryFind loan.Destination with
        | Some player, Some _, Some _ when Player.clubOf player = Some loan.Origin ->
            match startLoan loan game.Market with
            | Error reason -> Error reason
            | Ok market ->
                let share = borrowed loan game

                Ok
                    { (Roster.loanOut loan.Player loan.Destination game
                       |> billWages loan.Origin -share
                       |> billWages loan.Destination share) with
                        Market = market }
        | _ -> Error(InvalidOperation "Loan player and clubs do not match the contract")

    let endLoan (now: DateTime) (player: PlayerId) (state: MarketState) =
        match state.Loans.TryFind player with
        | Some loan when now.Date >= loan.Ends.Date ->
            Ok
                { state with
                    Loans = state.Loans.Remove player
                    Events = LoanEnded(player, "loan term elapsed") :: state.Events }
        | Some _ -> Error(InvalidOperation "loan has not ended")
        | None -> Error(InvalidOperation "Loan not found")

    let endLoanInGame (now: DateTime) (playerId: PlayerId) (game: GameState) : Result<GameState, TransferReason> =
        match game.Market.Loans.TryFind playerId with
        | Some loan ->
            match
                endLoan now playerId game.Market, game.Clubs.TryFind loan.Origin, game.Clubs.TryFind loan.Destination
            with
            | Ok market, Some _, Some _ ->
                let share = borrowed loan game

                Ok
                    { (Roster.loanBack playerId game
                       |> billWages loan.Origin share
                       |> billWages loan.Destination -share) with
                        Market = market }
            | Error reason, _, _ -> Error reason
            | _ -> Error(InvalidOperation "Loan club not found")
        | None -> Error(InvalidOperation "Loan not found")

    let renewInGame
        (contractId: ContractId)
        (ends: DateTime)
        (salary: Money)
        (minutes: int)
        (game: GameState)
        : Result<GameState, TransferReason> =
        match game.Market.Contracts.TryFind contractId with
        | None -> Error(InvalidOperation "Contract not found")
        | Some contract ->
            match game.Clubs.TryFind contract.Employer with
            | None -> Error(InvalidOperation "Employer club not found")
            | Some club when club.Finance.WageBudget - club.Finance.WageCommitment < Finance.annualWage salary ->
                Error WageCapacityExceeded
            | Some _ ->
                renew contractId ends salary minutes game.Market
                |> Result.map (fun market -> { game with Market = market })

    let assignScouting (assignment: ScoutingAssignment) (clubId: ClubId) (state: MarketState) =
        Ok
            { state with
                Assignments = state.Assignments.Add(assignment.Id, assignment)
                Shortlists =
                    state.Shortlists
                    |> Map.change clubId (fun ids -> Some(ids |> Option.defaultValue [])) }

    /// The fee leaves the club's cash once, when the assignment is commissioned. The obligation is keyed by the
    /// assignment, so a commission that is repeated finds the charge already there and posts nothing new.
    let chargeScouting
        (clubId: ClubId)
        (assignment: ScoutingAssignment)
        (game: GameState)
        : Result<GameState, TransferReason> =
        match game.Clubs.TryFind clubId with
        | None -> fail (InvalidOperation "Club not found")
        | Some _ when assignment.Cost <= Money.zero -> Ok game
        | Some club when
            club.Finance.Obligations
            |> List.exists (fun o -> o.Id = $"scouting:{assignment.Id}" && o.State <> ObligationCancelled)
            ->
            Ok game
        | Some club when Finance.availableCash club.Finance < assignment.Cost ->
            fail (InvalidOperation "Cash reserve would be breached")
        | Some club ->
            let obligationId = $"scouting:{assignment.Id}"

            let obligation =
                { Id = obligationId
                  Counterparty = LedgerParty.ScoutingDepartment
                  Item = LedgerItem.Scouting
                  DueDate = game.CurrentDate
                  Amount = assignment.Cost
                  Currency = EUR
                  Condition = "Commissioned scouting"
                  State = ObligationCommitted
                  AccruedAmount = Money.zero
                  PaidAmount = Money.zero }

            club.Finance
            |> Finance.commitObligation
                game.CurrentDate
                ($"scouting-accrual:{obligationId}")
                (LedgerCause.Accrued LedgerItem.Scouting)
                obligation
            |> Result.bind (
                Finance.settleObligation
                    game.CurrentDate
                    ($"scouting-payment:{obligationId}")
                    (LedgerCause.Paid LedgerItem.Scouting)
                    obligationId
            )
            |> Result.mapError InvalidOperation
            |> Result.map (fun finance ->
                { game with
                    Clubs = game.Clubs.Add(clubId, { club with Finance = finance }) })

    let addReport (clubId: ClubId) (report: RecruitmentReport) (state: MarketState) =
        Ok
            { state with
                Knowledge = state.Knowledge.Add(report.Player, report.Knowledge)
                Shortlists =
                    state.Shortlists
                    |> Map.change clubId (fun ids ->
                        Some(
                            report.Player
                            :: (ids |> Option.defaultValue [] |> List.filter ((<>) report.Player))
                        ))
                Events = ReportReady(report.Assignment, report.Knowledge.ReportKey) :: state.Events }
