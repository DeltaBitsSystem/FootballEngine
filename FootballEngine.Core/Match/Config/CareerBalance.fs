namespace FootballEngine.Core.Match

open FootballEngine.Settings

/// The rules one career is played with: the engine's, moved by the difficulty the career chose.
module CareerBalance =

    let private withDifficulty boardLeniency studyRate counterMaxSteps (config: BalanceConfig) : BalanceConfig =
        { config with
            RivalManager =
                { config.RivalManager with
                    StudyRate = studyRate
                    CounterMaxSteps = counterMaxSteps }
            World =
                { config.World with
                    Engine =
                        { config.World.Engine with
                            Board =
                                { config.World.Engine.Board with
                                    UserLeniency = boardLeniency } } } }

    let private standard = BalanceConfig.defaultConfig

    // Ten more points of room is about one and a half defeats, and rivals need twice as many matches to read a recipe.
    let private relaxed = standard |> withDifficulty 10 0.15 1.5

    // Rivals read a winning recipe in one or two matches; the ultimatum comes one defeat sooner but still after the
    // board's warning, which stays where it was.
    let private demanding = standard |> withDifficulty -8 0.5 3.5

    let forDifficulty (difficulty: Difficulty) : BalanceConfig =
        match difficulty with
        | Difficulty.Relaxed -> relaxed
        | Difficulty.Standard -> standard
        | Difficulty.Demanding -> demanding

    /// None is a world without a career of the user's, such as the calibration tools run.
    let forSave (settings: SaveSettings option) : BalanceConfig =
        match settings with
        | Some settings -> forDifficulty settings.Difficulty
        | None -> standard
