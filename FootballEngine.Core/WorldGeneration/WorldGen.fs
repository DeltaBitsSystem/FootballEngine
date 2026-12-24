namespace FootballEngine.Generation

open System
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Data
open FootballEngine.Stats

module WorldGen =

    type private Counters = { mutable NextId: int }

    let private nextId (counters: Counters) =
        let id = counters.NextId
        counters.NextId <- counters.NextId + 1
        id

    type private WorldAcc =
        { Clubs: Map<ClubId, Club>
          Players: Map<PlayerId, Player>
          Staff: Map<StaffId, Staff>
          Competitions: Map<CompetitionId, Competition> }

    let private emptyWorld =
        { Clubs = Map.empty
          Players = Map.empty
          Staff = Map.empty
          Competitions = Map.empty }

    let private toFixtureMap (fixtures: MatchFixture list) =
        fixtures |> List.map (fun f -> f.Id, f) |> Map.ofList

    let private emptyComp id name compType country season clubIds fixtures =
        { Id = id
          Name = name
          BroadcastIdentity = BroadcastIdentity.generated ($"builtin/competition/{int id}")
          Type = compType
          Country = country
          Season = season
          ClubIds = clubIds
          Fixtures = toFixtureMap fixtures
          Standings = Map.empty
          KnockoutTies = Map.empty }

    /// The order a league's places are read in: its final table when it has one. A world's first season has no table,
    /// so its clubs are ordered by reputation, which is the only evidence of strength there is.
    let finalOrder (reputationOf: ClubId -> int) (comp: Competition) : ClubId list =
        if comp.Standings.IsEmpty then
            comp.ClubIds |> List.sortBy (fun clubId -> -(reputationOf clubId), clubId)
        else
            Competition.rankedStandings comp |> List.map fst

    /// Clubs that qualify for a continental cup, read from the league tables in `competitions`. Pass the tables of the
    /// season just finished: a roll reorders club lists before it regenerates fixtures, and those lists do not rank.
    /// The clubs entered this season in the international competition of that name.
    let enteredIn (competitions: Map<CompetitionId, Competition>) (name: string) : ClubId list =
        competitions.Values
        |> Seq.filter (fun comp ->
            comp.Name = name
            && match comp.Type with
               | InternationalCup _ -> true
               | _ -> false)
        |> Seq.collect _.ClubIds
        |> List.ofSeq

    let resolveSlots
        (slots: QualificationSlot list)
        (confOpt: Confederation option)
        (allCountryData: CountryData list)
        (reputationOf: ClubId -> int)
        (competitions: Map<CompetitionId, Competition>)
        (enteredIn: string -> ClubId list)
        : ClubId list =
        let countryInConf (code: CountryCode) =
            match confOpt with
            | None -> true
            | Some conf ->
                allCountryData
                |> List.exists (fun c -> c.Country.Code = code && c.Country.Confederation = conf)

        // A national cup counts only inside the confederation; an international cup is already the confederation's
        // own, or the world's, so its finalists qualify wherever they come from.
        let namedCups competitionName =
            competitions
            |> Map.toList
            |> List.filter (fun (_, comp) ->
                comp.Name = competitionName
                && match comp.Type, comp.Country with
                   | NationalCup _, Some code -> countryInConf code
                   | InternationalCup _, _ -> true
                   | _ -> false)
            |> List.map snd

        // The Final decides both finalists once a cup has been played. Before the first season has a Final, the
        // cup's first two listed clubs stand in, which is the behaviour the generated first season relies on.
        let finalists (comp: Competition) =
            match comp.KnockoutTies.Values |> Seq.tryFind (fun tie -> tie.Round = Final) with
            | Some tie when tie.WinnerId.IsSome ->
                let winner = tie.WinnerId.Value

                let runnerUp =
                    if winner = tie.HomeClubId then
                        tie.AwayClubId
                    else
                        tie.HomeClubId

                Some winner, Some runnerUp
            | _ -> List.tryHead comp.ClubIds, comp.ClubIds |> List.tryItem 1

        let cupWinnerIds competitionName =
            namedCups competitionName |> List.choose (finalists >> fst)

        let cupRunnerUpIds competitionName =
            namedCups competitionName |> List.choose (finalists >> snd)

        let nationalCupWinnerIds =
            competitions
            |> Map.toList
            |> List.choose (fun (_, comp) ->
                match comp.Type, comp.Country with
                | NationalCup _, Some code when countryInConf code -> finalists comp |> fst
                | _ -> None)

        let excluded =
            slots
            |> List.collect (function
                | NotQualifiedFor name -> enteredIn name
                | _ -> [])
            |> Set.ofList

        let titleHolderIds =
            competitions
            |> Map.toList
            |> List.choose (fun (_, comp) ->
                match comp.Type, comp.Country with
                | NationalLeague(LeagueLevel 0, _), Some code when countryInConf code ->
                    finalOrder reputationOf comp |> List.tryHead
                | _ -> None)

        slots
        |> List.collect (fun slot ->
            match slot with
            | LeaguePosition(LeagueLevel lvl, fromPos, toPos) ->
                competitions
                |> Map.toList
                |> List.choose (fun (_, comp) ->
                    match comp.Type, comp.Country with
                    | NationalLeague(LeagueLevel l, _), Some code when l = lvl && countryInConf code ->
                        finalOrder reputationOf comp
                        |> List.mapi (fun index clubId -> index, clubId)
                        |> List.choose (fun (index, clubId) ->
                            if index >= fromPos - 1 && index < toPos then
                                Some clubId
                            else
                                None)
                        |> Some
                    | _ -> None)
                |> List.concat
            | CountryLeaguePosition(country, LeagueLevel lvl, fromPos, toPos) ->
                competitions
                |> Map.toList
                |> List.choose (fun (_, comp) ->
                    match comp.Type, comp.Country with
                    | NationalLeague(LeagueLevel l, _), Some code when l = lvl && code = country ->
                        finalOrder reputationOf comp
                        |> List.indexed
                        |> List.filter (fun (index, _) -> index >= fromPos - 1 && index < toPos)
                        |> List.map snd
                        |> Some
                    | _ -> None)
                |> List.concat
            | TitleHolder -> titleHolderIds
            | CupWinner competitionName -> cupWinnerIds competitionName
            | CupRunnerUp competitionName -> cupRunnerUpIds competitionName
            | NationalCupWinners -> nationalCupWinnerIds
            | NotQualifiedFor _ -> []
            | ConfederationSlot _ -> [])
        |> List.distinct
        |> List.filter (fun clubId -> not (Set.contains clubId excluded))

    let private generateLeagues (year: int) (countryData: CountryData) (counters: Counters) (acc: WorldAcc) : WorldAcc =
        let clubsByLevel =
            countryData.Clubs |> List.groupBy _.LeagueLevel |> List.sortBy fst

        let totalClubs = float countryData.Clubs.Length

        (acc, clubsByLevel)
        ||> List.fold (fun acc (levelIdx, entries) ->
            let compId = CompetitionId(nextId counters)

            let accAfterClubs, leagueClubIds =
                ((acc, []), entries)
                ||> List.fold (fun (innerAcc, ids) entry ->
                    let clubId = ClubId(nextId counters)

                    let rankPercentile =
                        countryData.Clubs
                        |> List.tryFindIndex (fun c -> c.Name = entry.Name)
                        |> Option.map (fun i -> float i / totalClubs)
                        |> Option.defaultValue 0.5

                    // 1 for the first club listed in its division, 0 for the last.
                    let stature =
                        match entries |> List.tryFindIndex (fun c -> c.Name = entry.Name), entries.Length with
                        | Some i, n when n > 1 -> 1.0 - float i / float (n - 1)
                        | _ -> 0.5

                    let club, players, staff =
                        ClubGen.create
                            clubId
                            entry
                            rankPercentile
                            stature
                            countryData
                            year
                            (fun () -> PlayerId(nextId counters))
                            (fun () -> StaffId(nextId counters))

                    { innerAcc with
                        Clubs = innerAcc.Clubs |> Map.add clubId club
                        Players = Map.foldBack Map.add players innerAcc.Players
                        Staff = Map.foldBack Map.add staff innerAcc.Staff },
                    ids @ [ clubId ])

            let roundDates =
                SeasonCalendar.leagueRoundDates
                    WorldEngineConfig.defaults
                    year
                    (FixtureGen.leagueRounds leagueClubIds.Length)

            let fixtures, nextMatchId =
                FixtureGen.forLeague compId leagueClubIds roundDates counters.NextId

            counters.NextId <- nextMatchId

            { acc with
                Clubs = accAfterClubs.Clubs
                Players = accAfterClubs.Players
                Staff = accAfterClubs.Staff
                Competitions =
                    accAfterClubs.Competitions
                    |> Map.add
                        compId
                        (emptyComp
                            compId
                            countryData.LeagueNames[levelIdx]
                            (NationalLeague(LeagueLevel levelIdx, countryData.LeagueRules[levelIdx]))
                            (Some countryData.Country.Code)
                            year
                            leagueClubIds
                            fixtures) })

    let private reputationOf (acc: WorldAcc) (clubId: ClubId) : int =
        acc.Clubs
        |> Map.tryFind clubId
        |> Option.map _.Reputation
        |> Option.defaultValue 0

    let private fixturesOf (acc: WorldAcc) : MatchFixture list =
        acc.Competitions
        |> Map.values
        |> Seq.collect (fun comp -> comp.Fixtures |> Map.values)
        |> List.ofSeq

    let private cupContext
        (config: WorldEngineConfig)
        (seed: uint64)
        (acc: WorldAcc)
        (compId: CompetitionId)
        (year: int)
        (midweek: DayOfWeek)
        (start: DateTime)
        : FixtureGen.CupContext =
        { Config = config
          Cup = compId
          Season = year
          Midweek = midweek
          ExecutionSeed = seed
          Today = start
          Reputation = reputationOf acc
          GroupSlot = (fun _ -> None)
          Busy = fixturesOf acc }

    let private generateNationalCups
        (year: int)
        (seed: uint64)
        (countryData: CountryData)
        (counters: Counters)
        (acc: WorldAcc)
        : WorldAcc =
        let leagueClubIds =
            acc.Competitions
            |> Map.toList
            |> List.collect (fun (_, comp) ->
                match comp.Type, comp.Country with
                | NationalLeague _, Some code when code = countryData.Country.Code -> comp.ClubIds
                | _ -> [])

        if leagueClubIds.IsEmpty then
            acc
        else
            (acc, countryData.Cups |> List.indexed)
            ||> List.fold (fun acc (cupIdx, cupFormat) ->
                let compId = CompetitionId(nextId counters)

                let cupName = countryData.CupNames[cupIdx]
                let config = WorldEngineConfig.defaults
                let start = DateTime(year, config.NationalCupStartMonth, config.NationalCupStartDay)

                let stage =
                    FixtureGen.forCupFormat
                        (cupContext config seed acc compId year config.CupMidweekDay start)
                        leagueClubIds
                        cupFormat
                        start
                        counters.NextId

                counters.NextId <- stage.NextMatchId

                let comp =
                    emptyComp
                        compId
                        cupName
                        (NationalCup(cupFormat, [ LeaguePosition(LeagueLevel 0, 1, leagueClubIds.Length) ]))
                        (Some countryData.Country.Code)
                        year
                        leagueClubIds
                        stage.Fixtures

                { acc with
                    Competitions =
                        acc.Competitions
                        |> Map.add
                            compId
                            { comp with
                                KnockoutTies = FixtureGen.toTieMap stage.Ties } })

    let private generateInternational
        (year: int)
        (seed: uint64)
        (name: string)
        (compType: CompetitionType)
        (allCountryData: CountryData list)
        (counters: Counters)
        (acc: WorldAcc)
        : WorldAcc =
        let compId = CompetitionId(nextId counters)

        let qualifyingClubIds, format =
            match compType with
            | InternationalCup(confOpt, fmt, slots) ->
                resolveSlots
                    slots
                    confOpt
                    allCountryData
                    (reputationOf acc)
                    acc.Competitions
                    (enteredIn acc.Competitions),
                fmt
            | _ -> [], StraightKnockout(SingleLeg ExtraTimeThenPenalties)

        // A single qualifier has nobody to play, as when a career's countries leave a super cup one finalist short.
        if qualifyingClubIds.Length < 2 then
            acc
        else
            let config = WorldEngineConfig.defaults
            let start = DateTime(year, config.ContinentalStartMonth, config.ContinentalStartDay)

            let stage =
                FixtureGen.forCupFormat
                    (cupContext config seed acc compId year config.ContinentalMidweekDay start)
                    qualifyingClubIds
                    format
                    start
                    counters.NextId

            counters.NextId <- stage.NextMatchId

            let comp = emptyComp compId name compType None year qualifyingClubIds stage.Fixtures

            { acc with
                Competitions =
                    acc.Competitions
                    |> Map.add
                        compId
                        { comp with
                            KnockoutTies = FixtureGen.toTieMap stage.Ties } }

    /// A competition that qualifies through another's finalists is generated after it, so its first season finds
    /// that competition's clubs. Otherwise the declared order is kept.
    let orderByQualification (competitions: (string * CompetitionType) list) : (string * CompetitionType) list =
        let names = competitions |> List.map fst |> Set.ofList

        let sources (competitionType: CompetitionType) =
            match competitionType with
            | InternationalCup(_, _, slots) ->
                slots
                |> List.choose (function
                    | CupWinner name
                    | CupRunnerUp name
                    | NotQualifiedFor name when Set.contains name names -> Some name
                    | _ -> None)
            | _ -> []

        let rec place (placed: (string * CompetitionType) list) (waiting: (string * CompetitionType) list) =
            match waiting with
            | [] -> List.rev placed
            | _ ->
                let ready, blocked =
                    waiting
                    |> List.partition (fun (name, competitionType) ->
                        sources competitionType
                        |> List.forall (fun source -> source = name || placed |> List.exists (fst >> (=) source)))

                // A cycle of references can never be ordered, so the rest keep their declared order.
                match ready with
                | [] -> List.rev placed @ blocked
                | _ -> place (List.rev ready @ placed) blocked

        place [] competitions

    let private createUserManager
        (staffId: StaffId)
        (managerName: string)
        (nationality: CountryCode)
        (clubId: ClubId)
        (year: int)
        : Staff =
        let attr = normalInt 10.0 3.0 1 20

        { Id = staffId
          Name = managerName
          Nationality = nationality
          Birthday = DateTime(year - normalInt 42.0 6.0 30 65, normalInt 6.0 3.0 1 12, normalInt 15.0 8.0 1 28)
          Role = HeadCoach
          Attributes =
            { Coaching =
                { Attacking = attr
                  Defending = attr
                  Fitness = attr
                  Goalkeeping = attr
                  Mental = attr
                  SetPieces = attr
                  Tactical = attr
                  Technical = attr
                  WorkingWithYoungsters = attr
                  PreferredFormation = None }
              Scouting =
                { NetworkReach = attr
                  DataAnalysis = attr
                  MarketKnowledge = attr }
              Medical =
                { Physiotherapy = attr
                  SportsScience = attr }
              Analysis =
                { PerformanceAnalysis = attr
                  RecruitmentAnalysis = attr } }
          Knowledge =
            { JudgingPlayerAbility = attr
              JudgingPlayerPotential = attr
              JudgingStaffAbility = attr
              Negotiating = attr
              TacticalKnowledge = attr }
          Mental =
            { Adaptability = attr
              Determination = attr
              LevelOfDiscipline = attr
              PeopleManagement = attr
              Motivating = attr }
          CurrentSkill = 100
          PotentialSkill = 200
          Badge = NationalB
          Reputation = normalInt 3000.0 800.0 500 6000
          Contract =
            Some
                { ClubId = clubId
                  Salary = 50_000m<eur>
                  ExpiryYear = year + 3 }
          Status = Active
          TrophiesWon = 0
          SeasonsManaged = 0
          Mind = ManagerMind.neutral }

    let private generationError code entityId message suggestedAction : ModError =
        { Diagnostics =
            [ { Code = code
                ModId = None
                Version = None
                RelativePath = None
                JsonPath = None
                EntityId = entityId
                Message = message
                SuggestedAction = suggestedAction } ] }

    let private validateCountries
        (countries: CountryData list)
        (primaryCountry: CountryCode)
        (secondaryCountries: CountryCode list)
        : Result<CountryData list, ModError> =
        let byCode =
            countries
            |> List.map (fun country -> country.Country.Code, country)
            |> Map.ofList

        let diagnostics = ResizeArray<ModDiagnostic>()

        let add code entityId message suggestedAction =
            diagnostics.Add(
                { Code = code
                  ModId = None
                  Version = None
                  RelativePath = None
                  JsonPath = None
                  EntityId = entityId
                  Message = message
                  SuggestedAction = suggestedAction }
            )

        let primary =
            match Map.tryFind primaryCountry byCode with
            | None ->
                add
                    "WORLD-COUNTRY-MISSING"
                    (Some primaryCountry)
                    ("The primary country '"
                     + primaryCountry
                     + "' is not present in the resolved dataset.")
                    "Choose a country materialized from ResolvedDataSet.SportsContent."

                None
            | Some country ->
                if
                    country.LeagueRules.IsEmpty
                    || country.LeagueNames.IsEmpty
                    || not (country.Clubs |> List.exists (fun club -> club.LeagueLevel = 0))
                then
                    add
                        "WORLD-COUNTRY-NO-FIRST-DIVISION"
                        (Some primaryCountry)
                        ("The primary country '" + primaryCountry + "' has no level-0 league with clubs.")
                        "Declare a level-0 league and at least one level-0 club."

                    None
                else
                    Some country

        let secondary =
            secondaryCountries
            |> List.distinct
            |> List.choose (fun code ->
                match Map.tryFind code byCode with
                | Some country -> Some country
                | None ->
                    add
                        "WORLD-SECONDARY-COUNTRY-MISSING"
                        (Some code)
                        ("The secondary country '" + code + "' is not present in the resolved dataset.")
                        "Remove the country or include its canonical country entity in SportsContent."

                    None)

        if diagnostics.Count > 0 then
            Error { Diagnostics = List.ofSeq diagnostics }
        else
            match primary with
            | Some primary -> Ok(primary :: secondary |> List.distinctBy (fun country -> country.Country.Code))
            | None ->
                Error(
                    generationError
                        "WORLD-COUNTRY-INVALID"
                        (Some primaryCountry)
                        "The primary country could not be materialized for generation."
                        "Repair the resolved country entity before starting a game."
                )

    let generateNewGame
        (resolved: ResolvedDataSet)
        (seed: uint64)
        (startDate: DateTime)
        (primaryCountry: CountryCode)
        (managerName: string)
        (secondaryCountries: CountryCode list)
        : Result<GameState, ModError> =
        match ResolvedWorldData.materialize resolved with
        | Error error -> Error error
        | Ok materialized ->
            match validateCountries materialized.Countries primaryCountry secondaryCountries with
            | Error error -> Error error
            | Ok allCountryData ->
                let year = startDate.Year

                let allCountries =
                    materialized.Countries
                    |> List.map (fun country -> country.Country.Code, country)
                    |> Map.ofList

                RNG.withSeed seed (fun () ->
                    let counters = { NextId = 1 }

                    let world =
                        (emptyWorld, allCountryData)
                        ||> List.fold (fun acc country -> generateLeagues year country counters acc)
                        |> fun world ->
                            (world, allCountryData)
                            ||> List.fold (fun acc country -> generateNationalCups year seed country counters acc)

                    let world =
                        (world, orderByQualification materialized.InternationalCompetitions)
                        ||> List.fold (fun acc (name, competitionType) ->
                            generateInternational year seed name competitionType allCountryData counters acc)

                    let userClubId =
                        world.Competitions
                        |> Map.toSeq
                        |> Seq.tryPick (fun (_, competition) ->
                            match competition.Type, competition.Country with
                            | NationalLeague(LeagueLevel 0, _), Some country when country = primaryCountry ->
                                competition.ClubIds |> List.tryHead
                            | _ -> None)

                    match userClubId with
                    | None ->
                        Error(
                            generationError
                                "WORLD-COUNTRY-NO-FIRST-DIVISION"
                                (Some primaryCountry)
                                ("No generated level-0 competition exists for '" + primaryCountry + "'.")
                                "Repair the primary country's level-0 league data before starting a game."
                        )
                    | Some userClubId ->
                        let userStaffId = StaffId counters.NextId

                        let userManager =
                            createUserManager userStaffId managerName primaryCountry userClubId year

                        let gs =
                            { CurrentDate = startDate
                              Season = year
                              TrainingWeeksApplied = 0
                              Rivalries = Map.empty
                              InternationalRecords = Map.empty
                              Situations = []
                              Manager = ManagerCharacter.newcomer
                              Chronicle = Chronicle.empty
                              ManagerMemories = Map.empty
                              Clubs =
                                Academy.hide WorldEngineConfig.defaults.Population seed world.Clubs
                                // Identity is read after the academies are hidden, since a strong academy shapes it.
                                |> FootballEngine.World.ClubPolicy.assignAll
                                    WorldEngineConfig.defaults.Identity
                                    allCountries
                                |> Academy.found seed
                                |> Map.map (fun _ club ->
                                    { club with
                                        ManagerSince = Some startDate })
                              Players = world.Players
                              Staff = world.Staff |> Map.add userStaffId userManager
                              Competitions = world.Competitions
                              Countries = allCountries
                              DataLock = resolved.DataLock
                              UserClubId = userClubId
                              UserStaffId = userStaffId
                              PrimaryCountry = primaryCountry
                              Inbox = []
                              Ids = IdCounters.initial
                              PendingNegotiations = Map.empty
                              Market = MarketState.empty
                              PlayerExperiences = Map.empty
                              TeamEmphasis = EmPossession
                              SeasonHistory = []
                              CareerHistory = []
                              News = []
                              PulseProcessed = Set.empty
                              PulseQueues = PulseQueues.empty
                              JobOffers = []
                              UserStudy = []
                              CallUpWord = Map.empty
                              FormerPlayers = Map.empty
                              ExecutionSeed = seed
                              MatchSeeds = Map.empty }

                        let config = WorldEngineConfig.defaults

                        // The national squads and their series are dated from the world's first season, and the
                        // roll rebuilds them after it.
                        let gs =
                            gs |> NationalTeamGen.ensureTeams config |> NationalTeamGen.regenerate config

                        // The pool is drawn last so that every club, staff member, contracted player and competition
                        // is generated from the same random stream as before the pool existed.
                        let gs = gs |> FreeAgentPoolGen.seed config.Market config.Population year

                        // Facilities follow standing, and deals are signed before the budgets that count on them.
                        let gs =
                            { gs with
                                Clubs =
                                    FootballEngine.World.ClubInfrastructure.assignAll
                                        config.Economy
                                        config.Stadium
                                        config.Infrastructure
                                        gs.Clubs }
                            |> YouthGen.foundCohorts config.Population config.Infrastructure
                            |> FootballEngine.World.Economy.signSponsors config.Economy config.Sponsor true gs.Season

                        // The first season's objectives come from the same expected finish as every later one.
                        gs
                        |> FootballEngine.World.Economy.setReserves config.Economy config.Identity
                        |> FootballEngine.World.Economy.resetBudgets
                            config.Economy
                            config.Infrastructure
                            config.Identity
                        |> FootballEngine.World.Phases.Reputation.setObjectives config.Board
                        |> Ok)
