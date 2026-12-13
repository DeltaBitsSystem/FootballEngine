namespace FootballEngine.World

open FootballEngine

open System
open FootballEngine.Domain

type WorldViolation =
    { Code: string
      Entity: string
      Detail: string }

/// Laws a settled world must keep at any day; the observatory reports breaches instead of letting them pass silently.
module WorldInvariants =

    let seasonStart (config: WorldEngineConfig) (season: int) =
        DateTime(season, config.SeasonStartMonth, config.SeasonStartDay)

    let private violation code entity detail =
        { Code = code
          Entity = entity
          Detail = detail }

    // playerTwoClubs and squadAffiliation are regression checks: Roster is the single writer of squads and affiliations,
    // so neither must ever fire. They stay because a second writer is cheap to add and costly to find.
    let private playerTwoClubs (gs: GameState) =
        gs.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.toList
        |> List.collect (fun (clubId, club) -> club.Squad |> List.map (fun pid -> pid, clubId))
        |> List.groupBy fst
        |> List.sortBy fst
        |> List.choose (fun (pid, entries) ->
            let clubs = entries |> List.map snd |> List.distinct |> List.sort

            if clubs.Length >= 2 then
                Some(violation "PLAYER-TWO-CLUBS" $"player:{int pid}" $"listed in clubs {clubs}")
            else
                None)

    let private squadAffiliation (gs: GameState) =
        // A national squad's list is its call-up, not a contract list, so the affiliation law does not read it.
        [ for clubId, club in
              Map.toList gs.Clubs
              |> List.filter (fun (_, c) -> c.Kind = ClubKind.Professional) do
              for pid in club.Squad do
                  match Map.tryFind pid gs.Players with
                  | None ->
                      yield violation "SQUAD-AFFILIATION" $"club:{int clubId}" $"player {int pid} is not in the world"
                  // A loaned player plays in the destination squad while his contract stays with the origin.
                  | Some player when
                      Player.clubOf player <> Some clubId
                      && (gs.Market.Loans |> Map.tryFind pid |> Option.map _.Destination) <> Some clubId
                      ->
                      yield
                          violation
                              "SQUAD-AFFILIATION"
                              $"club:{int clubId}"
                              $"player {int pid} is affiliated to {Player.clubOf player |> Option.map int}"
                  | Some _ -> () ]

    let private squadSize (config: WorldEngineConfig) (gs: GameState) =
        gs.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.toList
        |> List.choose (fun (clubId, club) ->
            // The bounds are on the registered squad, the players under professional contract: academy prospects share
            // the club's list but are not registered, as every squad rule (promotions, upkeep, the market) counts them.
            let count =
                club.Squad
                |> List.filter (fun id ->
                    gs.Players
                    |> Map.tryFind id
                    |> Option.exists (fun p -> (Player.contractOf p).IsSome))
                |> List.length

            if count < config.MinSquad || count > config.MaxSquad then
                Some(
                    violation
                        "SQUAD-SIZE"
                        $"club:{int clubId}"
                        $"{count} contracted players, expected {config.MinSquad}..{config.MaxSquad}"
                )
            else
                None)

    let private noGoalkeeper (gs: GameState) =
        gs.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.toList
        |> List.choose (fun (clubId, _) ->
            let hasKeeper =
                GameState.getSquad clubId gs |> List.exists (fun p -> p.Position = GK)

            if hasKeeper then
                None
            else
                Some(violation "NO-GOALKEEPER" $"club:{int clubId}" "no goalkeeper in the squad"))

    let private insolvent (config: WorldEngineConfig) (gs: GameState) =
        gs.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.toList
        |> List.choose (fun (clubId, club) ->
            // Contract salaries are weekly, so the annual bill is the weekly total in the same unit as the wage budget.
            let annualBill =
                GameState.getSquad clubId gs
                |> List.filter (fun p -> Player.clubOf p = Some clubId)
                |> List.sumBy (fun p ->
                    match Player.contractOf p with
                    | Some contract -> Finance.annualWage contract.Salary
                    | None -> Money.zero)

            let limit = -(decimal config.InsolvencyWageYears * annualBill)

            if annualBill > Money.zero && club.Finance.Cash < limit then
                Some(
                    violation
                        "INSOLVENT"
                        $"club:{int clubId}"
                        $"cash {club.Finance.Cash} below {limit} ({config.InsolvencyWageYears} years of wages)"
                )
            else
                None)

    let private fixtureOutsideSeason (config: WorldEngineConfig) (gs: GameState) =
        [ for _, comp in Map.toList gs.Competitions do
              let first = seasonStart config comp.Season
              let next = seasonStart config (comp.Season + 1)

              for _, fixture in Map.toList comp.Fixtures do
                  let day = fixture.ScheduledDate.Date

                  if day < first || day >= next then
                      let text = day.ToString "yyyy-MM-dd"

                      yield
                          violation
                              "FIXTURE-OUTSIDE-SEASON"
                              $"fixture:{int fixture.Id}"
                              $"{text} is outside season {comp.Season} of competition {int comp.Id}" ]

    let private fixtureClash (gs: GameState) =
        gs.Competitions
        |> Map.toList
        |> List.collect (fun (_, comp) -> comp.Fixtures |> Map.toList |> List.map snd)
        |> List.collect (fun fixture ->
            [ (fixture.ScheduledDate.Date, fixture.HomeClubId), fixture.Id
              (fixture.ScheduledDate.Date, fixture.AwayClubId), fixture.Id ])
        |> List.groupBy fst
        |> List.sortBy fst
        |> List.choose (fun ((day, clubId), entries) ->
            let fixtures = entries |> List.map snd |> List.distinct |> List.sort

            if fixtures.Length >= 2 then
                let text = day.ToString "yyyy-MM-dd"
                Some(violation "FIXTURE-CLASH" $"club:{int clubId}" $"{text} has fixtures {fixtures}")
            else
                None)

    let private emptyCompetition (gs: GameState) =
        gs.Competitions
        |> Map.toList
        |> List.choose (fun (compId, comp) ->
            if not comp.ClubIds.IsEmpty && comp.Fixtures.IsEmpty then
                Some(violation "EMPTY-COMPETITION" $"competition:{int compId}" "has clubs but no fixtures")
            else
                None)

    /// The size each national league has in a state, read as the world starts: a league keeps this many clubs at every
    /// roll, so a caller keeps this map from the first state and checks later states against it. Nothing is stored.
    let leagueSizes (gs: GameState) : Map<CompetitionId, int> =
        gs.Competitions
        |> Map.filter (fun _ c ->
            match c.Type with
            | NationalLeague _ -> true
            | _ -> false)
        |> Map.map (fun _ c -> c.ClubIds.Length)

    /// Promotion and relegation move clubs between leagues but never change a league's size.
    let leagueSize (startedWith: Map<CompetitionId, int>) (gs: GameState) : WorldViolation list =
        startedWith
        |> Map.toList
        |> List.choose (fun (compId, size) ->
            match gs.Competitions.TryFind compId with
            | Some c when c.ClubIds.Length <> size ->
                Some(
                    violation
                        "LEAGUE-SIZE"
                        $"competition:{int compId}"
                        $"has {c.ClubIds.Length} clubs, started with {size}"
                )
            | _ -> None)

    let check (config: WorldEngineConfig) (gs: GameState) : WorldViolation list =
        [ yield! playerTwoClubs gs
          yield! squadAffiliation gs
          yield! squadSize config gs
          yield! noGoalkeeper gs
          yield! insolvent config gs
          yield! fixtureOutsideSeason config gs
          yield! fixtureClash gs
          yield! emptyCompetition gs ]
