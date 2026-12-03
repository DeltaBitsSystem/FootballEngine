namespace FootballEngine.Generation

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.Data

module SeasonGen =

    let private toFixtureMap (fixtures: MatchFixture list) =
        fixtures |> List.map (fun f -> f.Id, f) |> Map.ofList

    let private movement (comp: Competition) (rules: LeagueRules) =
        let ranked = Competition.rankedStandings comp |> List.map fst

        let automaticPromotion =
            rules.Promotion
            |> List.sumBy (function
                | AutomaticPromotion n -> n
                | PlayoffPromotion _ -> 0)

        let automaticRelegation =
            rules.Relegation
            |> List.sumBy (function
                | AutomaticRelegation n -> n
                | PlayoffRelegation _ -> 0)

        let playoff = Competition.resolvePlayoffs comp
        let promoted = ranked |> List.truncate automaticPromotion
        let relegated = ranked |> List.rev |> List.truncate automaticRelegation

        let promoted =
            promoted @ (playoff |> Option.map _.Promoted |> Option.defaultValue [])

        let relegated =
            relegated @ (playoff |> Option.map _.Relegated |> Option.defaultValue [])

        promoted |> List.distinct, relegated |> List.distinct

    let private promotionSlots (rules: LeagueRules) : int =
        rules.Promotion
        |> List.sumBy (function
            | AutomaticPromotion n
            | PlayoffPromotion n -> n)

    let private relegationSlots (rules: LeagueRules) : int =
        rules.Relegation
        |> List.sumBy (function
            | AutomaticRelegation n
            | PlayoffRelegation n -> n)

    let private applyPromotionRelegation (comps: Map<CompetitionId, Competition>) : Map<CompetitionId, Competition> =
        let leaguesByCountry =
            comps
            |> Map.toList
            |> List.choose (fun (id, comp) ->
                match comp.Type, comp.Country with
                | NationalLeague(LeagueLevel lvl, rules), Some code -> Some(code, lvl, id, comp, rules)
                | _ -> None)
            |> List.groupBy (fun (code, _, _, _, _) -> code)

        (comps, leaguesByCountry)
        ||> List.fold (fun acc (_, byCountry) ->
            byCountry
            |> List.sortBy (fun (_, lvl, _, _, _) -> lvl)
            |> List.pairwise
            |> List.fold
                (fun acc ((_, _, highId, highComp, highRules), (_, _, lowId, lowComp, lowRules)) ->
                    if highComp.Standings.IsEmpty || lowComp.Standings.IsEmpty then
                        acc
                    else
                        // Each league keeps its club count, so the clubs leaving the upper league equal the clubs
                        // arriving from the lower one. The count is the smaller of the two rules' slots, since the
                        // rules can disagree; a table too short to supply the slots truncates the swap the same way.
                        let slots = min (relegationSlots highRules) (promotionSlots lowRules)
                        let _, relegatedAll = movement highComp highRules
                        let promotedAll, _ = movement lowComp lowRules
                        let count = min slots (min relegatedAll.Length promotedAll.Length)
                        let relegated = List.truncate count relegatedAll
                        let promoted = List.truncate count promotedAll

                        // The membership is read from the accumulator, not the captured league: a middle division
                        // swaps with the league above before the one below, and both swaps must land on it.
                        let current id fallback =
                            acc |> Map.tryFind id |> Option.defaultValue fallback

                        let highNow = current highId highComp
                        let lowNow = current lowId lowComp

                        if count = 0 then
                            acc
                        else
                            acc
                            |> Map.add
                                highId
                                { highNow with
                                    ClubIds =
                                        highNow.ClubIds
                                        |> List.filter (fun id -> not (List.contains id relegated))
                                        |> fun ids -> ids @ promoted }
                            |> Map.add
                                lowId
                                { lowNow with
                                    ClubIds =
                                        lowNow.ClubIds
                                        |> List.filter (fun id -> not (List.contains id promoted))
                                        |> fun ids -> ids @ relegated })
                acc)

    let regenerateFixtures (input: GameState) : GameState =
        let config = WorldEngineConfig.defaultWorldEngine

        // The national series and tournament are rebuilt first, so the match ids of every league and cup follow theirs.
        let state = NationalTeamGen.regenerate config input

        let firstMatchId =
            state.Competitions
            |> Map.toList
            |> List.collect (fun (_, c) -> c.Fixtures |> Map.toList |> List.map fst)
            |> List.map int
            |> fun ids -> if ids.IsEmpty then 1 else List.max ids + 1

        let comps = applyPromotionRelegation state.Competitions

        let allCountryData = state.Countries |> Map.toList |> List.map snd

        let reputationOf (club: ClubId) =
            state.Clubs
            |> Map.tryFind club
            |> Option.map _.Reputation
            |> Option.defaultValue 0

        // Leagues are dated first: a cup keeps its clubs clear of their league days, so those days must already exist.
        let withLeagues, nextAfterLeagues =
            comps
            |> Map.toList
            |> List.fold
                (fun (acc: Map<CompetitionId, Competition>, nextId: int) (compId, comp) ->
                    match comp.Type with
                    | NationalLeague _ ->
                        let roundDates =
                            SeasonCalendar.leagueRoundDates
                                config
                                state.Season
                                (FixtureGen.leagueRounds comp.ClubIds.Length)

                        let fixtures, next = FixtureGen.forLeague comp.Id comp.ClubIds roundDates nextId

                        let updated =
                            { comp with
                                Season = state.Season
                                Fixtures = toFixtureMap fixtures
                                Standings = Map.empty
                                KnockoutTies = Map.empty }

                        Map.add compId updated acc, next
                    | _ -> acc, nextId)
                (comps, firstMatchId)

        let leagueFixtures =
            withLeagues
            |> Map.values
            |> Seq.filter (fun comp ->
                match comp.Type with
                | NationalLeague _ -> true
                | _ -> false)
            |> Seq.collect (fun comp -> comp.Fixtures |> Map.values)
            |> List.ofSeq

        let withCups, afterCups, busyAfterCups =
            comps
            |> Map.toList
            |> List.fold
                (fun (acc: Map<CompetitionId, Competition>, nextId: int, busy: MatchFixture list) (compId, comp) ->
                    match comp.Type with
                    | NationalCup(fmt, _) ->
                        let allLeagueClubs =
                            comps
                            |> Map.toList
                            |> List.choose (fun (_, c) ->
                                match c.Type, c.Country with
                                | NationalLeague _, Some code when Some code = comp.Country -> Some c.ClubIds
                                | _ -> None)
                            |> List.concat
                            |> List.distinct

                        let start =
                            DateTime(state.Season, config.NationalCupStartMonth, config.NationalCupStartDay)

                        let ctx: FixtureGen.CupContext =
                            { Config = config
                              Cup = compId
                              Season = state.Season
                              Midweek = config.CupMidweekDay
                              ExecutionSeed = state.ExecutionSeed
                              Today = start
                              Reputation = reputationOf
                              GroupSlot = (fun _ -> None)
                              Busy = busy }

                        let stage = FixtureGen.forCupFormat ctx allLeagueClubs fmt start nextId

                        let updated =
                            { comp with
                                Season = state.Season
                                ClubIds = allLeagueClubs
                                Fixtures = toFixtureMap stage.Fixtures
                                KnockoutTies = FixtureGen.toTieMap stage.Ties
                                Standings = Map.empty }

                        Map.add compId updated acc, stage.NextMatchId, busy @ stage.Fixtures

                    | InternationalCup _ -> acc, nextId, busy
                    | NationalLeague _
                    | NationalTeamSeries _ -> acc, nextId, busy
                    | NationsCup _ -> acc, nextId, busy)
                (withLeagues, nextAfterLeagues, leagueFixtures)

        // International cups come last and in qualification order: a cup that leaves out another's entrants reads
        // them from this season, while every table and final it reads is the finished season's.
        let internationals =
            comps
            |> Map.toList
            |> List.filter (fun (_, comp) ->
                match comp.Type with
                | InternationalCup _ -> true
                | _ -> false)

        let ordered =
            WorldGen.orderByQualification (internationals |> List.map (fun (_, comp) -> comp.Name, comp.Type))
            |> List.collect (fun (name, _) ->
                internationals
                |> List.filter (fun (_, comp) -> comp.Name = name)
                |> List.map fst)
            |> List.distinct

        let regenerated, _, _ =
            ordered
            |> List.fold
                (fun (acc: Map<CompetitionId, Competition>, nextId: int, busy: MatchFixture list) compId ->
                    let comp = Map.find compId comps

                    let enteredThisSeason name =
                        WorldGen.enteredIn (acc |> Map.filter (fun _ c -> c.Season = state.Season)) name

                    match comp.Type with
                    | InternationalCup(confOpt, fmt, slots) ->
                        // The finished season's tables decide the places, so the tables are read before the roll reorders the clubs.
                        let qualifyingClubIds =
                            WorldGen.resolveSlots
                                slots
                                confOpt
                                allCountryData
                                reputationOf
                                state.Competitions
                                enteredThisSeason

                        // A single qualifier has nobody to play: the competition sits this season out.
                        if qualifyingClubIds.Length < 2 then
                            acc, nextId, busy
                        else
                            let start =
                                DateTime(state.Season, config.ContinentalStartMonth, config.ContinentalStartDay)

                            let ctx: FixtureGen.CupContext =
                                { Config = config
                                  Cup = compId
                                  Season = state.Season
                                  Midweek = config.ContinentalMidweekDay
                                  ExecutionSeed = state.ExecutionSeed
                                  Today = start
                                  Reputation = reputationOf
                                  GroupSlot = (fun _ -> None)
                                  Busy = busy }

                            let stage = FixtureGen.forCupFormat ctx qualifyingClubIds fmt start nextId

                            let updated =
                                { comp with
                                    Season = state.Season
                                    ClubIds = qualifyingClubIds
                                    Fixtures = toFixtureMap stage.Fixtures
                                    KnockoutTies = FixtureGen.toTieMap stage.Ties
                                    Standings = Map.empty }

                            Map.add compId updated acc, stage.NextMatchId, busy @ stage.Fixtures

                    | _ -> acc, nextId, busy)
                (withCups, afterCups, busyAfterCups)

        { state with
            Competitions = regenerated }
