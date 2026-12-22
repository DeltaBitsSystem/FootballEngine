namespace FootballEngine.Domain

open System
open FootballEngine

[<RequireQualifiedAccess>]
type StadiumRefusal =
    | WorksUnderWay
    | NotOnOffer
    /// Cash missing once the board's reserve is kept.
    | ShortOf of Money
    | Embargoed

/// Building on a club's ground: what is on offer, paying for it, and opening it on its day.
module StadiumWorks =

    let offers (config: StadiumConfig) (club: Club) : StadiumQuote list =
        Stadium.extensions config club.Stadium @ Stadium.newGrounds config club.Stadium

    /// Whether the club can start this work today.
    let check (club: Club) (quote: StadiumQuote) : Result<unit, StadiumRefusal> =
        let finance = club.Finance
        let missing = quote.Cost + finance.BoardPolicy.MinimumCashReserve - finance.Cash

        if club.StadiumProject.IsSome then
            Error StadiumRefusal.WorksUnderWay
        elif finance.Control = FinancialControl.Embargo then
            Error StadiumRefusal.Embargoed
        elif missing > Money.zero then
            Error(StadiumRefusal.ShortOf missing)
        else
            Ok()

    let private start (date: DateTime) (club: Club) (quote: StadiumQuote) : Result<Club, StadiumRefusal> =
        check club quote
        |> Result.bind (fun () ->
            Finance.recordExpense
                date
                $"stadium:{int club.Id}:{date:yyyyMMdd}"
                (LedgerCause.StadiumWorks quote.Work)
                LedgerItem.Infrastructure
                quote.Cost
                (Some LedgerParty.Contractors)
                club.Finance
            |> Result.mapError (fun _ -> StadiumRefusal.NotOnOffer))
        |> Result.map (fun finance ->
            { club with
                Finance = finance
                StadiumProject =
                    Some
                        { Work = quote.Work
                          Result = quote.Result
                          Cost = quote.Cost
                          Started = date
                          Opens = date.AddDays(float quote.Days) } })

    /// Pays for the work in full and starts it. Only what the club is offered today can be ordered.
    let commission (config: StadiumConfig) (date: DateTime) (work: StadiumWork) (club: Club) =
        match offers config club |> List.tryFind (fun quote -> quote.Work = work) with
        | None -> Error StadiumRefusal.NotOnOffer
        | Some quote -> start date club quote

    /// Hands over the works whose day has come; None when nothing opens.
    let openOn (date: DateTime) (club: Club) : Club option =
        match club.StadiumProject with
        | Some project when project.Opens <= date ->
            Some
                { club with
                    Stadium = project.Result
                    StadiumProject = None }
        | _ -> None

    /// A computer-run club whose ordinary crowd no longer fits buys the cheapest seats it can afford.
    let buildForCrowd (config: StadiumConfig) (crowd: float) (date: DateTime) (club: Club) : Club =
        let seats = float (Stadium.capacity club.Stadium)
        let finance = club.Finance

        let spare =
            (finance.Cash - finance.BoardPolicy.MinimumCashReserve)
            * decimal config.CashShare

        if club.StadiumProject.IsSome || crowd < seats * config.CrowdedShare then
            club
        else
            offers config club
            |> List.filter (fun quote -> quote.SeatsGained > 0 && quote.Cost <= spare)
            |> List.sortBy (fun quote -> Money.toFloat quote.Cost / float quote.SeatsGained)
            |> List.tryHead
            |> Option.bind (start date club >> Result.toOption)
            |> Option.defaultValue club
