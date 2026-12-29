namespace FootballEngine.Generation

open FootballEngine

open System
open FootballEngine.Domain

/// National teams: a squad for each country with enough players of its nationality, the series its confederation plays
/// in the international windows, and the tournament the best of those teams contest every few seasons.
module NationalTeamGen =

    let seriesName = "International Series"

    let tournamentName = "Nations Cup"

    let private isRetired (player: Player) = player.Affiliation = Retired

    let private eligiblePlayers (players: Player seq) =
        players |> Seq.filter (isRetired >> not)

    let private isSeries (comp: Competition) =
        match comp.Type with
        | NationalTeamSeries _ -> true
        | _ -> false

    let private isTournament (comp: Competition) =
        match comp.Type with
        | NationsCup _ -> true
        | _ -> false

    /// The first id no entity of the state uses, so generated clubs, staff, competitions and matches never collide.
    let freeId (gs: GameState) : int =
        let fixtureIds =
            gs.Competitions.Values |> Seq.collect (fun comp -> comp.Fixtures.Keys)

        seq {
            yield! gs.Clubs.Keys |> Seq.map int
            yield! gs.Staff.Keys |> Seq.map int
            yield! gs.Players.Keys |> Seq.map int
            yield! gs.Competitions.Keys |> Seq.map int
            yield! fixtureIds |> Seq.map int
        }
        |> Seq.fold max 0
        |> fun highest -> highest + 1

    /// Countries that can field a squad: enough players of their nationality who have not retired.
    let eligibleCountries
        (config: NationalTeamConfig)
        (players: Player seq)
        (countries: CountryData seq)
        : CountryData list =
        let counts = eligiblePlayers players |> Seq.countBy _.Nationality |> Map.ofSeq

        countries
        |> Seq.filter (fun country ->
            Map.tryFind country.Country.Code counts |> Option.defaultValue 0
            >= config.SquadSize)
        |> List.ofSeq

    /// The mean reputation of the best players of the nationality. The squad is judged by its stars, not by its depth.
    let reputationOf (config: NationalTeamConfig) (code: CountryCode) (players: Player seq) : int =
        let best =
            eligiblePlayers players
            |> Seq.filter (fun player -> player.Nationality = code)
            |> Seq.map _.Reputation
            |> Seq.sortDescending
            |> Seq.truncate config.SquadSize
            |> List.ofSeq

        if best.IsEmpty then 0 else List.sum best / best.Length

    /// The colours each country is known by. One that is not here wears what its name derives, like any club without a kit.
    let private colours: Map<CountryCode, ClubKit> =
        let kit code primary secondary trim pattern =
            code,
            { Primary = primary
              Secondary = secondary
              Trim = trim
              Pattern = pattern }

        Map.ofList
            [ kit "ARG" "#75AADB" "#FFFFFF" "#1B1B1B" Stripes
              kit "AUS" "#F5C400" "#0B5D3B" "#0B5D3B" Plain
              kit "BRA" "#F7D417" "#1D3FA6" "#0B8A3C" Plain
              kit "CHI" "#D52B1E" "#1D3C8C" "#FFFFFF" Plain
              kit "CHN" "#D9231C" "#F2C500" "#F2C500" Plain
              kit "COL" "#F8D21C" "#14306E" "#C8102E" Plain
              kit "CRC" "#C8102E" "#12307A" "#FFFFFF" Plain
              kit "EGY" "#C8102E" "#FFFFFF" "#1B1B1B" Plain
              kit "ENG" "#FFFFFF" "#1B2A5C" "#C8102E" Plain
              kit "ESP" "#C60B1E" "#1C2C5B" "#F2C500" Plain
              kit "FIJ" "#FFFFFF" "#1B1B1B" "#62A8DB" Plain
              kit "FRA" "#1F3A8A" "#FFFFFF" "#D9231C" Plain
              kit "GER" "#FFFFFF" "#1B1B1B" "#C8102E" Plain
              kit "GHA" "#FFFFFF" "#C8102E" "#0B6B3A" Plain
              kit "GUA" "#FFFFFF" "#4997D0" "#4997D0" Sash
              kit "HON" "#FFFFFF" "#1C6FB8" "#1C6FB8" Plain
              kit "ITA" "#1B5FAA" "#FFFFFF" "#FFFFFF" Plain
              kit "JPN" "#1A2E7A" "#FFFFFF" "#C8102E" Plain
              kit "KOR" "#D9231C" "#1B1B1B" "#FFFFFF" Plain
              kit "KSA" "#FFFFFF" "#0B6B3A" "#0B6B3A" Plain
              kit "MAR" "#B5121B" "#0B6B3A" "#0B6B3A" Plain
              kit "MEX" "#0B6847" "#FFFFFF" "#C8102E" Plain
              kit "NGA" "#0B8A4B" "#FFFFFF" "#FFFFFF" Plain
              kit "NZL" "#FFFFFF" "#1B1B1B" "#1B1B1B" Plain
              kit "PNG" "#C8102E" "#1B1B1B" "#F2C500" Halves
              kit "RSA" "#F5B800" "#0B6B3A" "#0B6B3A" Plain
              kit "SOL" "#1257A8" "#F2C500" "#0B6B3A" Halves
              kit "URU" "#5CBFEB" "#1B1B1B" "#FFFFFF" Plain
              kit "USA" "#FFFFFF" "#1B2A5C" "#C8102E" Plain
              kit "VAN" "#F2C500" "#1B1B1B" "#0B6B3A" Plain ]

    /// A squad with a head coach and no players yet: the call-up list fills it in each window.
    let create
        (config: NationalTeamConfig)
        (clubId: ClubId)
        (staffId: StaffId)
        (country: CountryData)
        (players: Player seq)
        (year: int)
        : Club * Staff =
        let code = country.Country.Code
        let coach = StaffGen.create staffId HeadCoach clubId country None 0 year

        let club =
            { Id = clubId
              Name = country.Country.Name
              Kind = ClubKind.NationalTeam code
              Nationality = code
              Reputation = reputationOf config code players
              Squad = []
              StaffIds = [ staffId ]
              // A squad has no contracts and no gate, so its finance is never read; the empty ledger says so.
              Finance = Finance.initial Money.zero
              Morale = 60
              BoardObjective = BoardObjective.LeagueObjective LeagueObjective.MidTable
              CoordinationMemory = CoordinationMemory.defaultMemory
              ScoutingMemory = Map.empty
              Kit = colours |> Map.tryFind code
              BoardConfidence = WorldPulseConfig.defaults.InitialBoardConfidence
              FansMood = WorldPulseConfig.defaults.InitialFansMood
              RecentResults = []
              ManagerSince = None
              Board = { Patience = 50; Ambition = 50 }
              ObjectiveExpectedRank = 0
              PendingPointsDeduction = 0
              LastAdministration = None
              AcademyQuality = 1.0
              AcademyRevealed = false
              AcademyPlan = AcademyPlan.general
              Stadium = Stadium.forCapacity 1 12000
              StadiumProject = None
              TeamSheet = None
              Identity = FootballEngine.World.ClubPolicy.neutral WorldEngineConfig.defaults.Identity None
              Infrastructure = FootballEngine.World.ClubInfrastructure.none }

        club, coach

    /// Gives every eligible country a squad it does not have yet. Clubs and coaches take fresh ids, so existing
    /// entities keep theirs.
    let ensureTeams (config: WorldEngineConfig) (gs: GameState) : GameState =
        let existing =
            gs.Clubs.Values
            |> Seq.choose (fun club ->
                match club.Kind with
                | ClubKind.NationalTeam code -> Some code
                | ClubKind.Professional -> None)
            |> Set.ofSeq

        let missing =
            eligibleCountries config.NationalTeams gs.Players.Values gs.Countries.Values
            |> List.filter (fun country -> not (existing.Contains country.Country.Code))

        let cursor = ref (freeId gs)

        let take () =
            let id = cursor.Value
            cursor.Value <- id + 1
            id

        missing
        |> List.fold
            (fun (state: GameState) country ->
                let clubId = ClubId(take ())
                let staffId = StaffId(take ())

                let club, coach =
                    create config.NationalTeams clubId staffId country gs.Players.Values gs.Season

                { state with
                    // The coach is in post from the day the squad is founded, as every club's coach is.
                    Clubs =
                        state.Clubs
                        |> Map.add
                            clubId
                            { club with
                                ManagerSince = Some gs.CurrentDate }
                    Staff = state.Staff |> Map.add staffId coach })
            gs

    /// Teams of each confederation, in club id order: a series needs at least two of them.
    let private teamsByConfederation (gs: GameState) : (Confederation * ClubId list) list =
        gs.Clubs.Values
        |> Seq.choose (fun club ->
            match club.Kind with
            | ClubKind.NationalTeam code ->
                gs.Countries
                |> Map.tryFind code
                |> Option.map (fun country -> country.Country.Confederation, club.Id)
            | ClubKind.Professional -> None)
        |> Seq.groupBy fst
        |> Seq.map (fun (confederation, members) -> confederation, members |> Seq.map snd |> Seq.sort |> List.ofSeq)
        |> Seq.sortBy fst
        |> List.ofSeq

    /// Each match day of a season is one round of the confederation's double round robin. The cycle carries on from
    /// the season before, so teams meet different opponents from one season to the next.
    let seriesFixtures
        (config: WorldEngineConfig)
        (season: int)
        (compId: CompetitionId)
        (teams: ClubId list)
        (firstMatchId: int)
        : MatchFixture list * int =
        let rounds = FixtureGen.leagueRounds teams.Length

        if teams.Length < 2 then
            [], firstMatchId
        else
            let schedule = FixtureGen.roundRobinPairs teams
            let days = SeasonCalendar.internationalMatchDays config season

            let fixtures =
                days
                |> List.mapi (fun index day ->
                    let round = (season * days.Length + index) % rounds

                    schedule
                    |> List.filter (fun (r, _, _) -> r = round)
                    |> List.map (fun (_, home, away) -> day, home, away))
                |> List.concat
                |> List.mapi (fun offset (day, home, away) ->
                    FixtureGen.makeFixture (firstMatchId + offset) compId day None home away)

            fixtures, firstMatchId + fixtures.Length

    let private competition
        (id: CompetitionId)
        (name: string)
        (compType: CompetitionType)
        (season: int)
        (clubIds: ClubId list)
        (fixtures: MatchFixture list)
        (knockoutTies: Map<int, KnockoutTie>)
        : Competition =
        { Id = id
          Name = name
          BroadcastIdentity = BroadcastIdentity.generated ($"national/competition/{int id}")
          Type = compType
          Country = None
          Season = season
          ClubIds = clubIds
          Fixtures = fixtures |> List.map (fun f -> f.Id, f) |> Map.ofList
          Standings = Map.empty
          KnockoutTies = knockoutTies }

    /// Points per match each national team took in the series of the finished season, from the table it played.
    let private pointsPerMatch (finished: Map<CompetitionId, Competition>) : Map<ClubId, float> =
        finished.Values
        |> Seq.filter isSeries
        |> Seq.collect (fun comp -> comp.Standings.Values)
        |> Seq.groupBy _.ClubId
        |> Seq.map (fun (club, rows) ->
            let points = rows |> Seq.sumBy _.Points
            let played = rows |> Seq.sumBy _.Played
            club, float points / float (max 1 played))
        |> Map.ofSeq

    /// The national teams ranked for the tournament: points per series match of the finished season, then reputation.
    /// A world's first season has no table, so reputation alone orders the teams.
    let rankedTeams (gs: GameState) : ClubId list =
        let perMatch = pointsPerMatch gs.Competitions

        gs.Clubs.Values
        |> Seq.filter (fun club -> club.Kind <> ClubKind.Professional)
        |> Seq.map (fun club -> club.Id, club.Reputation)
        |> List.ofSeq
        |> List.sortBy (fun (id, reputation) ->
            let ppm = perMatch |> Map.tryFind id |> Option.defaultValue 0.0
            -ppm, -reputation, id)
        |> List.map fst

    let nationsCupSeason (config: NationalTeamConfig) (season: int) : bool =
        season % config.NationsCupEveryYears = 0

    /// Rebuilds the season's series and tournament from the national teams that exist now. The series table of the
    /// finished season is read before it is replaced, so the tournament ranks the teams by the season just played.
    /// Ids are taken from the free id, so these competitions never collide with the fixtures regenerated after them.
    let regenerate (config: WorldEngineConfig) (gs: GameState) : GameState =
        let cursor = ref (freeId gs)

        // Each id is taken once, so a competition or match created here never reuses an id of another.
        let take () =
            let id = cursor.Value
            cursor.Value <- id + 1
            id

        let existingOf (predicate: Competition -> bool) =
            gs.Competitions
            |> Map.toList
            |> List.tryPick (fun (id, comp) -> if predicate comp then Some id else None)

        let ranking = rankedTeams gs

        let byConfederation = teamsByConfederation gs
        // Confederations with 3+ teams run their own regional series; smaller ones join a shared international series
        // when at least 3 national teams exist across the world, avoiding endless 2-team rematches.
        let regional, small =
            byConfederation |> List.partition (fun (_, teams) -> teams.Length >= 3)

        let seriesGroups =
            let smallTeams = small |> List.collect snd

            if smallTeams.Length >= 3 then
                let anchorConf = small |> List.head |> fst
                regional @ [ anchorConf, smallTeams |> List.sort ]
            else
                byConfederation |> List.filter (fun (_, teams) -> teams.Length >= 2)

        let series =
            seriesGroups
            |> List.map (fun (confederation, teams) ->
                let compId =
                    gs.Competitions
                    |> Map.toList
                    |> List.tryPick (fun (id, comp) ->
                        match comp.Type with
                        | NationalTeamSeries c when c = confederation -> Some id
                        | _ -> None)
                    |> Option.defaultWith (take >> CompetitionId)

                let fixtures, next = seriesFixtures config gs.Season compId teams cursor.Value
                cursor.Value <- next

                compId,
                competition compId seriesName (NationalTeamSeries confederation) gs.Season teams fixtures Map.empty)

        let withoutNational =
            gs.Competitions
            |> Map.filter (fun _ comp -> not (isSeries comp) && not (isTournament comp))

        let withSeries =
            series
            |> List.fold (fun (acc: Map<CompetitionId, Competition>) (id, comp) -> Map.add id comp acc) withoutNational

        let tournamentConfig = config.NationalTeams

        let withTournament =
            if not (nationsCupSeason tournamentConfig gs.Season) || ranking.Length < 2 then
                withSeries
            else
                let teams = ranking |> List.truncate tournamentConfig.NationsCupTeams

                if teams.Length < 2 then
                    withSeries
                else
                    let compId = existingOf isTournament |> Option.defaultWith (take >> CompetitionId)

                    let start =
                        SeasonCalendar.dateOn
                            config
                            gs.Season
                            tournamentConfig.NationsCupStartMonth
                            tournamentConfig.NationsCupStartDay

                    let format = StraightKnockout(SingleLeg ExtraTimeThenPenalties)

                    let ctx: FixtureGen.CupContext =
                        { Config = config
                          Cup = compId
                          Season = gs.Season
                          Midweek = config.ContinentalMidweekDay
                          ExecutionSeed = gs.ExecutionSeed
                          Today = start
                          Reputation =
                            fun club -> gs.Clubs |> Map.tryFind club |> Option.map _.Reputation |> Option.defaultValue 0
                          GroupSlot = (fun _ -> None)
                          Busy = [] }

                    let stage = FixtureGen.forCupFormat ctx teams format start cursor.Value
                    cursor.Value <- stage.NextMatchId

                    let comp =
                        competition
                            compId
                            tournamentName
                            (NationsCup format)
                            gs.Season
                            teams
                            stage.Fixtures
                            (FixtureGen.toTieMap stage.Ties)

                    withSeries |> Map.add compId comp

        { gs with
            Competitions = withTournament }
