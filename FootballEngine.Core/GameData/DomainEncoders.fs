namespace FootballEngine.Data

open FootballEngine.Domain

/// Result-returning parsers and encoders for JSON serialization.
/// Extracted from Database/Serializers.fs patterns but with proper error handling.
module DomainEncoders =

    // ─── Helper: Result utilities ───
    let sequenceList<'T, 'E> (results: Result<'T, 'E> list) : Result<'T list, 'E> =
        let rec loop acc =
            function
            | [] -> Ok(List.rev acc)
            | Ok x :: xs -> loop (x :: acc) xs
            | Error e :: _ -> Error e

        loop [] results

    let map2 f r1 r2 =
        match r1, r2 with
        | Ok a, Ok b -> Ok(f a b)
        | Error e, _
        | _, Error e -> Error e

    // ─── Confederation ───

    let confederationToString =
        function
        | UEFA -> "UEFA"
        | CONMEBOL -> "CONMEBOL"
        | CONCACAF -> "CONCACAF"
        | CAF -> "CAF"
        | AFC -> "AFC"
        | OFC -> "OFC"

    let parseConfederation =
        function
        | "CONMEBOL" -> Ok CONMEBOL
        | "CONCACAF" -> Ok CONCACAF
        | "CAF" -> Ok CAF
        | "AFC" -> Ok AFC
        | "OFC" -> Ok OFC
        | "UEFA" -> Ok UEFA
        | s -> Error $"Unknown confederation: '{s}'"

    // ─── TiebreakerRule ───

    let parseTiebreaker =
        function
        | "GD" -> Ok GoalDifference
        | "GS" -> Ok GoalsScored
        | "H2H" -> Ok HeadToHead
        | "H2HGD" -> Ok HeadToHeadGoalDifference
        | s -> Error $"Unknown tiebreaker: '{s}'"

    // ─── TieResolution ───

    let parseTieResolution =
        function
        | "ReplayAtNeutral" -> Ok ReplayAtNeutral
        | "ExtraTimeThenPenalties" -> Ok ExtraTimeThenPenalties
        | "AwayGoals" -> Ok AwayGoals
        | "PenaltiesOnly" -> Ok PenaltiesOnly
        | s -> Error $"Unknown tie resolution: '{s}'"

    // ─── LegFormat ───

    let parseLegFormat (s: string) : Result<LegFormat, string> =
        if s.StartsWith "SingleLeg:" then
            parseTieResolution (s.Substring 10) |> Result.map SingleLeg
        elif s.StartsWith "TwoLegs:" then
            parseTieResolution (s.Substring 8) |> Result.map TwoLegs
        else
            Error $"Unknown leg format: '{s}'"

    // ─── PromotionRule ───

    let parsePromotion (s: string) : Result<PromotionRule, string> =
        let parts = s.Split(':')

        if parts.Length <> 2 then
            Error $"Invalid promotion rule: '{s}'"
        else
            match parts[0], System.Int32.TryParse(parts[1]) with
            | "AP", (true, n) -> Ok(AutomaticPromotion n)
            | "PP", (true, n) -> Ok(PlayoffPromotion n)
            | _ -> Error $"Invalid promotion rule: '{s}'"

    // ─── RelegationRule ───

    let parseRelegation (s: string) : Result<RelegationRule, string> =
        let parts = s.Split(':')

        if parts.Length <> 2 then
            Error $"Invalid relegation rule: '{s}'"
        else
            match parts[0], System.Int32.TryParse(parts[1]) with
            | "AR", (true, n) -> Ok(AutomaticRelegation n)
            | "PR", (true, n) -> Ok(PlayoffRelegation n)
            | _ -> Error $"Invalid relegation rule: '{s}'"

    // ─── LeagueRules ───

    // ─── GroupRules ───

    let parseGroupRules (s: string) : Result<GroupRules, string> =
        let parts = s.Split(';')

        if parts.Length <> 6 then
            Error $"Invalid group rules: '{s}'"
        else
            match
                System.Int32.TryParse(parts[0]),
                System.Int32.TryParse(parts[1]),
                System.Int32.TryParse(parts[2]),
                System.Int32.TryParse(parts[3]),
                System.Int32.TryParse(parts[4])
            with
            | (true, gc), (true, tpg), (true, qpg), (true, pw), (true, pd) ->
                let tbs =
                    if parts[5] = "" then
                        Ok []
                    else
                        parts[5].Split(',') |> Array.toList |> List.map parseTiebreaker |> sequenceList

                Result.map
                    (fun tbs ->
                        { GroupCount = gc
                          TeamsPerGroup = tpg
                          QualifyPerGroup = qpg
                          PointsForWin = pw
                          PointsForDraw = pd
                          Tiebreakers = tbs })
                    tbs
            | _ -> Error $"Invalid group rules (numbers): '{s}'"

    // ─── CupFormat ───

    let parseCupFormat (s: string) : Result<CupFormat, string> =
        if s.StartsWith "GTK:" then
            let inner = s.Substring 4
            let idx = inner.IndexOf '~'

            if idx < 0 then
                Error $"Invalid GTK format (no '~'): '{s}'"
            else
                match parseGroupRules inner[.. idx - 1], parseLegFormat inner[idx + 1 ..] with
                | Ok gr, Ok lf -> Ok(GroupThenKnockout(gr, lf))
                | Error e, _
                | _, Error e -> Error e
        elif s.StartsWith "SK:" then
            parseLegFormat (s.Substring 3) |> Result.map StraightKnockout
        else
            Error $"Unknown cup format: '{s}'"

    // ─── QualificationSlot ───

    let parseQualificationSlot (s: string) : Result<QualificationSlot, string> =
        if s.StartsWith "LP:" then
            let p = s.Substring(3).Split(':')

            if p.Length <> 3 then
                Error $"Invalid LeaguePosition slot: '{s}'"
            else
                match System.Int32.TryParse(p[0]), System.Int32.TryParse(p[1]), System.Int32.TryParse(p[2]) with
                | (true, lvl), (true, fp), (true, tp) -> Ok(LeaguePosition(LeagueLevel lvl, fp, tp))
                | _ -> Error $"Invalid LeaguePosition numbers: '{s}'"
        elif s.StartsWith "CLP:" then
            let p = s.Substring(4).Split(':')

            if p.Length <> 4 then
                Error $"Invalid CountryLeaguePosition slot: '{s}'"
            else
                match System.Int32.TryParse(p[1]), System.Int32.TryParse(p[2]), System.Int32.TryParse(p[3]) with
                | (true, lvl), (true, fp), (true, tp) -> Ok(CountryLeaguePosition(p[0], LeagueLevel lvl, fp, tp))
                | _ -> Error $"Invalid CountryLeaguePosition numbers: '{s}'"
        elif s.StartsWith "CW:" then
            Ok(CupWinner(s.Substring 3))
        elif s.StartsWith "CR:" then
            Ok(CupRunnerUp(s.Substring 3))
        elif s = "NCW" then
            Ok NationalCupWinners
        elif s.StartsWith "NQ:" then
            Ok(NotQualifiedFor(s.Substring 3))
        elif s = "TH" then
            Ok TitleHolder
        elif s.StartsWith "CS:" then
            match System.Int32.TryParse(s.Substring 3) with
            | (true, n) -> Ok(ConfederationSlot n)
            | _ -> Error $"Invalid ConfederationSlot number: '{s}'"
        else
            Error $"Unknown qualification slot: '{s}'"

// ─── CompetitionType ───
