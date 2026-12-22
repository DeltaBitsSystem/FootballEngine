namespace FootballEngine.World

open System
open FootballEngine
open FootballEngine.Domain

/// A club's facilities and what they do: the academy raises the potential of the intake, the training centre the
/// chance that a player grows, and the scouting network how far the club sees and how well it reads what it sees.
/// Levels are bought one at a time from the season's infrastructure budget, in the order the club's model prefers.
module ClubInfrastructure =

    /// No facilities at all: a national squad, and a club before generation reads its standing.
    let none: Infrastructure =
        { Academy = 0
          Training = 0
          Scouting = 0 }

    /// Every facility at the neutral level: a club whose facilities neither help nor hurt.
    let neutral (config: InfrastructureConfig) : Infrastructure =
        { Academy = config.NeutralLevel
          Training = config.NeutralLevel
          Scouting = config.NeutralLevel }

    let private level (config: InfrastructureConfig) (value: int) = Math.Clamp(value, 0, config.MaxLevel)

    /// The levels a generated club starts with: one per ReputationPerLevel of reputation, the same for all three.
    let starting (config: InfrastructureConfig) (club: Club) : Infrastructure =
        let l = level config (club.Reputation / config.ReputationPerLevel)

        { Academy = l
          Training = l
          Scouting = l }

    /// Seats a generated club's ground starts with; every seat after that is built and paid for.
    let private startingSeats (economy: EconomyConfig) (stadium: StadiumConfig) (club: Club) =
        stadium.StartingShare
        * (float economy.SupportBase + economy.SupportPerReputation * float club.Reputation)
        |> int

    /// Gives every club its ground and every professional club its starting levels; national teams own no facilities.
    let assignAll
        (economy: EconomyConfig)
        (stadium: StadiumConfig)
        (config: InfrastructureConfig)
        (clubs: Map<ClubId, Club>)
        : Map<ClubId, Club> =
        clubs
        |> Map.map (fun _ club ->
            let club =
                { club with
                    Stadium = Stadium.forCapacity (int club.Id) (startingSeats economy stadium club) }

            match club.Kind with
            | ClubKind.Professional ->
                { club with
                    Infrastructure = starting config club }
            | ClubKind.NationalTeam _ -> club)

    let private aboveNeutral (config: InfrastructureConfig) (value: int) = float (value - config.NeutralLevel)

    /// The factor on a player's chance to grow at `club`.
    let trainingFactor (config: InfrastructureConfig) (club: Club) : float =
        1.0
        + config.TrainingGrowthPerLevel * aboveNeutral config club.Infrastructure.Training

    /// The factor on the potential of `club`'s academy intake, on top of the hidden academy quality.
    let academyFactor (config: InfrastructureConfig) (club: Club) : float =
        1.0
        + config.AcademyPotentialPerLevel
          * aboveNeutral config club.Infrastructure.Academy

    /// The skill points by which `club`'s scouts may misread a player.
    let scoutingError (config: InfrastructureConfig) (club: Club) : int =
        max
            0
            (config.ScoutingBaseError
             - config.ScoutingErrorPerLevel * club.Infrastructure.Scouting)

    /// Whether `club`'s scouts watch the football of `country`: its own country always, its confederation from the
    /// regional level, the world from the global level.
    let watches
        (config: InfrastructureConfig)
        (countries: Map<CountryCode, CountryData>)
        (club: Club)
        (country: CountryCode)
        : bool =
        let scouting = club.Infrastructure.Scouting

        if country = club.Nationality || scouting >= config.ScoutingGlobalLevel then
            true
        elif scouting >= config.ScoutingRegionalLevel then
            match countries |> Map.tryFind club.Nationality, countries |> Map.tryFind country with
            | Some home, Some other -> home.Country.Confederation = other.Country.Confederation
            | _ -> false
        else
            false

    /// A stateless uniform draw in [0, 1) for one club, one player and one season (SplitMix64): a club misreads a
    /// player the same way all season, and reads him afresh the next. It draws from no game stream.
    let private draw (clubId: ClubId) (playerId: PlayerId) (season: int) : float =
        let mutable z =
            uint64 (int clubId) * 0x9E3779B97F4A7C15UL
            + uint64 (int playerId) * 0xBF58476D1CE4E5B9UL
            + uint64 season * 0x94D049BB133111EBUL

        z <- (z ^^^ (z >>> 30)) * 0xBF58476D1CE4E5B9UL
        z <- (z ^^^ (z >>> 27)) * 0x94D049BB133111EBUL
        z <- z ^^^ (z >>> 31)
        float (z >>> 11) / 9007199254740992.0

    /// The skill `club`'s scouts read for `player` this season: the truth misread by up to the club's error.
    let perceivedSkill (config: InfrastructureConfig) (club: Club) (season: int) (player: Player) : int =
        let error = scoutingError config club

        if error = 0 then
            player.CurrentSkill
        else
            let offset =
                int (Math.Round((2.0 * draw club.Id player.Id season - 1.0) * float error))

            max 1 (player.CurrentSkill + offset)

    let private named (facility: Facility) (infrastructure: Infrastructure) =
        match facility with
        | Facility.Academy -> infrastructure.Academy
        | Facility.Training -> infrastructure.Training
        | Facility.Scouting -> infrastructure.Scouting

    let private raised (facility: Facility) (infrastructure: Infrastructure) =
        match facility with
        | Facility.Academy ->
            { infrastructure with
                Academy = infrastructure.Academy + 1 }
        | Facility.Training ->
            { infrastructure with
                Training = infrastructure.Training + 1 }
        | Facility.Scouting ->
            { infrastructure with
                Scouting = infrastructure.Scouting + 1 }

    /// The order in which a club's model builds: a developer its academy, a title chaser its training centre, a value
    /// hunter its scouting network; a balanced club its weakest facility first.
    let preference (club: Club) : Facility list =
        match club.Identity.Model with
        | YouthDeveloper
        | LocalCore -> [ Facility.Academy; Facility.Training; Facility.Scouting ]
        | WinNow -> [ Facility.Training; Facility.Scouting; Facility.Academy ]
        | SmartValue -> [ Facility.Scouting; Facility.Training; Facility.Academy ]
        | Balanced ->
            [ Facility.Academy; Facility.Training; Facility.Scouting ]
            |> List.sortBy (fun f -> named f club.Infrastructure)

    /// Building the next level of `facility` costs its level number times LevelCost.
    let costOf (config: InfrastructureConfig) (facility: Facility) (club: Club) : Money =
        config.LevelCost * decimal (named facility club.Infrastructure + 1)

    /// A club builds at most one level a month: the first facility in its order below the top level whose cost fits
    /// both what the budget set aside and the cash above the board's reserve. The cost is posted to the ledger.
    let build (config: InfrastructureConfig) (date: DateTime) (club: Club) : Club =
        let finance = club.Finance

        let affordable (cost: Money) =
            finance.InfrastructureBudget >= cost
            && finance.Cash - cost >= finance.BoardPolicy.MinimumCashReserve

        let choice =
            preference club
            |> List.tryFind (fun facility ->
                named facility club.Infrastructure < config.MaxLevel
                && affordable (costOf config facility club))

        match choice with
        | None -> club
        | Some facility ->
            let cost = costOf config facility club
            let next = named facility club.Infrastructure + 1

            let opId =
                $"facility:{int club.Id}:{(string facility).ToLowerInvariant()}:{next}:{date:yyyyMMdd}"

            match
                Finance.recordExpense
                    date
                    opId
                    (LedgerCause.Construction(facility, next))
                    LedgerItem.Infrastructure
                    cost
                    (Some LedgerParty.Contractors)
                    finance
            with
            | Ok paid ->
                { club with
                    Infrastructure = raised facility club.Infrastructure
                    Finance =
                        { paid with
                            InfrastructureBudget = paid.InfrastructureBudget - cost
                            Events = FacilityBuilt(facility, next, opId) :: paid.Events } }
            | Error _ -> club

    /// The weekly upkeep of all of `club`'s levels.
    let weeklyUpkeep (config: InfrastructureConfig) (club: Club) : Money =
        let i = club.Infrastructure
        config.UpkeepPerLevelPerWeek * decimal (i.Academy + i.Training + i.Scouting)
