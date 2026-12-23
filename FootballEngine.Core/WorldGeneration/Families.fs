namespace FootballEngine.Generation

open FootballEngine
open FootballEngine.Domain
open FootballEngine.Stats

/// Football families: now and then a boy of the intake is the son of a man who played for the club, or the brother of one
/// who came through the same academy.
module Families =

    let private surname (name: string) =
        match name.IndexOf ' ' with
        | -1 -> name
        | space -> name.Substring(space + 1)

    let private takeSurname (relative: string) (boy: Player) =
        let first = (boy.Name.Split ' ')[0]

        { boy with
            Name = $"{first} {surname relative}" }

    /// The old players of each club who may still bring a son: one each, so a surname does not fill an academy.
    let private fathers (config: PopulationConfig) (gs: GameState) : Map<ClubId, FormerPlayer list> =
        let known =
            gs.Players.Values
            |> Seq.choose (fun p ->
                match p.Kin with
                | Some(Kinship.SonOf father) -> Some father
                | _ -> None)
            |> Set.ofSeq

        gs.FormerPlayers.Values
        |> Seq.choose (fun former ->
            match former.LastClub with
            | Some club when
                former.Appearances >= config.FamilyAppearances
                && former.Birthday.AddYears config.FatherMinAge <= gs.CurrentDate
                && not (known.Contains former.Id)
                ->
                Some(club, former)
            | _ -> None)
        |> List.ofSeq
        |> List.groupBy fst
        |> List.map (fun (club, group) -> club, List.map snd group)
        |> Map.ofList

    let private brothers (config: PopulationConfig) (club: ClubId) (boy: Player) (gs: GameState) : Player list =
        GameState.affiliatedPlayers club gs
        |> List.filter (fun p ->
            p.Id <> boy.Id
            && p.Birthday < boy.Birthday
            && p.Nationality = boy.Nationality
            && p.Kin.IsNone
            && Player.age gs.CurrentDate p <= config.BrotherMaxAge
            && p.History |> List.exists (fun spell -> spell.Youth && spell.Club = club))

    /// Finds the relatives of the boys of `state` who were not in the world `before` the intake.
    let join (config: PopulationConfig) (before: GameState) (state: GameState) : GameState =
        let sons = fathers config state

        let boys =
            state.Players.Values
            |> Seq.choose (fun p ->
                match p.Affiliation with
                | YouthProspect club when not (before.Players.ContainsKey p.Id) -> Some(club, p)
                | _ -> None)
            |> List.ofSeq

        ((state, Set.empty), boys)
        ||> List.fold (fun (gs, taken) (club, boy) ->
            // Its own stream, so that a family changes nobody else's intake.
            let seed =
                (uint64 (uint32 gs.Season) <<< 32) ^^^ uint64 (uint32 (int boy.Id)) ^^^ 0xFA41UL

            let isSon, isBrother, pick =
                FootballEngine.RNG.withSeed seed (fun () ->
                    bernoulli config.SonChance, bernoulli config.BrotherChance, FootballEngine.RNG.uniform 0.0 1.0)

            let choose (candidates: 'T list) =
                match candidates with
                | [] -> None
                | _ -> Some candidates[min (candidates.Length - 1) (int (pick * float candidates.Length))]

            let father =
                if isSon then
                    sons
                    |> Map.tryFind club
                    |> Option.defaultValue []
                    |> List.filter (fun f -> f.Nationality = boy.Nationality && not (Set.contains f.Id taken))
                    |> choose
                else
                    None

            match father with
            | Some father ->
                let named =
                    { takeSurname father.Name boy with
                        Kin = Some(Kinship.SonOf father.Id) }

                GameState.updatePlayer named gs, Set.add father.Id taken
            | None when isBrother ->
                match choose (brothers config club boy gs) with
                | Some brother ->
                    GameState.updatePlayer
                        { takeSurname brother.Name boy with
                            Kin = Some(Kinship.BrotherOf brother.Id) }
                        gs,
                    taken
                | None -> gs, taken
            | None -> gs, taken)
        |> fst
