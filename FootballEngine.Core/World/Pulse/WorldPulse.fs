namespace FootballEngine.World.Pulse

open System
open FootballEngine.Domain
open FootballEngine.World

module WorldPulse =

    /// The pulse runs on the day's agenda: weekly stories come with WeekStarts and the calendar's own stories with their dates.
    let runWithAgenda (detectors: PulseDetector list) (ctx: WorldContext) (gs: GameState) : GameState =
        let config = ctx.Pulse
        let engine = ctx.Engine
        let today = ctx.DayEvents
        let date = ctx.Day
        let weekly = WorldAgenda.contains WeekStarts today
        // The ledger runs first so streak detectors read the result of the very match they report.
        let gs = ResultsLedger.apply config date gs
        let fresh = MatchFacts.newlyPlayed date gs
        // Pressure shares the ledger's fresh set, so a fixture moves confidence exactly once.
        let gs, contractNews = Pressure.endContract engine config date gs
        let gs, pressureNews = Pressure.apply engine config date fresh gs
        let gs = Pressure.contractDoubt engine config date gs

        // Sackings of today feed the rivalry heat; the mood of today's derby was already set by the heat before it.
        let sacked =
            pressureNews
            |> List.choose (fun (kind, _, _, _, _) ->
                match kind with
                | NewsKind.ManagerSacked(club, _, _) -> Some club
                | _ -> None)

        let gs, rivalryNews = Rivalries.apply engine.Rivalry date fresh sacked gs

        let gs, crisisNews = Pressure.financialCrisis engine.Economy date gs
        // Right after pressure so a manager dismissed today already has offers to read tonight.
        let gs = JobMarket.refresh engine.Character config weekly date gs

        // Situations read the day's debuts before PlayerStories drains the appearance queue.
        let gs, situationNews = Situations.apply engine config today date gs
        // So do the memories the day leaves, and they read what a sold player wanted before the market settles his mood.
        let gs = PeopleMemories.daily engine today date gs
        let memoryNews = MemoryStories.detect engine.Memory fresh date gs

        // The user's project reads the day's matches before the desk publishes, so a moment and its news agree.
        let gs = ProjectStories.daily engine config fresh gs
        // What the day says of the manager himself, once his project has written its moments.
        let gs = CharacterStories.daily engine config today fresh date gs

        let gs, milestoneNews = PlayerStories.milestones config date gs
        let gs, injuryNews = PlayerStories.injuryReturns config date gs
        // Transfers settle before the weekly pass so a player who just moved is not judged on his old club.
        let gs, marketNews = MarketStories.apply engine config date gs

        let gs, weeklyNews =
            if weekly then
                PlayerStories.weekly config date gs
            else
                gs, []

        let agendaNews = AgendaStories.detect engine today date gs

        let candidates =
            memoryNews
            @ contractNews
            @ pressureNews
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

    /// The full pulse for the day of `ctx`.
    let run (ctx: WorldContext) (gs: GameState) : GameState =
        runWithAgenda (MatchStories.detectors ctx.Engine ctx.Pulse) ctx gs
