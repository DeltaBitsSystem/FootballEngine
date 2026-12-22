namespace FootballEngine.Domain

open FootballEngine

type PlayerExperience =
    {
        TotalMatchesPlayed: int
        /// Minutes on the pitch over the career: a substitute's appearance counts what he played, not a whole match.
        MinutesPlayed: int
        GoalsScored: int
        AssistsGiven: int
        HighPressureMatches: int
        RivalRecord: Map<ClubId, {| Wins: int; Losses: int; Draws: int |}>
    }

module PlayerExperience =
    let empty =
        { TotalMatchesPlayed = 0
          MinutesPlayed = 0
          GoalsScored = 0
          AssistsGiven = 0
          HighPressureMatches = 0
          RivalRecord = Map.empty }

    let recordMatch
        (minutes: int)
        (scored: int)
        (assisted: int)
        (wasHighPressure: bool)
        (vsClub: ClubId)
        (won: bool)
        (drew: bool)
        (exp: PlayerExperience)
        : PlayerExperience =
        let existing =
            exp.RivalRecord
            |> Map.tryFind vsClub
            |> Option.defaultValue {| Wins = 0; Losses = 0; Draws = 0 |}

        let updatedRival =
            if won then
                {| existing with
                    Wins = existing.Wins + 1 |}
            elif drew then
                {| existing with
                    Draws = existing.Draws + 1 |}
            else
                {| existing with
                    Losses = existing.Losses + 1 |}

        { exp with
            TotalMatchesPlayed = exp.TotalMatchesPlayed + 1
            MinutesPlayed = exp.MinutesPlayed + minutes
            GoalsScored = exp.GoalsScored + scored
            AssistsGiven = exp.AssistsGiven + assisted
            HighPressureMatches = exp.HighPressureMatches + (if wasHighPressure then 1 else 0)
            RivalRecord = exp.RivalRecord |> Map.add vsClub updatedRival }
