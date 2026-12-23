namespace FootballEngine.World.Phases

open System
open FootballEngine
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.AgentTypes

module TransferPhase =

    let private loanEndDate (now: DateTime) =
        let endYear = if now.Month >= 7 then now.Year + 1 else now.Year
        DateTime(endYear, 6, 30)

    /// The development loan market, weekly on window Mondays. A lender is an AI club of LoanLenderMinReputation or
    /// more; it lends a contracted player aged LoanMinAge..LoanMaxAge with LoanPotentialGap or more of growth left who
    /// gets bench minutes at best, or rotates from outside its RegularSellRank best. A borrower is an AI club of the same country at
    /// least LoanReputationGap below the lender, not in crisis and below its squad ceiling, where he would start or
    /// rotate and play more than at home, and with wage room for its LoanDestinationWageShare of his wage. The best-known borrower that can play
    /// him takes him; each borrower takes one loan a week and each lender LoansPerLenderPerWindow a window. Lenders go
    /// in reputation order and players best first, so the order is fixed.
    let arrangeAiLoans (market: MarketConfig) (state: GameState) : GameState =
        let date = state.CurrentDate

        match MarketConfig.windowStart market date with
        | Some opened when date.DayOfWeek = DayOfWeek.Monday ->
            let managed = GameState.managedClub state

            let negotiating =
                state.PendingNegotiations.Values
                |> Seq.filter (fun n -> not (Negotiation.isClosed n))
                |> Seq.map _.PlayerId
                |> Set.ofSeq

            let contracted (clubId: ClubId) (gs: GameState) =
                GameState.getSquad clubId gs
                |> List.filter (fun p -> (Player.contractOf p).IsSome)

            let aiClubs =
                state.Clubs.Values
                |> Seq.filter (fun c -> c.Kind = ClubKind.Professional && managed <> Some c.Id)
                |> Seq.sortBy (fun c -> -c.Reputation, c.Id)
                |> List.ofSeq

            let lentThisWindow (lender: ClubId) (gs: GameState) =
                gs.Market.Loans.Values
                |> Seq.filter (fun l -> l.Origin = lender && l.Starts.Date >= opened.Date)
                |> Seq.length

            let prospects (lender: Club) =
                let squad = contracted lender.Id state
                let ranks = TransferNegotiation.skillRanks squad

                squad
                |> List.filter (fun p ->
                    let age = Player.age date p

                    p.Status = Available
                    && age >= market.LoanMinAge
                    && age <= market.LoanMaxAge
                    && p.PotentialSkill - p.CurrentSkill >= market.LoanPotentialGap
                    && not (state.Market.Loans.ContainsKey p.Id)
                    && not (negotiating.Contains p.Id)
                    && (let minutes = TransferNegotiation.minutesShare market squad p

                        minutes <= market.BenchMinutesShare
                        || (ranks[p.Id] >= market.RegularSellRank && minutes <= market.RotationMinutesShare))
                    && not (TransferNegotiation.sellWouldBreakSquad market squad p.Id))
                |> List.sortBy (fun p -> -p.CurrentSkill, p.Id)

            let lend (gs: GameState, used: Set<ClubId>) (lender: Club) =
                let room = market.LoansPerLenderPerWindow - lentThisWindow lender.Id gs

                prospects lender
                |> List.fold
                    (fun (gs: GameState, used: Set<ClubId>, room: int) player ->
                        if room <= 0 then
                            gs, used, room
                        else
                            let destinationWage =
                                match Player.contractOf player with
                                | Some c -> Finance.annualWage c.Salary * decimal market.LoanDestinationWageShare
                                | None -> Money.zero

                            let minutesNow =
                                TransferNegotiation.minutesShare market (contracted lender.Id state) player

                            let borrower =
                                aiClubs
                                |> List.tryFind (fun b ->
                                    b.Id <> lender.Id
                                    && b.Nationality = lender.Nationality
                                    && not (used.Contains b.Id)
                                    && b.Reputation <= lender.Reputation - market.LoanReputationGap
                                    && not (Finance.inCrisis b.Finance)
                                    && not (FinanceControl.embargoed b.Finance)
                                    && b.Finance.WageBudget - b.Finance.WageCommitment >= destinationWage
                                    && (let squad = contracted b.Id gs

                                        squad.Length < market.TargetSquadMax
                                        && (let there = TransferNegotiation.minutesShare market squad player
                                            there >= market.RotationMinutesShare && there > minutesNow)))

                            match borrower with
                            | None -> gs, used, room
                            | Some b ->
                                let loan: LoanAgreement =
                                    { Player = player.Id
                                      Origin = lender.Id
                                      Destination = b.Id
                                      Starts = date
                                      Ends = loanEndDate date
                                      WageShareOrigin = 1m - decimal market.LoanDestinationWageShare
                                      WageShareDestination = decimal market.LoanDestinationWageShare
                                      BuyOption = None
                                      RecallDate = None }

                                match TransferMarket.startLoanInGame loan gs with
                                | Ok loaned ->
                                    let cheered =
                                        match loaned.Players.TryFind player.Id with
                                        | Some p ->
                                            let shifted =
                                                PlayerMood.shift date MoraleCause.LoanMove market.LoanMoveMorale p.Mood

                                            // Minutes are what the loan is for, so a lack-of-minutes grievance ends.
                                            GameState.updatePlayer
                                                { p with
                                                    Mood =
                                                        { shifted with
                                                            BenchWeeks = 0
                                                            Unrest =
                                                                if
                                                                    shifted.Unrest = Some UnrestReason.LackOfMinutes
                                                                then
                                                                    None
                                                                else
                                                                    shifted.Unrest } }
                                                loaned
                                        | None -> loaned

                                    cheered, used.Add b.Id, room - 1
                                | Error _ -> gs, used, room)
                    (gs, used, room)
                |> fun (gs, used, _) -> gs, used

            aiClubs
            |> List.filter (fun c -> c.Reputation >= market.LoanLenderMinReputation)
            |> List.fold lend (state, Set.empty)
            |> fst
        | _ -> state

    let private endExpiredLoans (state: GameState) =
        state.Market.Loans
        |> Map.toList
        |> List.fold
            (fun current (playerId, loan) ->
                if current.CurrentDate.Date >= loan.Ends.Date then
                    match TransferMarket.endLoanInGame current.CurrentDate playerId current with
                    | Ok ended -> ended
                    | Error _ -> current
                else
                    current)
            state

    /// The day's loan book: agreements that ran out end first, then the weekly loan market pairs lenders and borrowers.
    let run (ctx: WorldContext) (state: GameState) : GameState =
        state |> endExpiredLoans |> arrangeAiLoans ctx.Engine.Market
