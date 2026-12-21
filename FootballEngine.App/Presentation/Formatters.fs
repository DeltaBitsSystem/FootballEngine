namespace FootballEngine

open FootballEngine

open System
open FootballEngine.Domain

module Formatters =

    // Single currency symbol app-wide: Home/Squad/Transfers mixed € and $.
    let money (amount: Money) : string =
        let v = Money.toDecimal amount

        if v >= 1_000_000m then $"€{v / 1_000_000m:F1}M"
        elif v >= 1_000m then $"€{v / 1_000m:F0}K"
        else $"€{v:F0}"

    let salary (v: Money) : string =
        Localization.resolveVariant "salary" "{money}/sem" "{money}/wk" [ "money", money v ]

    let age (currentDate: DateTime) (p: Player) : int = Player.age currentDate p

    /// An age as a profile line reads it: "26 años", "26y".
    let years (value: int) : string =
        Localization.resolveVariant "years" "{n} años" "{n}y" [ "n", string value ]

    let ability (value: int) : string =
        Localization.resolveVariant "ability" "Niv {n}" "CA {n}" [ "n", string value ]

    let potential (value: int) : string =
        Localization.resolveVariant "potential" "Pot {n}" "PA {n}" [ "n", string value ]

    let foot (value: PreferredFoot) : string =
        match value with
        | PreferredFoot.Left -> Localization.resolve TranslationKey.ModEditorFootLeft []
        | PreferredFoot.Right -> Localization.resolve TranslationKey.ModEditorFootRight []
        | PreferredFoot.Both -> Localization.resolve TranslationKey.ModEditorFootBoth []

    let pct (v: int) : string = $"{v}%%"

    /// A count with thousands grouped the way the active language writes them: 12.500 or 12,500.
    let thousands (value: int) : string =
        let separator = if Localization.active () = Locale.Es then "." else ","
        value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture).Replace(",", separator)

    let relativeDate (date: DateTime) (currentDate: DateTime) : string =
        let daysAgo = int (currentDate - date).TotalDays

        if daysAgo = 0 then
            Localization.resolveVariant "today" "Hoy" "Today" []
        elif daysAgo = 1 then
            Localization.resolveVariant "yesterday" "Ayer" "Yesterday" []
        elif daysAgo < 7 then
            Localization.resolveVariant "daysAgo" "Hace {n} días" "{n} days ago" [ "n", string daysAgo ]
        else
            date.ToString("dd MMM yyyy", Localization.culture ())

    let shortDate (date: DateTime) : string =
        date.ToString("dd MMM", Localization.culture ())

    let fullDate (date: DateTime) : string =
        date.ToString("dd MMM yyyy", Localization.culture ())

    /// A fixture's day: "sáb 15 ago", "Sat 15 Aug".
    let dayDate (date: DateTime) : string =
        date.ToString("ddd dd MMM", Localization.culture ())

    let mult (v: float) : string =
        if v >= 1.0 then $"+{v:F2}x" else $"{v:F2}x"

    let clubName (gs: GameState) (clubId: ClubId) =
        gs.Clubs |> Map.tryFind clubId |> Option.map _.Name |> Option.defaultValue "—"

    let clubNameCheck = clubName

    let clubDisplayName (gs: GameState) (clubId: ClubId) =
        gs.Clubs |> Map.tryFind clubId |> Option.map _.Name |> Option.defaultValue "—"

    let positionLine (position: Position) =
        match position with
        | GK -> 0
        | DR
        | DC
        | DL
        | WBR
        | WBL -> 1
        | DM
        | MR
        | MC
        | ML -> 2
        | AMR
        | AMC
        | AML
        | ST -> 3

    let formationLabel (formation: Formation) =
        let es = Localization.active () = Locale.Es

        match formation with
        | F442 -> "4-4-2"
        | F442Diamond -> if es then "4-4-2 Diamante" else "4-4-2 Diamond"
        | F433 -> "4-3-3"
        | F433Flat -> if es then "4-3-3 Plano" else "4-3-3 Flat"
        | F451 -> "4-5-1"
        | F4141 -> "4-1-4-1"
        | F4231 -> "4-2-3-1"
        | F4312 -> "4-3-1-2"
        | F4321 -> "4-3-2-1"
        | F352 -> "3-5-2"
        | F343 -> "3-4-3"
        | F3421 -> "3-4-2-1"
        | F532 -> "5-3-2"
        | F541 -> "5-4-1"
        | F523 -> "5-2-3"
