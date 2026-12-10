namespace FootballEngine

open FootballEngine.Domain

/// Presentation identity for a club: kit colours for crests and shirts, and the league line under
/// its name. Clubs without a kit in their data mod get one derived from the name with a stable hash
/// (String.GetHashCode is randomized per process), so it never changes between runs or machines.
module ClubIdentity =

    type Kit = ClubKit

    let private kit primary secondary pattern : Kit =
        { Primary = primary
          Secondary = secondary
          Trim = ClubKit.defaultTrim primary secondary
          Pattern = pattern }

    let private kits =
        [| kit "#FFFFFF" "#E2353B" Sash
           kit "#1C3F94" "#FFD200" Hoops
           kit "#6CABDD" "#FFFFFF" Stripes
           kit "#E2353B" "#FFFFFF" Plain
           kit "#0B6E3F" "#FFFFFF" Halves
           kit "#111111" "#FFFFFF" Stripes
           kit "#7A1F3D" "#4DA3FF" Plain
           kit "#F28C28" "#111111" Plain
           kit "#FFFFFF" "#1C3F94" Hoops
           kit "#B3121B" "#111111" Stripes
           kit "#1F7AE0" "#FFFFFF" Sash
           kit "#5B2A86" "#FFFFFF" Halves
           kit "#FFD200" "#0B4F9C" Plain
           kit "#0E7C86" "#F2F2F2" Stripes |]

    let private stableHash (text: string) =
        let mutable hash = 2166136261u

        for character in text do
            hash <- (hash ^^^ uint32 character) * 16777619u

        hash

    /// Stand-in kit for clubs whose data mod has none yet.
    let generatedKit (clubName: string) : Kit =
        kits[int (stableHash clubName % uint32 kits.Length)]

    /// The club's real kit from its data mod, or a stable generated one.
    let kitOf (gs: GameState) (clubId: ClubId) : Kit =
        match gs.Clubs |> Map.tryFind clubId with
        | Some club -> club.Kit |> Option.defaultWith (fun () -> generatedKit club.Name)
        | None -> generatedKit ""

    let keeperKit: Kit = kit "#FFC83D" "#0A1020" Plain

    /// The user's top-flight league and their place in it, as shown under the club name.
    let leagueStanding (gs: GameState) (clubId: ClubId) : (string * int option) option =
        gs.Competitions
        |> Map.toSeq
        |> Seq.tryPick (fun (_, competition) ->
            match competition.Type with
            | NationalLeague(LeagueLevel 0, _) when List.contains clubId competition.ClubIds ->
                let position =
                    Competition.rankedStandings competition
                    |> List.tryFindIndex (fun (standingClub, _) -> standingClub = clubId)
                    |> Option.map ((+) 1)

                Some(competition.Name, position)
            | _ -> None)
