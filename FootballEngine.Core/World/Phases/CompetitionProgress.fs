namespace FootballEngine.World.Phases

open FootballEngine

open System
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World.Pulse

/// Moves cups forward one day at a time: a tie is decided once its legs are played, and a decided round opens the next.
module CompetitionProgress =

    let private isCup (comp: Competition) =
        match comp.Type with
        | NationalCup _
        | InternationalCup _
        | NationsCup _ -> true
        | NationalLeague _
        | NationalTeamSeries _ -> false

    let private formatOf (comp: Competition) : CupFormat option =
        match comp.Type with
        | NationalCup(format, _)
        | InternationalCup(_, format, _)
        | NationsCup format -> Some format
        | NationalLeague _
        | NationalTeamSeries _ -> None

    let private midweekOf (config: WorldEngineConfig) (comp: Competition) : DayOfWeek =
        match comp.Type with
        | InternationalCup _
        | NationsCup _ -> config.ContinentalMidweekDay
        | _ -> config.CupMidweekDay

    let private reputationOf (gs: GameState) (club: ClubId) : int =
        gs.Clubs |> Map.tryFind club |> Option.map _.Reputation |> Option.defaultValue 0

    let private groupFixtures (comp: Competition) : MatchFixture list =
        comp.Fixtures
        |> Map.values
        |> Seq.filter (fun fixture ->
            match fixture.Round with
            | Some(GroupStage _) -> true
            | _ -> false)
        |> List.ofSeq

    let private groupIndices (comp: Competition) : int list =
        groupFixtures comp
        |> List.choose (fun fixture ->
            match fixture.Round with
            | Some(GroupStage group) -> Some group
            | _ -> None)
        |> List.distinct
        |> List.sort

    let private groupMembers (comp: Competition) (group: int) : ClubId list =
        groupFixtures comp
        |> List.filter (fun fixture -> fixture.Round = Some(GroupStage group))
        |> List.collect (fun fixture -> [ fixture.HomeClubId; fixture.AwayClubId ])
        |> List.distinct

    let private goalsOf (fixture: MatchFixture) : int * int =
        defaultArg fixture.HomeScore 0, defaultArg fixture.AwayScore 0

    let private groupStageDecided (comp: Competition) : bool =
        let fixtures = groupFixtures comp
        not fixtures.IsEmpty && fixtures |> List.forall (fun fixture -> fixture.Played)

    // Built from the group's played matches rather than the competition's running table, so the table is the same
    // however the results arrived. The configured group points and tiebreakers then rank it.
    let private groupStandings (comp: Competition) (rules: GroupRules) (group: int) : Map<ClubId, LeagueStanding> =
        let empty club =
            { ClubId = club
              Played = 0
              Won = 0
              Drawn = 0
              Lost = 0
              GoalsFor = 0
              GoalsAgainst = 0
              Points = 0 }

        let credit (club: ClubId) (goalsFor: int) (goalsAgainst: int) (table: Map<ClubId, LeagueStanding>) =
            let standing =
                table |> Map.tryFind club |> Option.defaultWith (fun () -> empty club)

            let won = goalsFor > goalsAgainst
            let drawn = goalsFor = goalsAgainst

            let points =
                if won then rules.PointsForWin
                elif drawn then rules.PointsForDraw
                else 0

            table
            |> Map.add
                club
                { standing with
                    Played = standing.Played + 1
                    Won = standing.Won + (if won then 1 else 0)
                    Drawn = standing.Drawn + (if drawn then 1 else 0)
                    Lost = standing.Lost + (if goalsFor < goalsAgainst then 1 else 0)
                    GoalsFor = standing.GoalsFor + goalsFor
                    GoalsAgainst = standing.GoalsAgainst + goalsAgainst
                    Points = standing.Points + points }

        groupFixtures comp
        |> List.filter (fun fixture -> fixture.Played && fixture.Round = Some(GroupStage group))
        |> List.fold
            (fun (table: Map<ClubId, LeagueStanding>) fixture ->
                let home, away = goalsOf fixture

                table
                |> credit fixture.HomeClubId home away
                |> credit fixture.AwayClubId away home)
            Map.empty

    let private groupQualifiers (comp: Competition) (rules: GroupRules) : (ClubId * (int * int)) list =
        groupIndices comp
        |> List.collect (fun group ->
            let standings = groupStandings comp rules group

            Competition.rankedStandings
                { comp with
                    ClubIds = groupMembers comp group
                    Standings = standings }
            |> List.map fst
            |> List.truncate rules.QualifyPerGroup
            |> List.indexed
            |> List.map (fun (index, club) -> club, (group, index + 1)))

    let private knockoutEntrants (comp: Competition) (format: CupFormat) : ClubId list =
        match format with
        | GroupThenKnockout(rules, _) when not (groupFixtures comp).IsEmpty ->
            groupQualifiers comp rules |> List.map fst
        | _ -> comp.ClubIds

    let private shootoutGoals (fixture: MatchFixture) (side: FootballEngine.Core.Match.ClubSide) : int =
        fixture.Events
        |> List.sumBy (fun ev ->
            match ev.Data with
            | EventData.ShootoutGoal scored when scored = side -> 1
            | _ -> 0)

    // A level finish with no shootout to read is a coin toss seeded by the fixture, so a replay settles it the same way.
    let private levelWinner (gs: GameState) (fixture: MatchFixture) : ClubId =
        let home = shootoutGoals fixture FootballEngine.Core.Match.ClubSide.Home
        let away = shootoutGoals fixture FootballEngine.Core.Match.ClubSide.Away

        if home > away then
            fixture.HomeClubId
        elif away > home then
            fixture.AwayClubId
        else
            let seed =
                PulseRandom.seedFor gs.ExecutionSeed fixture.ScheduledDate "cup-tiebreak" (int fixture.Id)

            if PulseRandom.roll seed < 0.5 then
                fixture.HomeClubId
            else
                fixture.AwayClubId

    /// Decides a tie whose legs are all played; None while a leg is still to be played.
    let private decideTie
        (gs: GameState)
        (resolution: TieResolution)
        (fixtures: Map<MatchId, MatchFixture>)
        (tie: KnockoutTie)
        : KnockoutTie option =
        let played (id: MatchId option) =
            id
            |> Option.bind (fun matchId -> Map.tryFind matchId fixtures)
            |> Option.filter (fun fixture -> fixture.Played)

        match played tie.Leg1FixtureId, tie.Leg2FixtureId with
        | None, _ -> None
        | Some first, None ->
            let home, away = goalsOf first

            let winner =
                if home > away then tie.HomeClubId
                elif away > home then tie.AwayClubId
                else levelWinner gs first

            Some
                { tie with
                    AggregateScore = Some(home, away)
                    WinnerId = Some winner }
        | Some first, Some secondId ->
            match played (Some secondId) with
            | None -> None
            | Some second ->
                let homeFirst, awayFirst = goalsOf first
                let homeSecond, awaySecond = goalsOf second

                // The second leg is played with the sides reversed, so its away goals are the tie's home goals away.
                let homeTotal = homeFirst + awaySecond
                let awayTotal = awayFirst + homeSecond

                let winner =
                    if homeTotal > awayTotal then
                        tie.HomeClubId
                    elif awayTotal > homeTotal then
                        tie.AwayClubId
                    else
                        match resolution with
                        | AwayGoals when awaySecond <> awayFirst ->
                            if awaySecond > awayFirst then
                                tie.HomeClubId
                            else
                                tie.AwayClubId
                        | _ -> levelWinner gs second

                Some
                    { tie with
                        AggregateScore = Some(homeTotal, awayTotal)
                        WinnerId = Some winner }

    let private nextMatchId (gs: GameState) : int =
        gs.Competitions
        |> Map.values
        |> Seq.collect (fun comp -> comp.Fixtures |> Map.keys |> Seq.map int)
        |> Seq.fold max 0
        |> fun highest -> highest + 1

    let private nextTieId (comp: Competition) : int =
        comp.KnockoutTies.Keys |> Seq.fold max 0 |> (fun highest -> highest + 1)

    let private lastDate (comp: Competition) : DateTime option =
        if comp.Fixtures.IsEmpty then
            None
        else
            comp.Fixtures |> Map.values |> Seq.map _.ScheduledDate |> Seq.max |> Some

    // Rounds shrink through the bracket, so the smallest round count is the round in play.
    let private teamsIn (round: Round) : int =
        match round with
        | KnockoutRound teams -> teams
        | Final -> 2
        | GroupStage _
        | ThirdPlace -> Int32.MaxValue

    let private advanceCup
        (config: WorldEngineConfig)
        (date: DateTime)
        (gs: GameState)
        (comp: Competition)
        : GameState =
        match formatOf comp with
        | None -> gs
        | Some format ->
            let resolution =
                match FixtureGen.legsOf format with
                | SingleLeg resolution
                | TwoLegs resolution -> resolution

            let settled =
                comp.KnockoutTies
                |> Map.map (fun _ tie ->
                    if tie.WinnerId.IsSome then
                        tie
                    else
                        decideTie gs resolution comp.Fixtures tie |> Option.defaultValue tie)

            let comp = { comp with KnockoutTies = settled }
            let ties = settled.Values |> List.ofSeq

            // Busy days are gathered only when a round opens; checking every day for a round should cost nothing.
            let ctx: FixtureGen.CupContext =
                { Config = config
                  Cup = comp.Id
                  Season = comp.Season
                  Midweek = midweekOf config comp
                  ExecutionSeed = gs.ExecutionSeed
                  Today = date
                  Reputation = reputationOf gs
                  GroupSlot = fun _ -> None
                  Busy = [] }

            // A round opens either when the group stage is decided or when the round in play is fully decided.
            let opening: (ClubId list * (ClubId -> (int * int) option)) option =
                if ties.IsEmpty then
                    match format with
                    | GroupThenKnockout(rules, _) when groupStageDecided comp ->
                        let qualifiers = groupQualifiers comp rules
                        let slots = Map.ofList qualifiers
                        Some(List.map fst qualifiers, (fun club -> Map.tryFind club slots))
                    | _ -> None
                else
                    let size = ties |> List.map (fun tie -> teamsIn tie.Round) |> List.min
                    let roundTies = ties |> List.filter (fun tie -> teamsIn tie.Round = size)

                    if roundTies |> List.forall (fun tie -> tie.WinnerId.IsSome) then
                        let winners = roundTies |> List.sortBy _.TieId |> List.choose _.WinnerId
                        let firstEntrants = knockoutEntrants comp format

                        // Byes wait out the preliminary round and join the first round proper, which is the only one that has them.
                        let byes =
                            if size = firstEntrants.Length then
                                FixtureGen.byesOf ctx firstEntrants
                            else
                                []

                        Some(winners @ byes, (fun _ -> None))
                    else
                        None

            match opening with
            | Some(entrants, slots) when entrants.Length >= 2 ->
                let seasonEnd =
                    DateTime(comp.Season + 1, config.SeasonStartMonth, config.SeasonStartDay)

                let lastDay = seasonEnd.AddDays -1.0
                let roundsLeft = max 1 (int (Math.Ceiling(Math.Log2(float entrants.Length))))

                let legsPerRound =
                    match FixtureGen.legsOf format with
                    | TwoLegs _ -> 2
                    | SingleLeg _ -> 1

                let daysRemaining = max 1 (int (lastDay - date.Date).TotalDays)
                let neededPerRound = max 2 (legsPerRound * 4)

                let maxGapForSeason =
                    max 2 ((daysRemaining - (roundsLeft - 1) * neededPerRound) / max 1 roundsLeft)

                let effectiveGap = min config.CupRoundGapDays maxGapForSeason

                let minLead =
                    if daysRemaining <= roundsLeft * neededPerRound then
                        2.0
                    else
                        3.0

                let earliest =
                    match lastDate comp with
                    | Some last -> max (last.AddDays(float effectiveGap)) (date.AddDays minLead)
                    | None -> date.AddDays minLead

                // Cap earliest so remaining rounds (e.g. semi-final + final) fit before season end without clashing on 30 June.
                let latestStartForRound = lastDay.AddDays(-float((roundsLeft - 1) * neededPerRound))
                let earliest = min earliest (max (date.AddDays 1.0) latestStartForRound)

                let busy =
                    gs.Competitions
                    |> Map.values
                    |> Seq.collect (fun other -> other.Fixtures |> Map.values)
                    |> List.ofSeq

                // When late in the season, collapse a two-leg tie to a single leg if two legs cannot leave room for remaining rounds.
                let roundLegs =
                    match FixtureGen.legsOf format with
                    | TwoLegs resolution when daysRemaining < roundsLeft * 7 -> SingleLeg resolution
                    | other -> other

                let stage =
                    FixtureGen.knockoutRound
                        { ctx with
                            GroupSlot = slots
                            Busy = busy }
                        roundLegs
                        entrants
                        earliest
                        (nextMatchId gs)
                        (nextTieId comp)

                let withFixtures =
                    stage.Fixtures
                    |> List.fold
                        (fun (fixtures: Map<MatchId, MatchFixture>) fixture -> Map.add fixture.Id fixture fixtures)
                        comp.Fixtures

                let withTies =
                    stage.Ties
                    |> List.fold (fun (ties: Map<int, KnockoutTie>) tie -> Map.add tie.TieId tie ties) settled

                { gs with
                    Competitions =
                        gs.Competitions
                        |> Map.add
                            comp.Id
                            { comp with
                                Fixtures = withFixtures
                                KnockoutTies = withTies } }
            | _ ->
                { gs with
                    Competitions = gs.Competitions |> Map.add comp.Id comp }

    /// Runs once a day after the day's matches. Cups of the current season settle their decided ties and open their next
    /// round; every other part of the state passes through unchanged.
    let advance (config: WorldEngineConfig) (date: DateTime) (gs: GameState) : GameState =
        gs.Competitions
        |> Map.toList
        |> List.filter (fun (_, comp) -> comp.Season = gs.Season && isCup comp)
        |> List.fold
            (fun state (id, _) ->
                match state.Competitions |> Map.tryFind id with
                | Some cup -> advanceCup config date state cup
                | None -> state)
            gs
