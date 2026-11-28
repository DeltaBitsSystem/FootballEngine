namespace FootballEngine.World.Phases

open System
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.AgentTypes

module TransferPhase =

    let makeWithBalance (balance: FootballEngine.Core.Match.BalanceConfig) (state: GameState) : WorldPhase =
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
          Run = fun _ state -> endExpiredLoans state }

    let makeFromSave (saveOpt: FootballEngine.Settings.SaveSettings option) (state: GameState) : WorldPhase =
        let balance =
            FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave saveOpt

        makeWithBalance balance state

    let make (state: GameState) : WorldPhase = makeFromSave None state
