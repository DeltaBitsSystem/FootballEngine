namespace FootballEngine.Generation

open System
open FootballEngine.Domain

/// Places league rounds on calendar days inside the league window, so a league of any size fits its season.
module SeasonCalendar =

    // Month and day pairs belong to the season's calendar year when they fall after the season start, else to the next.
    /// A month and day read against a season: months from the season start on belong to its year, the rest to the next.
    let dateOn (config: WorldEngineConfig) (season: int) (month: int) (day: int) =
        let year =
            if month < config.SeasonStartMonth then
                season + 1
            else
                season

        DateTime(year, month, day)

    // Saturdays carry most of a league; midweek days take the surplus rounds of a large one, in this order.
    let private weekdayPriority =
        [ DayOfWeek.Saturday
          DayOfWeek.Wednesday
          DayOfWeek.Monday
          DayOfWeek.Friday
          DayOfWeek.Sunday
          DayOfWeek.Tuesday
          DayOfWeek.Thursday ]

    // Even spacing rather than the first days of the class: midweek rounds then sit between weekends, not bunched.
    let private spreadEvenly (needed: int) (days: DateTime list) : DateTime list =
        let available = Array.ofList days
        [ for i in 0 .. needed - 1 -> available[i * available.Length / needed] ]

    /// Last day of the league window of a season; cup rounds are dated against the same window.
    let leagueWindowEnd (config: WorldEngineConfig) (season: int) : DateTime =
        dateOn config season config.LeagueEndMonth config.LeagueEndDay

    /// The first and last day of each international window of a season, in calendar order.
    let internationalWindows (config: WorldEngineConfig) (season: int) : (DateTime * DateTime) list =
        config.NationalTeams.Windows
        |> List.map (fun window ->
            dateOn config season window.FromMonth window.FromDay, dateOn config season window.ToMonth window.ToDay)
        |> List.sortBy fst

    /// The first window that is not over on `date`, the next season's when this one has none left.
    let nextInternationalWindow
        (config: WorldEngineConfig)
        (season: int)
        (date: DateTime)
        : (DateTime * DateTime) option =
        internationalWindows config season @ internationalWindows config (season + 1)
        |> List.tryFind (fun (_, last) -> last.Date >= date.Date)

    /// The days national squads are called up for: each window's start plus the configured match offsets.
    let internationalMatchDays (config: WorldEngineConfig) (season: int) : DateTime list =
        internationalWindows config season
        |> List.collect (fun (start, _) ->
            config.NationalTeams.MatchDayOffsets
            |> List.map (fun offset -> start.AddDays(float offset)))

    /// True on any day a national window covers. Club fixtures never fall inside one: the squads are away.
    let isInternationalDay (config: WorldEngineConfig) (season: int) (day: DateTime) : bool =
        internationalWindows config season
        |> List.exists (fun (start, finish) -> day >= start && day <= finish)

    /// Round k of a league is played on the k-th returned date. Dates are strictly increasing and never fall in the
    /// winter break. If the window cannot hold every round, all its days are used and the calendar continues day by
    /// day after the window; configuration validation and club counts should keep that from happening.
    let leagueRoundDates (config: WorldEngineConfig) (season: int) (rounds: int) : DateTime list =
        if rounds <= 0 then
            []
        else
            let windowStart = dateOn config season config.LeagueStartMonth config.LeagueStartDay

            let windowEnd = dateOn config season config.LeagueEndMonth config.LeagueEndDay

            let breakStart =
                dateOn config season config.WinterBreakStartMonth config.WinterBreakStartDay

            let breakEnd =
                dateOn config season config.WinterBreakEndMonth config.WinterBreakEndDay

            // Club rounds keep out of the national windows, so a called-up player never misses a club fixture.
            let inBreak (day: DateTime) =
                (day >= breakStart && day <= breakEnd) || isInternationalDay config season day

            let windowDays =
                Seq.unfold
                    (fun (day: DateTime) -> if day > windowEnd then None else Some(day, day.AddDays 1.0))
                    windowStart
                |> Seq.filter (fun day -> not (inBreak day))
                |> List.ofSeq

            // Whole weekday classes are taken while they fit; the class that crosses the target is thinned.
            let rec pick (remaining: int) (classes: DateTime list list) (acc: DateTime list) =
                match classes with
                | [] -> acc
                | days :: rest ->
                    if days.Length >= remaining then
                        acc @ spreadEvenly remaining days
                    else
                        pick (remaining - days.Length) rest (acc @ days)

            let classes =
                weekdayPriority
                |> List.map (fun weekday -> windowDays |> List.filter (fun day -> day.DayOfWeek = weekday))

            let picked = pick rounds classes []

            let overflow =
                let missing = rounds - picked.Length

                if missing <= 0 then
                    []
                else
                    Seq.unfold (fun (day: DateTime) -> Some(day, day.AddDays 1.0)) (windowEnd.AddDays 1.0)
                    |> Seq.filter (fun day -> not (inBreak day))
                    |> Seq.truncate missing
                    |> List.ofSeq

            picked @ overflow |> List.sort
