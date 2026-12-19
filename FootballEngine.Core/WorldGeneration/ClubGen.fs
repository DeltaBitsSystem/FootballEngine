namespace FootballEngine.Generation

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.Domain.LineupOps
open FootballEngine.Stats

module ClubGen =

    // A matchday needs 11 starters and up to 12 substitutes; 30 covers injuries and rotation without paying for a bench
    // that never plays, since the wage bill scales with squad size.
    /// The squad template a club is generated to, one entry per player; youth intake reads it to find thin positions.
    let minimumSquad =
        [ GK, 3
          DC, 4
          DL, 2
          DR, 2
          WBL, 1
          WBR, 1
          DM, 2
          MC, 4
          ML, 1
          MR, 1
          AML, 2
          AMR, 2
          AMC, 2
          ST, 3 ]
        |> List.collect (fun (position, count) -> List.replicate count position)

    let private extraPositionWeights =
        [ 1.0, GK
          2.0, DC
          1.5, DL
          1.5, DR
          1.0, DM
          2.0, MC
          1.0, AML
          1.0, AMR
          1.0, AMC
          2.0, ST ]

    let private generateSquadPositions () =
        let extraCount = normalInt 1.5 1.0 0 3

        let extraPositions =
            List.init extraCount (fun _ -> pickWeighted extraPositionWeights)

        minimumSquad @ extraPositions

    let private reputationFor (entry: ClubEntry) (rankPercentile: float) =
        match entry.Reputation with
        | Some reputation -> reputation
        | None ->
            let mean = 9500.0 - rankPercentile * 8500.0
            let sigma = 300.0 + rankPercentile * 400.0

            betaInt 1.5 4.0 0 9999
            |> fun betaSample ->
                let blended = int mean * 85 / 100 + betaSample * 15 / 100
                Math.Clamp(blended + normalInt 0.0 sigma -600 600, 500, 9999)

    let private budgetForLevel (reputation: int) =
        function
        | 0 ->
            normalFloat 50_000_000.0 8_000_000.0 20_000_000.0 120_000_000.0
            |> fun baseBudget ->
                Math.Clamp(baseBudget * (0.7 + float reputation / 9999.0 * 0.6), 1_000_000.0, 200_000_000.0)
            |> decimal
            |> Money.ofDecimal
        | 1 ->
            normalFloat 15_000_000.0 3_000_000.0 5_000_000.0 35_000_000.0
            |> decimal
            |> Money.ofDecimal
        | _ ->
            normalFloat 3_000_000.0 800_000.0 500_000.0 8_000_000.0
            |> decimal
            |> Money.ofDecimal

    let private moraleForReputation (reputation: int) =
        let baseMorale = 45.0 + float reputation / 9999.0 * 30.0
        normalInt baseMorale 8.0 30 90

    /// A stateless uniform draw in [0, 1) for one club and one salt. Board personality is read from the club's own id
    /// rather than the generation stream, so adding it leaves every other generated value of a seeded world unchanged.
    let private clubUniform (clubId: ClubId) (salt: uint64) : float =
        let mutable z =
            uint64 (int clubId) * 0x9E3779B97F4A7C15UL
            + salt * 0xBF58476D1CE4E5B9UL
            + 0x94D049BB133111EBUL

        z <- (z ^^^ (z >>> 30)) * 0xBF58476D1CE4E5B9UL
        z <- (z ^^^ (z >>> 27)) * 0x94D049BB133111EBUL
        z <- z ^^^ (z >>> 31)
        float (z >>> 11) / 9007199254740992.0

    /// An approximately normal draw (Irwin-Hall of four uniforms, standardised) with the given mean and spread.
    let private clubNormal (clubId: ClubId) (salt: uint64) (mean: float) (sd: float) : int =
        let sum =
            [ 0UL .. 3UL ] |> List.sumBy (fun i -> clubUniform clubId (salt * 4UL + i))

        let standard = (sum - 2.0) / sqrt (1.0 / 3.0)
        Math.Clamp(int (Math.Round(mean + sd * standard, MidpointRounding.AwayFromZero)), 0, 100)

    /// Patience is centred on the scale whatever the club; ambition rises with reputation, so the big clubs have the
    /// demanding boards.
    let private boardFor (clubId: ClubId) (reputation: int) : BoardProfile =
        let board = WorldEngineConfig.defaults.Board
        let repShare = float reputation / 9999.0

        { Patience = clubNormal clubId 1UL board.PatienceMean board.PatienceSd
          Ambition = clubNormal clubId 2UL (board.AmbitionFloor + repShare * board.AmbitionSpan) board.AmbitionSd }

    let private boardObjectiveFor (leagueLevel: int) (reputation: int) =
        match leagueLevel, reputation with
        | 0, r when r >= 8000 -> LeagueObjective WinLeague
        | 0, r when r >= 6000 -> LeagueObjective TopFour
        | 0, r when r >= 4000 -> LeagueObjective TopHalf
        | 0, _ -> LeagueObjective MidTable
        | 1, r when r >= 7000 -> Promotion
        | 1, _ -> LeagueObjective MidTable
        | _, _ -> LeagueObjective Survival

    let create
        (clubId: ClubId)
        (entry: ClubEntry)
        (rankPercentile: float)
        (stature: float)
        (countryData: CountryData)
        (year: int)
        (nextPlayerId: unit -> PlayerId)
        (nextStaffId: unit -> StaffId)
        : Club * Map<PlayerId, Player> * Map<StaffId, Staff> =
        let reputation = reputationFor entry rankPercentile

        let authored =
            entry.Players
            |> List.map (fun authoredEntry ->
                PlayerGen.createAuthored (nextPlayerId ()) authoredEntry clubId countryData year)

        // Each authored player fills one generated slot of their position, so a mod squad never exceeds the usual size by much.
        let generatedPositions =
            entry.Players
            |> List.fold
                (fun remaining authoredEntry ->
                    match List.tryFindIndex ((=) authoredEntry.Position) remaining with
                    | Some index -> List.removeAt index remaining
                    | None -> remaining)
                (generateSquadPositions ())

        let players =
            authored
            @ (generatedPositions
               |> List.map (fun position ->
                   PlayerGen.create (nextPlayerId ()) position clubId countryData entry.LeagueLevel stature year))

        let staff =
            StaffGen.rolesForClub
            |> List.map (fun role ->
                StaffGen.create (nextStaffId ()) role clubId countryData entry.Identity entry.LeagueLevel year)

        // The squad first lines up the way its head coach believes in.
        let philosophy =
            staff
            |> List.tryFind (fun s -> s.Role = HeadCoach)
            |> Option.map _.Mind.Philosophy
            |> Option.defaultValue Philosophy.Possession

        let club =
            { Id = clubId
              Name = entry.Name
              Nationality = countryData.Country.Code
              Reputation = reputation
              Squad = players |> List.map _.Id
              StaffIds = staff |> List.map _.Id
              Finance = Finance.initial (budgetForLevel reputation entry.LeagueLevel)
              Morale = moraleForReputation reputation
              BoardObjective = boardObjectiveFor entry.LeagueLevel reputation
              CoordinationMemory = CoordinationMemory.defaultMemory
              ScoutingMemory = Map.empty
              Kit = entry.Kit
              BoardConfidence = WorldPulseConfig.defaults.InitialBoardConfidence
              FansMood = WorldPulseConfig.defaults.InitialFansMood
              RecentResults = []
              // WorldGen stamps the career start date; ClubGen has no calendar.
              ManagerSince = None
              Board = boardFor clubId reputation
              ObjectiveExpectedRank = 0
              Kind = Professional
              PendingPointsDeduction = 0
              LastAdministration = None
              AcademyQuality = 1.0
              AcademyRevealed = false
              TeamSheet = Some(autoLineup philosophy None players (bestFormation players))
              Identity = FootballEngine.World.ClubPolicy.neutral WorldEngineConfig.defaults.Identity entry.Identity
              Infrastructure = FootballEngine.World.ClubInfrastructure.none }


        let playerMap = players |> List.map (fun p -> p.Id, p) |> Map.ofList
        let staffMap = staff |> List.map (fun s -> s.Id, s) |> Map.ofList

        club, playerMap, staffMap
