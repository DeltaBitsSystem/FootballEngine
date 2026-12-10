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

    /// Weekly during open windows, AI clubs with deep squads loan surplus young or listed players to lower-reputation
    /// clubs in the same country that need depth at that position. Deterministic by club and player id order.
    let arrangeAiLoans (market: MarketConfig) (state: GameState) : GameState =
        let date = state.CurrentDate

        if date.DayOfWeek <> DayOfWeek.Monday || not (MarketConfig.windowOpen market date) then
            state
        else
            let managed = GameState.managedClub state

            let openNegotiationPlayers =
                state.PendingNegotiations.Values |> Seq.map _.PlayerId |> Set.ofSeq

            let proClubs =
                state.Clubs
                |> Map.toList
                |> List.choose (fun (id, club) ->
                    if club.Kind = ClubKind.Professional && managed <> Some id then
                        Some(id, club)
                    else
                        None)
                |> List.sortBy fst

            let byCountry = proClubs |> List.groupBy (fun (_, c) -> c.Nationality)

            byCountry
            |> List.fold
                (fun acc (_, clubs) ->
                    let mutable current = acc
                    let mutable loansThisWeek = 0
                    let maxLoansPerCountry = 2

                    let clubSquads =
                        clubs
                        |> List.map (fun (cid, club) ->
                            let squad = GameState.getSquad cid current
                            cid, club, squad)

                    let lenders =
                        clubSquads
                        |> List.filter (fun (_, _, squad) -> squad.Length >= market.TargetSquadMin + 3)

                    let borrowers =
                        clubSquads
                        |> List.filter (fun (_, club, squad) ->
                            squad.Length < market.TargetSquadMax && not (Finance.inCrisis club.Finance))
                        |> List.sortBy (fun (cid, club, _) -> -club.Reputation, cid)

                    let mutable usedBorrowers = Set.empty<ClubId>

                    for (lenderId, lender, squad) in lenders do
                        if loansThisWeek < maxLoansPerCountry then
                            let keepers = squad |> List.filter (fun p -> p.Position = GK) |> List.length

                            let ranked =
                                squad
                                |> List.sortByDescending (fun p -> p.CurrentSkill, -(int p.Id))
                                |> List.mapi (fun i p -> p.Id, i)
                                |> Map.ofList

                            let matchOpt =
                                squad
                                |> List.sortBy _.Id
                                |> List.filter (fun p ->
                                    p.Status = Available
                                    && (Player.contractOf p).IsSome
                                    && not (current.Market.Loans.ContainsKey p.Id)
                                    && not (openNegotiationPlayers.Contains p.Id)
                                    && (p.Position <> GK || keepers > market.MinGoalkeepers)
                                    && (ranked |> Map.tryFind p.Id |> Option.defaultValue 0) >= 14
                                    && (Player.age date p <= 23 || p.Mood.TransferListed))
                                |> List.tryPick (fun player ->
                                    borrowers
                                    |> List.tryFind (fun (bid, bClub, _) ->
                                        bid <> lenderId
                                        && not (usedBorrowers.Contains bid)
                                        && bClub.Reputation < lender.Reputation
                                        && (let bSquad = GameState.getSquad bid current

                                            let atPos =
                                                bSquad
                                                |> List.filter (fun p -> p.Position = player.Position)
                                                |> List.length

                                            bSquad.Length < market.TargetSquadMax
                                            && atPos < 3
                                            && player.CurrentSkill >= Club.medianSkill bSquad - 8))
                                    |> Option.map (fun (bid, _, _) -> player, bid))

                            match matchOpt with
                            | None -> ()
                            | Some(player, borrowerId) ->
                                let loan: LoanAgreement =
                                    { Player = player.Id
                                      Origin = lenderId
                                      Destination = borrowerId
                                      Starts = date
                                      Ends = loanEndDate date
                                      WageShareOrigin = 0.5m
                                      WageShareDestination = 0.5m
                                      BuyOption = None
                                      RecallDate = None }

                                match TransferMarket.startLoanInGame loan current with
                                | Ok loaned ->
                                    let boosted =
                                        match loaned.Players.TryFind player.Id with
                                        | Some p ->
                                            let shifted = PlayerMood.shift date MoraleCause.LoanMove 5 p.Mood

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

                                    current <- boosted
                                    usedBorrowers <- usedBorrowers.Add borrowerId
                                    loansThisWeek <- loansThisWeek + 1
                                | Error _ -> ()

                    current)
                state

    let makeWithBalance (balance: FootballEngine.Core.Match.BalanceConfig) (state: GameState) : WorldPhase =
        let market = WorldEngineConfig.defaultWorldEngine.Market

        let endExpiredLoans state =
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

        { Tag = Transfer
          Run = fun _ state -> state |> endExpiredLoans |> arrangeAiLoans market }

    let makeFromSave (saveOpt: FootballEngine.Settings.SaveSettings option) (state: GameState) : WorldPhase =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave saveOpt

        makeWithBalance balance state

    let make (state: GameState) : WorldPhase = makeFromSave None state
