namespace FootballEngine.Lab

open FootballEngine

open System
open System.Collections.Generic
open FSharp.Reflection
open FootballEngine.Core.Match
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World
open FootballEngine.World.Pulse

/// A career spent in charge of a national team: what the manager plays, reads and is judged on in a job with no club.
module NationalSoak =

    let private caseName (value: 'T) : string =
        (FSharpValue.GetUnionFields(value, typeof<'T>) |> fst).Name

    let private takeNationalPost (gs: GameState) : GameState =
        let country = gs.Clubs[gs.UserClubId].Nationality

        let team =
            gs.Clubs.Values |> Seq.find (fun c -> c.Kind = ClubKind.NationalTeam country)

        let offer =
            { Id = JobOfferId 1
              ClubId = team.Id
              Offered = gs.CurrentDate
              Expires = gs.CurrentDate.AddDays 1.0
              Salary = 60_000m<eur>
              ContractYears = 2
              Approach = false
              Because = None }

        let free =
            { Career.resign gs.CurrentDate gs.UserStaffId gs with
                JobOffers = [ offer ] }

        match JobMarket.accept WorldPulseConfig.defaults gs.CurrentDate offer.Id free with
        | Ok hired -> hired
        | Error error -> failwith error

    let private play (seasons: int) (seed: uint64) (resolved: ResolvedDataSet) : int =
        match WorldGen.generateNewGame resolved seed (DateTime(2026, 7, 1)) "ARG" "Soak" [ "BRA" ] with
        | Error error ->
            eprintfn "could not generate the world: %A" error.Diagnostics
            1
        | Ok generated ->
            let balance = CareerBalance.forSave None

            let mutable gs =
                match ManagerCommands.startCareer (PeopleSoak.midTableClub generated) None generated with
                | Ok started -> takeNationalPost started
                | Error error -> failwithf "could not start the career: %A" error

            let mutable clock = WorldClockOps.init ()
            let mutable failure = None
            let mutable season = 1
            printfn "national post: seed 0x%X, %d seasons, %s" seed seasons gs.Clubs[gs.UserClubId].Name

            while failure.IsNone && season <= seasons do
                let year = gs.Season
                let nextStart = WorldInvariants.seasonStart PeopleSoak.engine (gs.Season + 1)
                let messages = Dictionary<MessageId, string>()
                let situations = Dictionary<SituationId, string>()
                let matches = ResizeArray<string>()
                let confidence = ResizeArray<int>()
                let mutable days = 0
                let mutable busy = 0
                let mutable quiet = 0
                let mutable longestQuiet = 0
                let mutable outOfWork = 0

                while failure.IsNone
                      && not (PeopleSoak.seasonComplete gs)
                      && days < PeopleSoak.maxDaysPerSeason
                      && gs.CurrentDate.AddDays 1.0 < nextStart do
                    let mutable toPlay = None

                    let noteMatch (state: GameState) =
                        toPlay <-
                            GameState.getUserNextFixture state
                            |> Option.filter (fun (_, f) -> f.ScheduledDate.Date = state.CurrentDate.Date)

                        state

                    match PeopleSoak.playDay noteMatch balance clock gs with
                    | Error message -> failure <- Some $"{gs.CurrentDate:``yyyy-MM-dd``}: {message}"
                    | Ok(state, nextClock) ->
                        clock <- nextClock
                        days <- days + 1

                        match toPlay with
                        | Some(id, fixture) ->
                            let comp =
                                state.Competitions.Values |> Seq.find (fun comp -> comp.Fixtures.ContainsKey id)

                            let played = comp.Fixtures[id]
                            let named = state.Clubs[state.UserClubId].Squad.Length

                            let goals (value: int option) =
                                value |> Option.map string |> Option.defaultValue "?"

                            matches.Add
                                $"""{fixture.ScheduledDate.ToString "MM-dd"} {caseName comp.Type} {state.Clubs[fixture.HomeClubId].Name} {goals played.HomeScore}-{goals played.AwayScore} {state.Clubs[fixture.AwayClubId].Name}, squad {named}"""
                        | None -> ()

                        let mutable something = toPlay.IsSome

                        for message in state.Inbox do
                            if
                                message.Date.Date = state.CurrentDate.Date
                                || message.Date.Date = gs.CurrentDate.Date
                            then
                                if messages.TryAdd(message.Id, caseName message.Content) then
                                    something <- true

                        for situation in state.Situations do
                            if situations.TryAdd(situation.Id, caseName situation.Kind) then
                                something <- true

                        if something then
                            busy <- busy + 1
                            quiet <- 0
                        else
                            quiet <- quiet + 1
                            longestQuiet <- max longestQuiet quiet

                        match GameState.managedClub state with
                        | Some club -> confidence.Add state.Clubs[club].BoardConfidence
                        | None -> outOfWork <- outOfWork + 1

                        gs <- PeopleSoak.answerOpen (fun _ _ -> ()) state

                let tally (values: seq<string>) =
                    values
                    |> Seq.countBy id
                    |> Seq.sortByDescending snd
                    |> Seq.map (fun (name, count) -> $"{name} {count}")
                    |> String.concat ", "

                printfn
                    "  season %2d (%d): %d days, %d with something in them, longest quiet stretch %d days, out of work %d"
                    season
                    year
                    days
                    busy
                    longestQuiet
                    outOfWork

                if confidence.Count > 0 then
                    printfn
                        "    confidence %d to %d, ends %d"
                        (Seq.min confidence)
                        (Seq.max confidence)
                        confidence[confidence.Count - 1]

                printfn "    matches %d" matches.Count

                for played in matches do
                    printfn "      %s" played

                printfn "    messages: %s" (tally messages.Values)
                printfn "    situations: %s" (tally situations.Values)

                if failure.IsNone then
                    let rolled = WorldRunner.advanceToNextSeasonWithBalance balance clock gs
                    gs <- rolled.NextSeasonGs
                    clock <- rolled.NextSeasonClock

                    printfn
                        "    after the roll: %s, contract to %s, offers %d"
                        (GameState.managedClub gs
                         |> Option.map (fun id -> gs.Clubs[id].Name)
                         |> Option.defaultValue "out of work")
                        (gs.Staff[gs.UserStaffId].Contract
                         |> Option.map (fun contract -> string contract.ExpiryYear)
                         |> Option.defaultValue "none")
                        gs.JobOffers.Length

                season <- season + 1

            match failure with
            | None -> 0
            | Some message ->
                eprintfn "stopped: %s" message
                1

    let run (seasons: int) (seed: uint64) : int =
        PeopleSoak.withShippedData (play seasons seed)
