namespace FootballEngine.World.Phases

open FootballEngine

open System
open FootballEngine.Domain

/// How reputation moves at the season roll, and how a board turns a club's expected finish into its objective.
/// Expectation is always the club's rank by reputation inside its league, so the table and the reputation agree
/// by construction, and a result is judged against what the reputation promised.
module Reputation =

    let private leagues (gs: GameState) : (CompetitionId * int * Competition) list =
        gs.Competitions
        |> Map.toList
        |> List.choose (fun (id, comp) ->
            match comp.Type with
            | NationalLeague(LeagueLevel level, _) when not comp.ClubIds.IsEmpty -> Some(id, level, comp)
            | _ -> None)

    /// The order a league's clubs are expected to finish in: higher reputation first, id breaks ties so it is total.
    let expectedOrder (clubs: Map<ClubId, Club>) (clubIds: ClubId list) : ClubId list =
        clubIds
        |> List.choose (fun id -> Map.tryFind id clubs |> Option.map (fun c -> c.Id, c.Reputation))
        |> List.sortBy (fun (id, reputation) -> -reputation, id)
        |> List.map fst

    let promotionPlaces (rules: LeagueRules) : int =
        rules.Promotion
        |> List.sumBy (function
            | AutomaticPromotion n
            | PlayoffPromotion n -> n)

    /// A league with no played match has a table ordered by id alone, so its finish says nothing about results.
    let private hasResults (comp: Competition) =
        comp.Standings.Values |> Seq.exists (fun s -> s.Played > 0)

    /// Mean reversion aims at the typical reputation of the club's level; deeper levels, and clubs in no league, share the last anchor.
    let anchorOf (config: ReputationConfig) (level: int) : int =
        config.LevelAnchor[min level (config.LevelAnchor.Length - 1)]

    let clampClub (config: ReputationConfig) (reputation: int) : int =
        Math.Clamp(reputation, config.MinClubReputation, config.MaxClubReputation)

    /// Pure: one season's change in a club's reputation. `rankBeaten` is expected rank minus final rank, so it is
    /// positive when the club finished above what its reputation promised; a rank that does not move the club is zero.
    let seasonDelta
        (config: ReputationConfig)
        (level: int)
        (reputation: int)
        (rankBeaten: int)
        (titleBonus: int)
        (promoted: bool)
        (relegated: bool)
        : int =
        let performance = float (config.RepPerRankBeaten * rankBeaten + titleBonus)

        let movement =
            (if promoted then config.PromotionBonus else 0)
            - (if relegated then config.RelegationPenalty else 0)

        let reversion = config.MeanReversion * float (anchorOf config level - reputation)

        int (Math.Round(performance + float movement + reversion, MidpointRounding.AwayFromZero))

    /// Who has won a competition so far: a league's leader once it has played, a cup's final winner.
    let championOf (comp: Competition) : ClubId option =
        match comp.Type with
        | NationalLeague _ when hasResults comp -> Competition.leader comp
        | NationalLeague _
        | NationalTeamSeries _ -> None
        | NationalCup _
        | InternationalCup _
        | NationsCup _ ->
            comp.KnockoutTies.Values
            |> Seq.tryFind (fun tie -> tie.Round = Final)
            |> Option.bind _.WinnerId

    /// The reputation the champions of the season earn.
    let titleBonuses (config: ReputationConfig) (gs: GameState) : Map<ClubId, int> =
        gs.Competitions
        |> Map.values
        |> Seq.fold
            (fun (acc: Map<ClubId, int>) comp ->
                let bonus =
                    match comp.Type with
                    | NationalLeague _ -> config.TitleBonusLeague
                    | NationalCup _ -> config.TitleBonusDomesticCup
                    | InternationalCup _
                    | NationsCup _ -> config.TitleBonusContinental
                    | NationalTeamSeries _ -> 0

                match championOf comp with
                | Some club -> Map.change club (fun total -> Some(defaultArg total 0 + bonus)) acc
                | None -> acc)
            Map.empty

    /// Expected rank minus final rank for every club of a league that has results, from the reputations before the roll.
    let private rankBeaten (finished: GameState) : Map<ClubId, int> =
        leagues finished
        |> List.fold
            (fun (acc: Map<ClubId, int>) (_, _, comp) ->
                if not (hasResults comp) then
                    acc
                else
                    let expected =
                        expectedOrder finished.Clubs comp.ClubIds
                        |> List.mapi (fun i club -> club, i + 1)
                        |> Map.ofList

                    Competition.rankedStandings comp
                    |> List.mapi (fun i (club, _) -> club, i + 1)
                    |> List.fold
                        (fun m (club, finalRank) ->
                            match Map.tryFind club expected with
                            | Some expectedRank -> Map.add club (expectedRank - finalRank) m
                            | None -> m)
                        acc)
            Map.empty

    /// Applies the closing season to every club's reputation. `finished` is the state before the roll, where the
    /// standings and reputations of the season still stand; `record` is the season's archive, which names the
    /// promoted and relegated clubs; `current` is the state the roll is writing to.
    let applyClubs
        (config: ReputationConfig)
        (finished: GameState)
        (record: SeasonRecord)
        (current: GameState)
        : GameState =
        let levelOf =
            leagues finished
            |> List.fold
                (fun (acc: Map<ClubId, int>) (_, level, comp) ->
                    comp.ClubIds |> List.fold (fun m id -> Map.add id level m) acc)
                Map.empty

        let ranks = rankBeaten finished
        let titles = titleBonuses config finished

        { current with
            Clubs =
                current.Clubs
                |> Map.map (fun id club ->
                    let level = levelOf |> Map.tryFind id |> Option.defaultValue Int32.MaxValue

                    let delta =
                        seasonDelta
                            config
                            level
                            club.Reputation
                            (ranks |> Map.tryFind id |> Option.defaultValue 0)
                            (titles |> Map.tryFind id |> Option.defaultValue 0)
                            (List.contains id record.Promoted)
                            (List.contains id record.Relegated)

                    { club with
                        Reputation = clampClub config (club.Reputation + delta) }) }

    /// Clubs whose reputation expects them among the top three of a top-division league: the giants a fall is news for.
    let topGiants (gs: GameState) : Set<ClubId> =
        leagues gs
        |> List.filter (fun (_, level, _) -> level = 0)
        |> List.collect (fun (_, _, comp) -> expectedOrder gs.Clubs comp.ClubIds |> List.truncate 3)
        |> Set.ofList

    /// Clubs of the league the user's club plays in, at any level.
    let userLeagueClubs (gs: GameState) : Set<ClubId> =
        leagues gs
        |> List.tryFind (fun (_, _, comp) -> List.contains gs.UserClubId comp.ClubIds)
        |> Option.map (fun (_, _, comp) -> Set.ofList comp.ClubIds)
        |> Option.defaultValue Set.empty

    // ---- objectives --------------------------------------------------------------------------------------

    let private topLadder =
        [ LeagueObjective Survival
          LeagueObjective MidTable
          LeagueObjective TopHalf
          LeagueObjective TopFour
          LeagueObjective WinLeague ]

    let private lowerLadder =
        [ LeagueObjective Survival
          LeagueObjective MidTable
          LeagueObjective TopHalf
          BoardObjective.Promotion ]

    /// Pure: the objective a board sets for a club it expects to finish `expectedRank` of `size` in a league of `level`.
    /// The expectation picks the tier; ambition moves it one step; a title is only asked of a rank-one club whose board
    /// wants one, so a lift never turns a second-placed side's objective into a title race.
    let objectiveFor
        (config: BoardConfig)
        (level: int)
        (promotionSlots: int)
        (size: int)
        (expectedRank: int)
        (ambition: int)
        : BoardObjective =
        let ladder, tier =
            if level = 0 then
                topLadder,
                (if expectedRank = 1 then
                     LeagueObjective WinLeague
                 elif expectedRank <= 4 then
                     LeagueObjective TopFour
                 elif expectedRank <= size / 2 then
                     LeagueObjective TopHalf
                 elif expectedRank <= size * 3 / 4 then
                     LeagueObjective MidTable
                 else
                     LeagueObjective Survival)
            else
                lowerLadder,
                (if expectedRank <= promotionSlots + config.PromotionRankMargin then
                     BoardObjective.Promotion
                 elif expectedRank <= size / 2 then
                     LeagueObjective TopHalf
                 elif expectedRank <= size * 3 / 4 then
                     LeagueObjective MidTable
                 else
                     LeagueObjective Survival)

        let index = List.findIndex ((=) tier) ladder

        let moved =
            if ambition >= config.AmbitionLift then index + 1
            elif ambition <= config.AmbitionLower then index - 1
            else index

        let stepped = ladder[Math.Clamp(moved, 0, ladder.Length - 1)]

        match stepped with
        | LeagueObjective WinLeague when expectedRank <> 1 || ambition < config.AmbitionWinLeagueMin ->
            LeagueObjective TopFour
        | _ -> stepped

    /// Sets every league club's objective and the rank the board expects it to finish, from the leagues that exist now.
    /// Run after the regenerated calendar, so a club is judged in the league it will actually play in.
    let setObjectives (config: BoardConfig) (gs: GameState) : GameState =
        leagues gs
        |> List.fold
            (fun (state: GameState) (_, level, comp) ->
                let size = comp.ClubIds.Length

                let slots =
                    match comp.Type with
                    | NationalLeague(_, rules) -> promotionPlaces rules
                    | _ -> 0

                expectedOrder state.Clubs comp.ClubIds
                |> List.mapi (fun i id -> i + 1, id)
                |> List.fold
                    (fun (acc: GameState) (rank, id) ->
                        match Map.tryFind id acc.Clubs with
                        | Some club ->
                            let objective = objectiveFor config level slots size rank club.Board.Ambition

                            { acc with
                                Clubs =
                                    acc.Clubs
                                    |> Map.add
                                        id
                                        { club with
                                            BoardObjective = objective
                                            ObjectiveExpectedRank = rank } }
                        | None -> acc)
                    state)
            gs

    // ---- players -----------------------------------------------------------------------------------------

    /// Pure: the reputation a player is heading for after a season: his skill, his season on the pitch and his awards.
    let playerTarget (config: ReputationConfig) (skill: int) (appearances: int) (goals: int) (awards: int) : int =
        config.SkillRep * skill
        + config.AppearanceRep * appearances
        + config.GoalRep * goals
        + config.AwardRep * awards

    /// Moves every player (free agents and prospects included) a fraction of the way to his season's target. Retired
    /// players keep their last reputation, since nothing about them changes any more.
    let applyPlayers
        (config: ReputationConfig)
        (seasonStats: Map<PlayerId, int * int>)
        (awardCounts: Map<PlayerId, int>)
        (gs: GameState)
        : GameState =
        { gs with
            Players =
                gs.Players
                |> Map.map (fun id p ->
                    if p.Affiliation = Retired then
                        p
                    else
                        let appearances, goals = seasonStats |> Map.tryFind id |> Option.defaultValue (0, 0)

                        let awards = awardCounts |> Map.tryFind id |> Option.defaultValue 0
                        let target = playerTarget config p.CurrentSkill appearances goals awards

                        let moved =
                            float p.Reputation + config.PlayerRepBlend * float (target - p.Reputation)

                        { p with
                            Reputation =
                                Math.Clamp(
                                    int (Math.Round(moved, MidpointRounding.AwayFromZero)),
                                    config.MinPlayerReputation,
                                    config.MaxPlayerReputation
                                ) }) }
