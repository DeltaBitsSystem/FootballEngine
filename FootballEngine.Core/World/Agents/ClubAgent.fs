namespace FootballEngine.World.Agents

open FootballEngine

open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.Stats
open FootballEngine.World

/// Why a board changed the season's budget.
type BudgetRevision =
    /// A club that spends to win and is on course for its expected finish adds spare cash to the transfer budget.
    | PushForObjective
    /// A club that builds from its academy moves unspent transfer money into infrastructure.
    | InvestInInfrastructure

type ClubFinanceIntent =
    /// The board's revised season budget, written at the winter window.
    | ReviseBudget of ClubId * SeasonBudget * BudgetRevision

/// The board of a club. The economy sets every club's season budget at the roll, shaped by its model (ClubPolicy); at
/// the winter window the board looks at how the season is going and revises it the way its model spends.
module ClubAgent =

    let private project (ctx: WorldContext) (clubId: ClubId) (state: GameState) : AgentView =
        match state.Clubs |> Map.tryFind clubId with
        // A club that is not in the world has nothing to decide; the empty manager view yields no finance intents.
        | None -> ManagerView(clubId, [])
        | Some club ->
            let ranks = (WorldIndex.current ctx state).LeagueRanks.Value
            ClubView(club, ranks |> Map.tryFind clubId)

    let private currentBudget (finance: ClubFinance) : SeasonBudget =
        { Transfers = finance.TransferBudget
          Wages = finance.WageBudget
          Infrastructure = finance.InfrastructureBudget }

    /// The revision a board makes of its budget, if any. Only a healthy club revises: one in the red has nothing spare.
    let revise (identity: IdentityConfig) (club: Club) (leagueRank: int option) : ClubFinanceIntent option =
        let profile = ClubPolicy.profileOf identity club
        let finance = club.Finance
        let budget = currentBudget finance
        let healthy = finance.Cash >= Money.zero && not (Finance.inCrisis finance)

        // The expected finish is 0 until the first roll has judged the club, and then the board has no course to read.
        let onCourse =
            club.ObjectiveExpectedRank > 0
            && leagueRank |> Option.exists (fun rank -> rank <= club.ObjectiveExpectedRank)

        let spareCash =
            max Money.zero (finance.Cash - finance.BoardPolicy.MinimumCashReserve)

        let unspent = max Money.zero (Finance.availableForTransfers finance)

        if not healthy then
            None
        elif profile.WinterPushShare > 0.0 && onCourse && spareCash > Money.zero then
            let push = spareCash * decimal profile.WinterPushShare

            Some(
                ReviseBudget(
                    club.Id,
                    { budget with
                        Transfers = budget.Transfers + push },
                    PushForObjective
                )
            )
        elif profile.WinterInfrastructureShift > 0.0 && unspent > Money.zero then
            let shift = unspent * decimal profile.WinterInfrastructureShift

            Some(
                ReviseBudget(
                    club.Id,
                    { budget with
                        Transfers = budget.Transfers - shift
                        Infrastructure = budget.Infrastructure + shift },
                    InvestInInfrastructure
                )
            )
        else
            None

    let private decide (identity: IdentityConfig) (view: AgentView) : Intent<ClubFinanceIntent> list =
        match view with
        | ClubView(club, rank) ->
            revise identity club rank
            |> Option.map (fun payload ->
                { AgentId = ClubAgentId club.Id
                  Priority = 1
                  Payload = payload })
            |> Option.toList
        | ManagerView _ -> []

    let makeFinance (ctx: WorldContext) (clubId: ClubId) : Agent<ClubFinanceIntent> =
        { Id = ClubAgentId clubId
          Project = project ctx clubId
          Decide = decide ctx.Engine.Identity }
