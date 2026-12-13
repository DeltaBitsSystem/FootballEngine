namespace FootballEngine.Core.Tests.Infrastructure

open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.World

/// World systems read their rules from a WorldContext, as the scheduler hands them one each day. A test builds the
/// same context from a balance, so it exercises the rules a career would use rather than a copy of them.
module WorldTestContext =

    let balance = BalanceConfig.defaultConfig

    /// A balance whose world rules are `engine`, everything else the defaults.
    let balanceWithEngine (engine: WorldEngineConfig) : BalanceConfig =
        { balance with
            World = { balance.World with Engine = engine } }

    /// The context of the day `gs` is on, with `today` as its agenda.
    let on (today: AgendaEvent list) (gs: GameState) : WorldContext = WorldContext.create balance today gs

    /// The context of the day `gs` is on, with no agenda.
    let at (gs: GameState) : WorldContext = WorldContext.create balance [] gs

    /// The context of `gs` under `engine` instead of the default world rules.
    let withEngine (engine: WorldEngineConfig) (gs: GameState) : WorldContext =
        WorldContext.create (balanceWithEngine engine) [] gs

    /// The context of `gs` under the default world rules with `market` as the transfer market's rules.
    let withMarket (market: MarketConfig) (gs: GameState) : WorldContext =
        withEngine
            { balance.World.Engine with
                Market = market }
            gs

    /// The context of `gs` under `balance`.
    let ofBalance (balance: BalanceConfig) (gs: GameState) : WorldContext = WorldContext.create balance [] gs

    /// The context of the day `gs` is on, with the agenda the scheduler would compute for that day.
    let onAgendaDay (gs: GameState) : WorldContext =
        WorldContext.create balance (WorldAgenda.eventsOn balance.World.Engine gs gs.CurrentDate) gs

    /// The context of `date` for `gs` under `pulse` as the story rules, with `today` as its agenda.
    let pulseDay (pulse: WorldPulseConfig) (today: AgendaEvent list) (date: System.DateTime) (gs: GameState) =
        let rules =
            { balance with
                World = { balance.World with Pulse = pulse } }

        { WorldContext.create rules today gs with
            Day = date }

/// The pulse run the way the scheduler runs it, for a test that names the story rules and the day.
module PulseRun =

    open FootballEngine.World.Pulse

    /// `detectors` alone, with no agenda.
    let runWith (detectors: PulseDetector list) (pulse: WorldPulseConfig) (date: System.DateTime) (gs: GameState) =
        WorldPulse.runWithAgenda detectors (WorldTestContext.pulseDay pulse [] date gs) gs

    /// The full pulse on a day that does or does not start a week.
    let runOn (weekly: bool) (pulse: WorldPulseConfig) (date: System.DateTime) (gs: GameState) =
        let today = if weekly then [ WeekStarts ] else []
        WorldPulse.run (WorldTestContext.pulseDay pulse today date gs) gs

    /// The full pulse on a day with no agenda.
    let run (pulse: WorldPulseConfig) (date: System.DateTime) (gs: GameState) = runOn false pulse date gs
