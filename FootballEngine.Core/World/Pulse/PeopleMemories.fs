namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World

/// The memories that are born outside an answer: a debut, a sale, two months on the bench, a season won together and the
/// day a contract ran out with nobody calling. Each is written once, where the fact is still readable.
module PeopleMemories =

    let private daysInYear = 365.0

    let private remembersLately (gs: GameState) (kinds: ManagerMemoryKind list) (days: float) (pid: PlayerId) : bool =
        ManagerTrust.memoriesOf gs pid
        |> List.exists (fun m ->
            List.contains m.Kind kinds
            && (gs.CurrentDate.Date - m.Date.Date).TotalDays <= days)

    let private spellAt (club: ClubId) (p: Player) : PlayerSpell option =
        p.History |> List.tryFind (fun s -> s.Club = club)

    /// He gave the club enough for the way he left to matter to him: most of a season, or his boyhood.
    let private belonged (config: ManagerMemoryConfig) (club: ClubId) (p: Player) : bool =
        spellAt club p
        |> Option.exists (fun s -> s.Youth || s.Appearances >= config.PartingAppearances)

    let private debuts (engine: WorldEngineConfig) (date: DateTime) (club: ClubId) (gs: GameState) : GameState =
        gs.PulseQueues.Appearances
        |> List.filter (fun a -> a.Matches = 1)
        |> List.map _.Player
        |> List.filter (fun pid ->
            match gs.Players |> Map.tryFind pid with
            | Some p when Player.clubOf p = Some club ->
                // Only genuinely young players or homegrown academy graduates treat their first match as a career debut;
                // established veterans playing their first match of a generated save do not owe their debut to the manager.
                Player.age date p <= engine.Character.YoungAge
                || p.History |> List.exists (fun s -> s.Youth && s.Club = club)
            | _ -> false)
        |> fun players -> ManagerTrust.rememberAll engine.Memory date ManagerMemoryKind.GaveDebut players gs

    /// The market settles a player's mood on the day he moves, so what he wanted is read here first. A player who asked
    /// to leave was let go; one who had not was sold. A release clause is nobody's decision at the club.
    let private sales (engine: WorldEngineConfig) (date: DateTime) (club: ClubId) (gs: GameState) : GameState =
        gs.PulseQueues.Transfers
        |> List.filter (fun t -> t.From = Some club && t.To <> club && t.Route = TransferPath.Negotiated)
        |> List.fold
            (fun state transfer ->
                match state.Players |> Map.tryFind transfer.Player with
                | Some p when not (remembersLately state [ ManagerMemoryKind.AllowedMove ] daysInYear p.Id) ->
                    let asked =
                        p.Mood.Unrest = Some UnrestReason.BiggerClubInterest
                        || (p.Mood.TransferListed && not p.Mood.ClubListed)

                    if asked then
                        ManagerTrust.remember engine.Memory date ManagerMemoryKind.AllowedMove p.Id state
                    elif belonged engine.Memory club p then
                        ManagerTrust.remember engine.Memory date ManagerMemoryKind.SoldAgainstWill p.Id state
                    else
                        state
                | _ -> state)
            gs

    /// The weekly review counts the weeks after this pass, so each count is seen on one Monday only.
    let private benched (engine: WorldEngineConfig) (date: DateTime) (club: ClubId) (gs: GameState) : GameState =
        let weeks = engine.Memory.LeftOutWeeks

        GameState.getSquad club gs
        |> List.filter (fun p ->
            p.Mood.BenchWeeks = weeks
            && not (remembersLately gs [ ManagerMemoryKind.LeftOut ] (float (weeks * 7)) p.Id))
        |> List.map _.Id
        |> fun players -> ManagerTrust.rememberAll engine.Memory date ManagerMemoryKind.LeftOut players gs

    /// The day's memories, before the pulse drains the queues they are read from.
    let daily (engine: WorldEngineConfig) (today: AgendaEvent list) (date: DateTime) (gs: GameState) : GameState =
        match GameState.managedClub gs with
        | None -> gs
        | Some club ->
            gs
            |> debuts engine date club
            |> sales engine date club
            |> fun state ->
                if WorldAgenda.contains WeekStarts today then
                    benched engine date club state
                else
                    state

    /// The season's close: what was won together, who was let go for nothing, and what has faded. `finished` is the
    /// state as the season ended, `rolled` the one after the roll, which this writes onto.
    let closeSeason (engine: WorldEngineConfig) (finished: GameState) (rolled: GameState) : GameState =
        let written =
            match GameState.managedClub finished with
            | Some club when GameState.managedClub rolled = Some club ->
                let date = finished.CurrentDate

                let squad = GameState.getSquad club finished

                let record =
                    rolled.SeasonHistory
                    |> List.tryHead
                    |> Option.filter (fun r -> r.Season = finished.Season)

                let together =
                    squad
                    |> List.filter (fun p ->
                        PlayerSpells.current p
                        |> Option.exists (fun s -> s.Club = club && s.Appearances >= engine.Memory.TogetherAppearances))
                    |> List.map _.Id

                let won =
                    record
                    |> Option.exists (fun r -> r.Winners |> List.exists (fun (_, winner) -> winner = club))

                let promoted = record |> Option.exists (fun r -> List.contains club r.Promoted)

                // A farewell, given or denied, already says how it ended; so does a move he was allowed.
                let settled =
                    [ ManagerMemoryKind.GoodFarewell
                      ManagerMemoryKind.DeniedFarewell
                      ManagerMemoryKind.AllowedMove ]

                let letGo =
                    squad
                    |> List.filter (fun p ->
                        Player.clubOf p = Some club
                        && belonged engine.Memory club p
                        && not (finished.Market.PreContracts.ContainsKey p.Id)
                        && not (remembersLately finished settled daysInYear p.Id)
                        && rolled.Players
                           |> Map.tryFind p.Id
                           |> Option.exists (fun q -> q.Affiliation = FreeAgent))
                    |> List.map _.Id

                rolled
                |> fun state ->
                    // A side that goes up as champion remembers one season, not two.
                    if promoted then
                        ManagerTrust.rememberAll engine.Memory date ManagerMemoryKind.PromotionTogether together state
                    elif won then
                        ManagerTrust.rememberAll engine.Memory date ManagerMemoryKind.TrophyTogether together state
                    else
                        state
                |> ManagerTrust.rememberAll engine.Memory date ManagerMemoryKind.LetGoForFree letGo
            | _ -> rolled

        ManagerTrust.prune engine.Memory written
