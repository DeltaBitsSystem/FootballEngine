namespace FootballEngine.Generation

open FootballEngine
open FootballEngine.Domain
open FootballEngine.Stats

module YouthGen =

    /// Academies make a prospect for each thin position of the squad template before they make a second one for a
    /// deep one; the floor keeps every position possible, so a club is never forced into a single role.
    let private positionWeight
        (config: PopulationConfig)
        (line: AcademyLine)
        (squad: Player list)
        (position: Position)
        : float =
        let target = ClubGen.minimumSquad |> List.filter ((=) position) |> List.length

        let have = squad |> List.filter (fun p -> p.Position = position) |> List.length

        let sought =
            match line, position with
            | AcademyLine.Defence, (DC | DL | DR | WBL | WBR)
            | AcademyLine.Midfield, (DM | MC | ML | MR | AMC)
            | AcademyLine.Attack, (ST | AML | AMR) -> config.AcademyLineWeight
            | _ -> 1.0

        (float (max 0 (target - have)) + 0.5) * sought

    /// Prospects a club takes in at the roll: a base for every club, more for a club with a big reputation.
    let intakeSize (config: PopulationConfig) (club: Club) : int =
        config.YouthIntakeBase
        + int (floor (float club.Reputation / 10000.0 * float config.YouthIntakeReputationBonus))

    /// A boy of `age` in the academy of `clubId`: 16 on the day he arrives, older only in a world being born.
    let private bring
        (config: PopulationConfig)
        (infrastructure: InfrastructureConfig)
        (age: int)
        (clubId: ClubId)
        (state: GameState)
        : GameState =
        match state.Clubs |> Map.tryFind clubId with
        | None -> state
        | Some club ->
            let countryDataOpt = state.Countries |> Map.tryFind club.Nationality

            match countryDataOpt with
            | None -> state
            | Some countryData ->
                let squad = GameState.affiliatedPlayers clubId state

                let senior = squad |> List.filter (fun p -> (Player.contractOf p).IsSome)

                // The map is ordered by id, so its last key is the highest one.
                let nextId =
                    if state.Players.IsEmpty then
                        PlayerId 1
                    else
                        PlayerId(int (fst (Map.maxKeyValue state.Players)) + 1)

                // A youth cohort must not depend on a process-global RNG after loading a career.
                let seed =
                    (uint64 (uint32 state.Season) <<< 32)
                    ^^^ (uint64 (uint32 (int clubId)) <<< 16)
                    ^^^ uint64 (uint32 (int nextId))

                let raw =
                    FootballEngine.RNG.withSeed seed (fun () ->
                        let plan = club.AcademyPlan

                        let school =
                            if bernoulli (AcademyPlan.turned config.AcademyTurnSeasons state.Season plan) then
                                plan.School
                            else
                                plan.Before

                        let pos =
                            ClubGen.minimumSquad
                            |> List.distinct
                            |> List.map (fun p -> positionWeight config school.Line squad p, p)
                            |> pickWeighted

                        // A prospect's quality follows the club's senior level, so a big academy has better youth
                        // without the youth ever matching the first team.
                        let median = float (Club.medianSkill senior)

                        let skill =
                            normalInt
                                (median * config.YouthSkillShareOfMedian)
                                config.YouthSkillSd
                                config.YouthSkillMin
                                config.YouthSkillMax

                        // The floor keeps a prospect's potential above his skill, so a weak draw still leaves room to grow.
                        let projected =
                            normalInt
                                (median * config.YouthPotentialShareOfMedian)
                                config.YouthPotentialSd
                                (skill + 5)
                                config.WonderkidPotentialCap

                        let potential =
                            if bernoulli config.WonderkidChance then
                                min config.WonderkidPotentialCap (projected + config.WonderkidPotentialBonus)
                            else
                                projected

                        // A hidden academy multiplies the potential it projects; an ordinary one (1.0) leaves it as drawn.
                        // The academy's level multiplies it again: what the club built, on top of the talent it found.
                        let academied =
                            float potential
                            * club.AcademyQuality
                            * FootballEngine.World.ClubInfrastructure.academyFactor infrastructure club
                            |> round
                            |> int
                            |> min config.WonderkidPotentialCap
                            |> max (skill + 1)

                        let years = age - PlayerGen.prospectAge

                        let grown =
                            skill
                            + int (
                                round (
                                    float (academied - skill)
                                    * (1.0 - (1.0 - config.GeneratedProspectYearShare) ** float years)
                                )
                            )

                        let boy =
                            PlayerGen.createYouthProspect
                                nextId
                                pos
                                clubId
                                countryData
                                (state.Season - years)
                                grown
                                academied

                        match school.Idea with
                        | Some idea when pos <> GK -> PlayerAttributes.school config.AcademySchoolPoints idea boy
                        | _ -> boy)

                Roster.addGenerated clubId raw state

    let generateOne config infrastructure clubId state =
        bring config infrastructure PlayerGen.prospectAge clubId state

    /// The boys every academy already has when a world is born: one intake of each age it keeps. Without them no club had
    /// a prospect to promote for two years, and the missing generation was still a hole in every squad ten years on.
    let foundCohorts (config: PopulationConfig) (infrastructure: InfrastructureConfig) (state: GameState) : GameState =
        state.Clubs
        |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
        |> Map.values
        |> List.ofSeq
        |> List.fold
            (fun acc club ->
                [ for age in config.YouthPromotionAge .. -1 .. PlayerGen.prospectAge do
                      for _ in 1 .. intakeSize config club do
                          yield age ]
                |> List.fold (fun gs age -> bring config infrastructure age club.Id gs) acc)
            state
        |> fun born ->
            // The seniors keep the head of the list, in the order the world's authors gave them.
            { born with
                Clubs =
                    born.Clubs
                    |> Map.map (fun id club ->
                        let seniors = state.Clubs[id].Squad
                        let known = Set.ofList seniors

                        { club with
                            Squad = seniors @ (club.Squad |> List.filter (known.Contains >> not)) }) }
