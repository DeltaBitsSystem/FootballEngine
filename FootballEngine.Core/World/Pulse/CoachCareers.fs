namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.Generation

/// Coaches who take a step up: when a bigger club sacks its coach, employed coaches of smaller clubs are candidates for the
/// vacancy. Whether a coach moves is an ambition roll seeded by the day, so the same save makes the same moves.
module CoachCareers =

    let private clamp01 (value: float) = Math.Clamp(value, 0.0, 1.0)

    /// Whether the league calendar is running on `date`: the season's league window, which wraps the new year.
    let inLeagueSeason (engine: WorldEngineConfig) (date: DateTime) : bool =
        let startOf (year: int) =
            DateTime(year, engine.LeagueStartMonth, engine.LeagueStartDay)

        let finishOf (year: int) =
            DateTime(year + 1, engine.LeagueEndMonth, engine.LeagueEndDay)

        let year =
            if date.Date >= startOf date.Year then
                date.Year
            else
                date.Year - 1

        date.Date >= startOf year && date.Date <= finishOf year

    // Every vacancy reads the world's head coaches best first. The order depends only on the staff records, so it is
    // sorted once per staff map instance and each vacancy walks it, instead of sorting every coach per sacking.
    let private rankedCoaches =
        System.Runtime.CompilerServices.ConditionalWeakTable<Map<StaffId, Staff>, Lazy<Staff list>>()

    let private coachesBestFirst (gs: GameState) : Staff list =
        rankedCoaches
            .GetValue(
                gs.Staff,
                fun staff ->
                    lazy
                        (staff.Values
                         |> Seq.filter (fun s -> s.Role = HeadCoach)
                         // Judged as a head coach whatever his role, and reputation/id make the order total.
                         |> Seq.sortBy (fun s ->
                             -(Staff.effectiveAbility { s with Role = HeadCoach }), -s.Reputation, s.Id)
                         |> List.ofSeq)
            )
            .Value

    let private candidatesInOrder
        (people: PeopleConfig)
        (engine: WorldEngineConfig)
        (date: DateTime)
        (vacancy: Club)
        (excluded: Set<StaffId>)
        (gs: GameState)
        : (Staff * Club) seq =
        let vacancyLevel =
            lazy (FootballEngine.World.Phases.Population.leagueLevelOf gs vacancy.Id)

        let inSeason = inLeagueSeason engine date

        coachesBestFirst gs
        |> Seq.filter (fun s -> s.Id <> gs.UserStaffId && not (excluded.Contains s.Id) && Staff.isEmployed s)
        |> Seq.choose (fun s ->
            match Staff.clubId s |> Option.bind (fun id -> gs.Clubs |> Map.tryFind id) with
            | Some origin when
                origin.Id <> vacancy.Id
                && origin.Id <> gs.UserClubId
                && vacancy.Reputation - origin.Reputation >= people.CoachStepUpGap
                && (not inSeason
                    || vacancyLevel.Value
                       <= FootballEngine.World.Phases.Population.leagueLevelOf gs origin.Id)
                ->
                Some(s, origin)
            | _ -> None)

    /// Employed head coaches a vacancy could tempt, best first: their club is at least CoachStepUpGap smaller, it is not the
    /// user's, and in season a coach never drops to a lower division.
    let candidates
        (people: PeopleConfig)
        (engine: WorldEngineConfig)
        (date: DateTime)
        (vacancy: Club)
        (excluded: Set<StaffId>)
        (gs: GameState)
        : (Staff * Club) list =
        candidatesInOrder people engine date vacancy excluded gs |> List.ofSeq

    /// The chance a coach takes the step: his ambition (Pride over its scale) times how big the step up is.
    let acceptanceChance (people: PeopleConfig) (vacancy: Club) (origin: Club) (coach: Staff) : float =
        let ambition = clamp01 (float coach.Mind.Pride / people.CoachAmbitionScale)

        let step =
            clamp01 (float (vacancy.Reputation - origin.Reputation) / float people.CoachStepUpFullGap)

        ambition * step

    /// The first candidate, best first, whose seeded roll takes the step. Nothing is chosen when every roll refuses.
    let poachFor
        (people: PeopleConfig)
        (engine: WorldEngineConfig)
        (gs: GameState)
        (date: DateTime)
        (vacancy: Club)
        (excluded: Set<StaffId>)
        : (Staff * Club) option =
        // Walked lazily: the best candidates are rolled first, so the rest of the world is rarely filtered at all.
        candidatesInOrder people engine date vacancy excluded gs
        |> Seq.tryFind (fun (coach, origin) ->
            let seed =
                PulseRandom.seedFor gs.ExecutionSeed date "coach-poach" (int vacancy.Id * 10007 + int coach.Id)

            PulseRandom.roll seed < acceptanceChance people vacancy origin coach)
