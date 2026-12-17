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

    let salary (v: Money) : string = $"{money v}/wk"

    let age (currentDate: DateTime) (p: Player) : int = Player.age currentDate p

    let pct (v: int) : string = $"{v}%%"

    let relativeDate (date: DateTime) (currentDate: DateTime) : string =
        let daysAgo = int (currentDate - date).TotalDays

        if daysAgo = 0 then "Today"
        elif daysAgo = 1 then "Yesterday"
        elif daysAgo < 7 then $"{daysAgo} days ago"
        else date.ToString("dd MMM yyyy")

    let shortDate (date: DateTime) : string = date.ToString("dd MMM")
    let fullDate (date: DateTime) : string = date.ToString("dd MMM yyyy")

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
        match formation with
        | F442 -> "4-4-2"
        | F442Diamond -> "4-4-2 Diamante"
        | F433 -> "4-3-3"
        | F433Flat -> "4-3-3 Plano"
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
