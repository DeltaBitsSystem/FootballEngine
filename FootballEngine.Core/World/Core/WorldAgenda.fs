namespace FootballEngine.World

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.Generation

/// Dated events the calendar raises each day. Systems wake on these rather than on a count of days, so a week is a
/// Monday in every season, and a window or a league's first round is announced on its real date.
type AgendaEvent =
    | WeekStarts
    | MonthStarts
    | WindowOpens of WindowKind
    | DeadlineDay of WindowKind
    | WindowCloses of WindowKind
    | PreseasonStarts
    | LeagueKickoff of CompetitionId
    | LeagueFinale of CompetitionId
    /// The day before a league round, and the day after it.
    | RoundEve of CompetitionId
    | RoundAfter of CompetitionId
    /// A quiet week's midweek: the table is read against the round still ahead.
    | TableWatchDay of CompetitionId
    /// A quiet week's build-up: the club's next opponent is previewed before its own round's eve.
    | OpponentFocusDay of CompetitionId
    /// The first day of an international window: national squads are called up before the day's matches.
    | InternationalCallUp
    /// The day after an international window's last day: squads are released and the window's caps are counted.
    | InternationalRelease

module WorldAgenda =

    let private onMonthDay (month: int, day: int) (date: DateTime) = date.Month = month && date.Day = day

    let private windowEvents (market: MarketConfig) (day: DateTime) : AgendaEvent list =
        let windowOn kind (opens: int * int) (closes: int * int) =
            [ if onMonthDay opens day then
                  yield WindowOpens kind
              if onMonthDay closes day then
                  yield DeadlineDay kind
              // The day after the last day: a window that has shut is summarised once, on the first day it is shut.
              if onMonthDay closes (day.AddDays -1.0) then
                  yield WindowCloses kind ]

        windowOn
            WindowKind.Summer
            (market.SummerOpenMonth, market.SummerOpenDay)
            (market.SummerCloseMonth, market.SummerCloseDay)
        @ windowOn
            WindowKind.Winter
            (market.WinterOpenMonth, market.WinterOpenDay)
            (market.WinterCloseMonth, market.WinterCloseDay)

    // A league's dates are read every day but change only when its fixture map does; a matchday replaces the map of
    // the leagues that played, and every other league keeps its cached dates.
    let private fixtureDays =
        System.Runtime.CompilerServices.ConditionalWeakTable<Map<MatchId, MatchFixture>, Lazy<Set<DateTime>>>()

    let private daysOf (comp: Competition) : Set<DateTime> =
        fixtureDays
            .GetValue(
                comp.Fixtures,
                fun fixtures -> lazy (fixtures.Values |> Seq.map (fun f -> f.ScheduledDate.Date) |> Set.ofSeq)
            )
            .Value

    // Only the current season's leagues count: a finished season's fixtures can never fall on a day of this one.
    // Round days are the distinct fixture dates of a league's season; the eve and the aftermath are the days either side.
    let private roundDays (gs: GameState) : (CompetitionId * Set<DateTime>) list =
        gs.Competitions
        |> Map.toList
        |> List.choose (fun (id, comp) ->
            match comp.Type with
            | NationalLeague _ when comp.Season = gs.Season && not comp.Fixtures.IsEmpty -> Some(id, daysOf comp)
            | _ -> None)

    let private leagueSpans (gs: GameState) : (CompetitionId * DateTime * DateTime) list =
        roundDays gs
        |> List.map (fun (id, days) -> id, Set.minElement days, Set.maxElement days)

    /// The first day of the season, which the roll sets as the current date. The roll lands on this day, so the
    /// season is announced on the first day played after it: the previous state still sits on or before this date.
    let seasonStartOf (config: WorldEngineConfig) (season: int) : DateTime =
        DateTime(season, config.SeasonStartMonth, config.SeasonStartDay)

    /// Every event that falls on `date`, in a fixed order. `gs` is the state before that day is played, so its
    /// `CurrentDate` is the day before `date`; the preseason is the first day after the roll.
    let eventsOn (config: WorldEngineConfig) (gs: GameState) (date: DateTime) : AgendaEvent list =
        let day = date.Date
        let seasonStart = seasonStartOf config gs.Season

        [ if day.DayOfWeek = DayOfWeek.Monday then
              yield WeekStarts
          if day.Day = 1 then
              yield MonthStarts
          yield! windowEvents config.Market day
          if day > seasonStart && gs.CurrentDate.Date <= seasonStart then
              yield PreseasonStarts
          for id, first, last in leagueSpans gs do
              if first = day then
                  yield LeagueKickoff id

              if last = day then
                  yield LeagueFinale id
          for id, days in roundDays gs do
              if days.Contains(day.AddDays 1.0) then
                  yield RoundEve id

              if days.Contains(day.AddDays -1.0) then
                  yield RoundAfter id

              // A round within a day of either date already gets its eve or aftermath, so the quiet check keeps these to weeks without one.
              let quiet =
                  not (
                      days.Contains(day.AddDays -1.0)
                      || days.Contains(day)
                      || days.Contains(day.AddDays 1.0)
                  )

              if quiet && days.Contains(day.AddDays(float config.Agenda.TableWatchDaysBefore)) then
                  yield TableWatchDay id

              if quiet && days.Contains(day.AddDays(float config.Agenda.OpponentFocusDaysBefore)) then
                  yield OpponentFocusDay id
          for first, last in SeasonCalendar.internationalWindows config gs.Season do
              if first = day then
                  yield InternationalCallUp

              if last.AddDays 1.0 = day then
                  yield InternationalRelease ]

    let contains (event: AgendaEvent) (events: AgendaEvent list) : bool = List.contains event events
