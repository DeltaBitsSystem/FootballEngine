namespace FootballEngine.Domain

open FootballEngine

open System
open System.Text

/// What the user may know about a club's academy. Nothing is known until a scouting report reveals the secret.
[<RequireQualifiedAccess>]
type AcademyView =
    | Unknown
    | AboveAverage
    | BelowAverage

module Academy =

    let private fnvOffset = 14695981039346656037UL
    let private fnvPrime = 1099511628211UL

    /// FNV-1a over the seed and a text: String.GetHashCode is randomized per process, which would hide different
    /// academies in every run of the same world.
    let private hash (seed: uint64) (text: string) : uint64 =
        Array.append (BitConverter.GetBytes seed) (Encoding.UTF8.GetBytes text)
        |> Array.fold (fun h b -> (h ^^^ uint64 b) * fnvPrime) fnvOffset

    /// One academy per country hides a youth multiplier in the configured range; the rest stay ordinary (1.0). The
    /// country picks the academy, so the secret is a property of the country's league rather than of the user's club.
    let hide (config: PopulationConfig) (seed: uint64) (clubs: Map<ClubId, Club>) : Map<ClubId, Club> =
        let byCountry =
            clubs.Values
            |> Seq.filter (fun c -> c.Kind = ClubKind.Professional)
            |> Seq.sortBy _.Id
            |> Seq.groupBy _.Nationality
            |> Seq.sortBy fst
            |> List.ofSeq

        byCountry
        |> List.fold
            (fun (acc: Map<ClubId, Club>) (country, members) ->
                let members = members |> Array.ofSeq
                let h = hash seed country
                let chosen = members[int (h % uint64 members.Length)]
                // The high bits pick the multiplier, so the academy and its strength are independent draws.
                let share = float ((h >>> 20) % 10000UL) / 10000.0

                let quality =
                    config.AcademyQualityMin
                    + (config.AcademyQualityMax - config.AcademyQualityMin) * share

                acc
                |> Map.add
                    chosen.Id
                    { chosen with
                        AcademyQuality = Math.Round(quality, 3) })
            clubs

    /// Every academy is known for something from the first day: the football of its club, and in three clubs of four the
    /// part of the pitch it brings players through for.
    let found (seed: uint64) (clubs: Map<ClubId, Club>) : Map<ClubId, Club> =
        let lines =
            [| AcademyLine.Everywhere
               AcademyLine.Defence
               AcademyLine.Midfield
               AcademyLine.Attack |]

        clubs
        |> Map.map (fun id club ->
            let h = hash seed $"academy-line-{int id}"

            let school =
                { Idea = club.Identity.Philosophy
                  Line = lines[int (h % uint64 lines.Length)] }

            { club with
                AcademyPlan =
                    { School = school
                      Before = school
                      Since = 0 } })

    /// The academy as the user can see it: a secret stays unknown until revealed, and an ordinary academy has nothing to say.
    let view (club: Club) : AcademyView =
        if not club.AcademyRevealed then AcademyView.Unknown
        elif club.AcademyQuality > 1.0 then AcademyView.AboveAverage
        elif club.AcademyQuality < 1.0 then AcademyView.BelowAverage
        else AcademyView.Unknown

    /// A report on a prospect who came through a hidden academy reveals that academy and says so in the report's evidence.
    /// The report is the only way a secret leaves the world, so a club nobody has scouted keeps its academy hidden.
    let revealFromReport (gs: GameState) (report: RecruitmentReport) : GameState * RecruitmentReport =
        match gs.Players.TryFind report.Player with
        | None -> gs, report
        | Some player ->
            // The academy that made him is the one he came up through, whatever club he now plays for.
            let origin = player.History |> List.tryFind _.Youth |> Option.map _.Club

            match origin |> Option.bind gs.Clubs.TryFind with
            | Some club when club.AcademyQuality <> 1.0 ->
                let line =
                    if club.AcademyQuality > 1.0 then
                        "This academy produces above-average talent."
                    else
                        "This academy produces below-average talent."

                let revealed = { club with AcademyRevealed = true }

                { gs with
                    Clubs = gs.Clubs |> Map.add club.Id revealed },
                { report with
                    Evidence = report.Evidence @ [ line ] }
            | _ -> gs, report
