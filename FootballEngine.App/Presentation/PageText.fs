namespace FootballEngine.Pages

open FootballEngine
open FootballEngine.AppTypes
open FootballEngine.Domain

/// The page rules that are not drawing: which items a page lists and the text of a row.
/// Kept apart from the views so tests check them without a window.
module News =

    let visible (filter: NewsFilter) (items: NewsItem list) : NewsItem list =
        match filter with
        | NewsEverything -> items
        | NewsMyClub -> items |> List.filter (fun item -> item.Scope = NewsScope.UserClub)
        | NewsMyLeague -> items |> List.filter (fun item -> item.Scope = NewsScope.UserLeague)
        | NewsWorld -> items |> List.filter (fun item -> item.Scope = NewsScope.World)

    /// Newest day first, then the most important item of a day first, so the feed reads like a front page.
    let byDay (items: NewsItem list) : (System.DateTime * NewsItem list) list =
        items
        |> List.groupBy (fun item -> item.Date.Date)
        |> List.sortByDescending fst
        |> List.map (fun (day, dayItems) ->
            day, dayItems |> List.sortByDescending (fun item -> item.Importance, item.Id))

    /// Best items of the latest day across every scope; Home shows them as the day's headlines.
    let topItems (count: int) (items: NewsItem list) : NewsItem list =
        match items with
        | [] -> []
        | _ ->
            let latestDay = items |> List.map (fun item -> item.Date.Date) |> List.max

            items
            |> List.filter (fun item -> item.Date.Date = latestDay)
            |> List.sortByDescending (fun item -> item.Importance, item.Id)
            |> List.truncate count

module Jobs =

    let private clubName (gs: GameState) (clubId: ClubId) =
        gs.Clubs |> Map.tryFind clubId |> Option.map _.Name |> Option.defaultValue ""

    let careerLine (gs: GameState) (event: ManagerCareerEvent) : System.DateTime * string =
        let resolve key club =
            Localization.resolve key [ "club", clubName gs club ]

        match event with
        | ManagerCareerEvent.ManagerHired(date, club) -> date, resolve TranslationKey.CareerHiredEvent club
        | ManagerCareerEvent.ManagerDismissed(date, club, _) -> date, resolve TranslationKey.CareerDismissedEvent club
        | ManagerCareerEvent.ManagerResigned(date, club) -> date, resolve TranslationKey.CareerResignedEvent club
        | ManagerCareerEvent.ManagerContractEnded(date, club) ->
            date, resolve TranslationKey.CareerContractEndedEvent club
        | ManagerCareerEvent.ObjectiveReviewed(date, club, met, _) ->
            date,
            resolve
                (if met then
                     TranslationKey.CareerObjectiveMet
                 else
                     TranslationKey.CareerObjectiveMissed)
                club

module Board =

    /// Thresholds come from the same config the simulation uses, so the gauge never disagrees with the sacking logic.
    /// Colours are theme hex strings, so views map them with their palette.
    let zoneFor (pulse: WorldPulseConfig) (ultimatum: int) (confidence: int) =
        if confidence < ultimatum then
            TranslationKey.BoardZoneUltimatum, Theme.Danger
        elif confidence < pulse.BoardWarningThreshold then
            TranslationKey.BoardZoneWarning, Theme.Warning
        else
            TranslationKey.BoardZoneSafe, Theme.Success

    let confidenceZone (pulse: WorldPulseConfig) (confidence: int) =
        zoneFor pulse pulse.UltimatumThreshold confidence

    let fansBand (pulse: WorldPulseConfig) (mood: int) =
        if mood < pulse.FansFuriousBelow then
            TranslationKey.FansBandFurious, Theme.Danger
        elif mood < pulse.FansRestlessBelow then
            TranslationKey.FansBandRestless, Theme.Warning
        elif mood >= pulse.FansEuphoricFrom then
            TranslationKey.FansBandEuphoric, Theme.Accent
        else
            TranslationKey.FansBandContent, Theme.Success
