namespace FootballEngine.World.Pulse

open System
open FootballEngine
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Phases

/// Where a goal stands: how much is done out of how much. A goal that is a place in the table counts down to it.
type GoalProgress = { Have: int; Need: int }

/// What the career proposes to the user. Every goal is taken from where he stands (his club's finishes, his academy, the
/// coaches he has met) and answers to the same record his career page reads, so there is no list of achievements.
module CareerGoals =

    let private tagReader =
        FSharp.Reflection.FSharpValue.PreComputeUnionTagReader(typeof<CareerGoalKind>)

    let private sameKind (a: CareerGoalKind) (b: CareerGoalKind) = tagReader (box a) = tagReader (box b)

    let private projectAt (gs: GameState) (club: ClubId) : ClubProject option =
        gs.Chronicle.Project |> Option.filter (fun project -> project.Club = club)

    /// The countries where a club of his has won something.
    let titleCountries (gs: GameState) : Set<CountryCode> =
        Chronicle.legacy gs.Season gs.Chronicle
        |> List.filter (fun p -> not p.Trophies.IsEmpty)
        |> List.choose (fun p -> gs.Clubs |> Map.tryFind p.Club |> Option.map _.Nationality)
        |> Set.ofList

    /// Academy players given their first match, over the career: each is one point of youth development.
    let private debuts (gs: GameState) : int =
        gs.Manager.Points
        |> Map.tryFind ManagerAbility.YouthDevelopment
        |> Option.defaultValue 0

    let private record (gs: GameState) (coach: StaffId) : RivalRecord option =
        GameState.userManager gs
        |> Option.bind (fun user -> user.Mind.Rivals |> Map.tryFind coach)

    let private winsOver gs coach =
        record gs coach |> Option.map _.Won |> Option.defaultValue 0

    let private caps (gs: GameState) (player: PlayerId) : int =
        gs.InternationalRecords
        |> Map.tryFind player
        |> Option.map _.InternationalCaps
        |> Option.defaultValue 0

    let private rankNow (gs: GameState) (club: ClubId) : int option =
        (ProjectStories.snapshot gs club 0).OverallRank

    /// The figure the goal starts from; see CareerGoal.From.
    let private startOf (gs: GameState) (kind: CareerGoalKind) : int =
        match kind with
        | CareerGoalKind.BeatRival coach -> winsOver gs coach
        | CareerGoalKind.AcademyDebuts _ -> debuts gs
        | CareerGoalKind.TitleCountries _ -> (titleCountries gs).Count
        | CareerGoalKind.BestFinish(club, _) -> rankNow gs club |> Option.defaultValue 0
        | _ -> 0

    let propose (gs: GameState) (kind: CareerGoalKind) : CareerGoal =
        { Kind = kind
          Set = gs.CurrentDate
          From = startOf gs kind }

    let private momentSince (gs: GameState) (goal: CareerGoal) (club: ClubId) (wanted: MomentKind -> bool) : bool =
        projectAt gs club
        |> Option.exists (fun project ->
            project.Moments
            |> List.exists (fun m -> m.Date.Date >= goal.Set.Date && wanted m.Kind))

    let isReached (fresh: MatchFacts.PlayedMatch list) (gs: GameState) (goal: CareerGoal) : bool =
        match goal.Kind with
        | CareerGoalKind.BestFinish(club, rank) ->
            projectAt gs club
            |> Option.exists (fun project ->
                project.Chapters
                |> List.exists (fun c -> c.OverallRank |> Option.exists (fun r -> r <= rank)))
        | CareerGoalKind.WinPromotion club ->
            momentSince gs goal club (function
                | MomentKind.Promoted _ -> true
                | _ -> false)
        | CareerGoalKind.WinLeague club ->
            let name =
                ProjectStories.leagueOf gs club |> Option.map (fun (comp, _) -> comp.Name)

            momentSince gs goal club (function
                | MomentKind.Trophy trophy -> Some trophy = name
                | _ -> false)
        | CareerGoalKind.TitleCountries count -> (titleCountries gs).Count >= count
        | CareerGoalKind.AcademyInternational player -> caps gs player > 0
        | CareerGoalKind.BeatRival coach -> winsOver gs coach > goal.From
        | CareerGoalKind.AcademyDebuts count -> debuts gs >= count
        | CareerGoalKind.BeatGiant(club, giant) ->
            fresh
            |> List.exists (fun m ->
                MatchFixture.involves club m.Fixture
                && MatchFixture.involves giant m.Fixture
                && MatchFacts.outcomeFor m club = MatchOutcomeTag.Won)

    let private sameLeague (gs: GameState) (club: ClubId) (other: ClubId) : bool =
        ProjectStories.leagueOf gs club
        |> Option.exists (fun (comp, _) -> List.contains other comp.ClubIds)

    let private coachesSomewhere (gs: GameState) (coach: StaffId) : bool =
        gs.Staff
        |> Map.tryFind coach
        |> Option.exists (fun s -> s.Role = HeadCoach && Staff.isEmployed s)

    /// Whether the goal can still be reached: it is his club, the player still plays, the coach still has a bench.
    let isAlive (config: ManagerCharacterConfig) (gs: GameState) (goal: CareerGoal) : bool =
        let here club = GameState.managedClub gs = Some club

        gs.CurrentDate.Date < goal.Set.Date.AddYears config.GoalYears
        && match goal.Kind with
           | CareerGoalKind.BestFinish(club, _) -> here club
           | CareerGoalKind.WinPromotion club ->
               here club
               && ProjectStories.leagueOf gs club |> Option.exists (fun (_, level) -> level > 0)
           | CareerGoalKind.WinLeague club ->
               here club
               && ProjectStories.leagueOf gs club |> Option.exists (fun (_, level) -> level = 0)
           | CareerGoalKind.BeatGiant(club, giant) -> here club && sameLeague gs club giant
           | CareerGoalKind.AcademyInternational player ->
               gs.Players
               |> Map.tryFind player
               |> Option.exists (fun p -> p.Affiliation <> Retired)
           | CareerGoalKind.BeatRival coach -> coachesSomewhere gs coach
           | CareerGoalKind.TitleCountries _
           | CareerGoalKind.AcademyDebuts _ -> true

    let progress (gs: GameState) (goal: CareerGoal) : GoalProgress =
        match goal.Kind with
        | CareerGoalKind.BestFinish(club, rank) ->
            { Have = rankNow gs club |> Option.defaultValue goal.From
              Need = rank }
        | CareerGoalKind.WinPromotion club
        | CareerGoalKind.WinLeague club ->
            { Have = (ProjectStories.snapshot gs club 0).Position |> Option.defaultValue 0
              Need = 1 }
        | CareerGoalKind.TitleCountries count ->
            { Have = (titleCountries gs).Count
              Need = count }
        | CareerGoalKind.AcademyInternational player ->
            { Have = min 1 (caps gs player)
              Need = 1 }
        | CareerGoalKind.BeatRival coach ->
            { Have = winsOver gs coach - goal.From
              Need = 1 }
        | CareerGoalKind.AcademyDebuts count ->
            { Have = debuts gs - goal.From
              Need = count - goal.From }
        | CareerGoalKind.BeatGiant _ -> { Have = 0; Need = 1 }

    // ---- proposing -----------------------------------------------------------------------------------------

    /// His best finish with the club, or where the club stood the day he came.
    let private bestRank (project: ClubProject) : int option =
        (project.Origin :: project.Chapters)
        |> List.choose _.OverallRank
        |> List.sort
        |> List.tryHead

    /// A player of the club's academy who is still there and has never been called up: the best of them today, by what
    /// he already shows.
    let private academyHope (character: ManagerCharacterConfig) (gs: GameState) (club: ClubId) : PlayerId option =
        let represented =
            gs.Clubs.Values
            |> Seq.choose (fun c ->
                match c.Kind with
                | ClubKind.NationalTeam country -> Some country
                | ClubKind.Professional -> None)
            |> Set.ofSeq

        GameState.getSquad club gs
        |> List.filter (fun p ->
            Player.clubOf p = Some club
            && represented.Contains p.Nationality
            && caps gs p.Id = 0
            // Older than this and never called, he will not be.
            && Player.age gs.CurrentDate p <= character.YoungAge + character.GoalYears
            && p.History |> List.exists (fun spell -> spell.Youth && spell.Club = club))
        |> List.sortBy (fun p -> -p.CurrentSkill, p.Id)
        |> List.tryHead
        |> Option.map _.Id

    let private rivalToBeat (config: ManagerCharacterConfig) (gs: GameState) : StaffId option =
        GameState.userManager gs
        |> Option.map (fun user -> user.Mind.Rivals |> Map.toList)
        |> Option.defaultValue []
        |> List.filter (fun (coach, r) -> r.Lost - r.Won >= config.GoalRivalDeficit && coachesSomewhere gs coach)
        |> List.sortBy (fun (coach, r) -> r.Won - r.Lost, coach)
        |> List.tryHead
        |> Option.map fst

    /// The strongest club of the league, when it is far above his and he has never beaten it there.
    let private giantToBeat (pulse: WorldPulseConfig) (gs: GameState) (project: ClubProject) : ClubId option =
        let own = gs.Clubs[project.Club]

        ProjectStories.leagueOf gs project.Club
        |> Option.bind (fun (comp, _) ->
            comp.ClubIds
            |> List.choose gs.Clubs.TryFind
            |> List.filter (fun c ->
                c.Reputation - own.Reputation >= pulse.UpsetReputationGap
                && project.Moments
                   |> List.forall (fun m ->
                       match m.Kind with
                       | MomentKind.GiantSlain slain -> slain <> c.Id
                       | MomentKind.GoalReached(CareerGoalKind.BeatGiant(_, beaten)) -> beaten <> c.Id
                       | _ -> true))
            |> List.sortBy (fun c -> -c.Reputation, c.Id)
            |> List.tryHead
            |> Option.map _.Id)

    /// Every goal his career can propose today.
    let candidates (config: ManagerCharacterConfig) (pulse: WorldPulseConfig) (gs: GameState) : CareerGoalKind list =
        match GameState.managedClub gs with
        | None -> []
        | Some club ->
            let project = projectAt gs club

            [ match project with
              | Some project ->
                  match ProjectStories.leagueOf gs club with
                  | Some(comp, 0) ->
                      match bestRank project with
                      | Some best when best <= config.GoalTitleReach && comp.ClubIds.Length > 1 ->
                          yield CareerGoalKind.WinLeague club
                      | _ -> ()
                  | Some _ -> yield CareerGoalKind.WinPromotion club
                  | None -> ()

                  match bestRank project with
                  | Some best when best > 1 -> yield CareerGoalKind.BestFinish(club, best - 1)
                  | _ -> ()

                  match giantToBeat pulse gs project with
                  | Some giant -> yield CareerGoalKind.BeatGiant(club, giant)
                  | None -> ()

                  match academyHope config gs club with
                  | Some player -> yield CareerGoalKind.AcademyInternational player
                  | None -> ()

                  yield CareerGoalKind.AcademyDebuts(debuts gs + config.GoalDebuts)
              | None -> ()

              match rivalToBeat config gs with
              | Some coach -> yield CareerGoalKind.BeatRival coach
              | None -> ()

              yield CareerGoalKind.TitleCountries((titleCountries gs).Count + 1) ]

    /// Fills the open places with goals of kinds that are not already there. Kinds reached lately wait their turn, unless
    /// nothing else is left to propose.
    let private fill (config: ManagerCharacterConfig) (pulse: WorldPulseConfig) (gs: GameState) : GameState =
        let recent =
            gs.Manager.Reached |> List.truncate config.GoalVariety |> List.map _.Kind

        let open' = gs.Manager.Goals

        let waiting =
            candidates config pulse gs
            |> List.filter (fun kind -> open' |> List.forall (fun g -> not (sameKind g.Kind kind)))
            |> List.sortBy (fun kind ->
                (if recent |> List.exists (sameKind kind) then 1 else 0),
                PulseRandom.roll (PulseRandom.seedFor gs.ExecutionSeed gs.CurrentDate "goal" (tagReader (box kind))))
            |> List.truncate (config.OpenGoals - open'.Length)

        if waiting.IsEmpty then
            gs
        else
            { gs with
                Manager =
                    { gs.Manager with
                        Goals = open' @ (waiting |> List.map (propose gs)) } }

    /// A goal reached is a moment of his time at the club and a message of its own.
    let private celebrate (gs: GameState) (goal: CareerGoal) : GameState =
        let told =
            { gs with
                Manager =
                    { gs.Manager with
                        Reached =
                            { Kind = goal.Kind
                              On = gs.CurrentDate
                              Club = gs.UserClubId }
                            :: gs.Manager.Reached } }
            |> GameState.addInboxMessage (
                Inbox.create
                    gs.CurrentDate
                    (InboxContent.Character(CharacterNote.GoalReached goal.Kind))
                    InboxMessageCategory.BoardUpdate
                    false
            )

        match told.Chronicle.Project with
        | Some project ->
            let m = ProjectStories.moment told project.Club (MomentKind.GoalReached goal.Kind)

            ProjectStories.withProject
                (Some
                    { project with
                        Moments = m :: project.Moments })
                told
        | None -> told

    /// Daily: what was reached is celebrated, what can no longer be is let go, and the open places are filled as the
    /// week starts, or at once for a career that has none.
    let daily
        (config: ManagerCharacterConfig)
        (pulse: WorldPulseConfig)
        (weekly: bool)
        (fresh: MatchFacts.PlayedMatch list)
        (gs: GameState)
        : GameState =
        let reached, open' = gs.Manager.Goals |> List.partition (isReached fresh gs)
        let alive = open' |> List.filter (isAlive config gs)

        let gs =
            if alive.Length = gs.Manager.Goals.Length then
                gs
            else
                reached
                |> List.fold
                    celebrate
                    { gs with
                        Manager = { gs.Manager with Goals = alive } }

        if alive.IsEmpty || weekly && alive.Length < config.OpenGoals then
            fill config pulse gs
        else
            gs
