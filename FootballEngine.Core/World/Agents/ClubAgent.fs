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

module YouthGen =

    /// Academies make a prospect for each thin position of the squad template before they make a second one for a
    /// deep one; the floor keeps every position possible, so a club is never forced into a single role.
    let private positionWeight (squad: Player list) (position: Position) : float =
        let target = ClubGen.minimumSquad |> List.filter ((=) position) |> List.length

        let have = squad |> List.filter (fun p -> p.Position = position) |> List.length
        float (max 0 (target - have)) + 0.5

    /// Prospects a club takes in at the roll: a base for every club, more for a club with a big reputation.
    let intakeSize (config: PopulationConfig) (club: Club) : int =
        config.YouthIntakeBase
        + int (floor (float club.Reputation / 10000.0 * float config.YouthIntakeReputationBonus))

    let generateOne
        (config: PopulationConfig)
        (infrastructure: InfrastructureConfig)
        (clubId: ClubId)
        (state: GameState)
        : GameState =
        match state.Clubs |> Map.tryFind clubId with
        | None -> state
        | Some club ->
            let countryDataOpt = state.Countries |> Map.tryFind club.Nationality

            match countryDataOpt with
            | None -> state
            | Some countryData ->
                let squad = GameState.affiliatedPlayers clubId state

                let senior = squad |> List.filter (fun p -> (Player.contractOf p).IsSome)

                // The map is ordered by id, so its last key is the highest one.
                let nextId =
                    if state.Players.IsEmpty then
                        PlayerId 1
                    else
                        PlayerId(int (fst (Map.maxKeyValue state.Players)) + 1)

                // A youth cohort must not depend on a process-global RNG after loading a career.
                let seed =
                    (uint64 (uint32 state.Season) <<< 32)
                    ^^^ (uint64 (uint32 (int clubId)) <<< 16)
                    ^^^ uint64 (uint32 (int nextId))

                let raw =
                    FootballEngine.RNG.withSeed seed (fun () ->
                        let pos =
                            ClubGen.minimumSquad
                            |> List.distinct
                            |> List.map (fun p -> positionWeight squad p, p)
                            |> pickWeighted

                        // A prospect's quality follows the club's senior level, so a big academy has better youth
                        // without the youth ever matching the first team.
                        let median = float (Club.medianSkill senior)

                        let skill =
                            normalInt
                                (median * config.YouthSkillShareOfMedian)
                                config.YouthSkillSd
                                config.YouthSkillMin
                                config.YouthSkillMax

                        // The floor keeps a prospect's potential above his skill, so a weak draw still leaves room to grow.
                        let projected =
                            normalInt
                                (median * config.YouthPotentialShareOfMedian)
                                config.YouthPotentialSd
                                (skill + 5)
                                config.WonderkidPotentialCap

                        let potential =
                            if bernoulli config.WonderkidChance then
                                min config.WonderkidPotentialCap (projected + config.WonderkidPotentialBonus)
                            else
                                projected

                        // A hidden academy multiplies the potential it projects; an ordinary one (1.0) leaves it as drawn.
                        // The academy's level multiplies it again: what the club built, on top of the talent it found.
                        let academied =
                            float potential
                            * club.AcademyQuality
                            * FootballEngine.World.ClubInfrastructure.academyFactor infrastructure club
                            |> round
                            |> int
                            |> min config.WonderkidPotentialCap
                            |> max (skill + 1)

                        PlayerGen.createYouthProspect nextId pos clubId countryData state.Season skill academied)

                Roster.addGenerated clubId raw state
