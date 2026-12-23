namespace FootballEngine.World.Pulse

open System
open FootballEngine
open FootballEngine.Domain
open FootballEngine.World

/// The manager's own day: what he did that teaches him something, what he comes to be known for, and the goals of his
/// career. It reads the day's facts before the news desk takes them away.
module CharacterStories =

    type private Learn = ManagerDeedKind -> GameState -> GameState

    /// A win over a club whose reputation beat his by the pulse's upset gap.
    let private upsets
        (pulse: WorldPulseConfig)
        (learn: Learn)
        (club: ClubId)
        (fresh: MatchFacts.PlayedMatch list)
        (gs: GameState)
        : GameState =
        let reputation id =
            gs.Clubs.TryFind id |> Option.map _.Reputation |> Option.defaultValue 0

        fresh
        |> List.filter (fun m ->
            MatchFixture.involves club m.Fixture
            && MatchFacts.outcomeFor m club = MatchOutcomeTag.Won)
        |> List.fold
            (fun state m ->
                let opponent =
                    if m.Fixture.HomeClubId = club then
                        m.Fixture.AwayClubId
                    else
                        m.Fixture.HomeClubId

                if reputation opponent > reputation club + pulse.UpsetReputationGap then
                    learn (ManagerDeedKind.BeatStronger opponent) state
                else
                    state)
            gs

    /// The shape of each match he played today, as the rivals who study him saw it. The study keeps only his last
    /// matches; the count by season is what says whether he is a man of one idea.
    let private shapes (club: ClubId) (fresh: MatchFacts.PlayedMatch list) (gs: GameState) : GameState =
        fresh
        |> List.filter (fun m -> MatchFixture.involves club m.Fixture)
        |> List.choose (fun m ->
            gs.UserStudy
            |> List.tryFind (fun r -> r.Date.Date = m.Fixture.ScheduledDate.Date)
            |> Option.map _.Formation)
        |> List.fold
            (fun state shape ->
                let add (matches: Map<Formation, int>) =
                    matches |> Map.change shape (fun n -> Some(1 + Option.defaultValue 0 n))

                let seasons =
                    match state.Manager.Shapes with
                    | current :: earlier when current.Season = state.Season ->
                        { current with
                            Matches = add current.Matches }
                        :: earlier
                    | earlier ->
                        { Season = state.Season
                          Matches = add Map.empty }
                        :: earlier

                { state with
                    Manager = { state.Manager with Shapes = seasons } })
            gs

    /// The first match of a player of the club's own academy.
    let private debuts (learn: Learn) (club: ClubId) (gs: GameState) : GameState =
        gs.PulseQueues.Appearances
        |> List.rev
        |> List.filter (fun a -> a.Matches = 1)
        |> List.choose (fun a -> gs.Players.TryFind a.Player)
        |> List.filter (fun p ->
            Player.clubOf p = Some club
            && p.History |> List.exists (fun spell -> spell.Youth && spell.Club = club))
        |> List.fold (fun state p -> learn (ManagerDeedKind.DebutOfYoungster p.Id) state) gs

    /// Fees he agreed, against what the player is worth. A clause paid over the club's head is nobody's bargain.
    let private deals (config: ManagerCharacterConfig) (learn: Learn) (club: ClubId) (gs: GameState) : GameState =
        gs.PulseQueues.Transfers
        |> List.rev
        |> List.filter (fun t -> t.Route = TransferPath.Negotiated && t.Fee > 0m<eur>)
        |> List.fold
            (fun state t ->
                match gs.Players.TryFind t.Player with
                | Some player ->
                    let ratio =
                        Money.toFloat t.Fee / Money.toFloat (Player.playerValue player.CurrentSkill)

                    if t.From = Some club && ratio >= config.SoldWellRatio then
                        learn (ManagerDeedKind.SoldWell(player.Id, t.Fee)) state
                    elif t.To = club && ratio <= config.BoughtWellRatio then
                        learn (ManagerDeedKind.BoughtWell(player.Id, t.Fee)) state
                    else
                        state
                | None -> state)
            gs

    /// Players he brought who are clearly better than the day they came, each told once.
    let private signings
        (config: ManagerCharacterConfig)
        (learn: Learn)
        (project: ClubProject)
        (gs: GameState)
        : GameState =
        let told =
            gs.Manager.Deeds
            |> List.choose (fun d ->
                match d.Kind with
                | ManagerDeedKind.SigningGrew player -> Some player
                | _ -> None)
            |> Set.ofList

        GameState.getSquad project.Club gs
        |> List.filter (fun p ->
            Player.clubOf p = Some project.Club
            && not (told.Contains p.Id)
            && p.History
               |> List.exists (fun spell ->
                   spell.Club = project.Club
                   && spell.Until.IsNone
                   && not spell.Youth
                   && spell.From.Date > project.Started.Date
                   && p.CurrentSkill - spell.SkillAtJoin >= config.SigningGrowth))
        |> List.fold (fun state p -> learn (ManagerDeedKind.SigningGrew p.Id) state) gs

    /// What nobody looks at any more leaves the save.
    let private forget (config: ManagerCharacterConfig) (gs: GameState) : GameState =
        let character = gs.Manager
        let since = gs.CurrentDate.Date.AddYears(-config.DeedYears)

        if character.Deeds |> List.forall (fun d -> d.Date.Date > since) then
            gs
        else
            { gs with
                Manager =
                    { character with
                        Deeds = character.Deeds |> List.filter (fun d -> d.Date.Date > since)
                        Shapes =
                            character.Shapes
                            |> List.filter (fun s -> s.Season > gs.Season - config.DeedYears) } }

    let private reputationNews (config: ManagerCharacterConfig) (gs: GameState) : GameState =
        let struct (reviewed, earned, lost) = ManagerTraits.review config gs

        (earned |> List.map CharacterNote.TraitEarned)
        @ (lost |> List.map CharacterNote.TraitLost)
        |> List.fold
            (fun state note ->
                GameState.addInboxMessage
                    (Inbox.create
                        state.CurrentDate
                        (InboxContent.Character note)
                        InboxMessageCategory.Development
                        false)
                    state)
            reviewed

    let daily
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (today: AgendaEvent list)
        (fresh: MatchFacts.PlayedMatch list)
        (date: DateTime)
        (gs: GameState)
        : GameState =
        let config = engine.Character
        let weekly = WorldAgenda.contains WeekStarts today
        let learn = ManagerAbilities.learn config date

        let gs =
            match GameState.managedClub gs with
            | Some club ->
                let gs =
                    gs
                    |> upsets pulse learn club fresh
                    |> shapes club fresh
                    |> debuts learn club
                    |> deals config learn club

                match gs.Chronicle.Project with
                | Some project when weekly && project.Club = club -> signings config learn project gs
                | _ -> gs
            | None -> gs

        // Once a week is as often as anybody changes his mind about a man.
        let gs =
            if weekly then
                gs |> forget config |> reputationNews config
            else
                gs

        CareerGoals.daily config pulse weekly fresh gs
