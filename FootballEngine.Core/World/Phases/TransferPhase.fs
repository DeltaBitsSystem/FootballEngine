namespace FootballEngine.World.Phases

open System
open FootballEngine
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.AgentTypes

module TransferPhase =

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
            let negotiating =
                state.PendingNegotiations.Values
                |> Seq.filter (fun n -> not (Negotiation.isClosed n))
                |> Seq.map _.PlayerId
                |> Set.ofSeq

            let aiClubs = Loans.aiClubs state

            let lentThisWindow (lender: ClubId) (gs: GameState) =
                gs.Market.Loans.Values
                |> Seq.filter (fun l -> l.Origin = lender && l.Starts.Date >= opened.Date)
                |> Seq.length

            let prospects (lender: Club) =
                let squad = Loans.contracted lender.Id state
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
                            let free = aiClubs |> List.filter (fun b -> not (used.Contains b.Id))

                            match Loans.borrower market free gs lender (Loans.contracted lender.Id state) player with
                            | None -> gs, used, room
                            | Some b ->
                                match Loans.send market lender.Id b.Id player.Id gs with
                                | Ok loaned -> loaned, used.Add b.Id, room - 1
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
