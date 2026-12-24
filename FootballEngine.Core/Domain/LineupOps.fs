namespace FootballEngine.Domain

open FootballEngine

open FootballEngine.Domain.TacticalInstructions


module FormationLineups =
    let all =
        [ F442
          F442Diamond
          F433
          F433Flat
          F451
          F4141
          F4231
          F4312
          F4321
          F352
          F343
          F3421
          F532
          F541
          F523 ]

module LineupOps =

    let private availablePlayers (players: Player list) =
        players |> List.filter (fun p -> p.Status = Available)

    let bestFormation (players: Player list) : Formation =
        let available = availablePlayers players

        FormationLineups.all
        |> List.maxBy (fun formation ->
            FormationData.getFormation formation
            |> List.sumBy (fun slot ->
                available
                |> List.filter (fun p -> p.Position = slot.Role)
                |> List.sortByDescending _.CurrentSkill
                |> List.tryHead
                |> Option.map _.CurrentSkill
                |> Option.defaultValue 0))

    let private countActiveSlots (players: Player list) (lineup: Lineup) =
        lineup.Slots
        |> List.choose (fun s ->
            s.PlayerId
            |> Option.bind (fun pid ->
                players
                |> List.tryFind (fun p -> p.Id = pid && p.Status = Available)
                |> Option.map _.Id))
        |> List.distinct
        |> List.length

    /// The formation's slots filled as a whole: the players `score` rates highest, each in a role near his own
    /// position, so a keeper never plays outfield while an outfielder can, and the reverse.
    let slotsBy (score: Player -> float) (formation: Formation) (players: Player list) : LineupSlot list =
        let formationSlots = FormationData.getFormation formation

        let picks =
            TacticalSuitability.bestAssignment
                (fun p role -> score p * TacticalSuitability.familiarity p.Position role)
                formationSlots
                (availablePlayers players)
            |> List.map (fun (slot, p) -> slot.Index, p.Id)
            |> Map.ofList

        formationSlots
        |> List.map (fun slot ->
            { Index = slot.Index
              Role = slot.Role
              X = slot.X
              Y = slot.Y
              PlayerId = picks.TryFind slot.Index })

    /// The eleven a coach picks for a match: like `slotsBy`, but a player out of his own position loses only half
    /// of what `slotsBy` takes from him, so a club's star plays on the other wing rather than watch from the bench.
    let matchSlots (score: Player -> float) (formation: Formation) (players: Player list) : LineupSlot list =
        let formationSlots = FormationData.getFormation formation

        let picks =
            TacticalSuitability.bestAssignment
                (fun p role ->
                    match TacticalSuitability.familiarity p.Position role with
                    | 0.0 -> 0.0
                    | fit -> score p * (0.5 + 0.5 * fit))
                formationSlots
                (availablePlayers players)
            |> List.map (fun (slot, p) -> slot.Index, p.Id)
            |> Map.ofList

        formationSlots
        |> List.map (fun slot ->
            { Index = slot.Index
              Role = slot.Role
              X = slot.X
              Y = slot.Y
              PlayerId = picks.TryFind slot.Index })

    /// The empty slots taken by the best of `players` not already in the lineup, each near his own position.
    let fillOpen (players: Player list) (slots: LineupSlot list) : LineupSlot list =
        let used = slots |> List.choose _.PlayerId |> Set.ofList
        let openSlots = slots |> List.filter (fun s -> s.PlayerId.IsNone)

        let picks =
            TacticalSuitability.bestAssignment
                (fun p role -> float p.CurrentSkill * TacticalSuitability.familiarity p.Position role)
                openSlots
                (players |> List.filter (fun p -> not (used.Contains p.Id)))
            |> List.map (fun (slot, p) -> slot.Index, p.Id)
            |> Map.ofList

        slots
        |> List.map (fun slot ->
            match picks.TryFind slot.Index with
            | Some id -> { slot with PlayerId = Some id }
            | None -> slot)

    let private buildSlots (formation: Formation) (players: Player list) : LineupSlot list =
        slotsBy (fun p -> float p.CurrentSkill) formation players

    /// The lineup the club keeps when it still fields eleven of its players, or a fresh one for `formation`.
    /// A fresh lineup plays its coach's philosophy.
    let autoLineup
        (philosophy: Philosophy)
        (current: Lineup option)
        (players: Player list)
        (formation: Formation)
        : Lineup =
        match current with
        | Some lineup when countActiveSlots players lineup >= 11 -> lineup
        | _ ->
            { Formation = formation
              Philosophy = philosophy
              Instructions = Philosophy.instructions philosophy
              Slots = buildSlots formation players }

    /// The same plan with the players who can still play it: the rest leave their place to the best of the squad.
    let private repaired (players: Player list) (lineup: Lineup) : Lineup =
        let ready = availablePlayers players
        let ids = ready |> List.map _.Id |> Set.ofList

        { lineup with
            Slots =
                lineup.Slots
                |> List.map (fun slot ->
                    { slot with
                        PlayerId = slot.PlayerId |> Option.filter ids.Contains })
                |> fillOpen ready }

    let ensureForClub (clubId: ClubId) (gs: GameState) : GameState =
        match gs.Clubs |> Map.tryFind clubId, GameState.headCoach clubId gs with
        | Some club, Some coach ->
            // The same players the match accepts: a professional club fields only those under contract to it, so a
            // player sold today is not kept in its team sheet while its squad list still names him.
            let squad =
                club.Squad
                |> List.choose gs.Players.TryFind
                |> List.filter (fun p ->
                    match club.Kind with
                    | ClubKind.Professional -> Player.clubOf p = Some clubId
                    | _ -> true)

            let isComplete =
                club.TeamSheet
                |> Option.map (fun lu -> lu.Slots.Length = 11 && countActiveSlots squad lu = 11)
                |> Option.defaultValue false

            if isComplete then
                gs
            else
                let teamSheet =
                    match club.TeamSheet with
                    // The user's plan is his: only the places nobody can fill change hands.
                    | Some sheet when GameState.managedClub gs = Some clubId -> repaired squad sheet
                    | current -> autoLineup coach.Mind.Philosophy current squad (bestFormation squad)

                { gs with
                    Clubs = gs.Clubs |> Map.add clubId { club with TeamSheet = Some teamSheet } }
        | _ -> gs

    /// The eleven a club's coach would send out today: the best of the players under contract to it, in the formation,
    /// philosophy and instructions the club already plays. A player below three quarters of his condition counts for
    /// less, so a tired regular is rested while one a little short of fresh keeps his place.
    let private pickForMatch (clubId: ClubId) (club: Club) (gs: GameState) (lineup: Lineup) : Lineup =
        let squad =
            club.Squad
            |> List.choose gs.Players.TryFind
            |> List.filter (fun p -> Player.clubOf p = Some clubId)

        let fresh (p: Player) =
            float p.CurrentSkill * min 1.0 (float (max 40 p.Fitness.Condition + 25) / 100.0)

        { lineup with
            Slots = matchSlots fresh lineup.Formation squad }

    /// Every club the user does not manage picks its eleven again before a match, so a regular back from injury
    /// returns to the side instead of his stand-in keeping the place all season.
    let refreshAiForFixtures (fixtures: (MatchId * MatchFixture) list) (gs: GameState) : GameState =
        let managed = GameState.managedClub gs

        fixtures
        |> List.collect (fun (_, f) -> [ f.HomeClubId; f.AwayClubId ])
        |> List.distinct
        |> List.fold
            (fun (state: GameState) clubId ->
                match state.Clubs |> Map.tryFind clubId with
                | Some club when Some clubId <> managed && club.Kind = ClubKind.Professional ->
                    match club.TeamSheet with
                    | Some lineup ->
                        { state with
                            Clubs =
                                state.Clubs
                                |> Map.add
                                    clubId
                                    { club with
                                        TeamSheet = Some(pickForMatch clubId club state lineup) } }
                    | None -> state
                | _ -> state)
            gs

    let ensureForFixtures (fixtures: (MatchId * MatchFixture) list) (gs: GameState) : GameState =
        let clubIds =
            fixtures
            |> List.collect (fun (_, f) -> [ f.HomeClubId; f.AwayClubId ])
            |> List.distinct

        (gs, clubIds)
        ||> List.fold (fun currentGs clubId -> ensureForClub clubId currentGs)

    let swapPlayer (targetIdx: int) (pId: PlayerId) (lineup: Lineup) : Lineup =
        let slotsMap = lineup.Slots |> List.map (fun s -> s.Index, s.PlayerId) |> Map.ofList

        let sourceIdx =
            slotsMap
            |> Map.tryPick (fun idx idOpt -> if idOpt = Some pId then Some idx else None)

        let occupant = slotsMap |> Map.tryFind targetIdx |> Option.flatten

        let newSlotsMap =
            match sourceIdx with
            | Some src -> slotsMap |> Map.add targetIdx (Some pId) |> Map.add src occupant
            | None ->
                slotsMap
                |> Map.add targetIdx (Some pId)
                |> Map.map (fun idx idOpt -> if idx <> targetIdx && idOpt = Some pId then None else idOpt)

        let newSlots =
            newSlotsMap
            |> Map.toList
            |> List.map (fun (idx, pidOpt) ->
                let original = lineup.Slots |> List.find (fun s -> s.Index = idx)

                { Index = idx
                  Role = original.Role
                  X = original.X
                  Y = original.Y
                  PlayerId = pidOpt })
            |> List.sortBy _.Index

        { lineup with Slots = newSlots }
