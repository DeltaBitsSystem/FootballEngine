namespace FootballEngine.Lab

open FootballEngine
open FootballEngine.Core.Match

/// Who wins an aerial duel, by the gap between the two bodies, against open event data: StatsBomb's free competitions,
/// about 80,000 duels with both heights known (github.com/lipealiseda/header-quality, results/stage3_summary.md). That
/// table gives the defender's win rate by height gap; averaging each gap with its mirror takes out the defender's own
/// edge, which the same table shows at equal height.
module AerialReport =

    type private Duel =
        {
            HeightGap: float
            ReachGap: float
            HeadingGap: float
            StrengthGap: float
            /// The winner is the side defending the goal the duel is nearer.
            DefenderWon: bool
        }

    let private duelsOf (cfg: BalanceConfig) (seed: uint64) : Duel[] =
        let ctx = SimulatorRunner.corpusContext cfg seed
        let duels = ResizeArray<Duel>()

        let profileOf pid =
            match MatchWorld.sideOfPlayer ctx pid with
            | ValueSome side ->
                match MatchWorld.slotOf ctx side pid with
                | ValueSome slot -> ValueSome(struct (side, MatchWorld.profileOf ctx side slot))
                | ValueNone -> ValueNone
            | ValueNone -> ValueNone

        SimulatorRunner.runContextObserved ctx seed (fun world events ->
            for event in events do
                match event.Data with
                | EventData.AerialDuel(winner, loser) ->
                    match profileOf winner, profileOf loser with
                    | ValueSome(struct (ws, w)), ValueSome(struct (ls, l)) when ws <> ls && not w.IsGK && not l.IsGK ->
                        let ballX = float world.State.Ball.Position.X

                        let defending =
                            if ballX * float (MatchMath.ownGoalX ws) > 0.0 then
                                ws
                            else
                                ls

                        duels.Add
                            { HeightGap = float (w.Morphology.Height - l.Morphology.Height)
                              ReachGap = float (w.JumpingReach - l.JumpingReach)
                              HeadingGap = float (w.Heading - l.Heading)
                              StrengthGap = float (w.Strength - l.Strength)
                              DefenderWon = defending = ws }
                    | _ -> ()
                | _ -> ())
        |> ignore

        duels.ToArray()

    /// Share of the duels with a gap of at least `low` (and under `high`) on one measure that the larger body won.
    let private share (duels: Duel[]) (gap: Duel -> float) low high =
        let judged =
            duels |> Array.filter (fun d -> abs (gap d) >= low && abs (gap d) < high)

        let won = judged |> Array.filter (fun d -> gap d > 0.0) |> Array.length

        judged.Length,
        (if judged.Length = 0 then
             nan
         else
             float won / float judged.Length)

    /// The taller man's share at a height gap the way the data reads it: the defender's win rate when he is the taller,
    /// averaged with the attacker's when the attacker is, so the defender's own edge cancels.
    let private tallerShare (duels: Duel[]) low high =
        let judged =
            duels
            |> Array.filter (fun d -> abs d.HeightGap >= low && abs d.HeightGap < high)

        let rate (defenderTaller: bool) =
            let group =
                judged
                |> Array.filter (fun d -> (d.HeightGap > 0.0 = d.DefenderWon) = defenderTaller)

            let tallerWon = group |> Array.filter (fun d -> d.HeightGap > 0.0) |> Array.length
            float tallerWon / float (max 1 group.Length)

        judged.Length, 0.5 * (rate true + rate false)

    let run (cfg: BalanceConfig) (seeds: uint64[]) =
        let duels = seeds |> Array.Parallel.collect (duelsOf cfg)
        printfn "== aerial duels (%d matches, %d outfield duels between rivals) ==" seeds.Length duels.Length

        // A share over a thousand duels carries about 1.6 points of sampling error, so a line is out only when its band
        // is more than two standard errors away.
        let line label (n, rate) (lo: float) (hi: float) =
            let se = sqrt (rate * (1.0 - rate) / float (max 1 n))

            let verdict =
                if rate + 2.0 * se >= lo && rate - 2.0 * se <= hi then
                    "OK"
                else
                    "OUT"

            printfn
                "  %-36s %5d duels  %5.1f ±%.1f %%  [%.0f..%.0f] %s"
                label
                n
                (100.0 * rate)
                (100.0 * se)
                (100.0 * lo)
                (100.0 * hi)
                verdict

        // StatsBomb open data, the taller man's share with the defender's edge averaged out: 2-5 cm 55 %, 5-10 cm
        // 59 %, 10 cm or more 68.5 %. Bands are four points either side, about the spread of a model's error.
        line "taller by 2-5 cm wins" (tallerShare duels 0.02 0.05) 0.51 0.59
        line "taller by 5-10 cm wins" (tallerShare duels 0.05 0.10) 0.55 0.63
        line "taller by 10 cm or more wins" (tallerShare duels 0.10 1.0) 0.64 0.73

        let level = duels |> Array.filter (fun d -> abs d.HeightGap < 0.02)
        let defenderWins = level |> Array.filter _.DefenderWon |> Array.length

        // Within 2 cm of each other the defender wins 59 %: he is set and facing the ball.
        line "defender of equal height wins" (level.Length, float defenderWins / float (max 1 level.Length)) 0.55 0.63

        // Beyond height the same data ranks jumping first, heading second and strength last (Spearman 0.28, 0.18,
        // 0.12 with winning more than height predicts, EA ratings as the only proxy): reported, not banded.
        let struct (_, jump) =
            share duels _.ReachGap 10.0 100.0 |> fun (n, r) -> struct (n, r)

        let struct (_, head) =
            share duels _.HeadingGap 10.0 100.0 |> fun (n, r) -> struct (n, r)

        let struct (_, strong) =
            share duels _.StrengthGap 10.0 100.0 |> fun (n, r) -> struct (n, r)

        printfn
            "  edge of 10+ points: jumping %.1f %%, heading %.1f %%, strength %.1f %% (data order: jumping, heading, strength) %s"
            (100.0 * jump)
            (100.0 * head)
            (100.0 * strong)
            (if jump >= head && head >= strong then "OK" else "OUT")
