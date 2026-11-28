namespace FootballEngine.Domain

open FootballEngine

open System

module TransferMarket =

    let private fail reason = Error reason

    let renew
        (now: DateTime)
        (contractId: ContractId)
        (ends: DateTime)
        (salary: Money)
        (minutes: int)
        (state: MarketState)
        =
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

    let promoteYouth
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
            if club.Finance.WageBudget - club.Finance.WageCommitment < Finance.annualWage salary then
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

                let updatedPlayer =
                    { player with
                        Affiliation =
                            Contracted(
                                clubId,
                                { Salary = salary
                                  ExpiryYear = now.Year + years }
                            ) }

                let updatedClub = club |> Club.addPlayer playerId

                let market =
                    { game.Market with
                        Contracts = game.Market.Contracts.Add(contractId, contract)
                        Registrations = game.Market.Registrations.Add(playerId, Eligible)
                        NextContractId = game.Market.NextContractId + 1
                        Events =
                            PlayerPromoted(playerId, "youth prospect promoted with first professional contract")
                            :: game.Market.Events }

                Ok
                    { game with
                        Players = game.Players.Add(playerId, updatedPlayer)
                        Clubs = game.Clubs.Add(clubId, updatedClub)
                        Market = market }
        | Some _, Some _ -> fail (InvalidOperation "Only a youth prospect of the club can be promoted")
        | _ -> fail (InvalidOperation "Player or club not found")

    let activateReleaseClause (now: DateTime) (contractId: ContractId) (state: MarketState) =
        match state.Contracts.TryFind contractId with
        | Some contract ->
            match
                contract.Clauses
                |> List.tryPick (function
                    | ReleaseClause fee -> Some fee
                    | _ -> None)
            with
            | Some fee when fee > Money.zero ->
                Ok
                    { state with
                        Events =
                            ContractRenewed(contractId, $"release clause activated at {now:O}; fee={fee}")
                            :: state.Events }
            | None -> Error(InvalidOperation "contract has no release clause")
            | Some _ -> Error(InvalidOperation "release clause must be positive")
        | None -> Error(InvalidOperation "Contract not found")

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
        | Some player, Some origin, Some destination when Player.clubOf player = Some loan.Origin ->
            match startLoan loan game.Market with
            | Error reason -> Error reason
            | Ok market ->
                let origin' = Club.removePlayer loan.Player origin
                let destination' = Club.addPlayer loan.Player destination

                Ok
                    { game with
                        Clubs = game.Clubs.Add(loan.Origin, origin').Add(loan.Destination, destination')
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
            | Ok market, Some origin, Some destination ->
                let destination' = Club.removePlayer playerId destination
                let origin' = Club.addPlayer playerId origin

                Ok
                    { game with
                        Clubs = game.Clubs.Add(loan.Origin, origin').Add(loan.Destination, destination')
                        Market = market }
            | Error reason, _, _ -> Error reason
            | _ -> Error(InvalidOperation "Loan club not found")
        | None -> Error(InvalidOperation "Loan not found")

    let renewInGame
        (now: DateTime)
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
                renew now contractId ends salary minutes game.Market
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
                  Counterparty = "Scouting department"
                  Description = "Scouting assignment"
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
                "Scouting assignment"
                obligation
            |> Result.bind (
                Finance.settleObligation
                    game.CurrentDate
                    ($"scouting-payment:{obligationId}")
                    "Scouting assignment paid"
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
