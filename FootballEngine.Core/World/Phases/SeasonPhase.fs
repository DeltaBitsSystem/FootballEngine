namespace FootballEngine.World.Phases

open System
open FootballEngine.Domain
open FootballEngine.Stats
open FootballEngine.World
open FootballEngine.World.Supervisors

module SeasonPhase =

    let private seasonWeeks (gs: GameState) =
        let seasonStart = DateTime(gs.Season, 7, 1)

        let seasonEnd =
            gs.Competitions
            |> Map.toSeq
            |> Seq.collect (fun (_, c) -> c.Fixtures |> Map.toSeq |> Seq.map (fun (_, f) -> f.ScheduledDate))
            |> Seq.toList
            |> function
                | [] -> DateTime(gs.Season + 1, 5, 1)
                | dates -> List.max dates

        int (seasonEnd - seasonStart).TotalDays / 7

    /// Frees every player whose contract ran out in the closing season. The roll has already moved `Season` on, so the
    /// closing season is passed in rather than read from the state.
    let private processContracts (closingSeason: int) (gs: GameState) : GameState =
        { gs with
            Players =
                gs.Players
                |> Map.map (fun _ p ->
                    match p.Affiliation with
                    | Contracted(_, c) when c.ExpiryYear <= closingSeason -> { p with Affiliation = FreeAgent }
                    | _ -> p)
            Clubs =
                gs.Clubs
                |> Map.map (fun clubId club ->
                    let active =
                        gs.Players
                        |> Map.toList
                        |> List.choose (fun (_, p) ->
                            match p.Affiliation with
                            | Contracted(cid, c) when cid = clubId && c.ExpiryYear > closingSeason -> Some p.Id
                            | _ -> None)

                    { club with PlayerIds = active }) }

    let private distributeRevenue (gs: GameState) : GameState =
        Economy.creditCompetitionPrizes WorldEngineConfig.defaultWorldEngine.Economy gs

    let private resetConditions (gs: GameState) : GameState =
        // Healing is judged at the next season's kickoff, not the closing date: an injury that ends during the break
        // (end-of-season training adds some) would otherwise keep its player out of the first fixture.
        let nextSeasonStart = DateTime(gs.Season + 1, 7, 1)

        { gs with
            Players =
                gs.Players
                |> Map.map (fun _ p ->
                    { p with
                        Condition = 100
                        Morale = clamp 40 100 (p.Morale + 10)
                        Status =
                            match p.Status with
                            | Injured(_, until) when until <= nextSeasonStart -> Available
                            | other -> other }) }

    let private refreshAiLineups (gs: GameState) : GameState =
        gs.Clubs
        |> Map.toList
        |> List.filter (fun (id, _) -> GameState.managedClub gs <> Some id)
        |> List.fold (fun acc (clubId, _) -> LineupOps.ensureForClub clubId acc) gs

    let private applyLeagueConsequences (gs: GameState) : GameState =
        let objective (rank: int) (total: int) =
            if rank = 1 then LeagueObjective WinLeague
            elif rank <= total / 4 then LeagueObjective TopHalf
            elif rank <= total * 3 / 4 then LeagueObjective MidTable
            else LeagueObjective Survival

        { gs with
            Clubs =
                (gs.Clubs, gs.Competitions)
                ||> Map.fold (fun clubs _ comp ->
                    match comp.Type with
                    | NationalLeague _ ->
                        let ranked = Competition.rankedStandings comp
                        let total = ranked.Length

                        ranked
                        |> List.mapi (fun i (clubId, _) -> i + 1, clubId)
                        |> List.fold
                            (fun acc (rank, clubId) ->
                                acc |> Map.change clubId (Option.map (Club.setObjective (objective rank total))))
                            clubs
                    | _ -> clubs) }

    let private archiveSeason (gs: GameState) : GameState =
        let winners =
            gs.Competitions
            |> Map.toList
            |> List.choose (fun (id, comp) -> Competition.leader comp |> Option.map (fun clubId -> id, clubId))

        let promoted, relegated =
            gs.Competitions
            |> Map.toList
            |> List.choose (fun (_, comp) ->
                match comp.Type with
                | NationalLeague(_, rules) ->
                    let promotedCount =
                        rules.Promotion
                        |> List.sumBy (function
                            | AutomaticPromotion n
                            | PlayoffPromotion n -> n)

                    let relegatedCount =
                        rules.Relegation
                        |> List.sumBy (function
                            | AutomaticRelegation n
                            | PlayoffRelegation n -> n)

                    Some(
                        Competition.rankedStandings comp |> List.truncate promotedCount |> List.map fst,
                        Competition.bottomN relegatedCount comp
                    )
                | _ -> None)
            |> List.unzip

        let record =
            { Season = gs.Season
              CompetitionIds = gs.Competitions |> Map.keys |> Seq.toList
              Winners = winners
              Promoted = promoted |> List.concat |> List.distinct
              Relegated = relegated |> List.concat |> List.distinct
              CompletedOn = gs.CurrentDate }

        { gs with
            SeasonHistory = record :: gs.SeasonHistory }


    let computeSeasonSummary (gs: GameState) : string list =
        gs.Competitions
        |> Map.tryFindKey (fun _ comp ->
            match comp.Type, comp.Country with
            | NationalLeague(LeagueLevel 0, _), Some c when c = gs.PrimaryCountry -> true
            | _ -> false)
        |> Option.map (fun id ->
            gs.Competitions[id]
            |> Competition.rankedStandings
            |> List.mapi (fun i (clubId, s) ->
                let name =
                    gs.Clubs |> Map.tryFind clubId |> Option.map _.Name |> Option.defaultValue "?"

                $"{i + 1}. {name}  {s.Points}pts  {s.GoalsFor}-{s.GoalsAgainst}"))
        |> Option.defaultValue []

    // ── Pipeline de fin de temporada ───────────────────────────────────────

    /// A season of experience for every coach, and the rivalries nobody renewed fade.
    let private developCoaches (balance: FootballEngine.Core.Match.BalanceConfig) (state: GameState) : GameState =
        { state with
            Staff =
                state.Staff
                |> Map.map (fun _ staff ->
                    staff
                    |> ManagerMind.developSeason balance.RivalManager state.CurrentDate
                    |> ManagerMind.prune balance.RivalManager state.CurrentDate) }

    /// The closing season's half of the roll. The order is fixed, each step with its reason:
    /// - the closing standings settle first, since the calendar roll replaces them;
    /// - the calendar rolls, so the budgets can read the new season's leagues;
    /// - the budgets are set before renewals, because a renewal checks wage room against the budget;
    /// - renewals come before processContracts, which frees every player whose contract has run out;
    /// - the lineups of the AI clubs are filled only after processContracts has left them their final squads.
    /// Renewals and processContracts take the closing season and date, since the calendar has moved on.
    let runEndOfSeason (balance: FootballEngine.Core.Match.BalanceConfig) (state: GameState) : GameState =
        let totalWeeks = seasonWeeks state
        let config = WorldEngineConfig.defaultWorldEngine
        let closingSeason = state.Season
        let closingDate = state.CurrentDate

        state
        |> archiveSeason
        |> fun s ->
            match s.SeasonHistory with
            | record :: _ -> WorldNews.publishSeasonMessages s record
            | [] -> s
        |> distributeRevenue
        |> TrainingPhaseEngine.applyBulk balance.Training state.CurrentDate (totalWeeks - state.TrainingWeeksApplied)
        |> applyLeagueConsequences
        |> resetConditions
        |> fun s ->
            { s with
                Season = s.Season + 1
                CurrentDate = DateTime(s.Season + 1, 7, 1)
                TrainingWeeksApplied = 0 }
        |> FootballEngine.Generation.SeasonGen.regenerateFixtures
        |> Economy.resetBudgets config.Economy
        |> Population.renewExpiring config.Population closingSeason closingDate
        |> processContracts closingSeason
        |> refreshAiLineups
        |> developCoaches balance
        |> fun s ->
            { s with
                Clubs =
                    s.Clubs
                    |> Map.map (fun _ club ->
                        { club with
                            CoordinationMemory =
                                { club.CoordinationMemory with
                                    AttackLearning =
                                        FootballEngine.Core.Match.AttackLearning.retain
                                            balance.CollectiveAttack
                                            club.CoordinationMemory.AttackLearning } }) }

    /// The roll's second half, after the retirements. The order is fixed, each step with its reason:
    /// - wage commitments are refreshed, since the retirements just ended contracts and a promotion checks wage room
    ///   against the commitment;
    /// - promotions and releases settle the academy before the new intake joins it;
    /// - free agents still unsigned from before the roll retire or leave football, before the new intake and the archive
    ///   so this roll's retirees are archived with the others;
    /// - the archive records this roll's retirees; the coaching pool is refilled last, once retirements have emptied the
    ///   pool of coaches who can no longer work.
    /// WorldRunner is the one caller, between the retirements and the ceremony, so the order is the same for every way of
    /// advancing a season. `staleFreeAgents` is the set of players already free before the roll.
    let runAfterRetirements
        (staleFreeAgents: Set<PlayerId>)
        (beforeRetirements: GameState)
        (state: GameState)
        : GameState =
        let config = WorldEngineConfig.defaultWorldEngine

        state
        |> Economy.refreshWageCommitments
        |> YouthSupervisor.lifecycle config.Population config.Market (GameState.managedClub state)
        |> Population.settleStaleFreeAgents config.Population staleFreeAgents
        |> YouthSupervisor.intake config.Population
        |> Population.archiveRetired config.Population beforeRetirements
        |> Population.retireStaff config.Population
        |> Population.refillCoachPool config.Population

    let makeWithBalance (balance: FootballEngine.Core.Match.BalanceConfig) : WorldPhase =
        { Tag = Season
          Frequency = Seasonal
          Run = fun _clock state -> runEndOfSeason balance state }
