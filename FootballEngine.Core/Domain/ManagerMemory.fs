namespace FootballEngine.Domain

open System
open FootballEngine

/// Something the user's manager did to a player that the player does not forget at once.
[<RequireQualifiedAccess>]
type ManagerMemoryKind =
    | PromiseKept
    | PromiseBroken
    | GaveDebut
    | RenewedInDoubt
    | SoldAgainstWill
    | LetGoForFree
    | ReleasedYoung
    | RefusedLeave
    | GrantedLeave
    | TrophyTogether
    | PromotionTogether
    | LeftOut
    | BlockedMove
    | AllowedMove
    | GoodFarewell
    | DeniedFarewell
    | StoodByHim
    | TurnedOnHim
    | HelpedSettle
    | SecondChance
    | FirstCallUp
    | MissedTournament

/// One memory a player keeps of the user's manager. It belongs to the person: it follows him from club to club.
type ManagerMemory =
    {
        Date: DateTime
        /// The club the manager ran when it happened.
        Club: ClubId
        Kind: ManagerMemoryKind
        /// Trust it was worth on the day, positive for a favour and negative for an offence.
        Weight: int
    }

/// The arithmetic of trust: pure, bounded and fading. What each act weighs and how it fades is the config's.
module ManagerMemory =

    let private daysPerYear = 365.25

    let weightOf (config: ManagerMemoryConfig) (kind: ManagerMemoryKind) : int =
        match kind with
        | ManagerMemoryKind.PromiseKept -> config.PromiseKept
        | ManagerMemoryKind.PromiseBroken -> config.PromiseBroken
        | ManagerMemoryKind.GaveDebut -> config.GaveDebut
        | ManagerMemoryKind.RenewedInDoubt -> config.RenewedInDoubt
        | ManagerMemoryKind.SoldAgainstWill -> config.SoldAgainstWill
        | ManagerMemoryKind.LetGoForFree -> config.LetGoForFree
        | ManagerMemoryKind.ReleasedYoung -> config.ReleasedYoung
        | ManagerMemoryKind.RefusedLeave -> config.RefusedLeave
        | ManagerMemoryKind.GrantedLeave -> config.GrantedLeave
        | ManagerMemoryKind.TrophyTogether -> config.TrophyTogether
        | ManagerMemoryKind.PromotionTogether -> config.PromotionTogether
        | ManagerMemoryKind.LeftOut -> config.LeftOut
        | ManagerMemoryKind.BlockedMove -> config.BlockedMove
        | ManagerMemoryKind.AllowedMove -> config.AllowedMove
        | ManagerMemoryKind.GoodFarewell -> config.GoodFarewell
        | ManagerMemoryKind.DeniedFarewell -> config.DeniedFarewell
        | ManagerMemoryKind.StoodByHim -> config.StoodByHim
        | ManagerMemoryKind.TurnedOnHim -> config.TurnedOnHim
        | ManagerMemoryKind.HelpedSettle -> config.HelpedSettle
        | ManagerMemoryKind.SecondChance -> config.SecondChance
        | ManagerMemoryKind.FirstCallUp -> config.FirstCallUp
        | ManagerMemoryKind.MissedTournament -> config.MissedTournament

    /// What a memory is still worth on `date`: its weight halved once per half life, bad ones over the longer one.
    let strength (config: ManagerMemoryConfig) (date: DateTime) (memory: ManagerMemory) : float =
        let years = max 0.0 ((date.Date - memory.Date.Date).TotalDays / daysPerYear)

        let halfLife =
            if memory.Weight < 0 then
                config.BadHalfLifeYears
            else
                config.GoodHalfLifeYears

        float memory.Weight * Math.Pow(0.5, years / halfLife)

    /// Trust on -100..100: the memories as they weigh today, added up. Nobody remembered is trusted at zero.
    let trust (config: ManagerMemoryConfig) (memories: ManagerMemory list) (date: DateTime) : int =
        memories
        |> List.sumBy (strength config date)
        |> fun total -> int (Math.Round(total, MidpointRounding.AwayFromZero))
        |> max -100
        |> min 100

    /// Adds a memory, newest first. Over the cap the faintest one goes, the older of two equally faint.
    let add (config: ManagerMemoryConfig) (memory: ManagerMemory) (memories: ManagerMemory list) : ManagerMemory list =
        let all = memory :: memories

        if all.Length <= config.MaxPerPerson then
            all
        else
            let faintest =
                all
                |> List.indexed
                |> List.minBy (fun (index, m) -> abs (strength config memory.Date m), -index)
                |> fst

            all |> List.removeAt faintest

    /// The memories that still count on `date`.
    let fade (config: ManagerMemoryConfig) (date: DateTime) (memories: ManagerMemory list) : ManagerMemory list =
        memories
        |> List.filter (fun m -> abs (strength config date m) >= config.FadedBelow)

    /// The memory that weighs most today on the side trust leans to: the reason behind the feeling.
    let deepest (config: ManagerMemoryConfig) (date: DateTime) (memories: ManagerMemory list) : ManagerMemory option =
        let leaning = trust config memories date

        memories
        |> List.filter (fun m -> sign m.Weight = sign leaning)
        |> function
            | [] -> None
            | side -> side |> List.maxBy (fun m -> abs (strength config date m)) |> Some
