namespace FootballEngine.World

open System

module WorldClockOps =

    /// The clock holds no date: the calendar is the game state's `CurrentDate`, and the day's events come from the agenda.
    let init () : WorldClock =
        { Revision = 0UL
          ScheduledWork = []
          ConsumedWork = Set.empty
          PhaseHistory = []
          MatchExecutions = Map.empty }

    /// Closes a day: the phase trace is per day, so it is cleared once the day's last phase has run.
    let endDay (clock: WorldClock) : WorldClock = { clock with PhaseHistory = [] }

    let scheduleWork (work: ScheduledWork) (clock: WorldClock) : WorldClock =
        { clock with
            ScheduledWork =
                work :: clock.ScheduledWork
                |> List.sortBy (fun w -> w.EffectiveDate, w.Phase, w.Id) }

    let dueWork (date: DateTime) (phase: WorldPhaseTag) (clock: WorldClock) =
        clock.ScheduledWork
        |> List.filter (fun w ->
            w.EffectiveDate.Date <= date.Date
            && w.Phase = phase
            && not (Set.contains w.Id clock.ConsumedWork))
        |> List.sortBy (fun w -> w.EffectiveDate, w.Phase, w.Id)

    let consumeWork (work: ScheduledWork list) (clock: WorldClock) =
        { clock with
            ConsumedWork = work |> List.map _.Id |> Set.ofList |> Set.union clock.ConsumedWork }

    let appendTrace (trace: WorldPhaseTrace) (clock: WorldClock) =
        { clock with
            PhaseHistory = clock.PhaseHistory @ [ trace ] }
