namespace FootballEngine.World.Supervisors

open FootballEngine

open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Agents

/// Settles the boards' budget revisions. Each board revises only its own club, so the one conflict is two revisions
/// for one club, and the first in agent order stands.
module FinanceSupervisor =

    let private revisionName (revision: BudgetRevision) =
        match revision with
        | PushForObjective -> "push"
        | InvestInInfrastructure -> "infrastructure"

    let private apply (state: GameState) (intent: Intent<ClubFinanceIntent>) : GameState =
        match intent.Payload with
        | ReviseBudget(clubId, budget, revision) ->
            match state.Clubs |> Map.tryFind clubId with
            | None -> state
            | Some club ->
                // The operation id names the club, season and kind, so the ledger of events traces every revision.
                match
                    Finance.approveBudget
                        state.CurrentDate
                        $"budget-revision:{int clubId}:{state.Season}:{revisionName revision}"
                        $"Board revision: {revisionName revision}"
                        budget
                        club.Finance
                with
                | Ok finance ->
                    { state with
                        Clubs = state.Clubs |> Map.add clubId { club with Finance = finance } }
                | Error _ -> state

    let resolve (_ctx: WorldContext) (state: GameState) (intents: Intent<ClubFinanceIntent> list) : GameState =
        intents
        |> List.distinctBy (fun intent ->
            match intent.Payload with
            | ReviseBudget(clubId, _, _) -> clubId)
        |> List.fold apply state
