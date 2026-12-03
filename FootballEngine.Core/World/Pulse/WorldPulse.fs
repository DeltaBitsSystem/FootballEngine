namespace FootballEngine.World.Pulse

open System
open FootballEngine.Domain
open FootballEngine.World

module WorldPulse =

    /// The pulse runs on the day's agenda: weekly stories come with WeekStarts and the calendar's own stories with their dates.
    let runWithAgenda
        (detectors: PulseDetector list)
        (today: AgendaEvent list)
        (config: WorldPulseConfig)
        (date: DateTime)
        (gs: GameState)
        : GameState =
        let weekly = WorldAgenda.contains WeekStarts today
        // The ledger runs first so streak detectors read the result of the very match they report.
        let gs = ResultsLedger.apply config date gs
        let fresh = MatchFacts.newlyPlayed date gs
        // Pressure shares the ledger's fresh set, so a fixture moves confidence exactly once.
        let gs, pressureNews = Pressure.apply config date fresh gs

        // Sackings of today feed the rivalry heat; the mood of today's derby was already set by the heat before it.
        let sacked =
            pressureNews
            |> List.choose (fun (kind, _, _, _, _) ->
                match kind with
                | NewsKind.ManagerSacked(club, _, _) -> Some club
                | _ -> None)

        let gs, rivalryNews =
            Rivalries.apply WorldEngineConfig.defaultWorldEngine.Rivalry date fresh sacked gs

        let gs, crisisNews =
            Pressure.financialCrisis WorldEngineConfig.defaultWorldEngine.Economy date gs
        // Right after pressure so a manager dismissed today already has offers to read tonight.
        let gs = JobMarket.refresh config weekly date gs

        // Situations read the day's debuts before PlayerStories drains the appearance queue.
        let gs, situationNews =
            Situations.apply WorldEngineConfig.defaultWorldEngine.Situations config today fresh date gs

        let gs, milestoneNews = PlayerStories.milestones config date gs
        let gs, injuryNews = PlayerStories.injuryReturns config date gs
        // Transfers settle before the weekly pass so a player who just moved is not judged on his old club.
        let gs, marketNews = MarketStories.apply config date gs

        let gs, weeklyNews =
            if weekly then
                PlayerStories.weekly config date gs
            else
                gs, []

        let agendaNews =
            AgendaStories.detect WorldEngineConfig.defaultWorldEngine today date gs

        let candidates =
            pressureNews
            @ rivalryNews
            @ crisisNews
            // Detectors only read the day's state and draw from seeds of their own, so they run in parallel; the
            // results are joined in detector order, the order a sequential pass gave.
            @ (detectors
               |> Array.ofList
               |> Array.Parallel.map (fun detect -> detect gs date)
               |> List.concat)
            @ situationNews
            @ milestoneNews
            @ injuryNews
            @ marketNews
            @ weeklyNews
            @ agendaNews

        NewsDesk.publish config date candidates gs |> MatchFacts.markProcessed fresh

    let runWith (detectors: PulseDetector list) (config: WorldPulseConfig) (date: DateTime) (gs: GameState) =
        runWithAgenda detectors [] config date gs

    /// The full pulse for a day whose agenda is `today`.
    let runOnAgenda (today: AgendaEvent list) (config: WorldPulseConfig) (date: DateTime) (gs: GameState) : GameState =
        runWithAgenda (MatchStories.detectors config) today config date gs

    let runOn (weekly: bool) (config: WorldPulseConfig) (date: DateTime) (gs: GameState) : GameState =
        let today = if weekly then [ WeekStarts ] else []
        runOnAgenda today config date gs

    let run (config: WorldPulseConfig) (date: DateTime) (gs: GameState) : GameState = runOn false config date gs
