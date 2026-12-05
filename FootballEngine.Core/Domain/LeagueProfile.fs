namespace FootballEngine.Domain

/// How often sides fielded a philosophy in a competition and what it earned them there.
type PhilosophyRecord =
    {
        Philosophy: Philosophy
        /// Sides that took the field with it; a match between two of its coaches counts twice.
        Fielded: int
        Points: int
    }

/// What a competition plays, read from the plans its sides fielded in the matches already played. A country's
/// culture says which coaches it produces; this says what actually happened, so the two can disagree.
type LeagueProfile =
    {
        Matches: int
        /// Most fielded first.
        Philosophies: PhilosophyRecord list
        /// Mean dial of every fielded side, 0 to TacticalInstructions.MaxLevel.
        Pressing: float
        DefensiveLine: float
        Directness: float
        Tempo: float
        Width: float
        /// Share of fielded sides, 0 to 1.
        ManMarking: float
        FreeMovement: float
    }

module LeagueProfile =

    /// None until a played match recorded both plans: a profile of nothing would read as a league of neutral dials.
    let ofFixtures (pointsForWin: int) (pointsForDraw: int) (fixtures: MatchFixture seq) : LeagueProfile option =
        let sides =
            [ for fixture in fixtures do
                  match fixture.Played, fixture.Plans, fixture.HomeScore, fixture.AwayScore with
                  | true, Some plans, Some home, Some away ->
                      let points own other =
                          if own > other then pointsForWin
                          elif own = other then pointsForDraw
                          else 0

                      yield plans.Home, points home away
                      yield plans.Away, points away home
                  | _ -> () ]

        if sides.IsEmpty then
            None
        else
            let mean dial =
                sides |> List.averageBy (fun (plan, _) -> float (dial plan.Instructions))

            let share chosen =
                float (sides |> List.filter (fun (plan, _) -> chosen plan.Instructions) |> List.length)
                / float sides.Length

            Some
                { Matches = sides.Length / 2
                  Philosophies =
                    sides
                    |> List.groupBy (fun (plan, _) -> plan.Philosophy)
                    |> List.map (fun (philosophy, entries) ->
                        { Philosophy = philosophy
                          Fielded = entries.Length
                          Points = entries |> List.sumBy snd })
                    |> List.sortByDescending (fun record -> record.Fielded, record.Points)
                  Pressing = mean _.PressingIntensity
                  DefensiveLine = mean _.DefensiveLine
                  Directness = mean _.Directness
                  Tempo = mean _.Tempo
                  Width = mean _.Width
                  ManMarking = share (fun i -> i.Marking = Marking.ManToMan)
                  FreeMovement = share (fun i -> i.Movement = Movement.Free) }

    /// A league scores points by its own rules; any other competition by the usual three and one.
    let ofCompetition (competition: Competition) : LeagueProfile option =
        let win, draw =
            match competition.Type with
            | NationalLeague(_, rules) -> rules.PointsForWin, rules.PointsForDraw
            | _ -> 3, 1

        ofFixtures win draw competition.Fixtures.Values

    /// Points per match a philosophy earned where it was fielded.
    let pointsPerMatch (record: PhilosophyRecord) =
        if record.Fielded = 0 then
            0.0
        else
            float record.Points / float record.Fielded

    /// Every national league with a profile, highest first by the trait asked for: "the league that presses most".
    let rank (by: LeagueProfile -> float) (gs: GameState) : (Competition * LeagueProfile) list =
        gs.Competitions
        |> Map.toList
        |> List.choose (fun (_, competition) ->
            match competition.Type with
            | NationalLeague _ -> ofCompetition competition |> Option.map (fun profile -> competition, profile)
            | _ -> None)
        |> List.sortByDescending (snd >> by)
