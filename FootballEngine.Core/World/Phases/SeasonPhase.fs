namespace FootballEngine.World.Phases

open FootballEngine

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
        Roster.expireContracts closingSeason (PlayerSpells.moveTo gs.CurrentDate None false) gs

    let private distributeRevenue (economy: EconomyConfig) (gs: GameState) : GameState =
        Economy.creditCompetitionPrizes economy gs

    let private resetConditions (gs: GameState) : GameState =
        // Healing is judged at the next season's kickoff, not the closing date: an injury that ends during the break
        // (end-of-season training adds some) would otherwise keep its player out of the first fixture.
        let nextSeasonStart = DateTime(gs.Season + 1, 7, 1)

        { gs with
            Players =
                gs.Players
                |> Map.map (fun _ p ->
                    { p with
                        Fitness = { p.Fitness with Condition = 100 }
                        Mood =
                            let target = clamp 40 100 (p.Mood.Morale + 10)
                            PlayerMood.shift nextSeasonStart MoraleCause.NewSeason (target - p.Mood.Morale) p.Mood
                        Status =
                            match p.Status with
                            | Injured(_, until) when until <= nextSeasonStart -> Available
                            | other -> other }) }

    let private refreshAiLineups (gs: GameState) : GameState =
        gs.Clubs
        |> Map.toList
        |> List.filter (fun (id, club) -> GameState.managedClub gs <> Some id && club.Kind = ClubKind.Professional)
        |> List.fold (fun acc (clubId, _) -> LineupOps.ensureForClub clubId acc) gs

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
        |> Option.bind (fun id -> gs.Competitions |> Map.tryFind id)
        |> Option.map (fun competition ->
            competition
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
    /// - the closing accounts settle first: a club insolvent at the season's close enters administration before its
    ///   standing and budget are read, since the last month end may fall after the final fixture;
    /// - the closing standings settle next, since the calendar roll replaces them;
    /// - club reputation moves from the closing table, before the objectives are read from it;
    /// - the calendar rolls, so the budgets can read the new season's leagues;
    /// - the budgets are set before renewals, because a renewal checks wage room against the budget;
    /// - renewals come before processContracts, which frees every player whose contract has run out;
    /// - the lineups of the AI clubs are filled only after processContracts has left them their final squads.
    /// - objectives are set after the regenerated calendar, so each club is judged in the league it will play in, and
    ///   points held over from an administration that fell after its league ended are applied to that new table.
    /// Renewals and processContracts take the closing season and date, since the calendar has moved on.
    let runEndOfSeason (balance: FootballEngine.Core.Match.BalanceConfig) (state: GameState) : GameState =
        let totalWeeks = seasonWeeks state
        let config = balance.World.Engine
        let closingSeason = state.Season
        let closingDate = state.CurrentDate

        state
        // The manager is judged on the standings the roll is about to replace, so he goes first.
        |> ManagerGrowth.closeSeason config.Reputation config.Situations
        // The season's last day is not always a month end, so the closing accounts settle insolvency before the roll.
        |> Administration.closeAccounts config balance.World.Pulse
        |> archiveSeason
        |> fun s ->
            match s.SeasonHistory with
            | record :: _ -> WorldNews.publishSeasonMessages s record
            | [] -> s
        |> distributeRevenue config.Economy
        |> TrainingPhaseEngine.applyBulk balance.Training state.CurrentDate (totalWeeks - state.TrainingWeeksApplied)
        |> fun s ->
            match s.SeasonHistory with
            | record :: _ -> Reputation.applyClubs config.Reputation state record s
            | [] -> s
        |> resetConditions
        |> fun s ->
            { s with
                Season = s.Season + 1
                Market = MarketState.pruneCompleted (s.Season + 1) s.Market
                CurrentDate = DateTime(s.Season + 1, 7, 1)
                TrainingWeeksApplied = 0 }
        // Rivalries fade with the calendar: a season without meetings keeps only RivalryDecay of its heat.
        |> GameState.decayRivalries config.Rivalry
        // A national squad founded by the roll (its country reached the squad size) is in the calendar from this roll on.
        |> FootballEngine.Generation.NationalTeamGen.ensureTeams config
        |> FootballEngine.Generation.SeasonGen.regenerateFixtures config
        // Objectives are read after the regenerated calendar, so each club is judged in the league it will play in.
        |> Reputation.setObjectives config.Board
        |> Administration.settlePendingDeductions
        // A relegated club's contracts fall by their relegation clause before its budget reads the bill.
        |> Economy.applyRelegationClauses config.Economy state
        // Deals that ran out are signed again at the club's new standing before the budgets count on them.
        |> fun s -> Economy.signSponsors config.Economy config.Sponsor false s.Season s
        // The owners take their share of a hoard before the budgets count the cash that is left.
        |> Economy.payDividends config.Economy
        |> Economy.resetBudgets config.Economy config.Infrastructure config.Identity
        // Free moves agreed in the spring take effect before any contract expires, so those players are not renewed.
        |> ContractDesk.applyPreContracts config.Market
        |> Population.renewExpiring config.Market config.Identity config.Population closingSeason closingDate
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
        (config: WorldEngineConfig)
        (staleFreeAgents: Set<PlayerId>)
        (beforeRetirements: GameState)
        (state: GameState)
        : GameState =
        state
        |> Economy.refreshWageCommitments
        |> YouthSupervisor.lifecycle config.Population config.Identity config.Market (GameState.managedClub state)
        |> Population.settleStaleFreeAgents config.Population staleFreeAgents
        |> YouthSupervisor.intake config.Population config.Infrastructure
        |> Population.archiveRetired config.Population beforeRetirements
        |> Population.retireStaff config.Population
        |> Population.refillCoachPool config.Population

    let makeWithBalance (balance: FootballEngine.Core.Match.BalanceConfig) : WorldPhase =
        { Tag = Season
          Run = fun _clock state -> runEndOfSeason balance state }
